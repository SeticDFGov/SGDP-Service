using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Models;
using Models.Planejamento;
using service.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// Carregador do modelo inicial: a trilha da seção 7 do plano (títulos, guia, base legal,
/// tipo e a situação em cada nível) e os campos da seção 8, idempotente, sem nunca
/// sobrescrever o que o administrador mudou e sem derrubar a API quando as tabelas ainda
/// não existem (intervalo do deploy).
/// </summary>
public class PeCarregadorModeloTest : PeModeloTestBase
{
    /// <summary>
    /// A trilha do órgão desde a versão 10 do modelo inicial (a seção 7 do plano com os passos
    /// juntados na versão 9 e o passo do SGTIC e da equipe no 1.1 na versão 10: 30 no Avançado), na ordem: chave, título e a situação em Básico, Intermediário e
    /// Avançado (o = obrigatório, d = desligado). O passo juntado é obrigatório num nível quando
    /// algum dos passos de origem era.
    /// </summary>
    public static readonly (string Chave, string Titulo, string Niveis)[] TrilhaDoPlano =
    {
        ("preparacao.abrangencia", "Definir o escopo e as nomenclaturas", "o o o"),
        ("preparacao.metodologia", "Planejar a elaboração", "o o o"),
        ("preparacao.principios", "Definir os princípios e as diretrizes", "o o o"),
        ("diagnostico.pdtic-anterior", "Analisar o PDTIC anterior", "d o o"),
        ("diagnostico.referencial-estrategico", "Descrever o referencial estratégico de TIC", "d o o"),
        ("diagnostico.ambiente-tecnologico", "Descrever a organização e a capacidade de TIC", "o o o"),
        ("diagnostico.ativos", "Listar a infraestrutura, os sistemas e os serviços de TIC", "o o o"),
        ("diagnostico.swot", "Fazer a análise SWOT da TIC", "d o o"),
        ("diagnostico.necessidades-tic", "Levantar as necessidades", "o o o"),
        ("diagnostico.sistemas-ia", "Conferir os sistemas de IA", "o o o"),
        ("planejamento.estrategias", "Definir o alinhamento estratégico", "o o o"),
        ("planejamento.priorizacao", "Priorizar as necessidades", "o o o"),
        ("planejamento.metas-acoes", "Definir as metas e as ações", "o o o"),
        ("planejamento.acoes-tematicas", "Conferir os temas do decreto", "o o o"),
        ("planejamento.contratacoes", "Planejar as contratações de TIC", "o o o"),
        ("planejamento.pessoas", "Planejar as pessoas e o orçamento", "d o o"),
        ("planejamento.fatores-criticos", "Listar os fatores críticos de sucesso", "d d o"),
        ("planejamento.documento", "Conferir a prévia do documento", "o o o"),
        ("planejamento.aprovacao-sgtic", "Registrar a aprovação do SGTIC e enviar ao CGTIC", "o o o"),
        ("planejamento.deliberacao-cgtic", "Acompanhar a deliberação do CGTIC", "o o o"),
        ("planejamento.publicacao", "Registrar a publicação", "o o o"),
        ("plano-acompanhamento.quem-acompanha", "Definir quem acompanha", "o o o"),
        ("plano-acompanhamento.plano-monitoramento", "Planejar o monitoramento e a avaliação", "d o o"),
        ("monitoramento.ciclo-monitoramento", "Registrar o andamento do ciclo", "o o o"),
        ("monitoramento.relatorio-acompanhamento", "Fechar o ciclo e gerar o relatório", "d o o"),
        ("avaliacao-intermediaria.avaliacao-comite", "Fazer a avaliação intermediária", "d o o"),
        ("fechamento.licoes-aprendidas", "Registrar os resultados finais", "o o o"),
        ("fechamento.aprovacao-autoridade", "Registrar as aprovações finais", "o o o"),
    };

    // ── Conteúdo ──────────────────────────────────────────────────────────────

