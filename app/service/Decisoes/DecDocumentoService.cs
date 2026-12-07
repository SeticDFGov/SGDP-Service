using System.Data;
using System.Security.Cryptography;
using api.Decisoes;
using demanda_service.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Models;
using Models.Decisoes;

namespace service.Decisoes;

/// <summary>
/// Um arquivo do envio multipart. O conteúdo é lido só quando o arquivo vai ser gravado
/// (Leitor, chamado uma vez, um arquivo por vez); Conteudo serve aos testes e à leitura já feita.
/// </summary>
public sealed record DecArquivoEnviado(string Nome, long Tamanho, byte[]? Conteudo, Func<CancellationToken, Task<byte[]?>>? Leitor = null)
{
    public async Task<byte[]?> LerAsync(CancellationToken ct) =>
        Conteudo ?? (Leitor == null ? null : await Leitor(ct));
}

/// <summary>Os dados do PDF que vão nos cabeçalhos da resposta (o conteúdo vem por stream).</summary>
public sealed record DecPdfInfo(string Nome, string Sha256, long Tamanho);

/// <summary>
/// Documentos: envio (com as três confirmações de sigilo, só PDF, 25 MB, SHA-256 para
/// duplicata), lista, conferência, publicação, despublicação, "ler de novo", liberação da
/// barreira de sigilo e exclusão. A leitura em si é do serviço de fundo (DecFilaProcessador).
/// </summary>
public class DecDocumentoService
{
    public const long LimiteArquivoBytes = 25L * 1024 * 1024;
    public const int MaxArquivosPorEnvio = 10;
    // O multipart tem sobra além dos arquivos
    public const long FolgaRequisicaoBytes = 1024 * 1024;

    /// <summary>
    /// Teto do corpo do envio: min(10, limite diário) arquivos de 25 MB mais a folga. Ninguém
    /// grava mais que o limite diário num envio, então não há por que aceitar corpo maior.
    /// </summary>
    public static long LimiteRequisicaoBytes(int limiteDiario) =>
        Math.Clamp(limiteDiario, 1, MaxArquivosPorEnvio) * LimiteArquivoBytes + FolgaRequisicaoBytes;

    public const int TamanhoNumero = 120;
    public const int TamanhoSessao = 120;
    public const int TamanhoUnidade = 200;
    public const int TamanhoResumo = 2000;
    public const int TamanhoPonto = 500;

    private readonly AppDbContext _context;
    private readonly DecProcessoService _processos;
    private readonly IOptionsMonitor<DecOpcoes> _opcoes;

    public DecDocumentoService(AppDbContext context, DecProcessoService processos, IOptionsMonitor<DecOpcoes> opcoes)
    {
        _context = context;
        _processos = processos;
        _opcoes = opcoes;
    }

    // ── Envio ──

    /// <summary>Relógio (trocável nos testes: a virada do dia de Brasília).</summary>
    public Func<DateTime> Agora { get; set; } = () => DateTime.UtcNow;

    public int LimiteDiario => Math.Max(0, _opcoes.CurrentValue.Envio.LimiteDiarioPorPessoa);

    public static string MensagemLimite(int limite) =>
        $"Limite de {limite} PDF{(limite == 1 ? "" : "s")} por dia atingido. Envie os demais amanhã.";

    /// <summary>Dia do calendário de Brasília (o limite zera à meia-noite de lá).</summary>
    public static DateOnly DiaBrasilia(DateTime utc) => DateOnly.FromDateTime(DateTimeHelper.ToBrasilia(utc));

    private static string ChaveUsuario(string email) => email.Trim().ToLowerInvariant();

    /// <summary>Envios aceitos hoje (dia de Brasília) pela pessoa.</summary>
    public async Task<int> EnviosHojeAsync(string email)
    {
        var usuario = ChaveUsuario(email);
        var dia = DiaBrasilia(Agora());
        return await _context.DecEnviosDiarios.AsNoTracking()
            .Where(e => e.Usuario == usuario && e.Dia == dia).Select(e => e.Quantidade).FirstOrDefaultAsync();
    }

