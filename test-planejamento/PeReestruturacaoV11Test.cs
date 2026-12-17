using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Planejamento;
using service.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// Versão 11 do modelo inicial (segunda rodada das considerações da SBGP, 2026-12-17): um banco com o
/// modelo, o documento e os fluxos da versão 10 (os de 2026-12-03, em Fixtures/*-v10.json) passa sozinho,
/// na carga, ao de hoje: fica igual a um banco novo (comparando as opções ativas), os itens que saíram
/// ficam com exclusão lógica (os registros guardados), o passo da estratégia nasce na etapa 3 com as
/// seções do alinhamento e das estratégias, os ativos de infraestrutura e de rede vão para a seção da
/// infraestrutura (com o código de antes), o documento segue o JSON e a lista dos campos com passo de
/// edição fica na configuração.
/// </summary>
public class PeReestruturacaoV11Test : PeModeloTestBase
{
    public PeReestruturacaoV11Test() : base(carregar: false)
    {
    }

    private static string Fixture(string arquivo) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", arquivo));

    private async Task CarregarV10Async() => await new PeCarregadorModelo(Context).CarregarAsync(
        PeCarregadorModelo.LerSeed(Fixture("modelo-inicial-v10.json")),
        PeDocSeed.Ler(Fixture("documento-inicial-v10.json")),
        PeFluxoSeed.Ler(Fixture("fluxos-inicial-v10.json")));

    private long PdticDaSes()
    {
        var pdtic = new PePdtic { OrgaoId = OrgaoSes.Id, Versao = "1.0", CriadoEm = DateTime.UtcNow, CriadoPor = AutorSemente };
        Context.PePdtics.Add(pdtic);
        Context.SaveChanges();
        return pdtic.Id;
    }

    private PeRegistro Registro(long pdticId, string secao, string codigo, int ordem, object dados)
    {
        var registro = new PeRegistro
        {
            SecaoId = Secao(secao).Id, PdticId = pdticId, Codigo = codigo, Ordem = ordem,
            Dados = System.Text.Json.JsonSerializer.Serialize(dados), CriadoEm = DateTime.UtcNow, CriadoPor = AutorSemente
        };
        Context.PeRegistros.Add(registro);
        return registro;
    }

    private PeRegistro NoBanco(long id) => Context.PeRegistros.AsNoTracking().Single(r => r.Id == id);

    private static string? Tipo(PeRegistro registro) => JsonNode.Parse(registro.Dados)!["tipo"]?.GetValue<string>();

    [Fact]
    public void Fixture_EhAVersao10_Com30Passos()
    {
        var v10 = PeCarregadorModelo.LerSeed(Fixture("modelo-inicial-v10.json"));
        Assert.Equal(PeCarregadorModelo.VersaoDasConsideracoes, v10.Versao);
        Assert.Equal(30, v10.Etapas.Sum(e => e.Passos.Count));
        var passos = v10.Etapas.SelectMany(e => e.Passos).Select(p => p.Chave).ToList();
        Assert.All(PeReestruturacaoTest.PassosQueSairamV11, c => Assert.Contains(c, passos));
        Assert.DoesNotContain("planejamento.estrategias", passos);
        var secoes = v10.Etapas.SelectMany(e => e.Passos).SelectMany(p => p.Secoes).Select(s => s.Chave).ToList();
        Assert.All(PeReestruturacaoTest.SecoesQueSairamV11, c => Assert.Contains(c, secoes));
        Assert.All(PeReestruturacaoTest.SecoesNovasV11, c => Assert.DoesNotContain(c, secoes));
    }

