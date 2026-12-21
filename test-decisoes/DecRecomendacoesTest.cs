using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Decisoes;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Dicionário das recomendações: agrupa pela IA, só o que é novo, e segue o que está publicado.</summary>
public class DecRecomendacoesTest : DecTestBase
{
    private DecRecomendacoesService Servico(AppDbContext c) => new(c, Vocabulario(c), Ia);

    private async Task<bool> TratarAsync()
    {
        using var c = NovoContexto();
        return await Servico(c).ProcessarLoteAsync(CancellationToken.None);
    }

    private async Task<DecRecomendacoesPublicas> ListaAsync()
    {
        using var c = NovoContexto();
        return await Servico(c).PublicasAsync();
    }

    private long Publicar(long processo, string[] determinacoes, string[]? licoes = null, long? tipo = null)
    {
        var id = Semear(DecDominios.Situacao.Publicado, Guid.NewGuid() + ".pdf", processo);
        var d = Context.DecDocumentos.Single(x => x.Id == id);
        d.TipoId = tipo ?? TipoDecisao;
        d.Detalhe = DecDetalheRegras.Gravar(new DecDetalhe { Determinacoes = determinacoes.ToList(), Licoes = (licoes ?? Array.Empty<string>()).ToList() });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
        return id;
    }

    [Fact]
    public async Task JuntaParecidas_TiraProvidencias_ESoChamaAIaParaONovo()
    {
        var p = await ProcessoAsync();
        var a = Publicar(p, new[] { "Refazer a pesquisa de preços.", "Arquivar os autos." }, new[] { "Pesquise preços em fontes diversas." });
        var info = Publicar(p, new[] { "Da área técnica." }, tipo: TipoInformacao);
        Ia.Respostas.Enqueue("""{ "recomendacoes": [ { "texto": "Pesquisar preços em fontes diversas.", "tema": "Pesquisa de preços", "origens": [1, 3, 4, 99] } ], "providencias": [2] }""");

        Assert.True(await TratarAsync());
        Assert.False(await TratarAsync());
        Assert.Single(Ia.Pedidos);
        Assert.Contains("Da área técnica", Ia.Pedidos[0].Usuario);
        var item = Assert.Single((await ListaAsync()).Itens);
        Assert.Equal("Pesquisa de preços", item.Tema);
        Assert.Equal(new[] { a, info }, item.Decisoes.Order());

        // Decisão nova: vai só o texto novo, com o dicionário; o texto igual (sem acento, sem ponto) já é conhecido
        var b = Publicar(p, new[] { "refazer a PESQUISA de precos", "Ampliar as fontes de preço." });
        Assert.Equal(1, (await ListaAsync()).Pendentes);
        using (var c = NovoContexto())
            Ia.Respostas.Enqueue("{ \"recomendacoes\": [ { \"existente\": " + c.DecRecomendacoes.Single().Id + ", \"origens\": [1] } ] }");
        Assert.True(await TratarAsync());
        Assert.Contains("Pesquisar preços em fontes diversas.", Ia.Pedidos[1].Usuario);
        Assert.DoesNotContain("PESQUISA de precos", Ia.Pedidos[1].Usuario);
        var lista = await ListaAsync();
        Assert.Equal(new[] { a, info, b }, Assert.Single(lista.Itens).Decisoes.Order());
        Assert.Equal(0, lista.Pendentes);
    }

    [Fact]
    public async Task OQueAIaEsquece_EntraComoEsta_EUmTextoPodeIrADuas()
    {
        var p = await ProcessoAsync();
        Publicar(p, new[] { "Parcelar e justificar.", "Adotar o ICTI." });
        Ia.Respostas.Enqueue("""{ "recomendacoes": [ { "texto": "Parcelar.", "origens": [1] }, { "texto": "Justificar.", "origens": [1], "tema": "Inexistente" }, { "existente": 777, "origens": [2] } ] }""");
        Assert.True(await TratarAsync());
        Assert.Equal(new[] { "Parcelar.", "Justificar.", "Adotar o ICTI." }.Order(), (await ListaAsync()).Itens.Select(i => i.Texto).Order());
    }

    [Fact]
    public async Task Despublicada_SaiDaListaEDoDicionario()
    {
        var p = await ProcessoAsync();
        var id = Publicar(p, new[] { "Adotar o ICTI." });
        Ia.Respostas.Enqueue("""{ "recomendacoes": [ { "texto": "Usar o ICTI.", "origens": [1] } ] }""");
        await TratarAsync();
        Context.DecDocumentos.Single(d => d.Id == id).Situacao = DecDominios.Situacao.Despublicado;
        Context.SaveChanges();

        Assert.Empty((await ListaAsync()).Itens);
        Assert.False(await TratarAsync());
        using var c = NovoContexto();
        Assert.Empty(c.DecRecomendacoes);
        Assert.Empty(c.DecRecomendacaoOrigens);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{ \"recomendacoes\": [ { \"texto\": \"x\", \"origens\": [9] } ] }")]
    public async Task RespostaInvalida_NaoGravaNada(string resposta)
    {
        Publicar(await ProcessoAsync(), new[] { "Adotar o ICTI." });
        Ia.Respostas.Enqueue(resposta);
        await Assert.ThrowsAsync<DecRespostaIaInvalidaException>(TratarAsync);
        Assert.Equal(1, (await ListaAsync()).Pendentes);
    }

    [Fact]
    public async Task ValorEProcesso_NaoVaoAIaNemALista()
    {
        Publicar(await ProcessoAsync(), new[] { "Corrigir R$ 1.000,00 no processo 00600-00006975/2026-11-e." });
        Ia.Respostas.Enqueue("""{ "recomendacoes": [ { "texto": "Corrigir R$ 5,00.", "origens": [1] } ] }""");
        await TratarAsync();
        Assert.DoesNotContain("1.000", Ia.Pedidos[0].Usuario);
        Assert.DoesNotContain("00600", Ia.Pedidos[0].Usuario);
        Assert.DoesNotContain("R$", (await ListaAsync()).Itens[0].Texto);
    }

    [Fact]
    public void LeituraDoPdf_SugereODetalhe()
    {
        var (s, _) = DecLeituraIa.Validar("""{ "detalhe": { "contexto": "C", "analise_tecnica": null, "determinacoes": ["a","b","c","d","e","f","g","h","i"], "licoes": ["l"] } }""", Array.Empty<DecVocabulario>());
        Assert.Equal("C", s.Detalhe!.Contexto);
        Assert.Equal(8, s.Detalhe.Determinacoes.Count);
        Assert.Null(DecLeituraIa.Validar("""{ "detalhe": null }""", Array.Empty<DecVocabulario>()).Sugestao.Detalhe);
    }
}
