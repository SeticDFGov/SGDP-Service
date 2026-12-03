using System.Globalization;
using api.Contratacoes;
using demanda_service.Helpers;
using service.Planejamento;

namespace service.Contratacoes;

/// <summary>
/// Planilha (XLSX) e CSV do relatório de tempos de tramitação dentro da SGDI. As colunas dos
/// processos são uma lista só, usada pelas duas saídas (e a explicação de cada uma vai para a
/// aba Leia-me). O XLSX reaproveita o gerador do Open XML SDK da Governança Estratégica
/// (<see cref="PeXlsx"/>, puro e sem estado), sem dependência nova.
/// </summary>
public static class CtrRelatorioTemposArquivos
{
    public const string MimeXlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string MimeCsv = "text/csv; charset=utf-8";
    public const string MimePdf = "application/pdf";

    public const string AbaProcessos = "Processos";
    public const string AbaResumo = "Resumo dos trechos";
    public const string AbaCategorias = "Por categoria";

    /// <summary>"tempos-tramitacao-sgdi-2026-12-03.pdf" (a data da extração).</summary>
    public static string NomeArquivo(DateOnly hoje, string extensao) =>
        $"tempos-tramitacao-sgdi-{hoje:yyyy-MM-dd}.{extensao}";

    /// <summary>Uma coluna da aba dos processos (e do CSV).</summary>
    public sealed record Coluna(string Titulo, string Ajuda, Func<CtrTempoProcessoResponse, object?> Valor,
        PeXlsxTipo Tipo = PeXlsxTipo.Texto, double Largura = 18, bool TextoLivre = false);

    private const string ExplicacaoTrecho =
        "Dias corridos entre as duas datas. Vazio quando falta uma delas (o trecho ainda não terminou "
        + "ou a data não foi registrada) ou quando a etapa não se aplica; o trecho vazio fica fora da média.";

    public static readonly IReadOnlyList<Coluna> Colunas = new List<Coluna>
    {
        new("Processo", "Número do processo SEI.", t => t.NumeroProcesso, Largura: 24),
        new("Sigla do órgão", "Sigla do órgão comunicante (ou do órgão auditado, nas comunicações do TCDF).",
            t => t.OrgaoSigla, Largura: 12, TextoLivre: true),
        new("Órgão", "Nome do órgão.", t => t.OrgaoNome, Largura: 30, TextoLivre: true),
        new("Objeto", "Objeto da contratação.", t => t.Objeto, PeXlsxTipo.TextoLongo, 50, TextoLivre: true),
        new("Categoria do objeto", "Categoria do objeto da contratação.", t => t.CategoriaObjeto, Largura: 26),
        new("Origem", "Órgão comunicante, TCDF ou Anterior ao regime.", t => t.Origem, Largura: 18),
        new("Criticidade", "Criticidade do processo (art. 11 da IN SGDI nº 1/2026); vazio sem criticidade.",
            t => t.Criticidade, Largura: 12),
        new("Situação", "Situação do processo no dia da extração, calculada das datas (a mesma da lista).",
            t => t.Situacao, Largura: 26),
        new("Chegada à SGDI", "Data em que o processo chegou à SGDI: o início do tempo na SGDI.",
            t => t.ChegadaSgdi, PeXlsxTipo.Data, 14),
        new("Saída da SGDI", "Data do primeiro fato que encerrou a análise (ver a coluna seguinte). "
            + "Vazia enquanto a análise está em andamento.", t => t.SaidaSgdi, PeXlsxTipo.Data, 14),
        new("Fato da saída", "O fato que encerrou a análise: retorno ao órgão, retorno ao Gab SGDI com a "
            + "devolução ao órgão dispensada, nota informativa, restituição ao órgão ou assinatura do contrato.",
            t => t.FatoSaida, Largura: 28),
        new("Em andamento", "Sim quando a análise ainda não terminou (a situação não é Contrato assinado, "
            + "Restituído ao órgão, Nota informativa enviada nem Análise concluída): o tempo total conta até "
            + "o dia da extração.", t => t.EmAndamento ? "Sim" : "Não", Largura: 13),
        new("SGDI até SUBGD (dias)", "Chegada à SGDI até a chegada à SUBGD. " + ExplicacaoTrecho,
            t => t.SgdiParaSubgd, PeXlsxTipo.Numero, 12),
        new("SUBGD até UGTIC (dias)", "Chegada à SUBGD até a chegada à UGTIC. " + ExplicacaoTrecho
            + " Com a UGTIC dispensada (não se aplica), fica vazio.", t => t.SubgdParaUgtic, PeXlsxTipo.Numero, 12),
        new("UGTIC até Gab SGDI (dias)", "Chegada à UGTIC até o retorno ao Gab SGDI. " + ExplicacaoTrecho,
            t => t.UgticParaRetornoGab, PeXlsxTipo.Numero, 12),
        new("Gab SGDI até órgão (dias)", "Retorno ao Gab SGDI até o retorno ao órgão. " + ExplicacaoTrecho
            + " Com a devolução ao órgão dispensada (não se aplica), fica vazio.",
            t => t.RetornoGabParaOrgao, PeXlsxTipo.Numero, 12),
        new("Área técnica (dias)", "Encaminhamento à área técnica (SUBSIS ou SUBINFRA) até o retorno dela. "
            + ExplicacaoTrecho, t => t.AnaliseTecnica, PeXlsxTipo.Numero, 12),
        new("Chegada até nota informativa (dias)", "Chegada à SGDI até o envio da nota informativa. "
            + ExplicacaoTrecho, t => t.ChegadaParaNotaInformativa, PeXlsxTipo.Numero, 14),
        new("Espera pelo órgão (dias)", "Dias esperando o esclarecimento pedido ao órgão: do pedido até a "
            + "resposta (sem resposta, até o fim do tempo total). É tempo fora da SGDI, mas fica DENTRO do "
            + "tempo total; vazio sem pedido de esclarecimento.", t => t.EsperaEsclarecimento, PeXlsxTipo.Numero, 12),
        new("Tempo total na SGDI (dias)", "Da chegada à SGDI até a saída; em andamento, até o dia da "
            + "extração. Vazio sem a data de chegada à SGDI.", t => t.TempoTotal, PeXlsxTipo.Numero, 13),
        new("Tempo sem a espera (dias)", "O tempo total menos a espera pelo esclarecimento do órgão: o "
            + "tempo de fato na SGDI.", t => t.TempoSemEspera, PeXlsxTipo.Numero, 13),
        new("UGTIC não se aplica", "Sim quando a passagem pela UGTIC foi dispensada.",
            t => t.UgticNaoSeAplica ? "Sim" : null, Largura: 12),
        new("Retorno ao órgão não se aplica", "Sim quando a devolução ao órgão foi dispensada.",
            t => t.RetornoOrgaoNaoSeAplica ? "Sim" : null, Largura: 14),
        new("Área técnica", "Área técnica para onde o processo foi encaminhado (SUBSIS ou SUBINFRA).",
            t => t.AnaliseTecnicaArea, Largura: 12)
    };

