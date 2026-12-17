using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using api.Planejamento;
using app.Models;
using Controllers.Planejamento;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Models.Planejamento;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using service;
using service.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// Segunda rodada das considerações da SBGP (modelo inicial na versão 11, 2026-12-17): a priorização das
/// necessidades no passo 3.2 (as notas GUT, a prioridade simples e o "Priorizada?" se preenchem lá, no
/// mesmo registro), as figuras dos fluxos (a imagem do órgão no lugar do desenho do sistema, com a
/// conferência do SVG), a planilha do passo só em xlsx, os riscos do PDTIC registrado fora do sistema e
/// a conferência do passoEdicao no carregador.
/// </summary>
public class PeRodada2Test : PePaineisTestBase
{
    private readonly PeFluxoService _fluxos;

    public PeRodada2Test()
    {
        _fluxos = new PeFluxoService(Context, Registros, Permissoes);
    }

    private void Livre() => DefinirModoNiveis(PeDominios.ModoNiveis.Livre);

    private static byte[] PdfDeUmaPagina()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(c => c.Page(p => p.Content().Text("PDTIC aprovado fora do sistema."))).GeneratePdf();
    }

    private static readonly string[] CamposGut = { "gravidade", "urgencia", "tendencia", "priorizada" };

    private static readonly object RiscoDoIntermediario = new
    {
        descricao = "Faltar dinheiro para a segunda fase", probabilidade = "media", impacto = "alto", estrategia = "mitigar",
        acao_preventiva = "Buscar emenda", resposta = "Adiar a segunda fase", responsavel = "Ana"
    };

    /// <summary>A SES no Intermediário, com o PDTIC aberto e uma área demandante.</summary>
    private async Task<(long Pdtic, long Area)> IntermediarioAsync()
    {
        await DefinirNivelDoOrgaoAsync(OrgaoSes, "intermediario");
        var pdtic = await AbrirSesAsync();
        return (pdtic.Id, await AreaDemandanteAsync(pdtic.Id));
    }

    /// <summary>Uma necessidade cadastrada no 2.6, sem nada da priorização.</summary>
    private async Task<PeRegistroResponse> NecessidadeAsync(long pdticId, long area, string descricao) =>
        await IncluirNoPdticAsync(pdticId, "necessidades", new { descricao, tipo = "servico", origem = "swot" },
            new { area_demandante = new[] { area } });

    private async Task<PePriorizacaoItemResponse> PriorizarAsync(long pdticId, long registroId, object dados, User? user = null) =>
        await Pdtics.PriorizarAsync(pdticId, registroId, Salvar(dados), await ContextoDe(user ?? UserOrgaoSes));

    private static JsonObject DadosDe(PeRegistro registro) => JsonNode.Parse(registro.Dados)!.AsObject();

    // ── Priorização no passo 3.2 ──────────────────────────────────────────────

    [Fact]
    public async Task Trilha_OsCamposDaPriorizacaoTemOPassoDeEdicao_EO32TemAVistaDasNecessidades()
    {
        await DefinirNivelDoOrgaoAsync(OrgaoSes, "intermediario");
        var trilha = await TrilhaAsync(OrgaoSes);

        var cadastro = NaTrilha(trilha, "diagnostico.necessidades-tic")!;
        var necessidades = cadastro.Secoes.Single(s => s.Chave == "necessidades");
        Assert.All(CamposGut, c => Assert.Equal("planejamento.priorizacao", necessidades.Campos.Single(x => x.Chave == c).PassoEdicao));
        Assert.Null(necessidades.Campos.Single(c => c.Chave == "descricao").PassoEdicao);
        Assert.Null(necessidades.Campos.Single(c => c.Chave == "area_demandante").PassoEdicao);

        var priorizacao = NaTrilha(trilha, "planejamento.priorizacao")!;
        Assert.Equal("3.2", priorizacao.Numero);
        var vista = Assert.Single(priorizacao.Vistas);
        Assert.Equal(("necessidades", "diagnostico.necessidades-tic", cadastro.Numero), (vista.SecaoChave, vista.PassoChave, vista.PassoNumero));
        Assert.All(CamposGut, c => Assert.Contains(c, vista.Campos));
        Assert.DoesNotContain("descricao", vista.Campos);
        Assert.DoesNotContain("prioridade_simples", vista.Campos);

        // O carregador grava a lista dos campos com o passo de edição na configuração do módulo
        var configuracao = Context.PeConfiguracoes.AsNoTracking().Single(c => c.Chave == "campos_passo_edicao").Valor;
        Assert.Contains("{\"Secao\":\"necessidades\",\"Campo\":\"gravidade\"", configuracao);
    }

    [Fact]
    public async Task ListaDosRegistros_TrazOPassoDeEdicaoDosCamposDaPriorizacao()
    {
        var (pdtic, _) = await IntermediarioAsync();

        var lista = await Registros.ListarAsync(PeDono.DoPdtic(pdtic), "necessidades", await ContextoDe(UserOrgaoSes));

        Assert.All(CamposGut, c => Assert.Equal("planejamento.priorizacao", lista.Secao.Campos.Single(x => x.Chave == c).PassoEdicao));
        Assert.Null(lista.Secao.Campos.Single(c => c.Chave == "descricao").PassoEdicao);
    }

    [Fact]
    public async Task Cadastro_SemAsNotasGut_FechaO26_EO32PedeAsNotas()
    {
        var (pdtic, area) = await IntermediarioAsync();
        await IncluirNoPdticAsync(pdtic, "necessidades_informacao", new { descricao = "Ocupação dos leitos", areas = "Regulação" });
        await IncluirNoPdticAsync(pdtic, "riscos", RiscoDoIntermediario);

        // O cadastro não pede as notas: o passo das necessidades fica feito
        var n1 = await NecessidadeAsync(pdtic, area, "Novo sistema de regulação.");
        Assert.DoesNotContain("gravidade", n1.Dados.Keys);
        Assert.Equal(PeDominios.SituacaoPasso.Feito, (await PassoAsync(pdtic, "diagnostico.necessidades-tic")).Situacao);

        // O 3.2 fica pendente, com o código da necessidade e o que falta
        Assert.Equal(PeDominios.SituacaoPasso.Pendente, (await PassoAsync(pdtic, "planejamento.priorizacao")).Situacao);
        var envio = await Aprovacao.EnvioAsync(pdtic, await Orgao());
        var falta = envio.Pendencias.Single(p => p.PassoId == Passo("planejamento.priorizacao").Id).Motivo;
        Assert.StartsWith($"{n1.Codigo}: preencha", falta);
        Assert.Contains("\"Gravidade\"", falta);
        Assert.Null(envio.Pendencias.SingleOrDefault(p => p.PassoId == Passo("diagnostico.necessidades-tic").Id));
    }

    [Fact]
    public async Task Priorizar_GravaSoAsNotas_NaOrdemDaPrioridade_EOCadastroMantemAsNotas()
    {
        var (pdtic, area) = await IntermediarioAsync();
        var n1 = await NecessidadeAsync(pdtic, area, "Novo sistema de regulação.");
        var n2 = await NecessidadeAsync(pdtic, area, "Monitores novos.");

        // Antes das notas: na ordem do cadastro, cada uma com o que falta
        var antes = await Pdtics.PriorizacaoAsync(pdtic, await ContextoDe(UserConsultaSes));
        Assert.Equal(("3.2", "necessidades", false), (antes.PassoNumero, antes.SecaoChave, antes.PodeEditar));
        Assert.Equal(new[] { n1.Id, n2.Id }, antes.Itens.Select(i => i.RegistroId));
        Assert.Equal("Novo sistema de regulação.", antes.Itens[0].Descricao);
        Assert.Equal(new[] { "gravidade", "urgencia", "tendencia", "priorizada" }, antes.Itens[0].Faltam);
        Assert.DoesNotContain(antes.Campos, c => c.Chave == "descricao");

        var item = await PriorizarAsync(pdtic, n1.Id, new { gravidade = 3, urgencia = 3, tendencia = 3, priorizada = true });
        Assert.Empty(item.Faltam);
        Assert.Equal(27, item.Dados["prioridade"].GetDecimal());
        await PriorizarAsync(pdtic, n2.Id, new { gravidade = 5, urgencia = 5, tendencia = 5, priorizada = false });

        // Da maior prioridade calculada para a menor
        var depois = await Pdtics.PriorizacaoAsync(pdtic, await Orgao());
        Assert.True(depois.PodeEditar);
        Assert.Equal(new[] { n2.Id, n1.Id }, depois.Itens.Select(i => i.RegistroId));
        Assert.All(depois.Itens, i => Assert.Empty(i.Faltam));
        Assert.Equal(PeDominios.SituacaoPasso.Feito, (await PassoAsync(pdtic, "planejamento.priorizacao")).Situacao);

        // O resto do registro não mudou na priorização
        var gravado = DadosDe(RegistroNoBanco(n1.Id));
        Assert.Equal("Novo sistema de regulação.", gravado["descricao"]!.GetValue<string>());
        Assert.Equal(3, gravado["gravidade"]!.GetValue<int>());

        // O cadastro (PUT genérico) sem as notas não as apaga nem as pede
        await Registros.AtualizarAsync(PeDono.DoPdtic(pdtic), "necessidades", n1.Id,
            Salvar(new { descricao = "Novo sistema de regulação em nuvem.", tipo = "servico", origem = "swot" }, new { area_demandante = new[] { area } }),
            await Orgao());
        gravado = DadosDe(RegistroNoBanco(n1.Id));
        Assert.Equal("Novo sistema de regulação em nuvem.", gravado["descricao"]!.GetValue<string>());
        Assert.Equal((3, 3, 3, true), (gravado["gravidade"]!.GetValue<int>(), gravado["urgencia"]!.GetValue<int>(),
            gravado["tendencia"]!.GetValue<int>(), gravado["priorizada"]!.GetValue<bool>()));
    }

    [Fact]
    public async Task Priorizar_RecusaOsCamposDoCadastro_EQuemNaoEditaOPdtic()
    {
        var (pdtic, area) = await IntermediarioAsync();
        var n1 = await NecessidadeAsync(pdtic, area, "Novo sistema de regulação.");

        var recusa = await Assert.ThrowsAsync<PeValidacaoException>(() =>
            PriorizarAsync(pdtic, n1.Id, new { descricao = "Outra", gravidade = 4 }));
        Assert.Equal(new[] { "descricao" }, recusa.Campos.Keys);
        Assert.Equal("Este campo não é preenchido na priorização.", recusa.Campos["descricao"]);
        Assert.DoesNotContain("gravidade", RegistroNoBanco(n1.Id).Dados);

        // Nota fora da escala: a validação do motor de registros
        Assert.Contains("gravidade", (await CamposComErroAsync(() => PriorizarAsync(pdtic, n1.Id, new { gravidade = 9 }))).Keys);

        Assert.Equal(Codigo(ErrorCode.PeSemPermissao), await ErroAsync(() => PriorizarAsync(pdtic, n1.Id, new { gravidade = 4 }, UserConsultaSes)));
        Assert.Equal(Codigo(ErrorCode.PeSemPermissao), await ErroAsync(() => PriorizarAsync(pdtic, n1.Id, new { gravidade = 4 }, UserOrgaoSeec)));
        Assert.Equal(Codigo(ErrorCode.PeDadosInvalidos), await ErroAsync(async () =>
            await Pdtics.PriorizarAsync(pdtic, n1.Id, new PeRegistroSalvarDTO(), await Orgao())));
    }

    [Fact]
    public async Task Basico_APrioridadeSimplesNo32()
    {
        var pdtic = await AbrirSesAsync();
        var n1 = await IncluirNoPdticAsync(pdtic.Id, "necessidades", new { descricao = "Trocar a rede", tipo = "infraestrutura" });

        var priorizacao = await Pdtics.PriorizacaoAsync(pdtic.Id, await Orgao());
        Assert.Equal(new[] { "prioridade_simples" }, priorizacao.Campos.Select(c => c.Chave));
        Assert.Equal(new[] { "prioridade_simples" }, Assert.Single(priorizacao.Itens).Faltam);

        await PriorizarAsync(pdtic.Id, n1.Id, new { prioridade_simples = "alta" });
        Assert.Equal("Alta", Assert.Single((await Pdtics.PriorizacaoAsync(pdtic.Id, await Orgao())).Itens).Rotulos["prioridade_simples"]);
        Assert.Equal(PeDominios.SituacaoPasso.Feito, (await PassoAsync(pdtic.Id, "planejamento.priorizacao")).Situacao);
    }

    [Fact]
    public async Task NaoSeAplica_NumaNotaGut_DevolveOPassoDaPriorizacao()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();

        // No passo a passo livre (o Básico como base), as notas GUT são opcionais e aceitam o "não se aplica"
        var passo = await Pdtics.MarcarItemNaoSeAplicaAsync(pdtic.Id, "necessidades", "gravidade", await Orgao());
        Assert.Equal("planejamento.priorizacao", passo.Chave);
        Assert.Equal(1, Context.PePdticNaoSeAplica.AsNoTracking().Count(n => n.PdticId == pdtic.Id));
    }

    // ── Figuras dos fluxos ────────────────────────────────────────────────────

    private const string SvgSimples =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"400\" height=\"200\" viewBox=\"0 0 400 200\">"
        + "<rect x=\"10\" y=\"10\" width=\"380\" height=\"180\" fill=\"#eef\"/><text x=\"20\" y=\"100\">Preparação</text></svg>";

    private static PeArquivoUpload Texto(string conteudo, string nome) => Upload(Encoding.UTF8.GetBytes(conteudo), nome);

    private async Task<PeFluxoResumoResponse> EnviarAsync(long pdticId, PeArquivoUpload upload, string chave = "preparacao", User? user = null) =>
        await _fluxos.EnviarImagemAsync(pdticId, chave, upload, await ContextoDe(user ?? UserOrgaoSes));

    private static List<PeDocFluxoResponse> FluxosDe(PeDocumentoResponse documento, string capitulo) =>
        Cap(documento, capitulo).Blocos.Where(b => b.Tipo == PeDominios.TipoBloco.Fluxo).Select(b => b.Fluxo!).ToList();

    [Fact]
    public async Task Imagem_PngJpegESvg_Aceitas_BaixaEApaga()
    {
        var pdtic = (await AbrirSesAsync()).Id;

        var png = await EnviarAsync(pdtic, Upload(PngDeVerdade(), "preparacao.png"));
        Assert.True(png.Personalizado);
        Assert.Equal(("image/png", "preparacao.png", 120d, 60d), (png.Imagem!.TipoMime, png.Imagem.Nome, png.Imagem.Largura, png.Imagem.Altura));
        var jpeg = await EnviarAsync(pdtic, Upload(JpegDeVerdade(), "diagnostico.jpg"), "diagnostico");
        Assert.Equal("image/jpeg", jpeg.Imagem!.TipoMime);
        var svg = await EnviarAsync(pdtic, Texto(SvgSimples, "planejamento.svg"), "planejamento");
        Assert.Equal(("image/svg+xml", 400d, 200d), (svg.Imagem!.TipoMime, svg.Imagem.Largura, svg.Imagem.Altura));

        // Quem lê o PDTIC baixa; trocar a imagem vale a última
        Assert.Equal(PngDeVerdade(), (await _fluxos.ImagemAsync(pdtic, "preparacao", await ContextoDe(UserConsultaSes))).Conteudo);
        await EnviarAsync(pdtic, Upload(PngDeVerdade(200, 100), "outra.png"));
        Assert.Equal(PngDeVerdade(200, 100), (await _fluxos.ImagemAsync(pdtic, "preparacao", await Orgao())).Conteudo);

        // Apagar volta à figura do sistema
        var apagado = await _fluxos.ApagarImagemAsync(pdtic, "preparacao", await Orgao());
        Assert.False(apagado.Personalizado);
        Assert.Null(apagado.Imagem);
        Assert.Equal(Codigo(ErrorCode.PeArquivoNaoEncontrado), await ErroAsync(async () => await _fluxos.ImagemAsync(pdtic, "preparacao", await Orgao())));
        Assert.Equal(Codigo(ErrorCode.PeSemPermissao), await ErroAsync(async () =>
            await _fluxos.ImagemAsync(pdtic, "diagnostico", await ContextoDe(UserOrgaoSeec))));
    }

    public static IEnumerable<object[]> SvgsRecusados() => new[]
    {
        new object[] { "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>", "<script>" },
        new object[] { "<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"><rect width=\"1\" height=\"1\"/></svg>", "evento" },
        new object[] { "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\"><image xlink:href=\"https://exemplo.com/a.png\"/></svg>", "endereço externo" },
        new object[] { "<svg xmlns=\"http://www.w3.org/2000/svg\"><foreignObject><div>x</div></foreignObject></svg>", "<foreignObject>" },
        new object[] { "<!DOCTYPE svg [<!ENTITY x \"y\">]><svg xmlns=\"http://www.w3.org/2000/svg\"/>", "DTD" },
        new object[] { "<html><body>não é svg</body></html>", "não é um SVG" }
    };

    [Theory]
    [MemberData(nameof(SvgsRecusados))]
    public async Task Svg_ComCodigoOuEnderecoExterno_Recusado(string svg, string trecho)
    {
        var pdtic = (await AbrirSesAsync()).Id;

        var recusa = await Assert.ThrowsAsync<ApiException>(() => EnviarAsync(pdtic, Texto(svg, "fluxo.svg")));
        Assert.Equal(Codigo(ErrorCode.PeArquivoInvalido), recusa.Error.Code);
        Assert.Contains(trecho, recusa.Error.Message);
        Assert.Empty(Context.PeRegistros.AsNoTracking().Where(r => r.PdticId == pdtic && r.Secao!.Chave == PeDominios.FluxosDoOrgao.Secao));
    }

    [Fact]
    public async Task Imagem_ExtensaoTamanhoEConteudoErrados_Recusados()
    {
        var pdtic = (await AbrirSesAsync()).Id;
        async Task<string> Recusa(PeArquivoUpload upload)
        {
            var ex = await Assert.ThrowsAsync<ApiException>(() => EnviarAsync(pdtic, upload));
            Assert.Equal(Codigo(ErrorCode.PeArquivoInvalido), ex.Error.Code);
            return ex.Error.Message;
        }

        Assert.StartsWith("Tipo de imagem não aceito (.gif)", await Recusa(Upload(PngDeVerdade(), "fluxo.gif")));
        Assert.StartsWith("Tipo de imagem não aceito (sem extensão)", await Recusa(Upload(PngDeVerdade(), "fluxo")));
        Assert.Equal("A imagem passa de 5 MB.", await Recusa(Upload(new byte[PeFluxoService.TamanhoMaximoImagemBytes + 1], "grande.png")));
        Assert.StartsWith("O conteúdo não é PNG", await Recusa(Upload(JpegDeVerdade(), "fluxo.png")));
        Assert.StartsWith("O conteúdo não é JPEG", await Recusa(Upload(Encoding.UTF8.GetBytes(SvgSimples), "fluxo.jpg")));
    }

    [Fact]
    public async Task Imagem_SoAEquipe_ENoPdticEmAprovacaoNaoMuda()
    {
        var pdtic = await ProntoParaEnviarAsync();
        foreach (var user in new[] { UserConsultaSes, UserPeSgdi, UserOrgaoSeec })
            Assert.Equal(Codigo(ErrorCode.PeSemPermissao), await ErroAsync(() => EnviarAsync(pdtic.Id, Upload(PngDeVerdade()), user: user)));
        await EnviarAsync(pdtic.Id, Upload(PngDeVerdade()));

        await EnviarAsync(pdtic.Id);
        Assert.Equal(Codigo(ErrorCode.PePdticFechado), await ErroAsync(() => EnviarAsync(pdtic.Id, Upload(PngDeVerdade()))));
        Assert.Equal(Codigo(ErrorCode.PePdticFechado), await ErroAsync(async () => await _fluxos.ApagarImagemAsync(pdtic.Id, "preparacao", await Orgao())));
        // A imagem continua para quem lê
        Assert.Equal(PngDeVerdade(), (await _fluxos.ImagemAsync(pdtic.Id, "preparacao", await ContextoDe(UserPeSgdi))).Conteudo);
    }

    [Fact]
    public async Task SecaoInterna_NaoSeGravaPelasRotasDosRegistros()
    {
        var pdtic = (await AbrirSesAsync()).Id;

        var ex = await Assert.ThrowsAsync<ApiException>(() => IncluirNoPdticAsync(pdtic, PeDominios.FluxosDoOrgao.Secao, new { fluxo = "preparacao" }));
        Assert.Equal(Codigo(ErrorCode.PePdticFechado), ex.Error.Code);
        Assert.Contains("PUT pdtic/{id}/fluxos/{chave}/imagem", ex.Error.Message);
    }

    [Fact]
    public async Task Documento_AImagemNoLugarDoDesenho_EOPdfSaiComPngESvg()
    {
        var pdtic = await PdticCompletoAsync();
        await EnviarAsync(pdtic.Id, Upload(PngDeVerdade(600, 200), "preparacao.png"));
        await EnviarAsync(pdtic.Id, Texto(SvgSimples, "diagnostico.svg"), "diagnostico");

        var fluxos = FluxosDe(await DocumentoAsync(pdtic.Id), "metodologia");
        var preparacao = fluxos.Single(f => f.Chave == "preparacao");
        Assert.True(preparacao.Personalizado);
        Assert.Null(preparacao.Svg);
        Assert.Equal("image/png", preparacao.Imagem!.TipoMime);
        Assert.Equal("image/svg+xml", fluxos.Single(f => f.Chave == "diagnostico").Imagem!.TipoMime);
        // Os outros seguem com o desenho do sistema
        Assert.StartsWith("<svg", fluxos.Single(f => f.Chave == "planejamento").Svg);
        // O conteúdo não vai no JSON da prévia
        Assert.DoesNotContain("ImagemConteudo", JsonSerializer.Serialize(preparacao));

        var ctx = await Orgao();
        var versao = await Documentos.GerarPdfAsync(pdtic.Id, ctx);
        var pdf = (await Documentos.ArquivoDaVersaoAsync(pdtic.Id, versao.Numero, ctx)).Conteudo;
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        Assert.Equal(versao.Paginas, PeDocumentoPdf.ContarPaginas(pdf));
    }

    [Fact]
    public async Task Svg_DoFluxo_IgnoraACopiaAntigaDoOrgao()
    {
        var pdtic = (await AbrirSesAsync()).Id;
        var antes = await _fluxos.SvgAsync(pdtic, "preparacao", await Orgao());

        // Uma cópia da versão 10 (pe_fluxo), com o nome de uma tarefa trocado: não vale mais
        var modelo = Context.PeFluxosModelo.AsNoTracking().Single(m => m.Chave == "preparacao");
        Context.PeFluxos.Add(new PeFluxo
        {
            PdticId = pdtic, ModeloId = modelo.Id, Nome = "Preparação do órgão",
            Definicao = modelo.Definicao.Replace("Definir a abrangência", "Tarefa trocada pelo órgão"),
            ModeloHash = "antigo", CriadoEm = DateTime.UtcNow, CriadoPor = UserOrgaoSes.Email
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var depois = await _fluxos.SvgAsync(pdtic, "preparacao", await Orgao());
        Assert.Equal(antes, depois);
        Assert.DoesNotContain("Tarefa trocada pelo órgão", depois);
        Assert.False(Assert.Single(await _fluxos.DoPdticAsync(pdtic, await Orgao()), f => f.Chave == "preparacao").Personalizado);
    }

    [Fact]
    public async Task Controller_EnviaComArquivo_EABaixaComNosniff()
    {
        var pdtic = (await AbrirSesAsync()).Id;
        PeFluxosController Controlador(User user) => new(_fluxos, Permissoes)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = Principal(user) } }
        };

        var bytes = PngDeVerdade();
        var arquivo = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "arquivo", "preparacao.png");
        var (status, valor) = Resultado(await Controlador(UserOrgaoSes).EnviarImagem(pdtic, "preparacao", arquivo));
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.True(Assert.IsType<PeFluxoResumoResponse>(valor).Personalizado);

        (status, valor) = Resultado(await Controlador(UserOrgaoSes).EnviarImagem(pdtic, "preparacao", null));
        Assert.Equal((StatusCodes.Status400BadRequest, Codigo(ErrorCode.PeArquivoInvalido)), (status, CodigoDe(valor)));

        var leitor = Controlador(UserConsultaSes);
        var baixado = Assert.IsType<FileContentResult>(await leitor.Imagem(pdtic, "preparacao"));
        Assert.Equal(("image/png", "preparacao.png"), (baixado.ContentType, baixado.FileDownloadName));
        Assert.Equal(bytes, baixado.FileContents);
        Assert.Equal("nosniff", leitor.Response.Headers["X-Content-Type-Options"].ToString());
        Assert.Contains("default-src 'none'", leitor.Response.Headers["Content-Security-Policy"].ToString());
    }

    // ── Planilha do passo, PDTIC externo e carregador ─────────────────────────

    [Fact]
    public async Task PlanilhaDoPasso_CsvRecusado_XlsxOPadrao()
    {
        var pdtic = (await AbrirSesAsync()).Id;
        var ctx = await Orgao();

        var csv = await Assert.ThrowsAsync<ApiException>(() => Planilhas.PdticPassoAsync(pdtic, "preparacao.abrangencia", "csv", null, ctx));
        Assert.Equal((Codigo(ErrorCode.PePlanilhaInvalida), "A planilha do passo só sai em xlsx, com uma aba por seção."),
            (csv.Error.Code, csv.Error.Message));
        var padrao = await Planilhas.PdticPassoAsync(pdtic, "preparacao.abrangencia", null, null, ctx);
        Assert.Equal(PePlanilhaService.MimeXlsx, padrao.TipoMime);
        Assert.EndsWith(".xlsx", padrao.NomeArquivo);
        // A planilha da seção continua em CSV
        Assert.Equal(PePlanilhaService.MimeCsv, (await Planilhas.PdticSecaoAsync(pdtic, "abrangencia", "csv", ctx)).TipoMime);
    }

    [Fact]
    public async Task PdticExterno_OsRiscosSeGravamDepoisDaPublicacao_AsNecessidadesNao()
    {
        // Os riscos são do Intermediário e do Avançado (no Básico, desligados como o passo próprio era)
        await DefinirNivelDoOrgaoAsync(OrgaoSes, "intermediario");
        var arquivo = await EnviarArquivoAsync(UserOrgaoSes, "pdtic.pdf", PdfDeUmaPagina());
        var pdtic = await Aprovacao.RegistrarExternoAsync(new PeRegistroExternoDTO
        {
            Versao = "1.0",
            VigenciaInicio = "2026-01-01",
            VigenciaFim = "2029-12-31",
            ArquivoId = arquivo.Id,
            AprovacaoInstancia = "cgtic",
            AprovacaoData = "2026-01-05",
            AprovacaoAtoTipo = "Resolução",
            AprovacaoAtoNumero = "1/2026",
            PublicacaoData = "2026-01-10",
            PublicacaoEndereco = "https://www.saude.df.gov.br/pdtic"
        }, await Orgao());

        // Os riscos estão no 2.6 desde a versão 11, mas a equipe os preenche para acompanhar, como antes no passo próprio
        var risco = await IncluirNoPdticAsync(pdtic.Id, "riscos", RiscoDoIntermediario);
        Assert.Equal("R01", risco.Codigo);
        // Os projetos (do 4.1 antigo) também, pela regra do acompanhamento
        Assert.Equal("P01", (await IncluirNoPdticAsync(pdtic.Id, "projetos", Projeto("Implantação"))).Codigo);
        // As necessidades, do mesmo passo, continuam fora (o PDTIC foi feito fora do sistema)
        Assert.Equal(Codigo(ErrorCode.PePdticFechado), await ErroAsync(() =>
            IncluirNoPdticAsync(pdtic.Id, "necessidades", new { descricao = "Trocar a rede", tipo = "infraestrutura", prioridade_simples = "alta" })));
    }

    private static object Projeto(string nome) => new { nome, inicio = "2026-03-01", conclusao = "2027-06-30" };

    [Fact]
    public async Task Projetos_NoEnvioNaoMudam_DepoisDaPublicacaoSeGravamComoNo41()
    {
        var pdtic = await ProntoParaEnviarAsync();
        var antes = await IncluirNoPdticAsync(pdtic.Id, "projetos", Projeto("Implantação"));
        await EnviarAsync(pdtic.Id);

        // Em aprovação nada muda (nem os projetos)
        Assert.Equal(Codigo(ErrorCode.PePdticFechado), await ErroAsync(() => IncluirNoPdticAsync(pdtic.Id, "projetos", Projeto("Backup"))));

        await AprovarHojeAsync(pdtic.Id);
        await PublicarAsync(pdtic.Id);

        // Publicado: os projetos se gravam (o acompanhamento acrescenta projetos e pesos, como no 4.1 de antes)
        var novo = await IncluirNoPdticAsync(pdtic.Id, "projetos", Projeto("Backup"));
        Assert.Equal("P02", novo.Codigo);
        await Registros.AtualizarAsync(PeDono.DoPdtic(pdtic.Id), "projetos", antes.Id,
            Salvar(new { nome = "Implantação", inicio = "2026-03-01", conclusao = "2027-06-30", peso_da_acao_na_meta = 50 }), await ContextoDe(UserOrgaoSes));
        var lista = await Registros.ListarAsync(PeDono.DoPdtic(pdtic.Id), "projetos", await ContextoDe(UserOrgaoSes));
        Assert.True(lista.PodeEditar);
        Assert.Equal(2, lista.Registros.Count);

        // As outras seções do 2.6 continuam fechadas
        Assert.Equal(Codigo(ErrorCode.PePdticFechado), await ErroAsync(() =>
            IncluirNoPdticAsync(pdtic.Id, "necessidades", new { descricao = "Trocar a rede", tipo = "infraestrutura" })));
    }

    [Theory]
    [InlineData("planejamento.documento", "gravidade")]
    [InlineData("diagnostico.necessidades-tic", "gravidade")]
    [InlineData("nao.existe", "gravidade")]
    [InlineData("planejamento.priorizacao", "descricao")]
    public void Carregador_PassoDeEdicao_SoOutroPassoDeDados_ESemOPrincipal(string passoEdicao, string campo)
    {
        var seed = PeCarregadorModelo.LerSeed();
        var secao = seed.Etapas.SelectMany(e => e.Passos).SelectMany(p => p.Secoes).Single(s => s.Chave == "necessidades");
        secao.Campos.Single(c => c.Chave == campo).PassoEdicao = passoEdicao;

        var ex = Assert.Throws<InvalidOperationException>(() => PeCarregadorModelo.ValidarSeed(seed));
        Assert.Contains($"passoEdicao do campo \"necessidades.{campo}\"", ex.Message);
    }
}
