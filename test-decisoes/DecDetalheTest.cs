using api.Decisoes;
using Models.Decisoes;
using service;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Resumo detalhado da decisão (2026-12-07): gravação na conferência e texto da página pública.</summary>
public class DecDetalheTest : DecTestBase
{
    private async Task<long> DocumentoAsync()
    {
        var processo = await ProcessoAsync();
        return Semear(DecDominios.Situacao.AguardandoConferencia, "a.pdf", processoId: processo);
    }

    [Fact]
    public async Task Salvar_GravaODetalhe_NuloNaoMexe_VazioTira()
    {
        var id = await DocumentoAsync();
        var processo = Doc(id).ProcessoId!.Value;
        var form = FormCompleto(processo);
        form.Detalhe = new DecDetalhe { Contexto = "O certame.", Licoes = new List<string> { "Planeje", "" } };

        var r = await Documentos().SalvarAsync(id, form, Email, publicar: false);
        Assert.Equal("O certame.", r.Detalhe!.Contexto);
        Assert.Equal(new[] { "Planeje" }, r.Detalhe.Licoes);

        Context.ChangeTracker.Clear();
        form.Detalhe = null;
        Assert.Equal("O certame.", (await Documentos().SalvarAsync(id, form, Email, publicar: false)).Detalhe!.Contexto);

        Context.ChangeTracker.Clear();
        form.Detalhe = new DecDetalhe { Contexto = "  " };
        Assert.Null((await Documentos().SalvarAsync(id, form, Email, publicar: false)).Detalhe);
        Assert.Null(Doc(id).Detalhe);
    }

    [Theory]
    [InlineData(9, 0, 10)]
    [InlineData(0, 5, 10)]
    [InlineData(1, 0, DecDetalheRegras.TamanhoItem + 1)]
    public async Task Salvar_ForaDosLimites_400SemGravar(int determinacoes, int licoes, int tamanho)
    {
        var id = await DocumentoAsync();
        var form = FormCompleto(Doc(id).ProcessoId!.Value);
        form.Detalhe = new DecDetalhe
        {
            Determinacoes = Enumerable.Range(0, determinacoes).Select(_ => new string('x', tamanho)).ToList(),
            Licoes = Enumerable.Range(0, licoes).Select(_ => "lição").ToList()
        };
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, form, Email, publicar: false));
        Assert.Equal((int)ErrorCode.DecDadosInvalidos, ex.Error.Code);
        Context.ChangeTracker.Clear();
        Assert.Null(Doc(id).Detalhe);
    }

    [Fact]
    public async Task Salvar_TextoMuitoLongo_400()
    {
        var id = await DocumentoAsync();
        var form = FormCompleto(Doc(id).ProcessoId!.Value);
        form.Detalhe = new DecDetalhe { RelatorioVoto = new string('x', DecDetalheRegras.TamanhoTexto + 1) };
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, form, Email, publicar: false));
        Assert.Contains("relatório e voto", ex.Error.Message);
    }

    [Theory]
    [InlineData("Processo 00600-00006975/2026-11-e suspenso.", "Processo [processo omitido] suspenso.")]
    [InlineData("Processo 00600-00006975/2026-11.", "Processo [processo omitido].")]
    [InlineData("Estimativa de R$ 14.289.190,00 e de R$14 milhões.", "Estimativa de [valor omitido] e de [valor omitido].")]
    [InlineData("Decisão nº 3398/2026, art. 25, § 7º.", "Decisão nº 3398/2026, art. 25, § 7º.")]
    public void TextoPublico_TrocaProcessoEValor(string entrada, string esperado) =>
        Assert.Equal(esperado, DecTextoPublico.Sanear(entrada));
}