    [Fact]
    public void Carga_TresNiveis_SeteEtapas_TrintaPassos_ESecoesCamposEOpcoesDaSecao8()
    {
        Assert.Equal(new[] { "basico", "intermediario", "avancado" },
            Context.PeNiveis.OrderBy(n => n.Ordem).Select(n => n.Codigo));
        Assert.Equal(new[] { "Básico", "Intermediário", "Avançado" },
            Context.PeNiveis.OrderBy(n => n.Ordem).Select(n => n.Nome));

        Assert.Equal(new[] { "Preparar o PDTIC", "Fazer o diagnóstico", "Planejar", "Planejar o acompanhamento", "Monitorar",
                "Avaliar no meio da vigência", "Encerrar o PDTIC" },
            Context.PeEtapas.OrderBy(e => e.Ordem).Select(e => e.Titulo));
        var etapas = Context.PeEtapas.OrderBy(e => e.Ordem).ToList();
        // Versão 9: os passos juntados (eram 10, 12, 13, 6, 2, 3 e 4, 50 no total); versão 10: o SGTIC e a equipe no 1.1
        // Versão 11 (segunda rodada da SBGP): a estratégia vai para a etapa 3, no lugar dos critérios; os riscos vão para o 2.6
        Assert.Equal(new[] { 3, 7, 11, 2, 2, 1, 2 }, etapas.Select(e => Context.PePassos.Count(p => p.EtapaId == e.Id)));

        Assert.Equal(28, Context.PePassos.Count());
        // Do PDTIC; as seções do DF e do PETIC-DF (versão 2) têm teste próprio no PeReferenciaisCargaTest. Versão 10:
        // saem o plano de trabalho, as partes interessadas, o cronograma e a aprovação do plano (eram 68 seções), os
        // campos deles e o modelo adotado e os métodos complementares da metodologia (eram 346 campos e 262 opções)
        // Versão 11: saem 6 seções e entram 5 (eram 64 seções, 324 campos e 248 opções)
        Assert.Equal(63, Context.PeSecoes.Count(s => s.Escopo == PeDominios.Escopo.Pdtic));
        Assert.Equal(331, Context.PeCampos.Count(c => c.Secao!.Escopo == PeDominios.Escopo.Pdtic));
        Assert.Equal(253, Context.PeOpcoes.Count(o => o.Campo!.Secao!.Escopo == PeDominios.Escopo.Pdtic));
        Assert.All(Context.PePassos.ToList(), p => Assert.True(p.Sistema));
        Assert.All(Context.PeCampos.ToList(), c => Assert.True(c.Sistema));

        // Cada item tem uma linha por nível
        Assert.Equal(28 * 3, Context.PePassosNivel.Count());
        Assert.Equal(63 * 3, Context.PeSecoesNivel.Count());
        Assert.Equal(331 * 3, Context.PeCamposNivel.Count());
    }

    [Fact]
    public void Trilha_EhADaSecao7DoPlano_NaOrdem_ComOsTitulosEASituacaoEmCadaNivel()
    {
        var passos = Context.PePassos.Include(p => p.Etapa).ToList()
            .OrderBy(p => p.Etapa!.Ordem).ThenBy(p => p.Ordem).ToList();

        Assert.Equal(TrilhaDoPlano.Select(t => t.Chave), passos.Select(p => p.Chave));
        foreach (var (chave, titulo, niveis) in TrilhaDoPlano)
        {
            Assert.Equal(titulo, passos.Single(p => p.Chave == chave).Titulo);
            Assert.Equal(niveis, SituacoesDoPasso(chave));
        }
    }

