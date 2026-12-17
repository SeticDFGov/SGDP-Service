using System.Text.Json;
using System.Text.Json.Nodes;
using api.Planejamento;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Models.Pgia;
using Models.Planejamento;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using service.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// F3, rodada dos prints do manual: os defeitos que ela achou no back-end.
/// <list type="number">
/// <item>A lista dos PDTICs (GET pdtic) traz, em cada item, o nível que aquela versão alcançou,
/// pela mesma régua, nos dois modos (nulo sem nível e no PDTIC registrado fora do sistema).</item>
/// <item>O andamento por etapa da página do órgão conta nos Feitos e no Total só os passos
/// obrigatórios, como a visão geral, e traz os opcionais feitos à parte, nos dois modos.</item>
/// <item>O que falta nas linhas sem código (desde 2026-12-03, os membros do SGTIC: o cronograma
/// saiu) vira uma frase só, com quantas linhas, no envio ao CGTIC e no nível alcançado (o mesmo construtor).</item>
/// <item>As ajudas e o "o que fazer" do modelo inicial falam das formas ("Na forma do nível
/// Básico, o mínimo do decreto, bastam..."), que valem nos dois modos.</item>
/// </list>
/// </summary>
public class PeF3PrintsDoManualTest : PePaineisTestBase
{
    private const string FaltaDosMembros = "Membros do SGTIC: preencha \"Papel\"";

    private void Livre() => DefinirModoNiveis(PeDominios.ModoNiveis.Livre);

    private async Task<List<PePdticListaItemResponse>> ListaAsync() =>
        (await Pdtics.ListarAsync(new PePdticConsulta { PageSize = 100 }, await Sgdi())).Items;

    private async Task<PeOrgaoResumoResponse> ResumoAsync(PgiaOrgao orgao) => await Paineis.ResumoAsync(orgao.Id, await Sgdi());

