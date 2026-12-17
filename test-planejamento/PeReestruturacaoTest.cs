using System.Text.Json;
using api.Planejamento;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Planejamento;
using service.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// Versão 9 do modelo inicial (revisão dos textos e dos passos, 2026-10-20): a trilha do órgão com
/// os passos juntados (50 para 31 no Avançado) e a aprovação como a última seção do passo que ela
/// aprova; versão 10 (considerações da SBGP, 2026-12-03): o passo do SGTIC e da equipe no 1.1 (30
/// passos no Avançado) e as seções do plano de trabalho, das partes interessadas, do cronograma e da
/// aprovação do plano de trabalho fora do modelo. Um banco com o modelo da versão 8 (o JSON de antes,
/// em Fixtures/modelo-inicial-v8.json) ou da versão 9 (o do main de 2026-12-03, em
/// Fixtures/modelo-inicial-v9.json, com o documento e os fluxos dele) passa sozinho, na carga, à
/// trilha nova: fica igual a um banco novo (estrutura, textos, documento e fluxos), os passos, as
/// seções e os campos que sumiram saem por exclusão lógica, o que é do órgão vai para o passo novo
/// (registros, capítulos do documento) e o que valia só para o passo que sumiu é descartado. Desde a
/// versão 9, o JSON mudado na mesma versão (o resumo gravado) regrava os textos.
/// </summary>
public class PeReestruturacaoTest : PeModeloTestBase
{
    public PeReestruturacaoTest() : base(carregar: false)
    {
    }

    /// <summary>Os passos de antes que viraram seções de outro passo (chave antiga, chave nova).</summary>
    public static readonly (string Antigo, string Novo)[] PassosJuntados =
    {
        ("preparacao.nomes", "preparacao.abrangencia"),
        ("preparacao.sgtic", "preparacao.abrangencia"),
        ("preparacao.equipe", "preparacao.abrangencia"),
        ("preparacao.plano-trabalho", "preparacao.metodologia"),
        ("preparacao.aprovacao-plano-trabalho", "preparacao.metodologia"),
        ("preparacao.documentos-referencia", "preparacao.estrategias"),
        ("diagnostico.capacidade", "diagnostico.ambiente-tecnologico"),
        ("diagnostico.plano-levantamento", "diagnostico.necessidades-tic"),
        ("diagnostico.necessidades-informacao", "diagnostico.necessidades-tic"),
        ("diagnostico.inventario", "diagnostico.necessidades-tic"),
        ("diagnostico.aprovacao-inventario", "diagnostico.necessidades-tic"),
        ("planejamento.orcamento", "planejamento.pessoas"),
        ("plano-acompanhamento.plano-execucao", "plano-acompanhamento.quem-acompanha"),
        ("plano-acompanhamento.plano-avaliacao", "plano-acompanhamento.plano-monitoramento"),
        ("plano-acompanhamento.plano-acompanhamento", "plano-acompanhamento.plano-monitoramento"),
        ("plano-acompanhamento.aprovacao-acompanhamento", "plano-acompanhamento.plano-monitoramento"),
        ("avaliacao-intermediaria.resultados-intermediarios", "avaliacao-intermediaria.avaliacao-comite"),
        ("avaliacao-intermediaria.comparacao-metas", "avaliacao-intermediaria.avaliacao-comite"),
        ("fechamento.indicadores-finais", "fechamento.licoes-aprendidas"),
        ("fechamento.aprovacao-comite", "fechamento.aprovacao-autoridade")
    };

    /// <summary>As seções que saíram do modelo na versão 10 (com os registros guardados, fora de qualquer tela).</summary>
    public static readonly string[] SecoesQueSairam = { "plano_trabalho", "partes_interessadas", "cronograma_elaboracao", "aprovacao_plano_trabalho" };

    /// <summary>Versão 11 (segunda rodada da SBGP): as seções que saíram, as que entraram e os passos que saíram.</summary>
    public static readonly string[] SecoesQueSairamV11 =
        { "instrumentos_ausentes", "checklist_referencial", "capacidade_execucao", "consolidacao_inventario", "aquisicoes_ia", "criterios_priorizacao" };

    public static readonly string[] SecoesNovasV11 = { "fluxos_orgao", "quadro_pessoal_unidades", "infraestrutura", "areas_demandantes", "programas" };

    public static readonly string[] PassosQueSairamV11 = { "preparacao.estrategias", "planejamento.criterios-priorizacao", "planejamento.riscos" };

    private static string Fixture(string arquivo) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", arquivo));

    /// <summary>O modelo inicial da versão 8 (o JSON de antes da revisão), guardado nos testes.</summary>
    private static PeSeedModelo SeedV8() => PeCarregadorModelo.LerSeed(Fixture("modelo-inicial-v8.json"));