    [Fact]
    public async Task BancoComAVersao10_ComDados_FicaIgualAoBancoNovo()
    {
        await CarregarV10Async();
        Assert.Equal(30, Context.PePassos.Count(p => p.ExcluidoEm == null));
        var id = PdticDaSes();
        var sistema = Registro(id, "ativos", "AT01", 1, new { nome = "Prontuário eletrônico", tipo = "sistema", situacao = "em_operacao" });
        var servidores = Registro(id, "ativos", "AT02", 2, new { nome = "Servidores do datacenter", tipo = "infraestrutura", situacao = "em_operacao" });
        var rede = Registro(id, "ativos", "AT03", 3, new { nome = "Switches das unidades", tipo = "rede", situacao = "em_operacao" });
        var licenca = Registro(id, "ativos", "AT04", 4, new { nome = "Licenças de backup", tipo = "licenca", situacao = "em_operacao" });
        var instrumento = Registro(id, "instrumentos_ausentes", "IA01", 1, new { instrumento = "PEI", substituto = "PPA" });
        var criterios = Registro(id, "criterios_priorizacao", "CP01", 1, new { confirmados = true });
        var estrategia = Registro(id, "estrategias", "E01", 1, new { descricao = "Estratégia de Governo Digital.", fonte = "egd" });
        var necessidade = Registro(id, "necessidades", "N01", 1, new
        {
            descricao = "Novo sistema de regulação.", tipo = "servico", origem = "swot", areas = "Regulação", gravidade = 5, urgencia = 4, tendencia = 3
        });
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var resultado = await new PeCarregadorModelo(Context).CarregarAsync();
        Assert.True(resultado.Executou);
        Assert.Equal((PeCarregadorModelo.VersaoDasConsideracoes, PeCarregadorModelo.VersaoDaRodada2), (resultado.VersaoAnterior, resultado.Versao));
        Assert.Equal(0, resultado.Etapas + resultado.Niveis);
        Assert.True(resultado.Reestruturados > 0);
        // Os textos dos ativos e dos sistemas de IA no documento passam aos de hoje (os "antes" da versão 11)
        Assert.True(resultado.Correcoes >= 2);
        Context.ChangeTracker.Clear();

        // O mesmo retrato do banco novo (as opções que saíram ficam desativadas e não entram na conta)
        using (var novo = new PeBancoVazio())
        {
            await new PeCarregadorModelo(novo.Context).CarregarAsync();
            Assert.Equal(PeReestruturacaoTest.Retrato(novo.Context), PeReestruturacaoTest.Retrato(Context));
        }

        // Os ativos de infraestrutura e de rede vão para a infraestrutura, com o tipo novo e o código de antes
        var secaoInfra = Secao("infraestrutura").Id;
        Assert.Equal((secaoInfra, "outro", "AT02"), (NoBanco(servidores.Id).SecaoId, Tipo(NoBanco(servidores.Id)), NoBanco(servidores.Id).Codigo));
        Assert.Equal((secaoInfra, "ativos_rede", "AT03"), (NoBanco(rede.Id).SecaoId, Tipo(NoBanco(rede.Id)), NoBanco(rede.Id).Codigo));
        Assert.Equal(PeCarregadorModelo.Autor, NoBanco(rede.Id).AlteradoPor);
        // O sistema e a licença (a opção desativada, o registro legível) ficam nos sistemas e serviços
        var secaoAtivos = Secao("ativos").Id;
        Assert.Equal((secaoAtivos, "sistema"), (NoBanco(sistema.Id).SecaoId, Tipo(NoBanco(sistema.Id))));
        Assert.Equal((secaoAtivos, "licenca"), (NoBanco(licenca.Id).SecaoId, Tipo(NoBanco(licenca.Id))));
        Assert.All(new[] { "infraestrutura", "rede", "contrato", "licenca" }, v => Assert.False(Opcao("ativos", "tipo", v).Ativa));
        Assert.All(new[] { "sistema", "banco_dados", "servico", "outro" }, v => Assert.True(Opcao("ativos", "tipo", v).Ativa));

        // Os passos e as seções que saíram: exclusão lógica, com os registros guardados
        Assert.All(PeReestruturacaoTest.PassosQueSairamV11, c => Assert.NotNull(Passo(c).ExcluidoEm));
        Assert.All(PeReestruturacaoTest.SecoesQueSairamV11, c => Assert.NotNull(Secao(c).ExcluidoEm));
        Assert.Equal(Secao("instrumentos_ausentes").Id, NoBanco(instrumento.Id).SecaoId);
        Assert.Equal(Secao("criterios_priorizacao").Id, NoBanco(criterios.Id).SecaoId);
        Assert.NotNull(Campo("necessidades", "areas").ExcluidoEm);
        Assert.Equal("Regulação", JsonNode.Parse(NoBanco(necessidade.Id).Dados)!["areas"]!.GetValue<string>());

        // O passo da estratégia nasce na etapa 3, com o alinhamento e as estratégias (e o registro delas)
        var passoNovo = Passo("planejamento.estrategias");
        Assert.Null(passoNovo.ExcluidoEm);
        Assert.Equal(1, passoNovo.Ordem);
        Assert.Equal(new[] { "alinhamento_petic", "estrategias" },
            Context.PeSecoes.AsNoTracking().Where(s => s.PassoId == passoNovo.Id && s.ExcluidoEm == null).OrderBy(s => s.Ordem).Select(s => s.Chave));
        Assert.Equal(Secao("estrategias").Id, NoBanco(estrategia.Id).SecaoId);
        // Os documentos de referência vão para o 1.2; os riscos e os projetos para o 2.6
        Assert.Equal(Passo("preparacao.metodologia").Id, Secao("documentos_referencia").PassoId);
        Assert.Equal(Passo("diagnostico.necessidades-tic").Id, Secao("riscos").PassoId);
        Assert.Equal(Passo("diagnostico.necessidades-tic").Id, Secao("projetos").PassoId);

        // A lista dos campos preenchidos noutro passo (as notas da priorização), na configuração
        var passoEdicao = Context.PeConfiguracoes.AsNoTracking().Single(c => c.Chave == "campos_passo_edicao").Valor;
        Assert.Contains("\"Campo\":\"gravidade\"", passoEdicao);
        Assert.Contains("planejamento.priorizacao", passoEdicao);

        // O documento segue o JSON de hoje
        var modeloPdtic = Context.PeDocModelos.AsNoTracking().Single(m => m.Tipo == "pdtic").Id;
        var capitulos = Context.PeDocCapitulos.AsNoTracking().Where(c => c.ModeloId == modeloPdtic).ToList();
        Assert.NotNull(capitulos.Single(c => c.Chave == "diagnostico_capacidade").ExcluidoEm);
        Assert.Equal("preparacao.metodologia", capitulos.Single(c => c.Chave == "documentos_referencia").PassoChave);
        Assert.Equal("planejamento.estrategias", capitulos.Single(c => c.Chave == "alinhamento").PassoChave);
        Assert.Equal("planejamento.priorizacao", capitulos.Single(c => c.Chave == "anexo_nao_priorizadas").PassoChave);
        Assert.Equal("diagnostico.necessidades-tic", capitulos.Single(c => c.Chave == "riscos").PassoChave);
        List<System.Text.Json.Nodes.JsonObject> Tabelas(string capitulo)
        {
            var id = capitulos.Single(c => c.Chave == capitulo && c.ExcluidoEm == null).Id;
            return Context.PeDocBlocos.AsNoTracking().Where(b => b.CapituloId == id && b.ExcluidoEm == null && b.Tipo == PeDominios.TipoBloco.TabelaSecao)
                .OrderBy(b => b.Ordem).ToList().Select(b => PeDocConfig.Ler(b.Config)).ToList();
        }
        Assert.Equal(new[] { "infraestrutura", "ativos" }, Tabelas("ativos").Select(PeDocConfig.Secao));
        Assert.Equal(new[] { PeDocConfig.SecaoPgia, "contratacoes" }, Tabelas("sistemas_ia").Select(PeDocConfig.Secao));
        var priorizadas = Assert.Single(Tabelas("necessidades_priorizadas"));
        Assert.Contains("area_demandante", PeDocConfig.Colunas(priorizadas)!);
        Assert.DoesNotContain("areas", PeDocConfig.Colunas(priorizadas)!);

        // A carga seguinte não faz nada
        Context.ChangeTracker.Clear();
        Assert.False((await new PeCarregadorModelo(Context).CarregarAsync()).Executou);
    }

