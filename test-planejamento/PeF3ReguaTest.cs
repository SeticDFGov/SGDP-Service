using System.Text;
using api.Planejamento;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Models.Planejamento;
using service.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// F3, correção da régua do nível alcançado (achado do orquestrador na integração com o banco
/// local): um passo atende a um nível quando está completo na forma desse nível ou numa forma
/// mais completa (a de um nível ativo acima dele em que o passo está ligado), e o nível alcançado
/// é o mais alto que o PDTIC atende. No modelo inicial, o passo 2.9 tem campos alternativos entre
/// os níveis (a prioridade simples só na forma do Básico; as notas GUT nas do Intermediário e do
/// Avançado): o PDTIC com as notas GUT e sem a prioridade simples não alcançava nível nenhum. No
/// que falta do próximo nível, o motivo sai da forma em uso quando ela é igual ou mais completa
/// que a do próximo; senão, da forma do próximo. Desde 2026-12-03 (campo a campo), sem a forma do
/// passo: no modo livre o passo mostra os campos de todos os níveis e o motivo sai do próximo nível.
/// </summary>
public class PeF3ReguaTest : PePaineisTestBase
{
    private void Livre() => DefinirModoNiveis(PeDominios.ModoNiveis.Livre);

    private async Task<PeNivelDoPdticResponse> NivelAsync(long pdticId) => (await SituacaoAsync(pdticId)).Nivel;

    private static readonly object NecessidadeComGut = new
    {
        descricao = "Substituir o sistema de regulação.", tipo = "servico", origem = "swot", priorizada = true,
        gravidade = 5, urgencia = 5, tendencia = 4, prioridade_simples = "alta"
    };

