namespace service.Decisoes;

/// <summary>
/// Configuração do módulo (seção "Decisoes" do appsettings, mais as variáveis de ambiente
/// do Secret do Kubernetes: Decisoes__Ia__UrlBase, Decisoes__Ia__Modelo e
/// Decisoes__Ia__Chave). A chave nunca fica em arquivo do repositório.
/// </summary>
public sealed class DecOpcoes
{
    public const string Secao = "Decisoes";

    public DecOpcoesIa Ia { get; set; } = new();

    public DecOpcoesFila Fila { get; set; } = new();

    public DecOpcoesEnvio Envio { get; set; } = new();

    public DecOpcoesExtracao Extracao { get; set; } = new();

    public DecOpcoesPublico Publico { get; set; } = new();
}

public sealed class DecOpcoesIa
{
    // Endereço da API no formato da OpenAI; o cliente chama {UrlBase}chat/completions
    // (ex.: https://api.deepseek.com/ ou o endereço do LiteLLM)
    public string? UrlBase { get; set; }

    // Segredo (Bearer)
    public string? Chave { get; set; }

    // Nome do modelo na API (ex.: deepseek-flash)
    public string? Modelo { get; set; }

    // Texto acima disso vai em parte (o começo e o fim), com leitura parcial
    public int LimiteCaracteres { get; set; } = 400000;

    // max_tokens da resposta (o raciocínio conta dentro dele)
    public int MaxTokensResposta { get; set; } = 32000;

    public int TempoLimiteSegundos { get; set; } = 300;

    // "ligado" (padrão): thinking enabled; "desligado": disabled; vazio: o campo não vai
    public string? Raciocinio { get; set; } = "ligado";

    /// <summary>Sem endereço ou sem chave, a leitura pela IA fica desligada.</summary>
    public bool Configurada => !string.IsNullOrWhiteSpace(UrlBase) && !string.IsNullOrWhiteSpace(Chave);
}

public sealed class DecOpcoesFila
{
    // Intervalo entre as consultas à fila quando ela está vazia
    public int IntervaloSegundos { get; set; } = 5;
}

public sealed class DecOpcoesEnvio
{
    // PDFs aceitos por pessoa por dia de Brasília (vale para todos, inclusive o admin)
    public int LimiteDiarioPorPessoa { get; set; } = 3;
}

public sealed class DecOpcoesExtracao
{
    // Tempo máximo da extração do texto de um PDF; passou, o documento vai a "falhou" de vez
    public int TempoLimiteSegundos { get; set; } = 60;

    // PDF com mais páginas que isto não é lido (vai a "falhou" de vez)
    public int MaxPaginas { get; set; } = 1000;
}

public sealed class DecOpcoesPublico
{
    // PDFs da página pública saindo ao mesmo tempo (todas as pessoas juntas)
    public int DownloadsSimultaneos { get; set; } = 8;

    // Pedidos que esperam vaga; acima disso, 429
    public int FilaDownloads { get; set; } = 16;
}
