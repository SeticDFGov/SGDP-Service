using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using service.Decisoes;

namespace test.decisoes;

/// <summary>
/// Limite diário de envio (pedido do usuário): 3 PDFs aceitos por pessoa por dia de Brasília,
/// configurável. Só o aceito conta; duplicado, recusado, importação e "ler de novo" não; excluir
/// não devolve a vaga. No PostgreSQL a linha do contador fica travada (FOR UPDATE) durante o
/// lote; aqui (InMemory, sem transação) a garantia é o token de concorrência do contador.
/// </summary>
public class DecLimiteDiarioTest : DecTestBase
{
    // 10h de Brasília (13h UTC)
    private static readonly DateTime Manha = new(2026, 12, 3, 13, 0, 0, DateTimeKind.Utc);

    private DecDocumentoService Servico(DateTime agora, AppDbContextFabrica? c = null)
    {
        var s = Documentos(c?.Contexto);
        s.Agora = () => agora;
        return s;
    }

    public sealed record AppDbContextFabrica(Models.AppDbContext Contexto);

    private static DecArquivoEnviado[] Lote(string prefixo, int n) =>
        Enumerable.Range(1, n).Select(i => Arquivo($"{prefixo}{i}.pdf")).ToArray();

    [Fact]
    public async Task LimiteExato_TresAceitos_OQuartoRecusadoComAMensagem()
    {
        var r1 = await Servico(Manha).EnviarAsync(Lote("a", 3), Confirmado, Email);
        Assert.All(r1, r => Assert.Equal(DecEnvioResultado.Aceito, r.Resultado));

        var r2 = await Servico(Manha).EnviarAsync(Lote("b", 1), Confirmado, Email);
        Assert.Equal(DecEnvioResultado.Recusado, r2[0].Resultado);
        Assert.Equal("Limite de 3 PDFs por dia atingido. Envie os demais amanhã.", r2[0].Mensagem);
        Assert.Equal(3, Context.DecDocumentos.Count());

        var s = await Servico(Manha).SituacaoAsync(Email);
        Assert.Equal(3, s.LimiteDiario);
        Assert.Equal(3, s.EnviosHoje);
        Assert.Equal(0, s.EnviosRestantesHoje);
    }

    [Fact]
    public async Task LoteQueEstoura_AceitaOsPrimeiros_NaOrdem()
    {
        await Servico(Manha).EnviarAsync(Lote("a", 1), Confirmado, Email);
        var r = await Servico(Manha).EnviarAsync(Lote("b", 4), Confirmado, Email);
        Assert.Equal(new[] { "aceito", "aceito", "recusado", "recusado" }, r.Select(x => x.Resultado));
        Assert.Equal("b1.pdf", r[0].NomeArquivo);
        Assert.Equal(3, (await Servico(Manha).SituacaoAsync(Email)).EnviosHoje);
    }

    [Fact]
    public async Task DuplicadoERecusadoNaoGastamVaga()
    {
        await Servico(Manha).EnviarAsync(Lote("a", 1), Confirmado, Email);
        var r = await Servico(Manha).EnviarAsync(new[]
        {
            Arquivo("a1.pdf"),                                     // duplicado
            new DecArquivoEnviado("x.docx", 3, PdfFalso("x")),     // recusado pelo formato
            Arquivo("c1.pdf"), Arquivo("c2.pdf"), Arquivo("c3.pdf")
        }, Confirmado, Email);
        Assert.Equal(new[] { "duplicado", "recusado", "aceito", "aceito", "recusado" }, r.Select(x => x.Resultado));
        Assert.Contains("Limite", r[4].Mensagem);
    }

    [Fact]
    public async Task ViradaDoDia_EmBrasilia_NaoEmUtc()
    {
        // 23h50 de Brasília do dia 3 = 02h50 UTC do dia 4: ainda é o dia 3
        var noite = new DateTime(2026, 12, 4, 2, 50, 0, DateTimeKind.Utc);
        await Servico(Manha).EnviarAsync(Lote("a", 3), Confirmado, Email);
        var mesmoDia = await Servico(noite).EnviarAsync(Lote("b", 1), Confirmado, Email);
        Assert.Equal(DecEnvioResultado.Recusado, mesmoDia[0].Resultado);

        // 00h10 de Brasília do dia 4 = 03h10 UTC: vagas de novo
        var madrugada = new DateTime(2026, 12, 4, 3, 10, 0, DateTimeKind.Utc);
        var outroDia = await Servico(madrugada).EnviarAsync(Lote("b", 1), Confirmado, Email);
        Assert.Equal(DecEnvioResultado.Aceito, outroDia[0].Resultado);
        Assert.Equal(1, (await Servico(madrugada).SituacaoAsync(Email)).EnviosHoje);
    }