    /// <summary>
    /// Tira um campo do registro direto no banco: desde 2026-12-03 (campo a campo), a prioridade
    /// simples é obrigatória no passo a passo livre, e a necessidade só com as notas GUT é dado de antes.
    /// </summary>
    private void TirarDoBanco(long registroId, string campo)
    {
        var registro = Context.PeRegistros.Single(r => r.Id == registroId);
        var dados = System.Text.Json.Nodes.JsonNode.Parse(registro.Dados)!.AsObject();
        dados.Remove(campo);
        registro.Dados = dados.ToJsonString();
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    /// <summary>
    /// Troca a necessidade do PDTIC pronto para enviar (feita na forma do Básico) por uma feita só
    /// na forma do Intermediário: as notas GUT preenchidas e a prioridade simples vazia (o caso da
    /// SES 1.1 e do REVC 5.1 no banco local). A meta passa a ligar a necessidade nova.
    /// </summary>
    private async Task SoComGutAsync(long pdticId)
    {
        var dono = PeDono.DoPdtic(pdticId);
        var ctx = await Orgao();
        var antiga = (await Registros.ListarAsync(dono, "necessidades", ctx)).Registros.Single();
        // Desde a versão 9, as necessidades de informação (obrigatórias no Intermediário) estão no mesmo passo
        await IncluirNoPdticAsync(pdticId, "necessidades_informacao", new { descricao = "Ocupação dos leitos", areas = "Regulação" });
        var nova = await IncluirNoPdticAsync(pdticId, "necessidades", NecessidadeComGut, new { area_demandante = new[] { await AreaDemandanteAsync(pdticId) } });
        TirarDoBanco(nova.Id, "prioridade_simples");
        var meta = (await Registros.ListarAsync(dono, "metas", ctx)).Registros.Single();
        await Registros.AtualizarAsync(dono, "metas", meta.Id, Salvar(vinculos: new { necessidades = new[] { nova.Id } }), ctx);
        await Registros.ExcluirAsync(dono, "necessidades", antiga.Id, ctx);
        Assert.DoesNotContain("prioridade_simples", RegistroNoBanco(nova.Id).Dados);
    }

    private static string Texto(Cell celula) =>
        celula.DataType?.Value == CellValues.InlineString ? celula.InlineString!.InnerText : celula.CellValue?.Text ?? string.Empty;

    /// <summary>Os itens da Leia-me (rótulo na coluna A, valor na B).</summary>
    private static List<(string Rotulo, string Valor)> ItensDaLeiaMe(PePlanilhaArquivo planilha)
    {
        using var documento = SpreadsheetDocument.Open(new MemoryStream(planilha.Conteudo), false);
        var livro = documento.WorkbookPart!;
        var aba = livro.Workbook!.Sheets!.Elements<Sheet>().Single(s => s.Name == "Leia-me");
        var folha = ((WorksheetPart)livro.GetPartById(aba.Id!)).Worksheet!;
        return folha.Descendants<Row>()
            .Select(r => r.Elements<Cell>().Select(Texto).ToList())
            .Where(c => c.Count == 2)
            .Select(c => (c[0], c[1]))
            .ToList();
    }

    [Fact]
    public async Task ONoveComGut_SemAPrioridadeSimples_ChegaAoBasico_EmTodasAsLeituras()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();
        await SoComGutAsync(pdtic.Id);
        // Versão 11: a prioridade simples e as notas GUT são do passo da priorização (3.2)
        var nove = Passo("planejamento.priorizacao").Id;

        // Campo a campo, o passo pede a prioridade simples (o mínimo do Básico) e fica pendente; na régua, a
        // forma do Intermediário (completa) substitui a do Básico
        var situacao = await SituacaoAsync(pdtic.Id);
        Assert.Equal(PeDominios.SituacaoPasso.Pendente, situacao.Passos.Single(p => p.PassoId == nove).Situacao);
        Assert.Equal(("Básico", "Intermediário"), (situacao.Nivel.AlcancadoNome, situacao.Nivel.ProximoNome));
        Assert.DoesNotContain(situacao.Nivel.Faltam, f => f.PassoId == nove);

        // O mesmo nível em todas as leituras da régua
        var sgdi = await Sgdi();
        Assert.Equal("Básico", (await LinhaAsync(OrgaoSes)).NivelAlcancadoNome);
        Assert.Contains((NivelId("basico"), 1), (await PainelAsync()).PorNivel.Select(n => (n.NivelId, n.Quantidade)));
        Assert.Equal("Básico", (await Orgaos.ListarAsync(new PeOrgaosConsulta())).Single(o => o.OrgaoId == OrgaoSes.Id).NivelAlcancadoNome);
        Assert.Equal("Básico", (await Paineis.ResumoAsync(OrgaoSes.Id, sgdi)).Nivel.AlcancadoNome);
        var consolidado = Encoding.UTF8.GetString((await Planilhas.ConsolidadoSecaoAsync("necessidades", "csv", sgdi)).Conteudo[3..]);
        Assert.Contains("Secretaria de Estado de Saúde;SES;Básico;", consolidado);
        Assert.Contains(("Nível alcançado", "Básico"), ItensDaLeiaMe(await Planilhas.PdticSecaoAsync(pdtic.Id, "necessidades", "xlsx", sgdi)));

        // No modo definido, a mesma régua
        DefinirModoNiveis(PeDominios.ModoNiveis.Definido);
        Assert.Equal("Básico", (await NivelAsync(pdtic.Id)).AlcancadoNome);
        Assert.Equal("Básico", (await LinhaAsync(OrgaoSes)).NivelAlcancadoNome);
    }

    [Fact]
    public async Task AFormaDoBasico_ComAPrioridadeSimples_ContinuaChegandoAoBasico()
    {
        var pdtic = await ProntoParaEnviarAsync();
        // Versão 11: as notas GUT são do passo da priorização (3.2)
        var nove = Passo("planejamento.priorizacao").Id;

        // Modo definido (o órgão no Básico): o 3.2 aparece no que falta do Intermediário pela forma dele (as notas GUT)
        var nivel = await NivelAsync(pdtic.Id);
        Assert.Equal(("Básico", "Intermediário"), (nivel.AlcancadoNome, nivel.ProximoNome));
        var falta = Assert.Single(nivel.Faltam, f => f.PassoId == nove);
        Assert.Contains("\"Gravidade\"", falta.Motivo);
        Assert.DoesNotContain("Use a forma", falta.Motivo);

        // Modo livre: o mesmo nível; o motivo sai do próximo nível, sem a frase da forma (o passo já mostra as notas GUT)
        Livre();
        nivel = await NivelAsync(pdtic.Id);
        Assert.Equal("Básico", nivel.AlcancadoNome);
        falta = Assert.Single(nivel.Faltam, f => f.PassoId == nove);
        Assert.Contains("\"Gravidade\"", falta.Motivo);
        Assert.DoesNotContain("Use a forma", falta.Motivo);
    }

