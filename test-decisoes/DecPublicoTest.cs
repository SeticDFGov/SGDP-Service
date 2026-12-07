using System.Reflection;
using System.Text.Json;
using api.Decisoes;
using Controllers.Decisoes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Models.Decisoes;
using service;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Página pública: só publicados, só os campos abertos, vocabulário ativo e o PDF.</summary>
public class DecPublicoTest : DecTestBase
{
    private async Task<long> PublicarAsync(long processo, string nome, DateOnly data, DateTime? publicadoEm = null)
    {
        var id = Semear(DecDominios.Situacao.AguardandoConferencia, nome);
        var form = FormCompleto(processo);
        form.Data = data;
        await Documentos().SalvarAsync(id, form, Email, true);
        Context.ChangeTracker.Clear();
        if (publicadoEm != null)
        {
            Context.DecDocumentos.Single(d => d.Id == id).PublicadoEm = publicadoEm;
            Context.SaveChanges();
            Context.ChangeTracker.Clear();
        }
        return id;
    }

    [Fact]
    public async Task SoPublicados_DocumentosPorData_ProcessoSemPublicadoFicaDeFora()
    {
        var p1 = await ProcessoAsync("00600-00000001/2026-11");
        var p2 = await ProcessoAsync("00600-00000002/2026-11");
        var novo = await PublicarAsync(p1, "novo.pdf", new DateOnly(2026, 9, 16));
        var velho = await PublicarAsync(p1, "velho.pdf", new DateOnly(2026, 6, 26));
        var despublicado = await PublicarAsync(p1, "saiu.pdf", new DateOnly(2026, 7, 1));
        await Documentos().DespublicarAsync(despublicado);
        Semear(DecDominios.Situacao.AguardandoConferencia, "rascunho.pdf", processoId: p2);
        Context.ChangeTracker.Clear();

        var acervo = await Publico().AcervoAsync();
        var processo = Assert.Single(acervo.Processos);
        Assert.Equal("00600-00000001/2026-11", processo.Numero);
        Assert.Equal(new[] { velho, novo }, processo.Documentos.Select(d => d.Id));
        Assert.Equal("TCDF", processo.Emissor);
        Assert.Equal(new[] { "Inteligência Artificial" }, processo.Tecnologias);
        Assert.Equal(new[] { "Suspensão cautelar" }, processo.Documentos[0].Desfechos);
    }

    [Fact]
    public async Task Atualizado_EhODiaDeBrasiliaDaPublicacaoMaisRecente()
    {
        var p = await ProcessoAsync();
        // 01h UTC do dia 4 = 22h de Brasília do dia 3
        await PublicarAsync(p, "a.pdf", new DateOnly(2026, 1, 1), new DateTime(2026, 12, 4, 1, 0, 0, DateTimeKind.Utc));
        Assert.Equal(new DateOnly(2026, 12, 3), (await Publico().AcervoAsync()).Atualizado);
        Assert.Null((await new DecPublicoService(NovoContextoVazio()).AcervoAsync()).Atualizado);
    }

