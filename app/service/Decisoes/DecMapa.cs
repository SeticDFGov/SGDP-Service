using System.Text.Json;
using api.Decisoes;
using Models.Decisoes;

namespace service.Decisoes;

/// <summary>Conversões comuns do módulo (listas em jsonb e respostas).</summary>
public static class DecMapa
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = null };

    public static List<string> Lista(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<string>();
        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, Json) ?? new List<string>();
        }
        catch (JsonException)
        {
            return new List<string>();
        }
    }

    public static string Lista(IEnumerable<string> itens) => JsonSerializer.Serialize(itens.ToList(), Json);

    public static DecSugestaoIa? Sugestao(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<DecSugestaoIa>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Sugestao(DecSugestaoIa sugestao) => JsonSerializer.Serialize(sugestao, Json);

    public static DecDocumentoResumo Resumo(DecDocumento d, DecProcesso? processo) => Preencher(new DecDocumentoResumo(), d, processo);

    public static T Preencher<T>(T r, DecDocumento d, DecProcesso? processo) where T : DecDocumentoResumo
    {
        r.Id = d.Id;
        r.NomeArquivo = d.NomeArquivo;
        r.Situacao = d.Situacao;
        r.Mensagem = d.Mensagem;
        r.ProcessoId = d.ProcessoId;
        r.ProcessoNumero = processo?.Numero;
        r.OrgaoSigla = processo?.OrgaoSigla;
        r.Tipo = d.Tipo?.Nome;
        r.Numero = d.Numero;
        r.Data = d.Data;
        r.EnviadoPor = d.EnviadoPor;
        r.EnviadoEm = d.EnviadoEm;
        r.AtualizadoEm = d.AtualizadoEm;
        return r;
    }
}