    [Theory]
    [InlineData("preparacao.abrangencia", "1.1 e 1.2", "art. 8º, §§ 1º e 2º", "dados")]
    [InlineData("preparacao.metodologia", "1.3", null, "dados")]
    [InlineData("planejamento.estrategias", "1.4 e 1.5", "art. 9º, § 1º, do Decreto nº 48.899/2026", "dados")]
    [InlineData("diagnostico.ambiente-tecnologico", "2.3 e 2.5", "art. 12, § 2º, I", "dados")]
    [InlineData("diagnostico.ativos", "Anexo X, item 19", "art. 12, § 2º, II", "dados")]
    [InlineData("diagnostico.necessidades-tic", "2.6 a 2.14", "art. 12, § 2º, III, e art. 9º, § 1º, do Decreto nº 48.899/2026", "dados")]
    [InlineData("planejamento.pessoas", "3.4 e 3.5", null, "dados")]
    [InlineData("plano-acompanhamento.quem-acompanha", "4.1 e 4.2", null, "dados")]
    [InlineData("plano-acompanhamento.plano-monitoramento", "4.3 a 4.6", null, "dados")]
    [InlineData("planejamento.acoes-tematicas", null, "art. 12, § 2º, V, VI e IX", "conferencia_temas")]
    [InlineData("planejamento.contratacoes", "2.10 e 3.5", "art. 12, § 1º, e § 2º, IV", "dados")]
    [InlineData("planejamento.documento", "3.8", null, "documento")]
    [InlineData("planejamento.aprovacao-sgtic", "3.9", "art. 7º, V, do Decreto nº 48.899/2026", "envio")]
    [InlineData("planejamento.deliberacao-cgtic", null, "art. 5º", "deliberacao")]
    [InlineData("planejamento.publicacao", "3.10", null, "publicacao")]
    [InlineData("monitoramento.ciclo-monitoramento", "5.1", null, "monitoramento")]
    [InlineData("avaliacao-intermediaria.avaliacao-comite", "6.1 a 6.3", null, "dados")]
    [InlineData("fechamento.licoes-aprendidas", "7.1 e 7.2", null, "dados")]
    [InlineData("fechamento.aprovacao-autoridade", "7.3 e 7.4", null, "aprovacao")]
    public void Passo_TemGuiaBaseLegalETipo(string chave, string? guia, string? baseLegal, string tipo)
    {
        var passo = Passo(chave);

        Assert.Equal(guia, passo.ReferenciaGuia);
        Assert.Equal(baseLegal, passo.BaseLegal);
        Assert.Equal(tipo, passo.Tipo);
        // Desde a versão 9, o "o que fazer" pode ficar vazio (quando o título já diz tudo)
        Assert.NotNull(passo.OQueFazer);
    }

    [Fact]
    public void Travados_SaoOsNoveConteudosDoArt12_ObrigatoriosEmTodosOsNiveis()
    {
        var travados = Context.PePassos.Where(p => p.Travado).ToList();

        Assert.Equal(
            new[] { "diagnostico.ambiente-tecnologico", "diagnostico.ativos", "diagnostico.necessidades-tic",
                "diagnostico.sistemas-ia", "planejamento.acoes-tematicas", "planejamento.contratacoes", "planejamento.metas-acoes" },
            travados.Select(p => p.Chave).OrderBy(c => c));
        Assert.All(travados, p => Assert.Equal("o o o", SituacoesDoPasso(p.Chave)));
        Assert.All(travados, p => Assert.False(p.AceitaNaoSeAplica));

        // Os nove incisos cobertos, V, VI e IX no passo de conferência dos temas e VIII no dos sistemas de IA
        var incisos = travados.SelectMany(p => p.IncisoDecreto!.Split(',')).OrderBy(i => i).ToList();
        Assert.Equal(PeDominios.Inciso.Todos.OrderBy(i => i), incisos);
        Assert.Equal("V,VI,IX", Passo("planejamento.acoes-tematicas").IncisoDecreto);
        Assert.Equal("VIII", Passo("diagnostico.sistemas-ia").IncisoDecreto);

        // Seções travadas e o campo principal delas: nunca desligados
        var secoes = Context.PeSecoes.Where(s => s.Travada).ToList();
        // Versão 11: as aquisições de IA saem (as contratações marcam o que envolve IA); a infraestrutura entra no inciso II
        Assert.Equal(new[] { "acoes", "ativos", "contratacoes", "diagnostico_ambiente", "infraestrutura", "metas", "necessidades" },
            secoes.Select(s => s.Chave).OrderBy(c => c));
        foreach (var secao in secoes)
        {
            Assert.DoesNotContain("d", SituacoesDaSecao(secao.Chave));
            var principal = Context.PeCampos.Single(c => c.SecaoId == secao.Id && c.Principal);
            Assert.DoesNotContain("d", SituacoesDoCampo(secao.Chave, principal.Chave));
        }
    }

    [Fact]
    public void TodaSecao_TemUmCampoPrincipal()
    {
        foreach (var secao in Context.PeSecoes.ToList())
            Assert.Single(Context.PeCampos.Where(c => c.SecaoId == secao.Id && c.Principal));
    }