    [Fact]
    public async Task CadaPessoaTemOSeu_ECaixaDoEmailNaoMuda()
    {
        await Servico(Manha).EnviarAsync(Lote("a", 3), Confirmado, Email);
        var outra = await Servico(Manha).EnviarAsync(Lote("b", 1), Confirmado, OutroEmail);
        Assert.Equal(DecEnvioResultado.Aceito, outra[0].Resultado);
        var mesma = await Servico(Manha).EnviarAsync(Lote("c", 1), Confirmado, Email.ToUpperInvariant());
        Assert.Equal(DecEnvioResultado.Recusado, mesma[0].Resultado);
    }

    [Fact]
    public async Task ExcluirNaoDevolveAVaga_LerDeNovoNaoGasta()
    {
        var r = await Servico(Manha).EnviarAsync(Lote("a", 3), Confirmado, Email);
        Context.ChangeTracker.Clear();
        await Documentos().ExcluirAsync(r[0].DocumentoId!.Value);

        var d = Context.DecDocumentos.Single(x => x.Id == r[1].DocumentoId);
        d.Situacao = Models.Decisoes.DecDominios.Situacao.Falhou;
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
        await Documentos().LerDeNovoAsync(r[1].DocumentoId!.Value);

        Assert.Equal(3, (await Servico(Manha).SituacaoAsync(Email)).EnviosHoje);
        var depois = await Servico(Manha).EnviarAsync(Lote("b", 1), Confirmado, Email);
        Assert.Equal(DecEnvioResultado.Recusado, depois[0].Resultado);
    }

    [Fact]
    public async Task ImportacaoNaoConta()
    {
        await Importacao().ImportarAcervoAsync(DecImportacaoTest.AcervoJs, null, Email);
        Context.ChangeTracker.Clear();
        await Importacao().ImportarPdfAsync(Arquivo("decisao.pdf"), Email);
        Assert.Equal(0, (await Servico(Manha).SituacaoAsync(Email)).EnviosHoje);
    }

    [Fact]
    public async Task LimiteConfiguravel()
    {
        Opcoes.CurrentValue.Envio.LimiteDiarioPorPessoa = 1;
        var r = await Servico(Manha).EnviarAsync(Lote("a", 2), Confirmado, Email);
        Assert.Equal(new[] { "aceito", "recusado" }, r.Select(x => x.Resultado));
        Assert.Equal("Limite de 1 PDF por dia atingido. Envie os demais amanhã.", r[1].Mensagem);
    }

    [Fact]
    public async Task Simultaneo_DuasGravacoesComOMesmoContador_ASegundaEhRecusada()
    {
        // Os dois envios leram o contador com 2 (o PostgreSQL faria o segundo esperar na trava)
        await Servico(Manha).EnviarAsync(Lote("a", 2), Confirmado, Email);
        using var c1 = NovoContexto();
        using var c2 = NovoContexto();
        var dia = DecDocumentoService.DiaBrasilia(Manha);
        var linha1 = c1.DecEnviosDiarios.Single(e => e.Usuario == Email && e.Dia == dia);
        var linha2 = c2.DecEnviosDiarios.Single(e => e.Usuario == Email && e.Dia == dia);
        Assert.Equal(2, linha2.Quantidade);

        var primeiro = await Servico(Manha, new AppDbContextFabrica(c1)).EnviarAsync(Lote("b", 2), Confirmado, Email);
        Assert.Equal(new[] { "aceito", "recusado" }, primeiro.Select(x => x.Resultado));

        // O segundo ainda vê 2 no contador que leu: a gravação esbarra no token de concorrência
        await Assert.ThrowsAnyAsync<DbUpdateException>(() =>
            Servico(Manha, new AppDbContextFabrica(c2)).EnviarAsync(Lote("c", 1), Confirmado, Email));

        using var c3 = NovoContexto();
        Assert.Equal(3, c3.DecEnviosDiarios.Single(e => e.Usuario == Email && e.Dia == dia).Quantidade);
    }
}
