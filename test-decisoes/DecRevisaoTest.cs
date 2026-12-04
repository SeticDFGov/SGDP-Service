using System.Reflection;
using System.Text;
using System.Text.Json;
using api.Decisoes;
using Controllers.Decisoes;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Models.Decisoes;
using Npgsql;
using service;
using service.Decisoes;

namespace test.decisoes;

/// <summary>
/// Correções da revisão do back-end (2026-12-03): ajuste do processo só ao publicar, PDF por
/// stream com ETag e limite de concorrência, envio lendo um arquivo por vez e só com vaga,
/// tetos da extração, barreira normalizada e no nome do arquivo, desfecho desativado na
/// página pública, importado sem tipo e data, erros de banco e de modelo com corpo.
/// </summary>
public class DecRevisaoTest : DecTestBase
{
    // ── 1. Ajuste do processo só ao publicar ou em documento publicado ──

    [Fact]
    public async Task AjusteDoProcesso_NoRascunho_EhIgnorado_AoPublicar_Vale()
    {
        var processo = await ProcessoAsync();
        var id = Semear(DecDominios.Situacao.AguardandoConferencia);
        var form = FormCompleto(processo);
        form.Processo = new DecAjusteProcesso { Situacao = "Suspenso.", TemaIds = new List<long> { TemaPrecos } };

        await Documentos().SalvarAsync(id, form, Email, publicar: false);
        Context.ChangeTracker.Clear();
        var rascunho = await Processos().ObterAsync(processo);
        Assert.Null(rascunho.Processo.Situacao);
        Assert.Equal(new List<long> { TemaEtp }, rascunho.Processo.TemaIds);

        await Documentos().SalvarAsync(id, form, Email, publicar: true);
        Context.ChangeTracker.Clear();
        var publicado = await Processos().ObterAsync(processo);
        Assert.Equal("Suspenso.", publicado.Processo.Situacao);
        Assert.Equal(new List<long> { TemaPrecos }, publicado.Processo.TemaIds);
    }

