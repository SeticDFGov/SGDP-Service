using System.Globalization;
using api.Contratacoes;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace service.Contratacoes;

/// <summary>
/// Relatório de tempos de tramitação dentro da SGDI em PDF, para juntar ao processo SEI: A4
/// paisagem, cabeçalho com os filtros aplicados e a data da extração, o resumo de cada trecho,
/// o resumo por categoria, a tabela por processo (o cabeçalho dela se repete em cada página) e
/// as regras de cálculo. Mesmo padrão dos PDFs do módulo (QuestPDF, licença no construtor
/// estático).
/// </summary>
public static class CtrRelatorioTemposPdf
{
    static CtrRelatorioTemposPdf()
    {
        // O Program.cs já define a licença na API; aqui garante o mesmo fora dela
        // (testes e qualquer host que não passe pela inicialização da aplicação).
        QuestPDF.Settings.License = LicenseType.Community;
    }

    private const string Vazio = "-";
    private const string NaoSeAplica = "n/a";

    public static byte[] Gerar(CtrRelatorioTemposResponse relatorio)
    {
        return Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4.Landscape());
                page.Margin(1f, Unit.Centimetre);
                page.DefaultTextStyle(t => t.FontSize(8));

                page.Header().Column(col =>
                {
                    col.Item().Text("Tempos de tramitação dentro da SGDI").FontSize(14).SemiBold();
                    col.Item().Text("Supervisão Contínua das Contratações · Subsecretaria de Governança Digital (SGDI)")
                        .FontSize(9).Italic();
                    col.Item().PaddingTop(4).Text($"Extraído em {CtrRelatorioTemposArquivos.ExtraidoEm(relatorio)}")
                        .FontSize(8);
                    col.Item().Text(t =>
                    {
                        t.DefaultTextStyle(s => s.FontSize(8));
                        t.Span("Filtros: ").SemiBold();
                        t.Span(string.Join("; ", relatorio.Filtros.Select(f => $"{f.Rotulo}: {f.Valor}")));
                    });
                    col.Item().PaddingTop(4).LineHorizontal(1);
                });