    /// <summary>As regras de cálculo, em linguagem simples (Leia-me da planilha e rodapé do PDF).</summary>
    public static readonly IReadOnlyList<(string Rotulo, string Texto)> Regras = new List<(string, string)>
    {
        ("Dias", "Todos os tempos são em dias corridos, contados entre as datas registradas no processo."),
        ("Trecho vazio", "Sem uma das duas datas o trecho fica vazio e não entra na média, na mediana, no "
            + "mínimo nem no máximo. É o caso do trecho que ainda não terminou e da etapa que não se aplica "
            + "(UGTIC ou devolução ao órgão dispensadas)."),
        ("Saída da SGDI", "O primeiro fato que encerrou a análise: retorno ao órgão, retorno ao Gab SGDI com "
            + "a devolução ao órgão dispensada, nota informativa, restituição ao órgão ou assinatura do contrato."),
        ("Em andamento", "Análise que ainda não terminou: o tempo total conta até o dia da extração e entra "
            + "só na linha \"até hoje\" do resumo, separado das análises encerradas."),
        ("Espera pelo órgão", "O tempo esperando o esclarecimento pedido ao órgão fica dentro do tempo total "
            + "e aparece à parte, junto do tempo sem essa espera."),
        ("Processos", "Entram os processos que passam nos filtros, inclusive os de contrato assinado. Sem "
            + "origem escolhida, as contratações anteriores ao regime ficam de fora, como no painel."),
        ("Painel", "Os tempos médios do painel interno saem da mesma conta: sem filtro, as médias deste "
            + "relatório são as do painel.")
    };

    // ── XLSX ────────────────────────────────────────────────────────────────

    public static byte[] Planilha(CtrRelatorioTemposResponse relatorio)
    {
        var processos = new PeXlsxAba
        {
            Nome = AbaProcessos,
            Colunas = Colunas.Select(c => new PeXlsxColuna
            {
                Titulo = c.Titulo,
                Tipo = c.Tipo,
                Casas = c.Tipo == PeXlsxTipo.Numero ? 0 : null,
                Largura = c.Largura,
                Ajuda = c.Ajuda
            }).ToList(),
            Linhas = relatorio.Processos
                .Select(t => Colunas.Select(c => ParaCelula(c.Valor(t))).ToArray())
                .ToList()
        };

        var resumo = new PeXlsxAba
        {
            Nome = AbaResumo,
            Colunas = ColunasDoResumo("Trecho", "O trecho medido (ver as regras acima)."),
            Linhas = relatorio.Resumo.Select(r => LinhaDoResumo(r.Trecho, r)).ToList()
        };

        var categorias = new PeXlsxAba
        {
            Nome = AbaCategorias,
            Colunas = new List<PeXlsxColuna>
            {
                new() { Titulo = "Categoria do objeto", Largura = 30, Ajuda = "Categoria do objeto da contratação." },
                new() { Titulo = "Processos", Tipo = PeXlsxTipo.Numero, Casas = 0, Largura = 11,
                    Ajuda = "Processos da categoria no relatório." },
                new() { Titulo = "Em andamento", Tipo = PeXlsxTipo.Numero, Casas = 0, Largura = 13,
                    Ajuda = "Processos da categoria com a análise em andamento." }
            }
            .Concat(ColunasDoResumo(null, null).Skip(1))
            .ToList(),
            Linhas = relatorio.PorCategoria
                .Select(c => new object?[] { c.Categoria, (decimal)c.Processos, (decimal)c.EmAndamento }
                    .Concat(LinhaDoResumo(null, c.TempoTotal).Skip(1)).ToArray())
                .ToList()
        };

        return PeXlsx.Gerar(new[] { processos, resumo, categorias }, LeiaMe(relatorio));
    }