    /// <summary>O modelo inicial, o documento e os fluxos da versão 9 (os do main de 2026-12-03), guardados nos testes.</summary>
    private static PeSeedModelo SeedV9() => PeCarregadorModelo.LerSeed(Fixture("modelo-inicial-v9.json"));

    private static PeSeedDocumentos DocumentosV9() => PeDocSeed.Ler(Fixture("documento-inicial-v9.json"));

    private static PeSeedFluxos FluxosV9() => PeFluxoSeed.Ler(Fixture("fluxos-inicial-v9.json"));

    /// <summary>O modelo do documento com o passo de cada capítulo como era na versão 8.</summary>
    private static PeSeedDocumentos DocumentosV8()
    {
        var antes = new Dictionary<(string Tipo, string Capitulo), string>
        {
            [("pdtic", "documentos_referencia")] = "preparacao.documentos-referencia",
            [("pdtic", "diagnostico_capacidade")] = "diagnostico.capacidade",
            [("pdtic", "necessidades_levantamento")] = "diagnostico.necessidades-informacao",
            [("pdtic", "orcamento")] = "planejamento.orcamento",
            [("pdtic", "anexo_plano_trabalho")] = "preparacao.plano-trabalho",
            [("ra", "avaliacao_metas")] = "avaliacao-intermediaria.resultados-intermediarios",
            [("ra", "execucao_orcamentaria")] = "avaliacao-intermediaria.comparacao-metas",
            [("ra", "pessoas")] = "avaliacao-intermediaria.comparacao-metas"
        };
        // O documento da versão 10 (o de hoje cita o passo da estratégia na etapa 3, que a versão 8 não tem)
        var documentos = PeDocSeed.Ler(Fixture("documento-inicial-v10.json"));
        void Trocar(string tipo, IEnumerable<PeSeedDocCapitulo> capitulos)
        {
            foreach (var capitulo in capitulos)
            {
                if (antes.TryGetValue((tipo, capitulo.Chave), out var passo)) capitulo.Passo = passo;
                Trocar(tipo, capitulo.Subcapitulos);
            }
        }
        foreach (var modelo in documentos.Modelos) Trocar(modelo.Tipo, modelo.Capitulos);
        return documentos;
    }

