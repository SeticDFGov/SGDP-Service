using System.Text.Json;
using api.Decisoes;
using service;
using service.Decisoes;

namespace test.decisoes;

/// <summary>
/// Envio sem limite diário (remoção de 2026-12-22): a pessoa pode enviar quantos PDFs quiser
/// no mesmo dia; o que continua limitando é o lote de até 10 arquivos por envio.
/// </summary>
public class DecEnvioSemLimiteDiarioTest : DecTestBase
{
    private static DecArquivoEnviado[] Lote(string prefixo, int n) =>
        Enumerable.Range(1, n).Select(i => Arquivo($"{prefixo}{i}.pdf")).ToArray();

    [Fact]
    public async Task MesmoDia_MaisDeTresEnvios_TodosAceitos_SemContador()
    {
        var r1 = await Documentos().EnviarAsync(Lote("a", 3), Confirmado, Email);
        var r2 = await Documentos().EnviarAsync(Lote("b", 4), Confirmado, Email);
        var r3 = await Documentos().EnviarAsync(Lote("c", 5), Confirmado, Email);

        Assert.All(r1.Concat(r2).Concat(r3), r => Assert.Equal(DecEnvioResultado.Aceito, r.Resultado));
        Assert.Equal(12, Context.DecDocumentos.Count());
        Assert.Empty(Context.DecEnviosDiarios);
    }

    [Fact]
    public async Task LoteDeDez_Aceito_EMaisDeDezRecusado()
    {
        var r = await Documentos().EnviarAsync(Lote("a", 10), Confirmado, Email);
        Assert.All(r, x => Assert.Equal(DecEnvioResultado.Aceito, x.Resultado));

        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().EnviarAsync(Lote("b", 11), Confirmado, Email));
        Assert.Equal((int)ErrorCode.DecArquivoInvalido, ex.Error.Code);
        Assert.Contains("até 10 arquivos", ex.Message);
        Assert.Equal(10, Context.DecDocumentos.Count());
    }

    [Fact]
    public async Task DuplicadoERecusado_ContinuamValendo_SemBloquearOsDemais()
    {
        await EnviarAsync("a.pdf");
        var r = await Documentos().EnviarAsync(new[]
        {
            Arquivo("a.pdf"),
            new DecArquivoEnviado("x.docx", 3, PdfFalso("x")),
            Arquivo("b.pdf")
        }, Confirmado, Email);

        Assert.Equal(new[] { "duplicado", "recusado", "aceito" }, r.Select(x => x.Resultado));
        Assert.Equal(2, Context.DecDocumentos.Count());
    }

    [Fact]
    public async Task Situacao_NaoExpoeMaisCamposDeLimite()
    {
        var s = await Documentos().SituacaoAsync();
        var json = JsonSerializer.Serialize(s, new JsonSerializerOptions { PropertyNamingPolicy = null });
        Assert.DoesNotContain("LimiteDiario", json);
        Assert.DoesNotContain("EnviosHoje", json);
        Assert.DoesNotContain("EnviosRestantesHoje", json);
        Assert.Equal(new[] { "IaConfigurada", "Modelo", "PaginaPublicaAtualizadaEm" },
            s.GetType().GetProperties().Select(p => p.Name).OrderBy(n => n));
    }
}
