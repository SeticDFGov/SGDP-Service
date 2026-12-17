using api.Planejamento;
using Controllers.Planejamento;
using Microsoft.AspNetCore.Mvc.Routing;
using Microsoft.EntityFrameworkCore;
using Models.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// F3, parte C2, revista nas considerações da SBGP (2026-12-03, decisão 1: campo a campo, sem a
/// forma do passo): o passo a passo de um órgão no modo livre. Todo órgão parte do nível base (o
/// Básico): o passo ligado nele segue a situação dele ali e os outros passos do guia aparecem
/// opcionais. Cada passo mostra as seções e os campos de todos os níveis ativos em que está ligado,
/// e o obrigatório é o do nível mínimo do passo (o base, quando o passo está nele; senão o primeiro
/// em que está). O nível escolhido do órgão não vale (fica guardado), e a escolha da forma saiu.
/// </summary>
public class PeF3TrilhaLivreTest : PeAprovacaoTestBase
{
    public PeF3TrilhaLivreTest()
    {
        DefinirModoNiveis(PeDominios.ModoNiveis.Livre);
    }

    private static PeTrilhaSecao SecaoDa(PeTrilhaResponse trilha, string chave) =>
        PassosDa(trilha).SelectMany(p => p.Secoes).Single(s => s.Chave == chave);

    private static PeTrilhaCampo? CampoDa(PeTrilhaResponse trilha, string secao, string campo) =>
        SecaoDa(trilha, secao).Campos.FirstOrDefault(c => c.Chave == campo);

    [Fact]
    public async Task Livre_TodosOsPassosDoGuia_ONivelBase_EANumeracaoDoAvancado()
    {
        var trilha = await TrilhaAsync(OrgaoSes);
        var passos = PassosDa(trilha);

        Assert.Equal(PeDominios.ModoNiveis.Livre, trilha.ModoNiveis);
        Assert.Equal((NivelId("basico"), "Básico", true, true), (trilha.NivelId, trilha.NivelNome, trilha.NivelPadrao, trilha.NivelAtivo));
        // Versão 10: o passo do SGTIC e da equipe entrou no 1.1 (eram 31)
        // Versão 11: a estratégia na etapa 3 e os riscos no 2.6 (eram 30)
        Assert.Equal(28, passos.Count);
        Assert.Equal(7, trilha.Etapas.Count);

        // A numeração é a do Avançado de hoje (todos os passos visíveis)
        await Modelo.DefinirModoNiveisAsync(new PeModoNiveisDTO { Modo = "definido" }, EmailAdmin);
        await DefinirNivelDoOrgaoAsync(OrgaoSes, "avancado");
        var avancado = PassosDa(await TrilhaAsync(OrgaoSes)).ToDictionary(p => p.Chave, p => p.Numero);
        Assert.Equal(avancado, passos.ToDictionary(p => p.Chave, p => p.Numero));

        // O que é do Básico segue a situação dele; o resto aparece opcional
        Assert.Equal(20, passos.Count(p => p.Situacao == PeDominios.Situacao.Obrigatorio));
        Assert.Equal(8, passos.Count(p => p.Situacao == PeDominios.Situacao.Opcional));
        Assert.Equal(PeDominios.Situacao.Obrigatorio, NaTrilha(trilha, "diagnostico.ativos")!.Situacao);
        Assert.Equal(PeDominios.Situacao.Opcional, NaTrilha(trilha, "diagnostico.swot")!.Situacao);
        Assert.Equal(PeDominios.Situacao.Opcional, NaTrilha(trilha, "planejamento.fatores-criticos")!.Situacao);
    }