    /// <summary>
    /// O retrato do modelo (só os itens do sistema, sem ids): etapas, passos (não apagados), seções,
    /// campos e opções com os textos, a situação em cada nível, a ordem e o tipo, e o passo de cada
    /// capítulo do documento.
    /// </summary>
    internal static List<string> Retrato(AppDbContext context)
    {
        var niveis = context.PeNiveis.AsNoTracking().ToDictionary(n => n.Id, n => n.Codigo);
        string Sit(IEnumerable<IPeSituacaoNivel> linhas) =>
            string.Join(",", linhas.OrderBy(l => niveis[l.NivelId]).Select(l => $"{niveis[l.NivelId]}={l.Situacao}"));
        var saida = new List<string>();
        saida.AddRange(context.PeNiveis.AsNoTracking().OrderBy(n => n.Ordem).Select(n => $"nivel {n.Codigo} {n.Nome} {n.Descricao}"));
        var etapas = context.PeEtapas.AsNoTracking().ToDictionary(e => e.Id);
        saida.AddRange(etapas.Values.OrderBy(e => e.Ordem).Select(e => $"etapa {e.Chave} {e.Ordem} {e.Titulo} {e.Descricao} {e.ReferenciaGuia}"));
        var passos = context.PePassos.AsNoTracking().Include(p => p.Niveis).Where(p => p.Sistema && p.ExcluidoEm == null).ToList();
        var chaveDoPasso = passos.ToDictionary(p => p.Id, p => p.Chave);
        saida.AddRange(passos.OrderBy(p => etapas[p.EtapaId].Ordem).ThenBy(p => p.Ordem).Select(p =>
            $"passo {etapas[p.EtapaId].Chave} {p.Ordem} {p.Chave} {p.Tipo} {p.Travado} {p.IncisoDecreto} {p.AceitaNaoSeAplica} [{Sit(p.Niveis)}] "
            + $"{p.Titulo} | {p.OQueFazer} | {p.BaseLegal} | {p.ReferenciaGuia}"));
        var secoes = context.PeSecoes.AsNoTracking().Include(s => s.Niveis).Where(s => s.Sistema && s.ExcluidoEm == null).ToList();
        saida.AddRange(secoes.OrderBy(s => s.Chave).Select(s =>
            $"secao {s.Chave} {(s.PassoId is long id ? chaveDoPasso.GetValueOrDefault(id, "?") : "-")} {s.Ordem} {s.Tipo} [{Sit(s.Niveis)}] {s.Titulo} | {s.Ajuda}"));
        var chaveDaSecao = secoes.ToDictionary(s => s.Id, s => s.Chave);
        var campos = context.PeCampos.AsNoTracking().Include(c => c.Niveis).Where(c => c.Sistema && c.ExcluidoEm == null).ToList()
            .Where(c => chaveDaSecao.ContainsKey(c.SecaoId)).ToList();
        saida.AddRange(campos.OrderBy(c => chaveDaSecao[c.SecaoId]).ThenBy(c => c.Ordem).Select(c =>
            $"campo {chaveDaSecao[c.SecaoId]}.{c.Chave} {c.Ordem} {c.Tipo} {c.Principal} [{Sit(c.Niveis)}] {c.Rotulo} | {c.Ajuda} | {c.Config} | {c.Largura}"));
        var chaveDoCampo = campos.ToDictionary(c => c.Id, c => $"{chaveDaSecao[c.SecaoId]}.{c.Chave}");
        // Desde a versão 11, só as opções ativas: a opção que saiu do modelo fica desativada no banco que já tinha o
        // modelo (os registros que a usam continuam legíveis) e não existe no banco novo
        saida.AddRange(context.PeOpcoes.AsNoTracking().Where(o => o.Sistema && o.Ativa).ToList().Where(o => chaveDoCampo.ContainsKey(o.CampoId))
            .OrderBy(o => chaveDoCampo[o.CampoId]).ThenBy(o => o.Ordem).Select(o => $"opcao {chaveDoCampo[o.CampoId]}.{o.Valor} {o.Rotulo} {o.Ativa}"));
        var modelos = context.PeDocModelos.AsNoTracking().ToDictionary(m => m.Id, m => m.Tipo);
        var capitulos = context.PeDocCapitulos.AsNoTracking().Where(c => c.ExcluidoEm == null).ToList();
        saida.AddRange(capitulos.OrderBy(c => modelos[c.ModeloId]).ThenBy(c => c.Chave)
            .Select(c => $"capitulo {modelos[c.ModeloId]}.{c.Chave} {c.PassoChave}"));
        // Desde a versão 10: os blocos (a ordem, o tipo e o config) e as definições dos fluxos do guia
        var chaveDoCapitulo = capitulos.ToDictionary(c => c.Id, c => $"{modelos[c.ModeloId]}.{c.Chave}");
        saida.AddRange(context.PeDocBlocos.AsNoTracking().Where(b => b.ExcluidoEm == null).ToList().Where(b => chaveDoCapitulo.ContainsKey(b.CapituloId))
            .OrderBy(b => chaveDoCapitulo[b.CapituloId]).ThenBy(b => b.Ordem)
            .Select(b => $"bloco {chaveDoCapitulo[b.CapituloId]} {b.Ordem} {b.Tipo} {PeDocMarcadores.Canonico(System.Text.Json.Nodes.JsonNode.Parse(b.Config))}"));
        saida.AddRange(context.PeFluxosModelo.AsNoTracking().ToList().OrderBy(f => f.Chave)
            .Select(f => $"fluxo {f.Chave} {f.Nome} {PeFluxoService.Canonico(f.Definicao)}"));
        return saida;
    }

    private async Task CarregarV8Async() => await new PeCarregadorModelo(Context).CarregarAsync(SeedV8(), DocumentosV8());

    private long PdticDaSes()
    {
        var pdtic = new PePdtic { OrgaoId = OrgaoSes.Id, Versao = "1.0", CriadoEm = DateTime.UtcNow, CriadoPor = AutorSemente };
        Context.PePdtics.Add(pdtic);
        Context.SaveChanges();
        return pdtic.Id;
    }

