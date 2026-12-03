using api.Contratacoes;
using Models.Contratacoes;

namespace service.Contratacoes;

/// <summary>
/// Tempos de tramitação dentro da SGDI, em dias corridos: FONTE ÚNICA do relatório de tempos
/// (tela, PDF, planilha e CSV) e dos tempos médios do painel interno, que por isso batem.
///
/// Regras (decididas em 2026-12-03):
/// <list type="bullet">
/// <item>Trecho = data final menos data inicial, só com as DUAS datas preenchidas (a regra que o
/// painel sempre usou). Sem uma delas o trecho fica vazio e fora da média; isso inclui a etapa
/// pulada de propósito (UGTIC ou retorno ao órgão "não se aplica") e o trecho ainda aberto (o
/// tempo até hoje aparece no total, marcado "em andamento").</item>
/// <item>Saída da SGDI = o PRIMEIRO fato que encerra a análise, entre os que não são anteriores à
/// chegada: retorno ao órgão, retorno ao Gab SGDI com a devolução ao órgão dispensada, nota
/// informativa, restituição ao órgão e assinatura do contrato (são os fatos das quatro
/// situações terminais de <see cref="CtrDominios.Situacao.Terminais"/>).</item>
/// <item>Em andamento = a situação derivada (<see cref="CtrProcessoService.CalcularSituacao"/>)
/// não é terminal: o total conta da chegada até hoje.</item>
/// <item>Tempo total = da chegada à SGDI até a saída (ou até hoje, em andamento); sem a chegada,
/// vazio.</item>
/// <item>Espera pelo esclarecimento do órgão = do pedido até a resposta (sem resposta, até o fim
/// do total), recortada dentro do total. Fica DENTRO do total e aparece à parte, com o total sem
/// ela (o tempo de fato na SGDI).</item>
/// </list>
/// </summary>
public static class CtrTemposTramitacao
{
    // Códigos estáveis (os nomes das propriedades do CtrTempoProcessoResponse)
    public const string SgdiParaSubgd = nameof(CtrTempoProcessoResponse.SgdiParaSubgd);
    public const string SubgdParaUgtic = nameof(CtrTempoProcessoResponse.SubgdParaUgtic);
    public const string UgticParaRetornoGab = nameof(CtrTempoProcessoResponse.UgticParaRetornoGab);
    public const string RetornoGabParaOrgao = nameof(CtrTempoProcessoResponse.RetornoGabParaOrgao);
    public const string AnaliseTecnica = nameof(CtrTempoProcessoResponse.AnaliseTecnica);
    public const string ChegadaParaNotaInformativa = nameof(CtrTempoProcessoResponse.ChegadaParaNotaInformativa);
    public const string EsperaEsclarecimento = nameof(CtrTempoProcessoResponse.EsperaEsclarecimento);
    public const string TempoTotal = nameof(CtrTempoProcessoResponse.TempoTotal);
    public const string TempoSemEspera = nameof(CtrTempoProcessoResponse.TempoSemEspera);
    public const string TempoTotalEmAndamento = "TempoTotalEmAndamento";

    /// <summary>Os seis trechos entre duas datas, na ordem do trâmite.</summary>
    public static readonly (string Codigo, string Titulo, Func<CtrProcesso, DateOnly?> De, Func<CtrProcesso, DateOnly?> Ate)[] Trechos =
    {
        (SgdiParaSubgd, "Chegada à SGDI até a chegada à SUBGD", p => p.ChegadaSgdi, p => p.ChegadaSubgd),
        (SubgdParaUgtic, "Chegada à SUBGD até a chegada à UGTIC", p => p.ChegadaSubgd, p => p.ChegadaUgtic),
        (UgticParaRetornoGab, "Chegada à UGTIC até o retorno ao Gab SGDI", p => p.ChegadaUgtic, p => p.RetornoGabSgdi),
        (RetornoGabParaOrgao, "Retorno ao Gab SGDI até o retorno ao órgão", p => p.RetornoGabSgdi, p => p.RetornoOrgao),
        (AnaliseTecnica, "Encaminhamento à área técnica até o retorno dela",
            p => p.AnaliseTecnicaEncaminhadaEm, p => p.AnaliseTecnicaRetornoEm),
        (ChegadaParaNotaInformativa, "Chegada à SGDI até o envio da nota informativa",
            p => p.ChegadaSgdi, p => p.NotaInformativaEnviadaEm)
    };

    /// <summary>Título de cada linha do resumo, pelo código.</summary>
    public static readonly IReadOnlyDictionary<string, string> Titulos =
        Trechos.ToDictionary(t => t.Codigo, t => t.Titulo)
            .Concat(new Dictionary<string, string>
            {
                [EsperaEsclarecimento] = "Espera pelo esclarecimento do órgão (dentro do total)",
                [TempoTotal] = "Tempo total na SGDI (análises encerradas)",
                [TempoSemEspera] = "Tempo na SGDI sem a espera pelo órgão (análises encerradas)",
                [TempoTotalEmAndamento] = "Tempo na SGDI até hoje (análises em andamento)"
            })
            .ToDictionary(k => k.Key, k => k.Value);

