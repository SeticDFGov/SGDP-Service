using System.Text;
using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Models;
using Models.Decisoes;
using Npgsql;
using service.Decisoes;

namespace test.decisoes;

/// <summary>
/// Teste que só roda com um PostgreSQL de verdade: sem a variável DEC_TESTE_PG (a connection
/// string de um servidor descartável, sem o Database), fica pulado.
/// </summary>
public sealed class FactComPostgresAttribute : FactAttribute
{
    public const string Variavel = "DEC_TESTE_PG";

    public FactComPostgresAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variavel)))
            Skip = $"Defina {Variavel} com a connection string de um PostgreSQL descartável para rodar.";
    }
}

/// <summary>
/// Os caminhos que só o PostgreSQL exercita (o InMemory não tem transação, trava de linha,
/// índice único nem CHECK): o contador do limite diário (INSERT ON CONFLICT + FOR UPDATE), a
/// fila (FOR UPDATE SKIP LOCKED), o mesmo PDF gravado por duas pessoas ao mesmo tempo (23505
/// só naquele arquivo, com o ponto de salvamento do EF), o índice único dos importados, a
/// classificação dos erros reais do banco e o PDF por stream do bytea. Cada classe cria um
/// banco novo (dec_teste_...) com o modelo (EnsureCreated) e o apaga no fim.
/// </summary>
public class DecPostgresTest : IAsyncLifetime
{
    private const string Email = "conferente@local.teste";
    private readonly string? _base = Environment.GetEnvironmentVariable(FactComPostgresAttribute.Variavel);
    private readonly string _banco = "dec_teste_" + Guid.NewGuid().ToString("N")[..12];
    private readonly OpcoesFixas _opcoes = new();

    private string Conexao => new NpgsqlConnectionStringBuilder(_base) { Database = _banco }.ConnectionString;