    [Fact]
    public async Task Fixture_EhAVersao8_Com50Passos()
    {
        var v8 = SeedV8();
        Assert.Equal(PeCarregadorModelo.VersaoDoModoLivre, v8.Versao);
        Assert.Equal(50, v8.Etapas.Sum(e => e.Passos.Count));
        var hoje = PeCarregadorModelo.LerSeed();
        Assert.Equal(PeCarregadorModelo.VersaoDaRodada2, hoje.Versao);
        Assert.Equal(28, hoje.Etapas.Sum(e => e.Passos.Count));
        // Toda chave de passo da versão 8 continua no JSON ou está na lista dos juntados
        var novas = hoje.Etapas.SelectMany(e => e.Passos).Select(p => p.Chave).ToHashSet();
        var antigas = v8.Etapas.SelectMany(e => e.Passos).Select(p => p.Chave).ToList();
        Assert.All(antigas.Where(c => !novas.Contains(c)), c => Assert.True(PassosJuntados.Any(j => j.Antigo == c) || PassosQueSairamV11.Contains(c), c));
        Assert.All(PassosJuntados, j => Assert.True(novas.Contains(j.Novo) || PassosQueSairamV11.Contains(j.Novo), j.Novo));
        // As seções não mudam de chave: as mesmas nas duas versões, menos as que saíram nas versões 10 e 11, mais as novas da 11
        Assert.Equal(v8.Etapas.SelectMany(e => e.Passos).SelectMany(p => p.Secoes).Select(s => s.Chave).Except(SecoesQueSairam).Except(SecoesQueSairamV11)
                .Concat(SecoesNovasV11).OrderBy(c => c),
            hoje.Etapas.SelectMany(e => e.Passos).SelectMany(p => p.Secoes).Select(s => s.Chave).OrderBy(c => c));
        // A versão 9 (o main): 31 passos, com as quatro seções que saíram
        var v9 = SeedV9();
        Assert.Equal(PeCarregadorModelo.VersaoDaReestruturacao, v9.Versao);
        Assert.Equal(31, v9.Etapas.Sum(e => e.Passos.Count));
        Assert.All(SecoesQueSairam, chave => Assert.Contains(v9.Etapas.SelectMany(e => e.Passos).SelectMany(p => p.Secoes), sec => sec.Chave == chave));
        await Task.CompletedTask;
    }

    [Fact]
    public async Task BancoComAVersao8_FicaIgualAoBancoNovo()
    {
        await CarregarV8Async();
        Assert.Equal(50, Context.PePassos.Count());
        Context.ChangeTracker.Clear();

        var resultado = await new PeCarregadorModelo(Context).CarregarAsync();
        Assert.True(resultado.Executou);
        Assert.Equal((PeCarregadorModelo.VersaoDoModoLivre, PeCarregadorModelo.VersaoDaRodada2), (resultado.VersaoAnterior, resultado.Versao));
        // Versão 11: a segunda rodada da SBGP traz estrutura nova (o passo da estratégia, as seções, os campos e as opções)
        Assert.Equal(0, resultado.Etapas + resultado.Niveis);
        Assert.True(resultado.Reestruturados > 0);
        Assert.True(resultado.Textos > 0);
        Context.ChangeTracker.Clear();

        using var novo = new PeBancoVazio();
        await new PeCarregadorModelo(novo.Context).CarregarAsync();
        Assert.Equal(Retrato(novo.Context), Retrato(Context));

        // Os passos que sumiram: apagados (exclusão lógica), com a chave guardada
        foreach (var (antigo, _) in PassosJuntados)
            Assert.NotNull(Passo(antigo).ExcluidoEm);
        Assert.Equal(28, Context.PePassos.Count(p => p.ExcluidoEm == null));
        // Os 50 da versão 8 e o passo da estratégia na etapa 3, que a versão 11 criou
        Assert.Equal(51, Context.PePassos.Count());
        // As seções que saíram: apagadas (exclusão lógica), com a chave guardada
        Assert.All(SecoesQueSairam, chave => Assert.NotNull(Secao(chave).ExcluidoEm));
        Assert.Equal(PeCarregadorModelo.LerSeed().Versao.ToString(),
            Context.PeConfiguracoes.AsNoTracking().Single(c => c.Chave == PeConfiguracao.ChaveVersaoModelo).Valor);

        // A carga seguinte não faz nada
        Context.ChangeTracker.Clear();
        Assert.False((await new PeCarregadorModelo(Context).CarregarAsync()).Executou);
    }