    [Fact]
    public void Temas_OsTresDoDecretoSaoDoSistemaETravados_ENoCampoTravado()
    {
        var tema = Campo("acoes", "tema");
        Assert.True(tema.Travado);
        Assert.Equal(PeDominios.TipoCampo.ListaMultipla, tema.Tipo);
        Assert.Equal("o o o", SituacoesDoCampo("acoes", "tema"));

        var opcoes = Context.PeOpcoes.Where(o => o.CampoId == tema.Id).OrderBy(o => o.Ordem).ToList();
        Assert.Equal(new[] { "seguranca", "transformacao_digital", "governanca_dados" },
            opcoes.Where(o => o.Travada).Select(o => o.Valor));
        Assert.All(opcoes, o => Assert.True(o.Sistema));
        Assert.Contains("(inciso V)", opcoes[0].Rotulo);
        Assert.Contains("(inciso VI)", opcoes[1].Rotulo);
        Assert.Contains("(inciso IX)", opcoes[2].Rotulo);
    }

    [Fact]
    public void Prioridade_GutDe1a5_ProdutoDosTresCriterios()
    {
        // O front acha a prioridade pelo cálculo (produto ou soma ponderada) e os critérios
        // pelas chaves em Config.campos: números de 1 a 5
        var prioridade = Campo("necessidades", "prioridade");
        Assert.Equal(PeDominios.TipoCampo.Calculado, prioridade.Tipo);
        Assert.Equal(PeDominios.Calculo.Produto, PeConfigCampo.TipoDoCalculo(prioridade.Config));
        Assert.Equal(new[] { "gravidade", "urgencia", "tendencia" }, PeConfigCampo.CamposDoCalculo(prioridade.Config));
        Assert.Single(Context.PeCampos.ToList().Where(c => c.Tipo == PeDominios.TipoCampo.Calculado
            && PeConfigCampo.TipoDoCalculo(c.Config) is PeDominios.Calculo.Produto or PeDominios.Calculo.SomaPonderada));

        foreach (var criterio in new[] { "gravidade", "urgencia", "tendencia" })
        {
            var campo = Campo("necessidades", criterio);
            Assert.Equal(PeDominios.TipoCampo.Numero, campo.Tipo);
            using var config = JsonDocument.Parse(campo.Config);
            Assert.Equal(1, config.RootElement.GetProperty("min").GetInt32());
            Assert.Equal(5, config.RootElement.GetProperty("max").GetInt32());
            Assert.Equal(0, config.RootElement.GetProperty("casas").GetInt32());
            // GUT só nos níveis Intermediário e Avançado; no Básico, a prioridade simples
            Assert.Equal("d o o", SituacoesDoCampo("necessidades", criterio));
        }
        Assert.Equal("o d d", SituacoesDoCampo("necessidades", "prioridade_simples"));
    }

    [Fact]
    public void NivelDeRisco_MatrizProbabilidadeXImpacto_ComBaixoMedioEAlto()
    {
        var nivel = Campo("riscos", "nivel");
        Assert.Equal(PeDominios.Calculo.NivelRisco, PeConfigCampo.TipoDoCalculo(nivel.Config));
        Assert.Equal(new[] { "probabilidade", "impacto" }, PeConfigCampo.CamposDoCalculo(nivel.Config));
        Assert.Equal(new[] { "baixo", "medio", "alto" },
            Context.PeOpcoes.Where(o => o.CampoId == nivel.Id).OrderBy(o => o.Ordem).Select(o => o.Valor));

        using var config = JsonDocument.Parse(nivel.Config);
        var matriz = config.RootElement.GetProperty("matriz");
        Assert.Equal("baixo", matriz.GetProperty("baixa").GetProperty("baixo").GetString());
        Assert.Equal("medio", matriz.GetProperty("baixa").GetProperty("alto").GetString());
        Assert.Equal("medio", matriz.GetProperty("media").GetProperty("medio").GetString());
        Assert.Equal("alto", matriz.GetProperty("alta").GetProperty("medio").GetString());
        Assert.Equal("alto", matriz.GetProperty("alta").GetProperty("alto").GetString());
    }

