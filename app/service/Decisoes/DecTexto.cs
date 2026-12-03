using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace service.Decisoes;

/// <summary>
/// Apoio de texto do módulo Decisões de TIC: normalização (sem acento, sem caixa, espaços
/// comprimidos), número de processo achado no texto e saneamento do nome do arquivo.
/// Funções puras, testáveis.
/// </summary>
public static class DecTexto
{
    /// <summary>Sem acento, em minúsculas e com os espaços comprimidos (nomes do vocabulário, busca).</summary>
    public static string Normalizar(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return string.Empty;
        var decomposto = texto.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposto.Length);
        var espaco = false;
        foreach (var c in decomposto)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsWhiteSpace(c))
            {
                espaco = sb.Length > 0;
                continue;
            }
            if (espaco) sb.Append(' ');
            espaco = false;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// <summary>Número do processo sem espaços e em minúsculas: a chave única do processo.</summary>
    public static string NormalizarNumero(string? numero) =>
        new string((numero ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();

    /// <summary>
    /// Só os dígitos do número (o sufixo "-e" do TCDF e a pontuação não contam): é como o
    /// número achado no texto casa com o processo cadastrado.
    /// </summary>
    public static string DigitosDoNumero(string? numero) =>
        new string((numero ?? string.Empty).Where(char.IsDigit).ToArray());

    // TCDF 00600-00006975/2026-11-e e PGDF 00060-00454657/2023-74 (o mesmo desenho, o "-e"
    // só no TCDF); o texto extraído do PDF às vezes quebra a linha ou põe espaço no meio
    private static readonly Regex NumeroProcesso = new(
        @"(?<![\d])(\d{5})\s?-\s?(\d{8})\s?/\s?(\d{4})\s?-\s?(\d{2})(?:\s?-\s?(e)(?![a-z]))?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    /// <summary>
    /// Número de processo do próprio documento, no formato canônico: o que tem mais peso,
    /// contando 3 para cada ocorrência com o rótulo "Processo"/"Proc" logo antes (cabeçalho e
    /// rodapé de cada página) e 1 para as demais (processos citados de passagem). Empate: o
    /// que aparece primeiro. Nulo quando não há nenhum.
    /// </summary>
    public static string? AcharNumeroProcesso(string? texto)
    {
        if (string.IsNullOrEmpty(texto)) return null;
        var pesos = new Dictionary<string, (int Peso, int Primeira, string Canonico)>();
        try
        {
            var posicao = 0;
            foreach (Match m in NumeroProcesso.Matches(texto))
            {
                var digitos = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value + m.Groups[4].Value;
                var canonico = $"{m.Groups[1].Value}-{m.Groups[2].Value}/{m.Groups[3].Value}-{m.Groups[4].Value}"
                    + (m.Groups[5].Success ? "-e" : string.Empty);
                var antes = texto.Substring(Math.Max(0, m.Index - 25), Math.Min(25, m.Index)).ToLowerInvariant();
                var peso = antes.Contains("proc") ? 3 : 1;
                if (pesos.TryGetValue(digitos, out var atual))
                    // O formato com "-e" prevalece (é o número completo do TCDF)
                    pesos[digitos] = (atual.Peso + peso, atual.Primeira,
                        canonico.Length > atual.Canonico.Length ? canonico : atual.Canonico);
                else
                    pesos[digitos] = (peso, posicao++, canonico);
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // Texto patológico: fica sem sugestão de processo
        }

        return pesos.Values
            .OrderByDescending(v => v.Peso)
            .ThenBy(v => v.Primeira)
            .Select(v => v.Canonico)
            .FirstOrDefault();
    }

    /// <summary>
    /// Nome original do arquivo só para exibição e para o Content-Disposition: sem caminho,
    /// sem caracteres de controle e com até 255 caracteres, preservando a extensão.
    /// </summary>
    public static string SanearNomeArquivo(string? nome)
    {
        var limpo = Path.GetFileName((nome ?? string.Empty).Replace('\\', '/').Split('/').Last());
        limpo = new string(limpo.Where(c => !char.IsControl(c)).ToArray()).Trim().Normalize(System.Text.NormalizationForm.FormC);
        if (string.IsNullOrEmpty(limpo) || limpo is "." or "..") limpo = "documento.pdf";
        const int limite = 255;
        if (limpo.Length > limite)
        {
            var extensao = Path.GetExtension(limpo);
            if (extensao.Length > 10) extensao = string.Empty;
            limpo = limpo[..(limite - extensao.Length)] + extensao;
        }
        return limpo;
    }

    /// <summary>Apara e corta no tamanho; vazio vira nulo.</summary>
    public static string? Aparar(string? texto, int limite)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var t = texto.Trim();
        return t.Length <= limite ? t : t[..limite].TrimEnd();
    }
}