    [Fact]
    public async Task BancoComAVersao8_OQueEhDoOrgaoVaiParaOPassoNovo_EOQueEraSoDoPassoQueSumiuSai()
    {
        await CarregarV8Async();
        var id = PdticDaSes();
        var agora = DateTime.UtcNow;
        long P(string chave) => Passo(chave).Id;

        // Um registro numa seção que muda de passo (o dicionário de nomes)
        var registro = new PeRegistro
        {
            SecaoId = Secao("nomes").Id, PdticId = id, Ordem = 1, Dados = "{\"comite\":\"SGTIC\"}", CriadoEm = agora, CriadoPor = AutorSemente
        };
        Context.PeRegistros.Add(registro);
        // "Não se aplica" num passo que some; validações num passo que some, num que recebe seções e num que não muda
        Context.PePdticPassos.Add(new PePdticPasso
        {
            PdticId = id, PassoId = P("preparacao.documentos-referencia"), NaoSeAplica = true, Justificativa = "Sem documentos.",
            MarcadoEm = agora, MarcadoPor = UserOrgaoSes.Email
        });
        foreach (var chave in new[] { "preparacao.sgtic", "preparacao.equipe", "diagnostico.ativos" })
        {
            Context.PePdticPassos.Add(new PePdticPasso { PdticId = id, PassoId = P(chave), MarcadoEm = agora, MarcadoPor = UserOrgaoSes.Email });
            Context.PePdticPassosValidacao.Add(new PePdticPassoValidacao { PdticId = id, PassoId = P(chave), ValidadoEm = agora, ValidadoPor = UserOrgaoSes.Email });
        }
        // Os ajustes do órgão
        Context.PeOrgaosAjuste.Add(new PeOrgaoAjuste
        {
            OrgaoId = OrgaoSes.Id, AlvoTipo = PeDominios.AlvoAjuste.Passo, AlvoId = P("planejamento.orcamento"), Situacao = "opcional",
            CriadoEm = agora, CriadoPor = EmailAdmin
        });
        Context.PeOrgaosAjuste.Add(new PeOrgaoAjuste
        {
            OrgaoId = OrgaoSes.Id, AlvoTipo = PeDominios.AlvoAjuste.Secao, AlvoId = Secao("orcamento_loa").Id, Situacao = "opcional",
            CriadoEm = agora, CriadoPor = EmailAdmin
        });
        await Context.SaveChangesAsync();
        // O que o administrador criou: um passo na etapa 1 e uma seção num passo que some
        var criado = await Modelo.CriarPassoAsync(new PePassoCriarDTO { EtapaId = Passo("preparacao.nomes").EtapaId, Titulo = "Registre os parceiros" },
            EmailAdmin);
        var secaoCriada = await Modelo.CriarSecaoAsync(new PeSecaoCriarDTO { PassoId = P("preparacao.nomes"), Titulo = "Contatos", Tipo = "tabela" },
            EmailAdmin);
        Context.ChangeTracker.Clear();

        await new PeCarregadorModelo(Context).CarregarAsync();
        Context.ChangeTracker.Clear();

        // O registro fica (a seção não muda de chave) e aparece no passo novo
        var nomes = Secao("nomes");
        Assert.Equal(P("preparacao.abrangencia"), nomes.PassoId);
        Assert.Equal(nomes.Id, Context.PeRegistros.AsNoTracking().Single(r => r.Id == registro.Id).SecaoId);
        var trilha = await TrilhaAsync(OrgaoSes);
        Assert.Equal(new[] { "abrangencia", "nomes" }, NaTrilha(trilha, "preparacao.abrangencia")!.Secoes.Select(s => s.Chave).Take(2));
        // O "não se aplica" e a validação dos passos que sumiram saem (desde a versão 10, o do SGTIC e o da equipe);
        // a do passo que não mudou fica
        var linhas = Context.PePdticPassos.AsNoTracking().Select(p => p.PassoId).ToList();
        Assert.DoesNotContain(P("preparacao.documentos-referencia"), linhas);
        Assert.DoesNotContain(P("preparacao.sgtic"), linhas);
        Assert.DoesNotContain(P("preparacao.equipe"), linhas);
        Assert.Equal(new[] { P("diagnostico.ativos") }, Context.PePdticPassosValidacao.AsNoTracking().Select(v => v.PassoId).ToList());
        // O ajuste do passo que sumiu sai; o da seção fica
        var ajustes = Context.PeOrgaosAjuste.AsNoTracking().ToList();
        Assert.Equal((PeDominios.AlvoAjuste.Secao, Secao("orcamento_loa").Id), (Assert.Single(ajustes).AlvoTipo, ajustes[0].AlvoId));
        // O passo do administrador fica, depois dos do sistema; a seção dele vai para o passo que recebeu as do passo que sumiu
        var doAdmin = Passo(criado.Chave);
        Assert.Null(doAdmin.ExcluidoEm);
        Assert.Equal(4, doAdmin.Ordem);
        var contatos = Secao(secaoCriada.Chave);
        Assert.Equal(P("preparacao.abrangencia"), contatos.PassoId);
        Assert.Equal(7, contatos.Ordem);
        // Os capítulos do documento apontam para os passos novos
        Assert.Equal("preparacao.metodologia", Context.PeDocCapitulos.AsNoTracking().Single(c => c.Chave == "documentos_referencia").PassoChave);
        Assert.Equal("planejamento.pessoas", Context.PeDocCapitulos.AsNoTracking().Single(c => c.Chave == "orcamento").PassoChave);
        // Versão 11: o capítulo da capacidade de execução sai (exclusão lógica); os que ficam apontam para passos que existem
        Assert.NotNull(Context.PeDocCapitulos.AsNoTracking().Single(c => c.Chave == "diagnostico_capacidade").ExcluidoEm);
        Assert.DoesNotContain(Context.PeDocCapitulos.AsNoTracking().Where(c => c.ExcluidoEm == null).Select(c => c.PassoChave).ToList(),
            c => c != null && (PassosJuntados.Any(j => j.Antigo == c) || PassosQueSairamV11.Contains(c)));
    }

