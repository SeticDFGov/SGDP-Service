using System.Text.Json;
using System.Text.RegularExpressions;
using api.Decisoes;

namespace service.Decisoes;

/// <summary>
/// Regras do resumo detalhado (as seis seções que a página pública mostra no botão de cada
/// decisão): limites, normalização e a gravação em jsonb.
/// </summary>
public static class DecDetalheRegras
{
    public const int TamanhoTexto = 4000;
    public const int TamanhoItem = 1000;
    public const int MaxDeterminacoes = 8;
    public const int MaxLicoes = 4;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    /// <summary>
    /// Apara os textos, tira os itens vazios e confere os limites (400 DecDadosInvalidos).
    /// Devolve nulo quando não sobra nada.
    /// </summary>
    public static DecDetalhe? Normalizar(DecDetalhe? detalhe)
    {
        if (detalhe == null) return null;
        var r = new DecDetalhe
        {
            Contexto = Texto(detalhe.Contexto, "O contexto"),
            AnaliseTecnica = Texto(detalhe.AnaliseTecnica, "A análise da área técnica"),
            RelatorioVoto = Texto(detalhe.RelatorioVoto, "O relatório e voto"),
            DecisaoFinal = Texto(detalhe.DecisaoFinal, "O que foi decidido"),
            Determinacoes = Itens(detalhe.Determinacoes, MaxDeterminacoes, "determinações e recomendações"),
            Licoes = Itens(detalhe.Licoes, MaxLicoes, "lições")
        };
        return Vazio(r) ? null : r;
    }

    public static bool Vazio(DecDetalhe d) =>
        d.Contexto == null && d.AnaliseTecnica == null && d.RelatorioVoto == null && d.DecisaoFinal == null
        && d.Determinacoes.Count == 0 && d.Licoes.Count == 0;

    public static string? Gravar(DecDetalhe? detalhe) => detalhe == null ? null : JsonSerializer.Serialize(detalhe, Json);

    public static DecDetalhe? Ler(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<DecDetalhe>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Texto(string? valor, string nome)
    {
        var v = string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
        if (v?.Length > TamanhoTexto)
            throw new ApiException(ErrorCode.DecDadosInvalidos, $"{nome} tem até {TamanhoTexto} caracteres.");
        return v;
    }

    private static List<string> Itens(List<string>? itens, int maximo, string nome)
    {
        var lista = (itens ?? new List<string>()).Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).ToList();
        if (lista.Count > maximo)
            throw new ApiException(ErrorCode.DecDadosInvalidos, $"Use até {maximo} {nome}.");
        if (lista.Any(i => i.Length > TamanhoItem))
            throw new ApiException(ErrorCode.DecDadosInvalidos, $"Cada item de {nome} tem até {TamanhoItem} caracteres.");
        return lista;
    }
}

/// <summary>
/// Texto que vai para a página pública: o número do processo e os valores em reais escritos no
/// texto saem trocados (a página não divulga nenhum dos dois, pedidos de 2026-12-04 e 2026-12-07).
/// </summary>
public static class DecTextoPublico
{
    public const string ProcessoOmitido = "[processo omitido]";
    public const string ValorOmitido = "[valor omitido]";

    // Número de processo do TCDF e do SEI (00600-00006975/2026-14, com o -e opcional)
    private static readonly Regex Processo = new(@"\b\d{5}-\d{8}/\d{4}-\d{2}(?:-e)?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    // R$ 14.289.190,00 · R$14 milhões · R$ 1,5 bilhão
    private static readonly Regex Valor = new(@"R\$\s*\d[\d.]*(?:,\d+)?(?:\s*(?:milh(?:ão|ões)|bilh(?:ão|ões)|mil)\b)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static string? Sanear(string? texto) =>
        texto == null ? null : Valor.Replace(Processo.Replace(texto, ProcessoOmitido), ValorOmitido);

    public static DecDetalhe? Sanear(DecDetalhe? d) => d == null ? null : new DecDetalhe
    {
        Contexto = Sanear(d.Contexto),
        AnaliseTecnica = Sanear(d.AnaliseTecnica),
        RelatorioVoto = Sanear(d.RelatorioVoto),
        DecisaoFinal = Sanear(d.DecisaoFinal),
        Determinacoes = d.Determinacoes.Select(i => Sanear(i)!).ToList(),
        Licoes = d.Licoes.Select(i => Sanear(i)!).ToList()
    };
}
