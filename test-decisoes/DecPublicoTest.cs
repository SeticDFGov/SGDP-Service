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

/// <summary>
/// Página pública: uma linha por documento publicado, só os campos abertos, vocabulário ativo,
/// sem o número do processo, sem o valor e sem o PDF (pedido de 2026-12-07).
/// </summary>
public class DecPublicoTest : DecTestBase
{
    private async Task<long> PublicarAsync(long processo, string nome, DateOnly data, DateTime? publicadoEm = null,
        long? tipoId = null, string? resumo = null, DecDetalhe? detalhe = null)
    {
        var id = Semear(DecDominios.Situacao.AguardandoConferencia, nome);
        var form = FormCompleto(processo);
        form.Data = data;
        if (tipoId != null) form.TipoId = tipoId;
        if (resumo != null) form.Resumo = resumo;
        form.Detalhe = detalhe;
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
    public async Task UmaLinhaPorDecisao_DaMaisRecente_SoPublicadas()
    {
        var p1 = await ProcessoAsync("00600-00000001/2026-11");
        var p2 = await ProcessoAsync("00600-00000002/2026-11");
        var novo = await PublicarAsync(p1, "novo.pdf", new DateOnly(2026, 9, 16));
        var velho = await PublicarAsync(p1, "velho.pdf", new DateOnly(2026, 6, 26));
        var outro = await PublicarAsync(p2, "outro.pdf", new DateOnly(2026, 7, 1));
        var despublicado = await PublicarAsync(p1, "saiu.pdf", new DateOnly(2026, 7, 2));
        await Documentos().DespublicarAsync(despublicado);
        Semear(DecDominios.Situacao.AguardandoConferencia, "rascunho.pdf", processoId: p2);
        Context.ChangeTracker.Clear();

        var acervo = await Publico().AcervoAsync();
        Assert.Equal(new[] { novo, outro, velho }, acervo.Decisoes.Select(d => d.Id));
        var d = acervo.Decisoes[0];
        Assert.Equal("DETRAN/DF", d.Orgao);
        Assert.Equal("TCDF", d.Emissor);
        Assert.Equal("Decisão nº 1/2026", d.Decisao);
        Assert.Equal(new DateOnly(2026, 9, 16), d.Data);
        Assert.Equal("Monitoramento de tráfego", d.Objeto);
        Assert.Equal(new[] { "Inteligência Artificial" }, d.Tecnologias);
        Assert.Equal(new[] { "Planejamento e ETP" }, d.Temas);
    }

    [Fact]
    public async Task TodosOsTiposPublicados_Aparecem()
    {
        var p = await ProcessoAsync();
        var decisao = await PublicarAsync(p, "decisao.pdf", new DateOnly(2026, 9, 16));
        var informacao = await PublicarAsync(p, "informacao.pdf", new DateOnly(2026, 9, 1), tipoId: TipoInformacao);
        var voto = Termo(DecDominios.Lista.Tipos, "Relatório/Voto");
        var relatorio = await PublicarAsync(p, "voto.pdf", new DateOnly(2026, 9, 16), tipoId: voto);
        var oficio = Termo(DecDominios.Lista.Tipos, "Ofício");
        await PublicarAsync(p, "oficio.pdf", new DateOnly(2026, 8, 20), tipoId: oficio);

        var acervo = await Publico().AcervoAsync();
        Assert.Equal(4, acervo.Decisoes.Count);
        Assert.Contains(acervo.Decisoes, d => d.Id == decisao);
        Assert.Contains(acervo.Decisoes, d => d.Id == informacao && d.Tipo == "Informação técnica");
        Assert.Contains(acervo.Decisoes, d => d.Id == relatorio && d.Tipo == "Relatório/Voto");
        Assert.Contains(acervo.Decisoes, d => d.Tipo == "Ofício");
    }

    [Fact]
    public async Task Detalhe_VaiParaAPagina()
    {
        var p = await ProcessoAsync();
        await PublicarAsync(p, "a.pdf", new DateOnly(2026, 1, 1), detalhe: new DecDetalhe
        {
            Contexto = " O certame. ",
            DecisaoFinal = "Manteve a suspensão.",
            Determinacoes = new List<string> { "Refazer o ETP", " " },
            Licoes = new List<string> { "Planeje" }
        });

        var detalhe = Assert.Single((await Publico().AcervoAsync()).Decisoes).Detalhe!;
        Assert.Equal("O certame.", detalhe.Contexto);
        Assert.Null(detalhe.AnaliseTecnica);
        Assert.Equal(new[] { "Refazer o ETP" }, detalhe.Determinacoes);
        Assert.Equal(new[] { "Planeje" }, detalhe.Licoes);
    }

    [Fact]
    public async Task NumeroDoProcessoEValorNoTexto_SaemTrocados()
    {
        var p = await ProcessoAsync();
        await PublicarAsync(p, "a.pdf", new DateOnly(2026, 1, 1),
            resumo: "No processo 00600-00006975/2026-11-e, a estimativa caiu para R$ 14.289.190,00.",
            detalhe: new DecDetalhe { Contexto = "Valor de R$ 1,5 milhão." });

        var d = Assert.Single((await Publico().AcervoAsync()).Decisoes);
        Assert.Equal("No processo [processo omitido], a estimativa caiu para [valor omitido].", d.Resumo);
        Assert.Equal("Valor de [valor omitido].", d.Detalhe!.Contexto);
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
    public async Task NaoVazaDadoInterno_NemNumeroDoProcessoNemArquivo()
    {
        var p = await ProcessoAsync("00600-00006975/2026-11-e");
        await PublicarAsync(p, "arquivo-secreto.pdf", new DateOnly(2026, 1, 1));
        var json = JsonSerializer.Serialize(await Publico().AcervoAsync());
        Assert.DoesNotContain(Email, json);
        Assert.DoesNotContain("RespostaIa", json);
        Assert.DoesNotContain("TrechoSigilo", json);
        Assert.DoesNotContain("Sha256", json);
        Assert.DoesNotContain("00600-00006975", json);
        Assert.DoesNotContain("arquivo-secreto", json);
        Assert.DoesNotContain("NomeArquivo", json);
        Assert.DoesNotContain("Situacao", json);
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
        Assert.Null(typeof(DecDecisaoPublica).GetProperty("ValorEstimado"));
    }

    [Fact]
    public async Task DespublicarTiraDaPaginaNaHora()
    {
        var p = await ProcessoAsync();
        var id = await PublicarAsync(p, "Decisão nº 1.pdf", new DateOnly(2026, 1, 1));
        await Documentos().DespublicarAsync(id);
        Context.ChangeTracker.Clear();
        Assert.Empty((await Publico().AcervoAsync()).Decisoes);
    }

    [Fact]
    public void Controller_AnonimoComLimitador_SoAcervoERecomendacoes_SemPdf()
    {
        var tipo = typeof(DecPublicoController);
        Assert.Null(tipo.GetCustomAttribute<AuthorizeAttribute>());
        Assert.Equal("decisoes-publico", tipo.GetCustomAttribute<EnableRateLimitingAttribute>()!.PolicyName);
        var acoes = tipo.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.Equal(new[] { "Acervo", "Recomendacoes" }, acoes.Select(a => a.Name));
        foreach (var acao in acoes)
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