    [Fact]
    public async Task Livre_OsCamposDoAvancadoPreenchidosNoPasso_AtendemAoIntermediario()
    {
        Livre();
        var pdtic = await ProntoParaEnviarAsync();
        var ativos = Passo("diagnostico.ativos").Id;
        var registro = (await Registros.ListarAsync(PeDono.DoPdtic(pdtic.Id), "ativos", await Orgao())).Registros.Single();

        // O próximo é o Intermediário: o motivo sai dele, sem mandar usar forma nenhuma
        var nivel = await NivelAsync(pdtic.Id);
        Assert.Equal(("Básico", "Intermediário"), (nivel.AlcancadoNome, nivel.ProximoNome));
        var falta = Assert.Single(nivel.Faltam, f => f.PassoId == ativos);
        Assert.StartsWith($"{registro.Codigo}: preencha", falta.Motivo);
        Assert.DoesNotContain("Use a forma", falta.Motivo);

        // Os campos do Avançado preenchidos no mesmo passo (o passo a passo livre mostra todos): atende ao Intermediário
        await Registros.AtualizarAsync(PeDono.DoPdtic(pdtic.Id), "ativos", registro.Id, Salvar(new
        {
            nome = "Prontuário Eletrônico", tipo = "sistema", situacao = "em_operacao", hospedagem = "cetic", usa_gdfnet = true, criticidade = "alta"
        }), await Orgao());
        nivel = await NivelAsync(pdtic.Id);
        Assert.Equal("Básico", nivel.AlcancadoNome);
        Assert.DoesNotContain(nivel.Faltam, f => f.PassoId == ativos);
    }

    [Fact]
    public async Task Livre_PdticNovo_OsCamposMaisCompletos_ContamParaOBasico()
    {
        Livre();
        var pdtic = await AbrirSesAsync();
        await IncluirNoPdticAsync(pdtic.Id, "necessidades_informacao", new { descricao = "Ocupação dos leitos", areas = "Regulação" });
        TirarDoBanco((await IncluirNoPdticAsync(pdtic.Id, "necessidades", NecessidadeComGut, new { area_demandante = new[] { await AreaDemandanteAsync(pdtic.Id) } })).Id, "prioridade_simples");

        var nivel = await NivelAsync(pdtic.Id);
        Assert.Null(nivel.AlcancadoId);
        Assert.Equal("Básico", nivel.ProximoNome);
        // O 2.6 completo com os campos do Intermediário atende ao Básico, sem a prioridade simples
        Assert.DoesNotContain(nivel.Faltam, f => f.PassoId == Passo("diagnostico.necessidades-tic").Id);
        // O passo 1.1 vazio: o que falta é o do Básico
        var abrangencia = Assert.Single(nivel.Faltam, f => f.PassoId == Passo("preparacao.abrangencia").Id);
        Assert.StartsWith("Preencha \"Abrangência e vigência\".", abrangencia.Motivo);
    }

    [Fact]
    public async Task ONivelAlcancado_EOMaisAltoAtendido()
    {
        // Um nível acima do Básico que não pede a equipe (a cópia do Básico, com a seção opcional); só os dois ativos
        var piloto = await Modelo.CriarNivelAsync(new PeNivelCriarDTO { Nome = "Piloto", CopiarDe = NivelId("basico") }, EmailAdmin);
        await Modelo.DefinirSituacaoSecaoAsync(Secao("equipe_elaboracao").Id, So("piloto", PeDominios.Situacao.Opcional), EmailAdmin);
        foreach (var codigo in new[] { "intermediario", "avancado" })
            await Modelo.AtualizarNivelAsync(NivelId(codigo), new PeNivelAtualizarDTO { Ativo = false, Informados = new HashSet<string> { "Ativo" } },
                EmailAdmin);
        var pdtic = await ProntoParaEnviarAsync();
        Assert.Equal("Piloto", (await NivelAsync(pdtic.Id)).AlcancadoNome);

        // Sem a equipe, o Básico não é atendido, mas o Piloto (que não a pede) é: vale o mais alto atendido
        var dono = PeDono.DoPdtic(pdtic.Id);
        var equipe = (await Registros.ListarAsync(dono, "equipe_elaboracao", await Orgao())).Registros.Single();
        await Registros.ExcluirAsync(dono, "equipe_elaboracao", equipe.Id, await Orgao());
        var nivel = await NivelAsync(pdtic.Id);
        Assert.Equal<(long?, string?)>((piloto.Id, "Piloto"), (nivel.AlcancadoId, nivel.AlcancadoNome));
        Assert.Null(nivel.ProximoId);
        Assert.Empty(nivel.Faltam);
    }
}