    private Models.AppDbContext NovoContextoVazio() =>
        new(new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Models.AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task Vocabulario_SoAtivos_NaOrdem_ComCategoriaDosDesfechos()
    {
        Termo(DecDominios.Lista.Temas, "Tema desativado", ativo: false);
        var v = (await Publico().AcervoAsync()).Vocabulario;
        Assert.DoesNotContain(v.Temas, t => t.Nome == "Tema desativado");
        Assert.Equal(new[] { "Planejamento e ETP", "Pesquisa de preços" }, v.Temas.Select(t => t.Nome));
        Assert.Equal("O ETP deve demonstrar a necessidade.", v.Temas[0].Descricao);
        Assert.Equal(new[] { "TCDF", "PGDF" }, v.Emissores);
        var suspensao = v.Desfechos.Single(d => d.Nome == "Suspensão cautelar");
        Assert.Equal(DecDominios.Categoria.Suspensao, suspensao.Categoria);
        Assert.True(suspensao.ContaComoSuspensao);
    }

    [Fact]
    public async Task NaoVazaDadoInterno()
    {
        var p = await ProcessoAsync();
        await PublicarAsync(p, "a.pdf", new DateOnly(2026, 1, 1));
        var json = JsonSerializer.Serialize(await Publico().AcervoAsync());
        Assert.DoesNotContain(Email, json);
        Assert.DoesNotContain("RespostaIa", json);
        Assert.DoesNotContain("TrechoSigilo", json);
        Assert.DoesNotContain("Sha256", json);
    }

    [Fact]
    public async Task NaoPublicaOValorEstimado_MesmoGravado()
    {
        var p = await ProcessoAsync();
        Context.DecProcessos.Single(x => x.Id == p).ValorEstimado = 14_850_000.50m;
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
        await PublicarAsync(p, "a.pdf", new DateOnly(2026, 1, 1));
        var json = JsonSerializer.Serialize(await Publico().AcervoAsync());
        Assert.DoesNotContain("ValorEstimado", json);
        Assert.DoesNotContain("14850000", json);
        Assert.Null(typeof(DecProcessoPublico).GetProperty("ValorEstimado"));
    }

    [Fact]
    public async Task Pdf_SoDoPublicado_EDespublicarTiraNaHora()
    {
        var p = await ProcessoAsync();
        var id = await PublicarAsync(p, "Decisão nº 1.pdf", new DateOnly(2026, 1, 1));
        var info = await Documentos().InfoPdfAsync(id, somentePublicado: true);
        Assert.Equal("Decisão nº 1.pdf", info.Nome);

        await Documentos().DespublicarAsync(id);
        Context.ChangeTracker.Clear();
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().InfoPdfAsync(id, somentePublicado: true));
        Assert.Equal(404, DecRespostasStatus(ex));
        Assert.Empty((await Publico().AcervoAsync()).Processos);
    }

    private static int DecRespostasStatus(ApiException ex) =>
        ((ObjectResult)typeof(DecPublicoController).Assembly.GetType("Controllers.Decisoes.DecRespostas")!
            .GetMethod("Erro")!.Invoke(null, new object[] { ex })!).StatusCode!.Value;

    [Fact]
    public void Controller_AnonimoComLimitador_SemAuthorize()
    {
        var tipo = typeof(DecPublicoController);
        Assert.Null(tipo.GetCustomAttribute<AuthorizeAttribute>());
        Assert.Equal("decisoes-publico", tipo.GetCustomAttribute<EnableRateLimitingAttribute>()!.PolicyName);
        foreach (var acao in tipo.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            Assert.NotNull(acao.GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Theory]
    [InlineData(ErrorCode.DecNaoEncontrado, 404)]
    [InlineData(ErrorCode.DecSituacaoInvalida, 409)]
    [InlineData(ErrorCode.DecConflito, 409)]
    [InlineData(ErrorCode.DecIndisponivel, 503)]
    [InlineData(ErrorCode.DecNomeRepetido, 400)]
    [InlineData(ErrorCode.DecEmUso, 400)]
    [InlineData(ErrorCode.DecPublicacaoIncompleta, 400)]
    public void Erros_ComCodigoEMensagem(ErrorCode codigo, int status)
    {
        var resultado = (ObjectResult)typeof(DecPublicoController).Assembly.GetType("Controllers.Decisoes.DecRespostas")!
            .GetMethod("Erro")!.Invoke(null, new object[] { new ApiException(codigo, "mensagem") })!;
        Assert.Equal(status, resultado.StatusCode);
        var json = JsonSerializer.Serialize(resultado.Value);
        Assert.Contains("\"Code\":" + (int)codigo, json);
        Assert.Contains("\"Message\":\"mensagem\"", json);
    }
}