    [Fact]
    public async Task Livre_ONivelEscolhidoDoOrgaoNaoVale_EVoltaNoDefinido()
    {
        await Modelo.DefinirModoNiveisAsync(new PeModoNiveisDTO { Modo = "definido" }, EmailAdmin);
        await DefinirNivelDoOrgaoAsync(OrgaoSes, "intermediario");
        Assert.Equal(27, PassosDa(await TrilhaAsync(OrgaoSes)).Count);

        await Modelo.DefinirModoNiveisAsync(new PeModoNiveisDTO { Modo = "livre" }, EmailAdmin);
        var livre = await TrilhaAsync(OrgaoSes);
        Assert.Equal((NivelId("basico"), true), (livre.NivelId, livre.NivelPadrao));
        Assert.Equal(PeDominios.Situacao.Opcional, NaTrilha(livre, "diagnostico.swot")!.Situacao);
        // O nível de hoje do órgão nas respostas do PDTIC também é o base
        var pdtic = await AbrirSesAsync();
        Assert.Equal(NivelId("basico"), pdtic.NivelId);

        // A escolha ficou guardada: no definido, volta a valer
        Assert.Equal(NivelId("intermediario"), Context.PeOrgaosConfig.AsNoTracking().Single(c => c.OrgaoId == OrgaoSes.Id).NivelId);
        await Modelo.DefinirModoNiveisAsync(new PeModoNiveisDTO { Modo = "definido" }, EmailAdmin);
        var definido = await TrilhaAsync(OrgaoSes);
        Assert.Equal((NivelId("intermediario"), 27), (definido.NivelId, PassosDa(definido).Count));
        Assert.Equal(PeDominios.Situacao.Obrigatorio, NaTrilha(definido, "diagnostico.swot")!.Situacao);
    }

    [Fact]
    public async Task Livre_OAjusteDoOrgaoVale_ETravadoNuncaDesliga()
    {
        await AjustarPassosAsync(OrgaoSes, ("diagnostico.swot", "desligado"), ("planejamento.fatores-criticos", "obrigatorio"),
            ("preparacao.metodologia", "opcional"));
        // O travado desligado por fora (a tela recusa): continua obrigatório
        Context.PeOrgaosAjuste.Add(new PeOrgaoAjuste
        {
            OrgaoId = OrgaoSes.Id,
            AlvoTipo = PeDominios.AlvoAjuste.Passo,
            AlvoId = Passo("diagnostico.ativos").Id,
            Situacao = PeDominios.Situacao.Desligado,
            CriadoEm = DateTime.UtcNow,
            CriadoPor = EmailAdmin
        });
        Context.SaveChanges();
        var trilha = await TrilhaAsync(OrgaoSes);

        Assert.Null(NaTrilha(trilha, "diagnostico.swot"));
        Assert.Equal(PeDominios.Situacao.Obrigatorio, NaTrilha(trilha, "planejamento.fatores-criticos")!.Situacao);
        Assert.Equal(PeDominios.Situacao.Obrigatorio, NaTrilha(trilha, "diagnostico.ativos")!.Situacao);
        Assert.Equal(PeDominios.Situacao.Opcional, NaTrilha(trilha, "preparacao.metodologia")!.Situacao);
        Assert.True(NaTrilha(trilha, "preparacao.metodologia")!.AjustadoParaOrgao);
        Assert.Equal(27, PassosDa(trilha).Count);
    }

    [Fact]
    public async Task CampoACampo_OPassoMostraOsCamposDeTodosOsNiveis_EOObrigatorioEODoNivelBase()
    {
        var trilha = await TrilhaAsync(OrgaoSes);

        // As necessidades: as notas GUT (só no Intermediário e no Avançado) aparecem opcionais; a
        // prioridade simples (o mínimo do Básico) continua obrigatória
        var gravidade = CampoDa(trilha, "necessidades", "gravidade")!;
        Assert.False(gravidade.Obrigatorio);
        Assert.True(gravidade.AceitaNaoSeAplica);
        Assert.True(CampoDa(trilha, "necessidades", "prioridade_simples")!.Obrigatorio);
        Assert.False(CampoDa(trilha, "necessidades", "prioridade_simples")!.AceitaNaoSeAplica);
        // A seção que o Básico não tem (as necessidades de informação) aparece opcional e aceita o "não se aplica"
        var informacao = SecaoDa(trilha, "necessidades_informacao");
        Assert.Equal((PeDominios.Situacao.Opcional, true), (informacao.Situacao, informacao.AceitaNaoSeAplica));
        // A seção travada não aceita
        Assert.False(SecaoDa(trilha, "necessidades").AceitaNaoSeAplica);

        // O 1.1: as unidades alcançadas (opcional no Básico, obrigatório nos outros) ficam opcionais; o papel da
        // equipe (desligado no Básico) aparece opcional; o ato de designação, opcional, com os campos que ele pede
        Assert.False(CampoDa(trilha, "abrangencia", "unidades")!.Obrigatorio);
        Assert.False(CampoDa(trilha, "equipe_elaboracao", "papel")!.Obrigatorio);
        Assert.Equal(PeDominios.Situacao.Opcional, SecaoDa(trilha, "equipe_designacao").Situacao);
        Assert.True(CampoDa(trilha, "equipe_designacao", "ato_numero")!.Obrigatorio);
        // O principal não aceita o "não se aplica" (a seção inteira, sim, quando é opcional)
        Assert.False(CampoDa(trilha, "equipe_designacao", "ato_numero")!.AceitaNaoSeAplica);
        Assert.False(CampoDa(trilha, "equipe_designacao", "sei")!.Obrigatorio);
        Assert.True(CampoDa(trilha, "equipe_designacao", "sei")!.AceitaNaoSeAplica);
        // O campo calculado não aceita
        Assert.False(CampoDa(trilha, "necessidades", "prioridade")!.AceitaNaoSeAplica);

        // No definido, o Básico mostra só o que é dele
        await Modelo.DefinirModoNiveisAsync(new PeModoNiveisDTO { Modo = "definido" }, EmailAdmin);
        var basico = await TrilhaAsync(OrgaoSes);
        Assert.Null(CampoDa(basico, "necessidades", "gravidade"));
        Assert.Null(CampoDa(basico, "equipe_elaboracao", "papel"));
        Assert.DoesNotContain(PassosDa(basico).SelectMany(p => p.Secoes), s => s.Chave == "equipe_designacao");
    }

