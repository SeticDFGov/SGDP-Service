using System.Linq.Expressions;
using System.Text.RegularExpressions;
using api.Common;
using api.Contratacoes;
using demanda_service.Helpers;
using Microsoft.EntityFrameworkCore;
using Models.Contratacoes;
using Repositorio.Interface;
using service.Interface;

namespace service.Contratacoes;

/// <summary>
/// Regras dos processos de contratação em análise: situação derivada, validações
/// (formato SEI, unicidade entre ativos, cronologia dos checkpoints, restituição),
/// listagem filtrada, export CSV e painel de indicadores.
/// </summary>
public class CtrProcessoService : ICtrProcessoService
{
    /// <summary>Teto de linhas do export (a planilha da equipe é de dezenas de linhas).</summary>
    public const int LimiteExportacao = 5000;

    /// <summary>Máximo de processos parados listados no painel.</summary>
    public const int LimiteGargalos = 50;

    /// <summary>Máximo de concluídos na relação do painel (os de assinatura mais recente).</summary>
    public const int LimiteConcluidos = 50;

    /// <summary>Maior valor estimado que cabe na coluna numeric(18,2): 16 dígitos inteiros e os centavos.</summary>
    public const decimal ValorEstimadoMaximo = 9_999_999_999_999_999.99m;

    private const int PageSizeMaximo = 100;

    // Formato SEI: 00000-00000000/AAAA-DD
    // Também valida o processo de comunicação do TCDF na manifestação
    internal static readonly Regex FormatoSei = new(@"^\d{5}-\d{8}/\d{4}-\d{2}$", RegexOptions.Compiled);

    // Nº SEI do Formulário: texto livre, até o tamanho da coluna numero_sei_formulario
    public const int TamanhoNumeroSeiFormulario = 25;

    // Nº do contrato e documentos SEI (autorização e nota informativa): texto livre, até o
    // tamanho das colunas
    public const int TamanhoNumeroContrato = 60;
    public const int TamanhoDocumentoSei = 25;

    private static readonly string[] OrdenacoesValidas =
    {
        "NumeroProcesso", "OrgaoSigla", "ChegadaSgdi", "CategoriaObjeto", "CriadoEm", "Criticidade"
    };

    /// <summary>
    /// Ordem da criticidade na lista: Alta, Média, Baixa e por fim os sem criticidade.
    /// Expressão (não método) para o EF traduzir em CASE no banco.
    /// </summary>
    private static readonly Expression<Func<CtrProcesso, int>> OrdemCriticidade = p =>
        p.Criticidade == CtrDominios.Criticidade.Alta ? 0
        : p.Criticidade == CtrDominios.Criticidade.Media ? 1
        : p.Criticidade == CtrDominios.Criticidade.Baixa ? 2
        : 3;

    private readonly ICtrProcessoRepositorio _repositorio;

    public CtrProcessoService(ICtrProcessoRepositorio repositorio)
    {
        _repositorio = repositorio;
    }

    // ── Situação derivada e tempos ────────────────────────────────────────────

    /// <summary>
    /// A condição de cada situação, na ordem de prioridade de <see cref="CtrDominios.Situacao.Todos"/>
    /// (a primeira que se aplica vale). FONTE ÚNICA da situação: o cálculo em memória
    /// (<see cref="CalcularSituacao(CtrProcesso)"/>) compila estas expressões e o filtro no banco
    /// (<see cref="PredicadoSituacao"/>) as combina, então os dois não podem divergir.
    /// </summary>
    private static readonly (string Situacao, Expression<Func<CtrProcesso, bool>> Condicao)[] CondicoesSituacao =
    {
        // A assinatura encerra a supervisão, seja qual for o resto do trâmite
        (CtrDominios.Situacao.ContratoAssinado, p => p.DataAssinaturaContrato != null),
        (CtrDominios.Situacao.RestituidoOrgao, p => p.Restituido),
        // A nota informativa encerra a análise da SGDI (depois dela só se espera a assinatura)
        (CtrDominios.Situacao.NotaInformativaEnviada, p => p.NotaInformativaEnviadaEm != null),
        // Análise concluída pela devolução ao órgão OU pela devolução dispensada, mas só com o
        // retorno ao Gab SGDI: marcar "não se aplica" sozinho não conclui nada
        (CtrDominios.Situacao.AnaliseConcluida,
            p => p.RetornoOrgao != null || (p.RetornoOrgaoNaoSeAplica && p.RetornoGabSgdi != null)),
        (CtrDominios.Situacao.EsclarecimentosSolicitados,
            p => p.EsclarecimentoSolicitadoEm != null && p.EsclarecimentoRespondidoEm == null),
        (CtrDominios.Situacao.AguardandoAnaliseTecnica,
            p => p.AnaliseTecnicaEncaminhadaEm != null && p.AnaliseTecnicaRetornoEm == null),
        (CtrDominios.Situacao.RetornadoGabSgdi, p => p.RetornoGabSgdi != null),
        (CtrDominios.Situacao.EmAnaliseUgtic, p => p.ChegadaUgtic != null),
        // Vale também quando a UGTIC "não se aplica" (a etapa foi pulada de propósito)
        (CtrDominios.Situacao.EmAnaliseSubgd, p => p.ChegadaSubgd != null),
        (CtrDominios.Situacao.EmAnaliseSgdi, p => p.ChegadaSgdi != null),
        (CtrDominios.Situacao.SemMovimentacao, p => true)
    };

    private static readonly (string Situacao, Func<CtrProcesso, bool> Condicao)[] CondicoesCompiladas =
        CondicoesSituacao.Select(c => (c.Situacao, c.Condicao.Compile())).ToArray();

    /// <summary>
    /// Situação do processo, FONTE ÚNICA (ver <see cref="CondicoesSituacao"/>). Nunca é
    /// gravada: é sempre função das datas, da restituição e da nota informativa.
    /// </summary>
    public static string CalcularSituacao(CtrProcesso p) =>
        CondicoesCompiladas.First(c => c.Condicao(p)).Situacao;

    /// <summary>
    /// Data do fato que define a situação do processo (a resposta a chama SituacaoDesde): a
    /// assinatura, a restituição, o envio da nota, o retorno ao órgão (ou, com a devolução
    /// dispensada, o retorno ao Gab SGDI), o pedido de esclarecimento, o encaminhamento à
    /// análise técnica, o retorno ao Gab SGDI ou a chegada. Nula em "Sem movimentação".
    /// </summary>
    public static DateOnly? CalcularSituacaoDesde(CtrProcesso p) => CalcularSituacao(p) switch
    {
        CtrDominios.Situacao.ContratoAssinado => p.DataAssinaturaContrato,
        CtrDominios.Situacao.RestituidoOrgao => p.RestituidoEm,
        CtrDominios.Situacao.NotaInformativaEnviada => p.NotaInformativaEnviadaEm,
        CtrDominios.Situacao.AnaliseConcluida => p.RetornoOrgao ?? p.RetornoGabSgdi,
        CtrDominios.Situacao.EsclarecimentosSolicitados => p.EsclarecimentoSolicitadoEm,
        CtrDominios.Situacao.AguardandoAnaliseTecnica => p.AnaliseTecnicaEncaminhadaEm,
        CtrDominios.Situacao.RetornadoGabSgdi => p.RetornoGabSgdi,
        CtrDominios.Situacao.EmAnaliseUgtic => p.ChegadaUgtic,
        CtrDominios.Situacao.EmAnaliseSubgd => p.ChegadaSubgd,
        CtrDominios.Situacao.EmAnaliseSgdi => p.ChegadaSgdi,
        _ => null
    };

    /// <summary>
    /// Pedido de esclarecimento feito e ainda sem resposta — DERIVADO, nunca gravado. Desde
    /// 2026-10-13 também é uma situação ("Esclarecimentos solicitados"), quando nenhuma de
    /// prioridade maior se aplica; este sinal continua na resposta para os dias de espera.
    /// </summary>
    public static bool CalcularEsclarecimentoPendente(CtrProcesso p) =>
        CalcularEsclarecimentoPendente(p.EsclarecimentoSolicitadoEm, p.EsclarecimentoRespondidoEm);

    /// <inheritdoc cref="CalcularEsclarecimentoPendente(CtrProcesso)"/>
    public static bool CalcularEsclarecimentoPendente(DateOnly? solicitadoEm, DateOnly? respondidoEm) =>
        solicitadoEm != null && respondidoEm == null;

    /// <summary>
    /// Dias entre o pedido de esclarecimento e hoje; null quando não há pendência.
    /// Nunca negativo (o pedido não pode ser futuro, mas o piso fica explícito).
    /// </summary>
    public static int? CalcularDiasEsclarecimentoPendente(DateOnly? solicitadoEm, DateOnly? respondidoEm,
        DateOnly hoje)
    {
        if (!CalcularEsclarecimentoPendente(solicitadoEm, respondidoEm)) return null;

        var dias = hoje.DayNumber - solicitadoEm!.Value.DayNumber;
        return dias < 0 ? 0 : dias;
    }

    /// <summary>
    /// Maior data entre os cinco checkpoints, a restituição, o esclarecimento, a análise
    /// técnica e a nota informativa; null sem nenhuma. Pedir e responder esclarecimento,
    /// encaminhar para análise técnica, receber o retorno dela e enviar a nota informativa
    /// É movimentação do processo.
    /// </summary>
    public static DateOnly? CalcularUltimaMovimentacao(CtrProcesso p) => CalcularUltimaMovimentacao(
        p.ChegadaSgdi, p.ChegadaSubgd, p.ChegadaUgtic, p.RetornoGabSgdi, p.RetornoOrgao, p.RestituidoEm,
        p.EsclarecimentoSolicitadoEm, p.EsclarecimentoRespondidoEm,
        p.AnaliseTecnicaEncaminhadaEm, p.AnaliseTecnicaRetornoEm, p.NotaInformativaEnviadaEm);

    /// <inheritdoc cref="CalcularUltimaMovimentacao(CtrProcesso)"/>
    public static DateOnly? CalcularUltimaMovimentacao(params DateOnly?[] datas)
    {
        DateOnly? maior = null;
        foreach (var data in datas)
        {
            if (data == null) continue;
            if (maior == null || data.Value > maior.Value) maior = data;
        }
        return maior;
    }

    /// <summary>
    /// Dias entre a última movimentação (ou a criação, no dia civil de Brasília,
    /// quando não há nenhuma) e hoje. Nunca negativo.
    /// </summary>
    public static int CalcularDiasSemMovimento(DateOnly? ultimaMovimentacao, DateTime criadoEm, DateOnly hoje)
    {
        var referencia = ultimaMovimentacao
            ?? DateOnly.FromDateTime(DateTimeHelper.ToBrasilia(criadoEm));
        var dias = hoje.DayNumber - referencia.DayNumber;
        return dias < 0 ? 0 : dias;
    }

    public static DateOnly HojeBrasilia() => DateOnly.FromDateTime(DateTimeHelper.TodayBrasilia());

