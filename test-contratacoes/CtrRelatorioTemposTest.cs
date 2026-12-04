using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using api.Contratacoes;
using Controllers.Contratacoes;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Models.Contratacoes;
using service.Contratacoes;
using Xunit;

namespace test.contratacoes;

/// <summary>
/// Relatório de tempos de tramitação dentro da SGDI (pedido de 2026-12-03): amostra conhecida,
/// filtros da lista, registros históricos fora por padrão, análise em andamento, trechos pulados,
/// espera pelo esclarecimento do órgão, igualdade com os tempos médios do painel e as três
/// saídas (PDF, XLSX conferido pelo OpenXmlValidator e CSV). Gera PDF, então fica na coleção
/// que serializa as classes de PDF.
/// </summary>
[Collection(CtrDespachoPdfCollection.Nome)]
public class CtrRelatorioTemposTest : CtrTestBase
{
    private const string NumeroA = "04044-00000101/2026-11";
    private const string NumeroB = "04044-00000102/2026-12";
    private const string NumeroC = "00080-00000103/2026-13";
    private const string NumeroD = "00080-00000104/2026-14";
    private const string NumeroE = "00480-00000105/2026-15";
    private const string NumeroHistorico = "00480-00000106/2026-16";

    private readonly CtrProcessoService _service;

    public CtrRelatorioTemposTest()
    {
        _service = NovoProcessoService();

        // A: trâmite completo, devolvido ao órgão em 12 dias; análise técnica de 4 dias e 2 dias
        // esperando o esclarecimento do órgão
        SemearProcesso(NumeroA, p =>
        {
            p.OrgaoSigla = "SEEC";
            p.ChegadaSgdi = DiasAtras(40);
            p.ChegadaSubgd = DiasAtras(38);
            p.ChegadaUgtic = DiasAtras(35);
            p.RetornoGabSgdi = DiasAtras(30);
            p.RetornoOrgao = DiasAtras(28);
            p.AnaliseTecnicaEncaminhadaEm = DiasAtras(37);
            p.AnaliseTecnicaArea = CtrDominios.AreaTecnica.Subsis;
            p.AnaliseTecnicaRetornoEm = DiasAtras(33);
            p.EsclarecimentoSolicitadoEm = DiasAtras(36);
            p.EsclarecimentoDescricao = "Pedido de ETP";
            p.EsclarecimentoRespondidoEm = DiasAtras(34);
        });

        // B: UGTIC dispensada e devolução ao órgão dispensada: sai no retorno ao Gab (10 dias)
        SemearProcesso(NumeroB, p =>
        {
            p.OrgaoSigla = "SEEC";
            p.ChegadaSgdi = DiasAtras(20);
            p.ChegadaSubgd = DiasAtras(16);
            p.UgticNaoSeAplica = true;
            p.RetornoGabSgdi = DiasAtras(10);
            p.RetornoOrgaoNaoSeAplica = true;
        });

        // C: em andamento, esperando o esclarecimento do órgão há 5 dias (15 dias até hoje)
        SemearProcesso(NumeroC, p =>
        {
            p.OrgaoSigla = "SEEDF";
            p.CategoriaObjeto = CtrDominios.CategoriaObjeto.SistemasGestao;
            p.ChegadaSgdi = DiasAtras(15);
            p.ChegadaSubgd = DiasAtras(12);
            p.EsclarecimentoSolicitadoEm = DiasAtras(5);
            p.EsclarecimentoDescricao = "Pedido de TR";
        });

        // D: encerrado pela nota informativa em 6 dias
        SemearProcesso(NumeroD, p =>
        {
            p.OrgaoSigla = "SEEDF";
            p.CategoriaObjeto = CtrDominios.CategoriaObjeto.SistemasGestao;
            p.ChegadaSgdi = DiasAtras(50);
            p.NotaInformativaEnviadaEm = DiasAtras(44);
            p.NotaInformativaDocumentoSei = "123";
        });

        // E: devolvido ao órgão em 10 dias e depois com o contrato assinado (a saída é a devolução)
        SemearProcesso(NumeroE, p =>
        {
            p.OrgaoSigla = "CGDF";
            p.CategoriaObjeto = CtrDominios.CategoriaObjeto.Outros;
            p.ChegadaSgdi = DiasAtras(70);
            p.ChegadaSubgd = DiasAtras(66);
            p.RetornoOrgao = DiasAtras(60);
            p.DataAssinaturaContrato = DiasAtras(5);
        });

        // Registro histórico: fora por padrão, como nas estatísticas do painel
        SemearProcesso(NumeroHistorico, p =>
        {
            p.OrgaoSigla = "SLU";
            p.Origem = CtrDominios.Origem.AnteriorAoRegime;
            p.Criticidade = null;
            p.ChegadaSgdi = DiasAtras(900);
            p.RetornoOrgao = DiasAtras(880);
            p.DataAssinaturaContrato = DiasAtras(800);
            p.NumeroContrato = "Contrato 1/2024";
        });

        // Excluído: não entra em nada
        SemearProcesso("00480-00000107/2026-17", p =>
        {
            p.Ativo = false;
            p.ChegadaSgdi = DiasAtras(9);
        });
    }

