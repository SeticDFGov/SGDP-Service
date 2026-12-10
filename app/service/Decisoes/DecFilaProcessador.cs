using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Models;
using Models.Decisoes;

namespace service.Decisoes;

/// <summary>
/// Um passo da fila de leitura: pega um documento (recebido, ou lendo com o bloqueio vencido,
/// para retomar depois de um reinício) e o leva até a conferência, passando pela extração do
/// texto, pela barreira de sigilo e pela IA. Seguro com mais de uma réplica: a escolha é por
/// <c>SELECT ... FOR UPDATE SKIP LOCKED</c> e a gravação final confere o <c>bloqueio_id</c>.
/// Nunca registra o texto do documento no log.
/// </summary>
public class DecFilaProcessador
{
    public const int MaxTentativas = 3;

    /// <summary>Espera depois da 1ª e da 2ª tentativa que falharam (crescente).</summary>
    public static readonly TimeSpan[] Esperas = { TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2) };

    /// <summary>Folga do bloqueio além do tempo limite da IA (extração e gravação).</summary>
    public static readonly TimeSpan FolgaBloqueio = TimeSpan.FromMinutes(5);

    private readonly AppDbContext _context;
    private readonly DecVocabularioService _vocabulario;
    private readonly IDecExtratorPdf _extrator;
    private readonly IDecIaCliente _ia;
    private readonly IOptionsMonitor<DecOpcoes> _opcoes;
    private readonly ILogger<DecFilaProcessador> _logger;

    /// <summary>Relógio (trocável nos testes).</summary>
    public Func<DateTime> Agora { get; set; } = () => DateTime.UtcNow;

    public DecFilaProcessador(AppDbContext context, DecVocabularioService vocabulario, IDecExtratorPdf extrator,
        IDecIaCliente ia, IOptionsMonitor<DecOpcoes> opcoes, ILogger<DecFilaProcessador> logger)
    {
        _context = context;
        _vocabulario = vocabulario;
        _extrator = extrator;
        _ia = ia;
        _opcoes = opcoes;
        _logger = logger;
    }

    /// <summary>Processa um documento. Falso quando a fila está vazia.</summary>
    public async Task<bool> ProcessarProximoAsync(CancellationToken ct)
    {
        var documento = await PegarAsync(ct);
        if (documento == null) return false;

        // Retomada de leitura interrompida que já gastou as tentativas
        if (documento.Tentativas > MaxTentativas)
        {
            documento.Situacao = DecDominios.Situacao.Falhou;
            documento.Mensagem = $"A leitura não terminou depois de {MaxTentativas} tentativas. Use \"Ler de novo\" para tentar outra vez.";
            await GravarAsync(documento, ct);
            return true;
        }

        try
        {
            await LerAsync(documento, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A API está parando: o bloqueio vence e outra volta retoma
            throw;
        }
        catch (Exception ex) when (!DecBanco.TabelaAusente(ex) && ex is not DbUpdateConcurrencyException)
        {
            await FalharAsync(documento, Motivo(ex), ct);
        }
        return true;
    }

    /// <summary>
    /// Escolhe e bloqueia o próximo documento numa transação curta: situação "lendo", mais uma
    /// tentativa, bloqueio até o tempo limite da IA mais a folga, e um bloqueio_id novo.
    /// </summary>
    public async Task<DecDocumento?> PegarAsync(CancellationToken ct)
    {
        var agora = Agora();
        var ia = _opcoes.CurrentValue.Ia;
        var bloqueio = TimeSpan.FromSeconds(Math.Max(10, ia.TempoLimiteSegundos)) + FolgaBloqueio;

        if (!_context.Database.IsNpgsql())
        {
            // Provedor dos testes (InMemory): a mesma escolha, sem a trava de linha
            var candidato = await _context.DecDocumentos
                .Where(d => (d.Situacao == DecDominios.Situacao.Recebido && (d.ProximaTentativaEm == null || d.ProximaTentativaEm <= agora))
                    || (d.Situacao == DecDominios.Situacao.Lendo && (d.BloqueadoAte == null || d.BloqueadoAte < agora)))
                .OrderBy(d => d.EnviadoEm).ThenBy(d => d.Id)
                .FirstOrDefaultAsync(ct);
            if (candidato == null) return null;
            Bloquear(candidato, agora, bloqueio);
            await _context.SaveChangesAsync(ct);
            return candidato;
        }

        await GarantirTabelasAsync(ct);
        await using var transacao = await _context.Database.BeginTransactionAsync(ct);
        var linhas = await _context.DecDocumentos
            .FromSqlRaw(
                "SELECT * FROM dec_documento " +
                "WHERE (situacao = 'recebido' AND (proxima_tentativa_em IS NULL OR proxima_tentativa_em <= {0})) " +
                "OR (situacao = 'lendo' AND (bloqueado_ate IS NULL OR bloqueado_ate < {0})) " +
                "ORDER BY enviado_em, id LIMIT 1 FOR UPDATE SKIP LOCKED", agora)
            .ToListAsync(ct);
        var documento = linhas.FirstOrDefault();
        if (documento == null)
        {
            await transacao.RollbackAsync(ct);
            return null;
        }
        Bloquear(documento, agora, bloqueio);
        await _context.SaveChangesAsync(ct);
        await transacao.CommitAsync(ct);
        return documento;
    }

    // Uma vez confirmadas, as tabelas não somem (vale para o processo inteiro)
    private static volatile bool _tabelasConfirmadas;

    /// <summary>
    /// Regra do deploy: antes da migration, confere com to_regclass (que não dá erro) em vez de
    /// deixar a consulta falhar, para o EF não registrar um erro com a pilha inteira a cada volta.
    /// </summary>
    private async Task GarantirTabelasAsync(CancellationToken ct)
    {
        if (_tabelasConfirmadas) return;
        var conexao = _context.Database.GetDbConnection();
        await _context.Database.OpenConnectionAsync(ct);
        try
        {
            await using var comando = conexao.CreateCommand();
            comando.CommandText = "SELECT to_regclass('dec_documento') IS NOT NULL AND to_regclass('dec_envio_diario') IS NOT NULL";
            if (await comando.ExecuteScalarAsync(ct) is not true) throw new DecTabelaAusenteException();
            _tabelasConfirmadas = true;
        }
        finally
        {
            await _context.Database.CloseConnectionAsync();
        }
    }

    private static void Bloquear(DecDocumento d, DateTime agora, TimeSpan bloqueio)
    {
        d.Situacao = DecDominios.Situacao.Lendo;
        d.Tentativas++;
        d.ProximaTentativaEm = null;
        d.BloqueadoAte = agora + bloqueio;
        d.BloqueioId = Guid.NewGuid();
        d.AtualizadoEm = agora;
    }

    private async Task LerAsync(DecDocumento documento, CancellationToken ct)
    {
        // 0. O nome do arquivo também passa pela barreira (antes de abrir o PDF)
        if (documento.SigiloLiberadoEm == null && DecBarreiraSigilo.VerificarNome(documento.NomeArquivo) is { } peloNome)
        {
            documento.TrechoSigilo = DecTexto.Aparar(documento.NomeArquivo, 1000);
            Encerrar(documento, DecDominios.Situacao.RetidoSigilo,
                $"Retido pela barreira de sigilo ({peloNome.Motivo}, no nome do arquivo). O documento não foi à IA. Confira: exclua o documento ou declare que ele é público para liberar a leitura.");
            await GravarAsync(documento, ct);
            return;
        }

        // 1. Texto (guardado na primeira leitura; "Ler de novo" reaproveita)
        var texto = await _context.DecDocumentoTextos.AsNoTracking()
            .Where(t => t.DocumentoId == documento.Id).Select(t => t.Texto).FirstOrDefaultAsync(ct);
        if (texto == null)
        {
            var pdf = await _context.DecDocumentoArquivos.AsNoTracking()
                .Where(a => a.DocumentoId == documento.Id).Select(a => a.Conteudo).FirstOrDefaultAsync(ct);
            if (pdf == null)
            {
                Encerrar(documento, DecDominios.Situacao.Falhou, "O PDF do documento não foi encontrado. Exclua e envie de novo.");
                await GravarAsync(documento, ct);
                return;
            }

            // Fora da thread da fila, com tempo limite e teto de páginas e de caracteres (o dobro
            // do que vai à IA). Estouro é falha definitiva: o mesmo PDF não melhora com nova tentativa
            var extracao = _opcoes.CurrentValue.Extracao;
            var tempo = TimeSpan.FromSeconds(Math.Max(1, extracao.TempoLimiteSegundos));
            var maxCaracteres = 2L * Math.Max(1, _opcoes.CurrentValue.Ia.LimiteCaracteres);
            using var prazo = CancellationTokenSource.CreateLinkedTokenSource(ct);
            prazo.CancelAfter(tempo);
            try
            {
                texto = await Task.Run(() => _extrator.Extrair(pdf, Math.Max(1, extracao.MaxPaginas), maxCaracteres, prazo.Token), ct)
                    .WaitAsync(tempo, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && (ex is TimeoutException || ex is OperationCanceledException))
            {
                _logger.LogWarning("Decisões: a extração do PDF do documento {Id} passou de {Segundos} s.", documento.Id, tempo.TotalSeconds);
                Encerrar(documento, DecDominios.Situacao.Falhou,
                    $"A extração do texto do PDF passou do tempo limite ({tempo.TotalSeconds:0} s) e foi interrompida. Preencha o formulário à mão olhando o PDF.");
                await GravarAsync(documento, ct);
                return;
            }
            catch (DecExtracaoLimiteException ex)
            {
                _logger.LogWarning("Decisões: o PDF do documento {Id} passou do teto da extração.", documento.Id);
                Encerrar(documento, DecDominios.Situacao.Falhou, ex.Message);
                await GravarAsync(documento, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // PDF que não abre não melhora com nova tentativa
                _logger.LogWarning("Decisões: o PDF do documento {Id} não pôde ser lido ({Tipo}).", documento.Id, ex.GetType().Name);
                Encerrar(documento, DecDominios.Situacao.Falhou,
                    "O texto do PDF não pôde ser extraído (arquivo danificado ou protegido). Preencha o formulário à mão ou envie outro arquivo.");
                await GravarAsync(documento, ct);
                return;
            }
            texto = texto.Replace("\0", string.Empty);
            _context.DecDocumentoTextos.Add(new DecDocumentoTexto { DocumentoId = documento.Id, Texto = texto, ExtraidoEm = Agora() });
        }

        documento.NumeroProcessoTexto = DecTexto.AcharNumeroProcesso(texto);

        // 2. Sem texto (digitalizado): conferência à mão
        if (DecExtratorPdf.SemTexto(texto))
        {
            Encerrar(documento, DecDominios.Situacao.SemTexto,
                "O PDF não tem texto (parece digitalizado). Preencha o formulário à mão olhando o PDF.");
            await GravarAsync(documento, ct);
            return;
        }

        // 3. Barreira de sigilo (antes da IA), a não ser que alguém já tenha liberado
        if (documento.SigiloLiberadoEm == null)
        {
            var achado = DecBarreiraSigilo.Verificar(texto);
            if (achado != null)
            {
                documento.TrechoSigilo = achado.Trecho;
                Encerrar(documento, DecDominios.Situacao.RetidoSigilo,
                    $"Retido pela barreira de sigilo ({achado.Motivo}). O documento não foi à IA. Confira o trecho: exclua o documento ou declare que ele é público para liberar a leitura.");
                await GravarAsync(documento, ct);
                return;
            }
        }
        documento.TrechoSigilo = null;

        // 4. IA desligada: direto para a conferência, sem sugestão
        var ia = _opcoes.CurrentValue.Ia;
        if (!ia.Configurada)
        {
            documento.Sugestao = null;
            documento.TermosForaDoVocabulario = "[]";
            Encerrar(documento, DecDominios.Situacao.AguardandoConferencia,
                "A leitura pela IA está desligada neste ambiente. Preencha o formulário olhando o PDF.");
            await GravarAsync(documento, ct);
            return;
        }

        // 5. Leitura pela IA
        var ativos = await _vocabulario.AtivosAsync(ct);
        var (enviado, parcial) = DecLeituraIa.Recortar(texto, ia.LimiteCaracteres);
        var conhecido = await ProcessoConhecidoAsync(documento.NumeroProcessoTexto, ativos, ct);
        var resposta = await _ia.PedirAsync(
            DecLeituraIa.PromptSistema(ativos),
            DecLeituraIa.PromptUsuario(documento.NomeArquivo, enviado, parcial, conhecido),
            ct);
        var (sugestao, fora) = DecLeituraIa.Validar(resposta.Conteudo, ativos);

        documento.Sugestao = DecMapa.Sugestao(sugestao);
        documento.TermosForaDoVocabulario = DecMapa.Lista(fora);
        documento.RespostaIa = resposta.Conteudo;
        documento.ModeloIa = DecTexto.Aparar(resposta.Modelo, 200);
        documento.LidoEm = Agora();
        documento.LeituraParcial = parcial;
        documento.IndiciosConferidos = false;
        await PreencherVaziosAsync(documento, sugestao, ct);
        Encerrar(documento, DecDominios.Situacao.AguardandoConferencia, parcial
            ? "O texto passou do limite e a IA leu só o começo e o fim. Confira com atenção."
            : null);
        await GravarAsync(documento, ct);
    }

    /// <summary>
    /// O formulário do documento recebe a sugestão só nos campos ainda vazios: "Ler de novo"
    /// substitui a sugestão, não o que a pessoa já salvou.
    /// </summary>
    private async Task PreencherVaziosAsync(DecDocumento d, DecSugestaoIa s, CancellationToken ct)
    {
        d.TipoId ??= s.TipoId;
        d.Numero ??= DecTexto.Aparar(s.Numero, DecDocumentoService.TamanhoNumero);
        d.Data ??= s.Data;
        d.Sessao ??= DecTexto.Aparar(s.Sessao, DecDocumentoService.TamanhoSessao);
        d.Unidade ??= DecTexto.Aparar(s.Unidade, DecDocumentoService.TamanhoUnidade);
        d.Resumo ??= DecTexto.Aparar(s.Resumo, DecDocumentoService.TamanhoResumo);
        d.Detalhe ??= DecDetalheRegras.Gravar(s.Detalhe);
        if (DecMapa.Lista(d.Pontos).Count == 0 && s.Pontos.Count > 0)
            d.Pontos = DecMapa.Lista(s.Pontos.Select(p => DecTexto.Aparar(p, DecDocumentoService.TamanhoPonto)!).Take(DecLeituraIa.MaxPontos));
        if (s.DesfechoIds.Count > 0 && !await _context.DecDocumentoDesfechos.AnyAsync(x => x.DocumentoId == d.Id, ct))
            for (var i = 0; i < s.DesfechoIds.Count; i++)
                _context.DecDocumentoDesfechos.Add(new DecDocumentoDesfecho { DocumentoId = d.Id, TermoId = s.DesfechoIds[i], Ordem = i });
    }

    /// <summary>Processo cadastrado cujo número bate com o achado no texto (vai no pedido à IA).</summary>
    private async Task<DecProcessoConhecido?> ProcessoConhecidoAsync(string? numero, List<DecVocabulario> ativos, CancellationToken ct)
    {
        var chave = DecTexto.DigitosDoNumero(numero);
        if (chave.Length < 10) return null;
        var processos = await _context.DecProcessos.AsNoTracking().Include(p => p.Termos).ThenInclude(t => t.Termo).ToListAsync(ct);
        var p = processos.FirstOrDefault(x => DecTexto.DigitosDoNumero(x.Numero) == chave);
        if (p == null) return null;
        var termos = p.Termos.OrderBy(t => t.Ordem).Where(t => t.Termo != null).ToList();
        return new DecProcessoConhecido(
            p.Numero,
            p.Situacao,
            termos.Where(t => t.Termo!.Lista == DecDominios.Lista.Tecnologias).Select(t => t.Termo!.Nome).ToList(),
            termos.Where(t => t.Termo!.Lista == DecDominios.Lista.Temas).Select(t => t.Termo!.Nome).ToList());
    }

    private async Task FalharAsync(DecDocumento documento, string motivo, CancellationToken ct)
    {
        // O que a leitura pôs no contexto (texto extraído é mantido; sugestão parcial não)
        foreach (var e in _context.ChangeTracker.Entries<DecDocumentoDesfecho>().Where(e => e.State == EntityState.Added).ToList())
            e.State = EntityState.Detached;

        if (documento.Tentativas >= MaxTentativas)
        {
            Encerrar(documento, DecDominios.Situacao.Falhou,
                $"A leitura falhou {MaxTentativas} vezes. Último erro: {motivo} Use \"Ler de novo\" para tentar outra vez ou preencha à mão.");
        }
        else
        {
            var espera = Esperas[Math.Min(documento.Tentativas - 1, Esperas.Length - 1)];
            documento.Situacao = DecDominios.Situacao.Recebido;
            documento.ProximaTentativaEm = Agora() + espera;
            documento.BloqueadoAte = null;
            documento.Mensagem = DecTexto.Aparar($"A tentativa {documento.Tentativas} de {MaxTentativas} falhou: {motivo} Nova tentativa em {espera.TotalSeconds:0} segundos.", 1000);
            documento.AtualizadoEm = Agora();
        }
        _logger.LogWarning("Decisões: a leitura do documento {Id} falhou na tentativa {Tentativa}: {Motivo}",
            documento.Id, documento.Tentativas, motivo);
        await GravarAsync(documento, ct);
    }

    /// <summary>Mensagem segura: só as exceções do próprio módulo levam a mensagem (sem texto do documento).</summary>
    private static string Motivo(Exception ex) => ex switch
    {
        DecIaFalhouException or DecRespostaIaInvalidaException => ex.Message,
        _ => $"erro inesperado ({ex.GetType().Name})."
    };

    private void Encerrar(DecDocumento d, string situacao, string? mensagem)
    {
        d.Situacao = situacao;
        d.Mensagem = DecTexto.Aparar(mensagem, 1000);
        d.ProximaTentativaEm = null;
        d.BloqueadoAte = null;
        d.AtualizadoEm = Agora();
    }

    /// <summary>
    /// Grava conferindo o bloqueio_id: se o documento foi excluído ou outra réplica o retomou
    /// (bloqueio vencido), a gravação é descartada sem erro.
    /// </summary>
    private async Task GravarAsync(DecDocumento documento, CancellationToken ct)
    {
        documento.BloqueioId = null;
        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            _logger.LogInformation("Decisões: o documento {Id} mudou durante a leitura (excluído ou retomado); o resultado foi descartado.", documento.Id);
            _context.ChangeTracker.Clear();
        }
        catch (DbUpdateException ex) when (!DecBanco.TabelaAusente(ex))
        {
            // Ex.: termo sugerido apagado do vocabulário no meio da leitura
            _logger.LogWarning("Decisões: o resultado da leitura do documento {Id} não pôde ser gravado ({Tipo}).", documento.Id, ex.GetType().Name);
            _context.ChangeTracker.Clear();
        }
    }
}
