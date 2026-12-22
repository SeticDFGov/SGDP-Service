using System.Text.RegularExpressions;
using api.Decisoes;
using Models.Decisoes;
using service;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Vocabulário: nome repetido, item em uso, desfecho com categoria e a carga da migration.</summary>
public class DecVocabularioTest : DecTestBase
{
    [Theory]
    [InlineData("inteligencia   ARTIFICIAL")]
    [InlineData("Inteligência Artificial")]
    public async Task NomeRepetido_SemCaixaESemAcento_Eh400(string nome)
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            Vocabulario().CriarAsync(DecDominios.Lista.Tecnologias, new DecVocabularioForm { Nome = nome }));
        Assert.Equal((int)ErrorCode.DecNomeRepetido, ex.Error.Code);
    }

    [Fact]
    public async Task MesmoNomeEmOutraLista_Pode_ERenomearParaRepetidoNao()
    {
        var item = await Vocabulario().CriarAsync(DecDominios.Lista.Temas, new DecVocabularioForm { Nome = "Redes e Conectividade", Descricao = "x" });
        Assert.True(item.Ativo);
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            Vocabulario().AtualizarAsync(DecDominios.Lista.Temas, item.Id, new DecVocabularioForm { Nome = "planejamento e etp" }));
        Assert.Equal((int)ErrorCode.DecNomeRepetido, ex.Error.Code);
    }

    [Fact]
    public async Task EmUso_NaoApaga_Desativa()
    {
        await ProcessoAsync();
        var ex = await Assert.ThrowsAsync<ApiException>(() => Vocabulario().ExcluirAsync(DecDominios.Lista.Tecnologias, TecIa));
        Assert.Equal((int)ErrorCode.DecEmUso, ex.Error.Code);

        var desativado = await Vocabulario().AtualizarAsync(DecDominios.Lista.Tecnologias, TecIa,
            new DecVocabularioForm { Nome = "Inteligência Artificial", Ativo = false });
        Assert.False(desativado.Ativo);
        Assert.True(desativado.EmUso);
        Assert.DoesNotContain(await Vocabulario().AtivosAsync(), v => v.Id == TecIa);

        // Sem uso: apaga
        await Vocabulario().ExcluirAsync(DecDominios.Lista.Tecnologias, TecRedes);
        Assert.DoesNotContain((await Vocabulario().ObterAsync()).Tecnologias, t => t.Id == TecRedes);
    }

    [Fact]
    public async Task Desfecho_ExigeCategoria_EListaDesconhecidaEh404()
    {
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            Vocabulario().CriarAsync(DecDominios.Lista.Desfechos, new DecVocabularioForm { Nome = "Multa" }));
        Assert.Equal((int)ErrorCode.DecDadosInvalidos, ex.Error.Code);

        var ok = await Vocabulario().CriarAsync(DecDominios.Lista.Desfechos,
            new DecVocabularioForm { Nome = "Multa", Categoria = "SUSPENSAO", ContaComoSuspensao = false });
        Assert.Equal(DecDominios.Categoria.Suspensao, ok.Categoria);

        var lista = await Assert.ThrowsAsync<ApiException>(() => Vocabulario().CriarAsync("cores", new DecVocabularioForm { Nome = "Azul" }));
        Assert.Equal((int)ErrorCode.DecNaoEncontrado, lista.Error.Code);
    }

    [Fact]
    public async Task Descricao_SoEmTecnologiasETemas()
    {
        var tipo = await Vocabulario().CriarAsync(DecDominios.Lista.Tipos, new DecVocabularioForm { Nome = "Ata", Descricao = "ignorada" });
        Assert.Null(tipo.Descricao);
    }

    [Fact]
    public void Migration_CargaInicial_TemAsListasDoTaxonomiaJs()
    {
        // Por reflexão: o projeto de teste não referencia o EF Relational (versão diferente da do app)
        var sql = (string)typeof(Models.AppDbContext).Assembly.GetType("demanda_service.Migrations.DecDecisoesTic")!
            .GetField("VocabularioInicial")!.GetRawConstantValue()!;
        var linhas = Regex.Matches(sql, @"^\s*\('(\w+)', '((?:[^']|'')*)', '((?:[^']|'')*)'", RegexOptions.Multiline)
            .Select(m => (Lista: m.Groups[1].Value, Nome: m.Groups[2].Value.Replace("''", "'"), Normalizado: m.Groups[3].Value.Replace("''", "'")))
            .ToList();

        Assert.Equal(12, linhas.Count(l => l.Lista == DecDominios.Lista.Tecnologias));
        Assert.Equal(13, linhas.Count(l => l.Lista == DecDominios.Lista.Temas));
        Assert.Equal(7, linhas.Count(l => l.Lista == DecDominios.Lista.Tipos));
        Assert.Equal(13, linhas.Count(l => l.Lista == DecDominios.Lista.Desfechos));
        Assert.Equal(new[] { "TCDF", "PGDF" }, linhas.Where(l => l.Lista == DecDominios.Lista.Emissores).Select(l => l.Nome));
        // O nome normalizado escrito na migration é o do código (a unicidade depende disso)
        Assert.All(linhas, l => Assert.Equal(DecTexto.Normalizar(l.Nome), l.Normalizado));
        Assert.Equal("Inteligência Artificial", linhas.First(l => l.Lista == DecDominios.Lista.Tecnologias).Nome);
        Assert.Equal("Suspensão cautelar", linhas.First(l => l.Lista == DecDominios.Lista.Desfechos).Nome);

        // Categorias do item 5.9 do desenho
        Assert.Contains("('desfechos', 'Levantamento da suspensão', 'levantamento da suspensao', NULL, 3, TRUE, 'favoravel', TRUE)", sql);
        Assert.Contains("('desfechos', 'Representação procedente', 'representacao procedente', NULL, 9, TRUE, 'suspensao', FALSE)", sql);
        Assert.Contains("('desfechos', 'Diligência/audiência', 'diligencia/audiencia', NULL, 4, TRUE, 'providencia', FALSE)", sql);
        Assert.Contains("('desfechos', 'Orientação geral', 'orientacao geral', NULL, 13, TRUE, 'neutro', FALSE)", sql);
    }

    [Fact]
    public void Migration_NovasTecnologias_AdicionaMicrocomputadoresEEquipamentosDeEscritorio()
    {
        var tipo = typeof(Models.AppDbContext).Assembly.GetType("demanda_service.Migrations.DecTecnologiasMicrocomputadoresEquipamentos");
        Assert.NotNull(tipo);
        var sql = (string)tipo!.GetField("NovasTecnologias")!.GetRawConstantValue()!;
        Assert.Contains("'Microcomputadores', 'microcomputadores'", sql);
        Assert.Contains("'Equipamentos de escritório', 'equipamentos de escritorio'", sql);
        Assert.Contains("NOT EXISTS", sql);
        Assert.Contains("ordem >= 12", sql);
        Assert.Equal("equipamentos de escritorio", DecTexto.Normalizar("Equipamentos de escritório"));
        Assert.DoesNotContain("\u2014", sql);
        Assert.DoesNotContain("\u2013", sql);

        var down = (string)tipo.GetField("RemoverNovasTecnologias")!.GetRawConstantValue()!;
        Assert.Contains("'microcomputadores', 'equipamentos de escritorio'", down);
    }

    /// <summary>
    /// A carga inicial da migration contra o conteúdo REAL do taxonomia.js do índice antigo
    /// (cópia fiel em Fixtures): mesmos nomes, mesma ordem e mesmas descrições em cada lista
    /// (áreas = tecnologias, eixos = temas, tipos, desfechos).
    /// </summary>
    [Fact]
    public void Migration_CargaInicial_IgualAoTaxonomiaJsReal()
    {
        var sql = (string)typeof(Models.AppDbContext).Assembly.GetType("demanda_service.Migrations.DecDecisoesTic")!
            .GetField("VocabularioInicial")!.GetRawConstantValue()!;
        var semeado = Regex.Matches(sql, @"^\s*\('(\w+)', '((?:[^']|'')*)', '(?:[^']|'')*', (NULL|'((?:[^']|'')*)'), (\d+),", RegexOptions.Multiline)
            .Select(m => (Lista: m.Groups[1].Value, Nome: m.Groups[2].Value.Replace("''", "'"),
                Descricao: m.Groups[3].Value == "NULL" ? null : m.Groups[4].Value.Replace("''", "'"), Ordem: int.Parse(m.Groups[5].Value)))
            .ToList();

        var js = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "taxonomia.js"));
        var inicio = js.IndexOf('{', js.IndexOf("window.TAXONOMIA", StringComparison.Ordinal));
        var json = Regex.Replace(js[inicio..(js.LastIndexOf('}') + 1)], @"(?m)^(\s*)(areas|eixos|tipos|desfechos)\s*:", "$1\"$2\":");
        using var doc = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions { AllowTrailingCommas = true });
        var raiz = doc.RootElement;

        void ComDescricao(string chaveJs, string lista)
        {
            var esperado = raiz.GetProperty(chaveJs).EnumerateObject().Select(p => (p.Name, (string?)p.Value.GetString())).ToList();
            var obtido = semeado.Where(s => s.Lista == lista).OrderBy(s => s.Ordem).Select(s => (s.Nome, s.Descricao)).ToList();
            Assert.Equal(esperado, obtido);
        }
        void SoNomes(string chaveJs, string lista)
        {
            var esperado = raiz.GetProperty(chaveJs).EnumerateArray().Select(e => e.GetString()!).ToList();
            var obtido = semeado.Where(s => s.Lista == lista).OrderBy(s => s.Ordem).Select(s => s.Nome).ToList();
            Assert.Equal(esperado, obtido);
        }

        ComDescricao("areas", DecDominios.Lista.Tecnologias);
        ComDescricao("eixos", DecDominios.Lista.Temas);
        SoNomes("tipos", DecDominios.Lista.Tipos);
        SoNomes("desfechos", DecDominios.Lista.Desfechos);
        Assert.Equal(12 + 13 + 7 + 13, semeado.Count(s => s.Lista != DecDominios.Lista.Emissores));
    }
}