    /// <summary>
    /// Envia o lote. Com as três confirmações; cada arquivo é recusado (formato, tamanho, sem
    /// vaga no limite), duplicado (mesmo SHA-256) ou aceito, na ordem. Só o aceito gasta vaga
    /// do limite diário. O limite é consultado antes de ler cada arquivo: sem vaga, o arquivo
    /// volta recusado com a mensagem do limite sem ser lido (nem para conferir duplicata). Os
    /// arquivos são lidos, gravados e descartados um por vez. No PostgreSQL o lote roda numa
    /// transação com a linha do contador da pessoa travada (FOR UPDATE): dois envios simultâneos
    /// da mesma pessoa esperam um pelo outro e não passam do limite.
    /// </summary>
    public async Task<List<DecEnvioResultado>> EnviarAsync(IReadOnlyList<DecArquivoEnviado> arquivos, DecEnvioForm confirmacoes, string email,
        CancellationToken ct = default)
    {
        if (!confirmacoes.ConfirmaSemChancelaSigilo || !confirmacoes.ConfirmaNaoSessaoReservada || !confirmacoes.ConfirmaSemValorSigiloso)
            throw new ApiException(ErrorCode.DecConfirmacoesFaltando,
                "Para enviar, confirme as três condições: o documento não tem chancela de sigilo, não é de sessão reservada e não traz valor estimado sigiloso.");
        if (arquivos.Count == 0)
            throw new ApiException(ErrorCode.DecArquivoInvalido, "Escolha ao menos um arquivo PDF.");
        if (arquivos.Count > MaxArquivosPorEnvio)
            throw new ApiException(ErrorCode.DecArquivoInvalido, $"Envie até {MaxArquivosPorEnvio} arquivos de cada vez.");

        var agora = Agora();
        var usuario = ChaveUsuario(email);
        var dia = DiaBrasilia(agora);
        var limite = LimiteDiario;

        if (!_context.Database.IsNpgsql())
            return await EnviarLoteAsync(arquivos, email, await ContadorAsync(usuario, dia, travar: false), limite, agora, ct);

        await using var transacao = await _context.Database.BeginTransactionAsync(ct);
        var contador = await ContadorAsync(usuario, dia, travar: true);
        var resultados = await EnviarLoteAsync(arquivos, email, contador, limite, agora, ct);
        await transacao.CommitAsync(ct);
        return resultados;
    }

    /// <summary>A linha do contador (criada com zero quando falta); travada no PostgreSQL.</summary>
    private async Task<DecEnvioDiario> ContadorAsync(string usuario, DateOnly dia, bool travar)
    {
        if (travar)
        {
            await _context.Database.ExecuteSqlRawAsync(
                "INSERT INTO dec_envio_diario (usuario, dia, quantidade) VALUES ({0}, {1}, 0) ON CONFLICT (usuario, dia) DO NOTHING",
                usuario, dia);
            var linhas = await _context.DecEnviosDiarios
                .FromSqlRaw("SELECT * FROM dec_envio_diario WHERE usuario = {0} AND dia = {1} FOR UPDATE", usuario, dia)
                .ToListAsync();
            return linhas.Single();
        }

        var contador = await _context.DecEnviosDiarios.FirstOrDefaultAsync(e => e.Usuario == usuario && e.Dia == dia);
        if (contador == null)
        {
            contador = new DecEnvioDiario { Usuario = usuario, Dia = dia, Quantidade = 0 };
            _context.DecEnviosDiarios.Add(contador);
        }
        return contador;
    }

