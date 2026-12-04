using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Models.Decisoes;
using service;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Importação do índice antigo: idempotente, nomes casados pelo vocabulário, PDFs pelo nome.</summary>
public class DecImportacaoTest : DecTestBase
{
    public const string AcervoJs = """
        window.ACERVO = {
        "atualizado": "2026-12-03",
        "processos": [
        {
          "processo": "00600-00006975/2026-11-e",
          "emissor": "TCDF",
          "orgao_sigla": "DETRAN/DF",
          "orgao_nome": "Departamento de Trânsito do Distrito Federal",
          "licitacao": "Pregão Eletrônico nº 90015/2026",
          "modalidade": "Pregão eletrônico",
          "objeto": "Monitoramento de tráfego.",
          "valor_estimado": 75789586.80,
          "relator": "Conselheiro Paulo Tadeu",
          "areas": ["Inteligência Artificial", "Área inexistente"],
          "eixos": ["Planejamento e ETP"],
          "situacao": "Suspenso.",
          "documentos": [
            {"arquivo": "decisao.pdf", "tipo": "Decisão", "numero": "Decisão nº 1/2026", "data": "2026-06-26", "sessao": null, "unidade": "Plenário",
             "desfechos": ["Suspensão cautelar", "Desfecho inexistente"], "resumo": "Suspende.", "pontos": ["Um", "Dois"]},
            {"arquivo": "copia (1).pdf", "tipo": "Decisão", "numero": null, "data": "26/06/2026", "sessao": null, "unidade": null,
             "desfechos": [], "resumo": "Cópia.", "pontos": []}
          ]
        },
        {
          "processo": "00060-00454657/2023-74",
          "emissor": "PGDF",
          "orgao_sigla": "PGDF",
          "orgao_nome": null,
          "licitacao": null,
          "modalidade": null,
          "objeto": "Parecer referencial.",
          "valor_estimado": null,
          "relator": null,
          "areas": [],
          "eixos": [],
          "situacao": null,
          "documentos": [
            {"arquivo": "parecer.pdf", "tipo": "Informação técnica", "numero": null, "data": "2024-01-10", "sessao": null, "unidade": null,
             "desfechos": [], "resumo": "Orienta.", "pontos": []}
          ]
        }
        ]
        };
        """;

    private const string ForaDoIndice = """
        { "_leia": "ignorados", "arquivos": { "copia (1).pdf": "Duplicata" } }
        """;

    [Fact]
    public async Task Acervo_CriaProcessosEDocumentosAguardandoPdf_ComAvisos()
    {
        var r = await Importacao().ImportarAcervoAsync(AcervoJs, ForaDoIndice, Email);

        Assert.Equal(2, r.ProcessosCriados);
        Assert.Equal(2, r.DocumentosCriados);
        Assert.Contains(r.Avisos, a => a.Contains("Área inexistente"));
        Assert.Contains(r.Avisos, a => a.Contains("Desfecho inexistente"));
        Assert.Contains(r.Avisos, a => a.Contains("copia (1).pdf"));
        Assert.Equal(new[] { "decisao.pdf", "parecer.pdf" }, r.ArquivosEsperados);

        var d = Context.DecDocumentos.Include(x => x.Desfechos).AsNoTracking().Single(x => x.NomeArquivo == "decisao.pdf");
        Assert.Equal(DecDominios.Situacao.AguardandoPdf, d.Situacao);
        Assert.Equal(TipoDecisao, d.TipoId);
        Assert.Equal(new DateOnly(2026, 6, 26), d.Data);
        Assert.Equal(DesfSuspensao, Assert.Single(d.Desfechos).TermoId);
        Assert.Equal(new[] { "Um", "Dois" }, DecMapa.Lista(d.Pontos));

        var p = (await Processos().ListarAsync("DETRAN")).Single();
        Assert.Equal(75789586.80m, p.ValorEstimado);
        Assert.Equal(new List<long> { TecIa }, p.TecnologiaIds);
        Assert.Equal(new List<long> { TemaEtp }, p.TemaIds);
    }

    [Fact]
    public async Task Acervo_DuasVezes_NaoDuplica()
    {
        await Importacao().ImportarAcervoAsync(AcervoJs, ForaDoIndice, Email);
        Context.ChangeTracker.Clear();
        var r = await Importacao().ImportarAcervoAsync(AcervoJs, ForaDoIndice, Email);
        Assert.Equal(0, r.ProcessosCriados);
        Assert.Equal(2, r.ProcessosExistentes);
        Assert.Equal(0, r.DocumentosCriados);
        Assert.Equal(2, r.DocumentosExistentes);
        Assert.Equal(2, Context.DecProcessos.Count());
        Assert.Equal(2, Context.DecDocumentos.Count());
    }

    [Fact]
    public async Task Acervo_SemOPrefixoOuInvalido()
    {
        var semPrefixo = AcervoJs.Replace("window.ACERVO =", "").Trim();
        Assert.Equal(2, (await Importacao().ImportarAcervoAsync(semPrefixo, null, Email)).ProcessosCriados);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Importacao().ImportarAcervoAsync("window.ACERVO = { quebrado", null, Email));
        Assert.Equal((int)ErrorCode.DecArquivoInvalido, ex.Error.Code);
    }

    [Fact]
    public async Task Pdf_PublicaPeloNome_DepoisJaTinha_ENaoEsperado()
    {
        await Importacao().ImportarAcervoAsync(AcervoJs, ForaDoIndice, Email);
        Context.ChangeTracker.Clear();

        var r1 = await Importacao().ImportarPdfAsync(Arquivo("decisao.pdf"), Email);
        Assert.Equal(DecImportacaoPdfResultado.Publicado, r1.Resultado);
        var d = Context.DecDocumentos.AsNoTracking().Single(x => x.NomeArquivo == "decisao.pdf");
        Assert.Equal(DecDominios.Situacao.Publicado, d.Situacao);
        Assert.Equal(Email, d.PublicadoPor);
        Assert.NotNull(d.Sha256);
        Assert.Equal(0, Extrator.Chamadas); // não passa pela leitura

        Context.ChangeTracker.Clear();
        Assert.Equal(DecImportacaoPdfResultado.JaTinha, (await Importacao().ImportarPdfAsync(Arquivo("decisao.pdf"), Email)).Resultado);
        Assert.Equal(DecImportacaoPdfResultado.NaoEsperado, (await Importacao().ImportarPdfAsync(Arquivo("outro.pdf"), Email)).Resultado);
        Assert.Equal(new[] { "parecer.pdf" }, await Importacao().PendentesAsync());

        var acervo = await Publico().AcervoAsync();
        Assert.Single(acervo.Processos);
        Assert.Single(acervo.Processos[0].Documentos);
    }
}
