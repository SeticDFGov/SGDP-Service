using service.Decisoes;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace test.decisoes;

/// <summary>Extração real com o PdfPig, sobre um PDF montado no teste.</summary>
public class DecExtratorPdfTest
{
    private static byte[] Pdf(params string[] linhas)
    {
        var builder = new PdfDocumentBuilder();
        var pagina = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
        var fonte = builder.AddStandard14Font(Standard14Font.Helvetica);
        var y = 800;
        foreach (var linha in linhas)
        {
            pagina.AddText(linha, 10, new UglyToad.PdfPig.Core.PdfPoint(40, y), fonte);
            y -= 14;
        }
        return builder.Build();
    }

    [Fact]
    public void ExtraiOTexto_EAchaONumeroDoProcesso()
    {
        var bytes = Pdf("TRIBUNAL DE CONTAS DO DISTRITO FEDERAL", "PROCESSO 00600-00006975/2026-11-e",
            "Decisao sobre o pregao eletronico do DETRAN com determinacoes ao orgao.");
        Assert.True(DecExtratorPdf.TemAssinaturaPdf(bytes));
        var texto = new DecExtratorPdf().Extrair(bytes, 1000, 800000, default);
        Assert.Contains("TRIBUNAL DE CONTAS", texto);
        Assert.Equal("00600-00006975/2026-11-e", DecTexto.AcharNumeroProcesso(texto));
        Assert.False(DecExtratorPdf.SemTexto(texto));
    }

    [Fact]
    public void PaginaSemTexto_EhSemTexto()
    {
        var texto = new DecExtratorPdf().Extrair(Pdf(), 1000, 800000, default);
        Assert.True(DecExtratorPdf.SemTexto(texto));
    }

    [Fact]
    public void ArquivoQuebrado_Lanca()
    {
        Assert.ThrowsAny<Exception>(() => new DecExtratorPdf().Extrair(System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 lixo"), 1000, 800000, default));
    }
}
