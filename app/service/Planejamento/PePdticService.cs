using System.Globalization;
using api.Common;
using api.Planejamento;
using app.Auth;
using demanda_service.Helpers;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Pgia;
using Models.Planejamento;
using service.Interface;

namespace service.Planejamento;

/// <summary>
/// A situação dos passos com o que o envio ao CGTIC usa a mais (E7): o que falta em cada passo
/// pendente ou em atenção, em linguagem simples, e a trilha e a análise usadas no cálculo.
/// </summary>
public sealed class PeSituacaoDetalhada
{
    public required PePdticSituacaoResponse Resposta { get; init; }

    // Passo (id) → o que falta nele (passos pendentes e em atenção)
    public required Dictionary<long, string> OQueFalta { get; init; }

    public required PeTrilhaOrgao Trilha { get; init; }

    public required PeAnaliseDono Analise { get; init; }

    // Os ciclos que valem para o PDTIC (os gravados e o plano da periodicidade, sem gravar); vazio
    // antes da publicação e sem o acompanhamento ligado (a conformidade da E8 confere os atrasados)
    public List<PeCiclo> Ciclos { get; init; } = new();
}

/// <summary>
/// O PDTIC de cada órgão (E4 e E7): abrir (um ciclo por vez), ler, listar os atuais (papéis
/// globais), as versões do órgão, a situação de cada passo da trilha com os avisos do guia, o
/// "não se aplica", a conferência dos temas das ações (incisos V, VI e IX) e os sistemas de IA
/// do PGIA (inciso VIII, só leitura). Os registros das seções ficam no motor
/// (PeRegistroService, dono PDTIC); os comentários saíram em 2026-12-03 (a tabela pe_comentario
/// ficou no banco, sem uso); o caminho da aprovação (enviar, publicar, encerrar, revisar e registrar fora do sistema), no
/// PePdticAprovacaoService.
/// <list type="bullet">
/// <item>Situação do passo, nesta ordem (desde 2026-12-03 sem a atenção por comentário):
/// "nao_se_aplica" quando o órgão marcou (e a marca ainda vale); "externo" nas etapas 1 a 3 do PDTIC
/// registrado fora do sistema (menos 3.3 e 3.9); "aguardando" nas etapas 4 a 7 antes da
/// publicação; senão, pelo tipo: dados e conferência de temas (feito ou pendente pelos
/// obrigatórios), documento (feito com um PDF gerado), aprovação (feito com a decisão
/// tomada; devolvido pende com aviso), envio (feito depois do envio), deliberação (aguardando
/// o CGTIC, atenção na devolução, feito depois da aprovação), publicação (aguardando a
/// aprovação, pendente em aprovado, feito depois da publicação) e monitoramento (contínuo até
/// a rodada B).</item>
/// <item>Próximo passo: o primeiro atrasado, senão o primeiro em atenção, senão o primeiro
/// pendente, na ordem da trilha; na revisão que ninguém mexeu ainda, o primeiro passo da etapa
/// 2; encerrado e substituído não recomendam nada.</item>
/// <item>Avisos (não bloqueiam): fraqueza da SWOT sem necessidade ligada e ameaça sem risco
/// ligado (no passo da SWOT), equipe de elaboração só de TIC (no passo da equipe), decisão
/// "devolvido" nos passos de aprovação e a devolução do CGTIC (no passo da deliberação).</item>
/// </list>
/// </summary>
public partial class PePdticService : IPePdticService
{
    private const int TamanhoPaginaPadrao = 20;
    private const int TamanhoPaginaMaximo = 100;
    private const int MaximoJustificativa = 1000;

    public const string MotivoExterno = "Feito fora do sistema";
    public const string MotivoAntesDaPublicacao = "Disponível depois da publicação do PDTIC";
    public const string MotivoAntesDaAprovacao = "Disponível depois da aprovação do CGTIC";
    public const string AvisoDevolvido = "Devolvido: ajuste e registre a nova decisão.";
    public const string MotivoSemAvaliacao = "Abra uma avaliação intermediária quando o comitê pedir";

    /// <summary>O motivo do monitoramento sem ciclo porque a vigência terminou antes do começo do acompanhamento (C37).</summary>
    public static string MotivoVigenciaTerminada(DateOnly fim) =>
        $"A vigência terminou em {PeCiclos.Data(fim)}, antes do acompanhamento no sistema: não há ciclo de monitoramento a registrar";

    private readonly AppDbContext _context;
    private readonly IPeRegistroService _registros;
    private readonly IPePermissionService _permissoes;

    public PePdticService(AppDbContext context, IPeRegistroService registros, IPePermissionService permissoes)
    {
        _context = context;
        _registros = registros;
        _permissoes = permissoes;
    }

    // ── PDTIC ───────────────────────────────────────────────────────────────

    public async Task<PePdticResponse?> AtualAsync(long? orgaoId, PeUserContext ctx)
    {
        var alvo = OrgaoAlvo(orgaoId, ctx);
        var atuais = await _context.PePdtics.AsNoTracking()
            .Where(p => p.OrgaoId == alvo && !PeDominios.SituacaoPdtic.Encerradas.Contains(p.Situacao))
            .OrderByDescending(p => p.Id)
            .ToListAsync();
        // A versão em elaboração (a revisão, quando há uma), senão a vigente
        var pdtic = atuais.FirstOrDefault(p => PeDominios.SituacaoPdtic.DaElaboracao.Contains(p.Situacao)) ?? atuais.FirstOrDefault();
        return pdtic == null ? null : await RespostaAsync(pdtic, ctx);
    }

    public async Task<List<PePdticResponse>> VersoesAsync(long? orgaoId, PeUserContext ctx)
    {
        var alvo = OrgaoAlvo(orgaoId, ctx);
        var pdtics = await _context.PePdtics.AsNoTracking()
            .Where(p => p.OrgaoId == alvo)
            .OrderByDescending(p => p.Id)
            .ToListAsync();
        if (pdtics.Count == 0) return new List<PePdticResponse>();
        var orgao = await _context.PgiaOrgaos.AsNoTracking().FirstAsync(o => o.Id == alvo);
        return await RespostasAsync<PePdticResponse>(pdtics.Select(p => (Pdtic: p, Orgao: orgao)).ToList(), ctx);
    }

    public async Task<PePdticResponse> ObterAsync(long id, PeUserContext ctx) =>
        await RespostaAsync(await LerAsync(_context, _permissoes, id, ctx), ctx);

    public async Task<PePdticResponse> ResponderAsync(long id, PeUserContext ctx) =>
        await RespostaAsync(await _context.PePdtics.AsNoTracking().FirstAsync(p => p.Id == id), ctx);

    public async Task<PePdticResponse> AbrirAsync(PePdticCriarDTO dto, PeUserContext ctx)
    {
        var orgaoId = OrgaoParaCriar(dto.OrgaoId, ctx, "Quem abre o PDTIC é a equipe do PDTIC do órgão.", "Você só abre o PDTIC do seu próprio órgão.");

        var orgao = await _context.PgiaOrgaos.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orgaoId && o.Ativo)
            ?? throw new ApiException(ErrorCode.PeOrgaoNaoEncontrado, "Órgão não encontrado ou desativado.");

        var anteriores = await _context.PePdtics.AsNoTracking()
            .Where(p => p.OrgaoId == orgaoId)
            .OrderByDescending(p => p.Id)
            .ToListAsync();
        if (anteriores.FirstOrDefault(p => !PeDominios.SituacaoPdtic.Encerradas.Contains(p.Situacao)) is { } atual)
            throw JaTemAtual(atual);

        var agora = DateTime.UtcNow;
        var pdtic = new PePdtic
        {
            OrgaoId = orgao.Id,
            Versao = anteriores.Count == 0 ? "1.0" : PePeticService.ProximaVersao(anteriores.Select(p => p.Versao)),
            Situacao = PeDominios.SituacaoPdtic.EmElaboracao,
            AnteriorId = anteriores.FirstOrDefault()?.Id,
            CriadoEm = agora,
            CriadoPor = ctx.Email
        };