    [Fact]
    public async Task AjusteDoProcesso_AoPublicarSemConferirOIndicio_NaoGravaNada()
    {
        var processo = await ProcessoAsync();
        var sugestao = DecMapa.Sugestao(new DecSugestaoIa { IndiciosSigilo = new List<string> { "valor sigiloso" } });
        var id = Semear(DecDominios.Situacao.AguardandoConferencia, sugestao: sugestao);
        var form = FormCompleto(processo);
        form.Processo = new DecAjusteProcesso { Situacao = "Suspenso." };

        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, form, Email, publicar: true));
        Assert.Equal((int)ErrorCode.DecPublicacaoIncompleta, ex.Error.Code);
        using var c = NovoContexto();
        Assert.Null(c.DecProcessos.Single(p => p.Id == processo).Situacao);
    }

    // ── 2. PDF por stream, ETag, cache e limite de concorrência ──

    private DecPublicoController PublicoController(DecLimiteDownloads downloads, string? seNaoBater = null)
    {
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        if (seNaoBater != null) http.Request.Headers.IfNoneMatch = seNaoBater;
        return new DecPublicoController(Publico(), Documentos(), downloads)
        {
            ControllerContext = new ControllerContext { HttpContext = http }
        };
    }

    private async Task<long> PublicadoAsync(string nome = "Decisão nº 1.pdf")
    {
        var processo = await ProcessoAsync();
        var id = Semear(DecDominios.Situacao.AguardandoConferencia, nome);
        await Documentos().SalvarAsync(id, FormCompleto(processo), Email, publicar: true);
        Context.ChangeTracker.Clear();
        return id;
    }

    [Fact]
    public async Task PdfPublico_PorStream_ComETagCacheCurtoEAnexo()
    {
        var id = await PublicadoAsync();
        using var downloads = new DecLimiteDownloads(8, 16);
        var controller = PublicoController(downloads);

        var resultado = await controller.Pdf(id);
        Assert.IsType<EmptyResult>(resultado);
        var resposta = controller.HttpContext.Response;
        var corpo = ((MemoryStream)resposta.Body).ToArray();
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(corpo));
        Assert.Equal(corpo.Length, resposta.ContentLength);
        Assert.Equal("application/pdf", resposta.ContentType);
        Assert.Equal("public, max-age=300", resposta.Headers.CacheControl.ToString());
        Assert.Equal("nosniff", resposta.Headers.XContentTypeOptions.ToString());
        Assert.Equal($"\"{DecDocumentoService.Sha256(corpo)}\"", resposta.Headers.ETag.ToString());
        Assert.StartsWith("attachment", resposta.Headers.ContentDisposition.ToString());
        Assert.Contains("filename*=UTF-8''Decis%C3%A3o", resposta.Headers.ContentDisposition.ToString());
    }

    [Fact]
    public async Task PdfPublico_ComOMesmoETag_Devolve304SemCorpo()
    {
        var id = await PublicadoAsync();
        var sha = Doc(id).Sha256;
        using var downloads = new DecLimiteDownloads(8, 16);
        var controller = PublicoController(downloads, $"\"{sha}\"");

        var resultado = await controller.Pdf(id);
        Assert.Equal(304, Assert.IsType<StatusCodeResult>(resultado).StatusCode);
        Assert.Equal(0, controller.HttpContext.Response.Body.Length);
        Assert.Equal($"\"{sha}\"", controller.HttpContext.Response.Headers.ETag.ToString());
    }

    [Fact]
    public async Task PdfPublico_SemVagaNemNaFila_Devolve429ComCorpo()
    {
        var id = await PublicadoAsync();
        using var downloads = new DecLimiteDownloads(1, 0);
        using var ocupada = await downloads.EntrarAsync(default);
        Assert.True(ocupada.IsAcquired);

        var resultado = (ObjectResult)await PublicoController(downloads).Pdf(id);
        Assert.Equal(429, resultado.StatusCode);
        Assert.Contains("\"Code\":" + (int)ErrorCode.DecMuitosDownloads, JsonSerializer.Serialize(resultado.Value));
    }

    [Fact]
    public async Task PdfPublico_NaoPublicado_404SemOsCabecalhosDoPdf()
    {
        var id = Semear(DecDominios.Situacao.AguardandoConferencia);
        using var downloads = new DecLimiteDownloads(8, 16);
        var controller = PublicoController(downloads);
        var resultado = (ObjectResult)await controller.Pdf(id);
        Assert.Equal(404, resultado.StatusCode);
        Assert.False(controller.HttpContext.Response.Headers.ContainsKey("Content-Disposition"));
    }

    [Fact]
    public async Task PdfDaConferencia_Inline_SemCache()
    {
        var id = Semear(DecDominios.Situacao.AguardandoConferencia, "x.pdf");
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        var controller = new DecDocumentosController(Documentos()) { ControllerContext = new ControllerContext { HttpContext = http } };

        Assert.IsType<EmptyResult>(await controller.Pdf(id));
        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
        Assert.StartsWith("inline", http.Response.Headers.ContentDisposition.ToString());
        Assert.True(http.Response.Body.Length > 0);
    }

    [Fact]
    public async Task LimiteDeDownloads_VemDaConfiguracao()
    {
        var opcoes = new DecOpcoes();
        Assert.Equal(8, opcoes.Publico.DownloadsSimultaneos);
        Assert.Equal(16, opcoes.Publico.FilaDownloads);
        using var limite = new DecLimiteDownloads(Options.Create(opcoes));
        var vagas = new List<System.Threading.RateLimiting.RateLimitLease>();
        for (var i = 0; i < 8; i++) vagas.Add(await limite.EntrarAsync(default));
        Assert.All(vagas, v => Assert.True(v.IsAcquired));
        foreach (var v in vagas) v.Dispose();
    }

    // ── 3. Envio: limite antes de ler, um arquivo por vez, teto do corpo ──

    private static DecArquivoEnviado Preguicoso(string nome, List<string> leituras, Func<int>? noBanco = null, List<int>? contagens = null)
    {
        var bytes = PdfFalso(nome);
        return new DecArquivoEnviado(nome, bytes.Length, null, _ =>
        {
            leituras.Add(nome);
            if (noBanco != null) contagens!.Add(noBanco());
            return Task.FromResult<byte[]?>(bytes);
        });
    }

    [Fact]
    public async Task Envio_SemVaga_NaoLeNenhumArquivo_NemParaConferirDuplicata()
    {
        await Documentos().EnviarAsync(Enumerable.Range(1, 3).Select(i => Arquivo($"a{i}.pdf")).ToList(), Confirmado, Email);
        var leituras = new List<string>();

        var r = await Documentos().EnviarAsync(new[] { Preguicoso("a1.pdf", leituras), Preguicoso("novo.pdf", leituras) }, Confirmado, Email);

        Assert.Empty(leituras);
        Assert.All(r, x => Assert.Equal(DecEnvioResultado.Recusado, x.Resultado));
        Assert.All(r, x => Assert.Equal(DecDocumentoService.MensagemLimite(3), x.Mensagem));
    }

    [Fact]
    public async Task Envio_LeUmArquivoPorVez_DepoisDeGravarOAnterior_EParaQuandoAcabaAVaga()
    {
        var leituras = new List<string>();
        var contagens = new List<int>();
        int NoBanco() { using var c = NovoContexto(); return c.DecDocumentoArquivos.Count(); }
        var lote = new[] { "a.pdf", "b.pdf", "c.pdf", "d.pdf" }.Select(n => Preguicoso(n, leituras, NoBanco, contagens)).ToList();

        var r = await Documentos().EnviarAsync(lote, Confirmado, Email);

        Assert.Equal(new[] { "aceito", "aceito", "aceito", "recusado" }, r.Select(x => x.Resultado));
        Assert.Equal(new[] { "a.pdf", "b.pdf", "c.pdf" }, leituras);
        // Cada leitura acontece com o arquivo anterior já gravado
        Assert.Equal(new[] { 0, 1, 2 }, contagens);
        // Nenhum binário fica preso no contexto
        Assert.Empty(Context.ChangeTracker.Entries<DecDocumentoArquivo>());
    }

    [Fact]
    public async Task Envio_FormatoETamanhoDeclarado_RecusadosSemLer()
    {
        var leituras = new List<string>();
        var grande = new DecArquivoEnviado("grande.pdf", DecDocumentoService.LimiteArquivoBytes + 1, null,
            _ => { leituras.Add("grande"); return Task.FromResult<byte[]?>(null); });
        var r = await Documentos().EnviarAsync(new[] { Preguicoso("planilha.xlsx", leituras), grande }, Confirmado, Email);
        Assert.Empty(leituras);
        Assert.Equal("Só arquivos PDF são aceitos.", r[0].Mensagem);
        Assert.Equal("O arquivo passa de 25 MB.", r[1].Mensagem);
    }

    [Theory]
    [InlineData(3, 3)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(50, 10)]
    public void TetoDoCorpo_MinimoEntreDezEOLimiteDiario(int limiteDiario, int arquivos)
    {
        Assert.Equal(arquivos * DecDocumentoService.LimiteArquivoBytes + DecDocumentoService.FolgaRequisicaoBytes,
            DecDocumentoService.LimiteRequisicaoBytes(limiteDiario));
    }

    private sealed class CorpoMaximo : IHttpMaxRequestBodySizeFeature
    {
        public bool IsReadOnly => false;
        public long? MaxRequestBodySize { get; set; } = 30_000_000;
    }

    [Fact]
    public void FiltroDoEnvio_AplicaOTetoDoLimiteConfigurado_NoCorpoENoMultipart()
    {
        Opcoes.CurrentValue.Envio.LimiteDiarioPorPessoa = 2;
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<IOptionsMonitor<DecOpcoes>>(Opcoes).BuildServiceProvider()
        };
        var corpo = new CorpoMaximo();
        http.Features.Set<IHttpMaxRequestBodySizeFeature>(corpo);
        var contexto = new ResourceExecutingContext(new ActionContext(http, new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>(), new List<IValueProviderFactory>());

        new DecLimiteEnvioAttribute().OnResourceExecuting(contexto);

        var esperado = 2 * DecDocumentoService.LimiteArquivoBytes + DecDocumentoService.FolgaRequisicaoBytes;
        Assert.Equal(esperado, corpo.MaxRequestBodySize);
        var form = Assert.IsType<FormFeature>(http.Features.Get<IFormFeature>());
        var opcoes = (FormOptions)typeof(FormFeature).GetField("_options", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(form)!;
        Assert.Equal(esperado, opcoes.MultipartBodyLengthLimit);
        Assert.NotNull(typeof(DecDocumentosController).GetMethod(nameof(DecDocumentosController.Enviar))!.GetCustomAttribute<DecLimiteEnvioAttribute>());
    }

    // ── 4. Tetos da extração ──

    [Fact]
    public async Task Extracao_EstouroDoTeto_FalhaDeVez_ComMensagemSimples()
    {
        var id = await EnviarAsync("grande.pdf");
        Extrator.Erro = DecExtracaoLimiteException.Paginas(1500, 1000);

        Assert.True(await Fila().ProcessarProximoAsync(default));
        var d = Doc(id);
        Assert.Equal(DecDominios.Situacao.Falhou, d.Situacao);
        Assert.Equal("O PDF tem 1500 páginas, acima do limite de 1000 da leitura automática. Preencha o formulário à mão olhando o PDF.", d.Mensagem);
        Assert.Equal(1, d.Tentativas);
        Assert.Null(d.ProximaTentativaEm);
        Assert.False(await Fila().ProcessarProximoAsync(default));
        Assert.Empty(Ia.Pedidos);
        // Os tetos: as páginas configuradas e o dobro do limite do pedido à IA
        Assert.Equal((1000, 2L * Opcoes.CurrentValue.Ia.LimiteCaracteres), Extrator.UltimosTetos);
    }

    [Fact]
    public async Task Extracao_PassouDoTempoLimite_FalhaDeVez()
    {
        var id = await EnviarAsync("lento.pdf");
        Opcoes.CurrentValue.Extracao.TempoLimiteSegundos = 1;
        Extrator.Travar = true;

        Assert.True(await Fila().ProcessarProximoAsync(default));
        var d = Doc(id);
        Assert.Equal(DecDominios.Situacao.Falhou, d.Situacao);
        Assert.Equal("A extração do texto do PDF passou do tempo limite (1 s) e foi interrompida. Preencha o formulário à mão olhando o PDF.", d.Mensagem);
        Assert.False(await Fila().ProcessarProximoAsync(default));
    }

    // ── 5. Barreira no nome do arquivo ──

    [Fact]
    public async Task NomeDoArquivoComSigilo_RetemSemAbrirOPdf_ELiberarSegue()
    {
        var id = await EnviarAsync("Parecer_SIGILOSO_2026.pdf");
        Extrator.Texto = new string('a', 200);

        Assert.True(await Fila().ProcessarProximoAsync(default));
        var d = Doc(id);
        Assert.Equal(DecDominios.Situacao.RetidoSigilo, d.Situacao);
        Assert.Contains("nome do arquivo", d.Mensagem);
        Assert.Equal("Parecer_SIGILOSO_2026.pdf", d.TrechoSigilo);
        Assert.Equal(0, Extrator.Chamadas);

        Context.ChangeTracker.Clear();
        await Documentos().LiberarSigiloAsync(id, Email);
        Opcoes.CurrentValue.Ia.Chave = "";
        Assert.True(await Fila().ProcessarProximoAsync(default));
        Assert.Equal(1, Extrator.Chamadas);
        Assert.Equal(DecDominios.Situacao.AguardandoConferencia, Doc(id).Situacao);
    }

    // ── 7. Desfecho desativado na página pública ──

    [Fact]
    public async Task Publico_DesfechoDesativadoEmUso_VaiNoVocabularioComACategoria()
    {
        var id = await PublicadoAsync();
        var naoUsado = Termo(DecDominios.Lista.Desfechos, "Antigo sem uso", categoria: DecDominios.Categoria.Neutro, conta: false, ativo: false);
        var suspensao = Context.DecVocabulario.Single(v => v.Id == DesfSuspensao);
        suspensao.Ativo = false;
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var acervo = await Publico().AcervoAsync();
        var desfecho = Assert.Single(acervo.Vocabulario.Desfechos, d => d.Nome == "Suspensão cautelar");
        Assert.Equal(DecDominios.Categoria.Suspensao, desfecho.Categoria);
        Assert.True(desfecho.ContaComoSuspensao);
        Assert.False(desfecho.Ativo);
        Assert.All(acervo.Vocabulario.Desfechos.SkipLast(1), x => Assert.True(x.Ativo));
        Assert.Equal("Suspensão cautelar", acervo.Vocabulario.Desfechos[^1].Nome);
        Assert.DoesNotContain(acervo.Vocabulario.Desfechos, d => d.Nome == "Antigo sem uso");
        Assert.Contains("Suspensão cautelar", acervo.Processos.Single().Documentos.Single(d => d.Id == id).Desfechos);
        Assert.True(naoUsado > 0);
    }

    // ── 8. Documento importado: publicar não exige tipo nem data ──

    private const string AcervoSemTipoNemData = """
        window.ACERVO = { "processos": [ {
          "processo": "00600-00000009/2026-11", "emissor": "TCDF", "orgao_sigla": "SEEC", "objeto": "Licenças.",
          "valor_estimado": 99999999999999999999,
          "documentos": [ {"arquivo": "antigo.pdf", "tipo": null, "data": null, "resumo": "Orienta.", "desfechos": [], "pontos": []} ]
        } ] };
        """;

    [Fact]
    public async Task Importado_SemTipoNemData_SalvaPublicado_ENaoImportadoContinuaExigindo()
    {
        var r = await Importacao().ImportarAcervoAsync(AcervoSemTipoNemData, null, Email);
        Assert.Contains(r.Avisos, a => a.Contains("valor estimado") && a.Contains("ficou em branco"));
        Context.ChangeTracker.Clear();
        await Importacao().ImportarPdfAsync(Arquivo("antigo.pdf"), Email);
        Context.ChangeTracker.Clear();
        var d = Context.DecDocumentos.AsNoTracking().Single(x => x.NomeArquivo == "antigo.pdf");
        Assert.True(d.Importado);
        Assert.Equal(DecDominios.Situacao.Publicado, d.Situacao);
        Assert.Null(Context.DecProcessos.AsNoTracking().Single(p => p.Id == d.ProcessoId).ValorEstimado);

        var form = new DecDocumentoForm { ProcessoId = d.ProcessoId, Resumo = "Orienta, revisto." };
        var salvo = await Documentos().SalvarAsync(d.Id, form, Email, publicar: false);
        Assert.Equal("Orienta, revisto.", salvo.Resumo);
        Assert.True(salvo.Importado);
        Context.ChangeTracker.Clear();
        Assert.True((await Documentos().ObterAsync(d.Id)).Importado);

        // Sem o resumo, nem o importado passa
        Context.ChangeTracker.Clear();
        form.Resumo = null;
        Assert.Equal((int)ErrorCode.DecPublicacaoIncompleta,
            (await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(d.Id, form, Email, false))).Error.Code);

        // O enviado pela tela continua exigindo tipo e data
        var processo = await ProcessoAsync();
        var enviado = Semear(DecDominios.Situacao.AguardandoConferencia);
        var semTipo = FormCompleto(processo);
        semTipo.TipoId = null;
        semTipo.Data = null;
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(enviado, semTipo, Email, true));
        Assert.Contains("o tipo e a data", ex.Message);
        Context.ChangeTracker.Clear();
        Assert.False((await Documentos().ObterAsync(enviado)).Importado);
    }

    // ── 9. Índice único (processo, nome do arquivo) dos importados ──

    [Fact]
    public void Modelo_IndiceUnicoDosImportados()
    {
        var indice = Context.Model.FindEntityType(typeof(DecDocumento))!.GetIndexes()
            .Single(i => (string?)i.FindAnnotation("Relational:Name")?.Value == DecBanco.IndiceProcessoNome);
        Assert.True(indice.IsUnique);
        Assert.Equal(new[] { "ProcessoId", "NomeArquivo" }, indice.Properties.Select(p => p.Name));
        Assert.Equal("importado", indice.FindAnnotation("Relational:Filter")?.Value);
    }

    [Fact]
    public void Migration_CriaAColunaEOIndice()
    {
        var tipo = typeof(Models.AppDbContext).Assembly.GetType("demanda_service.Migrations.DecDecisoesTic")!;
        var fonte = File.ReadAllText(Path.Combine(RaizDoRepositorio(), "app", "Migrations", "20261203195844_DecDecisoesTic.cs"));
        Assert.NotNull(tipo);
        Assert.Contains("importado = table.Column<bool>(type: \"boolean\", nullable: false)", fonte);
        Assert.Contains("name: \"ux_dec_documento_processo_nome\"", fonte);
        Assert.Contains("filter: \"importado\"", fonte);
    }

    internal static string RaizDoRepositorio([System.Runtime.CompilerServices.CallerFilePath] string arquivo = "")
    {
        // Pela saída do build e, se ela estiver fora do repositório (dotnet test -o), pelo fonte do teste
        var pasta = new DirectoryInfo(AppContext.BaseDirectory);
        while (pasta != null && !File.Exists(Path.Combine(pasta.FullName, "demanda_service.sln"))) pasta = pasta.Parent;
        if (pasta == null && arquivo.Length > 0) pasta = new FileInfo(arquivo).Directory;
        while (pasta != null && !File.Exists(Path.Combine(pasta.FullName, "demanda_service.sln"))) pasta = pasta.Parent;
        return pasta?.FullName ?? throw new InvalidOperationException("Raiz do repositório não encontrada.");
    }

    // ── 10. Erros de banco e valor estimado ──

    [Theory]
    [InlineData(PostgresErrorCodes.UniqueViolation, "ux_dec_documento_sha256", 409, ErrorCode.DecConflito, "já está no módulo")]
    [InlineData(PostgresErrorCodes.UniqueViolation, "ux_dec_processo_numero", 400, ErrorCode.DecNomeRepetido, "processo com este número")]
    [InlineData(PostgresErrorCodes.UniqueViolation, "ux_dec_vocabulario_nome", 400, ErrorCode.DecNomeRepetido, "nesta lista")]
    [InlineData(PostgresErrorCodes.UniqueViolation, "ux_dec_documento_processo_nome", 409, ErrorCode.DecConflito, "mesmo nome de arquivo")]
    [InlineData(PostgresErrorCodes.UniqueViolation, "pk_dec_envio_diario", 409, ErrorCode.DecConflito, "Outro envio")]
    [InlineData(PostgresErrorCodes.UniqueViolation, "outra", 409, ErrorCode.DecConflito, "ao mesmo tempo")]
    [InlineData(PostgresErrorCodes.CheckViolation, "ck_dec_documento_situacao", 400, ErrorCode.DecDadosInvalidos, "formato esperado")]
    [InlineData(PostgresErrorCodes.NumericValueOutOfRange, null, 400, ErrorCode.DecDadosInvalidos, "formato esperado")]
    [InlineData(PostgresErrorCodes.StringDataRightTruncation, null, 400, ErrorCode.DecDadosInvalidos, "formato esperado")]
    [InlineData(PostgresErrorCodes.ForeignKeyViolation, "fk_dec_documento_processo", 409, ErrorCode.DecConflito, "foi excluído")]
    [InlineData(PostgresErrorCodes.DeadlockDetected, null, 500, ErrorCode.DecErroInesperado, "avise o suporte")]
    [InlineData(null, null, 500, ErrorCode.DecErroInesperado, "avise o suporte")]
    public void ErroDeBanco_Classificado(string? estado, string? restricao, int status, ErrorCode codigo, string trecho)
    {
        var erro = DecErroBanco.Classificar(estado, restricao, concorrencia: false);
        Assert.Equal(status, erro.Status);
        Assert.Equal(codigo, erro.Codigo);
        Assert.Contains(trecho, erro.Mensagem);
    }

    [Fact]
    public void ErroDeBanco_SoAConcorrenciaEhOutraPessoaMudou()
    {
        var concorrencia = DecErroBanco.Classificar(new DbUpdateConcurrencyException("x"));
        Assert.Equal(409, concorrencia.Status);
        Assert.Equal(DecErroBanco.MensagemConcorrencia, concorrencia.Mensagem);
        var outro = DecErroBanco.Classificar(new DbUpdateException("x"));
        Assert.Equal(500, outro.Status);
        Assert.NotEqual(DecErroBanco.MensagemConcorrencia, outro.Mensagem);
    }

    [Fact]
    public async Task ErroDeBanco_NoController_SaiComCorpo()
    {
        var executar = typeof(DecPublicoController).Assembly.GetType("Controllers.Decisoes.DecRespostas")!.GetMethod("ExecutarAsync")!;
        Func<Task<IActionResult>> falha = () => throw new DbUpdateException("x");
        var resultado = (ObjectResult)await (Task<IActionResult>)executar.Invoke(null, new object[] { falha })!;
        Assert.Equal(500, resultado.StatusCode);
        Assert.Contains("\"Code\":" + (int)ErrorCode.DecErroInesperado, JsonSerializer.Serialize(resultado.Value));
    }

    [Theory]
    [InlineData("-1", "não pode ser negativo")]
    [InlineData("10000000000000000", "vai até R$ 9.999.999.999.999.999,99")]
    [InlineData("9999999999999999.995", "vai até")]
    public async Task ValorEstimado_ForaDaFaixa_Recusado(string valor, string trecho)
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() => Processos().CriarAsync(new DecProcessoForm
        {
            Numero = "00600-00000003/2026-11",
            EmissorId = EmissorTcdf,
            OrgaoSigla = "SEEC",
            Objeto = "Objeto",
            ValorEstimado = decimal.Parse(valor, System.Globalization.CultureInfo.InvariantCulture)
        }, Email));
        Assert.Equal((int)ErrorCode.DecDadosInvalidos, ex.Error.Code);
        Assert.Contains(trecho, ex.Message);
    }

    [Fact]
    public async Task ValorEstimado_NoTeto_Aceito()
    {
        var p = await Processos().CriarAsync(new DecProcessoForm
        {
            Numero = "00600-00000004/2026-11",
            EmissorId = EmissorTcdf,
            OrgaoSigla = "SEEC",
            Objeto = "Objeto",
            ValorEstimado = DecProcessoService.ValorMaximo
        }, Email);
        Assert.Equal(DecProcessoService.ValorMaximo, p.ValorEstimado);
    }

    // ── 12. Erros de modelo como { Code, Message } só no módulo ──

    [Fact]
    public void ErroDeModelo_NoModulo_ComCodigoEMensagem_ForaDele_APadrao()
    {
        var padrao = new ObjectResult("padrão");
        var opcoes = new ApiBehaviorOptions { InvalidModelStateResponseFactory = _ => padrao };
        DecErrosModelo.Configurar(opcoes);

        ActionContext Contexto(Type controller) => new(new DefaultHttpContext(), new RouteData(),
            new ControllerActionDescriptor { ControllerTypeInfo = controller.GetTypeInfo() });

        var doModulo = Assert.IsType<BadRequestObjectResult>(opcoes.InvalidModelStateResponseFactory(Contexto(typeof(DecDocumentosController))));
        Assert.Equal(400, doModulo.StatusCode);
        var json = JsonSerializer.Serialize(doModulo.Value);
        Assert.Contains("\"Code\":" + (int)ErrorCode.DecDadosInvalidos, json);
        Assert.Contains("\"Message\":", json);

        Assert.IsType<BadRequestObjectResult>(opcoes.InvalidModelStateResponseFactory(Contexto(typeof(DecPublicoController))));

        // Corpo acima do teto do envio: a mensagem diz quantos arquivos cabem
        Opcoes.CurrentValue.Envio.LimiteDiarioPorPessoa = 3;
        var grande = Contexto(typeof(DecDocumentosController));
        grande.HttpContext.RequestServices = new ServiceCollection().AddSingleton<IOptionsMonitor<DecOpcoes>>(Opcoes).BuildServiceProvider();
        // O que o MVC grava quando o FormValueProviderFactory não consegue ler o formulário
        grande.ModelState.TryAddModelException(string.Empty, new ValueProviderException(
            "Failed to read the request form. Multipart body length limit 79691776 exceeded.",
            new InvalidDataException("Multipart body length limit 79691776 exceeded.")));
        var corpo = JsonSerializer.Serialize(Assert.IsType<BadRequestObjectResult>(opcoes.InvalidModelStateResponseFactory(grande)).Value);
        Assert.Contains("\"Code\":" + (int)ErrorCode.DecArquivoInvalido, corpo);
        Assert.Contains("até 3 arquivos de 25 MB", JsonSerializer.Deserialize<JsonElement>(corpo).GetProperty("Message").GetString());

        // O teto do corpo da requisição (Kestrel) também; outro erro de leitura não
        var kestrel = new ModelStateDictionary();
        kestrel.TryAddModelException(string.Empty, new ValueProviderException(
            "Failed to read the request form. Request body too large. The max request body size is 79691776 bytes."));
        Assert.True(DecErrosModelo.CorpoGrandeDemais(kestrel));
        var outro = new ModelStateDictionary();
        outro.TryAddModelException(string.Empty, new ValueProviderException("Failed to read the request form. Unexpected end of Stream."));
        Assert.False(DecErrosModelo.CorpoGrandeDemais(outro));
        Assert.Same(padrao, opcoes.InvalidModelStateResponseFactory(Contexto(typeof(global::Controllers.AcessoController))));
    }
}