    /// <summary>
    /// Traduz a situação derivada em predicado sobre as colunas, para o filtro rodar
    /// no banco (nunca materializando a tabela). Null quando o valor não é do domínio.
    /// </summary>
    public static Expression<Func<CtrProcesso, bool>>? PredicadoSituacao(string? situacao)
    {
        var indice = Array.FindIndex(CondicoesSituacao, c => c.Situacao == situacao);
        if (indice < 0) return null;

        // A condição da situação E nenhuma das de prioridade maior, sobre um parâmetro só
        // (sem Invoke: o EF traduz a árvore inteira em SQL)
        var parametro = Expression.Parameter(typeof(CtrProcesso), "p");
        Expression CorpoDe(int i) =>
            new TrocaParametro(CondicoesSituacao[i].Condicao.Parameters[0], parametro)
                .Visit(CondicoesSituacao[i].Condicao.Body);

        var corpo = CorpoDe(indice);
        for (var anterior = indice - 1; anterior >= 0; anterior--)
            corpo = Expression.AndAlso(Expression.Not(CorpoDe(anterior)), corpo);

        return Expression.Lambda<Func<CtrProcesso, bool>>(corpo, parametro);
    }

    /// <summary>Troca o parâmetro de uma expressão (para juntar as condições num lambda só).</summary>
    private sealed class TrocaParametro : ExpressionVisitor
    {
        private readonly ParameterExpression _de;
        private readonly ParameterExpression _para;

        public TrocaParametro(ParameterExpression de, ParameterExpression para)
        {
            _de = de;
            _para = para;
        }

        protected override Expression VisitParameter(ParameterExpression node) => node == _de ? _para : node;
    }

    /// <summary>
    /// Pendência de esclarecimento como predicado sobre as duas colunas (é função
    /// delas), para o filtro rodar no banco.
    /// </summary>
    public static Expression<Func<CtrProcesso, bool>> PredicadoEsclarecimentoPendente(bool pendente) =>
        pendente
            ? p => p.EsclarecimentoSolicitadoEm != null && p.EsclarecimentoRespondidoEm == null
            : p => p.EsclarecimentoSolicitadoEm == null || p.EsclarecimentoRespondidoEm != null;

    // ── Validação (criar, editar, checkpoint e importação usam esta função) ────

    /// <summary>
    /// Normaliza (trim, sigla em caixa alta, restituição limpa quando desmarcada, hospedagem
    /// e área técnica na grafia do domínio, valor estimado em centavos, campos que dependem
    /// de uma data anulados sem ela) e valida o processo.
    /// <paramref name="numeroDuplicado"/> vem de quem chama (consulta ao banco no CRUD,
    /// dicionário em memória na importação).
    /// </summary>
    public static void ValidarProcesso(CtrProcesso p, bool numeroDuplicado)
    {
        p.NumeroProcesso = (p.NumeroProcesso ?? string.Empty).Trim();
        p.NumeroSeiFormulario = Limpar(p.NumeroSeiFormulario);
        p.OrgaoNome = (p.OrgaoNome ?? string.Empty).Trim();
        p.OrgaoSigla = (p.OrgaoSigla ?? string.Empty).Trim().ToUpperInvariant();
        p.ComplementoArea = Limpar(p.ComplementoArea);
        p.Objeto = (p.Objeto ?? string.Empty).Trim();
        p.CategoriaObjeto = (p.CategoriaObjeto ?? string.Empty).Trim();
        p.Observacao = Limpar(p.Observacao);
        p.RestituidoMotivo = Limpar(p.RestituidoMotivo);
        p.EtapaPlanejamento = Limpar(p.EtapaPlanejamento);
        p.Criticidade = Limpar(p.Criticidade);
        p.EsclarecimentoDescricao = Limpar(p.EsclarecimentoDescricao);
        p.EsclarecimentoDocumentoSei = Limpar(p.EsclarecimentoDocumentoSei);
        p.AnaliseTecnicaRetornoResumo = Limpar(p.AnaliseTecnicaRetornoResumo);
        p.NumeroContrato = Limpar(p.NumeroContrato);
        p.AutorizacaoDocumentoSei = Limpar(p.AutorizacaoDocumentoSei);
        p.NotaInformativaDocumentoSei = Limpar(p.NotaInformativaDocumentoSei);

        // O documento SEI da nota faz parte do envio: sem a data ele é anulado (gesto explícito
        // de quem limpou a data, como o documento do pedido de esclarecimento)
        if (p.NotaInformativaEnviadaEm == null) p.NotaInformativaDocumentoSei = null;

        // Hospedagem comparada sem caixa nem acento (o normalizador da categoria e dos
        // critérios) e gravada na grafia do domínio; o que não casar é recusado abaixo
        p.HospedagemCetic = Limpar(p.HospedagemCetic);
        if (p.HospedagemCetic != null)
            p.HospedagemCetic = CtrCsv.ResolverHospedagemCetic(p.HospedagemCetic) ?? p.HospedagemCetic;

        // Tipo da contratação na grafia do domínio, pela mesma comparação sem caixa nem acento
        p.TipoContratacao = Limpar(p.TipoContratacao);
        if (p.TipoContratacao != null)
            p.TipoContratacao = CtrDominios.TipoContratacao.Todos
                .FirstOrDefault(t => CtrCsv.Normalizar(t) == CtrCsv.Normalizar(p.TipoContratacao))
                ?? p.TipoContratacao;

        // Área técnica na grafia do domínio (SUBSIS/SUBINFRA), pela mesma comparação sem caixa
        p.AnaliseTecnicaArea = Limpar(p.AnaliseTecnicaArea);
        if (p.AnaliseTecnicaArea != null)
            p.AnaliseTecnicaArea = CtrDominios.AreaTecnica.Todos
                .FirstOrDefault(a => CtrCsv.Normalizar(a) == CtrCsv.Normalizar(p.AnaliseTecnicaArea))
                ?? p.AnaliseTecnicaArea;

        // Valor em centavos, como a coluna numeric(18,2) guarda (a resposta sai igual ao
        // gravado). Negativo não é arredondado: é recusado abaixo como veio
        if (p.ValorEstimado is { } valor && valor >= 0)
            p.ValorEstimado = Math.Round(valor, 2, MidpointRounding.AwayFromZero);

        // Com as respostas aos critérios, a criticidade é DERIVADA delas (fonte única
        // CtrCriticidade): o valor que veio no corpo é descartado. Sem respostas vale o
        // que veio (planilha antiga, processo classificado antes da regra automática).
        var criterios = CtrCriticidade.Desserializar(p.CriteriosCriticidade);
        if (criterios != null)
        {
            var normalizados = CtrCriticidade.Normalizar(criterios);
            p.CriteriosCriticidade = CtrCriticidade.Serializar(normalizados);
            p.Criticidade = CtrCriticidade.Calcular(normalizados);
        }

        // Limpar a data do pedido ANULA a descrição e o documento SEI do pedido
        // (normalização, como a restituição: é gesto explícito do usuário, não erro). A
        // RESPOSTA não entra aqui: ela é fato datado, e apagá-la em silêncio esconderia
        // perda de dado (na importação a linha passaria como "Atualizar" sem nada aparecer
        // na prévia). Vira erro, logo abaixo.
        if (p.EsclarecimentoSolicitadoEm == null)
        {
            p.EsclarecimentoDescricao = null;
            p.EsclarecimentoDocumentoSei = null;
        }

        // Análise técnica, com a mesma disciplina: sem a data do encaminhamento a área é
        // anulada, e sem a data do retorno o resumo dele também; o RETORNO sem encaminhamento
        // é fato datado e vira erro abaixo
        if (p.AnaliseTecnicaEncaminhadaEm == null) p.AnaliseTecnicaArea = null;
        if (p.AnaliseTecnicaRetornoEm == null) p.AnaliseTecnicaRetornoResumo = null;
        // Origem vazia = o caminho normal (o processo veio do órgão comunicante)
        p.Origem = Limpar(p.Origem) ?? CtrDominios.Origem.OrgaoComunicante;

        // Desmarcar a restituição ANULA data e motivo (normalização, não erro)
        if (!p.Restituido)
        {
            p.RestituidoEm = null;
            p.RestituidoMotivo = null;
        }

        if (string.IsNullOrWhiteSpace(p.NumeroProcesso))
            throw new ApiException(ErrorCode.CtrProcessoInvalido, "Informe o número do processo SEI.");

        if (!FormatoSei.IsMatch(p.NumeroProcesso))
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                $"Número de processo fora do formato SEI (00000-00000000/AAAA-DD): {p.NumeroProcesso}");

        if (numeroDuplicado)
            throw new ApiException(ErrorCode.CtrProcessoDuplicado,
                $"Já existe processo ativo com o número {p.NumeroProcesso}.");