    // Rótulos dos fatos que encerram a análise
    public const string FatoRetornoOrgao = "Retorno ao órgão";
    public const string FatoRetornoGabDispensado = "Retorno ao Gab SGDI (devolução dispensada)";
    public const string FatoNotaInformativa = "Nota informativa";
    public const string FatoRestituicao = "Restituição ao órgão";
    public const string FatoAssinatura = "Assinatura do contrato";

    /// <summary>Dias entre as duas datas; nulo sem uma delas.</summary>
    public static int? Dias(DateOnly? de, DateOnly? ate) =>
        de == null || ate == null ? null : ate.Value.DayNumber - de.Value.DayNumber;

    /// <summary>Dias de um trecho pelo código.</summary>
    public static int? DiasDoTrecho(CtrProcesso p, string codigo)
    {
        var trecho = Trechos.First(t => t.Codigo == codigo);
        return Dias(trecho.De(p), trecho.Ate(p));
    }

    /// <summary>A análise ainda não terminou: a situação derivada não é terminal.</summary>
    public static bool EmAndamento(CtrProcesso p) =>
        !CtrDominios.Situacao.Terminais.Contains(CtrProcessoService.CalcularSituacao(p));

    /// <summary>
    /// O primeiro fato que encerra a análise, entre os que não são anteriores à chegada à SGDI
    /// (a assinatura, por exemplo, pode ser anterior num contrato que o TCDF comunicou). Nulo sem
    /// a chegada ou sem fato nenhum. Empate pela ordem da lista (a da prioridade da situação).
    /// </summary>
    public static (DateOnly Data, string Fato)? CalcularSaida(CtrProcesso p)
    {
        if (p.ChegadaSgdi == null) return null;

        var fatos = new (DateOnly? Data, string Fato)[]
        {
            (p.DataAssinaturaContrato, FatoAssinatura),
            (p.Restituido ? p.RestituidoEm : null, FatoRestituicao),
            (p.NotaInformativaEnviadaEm, FatoNotaInformativa),
            (p.RetornoOrgao, FatoRetornoOrgao),
            (p.RetornoOrgaoNaoSeAplica && p.RetornoOrgao == null ? p.RetornoGabSgdi : null, FatoRetornoGabDispensado)
        };

        (DateOnly Data, string Fato)? saida = null;
        foreach (var (data, fato) in fatos)
        {
            if (data == null || data.Value < p.ChegadaSgdi.Value) continue;
            if (saida == null || data.Value < saida.Value.Data) saida = (data.Value, fato);
        }
        return saida;
    }

    /// <summary>
    /// Tempo total da análise ENCERRADA (da chegada até a saída); nulo em andamento, sem a
    /// chegada ou sem a saída. É o "Chegada → saída da SGDI" do painel.
    /// </summary>
    public static int? TempoTotalEncerrado(CtrProcesso p)
    {
        if (EmAndamento(p)) return null;
        var saida = CalcularSaida(p);
        return saida == null ? null : Dias(p.ChegadaSgdi, saida.Value.Data);
    }

    /// <summary>Os tempos de um processo (o resumo e a categoria vêm de <see cref="Resumir"/>).</summary>
    public static CtrTempoProcessoResponse Calcular(CtrProcesso p, DateOnly hoje)
    {
        var emAndamento = EmAndamento(p);
        var saida = emAndamento ? null : CalcularSaida(p);

        int? total = null;
        DateOnly? fim = null;
        if (p.ChegadaSgdi != null)
        {
            fim = emAndamento ? (hoje < p.ChegadaSgdi.Value ? p.ChegadaSgdi.Value : hoje) : saida?.Data;
            total = Dias(p.ChegadaSgdi, fim);
        }

        // A espera fica DENTRO do total: recortada entre a chegada e o fim do total
        int? espera = null;
        if (total != null && p.EsclarecimentoSolicitadoEm != null)
        {
            var inicio = p.EsclarecimentoSolicitadoEm.Value < p.ChegadaSgdi!.Value
                ? p.ChegadaSgdi.Value
                : p.EsclarecimentoSolicitadoEm.Value;
            var termino = p.EsclarecimentoRespondidoEm is { } resposta && resposta < fim!.Value ? resposta : fim!.Value;
            espera = Math.Max(0, termino.DayNumber - inicio.DayNumber);
        }

        return new CtrTempoProcessoResponse
        {
            Id = p.Id,
            NumeroProcesso = p.NumeroProcesso,
            OrgaoSigla = p.OrgaoSigla,
            OrgaoNome = p.OrgaoNome,
            Objeto = p.Objeto,
            CategoriaObjeto = p.CategoriaObjeto,
            Origem = p.Origem,
            Criticidade = p.Criticidade,
            Situacao = CtrProcessoService.CalcularSituacao(p),
            ChegadaSgdi = p.ChegadaSgdi,
            SaidaSgdi = saida?.Data,
            FatoSaida = saida?.Fato,
            UgticNaoSeAplica = p.UgticNaoSeAplica,
            RetornoOrgaoNaoSeAplica = p.RetornoOrgaoNaoSeAplica,
            AnaliseTecnicaArea = p.AnaliseTecnicaArea,
            SgdiParaSubgd = DiasDoTrecho(p, SgdiParaSubgd),
            SubgdParaUgtic = DiasDoTrecho(p, SubgdParaUgtic),
            UgticParaRetornoGab = DiasDoTrecho(p, UgticParaRetornoGab),
            RetornoGabParaOrgao = DiasDoTrecho(p, RetornoGabParaOrgao),
            AnaliseTecnica = DiasDoTrecho(p, AnaliseTecnica),
            ChegadaParaNotaInformativa = DiasDoTrecho(p, ChegadaParaNotaInformativa),
            EsperaEsclarecimento = espera,
            TempoTotal = total,
            TempoSemEspera = total == null ? null : total - (espera ?? 0),
            EmAndamento = emAndamento
        };
    }

