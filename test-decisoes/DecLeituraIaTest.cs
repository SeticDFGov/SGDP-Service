using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Models.Decisoes;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Validação da resposta da IA, recorte do texto, prompt e o cliente HTTP.</summary>
public class DecLeituraIaTest
{
    private static readonly List<DecVocabulario> Ativos = new()
    {
        V(1, DecDominios.Lista.Tecnologias, "Inteligência Artificial"),
        V(2, DecDominios.Lista.Temas, "Planejamento e ETP"),
        V(3, DecDominios.Lista.Tipos, "Decisão"),
        V(4, DecDominios.Lista.Desfechos, "Suspensão cautelar"),
        V(5, DecDominios.Lista.Emissores, "TCDF")
    };

    private static DecVocabulario V(long id, string lista, string nome) =>
        new() { Id = id, Lista = lista, Nome = nome, NomeNormalizado = DecTexto.Normalizar(nome), Ativo = true };

    [Fact]
    public void Validar_TermosForaDoVocabulario_FicamAParte()
    {
        var json = """
        { "emissor": "tcdf", "areas": ["inteligencia artificial", "Blockchain"], "eixos": ["Planejamento e ETP", "Governança"],
          "tipo": "Ata", "desfechos": ["Suspensão cautelar", "Multa"], "data": "2026-06-26", "resumo": "Resumo." }
        """;
        var (s, fora) = DecLeituraIa.Validar(json, Ativos);

        Assert.Equal(5, s.EmissorId);
        Assert.Equal(new long[] { 1 }, s.TecnologiaIds);
        Assert.Equal(new long[] { 2 }, s.TemaIds);
        Assert.Null(s.TipoId);
        Assert.Equal(new long[] { 4 }, s.DesfechoIds);
        Assert.Equal(new DateOnly(2026, 6, 26), s.Data);
        Assert.Contains("Tecnologia: Blockchain", fora);
        Assert.Contains("Tema: Governança", fora);
        Assert.Contains("Tipo: Ata", fora);
        Assert.Contains("Desfecho: Multa", fora);
    }

    [Theory]
    [InlineData("26/06/2026")]
    [InlineData("2026-13-01")]
    [InlineData("junho de 2026")]
    public void Validar_DataForaDoFormato_ViraNulo(string data)
    {
        var (s, _) = DecLeituraIa.Validar($$"""{ "data": "{{data}}" }""", Ativos);
        Assert.Null(s.Data);
    }

    [Fact]
    public void Validar_AparaTamanhos_EPontosAteSeis()
    {
        var pontos = string.Join(",", Enumerable.Range(1, 9).Select(i => $"\"ponto {i} {new string('x', 600)}\""));
        var (s, _) = DecLeituraIa.Validar($$"""{ "resumo": "{{new string('r', 5000)}}", "pontos": [{{pontos}}] }""", Ativos);
        Assert.Equal(DecLeituraIa.MaxPontos, s.Pontos.Count);
        Assert.All(s.Pontos, p => Assert.True(p.Length <= 500));
        Assert.True(s.Resumo!.Length <= 2000);
    }