    private async Task<List<DecEnvioResultado>> EnviarLoteAsync(IReadOnlyList<DecArquivoEnviado> arquivos, string email,
        DecEnvioDiario contador, int limite, DateTime agora, CancellationToken ct)
    {
        var resultados = new List<DecEnvioResultado>();
        foreach (var arquivo in arquivos)
        {
            var nome = DecTexto.SanearNomeArquivo(arquivo.Nome);
            var resultado = new DecEnvioResultado { NomeArquivo = nome };
            resultados.Add(resultado);

            // Sem ler o conteúdo: o formato pelo nome, o tamanho declarado e a vaga no limite
            var recusa = MotivoRecusa(nome, arquivo.Tamanho)
                ?? (contador.Quantidade >= limite ? MensagemLimite(limite) : null);
            if (recusa != null)
            {
                Recusado(resultado, recusa);
                continue;
            }

            // Lido só agora, e solto ao fim da volta (um binário por vez na memória)
            var conteudo = await arquivo.LerAsync(ct);
            recusa = MotivoRecusaConteudo(conteudo);
            if (recusa != null)
            {
                Recusado(resultado, recusa);
                continue;
            }

            var hash = Sha256(conteudo!);
            var existente = await _context.DecDocumentos.AsNoTracking()
                .Where(d => d.Sha256 == hash).Select(d => new { d.Id, d.NomeArquivo }).FirstOrDefaultAsync(ct);
            if (existente != null)
            {
                Duplicado(resultado, existente.Id, existente.NomeArquivo);
                continue;
            }

            var documento = new DecDocumento
            {
                NomeArquivo = nome,
                TamanhoBytes = conteudo!.LongLength,
                Sha256 = hash,
                Situacao = DecDominios.Situacao.Recebido,
                EnviadoPor = email,
                EnviadoEm = agora,
                AtualizadoEm = agora
            };
            _context.DecDocumentos.Add(documento);
            contador.Quantidade++;
            try
            {
                await _context.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (DecBanco.ViolacaoUnica(ex, DecBanco.IndiceSha256))
            {
                // Outra pessoa gravou o mesmo PDF no mesmo instante: duplicado só neste arquivo.
                // No PostgreSQL o EF desfaz até o ponto de salvamento do SaveChanges, e o lote segue.
                _context.Entry(documento).State = EntityState.Detached;
                contador.Quantidade--;
                var outro = await _context.DecDocumentos.AsNoTracking()
                    .Where(d => d.Sha256 == hash).Select(d => new { d.Id, d.NomeArquivo }).FirstOrDefaultAsync(ct);
                Duplicado(resultado, outro?.Id ?? 0, outro?.NomeArquivo ?? nome);
                continue;
            }

            try
            {
                _context.DecDocumentoArquivos.Add(new DecDocumentoArquivo { DocumentoId = documento.Id, Conteudo = conteudo });
                await _context.SaveChangesAsync(ct);
            }
            finally
            {
                // O binário não fica preso no contexto até o fim do lote
                foreach (var e in _context.ChangeTracker.Entries<DecDocumentoArquivo>().ToList()) e.State = EntityState.Detached;
            }

            resultado.Resultado = DecEnvioResultado.Aceito;
            resultado.DocumentoId = documento.Id;
        }
        // Lote sem aceito ainda grava a linha nova do contador (zero), sem efeito
        await _context.SaveChangesAsync(ct);
        return resultados;
    }

    private static void Recusado(DecEnvioResultado r, string mensagem)
    {
        r.Resultado = DecEnvioResultado.Recusado;
        r.Mensagem = mensagem;
    }

    /// <summary>Recusa pelo nome e pelo tamanho declarado (sem ler o conteúdo).</summary>
    public static string? MotivoRecusa(string nome, long tamanho)
    {
        if (!string.Equals(Path.GetExtension(nome), ".pdf", StringComparison.OrdinalIgnoreCase))
            return "Só arquivos PDF são aceitos.";
        if (tamanho > LimiteArquivoBytes)
            return "O arquivo passa de 25 MB.";
        return null;
    }

    /// <summary>Recusa pelo conteúdo lido.</summary>
    public static string? MotivoRecusaConteudo(byte[]? conteudo)
    {
        if (conteudo == null || conteudo.LongLength > LimiteArquivoBytes)
            return "O arquivo passa de 25 MB.";
        if (conteudo.Length == 0)
            return "O arquivo está vazio.";
        if (!DecExtratorPdf.TemAssinaturaPdf(conteudo))
            return "O arquivo não é um PDF válido.";
        return null;
    }

    public static string? MotivoRecusa(string nome, long tamanho, byte[]? conteudo) =>
        MotivoRecusa(nome, tamanho) ?? MotivoRecusaConteudo(conteudo);

    public static string Sha256(byte[] conteudo) => Convert.ToHexString(SHA256.HashData(conteudo)).ToLowerInvariant();

    private static DecEnvioResultado Duplicado(DecEnvioResultado r, long id, string nome)
    {
        r.Resultado = DecEnvioResultado.Duplicado;
        r.DocumentoExistenteId = id;
        r.Mensagem = $"Este PDF já foi enviado, com o mesmo conteúdo: \"{nome}\".";
        return r;
    }

    // ── Leitura ──

    public async Task<DecPaginaDocumentos> ListarAsync(DecDocumentosConsulta consulta)
    {
        var tamanho = consulta.Tamanho < 1 ? 20 : Math.Min(consulta.Tamanho, 100);
        var pagina = Math.Clamp(consulta.Pagina, 1, int.MaxValue / tamanho);

        var contagens = DecDominios.Situacao.Todas.ToDictionary(s => s, _ => 0);
        foreach (var c in await _context.DecDocumentos.GroupBy(d => d.Situacao).Select(g => new { g.Key, Total = g.Count() }).ToListAsync())
            contagens[c.Key] = c.Total;

        var consultaDb = _context.DecDocumentos.AsNoTracking();
        var situacoes = (consulta.Situacao ?? new List<string>())
            .SelectMany(s => s.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Distinct().ToList();
        // Situação fora do domínio não vira "todas" em silêncio: não acha nada
        if (situacoes.Count > 0) consultaDb = consultaDb.Where(d => situacoes.Contains(d.Situacao));

        var linhas = await consultaDb
            .OrderByDescending(d => d.AtualizadoEm).ThenByDescending(d => d.Id)
            .Select(d => new
            {
                d.Id, d.NomeArquivo, d.Situacao, d.Mensagem, d.ProcessoId, d.Numero, d.Data, d.EnviadoPor, d.EnviadoEm, d.AtualizadoEm,
                ProcessoNumero = d.Processo != null ? d.Processo.Numero : null,
                OrgaoSigla = d.Processo != null ? d.Processo.OrgaoSigla : null,
                Tipo = d.Tipo != null ? d.Tipo.Nome : null
            })
            .ToListAsync();

        // Busca sem caixa e sem acento, em memória (a lista não arrasta binário nem texto)
        var chave = DecTexto.Normalizar(consulta.Busca);
        if (chave.Length > 0)
            linhas = linhas.Where(l => DecTexto.Normalizar(
                $"{l.NomeArquivo} {l.Numero} {l.ProcessoNumero} {l.OrgaoSigla} {l.Tipo} {l.EnviadoPor}").Contains(chave)).ToList();

        return new DecPaginaDocumentos
        {
            Total = linhas.Count,
            Contagens = contagens,
            Itens = linhas.Skip((pagina - 1) * tamanho).Take(tamanho).Select(l => new DecDocumentoResumo
            {
                Id = l.Id,
                NomeArquivo = l.NomeArquivo,
                Situacao = l.Situacao,
                Mensagem = l.Mensagem,
                ProcessoId = l.ProcessoId,
                ProcessoNumero = l.ProcessoNumero,
                OrgaoSigla = l.OrgaoSigla,
                Tipo = l.Tipo,
                Numero = l.Numero,
                Data = l.Data,
                EnviadoPor = l.EnviadoPor,
                EnviadoEm = l.EnviadoEm,
                AtualizadoEm = l.AtualizadoEm
            }).ToList()
        };
    }

    public async Task<DecDocumentoResponse> ObterAsync(long id)
    {
        var d = await _context.DecDocumentos.AsNoTracking()
            .Include(x => x.Processo).Include(x => x.Tipo).Include(x => x.Desfechos)
            .FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new ApiException(ErrorCode.DecNaoEncontrado, "Documento não encontrado.");

        var sugestao = DecMapa.Sugestao(d.Sugestao);
        var r = DecMapa.Preencher(new DecDocumentoResponse(), d, d.Processo);
        r.Importado = d.Importado;
        r.TamanhoBytes = d.TamanhoBytes ?? 0;
        r.Sha256 = d.Sha256 ?? string.Empty;
        r.TipoId = d.TipoId;
        r.Sessao = d.Sessao;
        r.Unidade = d.Unidade;
        r.DesfechoIds = d.Desfechos.OrderBy(x => x.Ordem).Select(x => x.TermoId).ToList();
        r.Resumo = d.Resumo;
        r.Pontos = DecMapa.Lista(d.Pontos);
        r.Detalhe = DecDetalheRegras.Ler(d.Detalhe);
        r.Sugestao = sugestao;
        r.TermosForaDoVocabulario = DecMapa.Lista(d.TermosForaDoVocabulario);
        r.LeituraParcial = d.LeituraParcial;
        r.ModeloIa = d.ModeloIa;
        r.LidoEm = d.LidoEm;
        r.TrechoSigilo = d.TrechoSigilo;
        r.SigiloLiberadoPor = d.SigiloLiberadoPor;
        r.SigiloLiberadoEm = d.SigiloLiberadoEm;
        r.PublicadoPor = d.PublicadoPor;
        r.PublicadoEm = d.PublicadoEm;
        r.ProcessoSugeridoId = await ProcessoSugeridoAsync(d.NumeroProcessoTexto, sugestao?.Processo);
        return r;
    }

    /// <summary>Processo cadastrado cujo número (só os dígitos) bate com o achado no texto ou com o da IA.</summary>
    private async Task<long?> ProcessoSugeridoAsync(params string?[] numeros)
    {
        var chaves = numeros.Select(DecTexto.DigitosDoNumero).Where(n => n.Length >= 10).Distinct().ToList();
        if (chaves.Count == 0) return null;
        var processos = await _context.DecProcessos.AsNoTracking().Select(p => new { p.Id, p.Numero }).ToListAsync();
        foreach (var chave in chaves)
        {
            var achado = processos.FirstOrDefault(p => DecTexto.DigitosDoNumero(p.Numero) == chave);
            if (achado != null) return achado.Id;
        }
        return null;
    }

    /// <summary>Nome, SHA-256 e tamanho do PDF (404 sem documento, fora do publicado quando pedido, ou sem o binário).</summary>
    public async Task<DecPdfInfo> InfoPdfAsync(long id, bool somentePublicado, CancellationToken ct = default)
    {
        var d = await _context.DecDocumentos.AsNoTracking()
            .Where(x => x.Id == id).Select(x => new { x.NomeArquivo, x.Situacao, x.Sha256, x.TamanhoBytes }).FirstOrDefaultAsync(ct);
        if (d == null || (somentePublicado && d.Situacao != DecDominios.Situacao.Publicado))
            throw new ApiException(ErrorCode.DecNaoEncontrado, "Documento não encontrado.");
        if (d.Sha256 == null || d.TamanhoBytes == null || !await _context.DecDocumentoArquivos.AnyAsync(a => a.DocumentoId == id, ct))
            throw new ApiException(ErrorCode.DecNaoEncontrado, "O PDF deste documento ainda não chegou.");
        return new DecPdfInfo(d.NomeArquivo, d.Sha256, d.TamanhoBytes.Value);
    }

    /// <summary>
    /// Copia o PDF para o destino. No PostgreSQL, por stream do bytea (SequentialAccess +
    /// GetStream), sem montar o binário inteiro na memória; no InMemory dos testes, os bytes.
    /// </summary>
    public async Task CopiarPdfAsync(long id, Stream destino, CancellationToken ct = default)
    {
        if (!_context.Database.IsNpgsql())
        {
            var bytes = await _context.DecDocumentoArquivos.AsNoTracking()
                .Where(a => a.DocumentoId == id).Select(a => a.Conteudo).FirstOrDefaultAsync(ct)
                ?? throw new ApiException(ErrorCode.DecNaoEncontrado, "O PDF deste documento ainda não chegou.");
            await destino.WriteAsync(bytes, ct);
            return;
        }

        await _context.Database.OpenConnectionAsync(ct);
        try
        {
            await using var comando = _context.Database.GetDbConnection().CreateCommand();
            comando.CommandText = "SELECT conteudo FROM dec_documento_arquivo WHERE documento_id = @id";
            var parametro = comando.CreateParameter();
            parametro.ParameterName = "id";
            parametro.Value = id;
            comando.Parameters.Add(parametro);
            await using var leitor = await comando.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
            if (!await leitor.ReadAsync(ct))
                throw new ApiException(ErrorCode.DecNaoEncontrado, "O PDF deste documento ainda não chegou.");
            await using var origem = leitor.GetStream(0);
            await origem.CopyToAsync(destino, 81920, ct);
        }
        finally
        {
            await _context.Database.CloseConnectionAsync();
        }
    }

    // ── Conferência ──

    public async Task<DecDocumentoResponse> SalvarAsync(long id, DecDocumentoForm form, string email, bool publicar)
    {
        var d = await _context.DecDocumentos.Include(x => x.Desfechos).FirstOrDefaultAsync(x => x.Id == id)
            ?? throw new ApiException(ErrorCode.DecNaoEncontrado, "Documento não encontrado.");

        if (!DecDominios.Situacao.Editaveis.Contains(d.Situacao))
            throw new ApiException(ErrorCode.DecSituacaoInvalida, d.Situacao switch
            {
                DecDominios.Situacao.RetidoSigilo => "O documento está retido pela barreira de sigilo. Libere a leitura ou exclua o documento.",
                DecDominios.Situacao.AguardandoPdf => "O PDF deste documento ainda não chegou.",
                _ => "O documento ainda está na fila de leitura. Espere a leitura terminar."
            });

        if (form.ProcessoId != null && form.NovoProcesso != null)
            throw new ApiException(ErrorCode.DecDadosInvalidos, "Escolha um processo existente ou crie um novo, não os dois.");

        // Formulário do documento
        if (form.TipoId != null) await _processos.GarantirTermosAsync(new[] { form.TipoId.Value }, DecDominios.Lista.Tipos, "tipo de documento");
        var desfechos = (form.DesfechoIds ?? new List<long>()).Distinct().ToList();
        await _processos.GarantirTermosAsync(desfechos, DecDominios.Lista.Desfechos, "desfecho");
        var pontos = (form.Pontos ?? new List<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToList();
        if (pontos.Count > DecLeituraIa.MaxPontos)
            throw new ApiException(ErrorCode.DecDadosInvalidos, $"Use até {DecLeituraIa.MaxPontos} pontos.");
        if (pontos.Any(p => p.Length > TamanhoPonto))
            throw new ApiException(ErrorCode.DecDadosInvalidos, $"Cada ponto tem até {TamanhoPonto} caracteres.");
        // Detalhe nulo no corpo não mexe (o front antigo não o manda); tudo vazio tira
        var detalhe = form.Detalhe == null ? null : DecDetalheRegras.Normalizar(form.Detalhe);

        d.TipoId = form.TipoId;
        d.Numero = Opcional(form.Numero, TamanhoNumero, "O número do documento");
        d.Data = form.Data;
        d.Sessao = Opcional(form.Sessao, TamanhoSessao, "A sessão");
        d.Unidade = Opcional(form.Unidade, TamanhoUnidade, "A unidade");
        d.Resumo = Opcional(form.Resumo, TamanhoResumo, "O resumo");
        d.Pontos = DecMapa.Lista(pontos);
        if (form.Detalhe != null) d.Detalhe = DecDetalheRegras.Gravar(detalhe);
        d.Desfechos.RemoveAll(x => !desfechos.Contains(x.TermoId));
        for (var i = 0; i < desfechos.Count; i++)
        {
            var existente = d.Desfechos.FirstOrDefault(x => x.TermoId == desfechos[i]);
            if (existente == null) d.Desfechos.Add(new DecDocumentoDesfecho { DocumentoId = d.Id, TermoId = desfechos[i], Ordem = i });
            else existente.Ordem = i;
        }

        // Processo: existente, novo ou nenhum (rascunho)
        DecProcesso? processo = null;
        if (form.ProcessoId != null)
        {
            processo = await _context.DecProcessos.Include(p => p.Termos).ThenInclude(t => t.Termo)
                .FirstOrDefaultAsync(p => p.Id == form.ProcessoId)
                ?? throw new ApiException(ErrorCode.DecDadosInvalidos, "O processo escolhido não existe mais. Atualize a tela.");
            d.ProcessoId = processo.Id;
        }
        else if (form.NovoProcesso != null)
        {
            processo = await _processos.NovoAsync(form.NovoProcesso, email);
            d.Processo = processo;
        }
        else
        {
            d.ProcessoId = null;
            d.Processo = null;
        }

        // O ajuste do processo (situação, tecnologias e temas) só vale ao publicar ou em documento
        // já publicado: num rascunho é ignorado (o front manda de novo ao publicar), para que o
        // rascunho de um documento não mude o processo que já aparece na página pública
        var valeComoPublicado = publicar || d.Situacao == DecDominios.Situacao.Publicado;
        if (valeComoPublicado && form.Processo != null && processo != null)
            await AjustarProcessoAsync(processo, form.Processo, email);

        var agora = DateTime.UtcNow;
        var sugestao = DecMapa.Sugestao(d.Sugestao);
        var temIndicios = sugestao?.IndiciosSigilo.Count > 0;
        if (form.ConferiIndiciosSigilo && temIndicios) d.IndiciosConferidos = true;

        if (valeComoPublicado)
        {
            // O documento importado do índice antigo já foi publicado lá, e parte dele não tem
            // tipo ou data: para ele só o processo e o resumo são exigidos
            var falta = new List<string>();
            if (processo == null) falta.Add("o processo");
            if (d.TipoId == null && !d.Importado) falta.Add("o tipo");
            if (d.Data == null && !d.Importado) falta.Add("a data");
            if (d.Resumo == null) falta.Add("o resumo");
            if (falta.Count > 0)
                throw new ApiException(ErrorCode.DecPublicacaoIncompleta, "Para publicar, informe " + Juntar(falta) + ".");
            if (temIndicios && !d.IndiciosConferidos)
                throw new ApiException(ErrorCode.DecPublicacaoIncompleta,
                    "A IA apontou indício de sigilo. Confira o trecho e marque \"Conferi o indício\" antes de publicar.");
        }

        if (publicar)
        {
            d.Situacao = DecDominios.Situacao.Publicado;
            d.PublicadoPor = email;
            d.PublicadoEm = agora;
            d.Mensagem = null;
        }
        d.AtualizadoEm = agora;
        await _context.SaveChangesAsync();
        return await ObterAsync(id);
    }

    private async Task AjustarProcessoAsync(DecProcesso processo, DecAjusteProcesso ajuste, string email)
    {
        if (ajuste.Situacao != null)
            processo.Situacao = Opcional(ajuste.Situacao, 1000, "A situação do processo");

        if (ajuste.TecnologiaIds != null || ajuste.TemaIds != null)
        {
            // Lista nula mantém a do processo
            var ids = processo.Termos.OrderBy(t => t.Ordem).Select(t => t.TermoId).ToList();
            var listas = await _context.DecVocabulario.AsNoTracking().Where(v => ids.Contains(v.Id))
                .ToDictionaryAsync(v => v.Id, v => v.Lista);
            var tecnologias = ajuste.TecnologiaIds?.Distinct().ToList()
                ?? ids.Where(i => listas.GetValueOrDefault(i) == DecDominios.Lista.Tecnologias).ToList();
            var temas = ajuste.TemaIds?.Distinct().ToList()
                ?? ids.Where(i => listas.GetValueOrDefault(i) == DecDominios.Lista.Temas).ToList();
            await _processos.GarantirTermosAsync(tecnologias, DecDominios.Lista.Tecnologias, "tecnologia");
            await _processos.GarantirTermosAsync(temas, DecDominios.Lista.Temas, "tema");
            DecProcessoService.DefinirTermos(processo, tecnologias.Concat(temas).ToList());
        }

        processo.AlteradoEm = DateTime.UtcNow;
        processo.AlteradoPor = email;
    }

    public async Task<DecDocumentoResponse> DespublicarAsync(long id)
    {
        var d = await CarregarAsync(id);
        if (d.Situacao != DecDominios.Situacao.Publicado)
            throw new ApiException(ErrorCode.DecSituacaoInvalida, "O documento não está publicado.");
        d.Situacao = DecDominios.Situacao.Despublicado;
        d.AtualizadoEm = DateTime.UtcNow;
        await _context.SaveChangesAsync();
        return await ObterAsync(id);
    }

    public async Task<DecDocumentoResponse> LerDeNovoAsync(long id)
    {
        var d = await CarregarAsync(id);
        var recusa = d.Situacao switch
        {
            DecDominios.Situacao.Publicado => "O documento está publicado. Despublique antes de ler de novo.",
            DecDominios.Situacao.Lendo => "A leitura do documento já está em andamento.",
            DecDominios.Situacao.AguardandoPdf => "O PDF deste documento ainda não chegou.",
            _ => null
        };
        if (recusa != null) throw new ApiException(ErrorCode.DecSituacaoInvalida, recusa);
        VoltarParaFila(d);
        await _context.SaveChangesAsync();
        return await ObterAsync(id);
    }

    public async Task<DecDocumentoResponse> LiberarSigiloAsync(long id, string email)
    {
        var d = await CarregarAsync(id);
        if (d.Situacao != DecDominios.Situacao.RetidoSigilo)
            throw new ApiException(ErrorCode.DecSituacaoInvalida, "O documento não está retido pela barreira de sigilo.");
        d.SigiloLiberadoPor = email;
        d.SigiloLiberadoEm = DateTime.UtcNow;
        VoltarParaFila(d);
        await _context.SaveChangesAsync();
        return await ObterAsync(id);
    }

    private static void VoltarParaFila(DecDocumento d)
    {
        d.Situacao = DecDominios.Situacao.Recebido;
        d.Mensagem = null;
        d.Tentativas = 0;
        d.ProximaTentativaEm = null;
        d.BloqueadoAte = null;
        d.AtualizadoEm = DateTime.UtcNow;
    }

    public async Task ExcluirAsync(long id)
    {
        var d = await CarregarAsync(id);
        if (d.Situacao == DecDominios.Situacao.Publicado)
            throw new ApiException(ErrorCode.DecSituacaoInvalida, "O documento está publicado. Despublique antes de excluir.");

        // O binário e o texto saem junto (o banco também apaga em cascata), sem carregar o blob
        if (await _context.DecDocumentoArquivos.AnyAsync(a => a.DocumentoId == id))
            _context.DecDocumentoArquivos.Remove(new DecDocumentoArquivo { DocumentoId = id });
        if (await _context.DecDocumentoTextos.AnyAsync(a => a.DocumentoId == id))
            _context.DecDocumentoTextos.Remove(new DecDocumentoTexto { DocumentoId = id });
        _context.DecDocumentos.Remove(d);
        await _context.SaveChangesAsync();
    }

    private async Task<DecDocumento> CarregarAsync(long id) =>
        await _context.DecDocumentos.FirstOrDefaultAsync(x => x.Id == id)
        ?? throw new ApiException(ErrorCode.DecNaoEncontrado, "Documento não encontrado.");

    // ── Situação do módulo ──

    public async Task<DecSituacaoModulo> SituacaoAsync(string? email)
    {
        var ia = _opcoes.CurrentValue.Ia;
        var r = new DecSituacaoModulo
        {
            IaConfigurada = ia.Configurada,
            Modelo = ia.Configurada ? ia.Modelo : null,
            LimiteDiario = LimiteDiario,
            EnviosRestantesHoje = LimiteDiario
        };
        try
        {
            r.PaginaPublicaAtualizadaEm = await AtualizadoEmAsync(_context);
            if (email != null)
            {
                r.EnviosHoje = await EnviosHojeAsync(email);
                r.EnviosRestantesHoje = Math.Max(0, r.LimiteDiario - r.EnviosHoje);
            }
        }
        catch (Exception ex) when (DecBanco.TabelaAusente(ex))
        {
            // Intervalo do deploy: a situação da IA ainda vale
        }
        return r;
    }

    /// <summary>Dia (de Brasília) da publicação mais recente entre os publicados.</summary>
    public static async Task<DateOnly?> AtualizadoEmAsync(AppDbContext context)
    {
        var ultima = await context.DecDocumentos.AsNoTracking()
            .Where(d => d.Situacao == DecDominios.Situacao.Publicado && d.PublicadoEm != null)
            .MaxAsync(d => d.PublicadoEm);
        return ultima == null ? null : DateOnly.FromDateTime(DateTimeHelper.ToBrasilia(ultima.Value));
    }

    private static string? Opcional(string? valor, int limite, string nome)
    {
        var v = string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
        if (v?.Length > limite) throw new ApiException(ErrorCode.DecDadosInvalidos, $"{nome} tem até {limite} caracteres.");
        return v;
    }

    private static string Juntar(List<string> itens) =>
        itens.Count == 1 ? itens[0] : string.Join(", ", itens.Take(itens.Count - 1)) + " e " + itens[^1];
}