    /// <summary>UseNpgsql por reflexão: o projeto de teste não compila contra o EF Relational do app (versão diferente).</summary>
    private AppDbContext Contexto()
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        var extensoes = Type.GetType("Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions, Npgsql.EntityFrameworkCore.PostgreSQL", true)!;
        var useNpgsql = extensoes.GetMethods().Single(m => m.Name == "UseNpgsql" && !m.IsGenericMethod
            && m.GetParameters().Length == 3 && m.GetParameters()[1].ParameterType == typeof(string));
        useNpgsql.Invoke(null, new object?[] { builder, Conexao, null });
        return new AppDbContext(builder.Options);
    }

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(_base)) return;
        await using var c = Contexto();
        await c.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (string.IsNullOrWhiteSpace(_base)) return;
        await using var c = Contexto();
        await c.Database.EnsureDeletedAsync();
    }

    private DecDocumentoService Documentos(AppDbContext c) => new(c, new DecProcessoService(c), _opcoes);

    private static DecArquivoEnviado Pdf(string nome)
    {
        var bytes = Encoding.ASCII.GetBytes("%PDF-1.4\n% " + nome + "\n%%EOF\n");
        return new DecArquivoEnviado(nome, bytes.Length, bytes);
    }

    private static readonly DecEnvioForm Confirmado = new()
    {
        ConfirmaSemChancelaSigilo = true,
        ConfirmaNaoSessaoReservada = true,
        ConfirmaSemValorSigiloso = true
    };

    [FactComPostgres]
    public async Task LimiteDiario_SeisEnviosSimultaneosDaMesmaPessoa_SoTresAceitos()
    {
        var envios = Enumerable.Range(1, 6).Select(async i =>
        {
            await using var c = Contexto();
            return (await Documentos(c).EnviarAsync(new[] { Pdf($"p{i}.pdf") }, Confirmado, Email)).Single();
        }).ToList();
        var resultados = await Task.WhenAll(envios);

        Assert.Equal(3, resultados.Count(r => r.Resultado == DecEnvioResultado.Aceito));
        Assert.Equal(3, resultados.Count(r => r.Resultado == DecEnvioResultado.Recusado));
        await using var v = Contexto();
        Assert.Equal(3, await v.DecDocumentos.CountAsync());
        Assert.Equal(3, (await v.DecEnviosDiarios.SingleAsync()).Quantidade);
    }

    [FactComPostgres]
    public async Task Fila_PulaODocumentoTravadoPorOutraReplica()
    {
        long primeiro, segundo;
        await using (var c = Contexto())
        {
            primeiro = (await Documentos(c).EnviarAsync(new[] { Pdf("a.pdf") }, Confirmado, Email)).Single().DocumentoId!.Value;
            segundo = (await Documentos(c).EnviarAsync(new[] { Pdf("b.pdf") }, Confirmado, Email)).Single().DocumentoId!.Value;
        }

        // Outra réplica segura o primeiro da fila
        await using var trava = new NpgsqlConnection(Conexao);
        await trava.OpenAsync();
        await using var transacao = await trava.BeginTransactionAsync();
        await using (var cmd = new NpgsqlCommand("SELECT id FROM dec_documento WHERE id = @id FOR UPDATE", trava, transacao))
        {
            cmd.Parameters.AddWithValue("id", primeiro);
            await cmd.ExecuteScalarAsync();
        }

        await using var fila = Contexto();
        var processador = new DecFilaProcessador(fila, new DecVocabularioService(fila), new ExtratorFalso(), new IaFalsa(), _opcoes,
            NullLogger<DecFilaProcessador>.Instance);
        var pego = await processador.PegarAsync(default);
        Assert.Equal(segundo, pego!.Id);
        Assert.Equal(DecDominios.Situacao.Lendo, pego.Situacao);
        Assert.Equal(1, pego.Tentativas);
        await transacao.RollbackAsync();
    }

    [FactComPostgres]
    public async Task MesmoPdfGravadoPorOutraPessoaNoMesmoInstante_DuplicadoSoNaqueleArquivo_OLoteSegue()
    {
        var disputado = Pdf("disputado.pdf");
        var hash = DecDocumentoService.Sha256(disputado.Conteudo!);

        // A outra pessoa já inseriu o mesmo conteúdo, mas ainda não confirmou
        await using var outra = new NpgsqlConnection(Conexao);
        await outra.OpenAsync();
        await using var transacao = await outra.BeginTransactionAsync();
        long idDaOutra;
        await using (var cmd = new NpgsqlCommand(
            "INSERT INTO dec_documento (nome_arquivo, tamanho_bytes, sha256, situacao, pontos, termos_fora_vocabulario, leitura_parcial, " +
            "indicios_conferidos, tentativas, importado, enviado_por, enviado_em, atualizado_em) VALUES " +
            "('da-outra.pdf', 10, @sha, 'recebido', '[]', '[]', false, false, 0, false, 'outra@local.teste', now(), now()) RETURNING id",
            outra, transacao))
        {
            cmd.Parameters.AddWithValue("sha", hash);
            idDaOutra = (long)(await cmd.ExecuteScalarAsync())!;
        }

        await using var c = Contexto();
        var envio = Documentos(c).EnviarAsync(new[] { disputado, Pdf("outro.pdf") }, Confirmado, Email);

        // Espera o INSERT do envio ficar parado no índice único e só então confirma a outra
        await using (var monitor = new NpgsqlConnection(Conexao))
        {
            await monitor.OpenAsync();
            for (var i = 0; i < 100; i++)
            {
                await using var cmd = new NpgsqlCommand(
                    "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'", monitor);
                if ((long)(await cmd.ExecuteScalarAsync())! > 0) break;
                await Task.Delay(100);
            }
        }
        await transacao.CommitAsync();

        var r = await envio;
        Assert.Equal(DecEnvioResultado.Duplicado, r[0].Resultado);
        Assert.Equal(idDaOutra, r[0].DocumentoExistenteId);
        Assert.Contains("da-outra.pdf", r[0].Mensagem);
        Assert.Equal(DecEnvioResultado.Aceito, r[1].Resultado);
        await using var v = Contexto();
        Assert.Equal(1, (await v.DecEnviosDiarios.SingleAsync()).Quantidade);
        Assert.Equal(2, await v.DecDocumentos.CountAsync());
        Assert.True(await v.DecDocumentoArquivos.AnyAsync(a => a.DocumentoId == r[1].DocumentoId));
    }

    private async Task<long> ProcessoAsync(AppDbContext c)
    {
        var emissor = new DecVocabulario { Lista = DecDominios.Lista.Emissores, Nome = "TCDF", NomeNormalizado = "tcdf", Ordem = 1, Ativo = true };
        c.DecVocabulario.Add(emissor);
        await c.SaveChangesAsync();
        var p = new DecProcesso
        {
            Numero = "00600-00000001/2026-11", NumeroNormalizado = DecTexto.NormalizarNumero("00600-00000001/2026-11"), EmissorId = emissor.Id,
            OrgaoSigla = "SEEC", Objeto = "Objeto", CriadoEm = DateTime.UtcNow, CriadoPor = Email, AlteradoEm = DateTime.UtcNow, AlteradoPor = Email
        };
        c.DecProcessos.Add(p);
        await c.SaveChangesAsync();
        return p.Id;
    }

    private static DecDocumento Importado(long processo, string nome, bool importado = true) => new()
    {
        ProcessoId = processo,
        NomeArquivo = nome,
        Situacao = DecDominios.Situacao.AguardandoPdf,
        Importado = importado,
        EnviadoPor = Email,
        EnviadoEm = DateTime.UtcNow,
        AtualizadoEm = DateTime.UtcNow
    };

    [FactComPostgres]
    public async Task IndiceDosImportados_RecusaORepetido_EClassificaComoConflito()
    {
        await using var c = Contexto();
        var processo = await ProcessoAsync(c);
        c.DecDocumentos.Add(Importado(processo, "decisao.pdf"));
        // O mesmo nome fora da importação não esbarra no índice
        c.DecDocumentos.Add(Importado(processo, "decisao.pdf", importado: false));
        await c.SaveChangesAsync();

        await using var c2 = Contexto();
        c2.DecDocumentos.Add(Importado(processo, "decisao.pdf"));
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => c2.SaveChangesAsync());
        Assert.True(DecBanco.ViolacaoUnica(ex, DecBanco.IndiceProcessoNome));
        var erro = DecErroBanco.Classificar(ex);
        Assert.Equal(409, erro.Status);
        Assert.Contains("mesmo nome de arquivo", erro.Mensagem);
    }

    [FactComPostgres]
    public async Task ErrosReaisDoBanco_CheckEValorForaDaFaixa_Viram400()
    {
        await using var c = Contexto();
        var processo = await ProcessoAsync(c);

        var situacao = Importado(processo, "x.pdf");
        situacao.Situacao = "inventada";
        c.DecDocumentos.Add(situacao);
        var check = await Assert.ThrowsAsync<DbUpdateException>(() => c.SaveChangesAsync());
        Assert.Equal((400, ErrorCode.DecDadosInvalidos), (DecErroBanco.Classificar(check).Status, DecErroBanco.Classificar(check).Codigo));

        await using var c2 = Contexto();
        var p = await c2.DecProcessos.SingleAsync();
        p.ValorEstimado = 100_000_000_000_000_000m;
        var faixa = await Assert.ThrowsAsync<DbUpdateException>(() => c2.SaveChangesAsync());
        Assert.Equal(400, DecErroBanco.Classificar(faixa).Status);
    }

    [FactComPostgres]
    public async Task Pdf_PorStreamDoBytea_ComOsMesmosBytes()
    {
        var bytes = new byte[3 * 1024 * 1024 + 17];
        new Random(7).NextBytes(bytes);
        Encoding.ASCII.GetBytes("%PDF-1.7\n").CopyTo(bytes, 0);
        long id;
        await using (var c = Contexto())
            id = (await Documentos(c).EnviarAsync(new[] { new DecArquivoEnviado("grande.pdf", bytes.Length, bytes) }, Confirmado, Email))
                .Single().DocumentoId!.Value;

        await using var leitura = Contexto();
        var info = await Documentos(leitura).InfoPdfAsync(id, somentePublicado: false);
        using var destino = new MemoryStream();
        await Documentos(leitura).CopiarPdfAsync(id, destino);
        Assert.Equal(bytes.Length, info.Tamanho);
        Assert.Equal(bytes, destino.ToArray());
        Assert.Equal(DecDocumentoService.Sha256(bytes), info.Sha256);
    }

    [FactComPostgres]
    public async Task ImportacaoRepetidaAoMesmoTempo_NaoDuplicaNemFalha()
    {
        await using (var c = Contexto())
        {
            c.DecVocabulario.Add(new DecVocabulario { Lista = DecDominios.Lista.Emissores, Nome = "TCDF", NomeNormalizado = "tcdf", Ordem = 1, Ativo = true });
            await c.SaveChangesAsync();
        }
        const string acervo = """
            window.ACERVO = { "processos": [ { "processo": "00600-00000005/2026-11", "emissor": "TCDF", "orgao_sigla": "SEEC", "objeto": "Licenças.",
              "documentos": [ {"arquivo": "a.pdf", "resumo": "A."}, {"arquivo": "b.pdf", "resumo": "B."} ] } ] };
            """;
        var importacoes = Enumerable.Range(0, 3).Select(async _ =>
        {
            await using var c = Contexto();
            return await new DecImportacaoService(c).ImportarAcervoAsync(acervo, null, Email);
        }).ToList();
        var resultados = await Task.WhenAll(importacoes);

        Assert.Equal(1, resultados.Sum(r => r.ProcessosCriados));
        Assert.Equal(2, resultados.Sum(r => r.DocumentosCriados));
        Assert.Equal(4, resultados.Sum(r => r.DocumentosExistentes));
        await using var v = Contexto();
        Assert.Equal(2, await v.DecDocumentos.CountAsync(d => d.Importado));
    }
}