    [Fact]
    public void Validar_AceitaJsonEntreCercas()
    {
        var (s, _) = DecLeituraIa.Validar("```json\n{ \"resumo\": \"Ok.\" }\n```", Ativos);
        Assert.Equal("Ok.", s.Resumo);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n  ")]
    [InlineData("não é json")]
    public void Validar_RespostaEmBrancoOuSemJson_EhInvalida(string conteudo)
    {
        Assert.Throws<DecRespostaIaInvalidaException>(() => DecLeituraIa.Validar(conteudo, Ativos));
    }

    [Fact]
    public void Validar_ValorEstimadoEIndicios()
    {
        var (s, _) = DecLeituraIa.Validar("""{ "valor_estimado": "R$ 1.234,56", "indicios_sigilo": ["valor sigiloso na página 3"] }""", Ativos);
        Assert.Equal(1234.56m, s.ValorEstimado);
        Assert.Single(s.IndiciosSigilo);
    }

    [Fact]
    public void Recortar_TextoGrande_ComecoEFim()
    {
        var texto = "INICIO" + new string('a', 10000) + "FIM";
        var (enviado, parcial) = DecLeituraIa.Recortar(texto, 2000);
        Assert.True(parcial);
        Assert.StartsWith("INICIO", enviado);
        Assert.EndsWith("FIM", enviado);
        Assert.True(enviado.Length < 2200);

        var (inteiro, parcial2) = DecLeituraIa.Recortar("curto", 2000);
        Assert.False(parcial2);
        Assert.Equal("curto", inteiro);
    }

    [Fact]
    public void Prompt_PedeJson_ComExemplo_EOVocabularioAtivo()
    {
        var sistema = DecLeituraIa.PromptSistema(Ativos);
        Assert.Contains("json", sistema);
        Assert.Contains("Inteligência Artificial", sistema);
        Assert.Contains("Planejamento e ETP", sistema);
        Assert.Contains("\"resumo\"", sistema);
        Assert.DoesNotContain("\u2014", sistema);
        Assert.DoesNotContain("\u2013", sistema);
    }

    // ── Cliente HTTP ──

    [Theory]
    [InlineData("ligado", "enabled")]
    [InlineData("desligado", "disabled")]
    [InlineData("", null)]
    public void Corpo_Raciocinio_MaxTokens_EJson(string raciocinio, string? tipo)
    {
        var ia = new DecOpcoesIa { Modelo = "deepseek-flash", MaxTokensResposta = 32000, Raciocinio = raciocinio };
        var corpo = DecIaCliente.Corpo(ia, "s", "u");
        Assert.Equal("deepseek-flash", (string?)corpo["model"]);
        Assert.Equal(32000, (int)corpo["max_tokens"]!);
        Assert.Equal("json_object", (string?)corpo["response_format"]!["type"]);
        Assert.Null(corpo["temperature"]);
        if (tipo == null) Assert.False(corpo.ContainsKey("thinking"));
        else Assert.Equal(tipo, (string?)corpo["thinking"]!["type"]);
    }

    [Theory]
    [InlineData("https://api.deepseek.com/", "https://api.deepseek.com/chat/completions")]
    [InlineData("https://api.deepseek.com", "https://api.deepseek.com/chat/completions")]
    [InlineData("http://localhost:5199/litellm", "http://localhost:5199/litellm/chat/completions")]
    public void Endereco_SemV1(string baseUrl, string esperado)
    {
        Assert.Equal(esperado, DecIaCliente.Endereco(baseUrl).ToString());
    }

    private sealed class Manipulador : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Corpo { get; set; } = "{}";
        public HttpRequestMessage? Ultimo { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Ultimo = request;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Corpo, Encoding.UTF8, "application/json") });
        }
    }

    private static (DecIaCliente, Manipulador) Cliente()
    {
        var m = new Manipulador();
        var servicos = new ServiceCollection();
        servicos.AddHttpClient(DecIaCliente.NomeHttpClient).ConfigurePrimaryHttpMessageHandler(() => m);
        var fabrica = servicos.BuildServiceProvider().GetRequiredService<IHttpClientFactory>();
        var opcoes = new OpcoesFixas();
        opcoes.CurrentValue.Ia = new DecOpcoesIa { UrlBase = "http://ia.local/", Chave = "chave-teste", Modelo = "deepseek-flash" };
        return (new DecIaCliente(fabrica, opcoes), m);
    }

    [Fact]
    public async Task Cliente_UsaSoOContent_IgnoraOReasoning()
    {
        var (cliente, m) = Cliente();
        m.Corpo = """{"model":"deepseek-flash","choices":[{"finish_reason":"stop","message":{"content":"{\"resumo\":\"x\"}","reasoning_content":"pensamento secreto"}}]}""";
        var r = await cliente.PedirAsync("s", "u", CancellationToken.None);
        Assert.Equal("{\"resumo\":\"x\"}", r.Conteudo);
        Assert.DoesNotContain("pensamento", r.Conteudo);
        Assert.Equal("http://ia.local/chat/completions", m.Ultimo!.RequestUri!.ToString());
        Assert.Equal("Bearer", m.Ultimo.Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task Cliente_ConteudoEmBranco_FalhaNaValidacao()
    {
        var (cliente, m) = Cliente();
        m.Corpo = """{"choices":[{"finish_reason":"stop","message":{"content":"   "}}]}""";
        var r = await cliente.PedirAsync("s", "u", CancellationToken.None);
        Assert.Throws<DecRespostaIaInvalidaException>(() => DecLeituraIa.Validar(r.Conteudo, Ativos));
    }

    [Fact]
    public async Task Cliente_CortadoPeloLimite_EhInvalido()
    {
        var (cliente, m) = Cliente();
        m.Corpo = """{"choices":[{"finish_reason":"length","message":{"content":"{\"res"}}]}""";
        await Assert.ThrowsAsync<DecRespostaIaInvalidaException>(() => cliente.PedirAsync("s", "u", CancellationToken.None));
    }

    [Fact]
    public async Task Cliente_ErroHttp_NaoEcoaOCorpo()
    {
        var (cliente, m) = Cliente();
        m.Status = HttpStatusCode.InternalServerError;
        m.Corpo = "texto do documento ecoado";
        var ex = await Assert.ThrowsAsync<DecIaFalhouException>(() => cliente.PedirAsync("s", "u", CancellationToken.None));
        Assert.Contains("500", ex.Message);
        Assert.DoesNotContain("ecoado", ex.Message);
    }
}