    [Theory]
    // "Básico: ..." da seção 8 do plano: os campos ligados no Básico
    [InlineData("ativos", "nome,tipo,situacao")]
    // Versão 11: a área demandante (no lugar das áreas) e os projetos, opcionais no Básico
    [InlineData("necessidades", "descricao,tipo,area_demandante,projetos,objetivo_petic,prioridade_simples")]
    [InlineData("acoes", "descricao,tema,responsavel,conclusao,situacao")]
    [InlineData("riscos", "descricao,nivel_simples,acao_preventiva,responsavel")]
    [InlineData("equipe_elaboracao", "nome")]
    public void Basico_LigaSoOsCamposQueOPlanoMarca(string secao, string campos)
    {
        var id = Secao(secao).Id;
        var basico = NivelId("basico");
        var ligados = Context.PeCampos.Where(c => c.SecaoId == id).ToList()
            .Where(c => Context.PeCamposNivel.Any(n => n.CampoId == c.Id && n.NivelId == basico && n.Situacao != "desligado"))
            .OrderBy(c => c.Ordem)
            .Select(c => c.Chave);

        Assert.Equal(campos.Split(',').OrderBy(c => c), ligados.OrderBy(c => c));
    }

    [Fact]
    public void ObjetivoDoPetic_OpcionalNoBasico_ObrigatorioNosOutros()
    {
        Assert.Equal("p o o", SituacoesDoCampo("necessidades", "objetivo_petic"));
        Assert.Equal("p o o", SituacoesDoCampo("metas", "objetivo_petic"));
    }