    private static List<PeXlsxColuna> ColunasDoResumo(string? primeira, string? ajudaPrimeira) => new()
    {
        new() { Titulo = primeira ?? "Trecho", Tipo = PeXlsxTipo.TextoLongo, Largura = 50, Ajuda = ajudaPrimeira },
        new() { Titulo = "Amostra", Tipo = PeXlsxTipo.Numero, Casas = 0, Largura = 10,
            Ajuda = "Quantos processos têm o tempo (os vazios ficam fora)." },
        new() { Titulo = "Média (dias)", Tipo = PeXlsxTipo.Numero, Casas = 1, Largura = 12,
            Ajuda = "Média da amostra, com uma casa decimal." },
        new() { Titulo = "Mediana (dias)", Tipo = PeXlsxTipo.Numero, Casas = 1, Largura = 12,
            Ajuda = "O valor do meio da amostra ordenada (com amostra par, a média dos dois do meio)." },
        new() { Titulo = "Mínimo (dias)", Tipo = PeXlsxTipo.Numero, Casas = 0, Largura = 12,
            Ajuda = "O menor tempo da amostra." },
        new() { Titulo = "Máximo (dias)", Tipo = PeXlsxTipo.Numero, Casas = 0, Largura = 12,
            Ajuda = "O maior tempo da amostra." }
    };

    private static object?[] LinhaDoResumo(string? titulo, CtrResumoTempo r) => new object?[]
    {
        titulo,
        (decimal)r.Amostra,
        r.Media == null ? null : (decimal)r.Media.Value,
        r.Mediana == null ? null : (decimal)r.Mediana.Value,
        r.Minimo == null ? null : (decimal)r.Minimo.Value,
        r.Maximo == null ? null : (decimal)r.Maximo.Value
    };

    private static List<(string Rotulo, string Valor)> LeiaMe(CtrRelatorioTemposResponse relatorio)
    {
        var itens = new List<(string, string)>
        {
            ("Relatório", "Tempos de tramitação dentro da SGDI · Supervisão Contínua das Contratações"),
            ("Extraído em", ExtraidoEm(relatorio)),
            ("Processos", TextoDosProcessos(relatorio))
        };
        itens.AddRange(relatorio.Filtros.Select(f => ($"Filtro · {f.Rotulo}", f.Valor)));
        itens.AddRange(Regras.Select(r => ($"Regra · {r.Rotulo}", r.Texto)));
        return itens;
    }

    /// <summary>"03/12/2026 14:05 (horário de Brasília)".</summary>
    public static string ExtraidoEm(CtrRelatorioTemposResponse relatorio) =>
        $"{DateTimeHelper.ToBrasilia(relatorio.GeradoEm):dd/MM/yyyy HH:mm} (horário de Brasília)";

    /// <summary>Quantos processos, quantos em andamento e o aviso do teto, quando passou dele.</summary>
    public static string TextoDosProcessos(CtrRelatorioTemposResponse relatorio)
    {
        var texto = $"{relatorio.Processos.Count} processo(s), {relatorio.TotalEmAndamento} com a análise em andamento";
        if (relatorio.Limitado)
            texto += $". Os filtros trazem {relatorio.TotalProcessos} processos; o relatório mostra os "
                + $"{relatorio.Processos.Count} de chegada mais recente. Use filtros para ver os demais.";
        return texto;
    }

    private static object? ParaCelula(object? valor) => valor switch
    {
        int numero => (decimal)numero,
        _ => valor
    };

    // ── CSV ─────────────────────────────────────────────────────────────────

    /// <summary>A aba dos processos em CSV (UTF-8 com BOM, ";", CRLF), como o export da lista.</summary>
    public static byte[] Csv(CtrRelatorioTemposResponse relatorio)
    {
        var csv = new CsvEscritor();
        csv.Linha(Colunas.Select(c => c.Titulo));
        foreach (var t in relatorio.Processos)
            csv.Linha(Colunas.Select(c => (TextoDaCelula(c.Valor(t)), c.TextoLivre)));
        return csv.ParaBytes();
    }

    private static string TextoDaCelula(object? valor) => valor switch
    {
        null => string.Empty,
        DateOnly data => data.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
        int numero => numero.ToString(CultureInfo.InvariantCulture),
        _ => Convert.ToString(valor, CultureInfo.InvariantCulture) ?? string.Empty
    };
}