        // Opcional e sem formato (desde 2026-09-25): é o número de um documento dentro do processo
        // SEI, como 213807905, e os formatos variam; só o tamanho da coluna é conferido
        if (p.NumeroSeiFormulario is { Length: > TamanhoNumeroSeiFormulario })
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                $"O Nº SEI do Formulário tem até {TamanhoNumeroSeiFormulario} caracteres.");

        if (string.IsNullOrWhiteSpace(p.OrgaoNome))
            // Neutra: vale para o órgão comunicante e para o órgão auditado da comunicação do TCDF
            throw new ApiException(ErrorCode.CtrProcessoInvalido, "Informe o nome do órgão.");

        if (string.IsNullOrWhiteSpace(p.OrgaoSigla))
            throw new ApiException(ErrorCode.CtrProcessoInvalido, "Informe a sigla do órgão.");

        if (string.IsNullOrWhiteSpace(p.Objeto))
            throw new ApiException(ErrorCode.CtrProcessoInvalido, "Informe o objeto da contratação.");

        if (!CtrDominios.CategoriaObjeto.Todos.Contains(p.CategoriaObjeto))
            throw new ApiException(ErrorCode.CtrDominioInvalido,
                $"Categoria do objeto inválida: {p.CategoriaObjeto}");

        if (p.UgticNaoSeAplica && p.ChegadaUgtic != null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Chegada à UGTIC: marque \"não se aplica\" ou informe a data, não os dois.");

        if (p.RetornoOrgaoNaoSeAplica && p.RetornoOrgao != null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Retorno ao órgão comunicante: marque \"não se aplica\" ou informe a data, não os dois.");

        if (p.EtapaPlanejamento != null && !CtrDominios.EtapaPlanejamento.Todos.Contains(p.EtapaPlanejamento))
            throw new ApiException(ErrorCode.CtrDominioInvalido,
                $"Etapa do planejamento inválida: {p.EtapaPlanejamento}");

        if (p.Criticidade != null && !CtrDominios.Criticidade.Todos.Contains(p.Criticidade))
            throw new ApiException(ErrorCode.CtrDominioInvalido, $"Criticidade inválida: {p.Criticidade}");

        if (!CtrDominios.Origem.Todos.Contains(p.Origem))
            throw new ApiException(ErrorCode.CtrDominioInvalido, $"Origem inválida: {p.Origem}");

        if (p.NumeroContrato is { Length: > TamanhoNumeroContrato })
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                $"O número do contrato tem até {TamanhoNumeroContrato} caracteres.");

        if (p.AutorizacaoDocumentoSei is { Length: > TamanhoDocumentoSei })
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                $"O Nº do documento SEI da autorização tem até {TamanhoDocumentoSei} caracteres.");

        if (p.NotaInformativaDocumentoSei is { Length: > TamanhoDocumentoSei })
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                $"O Nº do documento SEI da nota informativa tem até {TamanhoDocumentoSei} caracteres.");

        if (p.Origem == CtrDominios.Origem.AnteriorAoRegime)
            ValidarAnteriorAoRegime(p);

        if (p.HospedagemCetic != null && !CtrDominios.HospedagemCetic.Todos.Contains(p.HospedagemCetic))
            throw new ApiException(ErrorCode.CtrDominioInvalido,
                $"Hospedagem no CeTIC-DF inválida: {p.HospedagemCetic}");

        if (p.TipoContratacao != null && !CtrDominios.TipoContratacao.Todos.Contains(p.TipoContratacao))
            throw new ApiException(ErrorCode.CtrDominioInvalido,
                $"Tipo da contratação inválido: {p.TipoContratacao} (use {string.Join(" ou ", CtrDominios.TipoContratacao.Todos)}).");

        if (p.AnaliseTecnicaArea != null && !CtrDominios.AreaTecnica.Todos.Contains(p.AnaliseTecnicaArea))
            throw new ApiException(ErrorCode.CtrDominioInvalido,
                $"Área técnica inválida: {p.AnaliseTecnicaArea} (use {string.Join(" ou ", CtrDominios.AreaTecnica.Todos)}).");

        // Retorno sem encaminhamento é RECUSADO (não normalizado), como a resposta ao
        // esclarecimento sem o pedido
        if (p.AnaliseTecnicaEncaminhadaEm == null && p.AnaliseTecnicaRetornoEm != null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Informe a data do encaminhamento para análise técnica antes de registrar o retorno da área técnica.");

        if (p.AnaliseTecnicaEncaminhadaEm != null && p.AnaliseTecnicaArea == null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                $"Informe a área técnica ({string.Join(" ou ", CtrDominios.AreaTecnica.Todos)}) para onde o processo "
                + "foi encaminhado.");

        if (p.ValorEstimado < 0)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "O valor estimado da contratação não pode ser negativo.");

        if (p.ValorEstimado > ValorEstimadoMaximo)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "O valor estimado da contratação não pode passar de R$ 9.999.999.999.999.999,99.");

        // Resposta sem pedido é RECUSADA (não normalizada): é o que o contrato chama
        // de "resposta exige pedido", e a recusa é o que faz a linha aparecer na
        // prévia da importação em vez de sumir em silêncio
        if (p.EsclarecimentoSolicitadoEm == null && p.EsclarecimentoRespondidoEm != null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Informe a data do pedido de esclarecimento antes de registrar a resposta.");

        if (p.EsclarecimentoSolicitadoEm != null && p.EsclarecimentoDescricao == null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Informe o que foi pedido ao órgão no pedido de esclarecimentos.");

        if (p.Restituido && p.RestituidoEm == null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Processo restituído exige a data da restituição.");

        if (p.Restituido && string.IsNullOrWhiteSpace(p.RestituidoMotivo))
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Processo restituído exige o motivo da restituição.");

        ValidarCronologia(p);
    }

    /// <summary>
    /// Registro histórico (origem "Anterior ao regime"): exige o contrato assinado e o número
    /// dele (o número do processo, o órgão, o objeto e a categoria já são exigidos de todos).
    /// As datas do trâmite são opcionais, com a mesma cronologia. Os blocos que não existiam no
    /// regime anterior são RECUSADOS, não anulados (decisão de 2026-10-13: dado enviado e
    /// apagado em silêncio esconderia perda): critérios de criticidade, pedido de
    /// esclarecimentos, análise técnica, nota informativa e o Nº SEI do Formulário (o
    /// formulário de comunicação). Os riscos da contratação são recusados por quem grava
    /// (CriarAsync e AtualizarAsync); a marcação de um processo existente os apaga
    /// (<see cref="MarcarAnteriorAoRegimeAsync"/>).
    /// </summary>
    private static void ValidarAnteriorAoRegime(CtrProcesso p)
    {
        if (p.DataAssinaturaContrato == null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Informe a data de assinatura do contrato: a contratação anterior ao regime tem sempre contrato assinado.");

        if (p.NumeroContrato == null)
            throw new ApiException(ErrorCode.CtrProcessoInvalido, "Informe o número do contrato.");

        var naoAplicaveis = BlocosForaDoRegistroHistorico(p);
        if (naoAplicaveis.Count > 0)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "A contratação anterior ao regime não leva estes dados: "
                + string.Join(", ", naoAplicaveis) + ". Retire-os do registro.");
    }

    /// <summary>Os blocos que o registro histórico não leva e que estão preenchidos no processo.</summary>
    private static List<string> BlocosForaDoRegistroHistorico(CtrProcesso p)
    {
        var blocos = new List<string>();
        if (p.CriteriosCriticidade != null || p.Criticidade != null) blocos.Add("critérios de criticidade");
        if (p.EsclarecimentoSolicitadoEm != null || p.EsclarecimentoRespondidoEm != null)
            blocos.Add("pedido de esclarecimentos");
        if (p.AnaliseTecnicaEncaminhadaEm != null || p.AnaliseTecnicaRetornoEm != null) blocos.Add("análise técnica");
        if (p.NotaInformativaEnviadaEm != null) blocos.Add("nota informativa");
        if (p.NumeroSeiFormulario != null) blocos.Add("Nº SEI do Formulário");
        return blocos;
    }

    private static void ValidarCronologia(CtrProcesso p)
    {
        var hoje = HojeBrasilia();

        var etapas = new (string Nome, DateOnly? Data)[]
        {
            ("chegada à SGDI", p.ChegadaSgdi),
            ("chegada à SUBGD", p.ChegadaSubgd),
            ("chegada à UGTIC", p.ChegadaUgtic),
            ("retorno ao Gab SGDI", p.RetornoGabSgdi),
            ("retorno ao órgão comunicante", p.RetornoOrgao)
        };

        foreach (var (nome, data) in etapas)
        {
            if (data != null && data.Value > hoje)
                throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                    $"A data de {nome} ({data.Value:dd/MM/yyyy}) não pode ser futura.");
        }

        if (p.RestituidoEm != null && p.RestituidoEm.Value > hoje)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data da restituição ({p.RestituidoEm.Value:dd/MM/yyyy}) não pode ser futura.");

        // A assinatura NÃO entra na cronologia do trâmite: o TCDF também analisa
        // contrato já assinado (processo de origem TCDF), então assinatura anterior
        // à chegada na SGDI é legítima. Só não pode ser futura.
        if (p.DataAssinaturaContrato != null && p.DataAssinaturaContrato.Value > hoje)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data de assinatura do contrato ({p.DataAssinaturaContrato.Value:dd/MM/yyyy}) "
                + "não pode ser futura.");

        // Esclarecimento é sinal paralelo: não entra na cronologia do trâmite, mas
        // as duas datas são coerentes entre si e não podem ser futuras
        if (p.EsclarecimentoSolicitadoEm != null && p.EsclarecimentoSolicitadoEm.Value > hoje)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data do pedido de esclarecimentos ({p.EsclarecimentoSolicitadoEm.Value:dd/MM/yyyy}) "
                + "não pode ser futura.");

        if (p.EsclarecimentoRespondidoEm != null && p.EsclarecimentoRespondidoEm.Value > hoje)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data da resposta ao esclarecimento ({p.EsclarecimentoRespondidoEm.Value:dd/MM/yyyy}) "
                + "não pode ser futura.");

        if (p.EsclarecimentoRespondidoEm != null && p.EsclarecimentoSolicitadoEm != null
            && p.EsclarecimentoRespondidoEm.Value < p.EsclarecimentoSolicitadoEm.Value)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data da resposta ao esclarecimento ({p.EsclarecimentoRespondidoEm.Value:dd/MM/yyyy}) não pode "
                + $"ser anterior à data do pedido ({p.EsclarecimentoSolicitadoEm.Value:dd/MM/yyyy}).");

        // Análise técnica: também fora da cronologia do trâmite (a SGDI encaminha à área
        // técnica quando precisa), com as duas datas coerentes entre si e nenhuma futura
        if (p.AnaliseTecnicaEncaminhadaEm != null && p.AnaliseTecnicaEncaminhadaEm.Value > hoje)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data do encaminhamento para análise técnica ({p.AnaliseTecnicaEncaminhadaEm.Value:dd/MM/yyyy}) "
                + "não pode ser futura.");

        if (p.AnaliseTecnicaRetornoEm != null && p.AnaliseTecnicaRetornoEm.Value > hoje)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data do retorno da área técnica ({p.AnaliseTecnicaRetornoEm.Value:dd/MM/yyyy}) não pode ser futura.");

        if (p.AnaliseTecnicaRetornoEm != null && p.AnaliseTecnicaEncaminhadaEm != null
            && p.AnaliseTecnicaRetornoEm.Value < p.AnaliseTecnicaEncaminhadaEm.Value)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data do retorno da área técnica ({p.AnaliseTecnicaRetornoEm.Value:dd/MM/yyyy}) não pode ser "
                + $"anterior à data do encaminhamento ({p.AnaliseTecnicaEncaminhadaEm.Value:dd/MM/yyyy}).");

        // Nota informativa: fora da cronologia do trâmite (encerra a análise em qualquer etapa),
        // mas não é futura nem anterior à chegada à SGDI
        if (p.NotaInformativaEnviadaEm != null && p.NotaInformativaEnviadaEm.Value > hoje)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data do envio da nota informativa ({p.NotaInformativaEnviadaEm.Value:dd/MM/yyyy}) não pode ser futura.");

        if (p.NotaInformativaEnviadaEm != null && p.ChegadaSgdi != null
            && p.NotaInformativaEnviadaEm.Value < p.ChegadaSgdi.Value)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data do envio da nota informativa ({p.NotaInformativaEnviadaEm.Value:dd/MM/yyyy}) não pode ser "
                + $"anterior à data de chegada à SGDI ({p.ChegadaSgdi.Value:dd/MM/yyyy}).");

        // Cada etapa preenchida deve ser >= todas as anteriores preenchidas (lacunas são permitidas)
        for (var atual = 1; atual < etapas.Length; atual++)
        {
            if (etapas[atual].Data == null) continue;

            for (var anterior = 0; anterior < atual; anterior++)
            {
                if (etapas[anterior].Data == null) continue;

                if (etapas[atual].Data!.Value < etapas[anterior].Data!.Value)
                    throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                        $"A data de {etapas[atual].Nome} ({etapas[atual].Data!.Value:dd/MM/yyyy}) não pode ser "
                        + $"anterior à data de {etapas[anterior].Nome} ({etapas[anterior].Data!.Value:dd/MM/yyyy}).");
            }
        }

        if (p.RestituidoEm != null && p.ChegadaSgdi != null && p.RestituidoEm.Value < p.ChegadaSgdi.Value)
            throw new ApiException(ErrorCode.CtrDatasIncoerentes,
                $"A data da restituição ({p.RestituidoEm.Value:dd/MM/yyyy}) não pode ser anterior à data de "
                + $"chegada à SGDI ({p.ChegadaSgdi.Value:dd/MM/yyyy}).");
    }

    /// <summary>
    /// Apagar a criticidade de um processo que já tem manifestação do inciso I é
    /// RECUSADO: o despacho a reporta e sairia com o "[Alta/Média/Baixa]" do papel.
    /// Simétrica à exigência da criação da manifestação — e protege também o CHECK
    /// antigo que o Down da migration da rodada anterior recria.
    /// </summary>
    public static void ValidarCriticidadeNaoRemovida(string? anterior, string? nova, bool temIncisoI)
    {
        if (!temIncisoI) return;
        if (string.IsNullOrWhiteSpace(anterior)) return;
        if (!string.IsNullOrWhiteSpace(nova)) return;

        throw new ApiException(ErrorCode.CtrProcessoInvalido,
            "Não é possível remover a criticidade: o processo já tem manifestação do inciso I, "
            + "que a reporta ao TCDF.");
    }

    private static string? Limpar(string? valor) =>
        string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();

    // ── Listagem, siglas e export ─────────────────────────────────────────────

    public async Task<PagedResponse<CtrProcessoResponse>> ListarAsync(CtrProcessoFiltro filtro)
    {
        var query = AplicarFiltros(_repositorio.QueryAtivos(), filtro);

        // PagedRequest é compartilhado com o resto do SGDP e não valida os limites:
        // saneia aqui (piso e teto), sem tocar na classe comum.
        var pageSize = Math.Clamp(filtro.PageSize, 1, PageSizeMaximo);
        var page = Math.Clamp(filtro.Page, 1, int.MaxValue / pageSize);
        var skip = (page - 1) * pageSize;

        var totalItems = await query.CountAsync();
        var processos = await Ordenar(query, filtro).Skip(skip).Take(pageSize).ToListAsync();

        var itens = await MapearComManifestacoesAsync(processos);
        return new PagedResponse<CtrProcessoResponse>(itens, totalItems, page, pageSize);
    }

    public async Task<List<string>> ListarSiglasAsync() => await _repositorio.ListarSiglasAsync();

    public async Task<byte[]> ExportarCsvAsync(CtrProcessoFiltro filtro)
    {
        var query = AplicarFiltros(_repositorio.QueryAtivos(), filtro);
        var processos = await Ordenar(query, filtro).Take(LimiteExportacao).ToListAsync();

        var hoje = HojeBrasilia();
        var linhas = processos.Select(p => MapProcesso(p, hoje)).ToList();
        return CtrCsv.Escrever(linhas);
    }

    /// <param name="incluirConcluidosSempre">O relatório de tempos traz sempre os de contrato assinado.</param>
    private static IQueryable<CtrProcesso> AplicarFiltros(IQueryable<CtrProcesso> query, CtrProcessoFiltro filtro,
        bool incluirConcluidosSempre = false)
    {
        if (!string.IsNullOrWhiteSpace(filtro.Filtro))
        {
            var termo = filtro.Filtro.Trim().ToLower();
            // O número do contrato entra na busca (é o que identifica o registro histórico); o
            // teste de nulo vem antes do ToLower por causa do InMemory
            query = query.Where(p =>
                p.NumeroProcesso.ToLower().Contains(termo) ||
                p.OrgaoNome.ToLower().Contains(termo) ||
                p.OrgaoSigla.ToLower().Contains(termo) ||
                p.Objeto.ToLower().Contains(termo) ||
                (p.NumeroContrato != null && p.NumeroContrato.ToLower().Contains(termo)));
        }

        if (!string.IsNullOrWhiteSpace(filtro.Categoria))
            query = query.Where(p => p.CategoriaObjeto == filtro.Categoria);

        if (!string.IsNullOrWhiteSpace(filtro.Sigla))
        {
            var sigla = filtro.Sigla.Trim().ToUpperInvariant();
            query = query.Where(p => p.OrgaoSigla == sigla);
        }

        if (filtro.Restituidos != null)
        {
            // Compara bool com bool (e não com bool?): não depende da semântica de
            // nulo que cada provider traduz à sua maneira
            var restituidos = filtro.Restituidos.Value;
            query = query.Where(p => p.Restituido == restituidos);
        }

        if (filtro.De != null)
            query = query.Where(p => p.ChegadaSgdi != null && p.ChegadaSgdi >= filtro.De);

        if (filtro.Ate != null)
            query = query.Where(p => p.ChegadaSgdi != null && p.ChegadaSgdi <= filtro.Ate);

        if (!string.IsNullOrWhiteSpace(filtro.Situacao))
        {
            // Situação fora do domínio devolve VAZIO: filtro que o servidor não
            // entende não pode virar "todos" em silêncio
            var predicado = PredicadoSituacao(filtro.Situacao);
            query = predicado != null ? query.Where(predicado) : query.Where(p => false);
        }

        // Os de contrato assinado ficam FORA da lista e do export por padrão: entram só quando
        // pedidos (IncluirConcluidos), quando a situação filtrada é a deles ou na lista dos
        // registros históricos (origem "Anterior ao regime"), que têm todos o contrato assinado
        if (!incluirConcluidosSempre && !filtro.IncluirConcluidos && string.IsNullOrWhiteSpace(filtro.Situacao)
            && filtro.Origem?.Trim() != CtrDominios.Origem.AnteriorAoRegime)
            query = query.Where(p => p.DataAssinaturaContrato == null);

        if (!string.IsNullOrWhiteSpace(filtro.EtapaPlanejamento))
        {
            var etapa = filtro.EtapaPlanejamento.Trim();
            query = CtrDominios.EtapaPlanejamento.Todos.Contains(etapa)
                ? query.Where(p => p.EtapaPlanejamento == etapa)
                : query.Where(p => false);
        }

        if (!string.IsNullOrWhiteSpace(filtro.Criticidade))
        {
            var criticidade = filtro.Criticidade.Trim();
            query = CtrDominios.Criticidade.Todos.Contains(criticidade)
                ? query.Where(p => p.Criticidade == criticidade)
                : query.Where(p => false);
        }

        if (!string.IsNullOrWhiteSpace(filtro.Origem))
        {
            var origem = filtro.Origem.Trim();
            query = CtrDominios.Origem.Todos.Contains(origem)
                ? query.Where(p => p.Origem == origem)
                : query.Where(p => false);
        }

        if (!string.IsNullOrWhiteSpace(filtro.TipoContratacao))
        {
            // "Não informado" é a chave do painel para o tipo nulo; o resto, só o domínio
            var tipo = filtro.TipoContratacao.Trim();
            if (tipo == CtrDominios.TipoContratacao.NaoInformado)
                query = query.Where(p => p.TipoContratacao == null);
            else
                query = CtrDominios.TipoContratacao.Todos.Contains(tipo)
                    ? query.Where(p => p.TipoContratacao == tipo)
                    : query.Where(p => false);
        }

        if (filtro.EsclarecimentoPendente != null)
            query = query.Where(PredicadoEsclarecimentoPendente(filtro.EsclarecimentoPendente.Value));

        if (!string.IsNullOrWhiteSpace(filtro.NivelRiscoDeclarado))
        {
            // Nível MÁXIMO como predicado EF sobre os pares da matriz (nada materializado);
            // mesma regra dos demais filtros de domínio: fora dele, lista vazia
            var predicado = CtrClassificacaoRisco.PredicadoNivelRiscoDeclarado(filtro.NivelRiscoDeclarado.Trim());
            query = predicado != null ? query.Where(predicado) : query.Where(p => false);
        }

        return query;
    }

    private static IQueryable<CtrProcesso> Ordenar(IQueryable<CtrProcesso> query, CtrProcessoFiltro filtro)
    {
        var campo = filtro.OrderBy != null && OrdenacoesValidas.Contains(filtro.OrderBy) ? filtro.OrderBy : null;
        var asc = filtro.IsAscending;

        return campo switch
        {
            "NumeroProcesso" => asc
                ? query.OrderBy(p => p.NumeroProcesso).ThenByDescending(p => p.Id)
                : query.OrderByDescending(p => p.NumeroProcesso).ThenByDescending(p => p.Id),
            "OrgaoSigla" => asc
                ? query.OrderBy(p => p.OrgaoSigla).ThenByDescending(p => p.Id)
                : query.OrderByDescending(p => p.OrgaoSigla).ThenByDescending(p => p.Id),
            "CategoriaObjeto" => asc
                ? query.OrderBy(p => p.CategoriaObjeto).ThenByDescending(p => p.Id)
                : query.OrderByDescending(p => p.CategoriaObjeto).ThenByDescending(p => p.Id),
            "CriadoEm" => asc
                ? query.OrderBy(p => p.CriadoEm).ThenByDescending(p => p.Id)
                : query.OrderByDescending(p => p.CriadoEm).ThenByDescending(p => p.Id),
            // ChegadaSgdi: nulos SEMPRE por último
            "ChegadaSgdi" when asc => query
                .OrderBy(p => p.ChegadaSgdi == null).ThenBy(p => p.ChegadaSgdi).ThenByDescending(p => p.Id),
            "ChegadaSgdi" => query
                .OrderBy(p => p.ChegadaSgdi == null).ThenByDescending(p => p.ChegadaSgdi).ThenByDescending(p => p.Id),
            // Criticidade (e o padrão): da mais alta para a mais baixa, os sem criticidade no
            // fim e, dentro de cada uma, a chegada mais recente primeiro (nulos por último)
            "Criticidade" when !asc => query
                .OrderByDescending(OrdemCriticidade)
                .ThenBy(p => p.ChegadaSgdi == null).ThenByDescending(p => p.ChegadaSgdi).ThenByDescending(p => p.Id),
            _ => query
                .OrderBy(OrdemCriticidade)
                .ThenBy(p => p.ChegadaSgdi == null).ThenByDescending(p => p.ChegadaSgdi).ThenByDescending(p => p.Id)
        };
    }

    // ── CRUD ──────────────────────────────────────────────────────────────────

    public async Task<CtrProcesso?> GetEntidadeAsync(long id)
    {
        var processo = await _repositorio.GetByIdAsync(id);
        return processo is { Ativo: true } ? processo : null;
    }

    public async Task<CtrProcessoResponse> GetAsync(long id)
    {
        var processo = await GetEntidadeAsync(id)
            ?? throw new ApiException(ErrorCode.CtrProcessoNaoEncontrado);

        return await MapearDetalheAsync(processo);
    }

    public async Task<CtrProcessoResponse> CriarAsync(CtrProcessoCreateDTO dto, CtrUserContext ctx)
    {
        var agora = DateTime.UtcNow;
        var processo = new CtrProcesso
        {
            CriadoEm = agora,
            CriadoPor = ctx.Email
        };
        AplicarDto(processo, dto);

        ValidarProcesso(processo, await _repositorio.NumeroDuplicadoAsync(processo.NumeroProcesso, null));
        RecusarRiscosNoRegistroHistorico(processo, dto.ClassificacaoRisco);

        // Nula ou vazia = processo sem riscos da contratação; enviada, cada risco é validado
        var riscos = dto.ClassificacaoRisco != null
            ? NovosRiscos(processo, CtrClassificacaoRisco.Avaliar(dto.ClassificacaoRisco), ctx.Email, agora)
            : new List<CtrRiscoDeclarado>();

        _repositorio.Add(processo);
        foreach (var risco in riscos) _repositorio.AddRiscoDeclarado(risco);
        await _repositorio.SaveChangesAsync();

        return MapDetalhe(processo, riscos, HojeBrasilia());
    }

    public async Task<CtrProcessoResponse> AtualizarAsync(long id, CtrProcessoUpdateDTO dto, CtrUserContext ctx)
    {
        var processo = await GetEntidadeAsync(id)
            ?? throw new ApiException(ErrorCode.CtrProcessoNaoEncontrado);

        // Substituir e remover os riscos no mesmo pedido é ambíguo: recusado
        if (dto.ClassificacaoRisco != null && dto.LimparClassificacaoRisco)
            throw new ApiException(ErrorCode.CtrClassificacaoRiscoInvalida,
                "Envie os riscos da contratação ou o pedido para removê-los, não os dois.");

        // Valida num candidato solto: edição recusada não pode deixar rastro na
        // entidade rastreada pelo contexto
        var candidato = Clonar(processo);
        AplicarDto(candidato, dto);

        // Origem ausente no corpo PRESERVA a gravada: "vazio = Órgão comunicante"
        // vale só na criação (o front antigo não manda o campo, e resetar a origem
        // de um processo do TCDF numa edição qualquer é perda de dado silenciosa)
        if (string.IsNullOrWhiteSpace(dto.Origem)) candidato.Origem = processo.Origem;

        ValidarMudancaDeOrigem(processo.Origem, candidato.Origem);

        // Respostas aos critérios ausentes no corpo PRESERVAM as gravadas (o front só as
        // manda quando o usuário as avaliou); com elas gravadas a criticidade é recalculada
        // na validação, e o Criticidade do corpo só vale para processo ainda sem respostas.
        // Enviadas sem responder ao II, a resposta gravada à pergunta ANTERIOR dele fica
        // (é a referência que a tela mostra até alguém responder à pergunta nova)
        candidato.CriteriosCriticidade = dto.CriteriosCriticidade == null
            ? processo.CriteriosCriticidade
            : CtrCriticidade.ManterRespostaPerguntaAnteriorII(candidato.CriteriosCriticidade, processo.CriteriosCriticidade);

        ValidarProcesso(candidato, await _repositorio.NumeroDuplicadoAsync(candidato.NumeroProcesso, processo.Id));
        ValidarCriticidadeNaoRemovida(processo.Criticidade, candidato.Criticidade,
            await _repositorio.TemManifestacaoIncisoIAsync(processo.Id));
        RecusarRiscosNoRegistroHistorico(candidato, dto.ClassificacaoRisco);

        // Os riscos também são validados por inteiro ANTES de qualquer escrita (Avaliar é
        // pura). Limpar equivale a mandar a lista vazia. Sem nenhum dos dois, os gravados
        // ficam intactos: ausência de dado nunca apaga dado gravado.
        var mexeNosRiscos = dto.ClassificacaoRisco != null || dto.LimparClassificacaoRisco;
        var riscosEnviados = dto.ClassificacaoRisco != null
            ? CtrClassificacaoRisco.Avaliar(dto.ClassificacaoRisco)
            : new List<CtrClassificacaoRisco.RiscoAvaliado>();
        var riscosAnteriores = mexeNosRiscos
            ? await _repositorio.ListarRiscosDeclaradosAsync(processo.Id)
            : new List<CtrRiscoDeclarado>();

        // Reenvio IDÊNTICO ao gravado (conteúdo normalizado, sem ordem) não substitui
        // nada: nem os Ids dos riscos nem o registro de quem/quando mudam
        var substituiRiscos = mexeNosRiscos
            && !CtrClassificacaoRisco.MesmosRiscos(riscosAnteriores, riscosEnviados);

        var agora = DateTime.UtcNow;
        AplicarDto(processo, DtoDe(candidato));
        processo.AlteradoEm = agora;
        processo.AlteradoPor = ctx.Email;

        if (mexeNosRiscos)
        {
            // O questionário antigo do PGIA sai de vez quando os riscos são mexidos
            DescartarQuestionarioLegado(processo);

            if (substituiRiscos)
            {
                _repositorio.RemoverRiscosDeclarados(riscosAnteriores);
                foreach (var risco in NovosRiscos(processo, riscosEnviados, ctx.Email, agora))
                    _repositorio.AddRiscoDeclarado(risco);
            }
        }

        await _repositorio.SaveChangesAsync();
        return await MapearDetalheAsync(processo);
    }

    /// <summary>
    /// Entrar ou sair do registro histórico tem regra própria (exige o contrato assinado e apaga
    /// o que o histórico não leva): só pela ação de marcar e desfazer. Vale para o PUT do
    /// processo e para a importação de processo existente.
    /// </summary>
    public static void ValidarMudancaDeOrigem(string anterior, string? nova)
    {
        if ((nova?.Trim() == CtrDominios.Origem.AnteriorAoRegime) != (anterior == CtrDominios.Origem.AnteriorAoRegime))
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Para marcar ou desfazer a contratação anterior ao regime, use a ação própria do processo.");
    }

    /// <summary>
    /// O registro histórico não leva riscos da contratação: a lista enviada com algum risco é
    /// recusada (nula ou vazia passa; vazia só confirma que não há nenhum).
    /// </summary>
    private static void RecusarRiscosNoRegistroHistorico(CtrProcesso processo, CtrClassificacaoRiscoDTO? riscos)
    {
        if (processo.Origem == CtrDominios.Origem.AnteriorAoRegime && riscos is { RiscosDeclarados.Count: > 0 })
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "A contratação anterior ao regime não leva estes dados: riscos da contratação. Retire-os do registro.");
    }

    public async Task<CtrProcessoResponse> MarcarAnteriorAoRegimeAsync(long id, CtrAnteriorAoRegimeDTO dto,
        CtrUserContext ctx)
    {
        var processo = await GetEntidadeAsync(id)
            ?? throw new ApiException(ErrorCode.CtrProcessoNaoEncontrado);

        if (processo.Origem != CtrDominios.Origem.OrgaoComunicante
            && processo.Origem != CtrDominios.Origem.AnteriorAoRegime)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "Só um processo de supervisão contínua (origem Órgão comunicante) pode ser marcado como "
                + "contratação anterior ao regime.");

        var candidato = Clonar(processo);
        var apagaRiscos = false;

        if (dto.Anterior)
        {
            if (processo.DataAssinaturaContrato == null)
                throw new ApiException(ErrorCode.CtrProcessoInvalido,
                    "Só um processo com contrato assinado pode ser marcado como contratação anterior ao regime. "
                    + "Registre antes a data de assinatura do contrato.");

            candidato.NumeroContrato = Limpar(dto.NumeroContrato) ?? processo.NumeroContrato;
            if (candidato.NumeroContrato == null)
                throw new ApiException(ErrorCode.CtrProcessoInvalido,
                    "Informe o número do contrato para marcar a contratação como anterior ao regime.");

            // Marcar é o gesto explícito que tira do processo o que o registro histórico não
            // leva (a validação da origem os recusaria). Desfazer não os traz de volta
            candidato.Origem = CtrDominios.Origem.AnteriorAoRegime;
            candidato.CriteriosCriticidade = null;
            candidato.Criticidade = null;
            candidato.EsclarecimentoSolicitadoEm = null;
            candidato.EsclarecimentoRespondidoEm = null;
            candidato.AnaliseTecnicaEncaminhadaEm = null;
            candidato.AnaliseTecnicaRetornoEm = null;
            candidato.NotaInformativaEnviadaEm = null;
            candidato.NumeroSeiFormulario = null;
            apagaRiscos = processo.Origem != CtrDominios.Origem.AnteriorAoRegime;

            // A manifestação do inciso I reporta a criticidade ao TCDF: com ela, não se apaga
            if (processo.Criticidade != null && await _repositorio.TemManifestacaoIncisoIAsync(processo.Id))
                throw new ApiException(ErrorCode.CtrProcessoInvalido,
                    "Não é possível marcar como contratação anterior ao regime: o processo já tem manifestação "
                    + "do inciso I, que reporta a criticidade ao TCDF.");
        }
        else
        {
            // Desfazer devolve o processo à supervisão contínua
            candidato.Origem = CtrDominios.Origem.OrgaoComunicante;
        }

        ValidarProcesso(candidato, await _repositorio.NumeroDuplicadoAsync(candidato.NumeroProcesso, processo.Id));

        var mudou = candidato.Origem != processo.Origem || candidato.NumeroContrato != processo.NumeroContrato;
        if (!mudou) return await MapearDetalheAsync(processo);

        AplicarDto(processo, DtoDe(candidato));
        processo.AlteradoEm = DateTime.UtcNow;
        processo.AlteradoPor = ctx.Email;

        if (apagaRiscos)
        {
            DescartarQuestionarioLegado(processo);
            _repositorio.RemoverRiscosDeclarados(await _repositorio.ListarRiscosDeclaradosAsync(processo.Id));
        }

        await _repositorio.SaveChangesAsync();
        return await MapearDetalheAsync(processo);
    }

    public async Task ExcluirAsync(long id, CtrUserContext ctx)
    {
        var processo = await GetEntidadeAsync(id)
            ?? throw new ApiException(ErrorCode.CtrProcessoNaoEncontrado);

        // Soft delete: as manifestações somem junto das listas (todas filtram por processo ativo)
        processo.Ativo = false;
        processo.AlteradoEm = DateTime.UtcNow;
        processo.AlteradoPor = ctx.Email;

        await _repositorio.SaveChangesAsync();
    }

    public async Task<CtrProcessoResponse> RegistrarCheckpointAsync(long id, CtrCheckpointDTO dto, CtrUserContext ctx)
    {
        var processo = await GetEntidadeAsync(id)
            ?? throw new ApiException(ErrorCode.CtrProcessoNaoEncontrado);

        var etapa = (dto.Etapa ?? string.Empty).Trim();
        if (!CtrDominios.Etapa.Todos.Contains(etapa))
            throw new ApiException(ErrorCode.CtrDominioInvalido, $"Etapa inválida: {dto.Etapa}");

        if (dto.NaoSeAplica != null
            && etapa != CtrDominios.Etapa.ChegadaUgtic && etapa != CtrDominios.Etapa.RetornoOrgao)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "\"Não se aplica\" só vale para a chegada à UGTIC e para o retorno ao órgão comunicante.");

        // O documento SEI só acompanha a nota informativa (ausente ou vazio nas outras etapas
        // não muda nada: o front pode mandar a chave vazia)
        if (!string.IsNullOrWhiteSpace(dto.DocumentoSei) && etapa != CtrDominios.Etapa.NotaInformativa)
            throw new ApiException(ErrorCode.CtrProcessoInvalido,
                "O número do documento SEI só vale para a nota informativa.");

        // Aplica no candidato e só grava depois de validar (checkpoint incoerente
        // não pode deixar rastro na entidade rastreada)
        var candidato = Clonar(processo);
        switch (etapa)
        {
            case CtrDominios.Etapa.ChegadaSgdi:
                candidato.ChegadaSgdi = dto.Data;
                break;
            case CtrDominios.Etapa.ChegadaSubgd:
                candidato.ChegadaSubgd = dto.Data;
                break;
            case CtrDominios.Etapa.ChegadaUgtic:
                if (dto.NaoSeAplica == true)
                {
                    // Marcar "não se aplica" limpa a data da etapa pulada
                    candidato.UgticNaoSeAplica = true;
                    candidato.ChegadaUgtic = null;
                }
                else
                {
                    // Informar a data É o gesto de reativar a etapa: desmarca o
                    // "não se aplica" em vez de cair na validação de incoerência
                    if (dto.NaoSeAplica == false || dto.Data != null) candidato.UgticNaoSeAplica = false;
                    candidato.ChegadaUgtic = dto.Data;
                }
                break;
            case CtrDominios.Etapa.RetornoGabSgdi:
                candidato.RetornoGabSgdi = dto.Data;
                break;
            case CtrDominios.Etapa.RetornoOrgao:
                // Mesma simetria da UGTIC: marcar "não se aplica" limpa a data e
                // informar a data desmarca o flag (é o gesto de reativar a etapa)
                if (dto.NaoSeAplica == true)
                {
                    candidato.RetornoOrgaoNaoSeAplica = true;
                    candidato.RetornoOrgao = null;
                }
                else
                {
                    if (dto.NaoSeAplica == false || dto.Data != null) candidato.RetornoOrgaoNaoSeAplica = false;
                    candidato.RetornoOrgao = dto.Data;
                }
                break;
            case CtrDominios.Etapa.AssinaturaContrato:
                // A data final: com ela a supervisão termina (limpar reabre)
                candidato.DataAssinaturaContrato = dto.Data;
                break;
            case CtrDominios.Etapa.NotaInformativa:
                // A data e o documento seguem o corpo; sem a data, a validação anula o documento
                candidato.NotaInformativaEnviadaEm = dto.Data;
                candidato.NotaInformativaDocumentoSei = dto.DocumentoSei;
                break;
        }

        ValidarProcesso(candidato, await _repositorio.NumeroDuplicadoAsync(candidato.NumeroProcesso, processo.Id));

        // O checkpoint nunca toca a classificação de riscos (AplicarDto não a copia)
        AplicarDto(processo, DtoDe(candidato));
        processo.AlteradoEm = DateTime.UtcNow;
        processo.AlteradoPor = ctx.Email;

        await _repositorio.SaveChangesAsync();
        return await MapearDetalheAsync(processo);
    }

    /// <summary>
    /// Copia o DTO para a entidade (create e update têm a mesma forma). NÃO copia a
    /// classificação de riscos de propósito: importação e checkpoint passam por aqui e
    /// não podem tocá-la — ela só entra por <see cref="AplicarClassificacao"/>.
    /// </summary>
    public static void AplicarDto(CtrProcesso processo, CtrProcessoCreateDTO dto)
    {
        processo.NumeroProcesso = dto.NumeroProcesso;
        processo.NumeroSeiFormulario = dto.NumeroSeiFormulario;
        processo.OrgaoNome = dto.OrgaoNome;
        processo.OrgaoSigla = dto.OrgaoSigla;
        processo.ComplementoArea = dto.ComplementoArea;
        processo.Objeto = dto.Objeto;
        processo.CategoriaObjeto = dto.CategoriaObjeto;
        processo.ChegadaSgdi = dto.ChegadaSgdi;
        processo.ChegadaSubgd = dto.ChegadaSubgd;
        processo.ChegadaUgtic = dto.ChegadaUgtic;
        processo.UgticNaoSeAplica = dto.UgticNaoSeAplica;
        processo.RetornoGabSgdi = dto.RetornoGabSgdi;
        processo.RetornoOrgao = dto.RetornoOrgao;
        processo.RetornoOrgaoNaoSeAplica = dto.RetornoOrgaoNaoSeAplica;
        // A análise técnica segue o corpo (nulo limpa), como os dados da contratação: o
        // formulário manda os quatro; o checkpoint passa o DtoDe do próprio processo
        processo.AnaliseTecnicaEncaminhadaEm = dto.AnaliseTecnicaEncaminhadaEm;
        processo.AnaliseTecnicaArea = dto.AnaliseTecnicaArea;
        processo.AnaliseTecnicaRetornoEm = dto.AnaliseTecnicaRetornoEm;
        processo.AnaliseTecnicaRetornoResumo = dto.AnaliseTecnicaRetornoResumo;
        processo.EtapaPlanejamento = dto.EtapaPlanejamento;
        processo.DataAssinaturaContrato = dto.DataAssinaturaContrato;
        // Os quatro de 2026-10-13 seguem o corpo (nulo limpa), como os outros campos novos; o
        // checkpoint passa o DtoDe do próprio processo (só a etapa da nota muda a nota)
        processo.NumeroContrato = dto.NumeroContrato;
        processo.AutorizacaoDocumentoSei = dto.AutorizacaoDocumentoSei;
        processo.NotaInformativaEnviadaEm = dto.NotaInformativaEnviadaEm;
        processo.NotaInformativaDocumentoSei = dto.NotaInformativaDocumentoSei;
        processo.Criticidade = dto.Criticidade;
        processo.CriteriosCriticidade = dto.CriteriosCriticidade == null
            ? null
            : CtrCriticidade.Serializar(dto.CriteriosCriticidade);
        processo.Origem = dto.Origem ?? CtrDominios.Origem.OrgaoComunicante;
        // Os três seguem o corpo (nulo limpa): o formulário os manda sempre. O checkpoint
        // passa por aqui com o DtoDe do próprio processo, então nunca os altera
        processo.ValorEstimado = dto.ValorEstimado;
        processo.HospedagemCetic = dto.HospedagemCetic;
        processo.UsaGdfnet = dto.UsaGdfnet;
        // Segue o corpo (nulo limpa), como os dados da contratação
        processo.TipoContratacao = dto.TipoContratacao;
        processo.EsclarecimentoSolicitadoEm = dto.EsclarecimentoSolicitadoEm;
        processo.EsclarecimentoDescricao = dto.EsclarecimentoDescricao;
        processo.EsclarecimentoDocumentoSei = dto.EsclarecimentoDocumentoSei;
        processo.EsclarecimentoRespondidoEm = dto.EsclarecimentoRespondidoEm;
        processo.Restituido = dto.Restituido;
        processo.RestituidoEm = dto.RestituidoEm;
        processo.RestituidoMotivo = dto.RestituidoMotivo;
        processo.Observacao = dto.Observacao;
    }

    /// <summary>DTO a partir da entidade (valores já normalizados pela validação).</summary>
    public static CtrProcessoCreateDTO DtoDe(CtrProcesso p) => new()
    {
        NumeroProcesso = p.NumeroProcesso,
        NumeroSeiFormulario = p.NumeroSeiFormulario,
        OrgaoNome = p.OrgaoNome,
        OrgaoSigla = p.OrgaoSigla,
        ComplementoArea = p.ComplementoArea,
        Objeto = p.Objeto,
        CategoriaObjeto = p.CategoriaObjeto,
        ChegadaSgdi = p.ChegadaSgdi,
        ChegadaSubgd = p.ChegadaSubgd,
        ChegadaUgtic = p.ChegadaUgtic,
        UgticNaoSeAplica = p.UgticNaoSeAplica,
        RetornoGabSgdi = p.RetornoGabSgdi,
        RetornoOrgao = p.RetornoOrgao,
        RetornoOrgaoNaoSeAplica = p.RetornoOrgaoNaoSeAplica,
        AnaliseTecnicaEncaminhadaEm = p.AnaliseTecnicaEncaminhadaEm,
        AnaliseTecnicaArea = p.AnaliseTecnicaArea,
        AnaliseTecnicaRetornoEm = p.AnaliseTecnicaRetornoEm,
        AnaliseTecnicaRetornoResumo = p.AnaliseTecnicaRetornoResumo,
        EtapaPlanejamento = p.EtapaPlanejamento,
        DataAssinaturaContrato = p.DataAssinaturaContrato,
        NumeroContrato = p.NumeroContrato,
        AutorizacaoDocumentoSei = p.AutorizacaoDocumentoSei,
        NotaInformativaEnviadaEm = p.NotaInformativaEnviadaEm,
        NotaInformativaDocumentoSei = p.NotaInformativaDocumentoSei,
        Criticidade = p.Criticidade,
        CriteriosCriticidade = CtrCriticidade.Desserializar(p.CriteriosCriticidade),
        Origem = p.Origem,
        ValorEstimado = p.ValorEstimado,
        HospedagemCetic = p.HospedagemCetic,
        UsaGdfnet = p.UsaGdfnet,
        TipoContratacao = p.TipoContratacao,
        EsclarecimentoSolicitadoEm = p.EsclarecimentoSolicitadoEm,
        EsclarecimentoDescricao = p.EsclarecimentoDescricao,
        EsclarecimentoDocumentoSei = p.EsclarecimentoDocumentoSei,
        EsclarecimentoRespondidoEm = p.EsclarecimentoRespondidoEm,
        Restituido = p.Restituido,
        RestituidoEm = p.RestituidoEm,
        RestituidoMotivo = p.RestituidoMotivo,
        Observacao = p.Observacao
    };

    /// <summary>Cópia solta da entidade, para validar sem sujar o que o contexto rastreia.</summary>
    private static CtrProcesso Clonar(CtrProcesso p)
    {
        var copia = new CtrProcesso
        {
            Id = p.Id,
            Ativo = p.Ativo,
            CriadoEm = p.CriadoEm,
            CriadoPor = p.CriadoPor,
            AlteradoEm = p.AlteradoEm,
            AlteradoPor = p.AlteradoPor
        };
        AplicarDto(copia, DtoDe(p));
        return copia;
    }

    // ── Painel ────────────────────────────────────────────────────────────────

    public async Task<CtrPainelResponse> MontarPainelAsync(int diasSemMovimento)
    {
        var limiteDias = Math.Max(0, diasSemMovimento);
        var hoje = HojeBrasilia();

        // Uma consulta com projeção enxuta (sem os campos de texto longo) resolve contagens,
        // médias e a seleção dos gargalos. A projeção é a própria entidade (solta, só com as
        // colunas usadas), para a situação e a movimentação saírem das mesmas fontes únicas
        var todos = await _repositorio.QueryAtivos()
            .Select(p => new CtrProcesso
            {
                Id = p.Id,
                Origem = p.Origem,
                CategoriaObjeto = p.CategoriaObjeto,
                TipoContratacao = p.TipoContratacao,
                OrgaoSigla = p.OrgaoSigla,
                Restituido = p.Restituido,
                ChegadaSgdi = p.ChegadaSgdi,
                ChegadaSubgd = p.ChegadaSubgd,
                ChegadaUgtic = p.ChegadaUgtic,
                RetornoGabSgdi = p.RetornoGabSgdi,
                RetornoOrgao = p.RetornoOrgao,
                RetornoOrgaoNaoSeAplica = p.RetornoOrgaoNaoSeAplica,
                DataAssinaturaContrato = p.DataAssinaturaContrato,
                NotaInformativaEnviadaEm = p.NotaInformativaEnviadaEm,
                RestituidoEm = p.RestituidoEm,
                EsclarecimentoSolicitadoEm = p.EsclarecimentoSolicitadoEm,
                EsclarecimentoRespondidoEm = p.EsclarecimentoRespondidoEm,
                AnaliseTecnicaEncaminhadaEm = p.AnaliseTecnicaEncaminhadaEm,
                AnaliseTecnicaRetornoEm = p.AnaliseTecnicaRetornoEm,
                CriadoEm = p.CriadoEm
            })
            .ToListAsync();

        // As estatísticas da supervisão medem o regime atual: os registros históricos
        // (contratações anteriores ao regime) ficam de fora e ganham o bloco próprio
        var historicos = todos.Where(r => r.Origem == CtrDominios.Origem.AnteriorAoRegime).ToList();
        var resumos = todos.Where(r => r.Origem != CtrDominios.Origem.AnteriorAoRegime).ToList();

        // Nível máximo declarado de cada processo: UMA consulta enxuta (sem os textos)
        var nivelMaximoPorProcesso = (await _repositorio.ListarEscalasDeRiscoDeProcessosAtivosAsync())
            .GroupBy(r => r.ProcessoId)
            .ToDictionary(g => g.Key, g => CtrClassificacaoRisco.CalcularNivelMaximo(
                g.Select(r => (r.Probabilidade, r.Consequencia))));

        var comSituacao = resumos.Select(r => new
        {
            Resumo = r,
            Situacao = CalcularSituacao(r),
            Dias = CalcularDiasSemMovimento(CalcularUltimaMovimentacao(r), r.CriadoEm, hoje)
        }).ToList();

        var painel = new CtrPainelResponse
        {
            TotalAtivos = resumos.Count,
            LimiteDias = limiteDias,
            TotalEsclarecimentoPendente = resumos.Count(CalcularEsclarecimentoPendente),
            // As 11 situações aparecem sempre, mesmo com zero. Ordem determinística:
            // quantidade desc e, no empate, a ordem do domínio (a da prioridade)
            PorSituacao = ContarNoDominio(CtrDominios.Situacao.Todos, comSituacao.Select(x => x.Situacao).ToList()),
            TotalConcluidos = resumos.Count(r => r.DataAssinaturaContrato != null),
            // Nível MÁXIMO dos riscos por processo: Baixo..Extremo + "Sem riscos declarados",
            // sempre presentes, com o mesmo desempate
            PorNivelRiscoDeclarado = ContarNoDominio(
                CtrDominios.NivelRisco.Todos.Append(CtrDominios.NivelRisco.SemRiscosDeclarados),
                resumos.Select(r => nivelMaximoPorProcesso.GetValueOrDefault(r.Id)
                                    ?? CtrDominios.NivelRisco.SemRiscosDeclarados).ToList()),
            PorCategoria = resumos
                .GroupBy(r => r.CategoriaObjeto)
                .Select(g => new CtrContagem { Chave = g.Key, Quantidade = g.Count() })
                .OrderByDescending(c => c.Quantidade).ThenBy(c => c.Chave)
                .ToList(),
            // Nova × alteração de contratação vigente, mais "Não informado" (processos sem o
            // tipo), sempre presentes. Fica só no painel interno: o público não o recebe
            PorTipoContratacao = ContarNoDominio(
                CtrDominios.TipoContratacao.Todos.Append(CtrDominios.TipoContratacao.NaoInformado),
                resumos.Select(r => r.TipoContratacao ?? CtrDominios.TipoContratacao.NaoInformado).ToList()),
            PorOrgao = resumos
                .GroupBy(r => r.OrgaoSigla)
                .Select(g => new CtrContagem { Chave = g.Key, Quantidade = g.Count() })
                .OrderByDescending(c => c.Quantidade).ThenBy(c => c.Chave)
                .ToList(),
            // Fonte única dos tempos (CtrTemposTramitacao), a mesma do relatório de tempos: os
            // números do painel e os do relatório sem filtro batem
            TemposMedios = new CtrTemposMedios
            {
                SgdiParaSubgd = MediaDoTrecho(resumos, CtrTemposTramitacao.SgdiParaSubgd),
                SubgdParaUgtic = MediaDoTrecho(resumos, CtrTemposTramitacao.SubgdParaUgtic),
                UgticParaRetornoGab = MediaDoTrecho(resumos, CtrTemposTramitacao.UgticParaRetornoGab),
                RetornoGabParaOrgao = MediaDoTrecho(resumos, CtrTemposTramitacao.RetornoGabParaOrgao),
                // Desde 2026-12-03: da chegada até o fato que encerrou a análise (retorno ao órgão,
                // nota informativa, restituição, devolução dispensada ou assinatura). Antes era só
                // até o retorno ao órgão e deixava de fora as análises encerradas de outro jeito
                ChegadaParaConclusao = CtrTemposTramitacao.Media(resumos.Select(CtrTemposTramitacao.TempoTotalEncerrado)),
                ChegadaParaAssinatura = CtrTemposTramitacao.Media(
                    resumos.Select(r => CtrTemposTramitacao.Dias(r.ChegadaSgdi, r.DataAssinaturaContrato)))
            },
            Historicos = new CtrPainelHistoricos
            {
                Total = historicos.Count,
                PorCategoria = historicos
                    .GroupBy(r => r.CategoriaObjeto)
                    .Select(g => new CtrContagem { Chave = g.Key, Quantidade = g.Count() })
                    .OrderByDescending(c => c.Quantidade).ThenBy(c => c.Chave)
                    .ToList(),
                PorOrgao = historicos
                    .GroupBy(r => r.OrgaoSigla)
                    .Select(g => new CtrContagem { Chave = g.Key, Quantidade = g.Count() })
                    .OrderByDescending(c => c.Quantidade).ThenBy(c => c.Chave)
                    .ToList()
            }
        };

        // Parados: fora das situações em que a SGDI não age mais (os dias passam esperando o
        // órgão, não a SGDI)
        var gargalos = comSituacao
            .Where(x => !CtrDominios.Situacao.Terminais.Contains(x.Situacao) && x.Dias >= limiteDias)
            .OrderByDescending(x => x.Dias)
            .ThenBy(x => x.Resumo.Id)
            .Take(LimiteGargalos)
            .ToList();

        if (gargalos.Count > 0)
        {
            var ids = gargalos.Select(x => x.Resumo.Id).ToList();
            var processos = await _repositorio.QueryAtivos().Where(p => ids.Contains(p.Id)).ToListAsync();
            var mapeados = (await MapearComManifestacoesAsync(processos))
                .ToDictionary(p => p.Id);

            painel.Gargalos = gargalos
                .Where(x => mapeados.ContainsKey(x.Resumo.Id))
                .Select(x => mapeados[x.Resumo.Id])
                .ToList();
        }

        // Relação de concluídos: os de assinatura mais recente, com os mesmos dados da lista
        var idsConcluidos = resumos
            .Where(r => r.DataAssinaturaContrato != null)
            .OrderByDescending(r => r.DataAssinaturaContrato)
            .ThenByDescending(r => r.Id)
            .Take(LimiteConcluidos)
            .Select(r => r.Id)
            .ToList();

        if (idsConcluidos.Count > 0)
        {
            var processos = await _repositorio.QueryAtivos().Where(p => idsConcluidos.Contains(p.Id)).ToListAsync();
            var mapeados = (await MapearComManifestacoesAsync(processos)).ToDictionary(p => p.Id);

            painel.Concluidos = idsConcluidos
                .Where(mapeados.ContainsKey)
                .Select(id => mapeados[id])
                .ToList();
        }

        return painel;
    }

    private static double? MediaDoTrecho(List<CtrProcesso> resumos, string codigo) =>
        CtrTemposTramitacao.Media(resumos.Select(r => CtrTemposTramitacao.DiasDoTrecho(r, codigo)));

    // ── Relatório de tempos de tramitação ─────────────────────────────────────

    public async Task<CtrRelatorioTemposResponse> MontarRelatorioTemposAsync(CtrProcessoFiltro filtro)
    {
        var hoje = HojeBrasilia();

        // Os mesmos filtros da lista, com duas diferenças: os de contrato assinado entram sempre
        // (o tempo que passaram na SGDI conta e é o que o painel mede) e, sem origem escolhida,
        // os registros históricos ficam de fora, como nas estatísticas do painel
        var query = AplicarFiltros(_repositorio.QueryAtivos(), filtro, incluirConcluidosSempre: true);
        if (string.IsNullOrWhiteSpace(filtro.Origem))
            query = query.Where(p => p.Origem != CtrDominios.Origem.AnteriorAoRegime);

        var total = await query.CountAsync();
        var processos = await query
            .OrderBy(p => p.ChegadaSgdi == null).ThenByDescending(p => p.ChegadaSgdi).ThenByDescending(p => p.Id)
            .Take(LimiteExportacao)
            .ToListAsync();

        var tempos = processos.Select(p => CtrTemposTramitacao.Calcular(p, hoje)).ToList();

        return new CtrRelatorioTemposResponse
        {
            GeradoEm = DateTime.UtcNow,
            Hoje = hoje,
            Filtros = DescreverFiltros(filtro),
            TotalProcessos = total,
            Limitado = total > tempos.Count,
            TotalEmAndamento = tempos.Count(t => t.EmAndamento),
            Processos = tempos,
            Resumo = CtrTemposTramitacao.ResumoDe(tempos),
            PorCategoria = CtrTemposTramitacao.PorCategoriaDe(tempos)
        };
    }

    /// <summary>
    /// Os filtros aplicados em texto, para o cabeçalho do PDF, a Leia-me da planilha e a tela.
    /// Sem filtro nenhum, uma linha dizendo o que entra.
    /// </summary>
    public static List<CtrFiltroAplicado> DescreverFiltros(CtrProcessoFiltro f)
    {
        var filtros = new List<CtrFiltroAplicado>();
        void Acrescentar(string rotulo, string? valor)
        {
            if (!string.IsNullOrWhiteSpace(valor))
                filtros.Add(new CtrFiltroAplicado { Rotulo = rotulo, Valor = valor.Trim() });
        }

        Acrescentar("Busca", f.Filtro);
        Acrescentar("Situação", f.Situacao);
        Acrescentar("Categoria do objeto", f.Categoria);
        Acrescentar("Órgão (sigla)", f.Sigla?.ToUpperInvariant());
        Acrescentar("Criticidade", f.Criticidade);
        Acrescentar("Origem", string.IsNullOrWhiteSpace(f.Origem)
            ? $"{CtrDominios.Origem.OrgaoComunicante} e {CtrDominios.Origem.Tcdf} (sem as contratações anteriores ao regime)"
            : f.Origem);
        Acrescentar("Tipo da contratação", f.TipoContratacao);
        Acrescentar("Etapa do planejamento", f.EtapaPlanejamento);
        Acrescentar("Maior risco da contratação", f.NivelRiscoDeclarado);
        if (f.EsclarecimentoPendente != null)
            Acrescentar("Esclarecimento pendente", f.EsclarecimentoPendente.Value ? "Sim" : "Não");
        if (f.Restituidos != null)
            Acrescentar("Restituídos", f.Restituidos.Value ? "Sim" : "Não");
        if (f.De != null || f.Ate != null)
            Acrescentar("Chegada à SGDI", f.De != null && f.Ate != null
                ? $"de {f.De:dd/MM/yyyy} a {f.Ate:dd/MM/yyyy}"
                : f.De != null ? $"a partir de {f.De:dd/MM/yyyy}" : $"até {f.Ate:dd/MM/yyyy}");

        return filtros;
    }

    /// <summary>
    /// Contagem com TODAS as chaves do domínio (mesmo as com zero): quantidade desc e,
    /// no empate, a ordem do domínio.
    /// </summary>
    private static List<CtrContagem> ContarNoDominio(IEnumerable<string> dominio, IReadOnlyCollection<string> valores) =>
        dominio
            .Select((chave, ordem) => new
            {
                Contagem = new CtrContagem { Chave = chave, Quantidade = valores.Count(v => v == chave) },
                Ordem = ordem
            })
            .OrderByDescending(c => c.Contagem.Quantidade).ThenBy(c => c.Ordem)
            .Select(c => c.Contagem)
            .ToList();

    // ── Painel público ────────────────────────────────────────────────────────

    public async Task<CtrPainelPublicoResponse> MontarPainelPublicoAsync()
    {
        // Todos os processos de supervisão contínua, em análise e com contrato assinado (pedido de
        // 2026-10-02: o sigiloso é o valor, não a contratação); as comunicações do TCDF e os
        // registros históricos (contratações anteriores ao regime, decisão de 2026-10-13) ficam de
        // fora. Projeção enxuta: nada além dos campos abertos sai do banco; o valor estimado não sai.
        var linhas = await _repositorio.QueryAtivos()
            .Where(p => p.Origem == CtrDominios.Origem.OrgaoComunicante)
            .Select(p => new
            {
                p.Id,
                p.OrgaoSigla,
                p.OrgaoNome,
                p.Objeto,
                p.CategoriaObjeto,
                p.ChegadaSgdi,
                p.DataAssinaturaContrato,
                Alteracao = p.AlteradoEm ?? p.CriadoEm
            })
            .ToListAsync();

        return new CtrPainelPublicoResponse
        {
            Contratacoes = linhas
                .OrderBy(l => l.ChegadaSgdi == null)
                .ThenByDescending(l => l.ChegadaSgdi)
                .ThenBy(l => l.OrgaoSigla)
                .ThenBy(l => l.Id)
                .Select(l => new CtrContratacaoPublicaResponse
                {
                    OrgaoSigla = l.OrgaoSigla,
                    OrgaoNome = l.OrgaoNome,
                    Objeto = l.Objeto,
                    CategoriaObjeto = l.CategoriaObjeto,
                    ChegadaSgdi = l.ChegadaSgdi,
                    DataAssinaturaContrato = l.DataAssinaturaContrato
                })
                .ToList(),
            AtualizadoEm = linhas.Count == 0 ? null : linhas.Max(l => l.Alteracao)
        };
    }

    // ── Mapeamento ────────────────────────────────────────────────────────────

    /// <summary>
    /// Mapeia os processos resolvendo TotalManifestacoes/UltimoEstagioTcdf e o
    /// NivelMaximoRiscoDeclarado em LOTE (uma consulta de manifestações e uma de escalas
    /// de risco para a página inteira, sem N+1). A classificação aninhada NÃO vem aqui.
    /// </summary>
    private async Task<List<CtrProcessoResponse>> MapearComManifestacoesAsync(List<CtrProcesso> processos)
    {
        var hoje = HojeBrasilia();
        if (processos.Count == 0) return new List<CtrProcessoResponse>();

        var ids = processos.Select(p => p.Id).ToList();
        var manifestacoes = await _repositorio.ListarManifestacoesPorProcessosAsync(ids);

        var nivelMaximoPorProcesso = (await _repositorio.ListarEscalasDeRiscoPorProcessosAsync(ids))
            .GroupBy(r => r.ProcessoId)
            .ToDictionary(g => g.Key, g => CtrClassificacaoRisco.CalcularNivelMaximo(
                g.Select(r => (r.Probabilidade, r.Consequencia))));

        var porProcesso = manifestacoes
            .GroupBy(m => m.ProcessoId)
            .ToDictionary(g => g.Key, g => new
            {
                Total = g.Count(),
                Ultima = g.OrderByDescending(m => m.DataOficio).ThenByDescending(m => m.Id).First()
            });

        return processos.Select(p =>
        {
            var resposta = MapProcesso(p, hoje);
            resposta.NivelMaximoRiscoDeclarado = nivelMaximoPorProcesso.GetValueOrDefault(p.Id);
            if (porProcesso.TryGetValue(p.Id, out var agregado))
            {
                resposta.TotalManifestacoes = agregado.Total;
                resposta.UltimoEstagioTcdf = CtrManifestacaoService.CalcularEstagio(agregado.Ultima);
            }
            return resposta;
        }).ToList();
    }

    /// <summary>
    /// Leitura de UM processo (GET {id}, PUT e checkpoint): os campos planos, mais os
    /// riscos da contratação aninhados.
    /// </summary>
    private async Task<CtrProcessoResponse> MapearDetalheAsync(CtrProcesso processo)
    {
        var resposta = (await MapearComManifestacoesAsync(new List<CtrProcesso> { processo })).Single();
        var riscos = await _repositorio.ListarRiscosDeclaradosAsync(processo.Id);
        resposta.ClassificacaoRisco = CtrClassificacaoRisco.MapearClassificacao(riscos);
        return resposta;
    }

    /// <summary>Mesma forma do detalhe, sem consulta (processo recém-criado, sem manifestações).</summary>
    private static CtrProcessoResponse MapDetalhe(CtrProcesso processo, IReadOnlyCollection<CtrRiscoDeclarado> riscos,
        DateOnly hoje)
    {
        var resposta = MapProcesso(processo, hoje);
        resposta.NivelMaximoRiscoDeclarado = CtrClassificacaoRisco.CalcularNivelMaximo(
            riscos.Select(r => (r.Probabilidade, r.Consequencia)));
        resposta.ClassificacaoRisco = CtrClassificacaoRisco.MapearClassificacao(riscos);
        return resposta;
    }

    /// <summary>
    /// Entidades dos riscos JÁ VALIDADOS, com quem registrou e quando, para quem chama
    /// incluir no contexto (a lista anterior é removida por quem chama, na edição).
    /// </summary>
    private static List<CtrRiscoDeclarado> NovosRiscos(CtrProcesso processo,
        IEnumerable<CtrClassificacaoRisco.RiscoAvaliado> riscos, string email, DateTime agora)
    {
        return riscos
            .Select(r => new CtrRiscoDeclarado
            {
                Processo = processo,
                ProcessoId = processo.Id,
                DescricaoRisco = r.DescricaoRisco,
                AcaoMitigacao = r.AcaoMitigacao,
                ResponsavelNome = r.ResponsavelNome,
                ResponsavelEmail = r.ResponsavelEmail,
                Probabilidade = r.Probabilidade,
                Consequencia = r.Consequencia,
                CriadoEm = agora,
                CriadoPor = email
            })
            .ToList();
    }

    /// <summary>
    /// Zera as colunas LEGADAS do questionário dos arts. 15 a 17 do PGIA (sem uso desde
    /// 2026-09-21, ver CtrProcesso). Todas nulas juntas é o que o CHECK tudo-ou-nada aceita.
    /// </summary>
    private static void DescartarQuestionarioLegado(CtrProcesso processo)
    {
        processo.ChecklistRisco = null;
        processo.RiscoClassificado = null;
        processo.EnquadramentoRisco = null;
        processo.PontuacaoRisco = null;
        processo.RiscoClassificadoEm = null;
        processo.RiscoClassificadoPor = null;
    }

    public static CtrProcessoResponse MapProcesso(CtrProcesso p, DateOnly hoje)
    {
        var ultimaMovimentacao = CalcularUltimaMovimentacao(p);
        var criterios = CtrCriticidade.Desserializar(p.CriteriosCriticidade);

        return new CtrProcessoResponse
        {
            Id = p.Id,
            NumeroProcesso = p.NumeroProcesso,
            NumeroSeiFormulario = p.NumeroSeiFormulario,
            OrgaoNome = p.OrgaoNome,
            OrgaoSigla = p.OrgaoSigla,
            ComplementoArea = p.ComplementoArea,
            Objeto = p.Objeto,
            CategoriaObjeto = p.CategoriaObjeto,
            ChegadaSgdi = p.ChegadaSgdi,
            ChegadaSubgd = p.ChegadaSubgd,
            ChegadaUgtic = p.ChegadaUgtic,
            UgticNaoSeAplica = p.UgticNaoSeAplica,
            RetornoGabSgdi = p.RetornoGabSgdi,
            RetornoOrgao = p.RetornoOrgao,
            RetornoOrgaoNaoSeAplica = p.RetornoOrgaoNaoSeAplica,
            AnaliseTecnicaEncaminhadaEm = p.AnaliseTecnicaEncaminhadaEm,
            AnaliseTecnicaArea = p.AnaliseTecnicaArea,
            AnaliseTecnicaRetornoEm = p.AnaliseTecnicaRetornoEm,
            AnaliseTecnicaRetornoResumo = p.AnaliseTecnicaRetornoResumo,
            EtapaPlanejamento = p.EtapaPlanejamento,
            DataAssinaturaContrato = p.DataAssinaturaContrato,
            NumeroContrato = p.NumeroContrato,
            AutorizacaoDocumentoSei = p.AutorizacaoDocumentoSei,
            NotaInformativaEnviadaEm = p.NotaInformativaEnviadaEm,
            NotaInformativaDocumentoSei = p.NotaInformativaDocumentoSei,
            Criticidade = p.Criticidade,
            CriteriosCriticidade = criterios,
            PontosCriticidade = criterios == null ? null : CtrCriticidade.PontosTotais(criterios),
            PontosPorCriterio = criterios == null ? null : CtrCriticidade.PontosPorCriterio(criterios),
            RespostaPerguntaAnteriorII = CtrCriticidade.RespostaPerguntaAnteriorII(criterios),
            Origem = p.Origem,
            ValorEstimado = p.ValorEstimado,
            HospedagemCetic = p.HospedagemCetic,
            UsaGdfnet = p.UsaGdfnet,
            TipoContratacao = p.TipoContratacao,
            EsclarecimentoSolicitadoEm = p.EsclarecimentoSolicitadoEm,
            EsclarecimentoDescricao = p.EsclarecimentoDescricao,
            EsclarecimentoDocumentoSei = p.EsclarecimentoDocumentoSei,
            EsclarecimentoRespondidoEm = p.EsclarecimentoRespondidoEm,
            EsclarecimentoPendente = CalcularEsclarecimentoPendente(p),
            DiasEsclarecimentoPendente = CalcularDiasEsclarecimentoPendente(
                p.EsclarecimentoSolicitadoEm, p.EsclarecimentoRespondidoEm, hoje),
            Restituido = p.Restituido,
            RestituidoEm = p.RestituidoEm,
            RestituidoMotivo = p.RestituidoMotivo,
            Observacao = p.Observacao,
            Situacao = CalcularSituacao(p),
            SituacaoDesde = CalcularSituacaoDesde(p),
            UltimaMovimentacao = ultimaMovimentacao,
            DiasSemMovimento = CalcularDiasSemMovimento(ultimaMovimentacao, p.CriadoEm, hoje),
            // O nível máximo e os riscos aninhados dependem dos riscos: quem chama resolve
            CriadoEm = p.CriadoEm,
            CriadoPor = p.CriadoPor,
            AlteradoEm = p.AlteradoEm,
            AlteradoPor = p.AlteradoPor
        };
    }
}