    [Fact]
    public async Task BancoComAVersao9_ComDadosNasSecoesQueSaemENasQueMudamDePasso_FicaIgualAoBancoNovo()
    {
        // O banco do main de 2026-12-03: o modelo, o documento e os fluxos da versão 9
        await new PeCarregadorModelo(Context).CarregarAsync(SeedV9(), DocumentosV9(), FluxosV9());
        Assert.Equal(31, Context.PePassos.Count(p => p.ExcluidoEm == null));
        var id = PdticDaSes();
        var agora = DateTime.UtcNow;
        long P(string chave) => Passo(chave).Id;
        PeRegistro Registro(string secao, string dados, int ordem = 1) => new()
        {
            SecaoId = Secao(secao).Id, PdticId = id, Ordem = ordem, Dados = dados, CriadoEm = agora, CriadoPor = AutorSemente
        };

        // Dados nas seções que mudam de passo (do SGTIC e da equipe para o 1.1) e nas que saem, com ligação entre linhas do cronograma
        var membro = Registro("sgtic_membros", "{\"nome\":\"Maria\",\"papel\":\"presidente\"}");
        var equipe = Registro("equipe_elaboracao", "{\"nome\":\"Ana\"}");
        var plano = Registro("plano_trabalho", "{\"objetivo\":\"Elaborar o PDTIC.\"}");
        var linha1 = Registro("cronograma_elaboracao", "{\"atividade\":\"1.1 Definir\"}");
        var linha2 = Registro("cronograma_elaboracao", "{\"atividade\":\"1.2 Equipe\"}", 2);
        var metodologia = Registro("metodologia", "{\"metodologia_adotada\":\"guia_sisp\",\"descricao\":\"Oficinas.\"}");
        Context.PeRegistros.AddRange(membro, equipe, plano, linha1, linha2, metodologia);
        Context.SaveChanges();
        Context.PeVinculos.Add(new PeVinculo { RegistroOrigemId = linha2.Id, CampoId = Campo("cronograma_elaboracao", "predecessoras").Id, RegistroDestinoId = linha1.Id });
        // "Não se aplica" e validação no passo do SGTIC e da equipe (que some) e a forma escolhida da metodologia (a tabela saiu)
        Context.PePdticPassos.Add(new PePdticPasso { PdticId = id, PassoId = P("preparacao.equipe"), MarcadoEm = agora, MarcadoPor = UserOrgaoSes.Email });
        Context.PePdticPassosValidacao.Add(new PePdticPassoValidacao { PdticId = id, PassoId = P("preparacao.equipe"), ValidadoEm = agora, ValidadoPor = UserOrgaoSes.Email });
        Context.PeOrgaosAjuste.Add(new PeOrgaoAjuste
        {
            OrgaoId = OrgaoSes.Id, AlvoTipo = PeDominios.AlvoAjuste.Passo, AlvoId = P("preparacao.equipe"), Situacao = "obrigatorio",
            CriadoEm = agora, CriadoPor = EmailAdmin
        });
        await Context.SaveChangesAsync();
        Context.ChangeTracker.Clear();

        var resultado = await new PeCarregadorModelo(Context).CarregarAsync();
        Assert.True(resultado.Executou);
        Assert.Equal((PeCarregadorModelo.VersaoDaReestruturacao, PeCarregadorModelo.VersaoDaRodada2), (resultado.VersaoAnterior, resultado.Versao));
        // Versão 11: a segunda rodada da SBGP traz estrutura nova (o passo da estratégia, as seções, os campos e as opções)
        Assert.Equal(0, resultado.Etapas + resultado.Niveis);
        Assert.True(resultado.Reestruturados > 0);
        // O fluxo da preparação (que ninguém mudou) e o texto da metodologia no documento passam aos de hoje
        Assert.True(resultado.Correcoes >= 2);
        Context.ChangeTracker.Clear();

        using var novo = new PeBancoVazio();
        await new PeCarregadorModelo(novo.Context).CarregarAsync();
        Assert.Equal(Retrato(novo.Context), Retrato(Context));

        // O passo do SGTIC e da equipe saiu; as seções dele estão no 1.1, com os registros
        Assert.NotNull(Passo("preparacao.equipe").ExcluidoEm);
        Assert.Equal(new[] { "abrangencia", "nomes", "sgtic", "sgtic_membros", "equipe_elaboracao", "equipe_designacao" },
            NaTrilha(await TrilhaAsync(OrgaoSes), "preparacao.abrangencia")!.Secoes.Select(s => s.Chave));
        Assert.Equal(Secao("sgtic_membros").Id, Context.PeRegistros.AsNoTracking().Single(r => r.Id == membro.Id).SecaoId);
        // As seções que saíram ficam apagadas, com os registros e as ligações guardados (sem erro de FK)
        Assert.All(SecoesQueSairam, chave => Assert.NotNull(Secao(chave).ExcluidoEm));
        Assert.Equal(4, Context.PeRegistros.Count(r => r.PdticId == id && (r.Id == plano.Id || r.Id == linha1.Id || r.Id == linha2.Id || r.Id == metodologia.Id)));
        Assert.Single(Context.PeVinculos.Where(v => v.RegistroOrigemId == linha2.Id));
        // Os campos que saíram da metodologia ficam apagados; a descrição é o principal
        Assert.NotNull(Campo("metodologia", "metodologia_adotada").ExcluidoEm);
        Assert.NotNull(Campo("metodologia", "metodos_complementares").ExcluidoEm);
        Assert.True(Campo("metodologia", "descricao").Principal);
        Assert.False(Campo("metodologia", "metodologia_adotada").Principal);
        // O que valia só para o passo que sumiu sai
        var equipePasso = P("preparacao.equipe");
        Assert.Empty(Context.PePdticPassos.Where(p => p.PassoId == equipePasso));
        Assert.Empty(Context.PePdticPassosValidacao.Where(p => p.PassoId == equipePasso));
        Assert.Empty(Context.PeOrgaosAjuste.Where(a => a.AlvoId == equipePasso));
        // O documento: o anexo do plano de trabalho e do cronograma sai; a metodologia com o texto novo
        Assert.NotNull(Context.PeDocCapitulos.AsNoTracking().Single(c => c.Chave == "anexo_plano_trabalho").ExcluidoEm);
        // O fluxo da preparação sem o plano de trabalho
        var preparacao = PeFluxoDefinicaoLeitor.DoBanco(Context.PeFluxosModelo.AsNoTracking().Single(f => f.Chave == "preparacao").Definicao);
        Assert.DoesNotContain(preparacao.Elementos, e => e.Nome.Contains("plano de trabalho"));

        // A carga seguinte não faz nada
        Context.ChangeTracker.Clear();
        Assert.False((await new PeCarregadorModelo(Context).CarregarAsync()).Executou);
    }