    [Fact]
    public async Task CampoACampo_OPassoForaDoBase_SegueOPrimeiroNivelEmQueEstaLigado()
    {
        var trilha = await TrilhaAsync(OrgaoSes);

        // A SWOT (opcional no modo livre): as quatro seções do Intermediário, obrigatórias dentro do passo
        var swot = NaTrilha(trilha, "diagnostico.swot")!;
        Assert.Equal(PeDominios.Situacao.Opcional, swot.Situacao);
        Assert.Equal(4, swot.Secoes.Count);
        Assert.All(swot.Secoes, s => Assert.Equal(PeDominios.Situacao.Obrigatorio, s.Situacao));

        // O plano do levantamento (só no Avançado) aparece opcional no passo das necessidades (que está no Básico)
        var necessidades = NaTrilha(trilha, "diagnostico.necessidades-tic")!;
        Assert.Equal(PeDominios.Situacao.Opcional, necessidades.Secoes.Single(s => s.Chave == "plano_levantamento").Situacao);
        Assert.Equal(PeDominios.Situacao.Obrigatorio, necessidades.Secoes.Single(s => s.Chave == "necessidades").Situacao);
    }

    [Fact]
    public async Task CampoACampo_ONivelDesativado_SaiDaUniao()
    {
        await Modelo.AtualizarNivelAsync(NivelId("intermediario"), new PeNivelAtualizarDTO { Ativo = false, Informados = new HashSet<string> { "Ativo" } }, EmailAdmin);
        await Modelo.AtualizarNivelAsync(NivelId("avancado"), new PeNivelAtualizarDTO { Ativo = false, Informados = new HashSet<string> { "Ativo" } }, EmailAdmin);

        // Só o Básico ativo: o passo a passo livre é o do Básico
        var trilha = await TrilhaAsync(OrgaoSes);
        Assert.Null(NaTrilha(trilha, "diagnostico.swot"));
        Assert.Null(CampoDa(trilha, "necessidades", "gravidade"));
        Assert.Equal(20, PassosDa(trilha).Count);
    }

    [Fact]
    public void AFormaDoPasso_Saiu_SemARotaNemOsCampos()
    {
        // A rota PUT orgaos/{orgaoId}/passos/{passoId}/detalhe não existe mais
        var rotas = typeof(PeOrgaosController).GetMethods()
            .SelectMany(m => m.GetCustomAttributes(typeof(HttpMethodAttribute), false).Cast<HttpMethodAttribute>())
            .Select(a => a.Template ?? string.Empty)
            .ToList();
        Assert.DoesNotContain(rotas, r => r.Contains("detalhe"));
        // A trilha não tem mais a forma em uso nem as formas oferecidas
        var propriedades = typeof(PeTrilhaPasso).GetProperties().Select(p => p.Name).ToList();
        Assert.DoesNotContain("Detalhe", propriedades);
        Assert.DoesNotContain("DetalheEscolhido", propriedades);
        Assert.DoesNotContain("OpcoesDetalhe", propriedades);
        Assert.Null(typeof(Models.AppDbContext).GetProperty("PeOrgaosPassoDetalhe"));
    }
}