    /// <summary>Média com uma casa (a mesma conta que o painel sempre fez); nula sem amostra.</summary>
    public static double? Media(IEnumerable<int?> dias)
    {
        var amostra = dias.Where(d => d != null).Select(d => d!.Value).ToList();
        return amostra.Count == 0 ? null : Math.Round(amostra.Average(), 1);
    }

    /// <summary>Amostra, média, mediana, mínimo e máximo dos valores preenchidos.</summary>
    public static CtrResumoTempo Resumir(string codigo, IEnumerable<int?> dias)
    {
        var amostra = dias.Where(d => d != null).Select(d => d!.Value).OrderBy(d => d).ToList();
        double? mediana = null;
        if (amostra.Count > 0)
        {
            var meio = amostra.Count / 2;
            mediana = amostra.Count % 2 == 1 ? amostra[meio] : (amostra[meio - 1] + amostra[meio]) / 2d;
        }

        return new CtrResumoTempo
        {
            Codigo = codigo,
            Trecho = Titulos.TryGetValue(codigo, out var titulo) ? titulo : codigo,
            Amostra = amostra.Count,
            Media = Media(amostra.Select(d => (int?)d)),
            Mediana = mediana,
            Minimo = amostra.Count == 0 ? null : amostra[0],
            Maximo = amostra.Count == 0 ? null : amostra[^1]
        };
    }

    /// <summary>
    /// O resumo do relatório, na ordem: os seis trechos, a espera pelo órgão, o total e o total
    /// sem a espera das análises encerradas e o total até hoje das em andamento.
    /// </summary>
    public static List<CtrResumoTempo> ResumoDe(IReadOnlyCollection<CtrTempoProcessoResponse> processos)
    {
        int? Valor(CtrTempoProcessoResponse t, string codigo) => codigo switch
        {
            SgdiParaSubgd => t.SgdiParaSubgd,
            SubgdParaUgtic => t.SubgdParaUgtic,
            UgticParaRetornoGab => t.UgticParaRetornoGab,
            RetornoGabParaOrgao => t.RetornoGabParaOrgao,
            AnaliseTecnica => t.AnaliseTecnica,
            ChegadaParaNotaInformativa => t.ChegadaParaNotaInformativa,
            _ => null
        };

        var resumo = Trechos.Select(t => Resumir(t.Codigo, processos.Select(p => Valor(p, t.Codigo)))).ToList();
        resumo.Add(Resumir(EsperaEsclarecimento, processos.Select(p => p.EsperaEsclarecimento)));
        resumo.Add(Resumir(TempoTotal, processos.Where(p => !p.EmAndamento).Select(p => p.TempoTotal)));
        resumo.Add(Resumir(TempoSemEspera, processos.Where(p => !p.EmAndamento).Select(p => p.TempoSemEspera)));
        resumo.Add(Resumir(TempoTotalEmAndamento, processos.Where(p => p.EmAndamento).Select(p => p.TempoTotal)));
        return resumo;
    }

    /// <summary>
    /// Tempo total das análises encerradas por categoria do objeto, mais quantos processos e
    /// quantos em andamento; da categoria com mais processos para a com menos (empate pelo nome).
    /// </summary>
    public static List<CtrTempoPorCategoria> PorCategoriaDe(IEnumerable<CtrTempoProcessoResponse> processos) =>
        processos
            .GroupBy(p => p.CategoriaObjeto)
            .Select(g => new CtrTempoPorCategoria
            {
                Categoria = g.Key,
                Processos = g.Count(),
                EmAndamento = g.Count(p => p.EmAndamento),
                TempoTotal = Resumir(TempoTotal, g.Where(p => !p.EmAndamento).Select(p => p.TempoTotal))
            })
            .OrderByDescending(c => c.Processos).ThenBy(c => c.Categoria)
            .ToList();
}