    [Fact]
    public async Task BancoComAVersao9_OFluxoEOTextoQueOAdministradorMudou_Ficam()
    {
        await new PeCarregadorModelo(Context).CarregarAsync(SeedV9(), DocumentosV9(), FluxosV9());
        var fluxo = Context.PeFluxosModelo.Single(f => f.Chave == "preparacao");
        var mudada = fluxo.Definicao.Replace("Elaborar o plano de trabalho", "Elaborar o plano de trabalho do órgão");
        Assert.NotEqual(fluxo.Definicao, mudada);
        fluxo.Definicao = mudada;
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        await new PeCarregadorModelo(Context).CarregarAsync();
        Context.ChangeTracker.Clear();
        Assert.Equal(mudada, Context.PeFluxosModelo.AsNoTracking().Single(f => f.Chave == "preparacao").Definicao);
    }

    [Fact]
    public async Task MesmaVersao_ComOJsonMudado_RegravaSoOsTextos_EDepoisNaoFazNada()
    {
        await new PeCarregadorModelo(Context).CarregarAsync();
        var seed = PeCarregadorModelo.LerSeed();
        var passo = seed.Etapas[0].Passos[0];
        passo.Titulo = "Defina o alcance do PDTIC";
        passo.OQueFazer = string.Empty;
        var secao = passo.Secoes[0];
        secao.Ajuda = "Uma ajuda nova.";
        var campo = secao.Campos[0];
        campo.Rotulo = "Alcance";
        campo.Opcoes[0].Rotulo = "O órgão inteiro";
        seed.Niveis[0].Nome = "Inicial";
        seed.Etapas[0].Descricao = "Uma descrição nova.";
        // Um campo novo sem subir a versão: estrutura nova pede versão nova (não entra)
        secao.Campos.Add(new PeSeedCampo { Chave = "observacao_nova", Rotulo = "Observação", Tipo = PeDominios.TipoCampo.TextoCurto });
        Context.ChangeTracker.Clear();

        var resultado = await new PeCarregadorModelo(Context).CarregarAsync(seed);
        Assert.True(resultado.Executou);
        Assert.Equal((PeCarregadorModelo.VersaoDaRodada2, PeCarregadorModelo.VersaoDaRodada2), (resultado.VersaoAnterior, resultado.Versao));
        Assert.Equal(6, resultado.Textos);
        Assert.Equal(0, resultado.Campos);
        Context.ChangeTracker.Clear();

        var gravado = Passo("preparacao.abrangencia");
        Assert.Equal(("Defina o alcance do PDTIC", string.Empty, PeCarregadorModelo.Autor), (gravado.Titulo, gravado.OQueFazer, gravado.AlteradoPor));
        Assert.Equal("Uma ajuda nova.", Secao("abrangencia").Ajuda);
        Assert.Equal("Alcance", Campo("abrangencia", "tipo_abrangencia").Rotulo);
        Assert.Equal("O órgão inteiro", Opcao("abrangencia", "tipo_abrangencia", campo.Opcoes[0].Valor).Rotulo);
        Assert.Equal("Inicial", Nivel("basico").Nome);
        Assert.Equal("Uma descrição nova.", Context.PeEtapas.AsNoTracking().Single(e => e.Chave == "preparacao").Descricao);
        Assert.False(Context.PeCampos.Any(c => c.Chave == "observacao_nova"));
        Assert.Equal(JsonSerializer.Serialize(PeCarregadorModelo.Resumo(seed)),
            Context.PeConfiguracoes.AsNoTracking().Single(c => c.Chave == PeConfiguracao.ChaveHashModelo).Valor);

        // O mesmo JSON de novo: nada; o JSON da aplicação de novo: os textos voltam
        Assert.False((await new PeCarregadorModelo(Context).CarregarAsync(seed)).Executou);
        Context.ChangeTracker.Clear();
        var deVolta = await new PeCarregadorModelo(Context).CarregarAsync();
        Assert.Equal(6, deVolta.Textos);
        Assert.Equal(PeCarregadorModelo.LerSeed().Etapas[0].Passos[0].Titulo, Passo("preparacao.abrangencia").Titulo);
    }