        // O PDTIC e os princípios do art. 4º (as sugestões do passo 1.8, F2) numa transação: a
        // sequência dos códigos precisa do id do PDTIC, então são duas gravações
        await using var transacao = _context.Database.IsRelational() ? await _context.Database.BeginTransactionAsync() : null;
        _context.PePdtics.Add(pdtic);
        await _context.SaveChangesAsync();
        await _registros.SugerirPrincipiosDoArt4Async(pdtic, ctx);
        if (transacao != null) await transacao.CommitAsync();
        return await RespostaAsync(pdtic, ctx);
    }

    /// <summary>
    /// O órgão de um PDTIC novo (abrir ou registrar fora do sistema): a equipe do órgão, o
    /// próprio; o admin geral, o informado (ou o dele). Os outros papéis recebem 403.
    /// </summary>
    internal static long OrgaoParaCriar(long? informado, PeUserContext ctx, string soAEquipe, string soOProprio)
    {
        if (ctx.EhAdminGeral)
            return informado ?? ctx.OrgaoId ?? throw new ApiException(ErrorCode.PeOrgaoObrigatorio, "Escolha o órgão do PDTIC.");
        if (ctx.Papel != PapeisPlanejamento.Orgao) throw new ApiException(ErrorCode.PeSemPermissao, soAEquipe);
        var proprio = ctx.OrgaoId ?? throw SemOrgao();
        if (informado != null && informado != proprio) throw new ApiException(ErrorCode.PeSemPermissao, soOProprio);
        return proprio;
    }

    /// <summary>409 de quem tenta abrir (ou registrar) um PDTIC com outro em andamento no órgão.</summary>
    internal static ApiException JaTemAtual(PePdtic atual) => new(ErrorCode.PePdticJaExiste,
        PeDominios.SituacaoPdtic.Vigentes.Contains(atual.Situacao)
            ? $"O órgão já tem o PDTIC {atual.Versao} {PeDominios.SituacaoPdtic.RotuloMinusculo(atual.Situacao)}. "
              + "Para mudar o plano, abra uma revisão; um PDTIC novo só depois de encerrar este."
            : $"O órgão já tem um PDTIC em andamento (versão {atual.Versao}, {PeDominios.SituacaoPdtic.RotuloMinusculo(atual.Situacao)}). Continue por ele.");

    public async Task<PagedResponse<PePdticListaItemResponse>> ListarAsync(PePdticConsulta consulta, PeUserContext ctx)
    {
        if (!_permissoes.PodeVerConsolidado(ctx))
            throw new ApiException(ErrorCode.PeSemPermissao, "A lista dos PDTICs de todos os órgãos é da SGDI, da Secretaria do CGTIC e do administrador do módulo.");

        var pageSize = consulta.PageSize < 1 ? TamanhoPaginaPadrao : Math.Min(consulta.PageSize, TamanhoPaginaMaximo);
        var page = Math.Clamp(consulta.Page, 1, int.MaxValue / pageSize);

        var query = from p in _context.PePdtics.AsNoTracking()
                    join o in _context.PgiaOrgaos.AsNoTracking() on p.OrgaoId equals o.Id
                    select new { Pdtic = p, Orgao = o };
        if (string.IsNullOrWhiteSpace(consulta.Situacao))
        {
            // Sem filtro, os atuais (os encerrados e os substituídos só com o filtro deles)
            query = query.Where(x => !PeDominios.SituacaoPdtic.Encerradas.Contains(x.Pdtic.Situacao));
        }
        else
        {
            // Fora do domínio: lista vazia, nunca "todos" em silêncio. Encerrado e substituído
            // também valem (F2: antes a lista cortava os dois antes do filtro e voltava vazia)
            var situacao = consulta.Situacao.Trim();
            query = PeDominios.SituacaoPdtic.Todas.Contains(situacao)
                ? query.Where(x => x.Pdtic.Situacao == situacao)
                : query.Where(x => false);
        }
        if (!string.IsNullOrWhiteSpace(consulta.Filtro))
        {
            // ToLower().Contains() vale no Npgsql e no InMemory
            var filtro = consulta.Filtro.Trim().ToLower();
            query = query.Where(x => x.Orgao.Sigla.ToLower().Contains(filtro) || x.Orgao.Nome.ToLower().Contains(filtro));
        }

        var total = await query.CountAsync();
        var linhas = await query
            .OrderBy(x => x.Orgao.Sigla).ThenBy(x => x.Orgao.Nome).ThenBy(x => x.Pdtic.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var itens = await RespostasAsync<PePdticListaItemResponse>(linhas.Select(l => (l.Pdtic, l.Orgao)).ToList(), ctx);
        await PreencherNiveisAlcancadosAsync(itens, linhas.Select(l => l.Pdtic).ToList());
        return new PagedResponse<PePdticListaItemResponse>(itens, total, page, pageSize);
    }

    /// <summary>
    /// O nível que cada PDTIC da página alcançou (F3), pela régua do nível alcançado, nos dois modos:
    /// uma leitura do modelo e uma da situação para a página inteira (o lote dos painéis), sem
    /// consulta por item. Fica nulo sem nível alcançado e no PDTIC registrado fora do sistema (que não
    /// é calculado nem entra na leitura).
    /// </summary>
    private async Task PreencherNiveisAlcancadosAsync(List<PePdticListaItemResponse> itens, IReadOnlyList<PePdtic> pdtics)
    {
        var calculados = pdtics.Where(p => !p.RegistradoExternamente).ToDictionary(p => p.Id);
        if (calculados.Count == 0) return;
        var dados = await PeModeloDados.CarregarAsync(_context);
        var leitura = await PeLeituraDaSituacao.CarregarAsync(_context, calculados.Keys.ToList(), dados.Acompanhamento.Ativo,
            naoSeAplicaAtivo: dados.NaoSeAplicaItensAtivo);
        foreach (var item in itens)
        {
            if (!calculados.TryGetValue(item.Id, out var pdtic) || PeNivelAlcancado.Alcancado(pdtic, dados, leitura) is not { } nivel)
                continue;
            item.NivelAlcancadoId = nivel.Id;
            item.NivelAlcancadoNome = nivel.Nome;
        }
    }

    // ── Situação dos passos ─────────────────────────────────────────────────

    public async Task<PePdticSituacaoResponse> SituacaoAsync(long id, PeUserContext ctx)
    {
        var pdtic = await LerAsync(_context, _permissoes, id, ctx);
        var trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
        return (await DetalharSituacaoAsync(pdtic, trilha, ctx)).Resposta;
    }

    /// <summary>A situação de cada passo visível da trilha do órgão (sem conferir quem lê; com ctx, o PodeEditar de cada passo).</summary>
    public async Task<PePdticSituacaoResponse> CalcularSituacaoAsync(PePdtic pdtic, PeTrilhaOrgao trilha, PeUserContext? ctx = null) =>
        (await DetalharSituacaoAsync(pdtic, trilha, ctx)).Resposta;

    public async Task<PeSituacaoDetalhada> DetalharSituacaoAsync(PePdtic pdtic, PeTrilhaOrgao trilha, PeUserContext? ctx = null)
    {
        // As regras próprias do PDTIC (o registrado fora do sistema dispensa ligações) valem na trilha
        if (trilha.AjustadaParaPdtic != pdtic.Id)
        {
            if (trilha.AjustadaParaPdtic != null || pdtic.RegistradoExternamente) trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
            else trilha.AjustarAoPdtic(pdtic);
        }

        // O mesmo caminho da situação de vários PDTICs de uma vez (E8), com uma lista de um
        var leitura = await PeLeituraDaSituacao.CarregarAsync(_context, new[] { pdtic.Id }, trilha.Dados.Acompanhamento.Ativo,
            trilha.Dados.ModoNiveis.Ativo, trilha.Dados.NaoSeAplicaItensAtivo);
        return Detalhar(pdtic, trilha, leitura, ctx != null && _permissoes.PodeEditarPdtic(ctx, pdtic.OrgaoId));
    }

    /// <summary>
    /// A situação de cada passo com tudo já lido (<see cref="PeLeituraDaSituacao"/>): o PDTIC, a
    /// trilha do órgão já ajustada a ele (<see cref="PeTrilhaOrgao.AjustarAoPdtic"/>) e se quem chama
    /// tem o papel de editar (o PodeEditar de cada passo). Não lê o banco: o painel e a conformidade
    /// da SGDI (E8) calculam aqui a situação de todos os órgãos, depois de ler tudo de uma vez.
    /// </summary>
    internal static PeSituacaoDetalhada Detalhar(PePdtic pdtic, PeTrilhaOrgao trilha, PeLeituraDaSituacao leitura, bool papelEdita)
    {
        var marcas = leitura.Marcas(pdtic.Id);
        // O "não se aplica" de seção e de campo (2026-12-03): a seção marcada não pede nada e o campo
        // marcado não é exigido, na situação, no envio e na régua do nível
        var naoSeAplica = PeNaoSeAplicaItens.Validas(leitura.NaoSeAplicaItens(pdtic.Id), trilha);
        var analise = leitura.Analisar(pdtic.Id, PeNaoSeAplicaItens.Aplicar(trilha.SecoesMontadas(), naoSeAplica));
        var porSecao = analise.Secoes.ToDictionary(s => s.Secao.Secao.Id);

        // Acompanhamento (E7, rodada B; com a versão 6 do modelo inicial carregada): os ciclos (os
        // de monitoramento pelo plano da periodicidade, sem gravar), a avaliação intermediária mais
        // recente (as seções da avaliação são analisadas nela) e a espera da etapa 7
        var acompanhamento = trilha.Dados.Acompanhamento;
        var ciclos = acompanhamento.Ativo
            ? leitura.CiclosEfetivos(pdtic, trilha, analise)
            : new List<PeCiclo>();
        var avaliacao = ciclos.Where(c => c.Tipo == PeDominios.TipoCiclo.Avaliacao).OrderByDescending(c => c.Numero).FirstOrDefault();
        if (avaliacao != null)
        {
            var daAvaliacao = PeNaoSeAplicaItens.Aplicar(
                trilha.SecoesMontadas().Where(s => s.PorCiclo == PeDominios.TipoCiclo.Avaliacao).ToList(), naoSeAplica);
            foreach (var secao in leitura.Analisar(pdtic.Id, daAvaliacao, avaliacao.Id).Secoes)
                porSecao[secao.Secao.Secao.Id] = secao;
        }
        var esperaDoFechamento = acompanhamento.Ativo ? EsperaDoFechamento(pdtic, trilha, porSecao, acompanhamento.DiasAvaliacaoFinal) : null;
        // Só as versões do PDF do PDTIC contam (as do RA e do RR, não)
        var temDocumento = trilha.Passos.Any(p => p.Tipo == PeDominios.TipoPasso.Documento) && leitura.TemDocumento(pdtic.Id);
        var deliberacao = pdtic.Situacao == PeDominios.SituacaoPdtic.Devolvido ? leitura.Deliberacoes(pdtic.Id).FirstOrDefault() : null;
        var etapas = PeEdicaoPdtic.EtapasDosPassos(trilha);
        // F3: os passos com conteúdo (o opcional sem conteúdo não é cobrado) e a validação da equipe
        // (só com a versão 8 carregada; sem ela, nenhum passo recebe a validação)
        var comConteudo = PeConteudoDosPassos.ComConteudo(trilha.Dados, leitura.Registros(pdtic.Id).Select(r => r.SecaoId),
            leitura.TemDocumento(pdtic.Id));
        var validacaoAtiva = trilha.Dados.ModoNiveis.Ativo;
        var validacoes = leitura.Validacoes(pdtic.Id);

        // Marca que ainda vale (o passo continua opcional, aceita e não é travado)
        bool NaoSeAplica(PeTrilhaPasso passo) => marcas.ContainsKey(passo.Id) && RecusaDoNaoSeAplica(passo) == null;

        var avisos = Avisos(trilha, analise, NaoSeAplica);
        var temas = Temas(trilha, analise);
        var oQueFalta = new Dictionary<long, string>();
        // Os passos que a situação do PDTIC deixa editar agora (o próximo passo pendente sai deles)
        var editaveis = new HashSet<long>();

        var passos = trilha.Passos.Select(passo =>
        {
            var grupo = PeEdicaoPdtic.GrupoDe(etapas.GetValueOrDefault(passo.Id), passo.Tipo);
            if (PeEdicaoPdtic.Editavel(pdtic, grupo, passo.Chave)) editaveis.Add(passo.Id);
            var marcado = NaoSeAplica(passo);
            var doPasso = avisos.GetValueOrDefault(passo.Id) ?? new List<string>();
            string? motivo = null;
            string? falta = null;
            string situacao;

            if (marcado)
            {
                situacao = PeDominios.SituacaoPasso.NaoSeAplica;
            }
            else if (PeEdicaoPdtic.Externo(pdtic, grupo, passo.Chave))
            {
                situacao = PeDominios.SituacaoPasso.Externo;
                motivo = MotivoExterno;
            }
            else if (grupo == PeEdicaoPdtic.Grupo.Acompanhamento && PeDominios.SituacaoPdtic.DaElaboracao.Contains(pdtic.Situacao))
            {
                situacao = PeDominios.SituacaoPasso.Aguardando;
                motivo = MotivoAntesDaPublicacao;
            }
            else if (acompanhamento.Ativo && grupo == PeEdicaoPdtic.Grupo.Acompanhamento && passo.Tipo == PeDominios.TipoPasso.Monitoramento)
            {
                (situacao, motivo, falta) = PeloCiclo(pdtic, passo, ciclos, PeCiclos.Hoje());
            }
            else if (acompanhamento.Ativo && grupo == PeEdicaoPdtic.Grupo.Acompanhamento
                     && passo.Secoes.Any(s => s.PorCiclo == PeDominios.TipoCiclo.Avaliacao) && avaliacao == null)
            {
                // Encerrado ou substituído sem avaliação: não há mais o que esperar (F1, junto do C37)
                if (PeDominios.SituacaoPdtic.Encerradas.Contains(pdtic.Situacao))
                {
                    situacao = PeDominios.SituacaoPasso.NaoSeAplica;
                    motivo = pdtic.Situacao == PeDominios.SituacaoPdtic.Encerrado
                        ? "O PDTIC foi encerrado sem avaliação intermediária"
                        : "Esta versão do PDTIC foi substituída sem avaliação intermediária";
                }
                else
                {
                    situacao = PeDominios.SituacaoPasso.Aguardando;
                    motivo = MotivoSemAvaliacao;
                }
            }
            else if (esperaDoFechamento != null && etapas.GetValueOrDefault(passo.Id) == PeDominios.EtapaPdtic.Fechamento)
            {
                situacao = PeDominios.SituacaoPasso.Aguardando;
                motivo = esperaDoFechamento;
            }
            else
            {
                (situacao, motivo, falta) = PeloTipo(pdtic, trilha, passo, porSecao, temas, temDocumento, deliberacao, doPasso);
            }

            // O aviso da decisão "devolvido" aparece também quando o passo está em atenção
            if (situacao == PeDominios.SituacaoPasso.Atencao
                && passo.Tipo is PeDominios.TipoPasso.Aprovacao or PeDominios.TipoPasso.Envio or PeDominios.TipoPasso.Dados
                && DecisaoDevolvida(passo, porSecao) && !doPasso.Contains(AvisoDevolvido))
                doPasso.Add(AvisoDevolvido);

            // F3 (C4): o passo opcional para o órgão e ainda sem conteúdo não é cobrado, nos dois modos
            if (situacao is PeDominios.SituacaoPasso.Pendente or PeDominios.SituacaoPasso.Atrasado
                && PeConteudoDosPassos.OpcionalSemConteudo(passo, comConteudo))
            {
                situacao = PeDominios.SituacaoPasso.Opcional;
                motivo = null;
                falta = null;
            }

            if (falta != null && situacao is PeDominios.SituacaoPasso.Pendente or PeDominios.SituacaoPasso.Atencao)
                oQueFalta[passo.Id] = falta;
            var marca = marcado ? marcas[passo.Id] : null;
            var validacao = validacaoAtiva ? validacoes.GetValueOrDefault(passo.Id) : null;
            return new PePassoSituacaoResponse
            {
                PassoId = passo.Id,
                Chave = passo.Chave,
                Numero = passo.Numero,
                Situacao = situacao,
                Obrigatorio = passo.Situacao == PeDominios.Situacao.Obrigatorio,
                AceitaValidacao = validacaoAtiva && PeValidacaoDaEquipe.Aceita(pdtic, etapas.GetValueOrDefault(passo.Id), passo),
                Validacao = validacao == null ? null : PeValidacaoDaEquipe.Resposta(validacao, leitura.Nomes),
                Motivo = motivo,
                PodeEditar = papelEdita && editaveis.Contains(passo.Id),
                NaoSeAplica = marca == null
                    ? null
                    : new PeNaoSeAplicaResponse
                    {
                        Justificativa = marca.Justificativa ?? string.Empty,
                        MarcadoEm = marca.MarcadoEm,
                        MarcadoPor = marca.MarcadoPor,
                        MarcadoPorNome = leitura.Nomes.DeObrigatorio(marca.MarcadoPor)
                    },
                NaoSeAplicaItens = PeNaoSeAplicaItens.DoPasso(passo, naoSeAplica, leitura.Nomes),
                Avisos = doPasso
            };
        }).ToList();

        var resposta = ComProximoPasso(new PePdticSituacaoResponse { Passos = passos }, ProximoPasso(pdtic, trilha, passos, editaveis));
        // F3: o nível que o PDTIC alcançou, pela régua dos níveis, sobre os mesmos dados lidos (com as
        // marcas de "não se aplica" de seção e de campo contando como atendidas)
        resposta.Nivel = PeNivelAlcancado.Calcular(pdtic, trilha, leitura, naoSeAplica);
        return new PeSituacaoDetalhada
        {
            Resposta = resposta,
            OQueFalta = oQueFalta,
            Trilha = trilha,
            Analise = analise,
            Ciclos = ciclos
        };
    }

    /// <summary>
    /// A situação pelo tipo do passo (fora da atenção, do "não se aplica", do externo e da
    /// espera da publicação), o motivo (aguardando) e o que falta (pendente), em texto.
    /// </summary>
    private static (string Situacao, string? Motivo, string? Falta) PeloTipo(PePdtic pdtic, PeTrilhaOrgao trilha, PeTrilhaPasso passo,
        IReadOnlyDictionary<long, PeSecaoAnalisada> porSecao, IReadOnlyList<PeTemaResponse> temas, bool temDocumento,
        PeDeliberacao? deliberacao, List<string> avisos)
    {
        const string feito = PeDominios.SituacaoPasso.Feito;
        const string pendente = PeDominios.SituacaoPasso.Pendente;
        var situacaoPdtic = pdtic.Situacao;

        switch (passo.Tipo)
        {
            case PeDominios.TipoPasso.Dados:
            {
                // Versão 9: o passo de dados pode terminar com a aprovação dele (a regra da aprovação vale)
                var falta = FaltaNaAprovacao(passo, porSecao, avisos);
                return falta == null ? (feito, null, null) : (pendente, null, falta);
            }
            case PeDominios.TipoPasso.ConferenciaTemas:
            {
                var falta = FaltaNaConferencia(passo, porSecao, temas);
                return falta == null ? (feito, null, null) : (pendente, null, falta);
            }
            case PeDominios.TipoPasso.Documento:
                return temDocumento ? (feito, null, null) : (pendente, null, "Gere o PDF do documento e confira a prévia.");
            case PeDominios.TipoPasso.Aprovacao:
            {
                var falta = FaltaNaAprovacao(passo, porSecao, avisos);
                return falta == null ? (feito, null, null) : (pendente, null, falta);
            }
            case PeDominios.TipoPasso.Envio:
            {
                if (DecisaoDevolvida(passo, porSecao)) avisos.Add(AvisoDevolvido);
                var enviado = situacaoPdtic is PeDominios.SituacaoPdtic.EmAprovacao or PeDominios.SituacaoPdtic.Aprovado
                              || PeDominios.SituacaoPdtic.Vigentes.Contains(situacaoPdtic)
                              || (PeDominios.SituacaoPdtic.Encerradas.Contains(situacaoPdtic) && pdtic.EnviadoEm != null);
                return enviado
                    ? (feito, null, null)
                    : (pendente, null, situacaoPdtic == PeDominios.SituacaoPdtic.Devolvido
                        ? "O CGTIC devolveu o PDTIC: ajuste o que foi pedido e envie de novo."
                        : "Registre a aprovação do SGTIC e envie o PDTIC ao CGTIC.");
            }
            case PeDominios.TipoPasso.Deliberacao:
            {
                if (pdtic.AprovadoEm != null) return (feito, null, null);
                if (situacaoPdtic == PeDominios.SituacaoPdtic.EmAprovacao)
                    return (PeDominios.SituacaoPasso.Aguardando, "Aguardando a deliberação do CGTIC desde " + DataBrasilia(pdtic.EnviadoEm), null);
                if (situacaoPdtic == PeDominios.SituacaoPdtic.Devolvido)
                {
                    var envio = trilha.Passos.FirstOrDefault(p => p.Tipo == PeDominios.TipoPasso.Envio);
                    var quando = deliberacao?.DecididoEm is DateTime decidido ? $" em {DataBrasilia(decidido)}" : string.Empty;
                    var observacao = string.IsNullOrWhiteSpace(deliberacao?.Observacao) ? string.Empty : $": {deliberacao!.Observacao!.Trim()}";
                    var reenvio = envio == null ? "envie de novo" : $"envie de novo no passo {envio.Numero}";
                    avisos.Add($"O CGTIC devolveu o PDTIC{quando}{observacao}{(observacao.EndsWith('.') ? string.Empty : ".")} Ajuste o que foi pedido e {reenvio}.");
                    return (PeDominios.SituacaoPasso.Atencao, null, "O CGTIC devolveu o PDTIC: veja a observação da Secretaria.");
                }
                return (pendente, null, "Envie o PDTIC ao CGTIC.");
            }
            case PeDominios.TipoPasso.Publicacao:
            {
                if (pdtic.PublicadoEm != null) return (feito, null, null);
                if (situacaoPdtic == PeDominios.SituacaoPdtic.Aprovado)
                    return (pendente, null, "Registre a data e o endereço da publicação e confirme.");
                return (PeDominios.SituacaoPasso.Aguardando, MotivoAntesDaAprovacao, null);
            }
            default:
                // Monitoramento (rodada B: por ciclo) e fluxo: contínuos
                return (PeDominios.SituacaoPasso.Continuo, null, null);
        }
    }

    /// <summary>
    /// Os passos do monitoramento (5.1 e 5.2) pelos ciclos (E7, rodada B): atrasado quando algum
    /// ciclo começado passou do prazo sem fechar; pendente quando há ciclo aberto no prazo; feito
    /// quando todos os ciclos começados estão fechados; aguardando enquanto nenhum começou. Sem
    /// ciclo nenhum (F1, achado C37): "não se aplica" quando nunca haverá ciclo (a vigência terminou
    /// antes do começo do acompanhamento, como no PDTIC registrado fora do sistema depois do fim
    /// dela, ou o PDTIC foi encerrado ou substituído sem ciclo), com o motivo; aguardando só
    /// enquanto falta a vigência.
    /// </summary>
    private static (string Situacao, string? Motivo, string? Falta) PeloCiclo(PePdtic pdtic, PeTrilhaPasso passo, IReadOnlyList<PeCiclo> ciclos,
        DateOnly hoje)
    {
        var monitoramento = ciclos.Where(c => c.Tipo == PeDominios.TipoCiclo.Monitoramento).OrderBy(c => c.Inicio).ToList();
        if (monitoramento.Count == 0)
        {
            if (pdtic.VigenciaFim is DateOnly fim && PeCiclos.InicioDoAcompanhamento(pdtic) > fim)
                return (PeDominios.SituacaoPasso.NaoSeAplica, MotivoVigenciaTerminada(fim), null);
            if (PeDominios.SituacaoPdtic.Encerradas.Contains(pdtic.Situacao))
                return (PeDominios.SituacaoPasso.NaoSeAplica, pdtic.Situacao == PeDominios.SituacaoPdtic.Encerrado
                    ? "O PDTIC foi encerrado sem ciclo de monitoramento"
                    : "Esta versão do PDTIC foi substituída sem ciclo de monitoramento", null);
            return (PeDominios.SituacaoPasso.Aguardando, "Os ciclos de monitoramento saem da vigência do PDTIC (passo da abrangência)", null);
        }
        var comecados = monitoramento.Where(c => c.Inicio <= hoje).ToList();
        if (comecados.Count == 0)
            return (PeDominios.SituacaoPasso.Aguardando, $"O primeiro ciclo de monitoramento começa em {PeCiclos.Data(monitoramento[0].Inicio)}", null);

        var fechar = passo.Chave == PeDominios.ChaveAcompanhamento.PassoRelatorioAcompanhamento;
        var atrasados = comecados
            .Where(c => PeCiclos.Exibida(c, hoje) == PeDominios.SituacaoCicloExibida.Atrasado)
            .ToList();
        if (atrasados.Count > 0)
        {
            var motivo = atrasados.Count == 1
                ? $"O ciclo {atrasados[0].Rotulo} passou do prazo de fechamento ({PeCiclos.Data(atrasados[0].Prazo!.Value)}) e ainda está aberto"
                : $"Os ciclos {Lista(atrasados.Select(c => c.Rotulo).ToList())} passaram do prazo de fechamento e ainda estão abertos";
            return (PeDominios.SituacaoPasso.Atrasado, motivo, $"{motivo}. Registre os dados e feche o ciclo.");
        }
        var aberto = comecados.FirstOrDefault(c => c.Situacao == PeDominios.SituacaoCiclo.Aberto);
        if (aberto != null)
            return (PeDominios.SituacaoPasso.Pendente, null, fechar
                ? $"Feche o ciclo {aberto.Rotulo} até {PeCiclos.Data(aberto.Prazo ?? aberto.Inicio)}."
                : $"Registre a situação das ações do ciclo {aberto.Rotulo} até {PeCiclos.Data(aberto.Prazo ?? aberto.Inicio)}.");
        return (PeDominios.SituacaoPasso.Feito, null, null);
    }

    /// <summary>
    /// A etapa 7 (feche o ciclo) espera até faltarem os dias da configuração dias_avaliacao_final
    /// para o fim da vigência, ou até a equipe gravar algum dado nela. Devolve o motivo da espera
    /// (com a data), ou nulo quando a etapa já está disponível (ou o PDTIC não está vigente).
    /// </summary>
    private static string? EsperaDoFechamento(PePdtic pdtic, PeTrilhaOrgao trilha, IReadOnlyDictionary<long, PeSecaoAnalisada> porSecao, int dias)
    {
        if (!PeDominios.SituacaoPdtic.Vigentes.Contains(pdtic.Situacao) || pdtic.VigenciaFim is not DateOnly fim) return null;
        var etapa = trilha.Etapas.FirstOrDefault(e => e.Chave == PeDominios.EtapaPdtic.Fechamento);
        if (etapa == null) return null;
        var comDado = etapa.Passos.SelectMany(p => p.Secoes).Any(s => porSecao.TryGetValue(s.Id, out var analisada) && analisada.Registros.Count > 0);
        var abre = fim.AddDays(-dias);
        if (comDado || abre <= PeCiclos.Hoje()) return null;
        return $"Disponível a partir de {PeCiclos.Data(abre)}, {dias.ToString(CultureInfo.InvariantCulture)} dias antes do fim da vigência ({PeCiclos.Data(fim)})";
    }

    /// <summary>
    /// O que falta na conferência dos temas (3.4): cada tema do decreto com ação ou com a
    /// justificativa de tema sem ação, e as seções do passo completas; ou nulo.
    /// </summary>
    internal static string? FaltaNaConferencia(PeTrilhaPasso passo, IReadOnlyDictionary<long, PeSecaoAnalisada> porSecao,
        IReadOnlyList<PeTemaResponse> temas)
    {
        var semAcao = temas.Where(t => t.Acoes.Count == 0 && string.IsNullOrWhiteSpace(t.Justificativa)).Select(t => t.Rotulo).ToList();
        var falta = FaltaNasSecoes(passo, porSecao);
        if (semAcao.Count > 0)
            falta = $"Inclua uma ação com o tema ou justifique o tema sem ação: {Lista(semAcao)}." + (falta == null ? string.Empty : " " + falta);
        return falta;
    }

    /// <summary>
    /// O que falta nas seções visíveis do passo (a seção obrigatória sem registro e os obrigatórios
    /// vazios), ou nulo. É o texto do envio ao CGTIC, da situação e do nível alcançado. Cada registro
    /// com código tem a sua frase; as linhas sem código (o cronograma da elaboração, por exemplo)
    /// com os mesmos campos vazios viram uma frase só, com quantas são ("Cronograma da elaboração:
    /// preencha "Início" e "Término" em 16 linhas."), na posição da primeira.
    /// </summary>
    internal static string? FaltaNasSecoes(PeTrilhaPasso passo, IReadOnlyDictionary<long, PeSecaoAnalisada> porSecao) =>
        FaltaNasSecoes(passo.Secoes, porSecao);

    /// <summary>O que falta numa lista de seções do passo (a regra do <see cref="FaltaNasSecoes(PeTrilhaPasso, IReadOnlyDictionary{long, PeSecaoAnalisada})"/>).</summary>
    internal static string? FaltaNasSecoes(IEnumerable<PeTrilhaSecao> secoes, IReadOnlyDictionary<long, PeSecaoAnalisada> porSecao)
    {
        var faltas = new List<string>();
        foreach (var secao in secoes)
        {
            if (!porSecao.TryGetValue(secao.Id, out var analisada) || analisada.Completa) continue;
            if (analisada.FaltaRegistro)
            {
                faltas.Add(analisada.Secao.EhFormulario
                    ? $"Preencha \"{analisada.Secao.Secao.Titulo}\"."
                    : $"Inclua pelo menos um item em \"{analisada.Secao.Secao.Titulo}\".");
                continue;
            }
            var daSecao = new List<(string Quem, string Campos, bool SemCodigo, int Linhas)>();
            foreach (var (registro, campos) in analisada.Incompletos)
            {
                var vazios = Lista(campos.Select(c => $"\"{c.Rotulo}\"").ToList());
                var igual = registro.Codigo == null ? daSecao.FindIndex(f => f.SemCodigo && f.Campos == vazios) : -1;
                if (igual >= 0)
                    daSecao[igual] = daSecao[igual] with { Linhas = daSecao[igual].Linhas + 1 };
                else
                    daSecao.Add((registro.Codigo ?? analisada.Secao.Secao.Titulo, vazios, registro.Codigo == null, 1));
            }
            faltas.AddRange(daSecao.Select(f =>
                $"{f.Quem}: preencha {f.Campos}{(f.Linhas > 1 ? $" em {f.Linhas.ToString(CultureInfo.InvariantCulture)} linhas" : string.Empty)}."));
        }
        if (faltas.Count == 0) return null;
        return faltas.Count <= 2
            ? string.Join(" ", faltas)
            : string.Join(" ", faltas.Take(2)) + $" E mais {faltas.Count - 2} pendências neste passo.";
    }

    /// <summary>
    /// O que falta num passo com aprovação: as seções completas e a decisão tomada (aprovado; na
    /// avaliação do comitê, seguir ou revisar). A decisão "devolvido" pende, com o aviso. Desde a
    /// versão 9 do modelo, a aprovação é uma seção (a que tem o campo decisao), que pode ser a última
    /// de um passo de dados (o plano de trabalho, o inventário, o plano de acompanhamento e a
    /// avaliação intermediária): primeiro vêm as seções de dados, depois a decisão. Num passo sem
    /// seção de decisão, é o mesmo que <see cref="FaltaNasSecoes(PeTrilhaPasso, IReadOnlyDictionary{long, PeSecaoAnalisada})"/>.
    /// </summary>
    internal static string? FaltaNaAprovacao(PeTrilhaPasso passo, IReadOnlyDictionary<long, PeSecaoAnalisada> porSecao, List<string> avisos)
    {
        var devolvido = DecisaoDevolvida(passo, porSecao);
        if (devolvido) avisos.Add(AvisoDevolvido);

        // As seções de dados do passo antes da decisão; depois, os campos que o passo preenche nas seções de
        // outro passo (a priorização das necessidades, desde a segunda rodada da SBGP)
        if (FaltaNasSecoes(passo.Secoes.Where(s => !EhSecaoDeDecisao(s)), porSecao) is string faltaNosDados) return faltaNosDados;
        if (FaltaNasVistas(passo, porSecao) is string faltaNasVistas) return faltaNasVistas;

        string? semDecisao = null;
        foreach (var secao in passo.Secoes.Where(EhSecaoDeDecisao))
        {
            // Desde 2026-12-03 (campo a campo): a seção de decisão opcional (a do Avançado no passo a passo
            // livre) ou marcada "não se aplica" só pede a decisão quando tem registro
            var analisada = porSecao.GetValueOrDefault(secao.Id);
            if (analisada is { Secao.Obrigatoria: false, Registros.Count: 0 }) continue;
            var decisao = Decisao(analisada);
            if (decisao == null || !PeDominios.Decisao.Tomadas.Contains(decisao))
                semDecisao = devolvido
                    ? "Registre a nova decisão depois de ajustar o que foi pedido."
                    : "Registre a decisão e a data.";
        }
        return semDecisao ?? FaltaNasSecoes(passo, porSecao);
    }

    /// <summary>
    /// Segunda rodada da SBGP: o que falta nos campos que o passo preenche nas seções de outro passo (as
    /// vistas; no modelo inicial, as notas da priorização no 3.2), registro a registro, no texto das
    /// seções ("N01: preencha "Gravidade" e "Urgência"."), ou nulo.
    /// </summary>
    internal static string? FaltaNasVistas(PeTrilhaPasso passo, IReadOnlyDictionary<long, PeSecaoAnalisada> porSecao)
    {
        var faltas = new List<string>();
        foreach (var vista in passo.Vistas)
        {
            if (!porSecao.TryGetValue(vista.SecaoId, out var analisada)
                || !analisada.IncompletosEmOutroPasso.TryGetValue(passo.Chave, out var incompletos)) continue;
            faltas.AddRange(incompletos.Select(x =>
                $"{x.Registro.Codigo ?? analisada.Secao.Secao.Titulo}: preencha {Lista(x.Faltando.Select(c => $"\"{c.Rotulo}\"").ToList())}."));
        }
        if (faltas.Count == 0) return null;
        return faltas.Count <= 2
            ? string.Join(" ", faltas)
            : string.Join(" ", faltas.Take(2)) + $" E mais {faltas.Count - 2} pendências neste passo.";
    }

    /// <summary>A decisão de uma seção de aprovação (o campo decisao do registro do formulário), ou nulo.</summary>
    internal static string? Decisao(PeSecaoAnalisada? secao) =>
        secao?.Registros.FirstOrDefault() is { } registro
            ? PeRegistroDados.Texto(PeRegistroDados.Ler(registro.Dados)[PeDominios.ChavePdtic.CampoDecisao])
            : null;

    /// <summary>A seção é de uma aprovação (tem o campo decisao).</summary>
    internal static bool EhSecaoDeDecisao(PeTrilhaSecao secao) => secao.Campos.Any(c => c.Chave == PeDominios.ChavePdtic.CampoDecisao);

    /// <summary>Alguma seção de decisão do passo está com "devolvido".</summary>
    private static bool DecisaoDevolvida(PeTrilhaPasso passo, IReadOnlyDictionary<long, PeSecaoAnalisada> porSecao) =>
        passo.Secoes.Any(s => s.Campos.Any(c => c.Chave == PeDominios.ChavePdtic.CampoDecisao)
                              && Decisao(porSecao.GetValueOrDefault(s.Id)) == PeDominios.Decisao.Devolvido);

    /// <summary>O motivo do próximo passo na revisão recém-aberta (F1, achado B12).</summary>
    public const string MotivoInicioDaRevisao =
        "Comece pelo diagnóstico (etapa 2): os dados da versão anterior já estão nos passos. Confira e ajuste o que mudou.";

    private static PePdticSituacaoResponse ComProximoPasso(PePdticSituacaoResponse resposta, (string? Numero, string? Motivo) proximo)
    {
        resposta.ProximoPasso = proximo.Numero;
        resposta.ProximoPassoMotivo = proximo.Motivo;
        return resposta;
    }

    /// <summary>
    /// O passo recomendado: o primeiro atrasado, senão o primeiro em atenção (responder à devolução
    /// do CGTIC sempre se faz; o comentário saiu em 2026-12-03), senão (na revisão que ninguém mexeu ainda) o
    /// primeiro passo da etapa 2, com o motivo próprio (<see cref="MotivoInicioDaRevisao"/>),
    /// senão o primeiro pendente que a situação do PDTIC deixa fazer agora (o pendente de uma
    /// etapa fechada não é recomendado: por exemplo, um passo opcional da elaboração depois do envio).
    /// Desde a F3, o passo opcional só entra quando está em atenção: nunca por pendente nem por atrasado.
    /// </summary>
    private static (string? Numero, string? Motivo) ProximoPasso(PePdtic pdtic, PeTrilhaOrgao trilha, IReadOnlyList<PePassoSituacaoResponse> passos,
        IReadOnlySet<long> editaveis)
    {
        if (PeDominios.SituacaoPdtic.Encerradas.Contains(pdtic.Situacao)) return (null, null);
        var atrasado = passos.FirstOrDefault(p => p.Situacao == PeDominios.SituacaoPasso.Atrasado && p.Obrigatorio);
        if (atrasado != null) return (atrasado.Numero, null);
        var atencao = passos.FirstOrDefault(p => p.Situacao == PeDominios.SituacaoPasso.Atencao);
        if (atencao != null) return (atencao.Numero, null);
        if (PeEdicaoPdtic.EhRevisao(pdtic) && pdtic.AlteradoEm == null && pdtic.Situacao == PeDominios.SituacaoPdtic.EmElaboracao
            && trilha.Etapas.FirstOrDefault(e => e.Chave == PeDominios.EtapaPdtic.Diagnostico)?.Passos.FirstOrDefault() is { } inicio)
            return (inicio.Numero, MotivoInicioDaRevisao);
        return (passos.FirstOrDefault(p => p.Situacao == PeDominios.SituacaoPasso.Pendente && p.Obrigatorio && editaveis.Contains(p.PassoId))?.Numero,
            null);
    }

    /// <summary>A data em Brasília, dd/mm/aaaa (vazio sem data).</summary>
    internal static string DataBrasilia(DateTime? utc) =>
        utc is DateTime data ? DateTimeHelper.ToBrasilia(data).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : string.Empty;

    /// <summary>
    /// Avisos do guia, por passo: fraqueza da SWOT sem necessidade ligada e ameaça sem risco
    /// ligado (no passo da SWOT, quando o campo de ligação aparece para o órgão), a vigência que
    /// passa de 4 anos depois do início (no passo da abrangência, desde 2026-12-03) e equipe de
    /// elaboração só de TIC (no passo da equipe). Passo marcado "não se aplica" não avisa.
    /// </summary>
    private static Dictionary<long, List<string>> Avisos(PeTrilhaOrgao trilha, PeAnaliseDono analise, Func<PeTrilhaPasso, bool> naoSeAplica)
    {
        var avisos = new Dictionary<long, List<string>>();
        void Avisar(long passoId, string texto)
        {
            if (!avisos.TryGetValue(passoId, out var lista)) avisos[passoId] = lista = new List<string>();
            lista.Add(texto);
        }

        // Fraqueza sem necessidade e ameaça sem risco: a origem da SWOT é ligada pelo campo da outra seção
        void SemLigacao(string secaoSwot, string secaoQueLiga, string campoQueLiga, string uma, string varias, string complemento)
        {
            var swot = trilha.Secao(secaoSwot);
            var liga = trilha.Secao(secaoQueLiga);
            var campo = trilha.Campo(secaoQueLiga, campoQueLiga);
            if (swot == null || liga == null || campo == null || naoSeAplica(swot.Value.Passo) || naoSeAplica(liga.Value.Passo)) return;

            var ligadas = analise.Vinculos.Where(v => v.CampoId == campo.Id).Select(v => v.RegistroDestinoId).ToHashSet();
            var soltas = (analise.Secao(secaoSwot)?.Registros ?? new List<PeRegistro>())
                .Where(r => !ligadas.Contains(r.Id))
                .Select(r => r.Codigo ?? $"#{r.Ordem}")
                .ToList();
            if (soltas.Count == 0) return;
            var texto = soltas.Count == 1 ? string.Format(uma, soltas[0]) : string.Format(varias, Lista(soltas));
            Avisar(swot.Value.Passo.Id, $"{texto} {string.Format(complemento, liga.Value.Passo.Numero)}");
        }

        SemLigacao(PeDominios.ChavePdtic.SecaoFraquezas, PeDominios.ChavePdtic.SecaoNecessidades, PeDominios.ChavePdtic.CampoFraqueza,
            "A fraqueza {0} ainda não tem necessidade de TIC ligada.",
            "As fraquezas {0} ainda não têm necessidade de TIC ligada.",
            "O guia recomenda que cada fraqueza vire pelo menos uma necessidade: faça a ligação no passo {0}.");
        SemLigacao(PeDominios.ChavePdtic.SecaoAmeacas, PeDominios.ChavePdtic.SecaoRiscos, PeDominios.ChavePdtic.CampoAmeaca,
            "A ameaça {0} ainda não tem risco ligado.",
            "As ameaças {0} ainda não têm risco ligado.",
            "O guia recomenda tratar cada ameaça no plano de riscos: faça a ligação no passo {0}.");

        // A vigência que passa de 4 anos (considerações da SBGP, 2026-12-03): aviso que não bloqueia
        var abrangencia = trilha.Secao(PeDominios.ChavePdtic.SecaoAbrangencia);
        if (abrangencia != null && !naoSeAplica(abrangencia.Value.Passo)
            && analise.Secao(PeDominios.ChavePdtic.SecaoAbrangencia)?.Registros.FirstOrDefault() is { } vigencia)
        {
            var dados = PeRegistroDados.Ler(vigencia.Dados);
            if (PeValores.DataGuardada(dados[PeDominios.ChavePdtic.CampoVigenciaInicio]) is DateOnly inicio
                && PeValores.DataGuardada(dados[PeDominios.ChavePdtic.CampoVigenciaFim]) is DateOnly fim
                && fim > inicio.AddYears(AnosDeVigenciaSemAviso))
                Avisar(abrangencia.Value.Passo.Id, AvisoVigencia(inicio, fim));
        }

        // Equipe de elaboração só de TIC (o guia pede também as áreas finalísticas)
        var equipe = trilha.Secao(PeDominios.ChavePdtic.SecaoEquipe);
        if (equipe != null && trilha.Campo(PeDominios.ChavePdtic.SecaoEquipe, PeDominios.ChavePdtic.CampoTipoArea) != null
            && !naoSeAplica(equipe.Value.Passo))
        {
            var areas = (analise.Secao(PeDominios.ChavePdtic.SecaoEquipe)?.Registros ?? new List<PeRegistro>())
                .Select(r => PeRegistroDados.Texto(PeRegistroDados.Ler(r.Dados)[PeDominios.ChavePdtic.CampoTipoArea]))
                .Where(a => a != null)
                .ToList();
            if (areas.Count > 0 && areas.All(a => a == PeDominios.ChavePdtic.AreaTic))
                Avisar(equipe.Value.Passo.Id,
                    "A equipe de elaboração só tem pessoas de TIC. O guia recomenda incluir pessoas das áreas finalísticas.");
        }
        return avisos;
    }

    /// <summary>A vigência acima deste número de anos recebe o aviso no passo da abrangência (não bloqueia).</summary>
    public const int AnosDeVigenciaSemAviso = 4;

    /// <summary>O aviso da vigência que passa de 4 anos depois do início.</summary>
    public static string AvisoVigencia(DateOnly inicio, DateOnly fim) =>
        $"A vigência informada ({PeCiclos.Data(inicio)} a {PeCiclos.Data(fim)}) passa de {AnosDeVigenciaSemAviso} anos. Confira as datas.";

    /// <summary>"D01", "D01 e D02", "D01, D02 e D03", até cinco e depois "e mais N".</summary>
    internal static string Lista(IReadOnlyList<string> itens)
    {
        if (itens.Count > 5) return string.Join(", ", itens.Take(5)) + $" e mais {itens.Count - 5}";
        return itens.Count == 1 ? itens[0] : string.Join(", ", itens.Take(itens.Count - 1)) + " e " + itens[^1];
    }

    // ── Não se aplica ───────────────────────────────────────────────────────

    public async Task<PePassoSituacaoResponse> MarcarNaoSeAplicaAsync(long id, long passoId, PeNaoSeAplicaDTO dto, PeUserContext ctx)
    {
        var (pdtic, trilha, passo) = await PassoParaMarcarAsync(id, passoId, ctx);
        if (RecusaDoNaoSeAplica(passo) is string recusa) throw new ApiException(ErrorCode.PeNaoSeAplicaRecusado, recusa);

        var justificativa = dto.Justificativa?.Trim();
        if (string.IsNullOrEmpty(justificativa))
            throw new ApiException(ErrorCode.PeJustificativaObrigatoria, "Explique por que este passo não se aplica ao órgão.");
        if (justificativa.Length > MaximoJustificativa)
            throw new ApiException(ErrorCode.PeDadosInvalidos, $"A justificativa tem no máximo {MaximoJustificativa} caracteres.");

        var agora = DateTime.UtcNow;
        var linha = await _context.PePdticPassos.FirstOrDefaultAsync(p => p.PdticId == id && p.PassoId == passoId);
        if (linha == null)
        {
            linha = new PePdticPasso { PdticId = id, PassoId = passoId };
            _context.PePdticPassos.Add(linha);
        }
        linha.NaoSeAplica = true;
        linha.Justificativa = justificativa;
        linha.MarcadoEm = agora;
        linha.MarcadoPor = ctx.Email;
        // F3: marcar "não se aplica" num passo validado tira a validação (as colunas dela voltam a nulo)
        if (trilha.Dados.ModoNiveis.Ativo
            && await _context.PePdticPassosValidacao.FirstOrDefaultAsync(v => v.PdticId == id && v.PassoId == passoId) is { } validacao)
            _context.PePdticPassosValidacao.Remove(validacao);
        pdtic.AlteradoEm = agora;
        pdtic.AlteradoPor = ctx.Email;
        await _context.SaveChangesAsync();

        return (await CalcularSituacaoAsync(pdtic, trilha, ctx)).Passos.Single(p => p.PassoId == passoId);
    }

    public async Task<PePassoSituacaoResponse> DesmarcarNaoSeAplicaAsync(long id, long passoId, PeUserContext ctx)
    {
        var (pdtic, trilha, _) = await PassoParaMarcarAsync(id, passoId, ctx);

        var linha = await _context.PePdticPassos.FirstOrDefaultAsync(p => p.PdticId == id && p.PassoId == passoId);
        if (linha is { NaoSeAplica: true })
        {
            var agora = DateTime.UtcNow;
            linha.NaoSeAplica = false;
            linha.Justificativa = null;
            linha.MarcadoEm = agora;
            linha.MarcadoPor = ctx.Email;
            pdtic.AlteradoEm = agora;
            pdtic.AlteradoPor = ctx.Email;
            await _context.SaveChangesAsync();
        }
        return (await CalcularSituacaoAsync(pdtic, trilha, ctx)).Passos.Single(p => p.PassoId == passoId);
    }

    /// <summary>
    /// "Não se aplica" só em passo opcional para o órgão (no nível ou no modo livre, e nos ajustes),
    /// que aceite e não seja travado. Devolve o motivo da recusa, ou nulo quando pode.
    /// </summary>
    public static string? RecusaDoNaoSeAplica(PeTrilhaPasso passo)
    {
        if (passo.Travado)
            return "Este passo é um dos nove conteúdos mínimos do PDTIC (art. 12, § 2º, do Decreto nº 48.900/2026) e não pode ficar como \"não se aplica\".";
        if (!passo.AceitaNaoSeAplica) return "Este passo não aceita \"não se aplica\".";
        if (passo.Situacao != PeDominios.Situacao.Opcional)
            return "Este passo é obrigatório para o órgão e não pode ficar como \"não se aplica\".";
        return null;
    }

    // ── Não se aplica de seção e de campo (considerações da SBGP, 2026-12-03) ─

    public async Task<PePassoSituacaoResponse> MarcarItemNaoSeAplicaAsync(long id, string secaoChave, string? campoChave, PeUserContext ctx)
    {
        var (pdtic, trilha, passo, secao, campo) = await ItemParaMarcarAsync(id, secaoChave, campoChave, ctx);
        if (RecusaDoItem(secao, campo) is string recusa) throw new ApiException(ErrorCode.PeNaoSeAplicaRecusado, recusa);

        var campoId = campo?.Id;
        var existe = await _context.PePdticNaoSeAplica
            .AnyAsync(n => n.PdticId == id && n.SecaoId == secao.Id && n.CampoId == campoId);
        if (!existe)
        {
            var agora = DateTime.UtcNow;
            _context.PePdticNaoSeAplica.Add(new PePdticNaoSeAplica
            {
                PdticId = id,
                SecaoId = secao.Id,
                CampoId = campoId,
                MarcadoEm = agora,
                MarcadoPor = ctx.Email
            });
            pdtic.AlteradoEm = agora;
            pdtic.AlteradoPor = ctx.Email;
            await _context.SaveChangesAsync();
            // O que o passo pede mudou: conta como mudança depois da validação da equipe
            await PeValidacaoDaEquipe.MarcarMudancaAsync(_context, pdtic, trilha, new[] { passo.Id }, agora);
        }
        return (await CalcularSituacaoAsync(pdtic, trilha, ctx)).Passos.Single(p => p.PassoId == passo.Id);
    }

    public async Task<PePassoSituacaoResponse> DesmarcarItemNaoSeAplicaAsync(long id, string secaoChave, string? campoChave, PeUserContext ctx)
    {
        var (pdtic, trilha, passo, secao, campo) = await ItemParaMarcarAsync(id, secaoChave, campoChave, ctx);
        var campoId = campo?.Id;
        var marca = await _context.PePdticNaoSeAplica
            .FirstOrDefaultAsync(n => n.PdticId == id && n.SecaoId == secao.Id && n.CampoId == campoId);
        if (marca != null)
        {
            var agora = DateTime.UtcNow;
            _context.PePdticNaoSeAplica.Remove(marca);
            pdtic.AlteradoEm = agora;
            pdtic.AlteradoPor = ctx.Email;
            await _context.SaveChangesAsync();
            await PeValidacaoDaEquipe.MarcarMudancaAsync(_context, pdtic, trilha, new[] { passo.Id }, agora);
        }
        return (await CalcularSituacaoAsync(pdtic, trilha, ctx)).Passos.Single(p => p.PassoId == passo.Id);
    }

    /// <summary>
    /// O motivo de a seção (campo nulo) ou o campo não aceitar o "não se aplica", ou nulo quando
    /// aceita: o travado (os nove conteúdos mínimos), o obrigatório para o órgão (o mínimo do
    /// decreto), o principal da seção e o calculado.
    /// </summary>
    public static string? RecusaDoItem(PeTrilhaSecao secao, PeTrilhaCampo? campo)
    {
        if (campo == null)
        {
            if (secao.Travada)
                return "Esta seção é um dos nove conteúdos mínimos do PDTIC (art. 12, § 2º, do Decreto nº 48.900/2026) e não pode ficar como \"não se aplica\".";
            return secao.AceitaNaoSeAplica ? null : "Esta seção é obrigatória e não pode ficar como \"não se aplica\".";
        }
        if (campo.Travado)
            return "Este campo é um dos nove conteúdos mínimos do PDTIC (art. 12, § 2º, do Decreto nº 48.900/2026) e não pode ficar como \"não se aplica\".";
        if (campo.Obrigatorio) return "Este campo é obrigatório e não pode ficar como \"não se aplica\".";
        if (campo.Principal) return "O campo principal da seção não fica como \"não se aplica\". Se for o caso, marque a seção inteira.";
        if (campo.Tipo == PeDominios.TipoCampo.Calculado) return "Este campo é calculado pelo sistema e não fica como \"não se aplica\".";
        return null;
    }

    /// <summary>
    /// A seção e o campo para marcar ou desfazer o "não se aplica": a versão 10 carregada (senão 409
    /// PeModeloIndisponivel), a equipe do PDTIC (senão 403), a seção no passo a passo do órgão (404
    /// PeSecaoIndisponivel), o campo visível nela (404 PeCampoIndisponivel) e o passo editável pela
    /// situação do PDTIC e pela etapa (409 PePdticFechado).
    /// </summary>
    private async Task<(PePdtic Pdtic, PeTrilhaOrgao Trilha, PeTrilhaPasso Passo, PeTrilhaSecao Secao, PeTrilhaCampo? Campo)> ItemParaMarcarAsync(
        long id, string secaoChave, string? campoChave, PeUserContext ctx)
    {
        var pdtic = await LerAsync(_context, _permissoes, id, ctx, rastrear: true);
        var trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
        PeNaoSeAplicaItens.Exigir(trilha.Dados);
        if (!_permissoes.PodeEditarPdtic(ctx, pdtic.OrgaoId))
            throw new ApiException(ErrorCode.PeSemPermissao, "Só a equipe do PDTIC marca uma seção ou um campo como \"não se aplica\".");

        var visivel = trilha.Secao(secaoChave)
            ?? throw new ApiException(ErrorCode.PeSecaoIndisponivel, "Esta seção não aparece para o órgão. Atualize a tela.");
        var (passo, secao) = visivel;
        PeTrilhaCampo? campo = null;
        if (campoChave != null)
            campo = secao.Campos.FirstOrDefault(c => c.Chave == campoChave)
                    ?? throw new ApiException(ErrorCode.PeCampoIndisponivel, "Este campo não aparece para o órgão. Atualize a tela.");
        // Segunda rodada da SBGP: o campo preenchido em outro passo (a priorização) é desse passo
        if (campo?.PassoEdicao != null && trilha.Passos.FirstOrDefault(p => p.Chave == campo.PassoEdicao) is { } passoEdicao)
            passo = passoEdicao;
        if (PeEdicaoPdtic.Recusa(pdtic, PeEdicaoPdtic.GrupoDoPasso(trilha, passo), passo.Chave) is string fechado)
            throw PeEdicaoPdtic.Fechado(fechado);
        return (pdtic, trilha, passo, secao, campo);
    }

    /// <summary>O passo para marcar ou desfazer o "não se aplica": a equipe do PDTIC, com o passo editável pela situação e pela etapa.</summary>
    private async Task<(PePdtic Pdtic, PeTrilhaOrgao Trilha, PeTrilhaPasso Passo)> PassoParaMarcarAsync(long id, long passoId, PeUserContext ctx)
    {
        var pdtic = await LerAsync(_context, _permissoes, id, ctx, rastrear: true);
        if (!_permissoes.PodeEditarPdtic(ctx, pdtic.OrgaoId))
            throw new ApiException(ErrorCode.PeSemPermissao, "Só a equipe do PDTIC marca um passo como \"não se aplica\".");

        var trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
        var passo = trilha.Passo(passoId) ?? throw PassoIndisponivel();
        if (PeEdicaoPdtic.Recusa(pdtic, PeEdicaoPdtic.GrupoDoPasso(trilha, passo), passo.Chave) is string fechado)
            throw PeEdicaoPdtic.Fechado(fechado);
        return (pdtic, trilha, passo);
    }

    /// <summary>404 do passo que o órgão não vê (a tela diz "passo a passo"; o código continua "trilha").</summary>
    internal static ApiException PassoIndisponivel() =>
        new(ErrorCode.PePassoIndisponivel, "Este passo não aparece para o órgão. Atualize a tela.");

    // ── Validação da equipe (F3) ────────────────────────────────────────────

    /// <summary>
    /// Marca o passo como validado pela equipe: a equipe do PDTIC do próprio órgão e o admin geral,
    /// com o passo editável agora e feito, num passo que recebe a validação. Marcar de novo um passo
    /// já validado regrava quem e quando e limpa a mudança registrada depois. Devolve a situação do passo.
    /// </summary>
    public async Task<PePassoSituacaoResponse> ValidarPassoAsync(long id, long passoId, PeUserContext ctx)
    {
        var (pdtic, trilha, passo) = await PassoParaValidarAsync(id, passoId, ctx);
        if (!PeValidacaoDaEquipe.Aceita(pdtic, trilha, passo)) throw PeValidacaoDaEquipe.Recusada(PeValidacaoDaEquipe.TipoNaoAceita);
        if (PeEdicaoPdtic.Recusa(pdtic, PeEdicaoPdtic.GrupoDoPasso(trilha, passo), passo.Chave) is string fechado)
            throw PeEdicaoPdtic.Fechado(fechado);
        var situacao = (await DetalharSituacaoAsync(pdtic, trilha, ctx)).Resposta.Passos.Single(p => p.PassoId == passoId);
        if (situacao.Situacao != PeDominios.SituacaoPasso.Feito) throw PeValidacaoDaEquipe.Recusada(PeValidacaoDaEquipe.SoPassoFeito);

        var agora = DateTime.UtcNow;
        // A linha do passo é a do "não se aplica" (table splitting): sem ela, a marca a cria, desmarcada
        var linha = await _context.PePdticPassos.FirstOrDefaultAsync(p => p.PdticId == id && p.PassoId == passoId);
        if (linha == null)
        {
            linha = new PePdticPasso { PdticId = id, PassoId = passoId, NaoSeAplica = false, MarcadoEm = agora, MarcadoPor = ctx.Email };
            _context.PePdticPassos.Add(linha);
        }
        var validacao = await _context.PePdticPassosValidacao.FirstOrDefaultAsync(v => v.PdticId == id && v.PassoId == passoId);
        if (validacao == null)
        {
            validacao = new PePdticPassoValidacao { PdticId = id, PassoId = passoId };
            _context.PePdticPassosValidacao.Add(validacao);
        }
        validacao.ValidadoEm = agora;
        validacao.ValidadoPor = ctx.Email;
        validacao.AlteradaEm = null;
        pdtic.AlteradoEm = agora;
        pdtic.AlteradoPor = ctx.Email;
        await _context.SaveChangesAsync();

        return (await CalcularSituacaoAsync(pdtic, trilha, ctx)).Passos.Single(p => p.PassoId == passoId);
    }

    /// <summary>
    /// Desfaz a validação da equipe: as mesmas pessoas, com o passo editável agora; sem marca, não
    /// faz nada. Devolve a situação do passo.
    /// </summary>
    public async Task<PePassoSituacaoResponse> DesfazerValidacaoAsync(long id, long passoId, PeUserContext ctx)
    {
        var (pdtic, trilha, passo) = await PassoParaValidarAsync(id, passoId, ctx);
        if (PeEdicaoPdtic.Recusa(pdtic, PeEdicaoPdtic.GrupoDoPasso(trilha, passo), passo.Chave) is string fechado)
            throw PeEdicaoPdtic.Fechado(fechado);

        if (await _context.PePdticPassosValidacao.FirstOrDefaultAsync(v => v.PdticId == id && v.PassoId == passoId) is { } validacao)
        {
            // A linha do passo fica (é a do "não se aplica"): com ela rastreada, tirar a validação
            // vira um UPDATE que põe as três colunas em nulo
            await _context.PePdticPassos.FirstOrDefaultAsync(p => p.PdticId == id && p.PassoId == passoId);
            _context.PePdticPassosValidacao.Remove(validacao);
            var agora = DateTime.UtcNow;
            pdtic.AlteradoEm = agora;
            pdtic.AlteradoPor = ctx.Email;
            await _context.SaveChangesAsync();
        }
        return (await CalcularSituacaoAsync(pdtic, trilha, ctx)).Passos.Single(p => p.PassoId == passoId);
    }

    /// <summary>
    /// O passo para validar ou desfazer: o PDTIC que quem chama vê, a versão 8 carregada (senão 409
    /// PeModeloIndisponivel), o papel de editar o PDTIC (a equipe do PDTIC do órgão e o admin geral;
    /// senão 403) e o passo no passo a passo do órgão (senão 404).
    /// </summary>
    private async Task<(PePdtic Pdtic, PeTrilhaOrgao Trilha, PeTrilhaPasso Passo)> PassoParaValidarAsync(long id, long passoId, PeUserContext ctx)
    {
        var pdtic = await LerAsync(_context, _permissoes, id, ctx, rastrear: true);
        var trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
        trilha.Dados.ModoNiveis.Exigir();
        if (!_permissoes.PodeEditarPdtic(ctx, pdtic.OrgaoId))
            throw new ApiException(ErrorCode.PeSemPermissao, "Quem valida os passos é a equipe do PDTIC.");
        var passo = trilha.Passo(passoId) ?? throw PassoIndisponivel();
        return (pdtic, trilha, passo);
    }

    // ── Temas das ações (incisos V, VI e IX) ────────────────────────────────

    public async Task<PeTemasResponse> TemasAsync(long id, PeUserContext ctx)
    {
        var pdtic = await LerAsync(_context, _permissoes, id, ctx);
        var trilha = await PeTrilhaOrgao.CarregarAsync(_context, pdtic.OrgaoId, soAtivo: false);
        var secoes = new[] { PeDominios.TemaDecreto.SecaoAcoes, PeDominios.TemaDecreto.SecaoJustificativas }
            .Select(chave => trilha.Secao(chave))
            .Where(s => s != null)
            .Select(s => trilha.Montar(s!.Value.Secao))
            .ToList();
        var analise = await _registros.AnalisarAsync(PeDono.DoPdtic(id), secoes);
        return new PeTemasResponse { Temas = Temas(trilha, analise) };
    }

    /// <summary>
    /// Os três temas do decreto com as ações do PDTIC marcadas em cada um (campo acoes.tema) e a
    /// justificativa de tema sem ação (seção temas_sem_acao, quando o campo aparece para o órgão).
    /// </summary>
    internal static List<PeTemaResponse> Temas(PeTrilhaOrgao trilha, PeAnaliseDono analise)
    {
        var acoes = analise.Secao(PeDominios.TemaDecreto.SecaoAcoes);
        var campoTema = trilha.Dados.SecaoPorChave(PeDominios.TemaDecreto.SecaoAcoes) is PeSecao secaoAcoes
            ? trilha.Dados.CamposDaSecao(secaoAcoes.Id, incluirExcluidos: true).FirstOrDefault(c => c.Chave == PeDominios.TemaDecreto.CampoTema)
            : null;
        var opcoesTema = campoTema == null ? new List<PeOpcao>() : trilha.Dados.OpcoesDoCampo(campoTema.Id).ToList();
        var campoSituacao = acoes?.Secao.Visiveis.FirstOrDefault(v => v.Campo.Chave == PeDominios.TemaDecreto.CampoSituacao)?.Campo;

        var justificativas = analise.Secao(PeDominios.TemaDecreto.SecaoJustificativas);
        var dadosJustificativa = PeRegistroDados.Ler(justificativas?.Registros.FirstOrDefault()?.Dados);

        return PeDominios.TemaDecreto.Todos.Select(tema =>
        {
            var doTema = (acoes?.Registros ?? new List<PeRegistro>())
                .Select(r => (Registro: r, Dados: PeRegistroDados.Ler(r.Dados)))
                .Where(x => PeRegistroDados.Textos(x.Dados[PeDominios.TemaDecreto.CampoTema]).Contains(tema.Valor))
                .Select(x => new PeTemaAcaoResponse
                {
                    RegistroId = x.Registro.Id,
                    Codigo = x.Registro.Codigo,
                    Descricao = PeRegistroDados.Texto(x.Dados[PeDominios.TemaDecreto.CampoDescricao]) ?? string.Empty,
                    Situacao = campoSituacao == null
                        ? null
                        : PeValores.Rotulo(campoSituacao, acoes!.Secao.OpcoesDe(campoSituacao), x.Dados[campoSituacao.Chave])
                })
                .ToList();
            var justificativaVisivel = justificativas?.Secao.Visiveis.Any(v => v.Campo.Chave == tema.CampoJustificativa) == true;
            var justificativa = justificativaVisivel ? PeRegistroDados.Texto(dadosJustificativa[tema.CampoJustificativa]) : null;
            return new PeTemaResponse
            {
                Valor = tema.Valor,
                Rotulo = opcoesTema.FirstOrDefault(o => o.Valor == tema.Valor)?.Rotulo ?? tema.Valor,
                Inciso = tema.Inciso,
                Acoes = doTema,
                Justificativa = string.IsNullOrWhiteSpace(justificativa) ? null : justificativa
            };
        }).ToList();
    }

    // ── Sistemas de IA do PGIA (inciso VIII) ────────────────────────────────

    public async Task<List<PeSistemaIaPgiaResponse>> SistemasIaAsync(long id, PeUserContext ctx)
    {
        var pdtic = await LerAsync(_context, _permissoes, id, ctx);
        return await _context.PgiaSistemasIa.AsNoTracking()
            .Where(s => s.OrgaoId == pdtic.OrgaoId)
            .OrderBy(s => s.Denominacao).ThenBy(s => s.Id)
            .Select(s => new PeSistemaIaPgiaResponse
            {
                Id = s.Id,
                Nome = s.Denominacao,
                Finalidade = s.Finalidade,
                Classificacao = s.ClassificacaoRiscoAtual,
                Base = s.EnquadramentoLegal,
                Situacao = s.StatusCicloVida
            })
            .ToListAsync();
    }

    // ── Apoio ───────────────────────────────────────────────────────────────

    /// <summary>
    /// O PDTIC para quem pode ver o órgão dele (papéis globais, admin geral e os dois papéis
    /// do próprio órgão): 404 se não existe, 403 se é de outro órgão.
    /// </summary>
    internal static async Task<PePdtic> LerAsync(AppDbContext context, IPePermissionService permissoes, long id, PeUserContext ctx,
        bool rastrear = false)
    {
        if (!permissoes.PodeLerReferenciais(ctx))
            throw new ApiException(ErrorCode.PeSemPermissao, "Você ainda não tem papel na Governança Estratégica. Fale com o administrador do módulo.");
        var consulta = rastrear ? context.PePdtics : context.PePdtics.AsNoTracking();
        var pdtic = await consulta.FirstOrDefaultAsync(p => p.Id == id) ?? throw NaoEncontrado();
        if (!permissoes.PodeVerOrgao(ctx, pdtic.OrgaoId))
            throw new ApiException(ErrorCode.PeSemPermissao, "Você só vê o PDTIC do seu próprio órgão.");
        return pdtic;
    }

    internal static ApiException NaoEncontrado() => new(ErrorCode.PePdticNaoEncontrado, "PDTIC não encontrado. Atualize a tela.");

    /// <summary>A elaboração fechada (fora de em_elaboracao e devolvido): 409 com a mensagem da situação.</summary>
    internal static ApiException Fechado(PePdtic pdtic) => PeEdicaoPdtic.ElaboracaoFechada(pdtic);

    private static ApiException SemOrgao() => new(ErrorCode.PeOrgaoNaoEncontrado,
        "Seu usuário ainda não está ligado a um órgão. Fale com o administrador do módulo.");

    /// <summary>
    /// O órgão pedido: com orgaoId, quem vê o órgão; sem ele, o da própria pessoa (papel de
    /// órgão, ou papel global com órgão; papel global sem órgão precisa dizer qual).
    /// </summary>
    private long OrgaoAlvo(long? orgaoId, PeUserContext ctx)
    {
        if (orgaoId != null)
        {
            if (!_permissoes.PodeVerOrgao(ctx, orgaoId.Value))
                throw new ApiException(ErrorCode.PeSemPermissao, "Você só vê o PDTIC do seu próprio órgão.");
            return orgaoId.Value;
        }
        if (PapeisPlanejamento.EhDeOrgao(ctx.Papel)) return ctx.OrgaoId ?? throw SemOrgao();
        if (_permissoes.VeTodosOsOrgaos(ctx))
            return ctx.OrgaoId ?? throw new ApiException(ErrorCode.PeOrgaoObrigatorio, "Escolha o órgão para ver o PDTIC dele.");
        throw new ApiException(ErrorCode.PeSemPermissao, "Você ainda não tem papel na Governança Estratégica. Fale com o administrador do módulo.");
    }

    private async Task<PePdticResponse> RespostaAsync(PePdtic pdtic, PeUserContext ctx)
    {
        var orgao = await _context.PgiaOrgaos.AsNoTracking().FirstAsync(o => o.Id == pdtic.OrgaoId);
        return (await RespostasAsync<PePdticResponse>(new List<(PePdtic, PgiaOrgao)> { (pdtic, orgao) }, ctx))[0];
    }

    /// <summary>
    /// As respostas de uma lista de PDTICs, com o nível, a deliberação mais recente e a versão revista
    /// (poucas consultas para a lista inteira), na forma pedida (a da lista tem o nível alcançado).
    /// </summary>
    private async Task<List<T>> RespostasAsync<T>(IReadOnlyList<(PePdtic Pdtic, PgiaOrgao Orgao)> itens, PeUserContext ctx)
        where T : PePdticResponse, new()
    {
        var niveis = await PeTrilhaOrgao.NiveisDosOrgaosAsync(_context, itens.Select(i => i.Orgao.Id));
        var deliberacoes = await PeDeliberacaoService.UltimasDosPdticsAsync(_context, itens.Select(i => i.Pdtic.Id).ToList());
        var idsAnteriores = itens.Where(i => PeEdicaoPdtic.EhRevisao(i.Pdtic)).Select(i => i.Pdtic.AnteriorId!.Value).Distinct().ToList();
        var nomes = await PeNomes.CarregarAsync(_context, itens.Select(i => i.Pdtic.CriadoPor));
        var anteriores = idsAnteriores.Count == 0
            ? new Dictionary<long, string>()
            : await _context.PePdtics.AsNoTracking().Where(p => idsAnteriores.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Versao);

        return itens.Select(i =>
        {
            var pdtic = i.Pdtic;
            var nivel = niveis.GetValueOrDefault(i.Orgao.Id);
            return new T
            {
                Id = pdtic.Id,
                OrgaoId = i.Orgao.Id,
                OrgaoSigla = i.Orgao.Sigla,
                OrgaoNome = i.Orgao.Nome,
                Versao = pdtic.Versao,
                Situacao = pdtic.Situacao,
                VigenciaInicio = pdtic.VigenciaInicio,
                VigenciaFim = pdtic.VigenciaFim,
                RegistradoExternamente = pdtic.RegistradoExternamente,
                AnteriorId = pdtic.AnteriorId,
                NivelId = nivel?.Id,
                NivelNome = nivel?.Nome,
                PodeEditar = _permissoes.PodeEditarPdtic(ctx, i.Orgao.Id) && PeEdicaoPdtic.ElaboracaoAberta(pdtic),
                CriadoEm = pdtic.CriadoEm,
                CriadoPor = pdtic.CriadoPor,
                CriadoPorNome = nomes.DeObrigatorio(pdtic.CriadoPor),
                EnviadoEm = pdtic.EnviadoEm,
                AprovadoEm = pdtic.AprovadoEm,
                PublicadoEm = pdtic.PublicadoEm,
                EncerradoEm = pdtic.EncerradoEm,
                EncerramentoMotivo = pdtic.EncerramentoMotivo,
                Deliberacao = deliberacoes.GetValueOrDefault(pdtic.Id),
                Revisao = PeEdicaoPdtic.EhRevisao(pdtic) && anteriores.TryGetValue(pdtic.AnteriorId!.Value, out var versaoAnterior)
                    ? new PePdticRevisaoResponse
                    {
                        AnteriorId = pdtic.AnteriorId!.Value,
                        AnteriorVersao = versaoAnterior,
                        Justificativa = pdtic.RevisaoJustificativa
                    }
                    : null
            };
        }).ToList();
    }
}
