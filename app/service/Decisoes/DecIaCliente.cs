using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace service.Decisoes;

/// <summary>Falha de rede, de tempo ou de HTTP na chamada à IA (conta como tentativa).</summary>
public sealed class DecIaFalhouException : Exception
{
    public DecIaFalhouException(string mensagem, Exception? interna = null) : base(mensagem, interna) { }
}

/// <summary>Resposta da IA: só o conteúdo (o raciocínio não é guardado nem registrado) e o modelo.</summary>
public sealed record DecIaResposta(string Conteudo, string Modelo);

/// <summary>Chamada à IA (trocável nos testes).</summary>
public interface IDecIaCliente
{
    Task<DecIaResposta> PedirAsync(string sistema, string usuario, CancellationToken ct);
}

/// <summary>
/// Cliente da IA pelo formato da OpenAI (<c>POST {UrlBase}chat/completions</c>, Bearer), com o
/// HttpClient nomeado <see cref="NomeHttpClient"/> e sem SDK. Pede saída em JSON
/// (<c>response_format: json_object</c>), manda <c>max_tokens</c> e o raciocínio da DeepSeek
/// (<c>thinking</c>) conforme a configuração, e usa só o <c>content</c> da resposta: o
/// <c>reasoning_content</c> é ignorado. Nunca registra o texto do documento.
/// </summary>
public sealed class DecIaCliente : IDecIaCliente
{
    public const string NomeHttpClient = "decisoes-ia";

    private readonly IHttpClientFactory _fabrica;
    private readonly IOptionsMonitor<DecOpcoes> _opcoes;

    public DecIaCliente(IHttpClientFactory fabrica, IOptionsMonitor<DecOpcoes> opcoes)
    {
        _fabrica = fabrica;
        _opcoes = opcoes;
    }

    /// <summary>Endereço da chamada: a base com barra no fim, mais "chat/completions".</summary>
    public static Uri Endereco(string urlBase) =>
        new(new Uri(urlBase.Trim().TrimEnd('/') + "/"), "chat/completions");

    /// <summary>Corpo do pedido (público para o teste conferir o formato).</summary>
    public static JsonObject Corpo(DecOpcoesIa ia, string sistema, string usuario)
    {
        var corpo = new JsonObject
        {
            ["model"] = ia.Modelo,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = sistema },
                new JsonObject { ["role"] = "user", ["content"] = usuario }
            },
            ["response_format"] = new JsonObject { ["type"] = "json_object" },
            ["max_tokens"] = ia.MaxTokensResposta,
            ["stream"] = false
        };

        var raciocinio = (ia.Raciocinio ?? string.Empty).Trim().ToLowerInvariant();
        if (raciocinio == "ligado")
            corpo["thinking"] = new JsonObject { ["type"] = "enabled" };
        else if (raciocinio == "desligado")
            corpo["thinking"] = new JsonObject { ["type"] = "disabled" };
        return corpo;
    }

    public async Task<DecIaResposta> PedirAsync(string sistema, string usuario, CancellationToken ct)
    {
        var ia = _opcoes.CurrentValue.Ia;
        if (!ia.Configurada) throw new DecIaFalhouException("A leitura pela IA não está configurada.");

        using var tempo = CancellationTokenSource.CreateLinkedTokenSource(ct);
        tempo.CancelAfter(TimeSpan.FromSeconds(Math.Max(10, ia.TempoLimiteSegundos)));

        var cliente = _fabrica.CreateClient(NomeHttpClient);
        using var pedido = new HttpRequestMessage(HttpMethod.Post, Endereco(ia.UrlBase!))
        {
            Content = new StringContent(Corpo(ia, sistema, usuario).ToJsonString(), Encoding.UTF8, "application/json")
        };
        pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ia.Chave!.Trim());

        HttpResponseMessage resposta;
        string corpo;
        try
        {
            resposta = await cliente.SendAsync(pedido, tempo.Token);
            corpo = await resposta.Content.ReadAsStringAsync(tempo.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new DecIaFalhouException($"A IA não respondeu em {ia.TempoLimiteSegundos} segundos.");
        }
        catch (HttpRequestException ex)
        {
            throw new DecIaFalhouException("Não foi possível falar com o serviço de IA.", ex);
        }

        using (resposta)
        {
            if (!resposta.IsSuccessStatusCode)
                // O corpo do erro do provedor não entra na mensagem (pode ecoar o pedido)
                throw new DecIaFalhouException($"O serviço de IA respondeu com erro (HTTP {(int)resposta.StatusCode}).");
        }

        try
        {
            using var doc = JsonDocument.Parse(corpo);
            var raiz = doc.RootElement;
            var modelo = raiz.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String
                ? m.GetString()! : ia.Modelo ?? string.Empty;
            var escolha = raiz.GetProperty("choices")[0];
            var conteudo = escolha.GetProperty("message").TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String
                ? c.GetString() ?? string.Empty : string.Empty;
            var motivo = escolha.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            if (motivo == "length")
                throw new DecRespostaIaInvalidaException("A resposta da IA foi cortada pelo limite de tamanho (MaxTokensResposta).");
            return new DecIaResposta(conteudo, modelo);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new DecRespostaIaInvalidaException("O serviço de IA devolveu uma resposta fora do formato esperado.");
        }
    }
}