    [Fact]
    public async Task TextoDoAdministrador_ERegravadoQuandoOJsonMuda_ENaoAntes()
    {
        await new PeCarregadorModelo(Context).CarregarAsync();
        await Modelo.AtualizarPassoAsync(Passo("preparacao.metodologia").Id,
            new PePassoAtualizarDTO { Titulo = "Monte a metodologia", Informados = new HashSet<string> { "Titulo" } }, EmailAdmin);
        Context.ChangeTracker.Clear();

        // A carga com o mesmo JSON não mexe no que o administrador mudou
        Assert.False((await new PeCarregadorModelo(Context).CarregarAsync()).Executou);
        Assert.Equal("Monte a metodologia", Passo("preparacao.metodologia").Titulo);

        // O JSON mudou (outro texto, em outro item): todos os textos voltam aos do JSON
        var seed = PeCarregadorModelo.LerSeed();
        seed.Etapas[1].Passos[0].OQueFazer = "Outro texto.";
        Context.ChangeTracker.Clear();
        var resultado = await new PeCarregadorModelo(Context).CarregarAsync(seed);
        Assert.Equal(2, resultado.Textos);
        Assert.Equal(seed.Etapas[0].Passos[1].Titulo, Passo("preparacao.metodologia").Titulo);
    }

    [Fact]
    public void Json_OQueFazerVazio_EhAceito_ETituloVazioNao()
    {
        var seed = PeCarregadorModelo.LerSeed();
        seed.Etapas[0].Passos[0].OQueFazer = string.Empty;
        PeCarregadorModelo.ValidarSeed(seed);
        seed.Etapas[0].Passos[0].OQueFazer = null;
        PeCarregadorModelo.ValidarSeed(seed);

        seed.Etapas[0].Passos[0].Titulo = " ";
        Assert.Throws<InvalidOperationException>(() => PeCarregadorModelo.ValidarSeed(seed));
    }

    [Fact]
    public async Task PassoNovo_ComOQueFazerVazio_GravaTextoVazio()
    {
        var seed = PeCarregadorModelo.LerSeed();
        seed.Etapas[0].Passos[0].OQueFazer = null;
        await new PeCarregadorModelo(Context).CarregarAsync(seed);
        Assert.Equal(string.Empty, Passo("preparacao.abrangencia").OQueFazer);
        Assert.Equal(string.Empty, NaTrilha(await TrilhaAsync(OrgaoSes), "preparacao.abrangencia")!.OQueFazer);
    }
}