    private static byte[] PdfDeUmaPagina()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(d => d.Page(p => p.Content().Text("PDTIC aprovado fora do sistema."))).GeneratePdf();
    }

    /// <summary>O PDTIC do órgão registrado fora do sistema pelo admin geral (aprovado pelo CGTIC).</summary>
    private async Task<PePdticResponse> RegistrarForaAsync(PgiaOrgao orgao)
    {
        var arquivo = await EnviarArquivoAsync(UserAdminGeral, "pdtic.pdf", PdfDeUmaPagina());
        return await Aprovacao.RegistrarExternoAsync(new PeRegistroExternoDTO
        {
            OrgaoId = orgao.Id,
            Versao = "1.0",
            VigenciaInicio = "2026-01-01",
            VigenciaFim = "2029-12-31",
            ArquivoId = arquivo.Id,
            AprovacaoInstancia = "cgtic",
            AprovacaoData = "2026-02-10",
            AprovacaoAtoTipo = "Resolução",
            AprovacaoAtoNumero = "3/2026",
            PublicacaoData = "2026-02-20",
            PublicacaoEndereco = Endereco
        }, await AdminGeral());
    }

    // ── 1. A lista dos PDTICs com o nível alcançado ─────────────────────────────

    [Theory]
    [InlineData(PeDominios.ModoNiveis.Definido)]
    [InlineData(PeDominios.ModoNiveis.Livre)]
    public async Task Lista_CadaItemComONivelQueAVersaoAlcancou_NulosSemNivelEForaDoSistema(string modo)
    {
        DefinirModoNiveis(modo);
        var ses = await ProntoParaEnviarAsync();
        var seec = await AbrirSeecAsync();
        var externo = await RegistrarForaAsync(NovoOrgao("SEDES"));

        var lista = await ListaAsync();
        Assert.Equal(3, lista.Count);

        var itemSes = lista.Single(i => i.Id == ses.Id);
        Assert.Equal((NivelId("basico"), "Básico"), (itemSes.NivelAlcancadoId!.Value, itemSes.NivelAlcancadoNome));
        var itemSeec = lista.Single(i => i.Id == seec.Id);
        Assert.Equal(((long?)null, (string?)null), (itemSeec.NivelAlcancadoId, itemSeec.NivelAlcancadoNome));
        var itemExterno = lista.Single(i => i.Id == externo.Id);
        Assert.True(itemExterno.RegistradoExternamente);
        Assert.Equal(((long?)null, (string?)null), (itemExterno.NivelAlcancadoId, itemExterno.NivelAlcancadoNome));

        // O mesmo nível que a situação dos passos calcula para cada versão
        foreach (var item in lista.Where(i => !i.RegistradoExternamente))
        {
            var nivel = (await SituacaoAsync(item.Id, UserAdminGeral)).Nivel;
            Assert.Equal((nivel.AlcancadoId, nivel.AlcancadoNome), (item.NivelAlcancadoId, item.NivelAlcancadoNome));
        }

        // No modo livre, o nível de hoje do órgão é o nível base para todos (era o que a coluna mostrava):
        // o alcançado é o que distingue os PDTICs
        if (modo == PeDominios.ModoNiveis.Livre)
            Assert.All(lista, i => Assert.Equal("Básico", i.NivelNome));
    }

    [Fact]
    public async Task Lista_OsCamposNovosSoNaLista_ComFiltroDeSituacao()
    {
        Livre();
        var ses = await ProntoParaEnviarAsync();

        // Pela rota: os dois campos em cada item, em PascalCase
        var (status, corpo) = Resultado(await ControladorPdtic(UserPeCgtic).Listar(new PePdticConsulta()));
        Assert.Equal(StatusCodes.Status200OK, status);
        var item = JsonSerializer.SerializeToElement(corpo).GetProperty("Items")[0];
        Assert.Equal(NivelId("basico"), item.GetProperty("NivelAlcancadoId").GetInt64());
        Assert.Equal("Básico", item.GetProperty("NivelAlcancadoNome").GetString());

        // As respostas de um PDTIC continuam sem eles (só a lista calcula)
        var um = JsonSerializer.SerializeToElement(Resultado(await ControladorPdtic(UserPeSgdi).Obter(ses.Id)).Valor);
        Assert.False(um.TryGetProperty("NivelAlcancadoId", out _));

        // Com o filtro de situação, o nível da versão daquela situação
        var emElaboracao = (await Pdtics.ListarAsync(new PePdticConsulta { Situacao = "em_elaboracao" }, await Sgdi())).Items;
        Assert.Equal("Básico", Assert.Single(emElaboracao).NivelAlcancadoNome);
        Assert.Empty((await Pdtics.ListarAsync(new PePdticConsulta { Situacao = "encerrado" }, await Sgdi())).Items);
    }

    // ── 2. O andamento por etapa da página do órgão ──────────────────────────────

    [Fact]
    public async Task Andamento_Definido_SoOsObrigatoriosNoTotal_EOsOpcionaisFeitosAParte()
    {
        await DefinirNivelDoOrgaoAsync(OrgaoSes, "basico");
        var pdtic = await ProntoParaEnviarAsync();
        // As estratégias opcionais para a SES (ajuste), com os objetivos do PETIC-DF preenchidos: um opcional
        // feito. Desde a versão 11, o passo da estratégia é o 3.1 (etapa 3)
        var antes = (await ResumoAsync(OrgaoSes)).Andamento[2];
        await AjustarPassosAsync(OrgaoSes, ("planejamento.estrategias", "opcional"));

        var etapa3 = (await ResumoAsync(OrgaoSes)).Andamento[2];
        Assert.Equal(("Planejar", antes.Feitos - 1, antes.Total - 1, antes.OpcionaisFeitos + 1),
            (etapa3.Titulo, etapa3.Feitos, etapa3.Total, etapa3.OpcionaisFeitos));

        // Sem o registro, o passo opcional fica sem conteúdo: o total dos obrigatórios não muda
        var alinhamento = (await Registros.ListarAsync(PeDono.DoPdtic(pdtic.Id), "alinhamento_petic", await Orgao())).Registros.Single();
        await Registros.ExcluirAsync(PeDono.DoPdtic(pdtic.Id), "alinhamento_petic", alinhamento.Id, await Orgao());
        Assert.Equal(PeDominios.SituacaoPasso.Opcional, (await PassoAsync(pdtic.Id, "planejamento.estrategias")).Situacao);
        etapa3 = (await ResumoAsync(OrgaoSes)).Andamento[2];
        Assert.Equal((antes.Feitos - 1, antes.Total - 1, antes.OpcionaisFeitos), (etapa3.Feitos, etapa3.Total, etapa3.OpcionaisFeitos));
    }

    [Fact]
    public async Task Andamento_Livre_AEtapa1ComOsObrigatoriosResolvidos_EOsOpcionaisAParte()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();

        // No modo livre, desde a versão 10, a etapa 1 tem 4 passos, todos obrigatórios (os do Básico): os
        // documentos de referência viraram seção de um passo dela, o SGTIC e a equipe entraram no 1.1 e o plano
        // de trabalho saiu
        var trilha = await TrilhaAsync(OrgaoSes);
        var situacao = await SituacaoAsync(pdtic.Id);
        var daEtapa1 = trilha.Etapas[0].Passos.Select(p => situacao.Passos.Single(s => s.PassoId == p.Id)).ToList();
        // Versão 11: 3 passos (a estratégia foi para a etapa 3)
        Assert.Equal((3, 3), (daEtapa1.Count, daEtapa1.Count(p => p.Obrigatorio)));
        var etapa1 = (await ResumoAsync(OrgaoSes)).Andamento[0];
        Assert.Equal((3, 3, 0), (etapa1.Feitos, etapa1.Total, etapa1.OpcionaisFeitos));

        // Um passo opcional (o PDTIC anterior, da etapa 2, que o Básico não pede) preenchido conta nos opcionais feitos
        var antesDoOpcional = (await ResumoAsync(OrgaoSes)).Andamento[1];
        await IncluirNoPdticAsync(pdtic.Id, "resultados_pdtic_anterior", new { resultados = "As metas de 2025 foram cumpridas.", teve_anterior = true });
        Assert.Equal(PeDominios.SituacaoPasso.Feito, (await PassoAsync(pdtic.Id, "diagnostico.pdtic-anterior")).Situacao);
        var etapa2 = (await ResumoAsync(OrgaoSes)).Andamento[1];
        Assert.Equal((antesDoOpcional.Feitos, antesDoOpcional.Total, antesDoOpcional.OpcionaisFeitos + 1),
            (etapa2.Feitos, etapa2.Total, etapa2.OpcionaisFeitos));

        // Um obrigatório pendente sai dos Feitos (o Total continua o dos obrigatórios)
        var principios = (await Registros.ListarAsync(PeDono.DoPdtic(pdtic.Id), "principios_diretrizes", await Orgao())).Registros;
        foreach (var principio in principios)
            await Registros.ExcluirAsync(PeDono.DoPdtic(pdtic.Id), "principios_diretrizes", principio.Id, await Orgao());
        etapa1 = (await ResumoAsync(OrgaoSes)).Andamento[0];
        Assert.Equal((2, 3, 0), (etapa1.Feitos, etapa1.Total, etapa1.OpcionaisFeitos));
    }

    // ── 3. O que falta nas linhas sem código ─────────────────────────────────────

    /// <summary>
    /// O PDTIC da SES pronto para enviar (Básico) com mais linhas sem código e sem o papel nos membros
    /// do SGTIC (gravadas direto no banco, como uma linha antiga que o modelo de hoje cobra). Desde
    /// 2026-12-03, sem o cronograma sugerido: a tabela de membros (sem prefixo) faz o papel das linhas sem código.
    /// </summary>
    private async Task<(long Id, List<long> Linhas)> MembrosSemPapelAsync(int quantas)
    {
        var id = (await ProntoParaEnviarAsync()).Id;
        var secao = Secao("sgtic_membros");
        var linhas = new List<long>();
        for (var i = 0; i < quantas; i++)
        {
            var registro = new PeRegistro
            {
                SecaoId = secao.Id,
                PdticId = id,
                Ordem = 100 + i,
                Dados = new JsonObject { ["nome"] = $"Pessoa {i + 1}" }.ToJsonString(),
                CriadoEm = DateTime.UtcNow,
                CriadoPor = UserOrgaoSes.Email
            };
            Context.PeRegistros.Add(registro);
            Context.SaveChanges();
            linhas.Add(registro.Id);
        }
        Context.ChangeTracker.Clear();
        return (id, linhas);
    }

    /// <summary>Grava o papel de uma linha direto no banco.</summary>
    private void PapelNoBanco(long registroId)
    {
        var registro = Context.PeRegistros.Single(r => r.Id == registroId);
        var dados = JsonNode.Parse(registro.Dados)!.AsObject();
        dados["papel"] = "membro";
        registro.Dados = dados.ToJsonString();
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    private async Task<string> MotivoNoEnvioAsync(long pdticId, string passo) =>
        (await Aprovacao.EnvioAsync(pdticId, await Orgao())).Pendencias.Single(p => p.PassoId == Passo(passo).Id).Motivo;

    [Fact]
    public async Task LinhasSemCodigo_UmaFraseComQuantasLinhas_NoEnvio()
    {
        var (id, linhas) = await MembrosSemPapelAsync(32);

        // As 32 linhas sem o papel: uma frase só (antes, a mesma frase a cada linha e "E mais 30 pendências")
        Assert.Equal($"{FaltaDosMembros} em 32 linhas.", await MotivoNoEnvioAsync(id, "preparacao.abrangencia"));

        // A linha sozinha continua sem a contagem
        foreach (var linha in linhas.Skip(1)) PapelNoBanco(linha);
        Assert.Equal($"{FaltaDosMembros}.", await MotivoNoEnvioAsync(id, "preparacao.abrangencia"));

        PapelNoBanco(linhas[0]);
        Assert.DoesNotContain(await Pendencias(id), p => p.PassoId == Passo("preparacao.abrangencia").Id);
    }

    private async Task<List<PePendenciaResponse>> Pendencias(long pdticId) => (await Aprovacao.EnvioAsync(pdticId, await Orgao())).Pendencias;

    [Fact]
    public async Task LinhasSemCodigo_AMesmaFraseNoNivelAlcancado()
    {
        var (id, _) = await MembrosSemPapelAsync(16);

        var nivel = (await SituacaoAsync(id)).Nivel;
        Assert.Equal("Básico", nivel.ProximoNome);
        var falta = Assert.Single(nivel.Faltam, f => f.PassoId == Passo("preparacao.abrangencia").Id);
        Assert.Equal($"{FaltaDosMembros} em 16 linhas.", falta.Motivo);
        Assert.Equal(falta.Motivo, await MotivoNoEnvioAsync(id, "preparacao.abrangencia"));
    }

    // ── 4. Os textos do modelo inicial na linguagem das formas ───────────────────

    [Fact]
    public void Seed_AsAjudasEOOQueFazer_NaLinguagemDasFormas_QueValeNosDoisModos()
    {
        var textos = Context.PePassos.AsNoTracking().Select(p => p.OQueFazer).ToList()
            .Concat(Context.PeSecoes.AsNoTracking().Select(s => s.Ajuda).ToList())
            .Concat(Context.PeCampos.AsNoTracking().Select(c => c.Ajuda).ToList())
            .Where(t => t != null)
            .ToList();
        Assert.DoesNotContain(textos, t => t!.Contains("No nível") || t.Contains("nos níveis") || t.Contains("nível do órgão"));

        // A revisão de 2026-10-20 tirou das ajudas e do "o que fazer" a frase sobre a forma de cada nível (o que cada
        // nível pede continua nas situações dos campos): nenhum texto cita o nível pelo nome, e a ajuda do objetivo do
        // PETIC-DF fala da vigência do PETIC-DF, não do nível
        Assert.DoesNotContain(textos, t => t!.Contains("Básico") || t.Contains("Intermediário") || t.Contains("Avançado"));
        // Versão 11: a ajuda dos ativos diz o que entra (sem citar nível)
        Assert.StartsWith("Sistemas, bancos de dados e serviços de TIC", Secao("ativos").Ajuda);
        Assert.Null(Campo("necessidades", "prioridade_simples").Ajuda);
        Assert.Equal("Preencha quando há PETIC-DF vigente.", Campo("necessidades", "objetivo_petic").Ajuda);
        Assert.Equal("", Passo("monitoramento.ciclo-monitoramento").OQueFazer);
    }
}
