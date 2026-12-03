using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace service.Decisoes;

/// <summary>Extração do texto do PDF (trocável nos testes).</summary>
public interface IDecExtratorPdf
{
    /// <summary>
    /// Texto do PDF inteiro, página a página. Lança se o PDF não abre, e
    /// <see cref="DecExtracaoLimiteException"/> quando passa do teto de páginas ou de
    /// caracteres. O token é conferido entre as páginas (o tempo limite da fila).
    /// </summary>
    string Extrair(byte[] pdf, int maxPaginas, long maxCaracteres, CancellationToken ct);
}

/// <summary>O PDF passou do teto de páginas ou de caracteres da extração (falha definitiva).</summary>
public sealed class DecExtracaoLimiteException : Exception
{
    public DecExtracaoLimiteException(string mensagem) : base(mensagem) { }

    public static DecExtracaoLimiteException Paginas(int paginas, int maximo) =>
        new($"O PDF tem {paginas} páginas, acima do limite de {maximo} da leitura automática. Preencha o formulário à mão olhando o PDF.");

    public static DecExtracaoLimiteException Caracteres(long maximo) =>
        new($"O texto do PDF passou de {maximo.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"))} caracteres, acima do que a leitura automática aceita. Preencha o formulário à mão olhando o PDF.");
}

/// <summary>
/// Extração com o PdfPig (pacote "PdfPig", licença Apache 2.0), sem OCR: PDF digitalizado
/// devolve texto vazio ou quase vazio, e o documento vai para sem_texto.
/// </summary>
public sealed class DecExtratorPdf : IDecExtratorPdf
{
    public string Extrair(byte[] pdf, int maxPaginas, long maxCaracteres, CancellationToken ct)
    {
        using var documento = PdfDocument.Open(pdf);
        if (documento.NumberOfPages > maxPaginas)
            throw DecExtracaoLimiteException.Paginas(documento.NumberOfPages, maxPaginas);
        var sb = new StringBuilder();
        foreach (var pagina in documento.GetPages())
        {
            ct.ThrowIfCancellationRequested();
            // A ordem do conteúdo da página (com as quebras de linha), melhor que page.Text,
            // que junta as palavras sem espaço em alguns PDFs
            sb.AppendLine(ContentOrderTextExtractor.GetText(pagina));
            if (sb.Length > maxCaracteres) throw DecExtracaoLimiteException.Caracteres(maxCaracteres);
        }
        return sb.ToString();
    }

    /// <summary>Menos que isso de letras e números: PDF sem texto (digitalizado).</summary>
    public const int MinimoLetrasEDigitos = 100;

    public static bool SemTexto(string? texto) =>
        string.IsNullOrEmpty(texto) || texto.Count(char.IsLetterOrDigit) < MinimoLetrasEDigitos;

    /// <summary>Assinatura de PDF no começo do arquivo (pode haver lixo antes, até 1 KB).</summary>
    public static bool TemAssinaturaPdf(byte[] conteudo)
    {
        var limite = Math.Min(conteudo.Length - 4, 1024);
        for (var i = 0; i <= limite; i++)
        {
            if (conteudo[i] == (byte)'%' && conteudo[i + 1] == (byte)'P' && conteudo[i + 2] == (byte)'D' && conteudo[i + 3] == (byte)'F')
                return true;
        }
        return false;
    }
}