    private static CtrResumoTempo Linha(CtrRelatorioTemposResponse r, string codigo) =>
        r.Resumo.Single(l => l.Codigo == codigo);

    private static CtrTempoProcessoResponse Processo(CtrRelatorioTemposResponse r, string numero) =>
        r.Processos.Single(p => p.NumeroProcesso == numero);

    // ══ Cálculo ═══════════════════════════════════════════════════════════════

    [Fact]
    public async Task SemFiltro_TrazOsDaSupervisao_ComOsDeContratoAssinado_ESemHistoricosNemExcluidos()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());

        Assert.Equal(new[] { NumeroA, NumeroB, NumeroC, NumeroD, NumeroE }.OrderBy(n => n),
            r.Processos.Select(p => p.NumeroProcesso).OrderBy(n => n));
        Assert.Equal(5, r.TotalProcessos);
        Assert.False(r.Limitado);
        Assert.Equal(1, r.TotalEmAndamento);
        // Ordem: chegada mais recente primeiro
        Assert.Equal(new[] { NumeroC, NumeroB, NumeroA, NumeroD, NumeroE }, r.Processos.Select(p => p.NumeroProcesso));
        Assert.Equal(Hoje, r.Hoje);
        Assert.Contains(r.Filtros, f => f.Rotulo == "Origem" && f.Valor.Contains("sem as contratações anteriores ao regime"));
    }

    [Fact]
    public async Task TemposPorProcesso_ComAAmostraConhecida()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());

        var a = Processo(r, NumeroA);
        Assert.Equal((2, 3, 5, 2), (a.SgdiParaSubgd, a.SubgdParaUgtic, a.UgticParaRetornoGab, a.RetornoGabParaOrgao));
        Assert.Equal(4, a.AnaliseTecnica);
        Assert.Null(a.ChegadaParaNotaInformativa);
        Assert.Equal(12, a.TempoTotal);
        Assert.Equal(2, a.EsperaEsclarecimento);
        Assert.Equal(10, a.TempoSemEspera);
        Assert.False(a.EmAndamento);
        Assert.Equal(DiasAtras(28), a.SaidaSgdi);
        Assert.Equal(CtrTemposTramitacao.FatoRetornoOrgao, a.FatoSaida);
        Assert.Equal(CtrDominios.Situacao.AnaliseConcluida, a.Situacao);

        var d = Processo(r, NumeroD);
        Assert.Equal(6, d.ChegadaParaNotaInformativa);
        Assert.Equal(6, d.TempoTotal);
        Assert.Equal(CtrTemposTramitacao.FatoNotaInformativa, d.FatoSaida);

        // Contrato assinado depois da devolução: a saída da SGDI é a devolução, não a assinatura
        var e = Processo(r, NumeroE);
        Assert.Equal(10, e.TempoTotal);
        Assert.Equal(CtrTemposTramitacao.FatoRetornoOrgao, e.FatoSaida);
        Assert.Equal(CtrDominios.Situacao.ContratoAssinado, e.Situacao);
        // Sem o retorno ao Gab, o trecho Gab até órgão fica vazio
        Assert.Null(e.RetornoGabParaOrgao);
    }

    [Fact]
    public async Task TrechoPulado_FicaVazioEForaDaMedia_EADevolucaoDispensadaSaiNoRetornoAoGab()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());

        var b = Processo(r, NumeroB);
        Assert.True(b.UgticNaoSeAplica);
        Assert.True(b.RetornoOrgaoNaoSeAplica);
        Assert.Equal(4, b.SgdiParaSubgd);
        Assert.Null(b.SubgdParaUgtic);
        Assert.Null(b.UgticParaRetornoGab);
        Assert.Null(b.RetornoGabParaOrgao);
        Assert.Equal(10, b.TempoTotal);
        Assert.Equal(CtrTemposTramitacao.FatoRetornoGabDispensado, b.FatoSaida);

        // Só o A tem os trechos da UGTIC e do órgão
        Assert.Equal(1, Linha(r, CtrTemposTramitacao.SubgdParaUgtic).Amostra);
        Assert.Equal(3d, Linha(r, CtrTemposTramitacao.SubgdParaUgtic).Media);
        Assert.Equal(1, Linha(r, CtrTemposTramitacao.RetornoGabParaOrgao).Amostra);
    }

    [Fact]
    public async Task EmAndamento_ContaAteHoje_ComAEsperaDentroDoTotal_ESeparadoDasEncerradas()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());

        var c = Processo(r, NumeroC);
        Assert.True(c.EmAndamento);
        Assert.Equal(CtrDominios.Situacao.EsclarecimentosSolicitados, c.Situacao);
        Assert.Null(c.SaidaSgdi);
        Assert.Equal(15, c.TempoTotal);
        Assert.Equal(5, c.EsperaEsclarecimento);
        Assert.Equal(10, c.TempoSemEspera);

        var emAndamento = Linha(r, CtrTemposTramitacao.TempoTotalEmAndamento);
        Assert.Equal(1, emAndamento.Amostra);
        Assert.Equal(15d, emAndamento.Media);

        // As encerradas: A 12, B 10, D 6 e E 10
        var total = Linha(r, CtrTemposTramitacao.TempoTotal);
        Assert.Equal(4, total.Amostra);
        Assert.Equal(9.5d, total.Media);
        Assert.Equal(10d, total.Mediana);
        Assert.Equal(6, total.Minimo);
        Assert.Equal(12, total.Maximo);

        var semEspera = Linha(r, CtrTemposTramitacao.TempoSemEspera);
        Assert.Equal(9d, semEspera.Media);

        // A espera pelo órgão: A 2 e C 5
        var espera = Linha(r, CtrTemposTramitacao.EsperaEsclarecimento);
        Assert.Equal(2, espera.Amostra);
        Assert.Equal(3.5d, espera.Media);
    }

    [Fact]
    public async Task Resumo_MedianaComAmostraPar_EMinimoEMaximo()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());

        // SGDI até SUBGD: A 2, B 4, C 3 e E 4
        var linha = Linha(r, CtrTemposTramitacao.SgdiParaSubgd);
        Assert.Equal(4, linha.Amostra);
        Assert.Equal(3.5d, linha.Mediana);
        Assert.Equal(2, linha.Minimo);
        Assert.Equal(4, linha.Maximo);
        Assert.Equal(10, r.Resumo.Count);
        Assert.All(r.Resumo, l => Assert.False(string.IsNullOrWhiteSpace(l.Trecho)));
    }

    [Fact]
    public async Task PorCategoria_TotalDasEncerradasEOsEmAndamento()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());

        var sistemas = r.PorCategoria.Single(c => c.Categoria == CtrDominios.CategoriaObjeto.SistemasGestao);
        Assert.Equal(2, sistemas.Processos);
        Assert.Equal(1, sistemas.EmAndamento);
        Assert.Equal(1, sistemas.TempoTotal.Amostra);
        Assert.Equal(6d, sistemas.TempoTotal.Media);

        var rede = r.PorCategoria.Single(c => c.Categoria == CtrDominios.CategoriaObjeto.InfraestruturaRede);
        Assert.Equal(2, rede.Processos);
        Assert.Equal(11d, rede.TempoTotal.Media);
        // Mais processos primeiro, empate pelo nome
        Assert.Equal(CtrDominios.CategoriaObjeto.Outros, r.PorCategoria[^1].Categoria);
    }

    [Fact]
    public async Task IgualAoPainel_SemFiltro()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());
        var painel = (await _service.MontarPainelAsync(15)).TemposMedios;

        Assert.Equal(painel.SgdiParaSubgd, Linha(r, CtrTemposTramitacao.SgdiParaSubgd).Media);
        Assert.Equal(painel.SubgdParaUgtic, Linha(r, CtrTemposTramitacao.SubgdParaUgtic).Media);
        Assert.Equal(painel.UgticParaRetornoGab, Linha(r, CtrTemposTramitacao.UgticParaRetornoGab).Media);
        Assert.Equal(painel.RetornoGabParaOrgao, Linha(r, CtrTemposTramitacao.RetornoGabParaOrgao).Media);
        Assert.Equal(painel.ChegadaParaConclusao, Linha(r, CtrTemposTramitacao.TempoTotal).Media);
        Assert.Equal(9.5d, painel.ChegadaParaConclusao);
        Assert.Equal(3.2d, painel.SgdiParaSubgd);
    }

    [Fact]
    public async Task Painel_ChegadaParaConclusao_ContaATodasAsFormasDeEncerrarAAnalise()
    {
        // Antes de 2026-12-03 era só da chegada até o retorno ao órgão (A 12 e E 10 = 11); a
        // nota informativa (D) e a devolução dispensada (B) ficavam de fora
        var painel = await _service.MontarPainelAsync(15);

        Assert.Equal(9.5d, painel.TemposMedios.ChegadaParaConclusao);
    }

    [Fact]
    public async Task Filtros_DaLista_Valem()
    {
        async Task<IEnumerable<string>> Numeros(CtrProcessoFiltro f) =>
            (await _service.MontarRelatorioTemposAsync(f)).Processos.Select(p => p.NumeroProcesso).OrderBy(n => n);

        Assert.Equal(new[] { NumeroC, NumeroD }.OrderBy(n => n),
            await Numeros(new CtrProcessoFiltro { Categoria = CtrDominios.CategoriaObjeto.SistemasGestao }));
        Assert.Equal(new[] { NumeroA, NumeroB }.OrderBy(n => n), await Numeros(new CtrProcessoFiltro { Sigla = "seec" }));
        Assert.Equal(new[] { NumeroE },
            await Numeros(new CtrProcessoFiltro { Situacao = CtrDominios.Situacao.ContratoAssinado }));
        // Período pela chegada à SGDI
        Assert.Equal(new[] { NumeroA, NumeroB, NumeroC }.OrderBy(n => n),
            await Numeros(new CtrProcessoFiltro { De = DiasAtras(45), Ate = DiasAtras(10) }));
        Assert.Equal(new[] { NumeroA }, await Numeros(new CtrProcessoFiltro { Filtro = "00000101" }));
        Assert.Empty(await Numeros(new CtrProcessoFiltro { Criticidade = CtrDominios.Criticidade.Baixa }));
        // Valor fora do domínio: vazio, como na lista
        Assert.Empty(await Numeros(new CtrProcessoFiltro { Situacao = "Qualquer coisa" }));

        var filtrado = await _service.MontarRelatorioTemposAsync(
            new CtrProcessoFiltro { Categoria = CtrDominios.CategoriaObjeto.SistemasGestao, De = DiasAtras(60) });
        Assert.Contains(filtrado.Filtros, f => f.Rotulo == "Categoria do objeto" && f.Valor == CtrDominios.CategoriaObjeto.SistemasGestao);
        Assert.Contains(filtrado.Filtros, f => f.Rotulo == "Chegada à SGDI" && f.Valor == $"a partir de {DiasAtras(60):dd/MM/yyyy}");
        // O resumo é só dos filtrados: D 6 é a única encerrada
        Assert.Equal(6d, Linha(filtrado, CtrTemposTramitacao.TempoTotal).Media);
    }

    [Fact]
    public async Task Historicos_SoComAOrigemEscolhida()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro { Origem = CtrDominios.Origem.AnteriorAoRegime });

        var historico = Assert.Single(r.Processos);
        Assert.Equal(NumeroHistorico, historico.NumeroProcesso);
        Assert.Equal(20, historico.TempoTotal);
        Assert.Contains(r.Filtros, f => f.Rotulo == "Origem" && f.Valor == CtrDominios.Origem.AnteriorAoRegime);

        var supervisao = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro { Origem = CtrDominios.Origem.OrgaoComunicante });
        Assert.Equal(5, supervisao.Processos.Count);
    }

    [Fact]
    public void Calcular_SemChegada_TotalVazio_EAssinaturaAntesDaChegadaNaoEhSaida()
    {
        var semChegada = new CtrProcesso { NumeroProcesso = "x", Origem = CtrDominios.Origem.Tcdf, DataAssinaturaContrato = DiasAtras(3) };
        var t = CtrTemposTramitacao.Calcular(semChegada, Hoje);
        Assert.Null(t.TempoTotal);
        Assert.Null(t.SaidaSgdi);
        Assert.False(t.EmAndamento);

        // Contrato assinado antes de chegar à SGDI (comunicado pelo TCDF): não há saída válida
        var assinadoAntes = new CtrProcesso { ChegadaSgdi = DiasAtras(10), DataAssinaturaContrato = DiasAtras(30) };
        Assert.Null(CtrTemposTramitacao.CalcularSaida(assinadoAntes));
        Assert.Null(CtrTemposTramitacao.Calcular(assinadoAntes, Hoje).TempoTotal);

        // Restituído: sai na restituição; a espera pendente é cortada nela
        var restituido = new CtrProcesso
        {
            ChegadaSgdi = DiasAtras(30), Restituido = true, RestituidoEm = DiasAtras(10), RestituidoMotivo = "x",
            EsclarecimentoSolicitadoEm = DiasAtras(20)
        };
        var tr = CtrTemposTramitacao.Calcular(restituido, Hoje);
        Assert.Equal(20, tr.TempoTotal);
        Assert.Equal(CtrTemposTramitacao.FatoRestituicao, tr.FatoSaida);
        Assert.Equal(10, tr.EsperaEsclarecimento);
        Assert.Equal(10, tr.TempoSemEspera);
    }

    [Fact]
    public async Task AcimaDoTeto_AvisaQueEstaLimitado()
    {
        // O teto é o do export (5.000); aqui basta conferir a conta com o total dos filtros
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());
        Assert.Equal(r.Processos.Count, r.TotalProcessos);
        Assert.DoesNotContain("Use filtros", CtrRelatorioTemposArquivos.TextoDosProcessos(r));

        r.TotalProcessos = 6000;
        r.Limitado = true;
        Assert.Contains("Use filtros", CtrRelatorioTemposArquivos.TextoDosProcessos(r));
    }

    // ══ PDF ═══════════════════════════════════════════════════════════════════

    private static int ContarPaginas(byte[] pdf)
    {
        var conteudo = Encoding.Latin1.GetString(pdf);
        var count = Regex.Match(conteudo, @"/Count\s+(\d+)");
        if (count.Success) return int.Parse(count.Groups[1].Value);
        var paginas = Regex.Matches(conteudo, @"/Type\s*/Page[^s]").Count;
        Assert.True(paginas > 0, "não foi possível contar as páginas do PDF");
        return paginas;
    }

    [Fact]
    public async Task Pdf_PoucosProcessos_UmaPagina()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());

        var pdf = CtrRelatorioTemposPdf.Gerar(r);

        Assert.Equal("%PDF", Encoding.ASCII.GetString(pdf, 0, 4));
        Assert.Equal(1, ContarPaginas(pdf));
    }

    [Fact]
    public async Task Pdf_MuitosProcessos_VariasPaginasSemErro_ESemProcessoNenhum()
    {
        for (var i = 0; i < 120; i++)
        {
            var indice = i;
            SemearProcesso($"04044-{10000 + indice:00000000}/2026-11", p =>
            {
                p.Objeto = "Objeto longo " + new string('x', 200);
                p.ChegadaSgdi = DiasAtras(100 + indice % 30);
                p.ChegadaSubgd = DiasAtras(90);
            });
        }

        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());
        Assert.True(ContarPaginas(CtrRelatorioTemposPdf.Gerar(r)) > 1);

        var vazio = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro { Situacao = "nenhuma" });
        Assert.Equal(1, ContarPaginas(CtrRelatorioTemposPdf.Gerar(vazio)));
    }

    // ══ Planilha ══════════════════════════════════════════════════════════════

    private static string Texto(Cell celula) =>
        celula.DataType?.Value == CellValues.InlineString ? celula.InlineString!.InnerText : celula.CellValue?.Text ?? string.Empty;

    private static Worksheet Aba(WorkbookPart livro, string nome)
    {
        var aba = livro.Workbook!.Sheets!.Elements<Sheet>().Single(s => s.Name == nome);
        return ((WorksheetPart)livro.GetPartById(aba.Id!)).Worksheet!;
    }

    [Fact]
    public async Task Planilha_AbasDosProcessosDoResumoEDaLeiaMe_ValidaNoOpenXml()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro { Sigla = "SEEC" });

        var bytes = CtrRelatorioTemposArquivos.Planilha(r);

        using var documento = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var erros = new DocumentFormat.OpenXml.Validation.OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2016)
            .Validate(documento).ToList();
        Assert.True(erros.Count == 0, string.Join(" | ", erros.Select(e => $"{e.Path?.XPath} {e.Description}")));

        var livro = documento.WorkbookPart!;
        var abas = livro.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value).ToList();
        Assert.Equal(new[] { CtrRelatorioTemposArquivos.AbaProcessos, CtrRelatorioTemposArquivos.AbaResumo,
            CtrRelatorioTemposArquivos.AbaCategorias, "Leia-me" }, abas);

        // Processos: cabeçalho + 2 linhas; o tempo total do A (12) sai como número
        var processos = Aba(livro, CtrRelatorioTemposArquivos.AbaProcessos);
        var linhas = processos.Descendants<Row>().ToList();
        Assert.Equal(3, linhas.Count);
        var cabecalho = linhas[0].Elements<Cell>().Select(Texto).ToList();
        Assert.Equal(CtrRelatorioTemposArquivos.Colunas.Select(c => c.Titulo), cabecalho);
        var colunaTotal = cabecalho.IndexOf("Tempo total na SGDI (dias)");
        var linhaA = linhas.Single(l => l.Elements<Cell>().Select(Texto).Contains(NumeroA));
        var celulaTotal = linhaA.Elements<Cell>().Single(c => c.CellReference!.Value!.StartsWith(((char)('A' + colunaTotal)).ToString()));
        Assert.Equal("12", celulaTotal.CellValue!.Text);
        Assert.Null(celulaTotal.DataType);

        // Resumo: as 10 linhas com o título do trecho
        var resumo = Aba(livro, CtrRelatorioTemposArquivos.AbaResumo).Descendants<Row>().ToList();
        Assert.Equal(11, resumo.Count);

        // Leia-me: filtros, data da extração e a explicação de cada coluna
        var leiaMe = Aba(livro, "Leia-me").Descendants<Cell>().Select(Texto).ToList();
        Assert.Contains("Filtro · Órgão (sigla)", leiaMe);
        Assert.Contains("SEEC", leiaMe);
        Assert.Contains("Extraído em", leiaMe);
        Assert.Contains(leiaMe, t => t.StartsWith("Dias esperando o esclarecimento"));
        Assert.Contains("Regra · Trecho vazio", leiaMe);
    }

    // ══ CSV do relatório ══════════════════════════════════════════════════════

    [Fact]
    public async Task Csv_DoRelatorio_UmaLinhaPorProcesso()
    {
        var r = await _service.MontarRelatorioTemposAsync(new CtrProcessoFiltro());

        var bytes = CtrRelatorioTemposArquivos.Csv(r);

        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var linhas = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(6, linhas.Length);
        var cabecalho = linhas[0].Split(';').ToList();
        var a = linhas.Single(l => l.StartsWith(NumeroA)).Split(';');
        Assert.Equal("12", a[cabecalho.IndexOf("Tempo total na SGDI (dias)")]);
        Assert.Equal(DiasAtras(40).ToString("dd/MM/yyyy"), a[cabecalho.IndexOf("Chegada à SGDI")]);
        Assert.Equal("Não", a[cabecalho.IndexOf("Em andamento")]);
    }

    // ══ Endpoints ═════════════════════════════════════════════════════════════

    private CtrProcessoController Controller(string email) => new(_service, NovoManifestacaoService(), Permissoes)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Email, email) }, "teste"))
            }
        }
    };

    [Fact]
    public async Task Endpoints_QuemNaoTemOPapelRecebe403_EOAnalistaRecebeOsArquivosComONome()
    {
        var semPapel = Controller(UserBasico.Email);
        Assert.IsType<ForbidResult>(await semPapel.RelatorioTempos(new CtrProcessoFiltro()));
        Assert.IsType<ForbidResult>(await semPapel.RelatorioTemposPdf(new CtrProcessoFiltro()));
        Assert.IsType<ForbidResult>(await semPapel.RelatorioTemposPlanilha(new CtrProcessoFiltro()));
        Assert.IsType<ForbidResult>(await semPapel.RelatorioTemposCsv(new CtrProcessoFiltro()));

        var analista = Controller(UserAnalista.Email);
        var json = Assert.IsType<OkObjectResult>(await analista.RelatorioTempos(new CtrProcessoFiltro()));
        Assert.IsType<CtrRelatorioTemposResponse>(json.Value);

        var pdf = Assert.IsType<FileContentResult>(await analista.RelatorioTemposPdf(new CtrProcessoFiltro()));
        Assert.Equal("application/pdf", pdf.ContentType);
        Assert.Equal($"tempos-tramitacao-sgdi-{Hoje:yyyy-MM-dd}.pdf", pdf.FileDownloadName);

        var xlsx = Assert.IsType<FileContentResult>(await analista.RelatorioTemposPlanilha(new CtrProcessoFiltro()));
        Assert.Equal(CtrRelatorioTemposArquivos.MimeXlsx, xlsx.ContentType);
        Assert.EndsWith(".xlsx", xlsx.FileDownloadName);

        var csv = Assert.IsType<FileContentResult>(await analista.RelatorioTemposCsv(new CtrProcessoFiltro()));
        Assert.EndsWith(".csv", csv.FileDownloadName);
    }
}