    [Fact]
    public async Task BancoComAVersao10_OsAjustesEAsMarcasDoPassoQueSumiu_Saem()
    {
        await CarregarV10Async();
        var id = PdticDaSes();
        var agora = DateTime.UtcNow;
        var riscos = Passo("planejamento.riscos").Id;
        Context.PePdticPassos.Add(new PePdticPasso { PdticId = id, PassoId = riscos, MarcadoEm = agora, MarcadoPor = UserOrgaoSes.Email });
        Context.PePdticPassosValidacao.Add(new PePdticPassoValidacao { PdticId = id, PassoId = riscos, ValidadoEm = agora, ValidadoPor = UserOrgaoSes.Email });
        Context.PeOrgaosAjuste.Add(new PeOrgaoAjuste
        {
            OrgaoId = OrgaoSes.Id, AlvoTipo = PeDominios.AlvoAjuste.Passo, AlvoId = riscos, Situacao = "opcional", CriadoEm = agora, CriadoPor = EmailAdmin
        });
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        await new PeCarregadorModelo(Context).CarregarAsync();
        Context.ChangeTracker.Clear();

        Assert.Empty(Context.PePdticPassos.Where(p => p.PassoId == riscos));
        Assert.Empty(Context.PePdticPassosValidacao.Where(p => p.PassoId == riscos));
        Assert.Empty(Context.PeOrgaosAjuste.Where(a => a.AlvoId == riscos && a.AlvoTipo == PeDominios.AlvoAjuste.Passo));
        // A trilha do órgão segue a de hoje: o 3.1 é a estratégia
        Assert.Equal("3.1", NaTrilha(await TrilhaAsync(OrgaoSes), "planejamento.estrategias")!.Numero);
    }
}
