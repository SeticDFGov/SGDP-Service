namespace api.Contratacoes;

/// <summary>Um filtro aplicado ao relatório, já em texto (vai para a tela, o PDF e a Leia-me da planilha).</summary>
public class CtrFiltroAplicado
{
    public string Rotulo { get; set; } = string.Empty;

    public string Valor { get; set; } = string.Empty;
}

/// <summary>
/// Os tempos de um processo dentro da SGDI, em dias corridos (fonte única:
/// <c>CtrTemposTramitacao</c>). Trecho nulo = sem uma das duas datas, ou etapa que não se
/// aplica (ver os dois flags): fica fora da média.
/// </summary>
public class CtrTempoProcessoResponse
{
    public long Id { get; set; }

    public string NumeroProcesso { get; set; } = string.Empty;

    public string OrgaoSigla { get; set; } = string.Empty;

    public string OrgaoNome { get; set; } = string.Empty;

    public string Objeto { get; set; } = string.Empty;

    public string CategoriaObjeto { get; set; } = string.Empty;

    public string Origem { get; set; } = string.Empty;

    public string? Criticidade { get; set; }

    /// <summary>Situação derivada (<c>CtrProcessoService.CalcularSituacao</c>).</summary>
    public string Situacao { get; set; } = string.Empty;

    public DateOnly? ChegadaSgdi { get; set; }

    /// <summary>Data do fato que encerrou a análise da SGDI; nula enquanto ela está em andamento.</summary>
    public DateOnly? SaidaSgdi { get; set; }

    /// <summary>Qual fato encerrou a análise (retorno ao órgão, nota informativa, restituição...).</summary>
    public string? FatoSaida { get; set; }

    public bool UgticNaoSeAplica { get; set; }

    public bool RetornoOrgaoNaoSeAplica { get; set; }

    public string? AnaliseTecnicaArea { get; set; }

    public int? SgdiParaSubgd { get; set; }

    public int? SubgdParaUgtic { get; set; }

    public int? UgticParaRetornoGab { get; set; }

    public int? RetornoGabParaOrgao { get; set; }

    /// <summary>Encaminhamento à área técnica até o retorno dela.</summary>
    public int? AnaliseTecnica { get; set; }

    /// <summary>Chegada à SGDI até o envio da nota informativa.</summary>
    public int? ChegadaParaNotaInformativa { get; set; }

    /// <summary>
    /// Dias esperando o esclarecimento do órgão dentro do tempo total (do pedido até a resposta
    /// ou, sem ela, até o fim do tempo total). Nulo sem pedido de esclarecimento ou sem o total.
    /// </summary>
    public int? EsperaEsclarecimento { get; set; }

    /// <summary>
    /// Da chegada à SGDI até a saída; com a análise em andamento, até hoje
    /// (<see cref="EmAndamento"/>). Nulo sem a chegada à SGDI.
    /// </summary>
    public int? TempoTotal { get; set; }

    /// <summary>O total sem a espera pelo esclarecimento do órgão (tempo de fato na SGDI).</summary>
    public int? TempoSemEspera { get; set; }

    /// <summary>A análise ainda não terminou: o total conta até hoje.</summary>
    public bool EmAndamento { get; set; }
}

/// <summary>Estatística de um trecho: amostra, média, mediana, mínimo e máximo, em dias.</summary>
public class CtrResumoTempo
{
    /// <summary>Código estável do trecho (o nome da propriedade em <see cref="CtrTempoProcessoResponse"/>).</summary>
    public string Codigo { get; set; } = string.Empty;

    public string Trecho { get; set; } = string.Empty;

    /// <summary>Quantos processos têm o trecho (os vazios ficam fora).</summary>
    public int Amostra { get; set; }

    /// <summary>Uma casa decimal, como o painel.</summary>
    public double? Media { get; set; }

    public double? Mediana { get; set; }

    public int? Minimo { get; set; }

    public int? Maximo { get; set; }
}

/// <summary>Tempo total na SGDI por categoria do objeto (análises encerradas) e quantos seguem em andamento.</summary>
public class CtrTempoPorCategoria
{
    public string Categoria { get; set; } = string.Empty;

    public int Processos { get; set; }

    public int EmAndamento { get; set; }

    /// <summary>Estatística do tempo total das análises encerradas da categoria.</summary>
    public CtrResumoTempo TempoTotal { get; set; } = new();
}

/// <summary>
/// Relatório de tempos de tramitação dentro da SGDI (GET api/contratacoes/painel/tempos): os
/// processos que passam nos filtros da lista, os tempos de cada um, o resumo de cada trecho e
/// o resumo por categoria.
/// </summary>
public class CtrRelatorioTemposResponse
{
    /// <summary>Momento da extração (UTC; o conversor global entrega no horário de Brasília).</summary>
    public DateTime GeradoEm { get; set; }

    /// <summary>O "hoje" usado nos processos em andamento (dia civil de Brasília).</summary>
    public DateOnly Hoje { get; set; }

    public List<CtrFiltroAplicado> Filtros { get; set; } = new();

    /// <summary>Quantos processos passam nos filtros (pode ser maior que a lista, ver <see cref="Limitado"/>).</summary>
    public int TotalProcessos { get; set; }

    /// <summary>true quando passou do teto (5.000) e a lista e o resumo cobrem só os primeiros.</summary>
    public bool Limitado { get; set; }

    public int TotalEmAndamento { get; set; }

    public List<CtrTempoProcessoResponse> Processos { get; set; } = new();

    public List<CtrResumoTempo> Resumo { get; set; } = new();

    public List<CtrTempoPorCategoria> PorCategoria { get; set; } = new();
}