                page.Content().PaddingVertical(6).Column(col =>
                {
                    col.Spacing(6);

                    col.Item().Text(CtrRelatorioTemposArquivos.TextoDosProcessos(relatorio) + ".");

                    // Os dois resumos lado a lado: o dos trechos e o por categoria
                    col.Item().Row(row =>
                    {
                        row.Spacing(16);
                        row.RelativeItem(10).Column(esquerda =>
                        {
                            Secao(esquerda, "Resumo dos trechos (dias corridos)");
                            esquerda.Item().Table(table =>
                            {
                                table.ColumnsDefinition(c =>
                                {
                                    c.RelativeColumn(6);
                                    for (var i = 0; i < 5; i++) c.RelativeColumn(1.2f);
                                });
                                Cabecalho(table, 1, "Trecho", "Amostra", "Média", "Mediana", "Mínimo", "Máximo");
                                foreach (var r in relatorio.Resumo)
                                    LinhaResumo(table, r.Trecho, r);
                            });
                        });

                        row.RelativeItem(10).Column(direita =>
                        {
                            Secao(direita, "Tempo total por categoria (análises encerradas)");
                            if (relatorio.PorCategoria.Count == 0)
                                direita.Item().Text("Sem processos.").Italic().FontColor(Colors.Grey.Darken1);
                            else
                            direita.Item().Table(table =>
                            {
                                table.ColumnsDefinition(c =>
                                {
                                    c.RelativeColumn(2.6f);
                                    for (var i = 0; i < 7; i++) c.RelativeColumn(1.1f);
                                });
                                Cabecalho(table, 1, "Categoria", "Processos", "Em andamento", "Amostra", "Média",
                                    "Mediana", "Mín.", "Máx.");
                                foreach (var c in relatorio.PorCategoria)
                                {
                                    Celula(table, c.Categoria);
                                    Celula(table, Numero(c.Processos), direita: true);
                                    Celula(table, Numero(c.EmAndamento), direita: true);
                                    Celula(table, Numero(c.TempoTotal.Amostra), direita: true);
                                    Celula(table, Decimal(c.TempoTotal.Media), direita: true);
                                    Celula(table, Decimal(c.TempoTotal.Mediana), direita: true);
                                    Celula(table, Numero(c.TempoTotal.Minimo), direita: true);
                                    Celula(table, Numero(c.TempoTotal.Maximo), direita: true);
                                }
                            });

                            // As regras ao lado do resumo dos trechos (ocupam o espaço que sobra ali)
                            direita.Item().PaddingTop(6).Column(regras =>
                            {
                                regras.Spacing(1);
                                Secao(regras, "Como ler");
                                regras.Item().Text("* análise em andamento: o total conta até o dia da extração. "
                                    + $"\"{NaoSeAplica}\": a etapa não se aplica (dispensada). \"{Vazio}\": falta uma das datas do trecho.")
                                    .FontSize(7);
                                foreach (var (rotulo, texto) in CtrRelatorioTemposArquivos.Regras)
                                    regras.Item().Text(t =>
                                    {
                                        t.DefaultTextStyle(e => e.FontSize(7));
                                        t.Span($"{rotulo}: ").SemiBold();
                                        t.Span(texto);
                                    });
                            });
                        });
                    });

                    Secao(col, "Tempos por processo (dias corridos)");
                    if (relatorio.Processos.Count == 0)
                        col.Item().Text("Nenhum processo com estes filtros.").Italic().FontColor(Colors.Grey.Darken1);
                    else
                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(c =>
                            {
                                c.RelativeColumn(4.2f); // processo e órgão
                                c.RelativeColumn(3);    // categoria
                                c.RelativeColumn(3);    // situação
                                c.RelativeColumn(1.8f); // chegada
                                c.RelativeColumn(2.6f); // saída e o fato
                                for (var i = 0; i < 8; i++) c.RelativeColumn(1.25f);
                            });
                            Cabecalho(table, 5, "Processo e órgão", "Categoria", "Situação", "Chegada à SGDI",
                                "Saída da SGDI", "SGDI até SUBGD", "SUBGD até UGTIC", "UGTIC até Gab SGDI",
                                "Gab SGDI até órgão", "Área técnica", "Chegada até nota", "Espera pelo órgão",
                                "Total na SGDI");
                            foreach (var t in relatorio.Processos)
                            {
                                Celula(table, $"{t.NumeroProcesso}\n{t.OrgaoSigla}");
                                Celula(table, t.CategoriaObjeto);
                                Celula(table, t.Situacao);
                                Celula(table, Data(t.ChegadaSgdi));
                                Celula(table, t.SaidaSgdi == null ? (t.EmAndamento ? "em andamento" : Vazio)
                                    : $"{Data(t.SaidaSgdi)}\n{t.FatoSaida}");
                                Celula(table, Numero(t.SgdiParaSubgd), direita: true);
                                Celula(table, t.UgticNaoSeAplica ? NaoSeAplica : Numero(t.SubgdParaUgtic), direita: true);
                                Celula(table, t.UgticNaoSeAplica ? NaoSeAplica : Numero(t.UgticParaRetornoGab), direita: true);
                                Celula(table, t.RetornoOrgaoNaoSeAplica ? NaoSeAplica : Numero(t.RetornoGabParaOrgao),
                                    direita: true);
                                Celula(table, Numero(t.AnaliseTecnica), direita: true);
                                Celula(table, Numero(t.ChegadaParaNotaInformativa), direita: true);
                                Celula(table, Numero(t.EsperaEsclarecimento), direita: true);
                                Celula(table, t.TempoTotal == null ? Vazio
                                    : t.EmAndamento ? $"{t.TempoTotal}*" : Numero(t.TempoTotal), direita: true);
                            }
                        });
                });

                page.Footer().Column(col =>
                {
                    col.Item().LineHorizontal(1);
                    col.Item().PaddingTop(4).Row(row =>
                    {
                        row.RelativeItem().Text(
                            $"Gerado pelo SGDP · Supervisão Contínua das Contratações · {CtrRelatorioTemposArquivos.ExtraidoEm(relatorio)}")
                            .FontSize(7);
                        row.ConstantItem(80).AlignRight().Text(t =>
                        {
                            t.DefaultTextStyle(s => s.FontSize(7));
                            t.CurrentPageNumber();
                            t.Span(" / ");
                            t.TotalPages();
                        });
                    });
                });
            });
        }).GeneratePdf();
    }

    private static void LinhaResumo(TableDescriptor table, string titulo, CtrResumoTempo r)
    {
        Celula(table, titulo);
        Celula(table, Numero(r.Amostra), direita: true);
        Celula(table, Decimal(r.Media), direita: true);
        Celula(table, Decimal(r.Mediana), direita: true);
        Celula(table, Numero(r.Minimo), direita: true);
        Celula(table, Numero(r.Maximo), direita: true);
    }

    private static string Data(DateOnly? data) =>
        data?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? Vazio;

    private static string Numero(int? valor) =>
        valor?.ToString(CultureInfo.InvariantCulture) ?? Vazio;

    /// <summary>Uma casa, com vírgula decimal ("12,5").</summary>
    private static string Decimal(double? valor) =>
        valor?.ToString("0.0", VirgulaDecimal) ?? Vazio;

    // Sem depender dos dados de cultura instalados no servidor (como o valor do CSV)
    private static readonly NumberFormatInfo VirgulaDecimal = new() { NumberDecimalSeparator = "," };

    private static void Secao(ColumnDescriptor col, string titulo)
    {
        col.Item().PaddingTop(2).PaddingBottom(2).Text(titulo).FontSize(9.5f).SemiBold();
    }

    /// <summary>Cabeçalho que se repete em cada página; as colunas depois das <paramref name="textuais"/> são números, à direita.</summary>
    private static void Cabecalho(TableDescriptor table, int textuais, params string[] titulos)
    {
        table.Header(header =>
        {
            for (var i = 0; i < titulos.Length; i++)
            {
                var celula = header.Cell().Background(Colors.Grey.Lighten3).Padding(2);
                (i < textuais ? celula : celula.AlignRight()).Text(titulos[i]).SemiBold().FontSize(7);
            }
        });
    }

    /// <summary>Célula inteira na mesma página (a linha não se parte entre duas páginas).</summary>
    private static void Celula(TableDescriptor table, string texto, bool direita = false)
    {
        var celula = table.Cell().BorderBottom(1).BorderColor(Colors.Grey.Lighten2).Padding(2).ShowEntire();
        if (direita) celula.AlignRight().Text(texto);
        else celula.Text(texto);
    }
}
