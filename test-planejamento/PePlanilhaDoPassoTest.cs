using api.Planejamento;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Models.Planejamento;
using service;
using service.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// A planilha de um passo do PDTIC (pedido extra da E8): em XLSX, uma aba por seção visível do
/// passo (as desligadas no nível e as fora da planilha ficam de fora), na ordem, com as colunas de
/// sempre e a Leia-me com o passo (e o ciclo); desde a versão 11, o CSV é recusado (400); o ciclo obrigatório no passo com seção por ciclo (e o filtro
/// por ele); o nome do arquivo; o passo sem seção e o fora da trilha; e quem lê.
/// </summary>
public class PePlanilhaDoPassoTest : PePaineisTestBase
{
    private static string Texto(Cell celula) =>
        celula.DataType?.Value == CellValues.InlineString ? celula.InlineString!.InnerText : celula.CellValue?.Text ?? string.Empty;

    private static List<string> Abas(byte[] xlsx)
    {
        using var documento = SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        var erros = new DocumentFormat.OpenXml.Validation.OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2016).Validate(documento);
        Assert.Empty(erros);
        return documento.WorkbookPart!.Workbook!.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value!).ToList();
    }

    /// <summary>As linhas de uma aba (a primeira é o cabeçalho), com o texto de cada célula.</summary>
    private static List<List<string>> Linhas(byte[] xlsx, string aba)
    {
        using var documento = SpreadsheetDocument.Open(new MemoryStream(xlsx), false);
        var livro = documento.WorkbookPart!;
        var folha = livro.Workbook!.Sheets!.Elements<Sheet>().Single(s => s.Name == aba);
        var planilha = ((WorksheetPart)livro.GetPartById(folha.Id!)).Worksheet!;
        return planilha.Descendants<Row>().Select(r => r.Elements<Cell>().Select(Texto).ToList()).ToList();
    }

    private async Task<PePlanilhaArquivo> PassoAsync(long pdticId, string passo, string? formato, long? cicloId = null, app.Models.User? user = null) =>
        await Planilhas.PdticPassoAsync(pdticId, passo, formato, cicloId, await ContextoDe(user ?? UserOrgaoSes));

    [Fact]
    public async Task UmaSecao_OXlsxComALeiaMe_EOCsvRecusado()
    {
        // O passo dos princípios (1.3 desde a versão 11) é um dos que têm uma seção só (o PDTIC nasce com os do art. 4º)
        var id = (await AbrirSesAsync()).Id;

        // Versão 11: a planilha do passo só sai em xlsx (o CSV da seção continua na planilha da seção)
        var csv = await Assert.ThrowsAsync<ApiException>(() => PassoAsync(id, "preparacao.principios", "csv"));
        Assert.Equal((Codigo(ErrorCode.PePlanilhaInvalida), "A planilha do passo só sai em xlsx, com uma aba por seção."),
            (csv.Error.Code, csv.Error.Message));

        var xlsx = await PassoAsync(id, "preparacao.principios", null, user: UserConsultaSes);
        Assert.Equal((PePlanilhaService.MimeXlsx, $"PDTIC_SES_passo-1.3_{Iso(HojeData())}.xlsx"), (xlsx.TipoMime, xlsx.NomeArquivo));
        // A aba oculta Listas guarda os valores das listas (validação de dados), como na planilha da seção
        var titulo = Secao("principios_diretrizes").Titulo;
        Assert.Equal(new[] { titulo, "Leia-me", "Listas" }, Abas(xlsx.Conteudo));
        // As linhas da aba são as da planilha da seção
        var daSecao = await Planilhas.PdticSecaoAsync(id, "principios_diretrizes", "xlsx", await Orgao());
        Assert.Equal(Linhas(daSecao.Conteudo, Abas(daSecao.Conteudo)[0]), Linhas(xlsx.Conteudo, titulo));
        var leiaMe = Linhas(xlsx.Conteudo, "Leia-me");
        Assert.Contains(leiaMe, l => l.Count >= 2 && l[0] == "Passo" && l[1] == "1.3 · " + Passo("preparacao.principios").Titulo);
        Assert.Contains(leiaMe, l => l.Count >= 2 && l[0] == "Órgão" && l[1] == "SES · Secretaria de Estado de Saúde");
        Assert.DoesNotContain(leiaMe, l => l.Count >= 1 && l[0] == "Ciclo");
        // A ajuda de cada coluna também vai para a Leia-me
        Assert.Contains(leiaMe, l => l.Any(c => c == Campo("principios_diretrizes", "principio").Rotulo));
    }

    [Fact]
    public async Task VariasSecoes_UmaAbaPorSecao_EOCsvRecusado()
    {
        var id = (await AbrirSesAsync()).Id;
        await IncluirNoPdticAsync(id, "sgtic", new { forma = "subcomite", ato_tipo = "portaria", ato_numero = "12/2026", ato_data = "2026-01-10" });
        await IncluirNoPdticAsync(id, "sgtic_membros", new { nome = "=Maria da Silva", papel = "presidente" });
        await IncluirNoPdticAsync(id, "sgtic_membros", new { nome = "João Souza", papel = "membro" });

        // Desde a versão 10, o SGTIC e a equipe de elaboração estão no passo 1.1, depois da abrangência e das nomenclaturas
        var xlsx = await PassoAsync(id, "preparacao.abrangencia", "xlsx");
        var esperadas = PeXlsx.NomesUnicos(new[] { Secao("abrangencia").Titulo, Secao("nomes").Titulo, Secao("sgtic").Titulo,
            Secao("sgtic_membros").Titulo, Secao("equipe_elaboracao").Titulo, PeXlsx.NomeLeiaMe, PeXlsx.NomeListas }).Take(6);
        Assert.Equal(esperadas, Abas(xlsx.Conteudo).Take(6));
        var membros = Linhas(xlsx.Conteudo, Abas(xlsx.Conteudo)[3]);
        Assert.Equal(3, membros.Count);
        Assert.Contains(membros, l => l.Any(c => c.Contains("João Souza")));

        // Versão 11: sem o ZIP com um CSV por seção
        Assert.Equal(Codigo(ErrorCode.PePlanilhaInvalida), await ErroAsync(() => PassoAsync(id, "preparacao.abrangencia", "csv")));
    }

    [Fact]
    public async Task SecaoDesligadaNoNivelOuForaDaPlanilha_FicaDeFora()
    {
        var id = (await AbrirSesAsync()).Id;
        await IncluirNoPdticAsync(id, "equipe_elaboracao", new { nome = "Ana Souza" });
        string[] Titulos(params string[] chaves) => chaves.Select(c => Secao(c).Titulo).ToArray();

        // No Básico, o ato de designação da equipe está desligado: sobram as outras cinco seções do 1.1
        var basico = await PassoAsync(id, "preparacao.abrangencia", null);
        Assert.Equal(PePlanilhaService.MimeXlsx, basico.TipoMime);
        var abas = Abas(basico.Conteudo);
        Assert.Equal(Titulos("abrangencia", "nomes", "sgtic", "sgtic_membros", "equipe_elaboracao").Append(PeXlsx.NomeLeiaMe), abas.Take(6));
        var equipe = Linhas(basico.Conteudo, Secao("equipe_elaboracao").Titulo);
        Assert.Equal("Nome", equipe[0][0]);
        Assert.Contains(equipe, l => l.Contains("Ana Souza"));

        // No Avançado, as seis
        await DefinirNivelDoOrgaoAsync(OrgaoSes, "avancado");
        var avancado = Abas((await PassoAsync(id, "preparacao.abrangencia", "xlsx")).Conteudo);
        Assert.Equal(Titulos("abrangencia", "nomes", "sgtic", "sgtic_membros", "equipe_elaboracao", "equipe_designacao").Append(PeXlsx.NomeLeiaMe),
            avancado.Take(7));

        // Seção que o administrador deixou fora da planilha também fica de fora
        var designacao = Context.PeSecoes.Single(s => s.Chave == "equipe_designacao");
        designacao.NaPlanilha = false;
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
        Assert.Equal(new[] { Secao("sgtic").Titulo, Secao("sgtic_membros").Titulo, Secao("equipe_elaboracao").Titulo, PeXlsx.NomeLeiaMe },
            Abas((await PassoAsync(id, "preparacao.abrangencia", "xlsx")).Conteudo).Skip(2).Take(4));
    }

    [Fact]
    public async Task PassoPorCiclo_OCicloObrigatorio_EASecaoSoComOCiclo()
    {
        var id = await AcompanhadoAsync();
        var (a1, a2) = (IdDe(id, "A01"), IdDe(id, "A02"));
        var t1 = await CicloAsync(id, Trimestre1);
        var t2 = await CicloAsync(id, Trimestre2);
        await GravarAcoesAsync(t1.Id, Linha(a1, "em_andamento", 30), Linha(a2, "nao_iniciada", 0));
        await GravarAcoesAsync(t2.Id, Linha(a1, "concluida", 100));
        const string passo = "monitoramento.ciclo-monitoramento";

        Assert.Equal(Codigo(ErrorCode.PeCicloObrigatorio), await ErroAsync(() => PassoAsync(id, passo, "xlsx")));
        var avaliacao = await AbrirAvaliacaoAsync(id);
        Assert.Equal(Codigo(ErrorCode.PeCicloInvalido), await ErroAsync(() => PassoAsync(id, passo, "xlsx", avaliacao.Id)));
        Assert.Equal(Codigo(ErrorCode.PeCicloNaoEncontrado), await ErroAsync(() => PassoAsync(id, passo, "xlsx", 999999)));

        var xlsx = await PassoAsync(id, passo, "xlsx", t1.Id);
        Assert.Equal($"PDTIC_SES_passo-5.1_2026-T1_{Iso(HojeData())}.xlsx", xlsx.NomeArquivo);
        var abas = Abas(xlsx.Conteudo);
        Assert.Equal(new[] { Secao("monitoramento_acoes").Titulo, Secao("medicoes_indicadores").Titulo, Secao("riscos_ocorridos").Titulo, PeXlsx.NomeLeiaMe },
            abas.Take(4));
        // Só o 1º trimestre: as duas linhas dele, com a coluna do ciclo na frente
        var acoes = Linhas(xlsx.Conteudo, abas[0]);
        Assert.Equal(3, acoes.Count);
        Assert.Equal("Ciclo", acoes[0][0]);
        Assert.All(acoes.Skip(1), l => Assert.Equal(Trimestre1, l[0]));
        Assert.Contains(Linhas(xlsx.Conteudo, PeXlsx.NomeLeiaMe), l => l.Count >= 2 && l[0] == "Ciclo" && l[1] == "2026 · 1º trimestre (01/01/2026 a 31/03/2026)");

        // O 2º trimestre: a linha dele
        var doT2 = await PassoAsync(id, passo, null, t2.Id);
        Assert.Equal(($"PDTIC_SES_passo-5.1_2026-T2_{Iso(HojeData())}.xlsx", PePlanilhaService.MimeXlsx), (doT2.NomeArquivo, doT2.TipoMime));
        var linhas = Linhas(doT2.Conteudo, Secao("monitoramento_acoes").Titulo);
        Assert.Equal(2, linhas.Count);
        Assert.Equal(Trimestre2, linhas[1][0]);

        // Passo sem seção por ciclo: o cicloId é ignorado (e o nome fica sem o ciclo)
        var semCiclo = await PassoAsync(id, "preparacao.principios", "xlsx", t1.Id);
        Assert.Equal($"PDTIC_SES_passo-1.3_{Iso(HojeData())}.xlsx", semCiclo.NomeArquivo);
    }

    [Fact]
    public async Task PassoSemSecao404_ForaDaTrilha404_EFormatoErrado400()
    {
        var id = (await AbrirSesAsync()).Id;

        var ex = await Assert.ThrowsAsync<ApiException>(() => PassoAsync(id, "planejamento.documento", "xlsx"));
        Assert.Equal(Codigo(ErrorCode.PePassoSemPlanilha), ex.Error.Code);
        // Versão 11: a prévia do documento é o 3.6 no Básico
        Assert.StartsWith("O passo 3.6 não tem dados para a planilha", ex.Error.Message);
        Assert.Equal(Codigo(ErrorCode.PePassoSemPlanilha), await ErroAsync(() => PassoAsync(id, "planejamento.deliberacao-cgtic", "xlsx")));
        // A aprovação do SGTIC fica no passo do envio: ele tem planilha
        Assert.Equal(PePlanilhaService.MimeXlsx, (await PassoAsync(id, "planejamento.aprovacao-sgtic", "xlsx")).TipoMime);
        // A SWOT não está no Básico; passo que não existe
        Assert.Equal(Codigo(ErrorCode.PePassoIndisponivel), await ErroAsync(() => PassoAsync(id, "diagnostico.swot", "xlsx")));
        Assert.Equal(Codigo(ErrorCode.PePassoIndisponivel), await ErroAsync(() => PassoAsync(id, "nao.existe", "xlsx")));
        Assert.Equal(Codigo(ErrorCode.PePlanilhaInvalida), await ErroAsync(() => PassoAsync(id, "preparacao.abrangencia", "pdf")));
        Assert.Equal(Codigo(ErrorCode.PePlanilhaInvalida), await ErroAsync(() => PassoAsync(id, "preparacao.abrangencia", "csv")));
    }

    [Fact]
    public async Task QuemLeOPdtic_BaixaAPlanilhaDoPasso()
    {
        var id = (await AbrirSesAsync()).Id;

        foreach (var user in new[] { UserOrgaoSes, UserConsultaSes, UserPeSgdi, UserPeCgtic, UserPeAdmin, UserAdminGeral })
            Assert.Equal(PePlanilhaService.MimeXlsx, (await PassoAsync(id, "preparacao.principios", "xlsx", user: user)).TipoMime);
        foreach (var user in new[] { UserOrgaoSeec, UserSemPapel })
            Assert.Equal(Codigo(ErrorCode.PeSemPermissao), await ErroAsync(() => PassoAsync(id, "preparacao.abrangencia", "xlsx", user: user)));
        Assert.Equal(Codigo(ErrorCode.PePdticNaoEncontrado), await ErroAsync(() => PassoAsync(999999, "preparacao.abrangencia", "xlsx")));
    }

    [Fact]
    public async Task Rota_ArquivoComONome_EErroComCorpo()
    {
        var id = (await AbrirSesAsync()).Id;
        await IncluirNoPdticAsync(id, "sgtic", new { forma = "subcomite", ato_tipo = "portaria", ato_numero = "12/2026", ato_data = "2026-01-10" });
        var controlador = ControladorPdtic(UserConsultaSes);

        var arquivo = Assert.IsType<FileContentResult>(await controlador.PlanilhaDoPasso(id, "preparacao.abrangencia", null, null));
        Assert.Equal((PePlanilhaService.MimeXlsx, $"PDTIC_SES_passo-1.1_{Iso(HojeData())}.xlsx"), (arquivo.ContentType, arquivo.FileDownloadName));

        var (status, corpo) = Resultado(await controlador.PlanilhaDoPasso(id, "planejamento.documento", null, null));
        Assert.Equal((StatusCodes.Status404NotFound, Codigo(ErrorCode.PePassoSemPlanilha)), (status, CodigoDe(corpo)));
        (status, corpo) = Resultado(await controlador.PlanilhaDoPasso(id, "preparacao.abrangencia", "csv", null));
        Assert.Equal((StatusCodes.Status400BadRequest, Codigo(ErrorCode.PePlanilhaInvalida)), (status, CodigoDe(corpo)));
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSeec).PlanilhaDoPasso(id, "preparacao.abrangencia", null, null));
        Assert.Equal((StatusCodes.Status403Forbidden, Codigo(ErrorCode.PeSemPermissao)), (status, CodigoDe(corpo)));
    }
}