    [Fact]
    public void Configuracoes_VersaoDoModeloEPeriodicidadeTrimestral()
    {
        // Versão 10: as considerações da SBGP (a 9 trouxe a trilha com os passos juntados; a 8, da F3, o modo dos níveis; a 7, da F1, as
        // correções da revisão final; a 6, da E7 rodada B, as seções por ciclo, os modelos do RA e do RR
        // e as configurações do acompanhamento)
        Assert.Equal("11", Context.PeConfiguracoes.Single(c => c.Chave == PeConfiguracao.ChaveVersaoModelo).Valor);
        // E o resumo do JSON carregado (a mesma versão com outro JSON regrava os textos)
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(PeCarregadorModelo.Resumo(PeCarregadorModelo.LerSeed())),
            Context.PeConfiguracoes.Single(c => c.Chave == PeConfiguracao.ChaveHashModelo).Valor);
        Assert.Equal("\"trimestral\"",
            Context.PeConfiguracoes.Single(c => c.Chave == PeConfiguracao.ChavePeriodicidadeMonitoramento).Valor);
        Assert.Equal("15", Context.PeConfiguracoes.Single(c => c.Chave == PeConfiguracao.ChavePrazoFechamentoCiclo).Valor);
        Assert.Equal("90", Context.PeConfiguracoes.Single(c => c.Chave == PeConfiguracao.ChaveDiasAvaliacaoFinal).Valor);
    }

    [Fact]
    public void Json_EmbutidoNaAplicacao_SemTravessao()
    {
        using var stream = typeof(PeCarregadorModelo).Assembly.GetManifestResourceStream(PeCarregadorModelo.Recurso);
        Assert.NotNull(stream);
        var texto = new StreamReader(stream!).ReadToEnd();

        Assert.DoesNotContain('\u2014', texto);
        Assert.DoesNotContain('\u2013', texto);
        Assert.Equal(PeCarregadorModelo.VersaoDaRodada2, PeCarregadorModelo.LerSeed(texto).Versao);
    }

    // ── Idempotência e "nunca sobrescreve" ────────────────────────────────────

    [Fact]
    public async Task SegundaCarga_NaoFazNada()
    {
        var resultado = await new PeCarregadorModelo(Context).CarregarAsync();

        Assert.False(resultado.Executou);
        Assert.Equal(PeCarregadorModelo.VersaoDaRodada2, resultado.VersaoAnterior);
        Assert.Equal(28, Context.PePassos.Count());
        // 331 do PDTIC (com o logotipo da versão 3; versão 10 sem os 22 que saíram; versão 11 com os da segunda rodada) e
        // 33 do DF e do PETIC-DF (versão 2)
        Assert.Equal(364, Context.PeCampos.Count());
        Assert.Equal(3, Context.PeNiveis.Count());
    }

    [Fact]
    public async Task VersaoNova_SoAcrescentaOQueFalta_NaoMudaAEstruturaQueOAdministradorMudou_ERegravaOsTextos()
    {
        // O administrador renomeia um passo, muda a situação de um campo e desativa uma opção
        await Modelo.AtualizarPassoAsync(Passo("preparacao.abrangencia").Id, new api.Planejamento.PePassoAtualizarDTO
        {
            Titulo = "Defina os nomes usados pelo órgão",
            Informados = new HashSet<string> { "Titulo" }
        }, EmailAdmin);
        await Modelo.DefinirSituacaoCampoAsync(Campo("ativos", "descricao").Id, Todos("obrigatorio"), EmailAdmin);
        await Modelo.AtualizarOpcaoAsync(Opcao("ativos", "tipo", "servico").Id,
            new api.Planejamento.PeOpcaoAtualizarDTO { Ativa = false, Informados = new HashSet<string> { "Ativa" } }, EmailAdmin);

        // A versão seguinte do JSON traz um campo novo numa seção que já existe
        var seed = PeCarregadorModelo.LerSeed();
        seed.Versao++;
        var ativos = seed.Etapas.SelectMany(e => e.Passos).SelectMany(p => p.Secoes).Single(s => s.Chave == "ativos");
        ativos.Campos.Add(new PeSeedCampo { Chave = "fornecedor", Rotulo = "Fornecedor", Tipo = PeDominios.TipoCampo.TextoCurto });

        var resultado = await new PeCarregadorModelo(Context).CarregarAsync(seed);

        Assert.True(resultado.Executou);
        Assert.Equal(1, resultado.Campos);
        Assert.Equal(0, resultado.Passos + resultado.Secoes + resultado.Niveis + resultado.Etapas);
        Assert.Equal("o o o", SituacoesDoCampo("ativos", "fornecedor"));
        Assert.Equal(seed.Versao.ToString(), Context.PeConfiguracoes.AsNoTracking().Single(c => c.Chave == PeConfiguracao.ChaveVersaoModelo).Valor);

        // A estrutura que o administrador mudou fica; desde a versão 9, os textos voltam aos do JSON
        Assert.Equal(seed.Etapas[0].Passos[0].Titulo, Passo("preparacao.abrangencia").Titulo);
        Assert.Equal(1, resultado.Textos);
        Assert.Equal("o o o", SituacoesDoCampo("ativos", "descricao"));
        Assert.False(Opcao("ativos", "tipo", "servico").Ativa);
    }

    [Fact]
    public async Task VersaoJaCarregada_NaoRecriaNemItemQueSumiu()
    {
        // Mesmo que alguém apague uma opção direto no banco, a versão 1 já carregada não é refeita
        var opcao = Context.PeOpcoes.Single(o => o.Id == Opcao("ativos", "tipo", "banco_dados").Id);
        Context.PeOpcoes.Remove(opcao);
        await Context.SaveChangesAsync();

        var resultado = await new PeCarregadorModelo(Context).CarregarAsync();

        Assert.False(resultado.Executou);
        Assert.Empty(Context.PeOpcoes.Where(o => o.Id == opcao.Id));
    }

    // ── Validação do JSON ─────────────────────────────────────────────────────

    [Fact]
    public void Json_PassoTravadoDesligado_Recusa()
    {
        var seed = PeCarregadorModelo.LerSeed();
        seed.Etapas[1].Passos.Single(p => p.Chave == "diagnostico.ativos").Niveis =
            JsonSerializer.SerializeToElement(new { basico = "desligado", intermediario = "obrigatorio", avancado = "obrigatorio" });

        var ex = Assert.Throws<InvalidOperationException>(() => PeCarregadorModelo.ValidarSeed(seed));
        Assert.Contains("diagnostico.ativos", ex.Message);
    }

    [Fact]
    public void Json_SecaoSemCampoPrincipal_Recusa()
    {
        var seed = PeCarregadorModelo.LerSeed();
        var secao = seed.Etapas[0].Passos[0].Secoes[0];
        secao.Campos.ForEach(c => c.Principal = false);

        Assert.Throws<InvalidOperationException>(() => PeCarregadorModelo.ValidarSeed(seed));
    }

    [Fact]
    public void Json_ChaveRepetida_Recusa()
    {
        var seed = PeCarregadorModelo.LerSeed();
        seed.Etapas[0].Passos[1].Secoes[0].Chave = seed.Etapas[0].Passos[0].Secoes[0].Chave;

        Assert.Throws<InvalidOperationException>(() => PeCarregadorModelo.ValidarSeed(seed));
    }

    [Fact]
    public async Task Json_ConfigInvalido_RecusaSemGravarNada()
    {
        using var vazio = new PeBancoVazio();
        var seed = PeCarregadorModelo.LerSeed();
        var prioridade = seed.Etapas.SelectMany(e => e.Passos).SelectMany(p => p.Secoes)
            .Single(s => s.Chave == "necessidades").Campos.Single(c => c.Chave == "prioridade");
        prioridade.Config = JsonSerializer.SerializeToElement(new { calculo = "produto", campos = new[] { "gravidade", "nao_existe" } });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => new PeCarregadorModelo(vazio.Context).CarregarAsync(seed));
        Assert.Contains("necessidades.prioridade", ex.Message);
        Assert.Empty(vazio.Context.PePassos);
    }

    // ── Subida da API sem as tabelas (intervalo do deploy) ────────────────────

    [Fact]
    public async Task ServicoDeSubida_SemAsTabelas_RegistraEDevolveFalso_SemLancar()
    {
        var servicos = new ServiceCollection();
        var nome = Guid.NewGuid().ToString();
        servicos.AddScoped<AppDbContext>(_ => new ContextoSemTabelasPe(
            new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(nome).Options));
        servicos.AddScoped<PeCarregadorModelo>();
        await using var provedor = servicos.BuildServiceProvider();

        var servico = new PeCarregadorModeloHostedService(provedor.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<PeCarregadorModeloHostedService>.Instance);

        Assert.False(await servico.TentarAsync(CancellationToken.None));
    }

    [Fact]
    public async Task ServicoDeSubida_ComAsTabelas_Carrega()
    {
        using var vazio = new PeBancoVazio();
        var servicos = new ServiceCollection();
        servicos.AddScoped<AppDbContext>(_ => new AppDbContext(vazio.Opcoes));
        servicos.AddScoped<PeCarregadorModelo>();
        await using var provedor = servicos.BuildServiceProvider();

        var servico = new PeCarregadorModeloHostedService(provedor.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<PeCarregadorModeloHostedService>.Instance);

        Assert.True(await servico.TentarAsync(CancellationToken.None));
        Assert.Equal(28, vazio.Context.PePassos.Count());
        // A segunda tentativa (outra réplica subindo) é só a leitura da versão
        Assert.True(await servico.TentarAsync(CancellationToken.None));
        Assert.Equal(28, vazio.Context.PePassos.Count());
    }

    [Fact]
    public void ServicoDeSubida_EsperaCadaVezMais_AteDezMinutos()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), PeCarregadorModeloHostedService.Esperas[0]);
        Assert.Equal(TimeSpan.FromMinutes(10), PeCarregadorModeloHostedService.Esperas[^1]);
    }

    /// <summary>AppDbContext sem as entidades do módulo: ler uma tabela pe_ lança (como a tabela ausente).</summary>
    private sealed class ContextoSemTabelasPe : AppDbContext
    {
        public ContextoSemTabelasPe(DbContextOptions<AppDbContext> options) : base(options) { }

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
            foreach (var tipo in modelBuilder.Model.GetEntityTypes().Select(t => t.ClrType)
                         .Where(t => t.Namespace == typeof(PeNivel).Namespace).ToList())
                modelBuilder.Ignore(tipo);
        }
    }
}

/// <summary>Banco InMemory novo, sem nada carregado.</summary>
internal sealed class PeBancoVazio : IDisposable
{
    public DbContextOptions<AppDbContext> Opcoes { get; } =
        new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

    private AppDbContext? _context;

    public AppDbContext Context => _context ??= new AppDbContext(Opcoes);

    public void Dispose() => _context?.Dispose();
}
