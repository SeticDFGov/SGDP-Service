using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using api.Pgia;
using app.Models;
using Controllers.Pgia;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Models;
using Models.Pgia;
using Models.Planejamento;
using Npgsql;
using Repositorio.Pgia;
using service;
using service.Pgia;
using Xunit;

namespace test.pgia;

/// <summary>
/// Ligação opcional dos sistemas de IA e dos contratos de IA com uma necessidade do PDTIC do
/// órgão (Governança Estratégica, seção <c>necessidades</c>; decisão 3 das considerações da
/// SBGP, 2026-12-03): a lista do PDTIC atual, o retrato gravado na ligação, a recusa de
/// necessidade de outro órgão, a lista sem PDTIC, o intervalo do deploy (tabelas <c>pe_</c>
/// ausentes) e tirar a ligação. Por inspeção, a migration (só objetos <c>pgia_*</c>).
/// </summary>
public class PgiaNecessidadePdticTest : PgiaTestBase
{
    private readonly PgiaPermissionService _permissionService;
    private readonly PgiaNecessidadesPdticService _necessidades;
    private readonly PgiaSistemaService _sistemaService;
    private readonly PgiaContratoService _contratoService;

    private readonly PeSecao _secaoNecessidades;
    private readonly PeSecao _secaoRiscos;

    public PgiaNecessidadePdticTest()
    {
        _permissionService = new PgiaPermissionService(Context);
        _necessidades = new PgiaNecessidadesPdticService(Context);
        _sistemaService = new PgiaSistemaService(
            new PgiaSistemaRepositorio(Context),
            new PgiaOrgaoRepositorio(Context),
            new PgiaDesignacaoRepositorio(Context),
            _permissionService,
            _necessidades);
        _contratoService = new PgiaContratoService(new PgiaContratoRepositorio(Context), _necessidades);

        DesignarResponsavel(OrgaoSes, UserOrgaoSes);
        DesignarResponsavel(OrgaoSeec, UserOrgaoSeec);

        _secaoNecessidades = NovaSecao(PeDominios.ChavePdtic.SecaoNecessidades, "N");
        _secaoRiscos = NovaSecao(PeDominios.ChavePdtic.SecaoRiscos, "R");
    }

    // ── Apoio ─────────────────────────────────────────────────────────────────

    private void DesignarResponsavel(PgiaOrgao orgao, User agente)
    {
        Context.PgiaResponsaveisIa.Add(new PgiaResponsavelIa
        {
            OrgaoId = orgao.Id,
            AgenteId = agente.Id,
            AtoTipo = "Portaria",
            AtoNumero = "214/2026",
            AtoData = new DateOnly(2026, 7, 20),
            ProcessoSeiComunicacao = "00060-00012345/2026-11",
            DataComunicacaoSgdi = new DateOnly(2026, 7, 28),
            InicioVigencia = new DateOnly(2026, 7, 20),
            Ativo = true,
            CriadoEm = DateTime.UtcNow
        });
        Context.SaveChanges();
    }

    private PeSecao NovaSecao(string chave, string prefixo)
    {
        var secao = new PeSecao
        {
            Escopo = PeDominios.Escopo.Pdtic,
            Chave = chave,
            Titulo = chave,
            Tipo = PeDominios.TipoSecao.Tabela,
            PrefixoCodigo = prefixo,
            CriadoEm = DateTime.UtcNow,
            CriadoPor = "teste"
        };
        Context.PeSecoes.Add(secao);
        Context.SaveChanges();
        return secao;
    }

    private PePdtic NovoPdtic(PgiaOrgao orgao, string versao = "1.0", string situacao = PeDominios.SituacaoPdtic.EmElaboracao)
    {
        var pdtic = new PePdtic { OrgaoId = orgao.Id, Versao = versao, Situacao = situacao, CriadoEm = DateTime.UtcNow, CriadoPor = "teste" };
        Context.PePdtics.Add(pdtic);
        Context.SaveChanges();
        return pdtic;
    }

    private PeRegistro NovaNecessidade(PePdtic pdtic, string codigo, string descricao, bool? priorizada = null,
        int ordem = 1, PeSecao? secao = null)
    {
        var dados = new Dictionary<string, object?> { ["descricao"] = descricao };
        if (priorizada != null) dados["priorizada"] = priorizada;
        var registro = new PeRegistro
        {
            SecaoId = (secao ?? _secaoNecessidades).Id,
            PdticId = pdtic.Id,
            Codigo = codigo,
            Ordem = ordem,
            Dados = JsonSerializer.Serialize(dados),
            CriadoEm = DateTime.UtcNow,
            CriadoPor = "teste"
        };
        Context.PeRegistros.Add(registro);
        Context.SaveChanges();
        return registro;
    }

    private async Task<PgiaUserContext> CtxAsync(string email) =>
        (await _permissionService.GetContextAsync(email, PerfilDe(email)))!;

    private static PgiaSistemaCreateDTO NovoSistemaDto(string denominacao = "Assistente de triagem") => new()
    {
        Denominacao = denominacao,
        Finalidade = "Apoiar o atendimento",
        OrigemRegistro = "Nova iniciativa",
        TipoSistema = PgiaDominios.TipoSistema.Contratado,
        Tecnologia = "IA generativa",
        StatusCicloVida = "Em aquisição",
        EscopoDados = "Somente dados públicos",
        AfetaCidadao = false,
        InteroperavelPadroesSgdi = true,
        JustificativaNaoRedundancia = "Não há solução corporativa equivalente.",
        Classificacao = new PgiaClassificacaoCreateDTO
        {
            Checklist = ChecklistRespondido(),
            OutrosRiscos = OutrosRiscosSeNecessario(),
            Motivo = "Classificação inicial",
            DataClassificacao = new DateOnly(2026, 9, 1),
            Justificativa = "Enquadramento avaliado."
        }
    };

    /// <summary>O DTO de edição com os mesmos dados do sistema (como a tela manda), sem a ligação.</summary>
    private static PgiaSistemaUpdateDTO EdicaoDe(PgiaSistemaResponse s) => new()
    {
        Denominacao = s.Denominacao,
        Finalidade = s.Finalidade,
        OrigemRegistro = s.OrigemRegistro,
        TipoSistema = s.TipoSistema,
        Tecnologia = s.Tecnologia,
        StatusCicloVida = s.StatusCicloVida,
        EscopoDados = s.EscopoDados,
        AfetaCidadao = s.AfetaCidadao,
        InteroperavelPadroesSgdi = s.InteroperavelPadroesSgdi,
        JustificativaNaoRedundancia = s.JustificativaNaoRedundancia
    };

    private static PgiaContratoUpdateDTO NovoContratoDto() => new()
    {
        NumeroContrato = "12/2026",
        ProcessoSei = "00060-00033333/2026-11",
        Objeto = "Aquisição de solução de IA para triagem",
        FornecedorNome = "Fornecedor X LTDA",
        Status = "Vigente",
        ClausulaVedacaoTreinamento = true,
        ReqExplicabilidade = true,
        ReqAuditabilidade = true,
        ReqPortabilidade = true,
        ReqSemAprisionamento = true,
        ReqAcessibilidade = true
    };

    private T Como<T>(T controller, string email) where T : ControllerBase
    {
        var identidade = new ClaimsIdentity(new[]
        {
            new Claim(ClaimTypes.Email, email),
            new Claim(ClaimTypes.Role, PerfilDe(email))
        }, "Teste");
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identidade) }
        };
        return controller;
    }

    private PgiaOrgaoController OrgaoController(string email) =>
        Como(new PgiaOrgaoController(
            new PgiaOrgaoService(new PgiaOrgaoRepositorio(Context), new PgiaDesignacaoRepositorio(Context),
                new PgiaPrazoRepositorio(Context), _permissionService, Context),
            _permissionService), email);

    // ── Listar ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Listar_TrazAsNecessidadesDoPdticDoOrgao_NaOrdem_ComCodigoDescricaoPriorizadaEVersao()
    {
        var pdtic = NovoPdtic(OrgaoSes);
        NovaNecessidade(pdtic, "N02", "Ampliar a rede sem fio", priorizada: false, ordem: 2);
        NovaNecessidade(pdtic, "N01", "  Modernizar o atendimento ao cidadão  ", priorizada: true, ordem: 1);
        NovaNecessidade(pdtic, "N03", "Integrar os sistemas da saúde", ordem: 3);
        NovaNecessidade(pdtic, "R01", "Risco que não é necessidade", secao: _secaoRiscos);
        NovaNecessidade(NovoPdtic(OrgaoSeec), "N01", "Necessidade da SEEC");

        var lista = await _necessidades.ListarAsync(OrgaoSes.Id);

        Assert.Equal(PgiaDominios.SituacaoNecessidadesPdtic.ComPdtic, lista.Situacao);
        Assert.Null(lista.Motivo);
        Assert.Equal(pdtic.Id, lista.PdticId);
        Assert.Equal("1.0", lista.PdticVersao);
        Assert.Equal("Em elaboração", lista.PdticSituacao);
        Assert.Equal(new[] { "N01", "N02", "N03" }, lista.Necessidades.Select(n => n.Codigo));
        Assert.Equal("Modernizar o atendimento ao cidadão", lista.Necessidades[0].Descricao);
        Assert.Equal(new bool?[] { true, false, null }, lista.Necessidades.Select(n => n.Priorizada));
        Assert.All(lista.Necessidades, n => Assert.Equal("1.0", n.PdticVersao));
    }

    [Fact]
    public async Task Listar_ComRevisaoAberta_TrazADaElaboracao_SoComAVigente_TrazAVigente()
    {
        var vigente = NovoPdtic(OrgaoSes, "1.0", PeDominios.SituacaoPdtic.EmAcompanhamento);
        NovaNecessidade(vigente, "N01", "Da vigente");
        NovaNecessidade(NovoPdtic(OrgaoSes, "0.9", PeDominios.SituacaoPdtic.Substituido), "N01", "Da substituída");

        var soVigente = await _necessidades.ListarAsync(OrgaoSes.Id);
        Assert.Equal("1.0", soVigente.PdticVersao);
        Assert.Equal("Da vigente", Assert.Single(soVigente.Necessidades).Descricao);

        var revisao = NovoPdtic(OrgaoSes, "1.1", PeDominios.SituacaoPdtic.Devolvido);
        NovaNecessidade(revisao, "N01", "Da revisão");

        var comRevisao = await _necessidades.ListarAsync(OrgaoSes.Id);
        Assert.Equal("1.1", comRevisao.PdticVersao);
        Assert.Equal("Da revisão", Assert.Single(comRevisao.Necessidades).Descricao);
    }

    [Fact]
    public async Task Listar_SemPdtic_ListaVaziaComOMotivo()
    {
        NovaNecessidade(NovoPdtic(OrgaoSes, "1.0", PeDominios.SituacaoPdtic.Encerrado), "N01", "Do encerrado");

        var lista = await _necessidades.ListarAsync(OrgaoSes.Id);

        Assert.Equal(PgiaDominios.SituacaoNecessidadesPdtic.SemPdtic, lista.Situacao);
        Assert.Empty(lista.Necessidades);
        Assert.Null(lista.PdticId);
        Assert.Equal("O órgão não tem PDTIC em elaboração nem vigente na Governança Estratégica.", lista.Motivo);
    }

    [Fact]
    public async Task Listar_PdticSemNecessidades_ListaVaziaComOMotivo()
    {
        NovoPdtic(OrgaoSes);

        var lista = await _necessidades.ListarAsync(OrgaoSes.Id);

        Assert.Equal(PgiaDominios.SituacaoNecessidadesPdtic.ComPdtic, lista.Situacao);
        Assert.Empty(lista.Necessidades);
        Assert.Equal("O PDTIC 1.0 do órgão ainda não tem necessidades cadastradas.", lista.Motivo);
    }

    [Fact]
    public async Task Listar_TabelasPeAusentes_ListaVaziaComOMotivo_NuncaErro()
    {
        using var contexto = ContextoSemTabelasPe();

        var lista = await new PgiaNecessidadesPdticService(contexto).ListarAsync(OrgaoSes.Id);

        Assert.Equal(PgiaDominios.SituacaoNecessidadesPdtic.Indisponivel, lista.Situacao);
        Assert.Empty(lista.Necessidades);
        Assert.Contains("indisponíveis no momento", lista.Motivo);
    }

    [Fact]
    public async Task Rota_ListaParaQuemCadastraNoOrgao_RecusaOutroOrgaoEQuemNaoCadastra()
    {
        NovaNecessidade(NovoPdtic(OrgaoSes), "N01", "Modernizar o atendimento");

        var ok = Assert.IsType<OkObjectResult>(
            await OrgaoController(UserOrgaoSes.Email).ListarNecessidadesPdtic(OrgaoSes.Id, _necessidades));
        Assert.Single(Assert.IsType<PgiaNecessidadesPdticResponse>(ok.Value).Necessidades);

        Assert.IsType<OkObjectResult>(await OrgaoController(UserAdmin.Email).ListarNecessidadesPdtic(OrgaoSes.Id, _necessidades));
        Assert.IsType<ForbidResult>(await OrgaoController(UserOrgaoSeec.Email).ListarNecessidadesPdtic(OrgaoSes.Id, _necessidades));
        Assert.IsType<ForbidResult>(await OrgaoController(UserSgdi.Email).ListarNecessidadesPdtic(OrgaoSes.Id, _necessidades));
        Assert.IsType<ForbidResult>(await OrgaoController(UserCgtic.Email).ListarNecessidadesPdtic(OrgaoSes.Id, _necessidades));
        Assert.IsType<ForbidResult>(await OrgaoController(UserSemPapel.Email).ListarNecessidadesPdtic(OrgaoSes.Id, _necessidades));
    }

    // ── Gravar ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Sistema_ComNecessidade_GravaORetrato()
    {
        var necessidade = NovaNecessidade(NovoPdtic(OrgaoSes), "N04", "Modernizar o atendimento");
        var dto = NovoSistemaDto();
        dto.NecessidadePdticId = necessidade.Id;

        var criado = await _sistemaService.CriarSistemaAsync(OrgaoSes.Id, dto, await CtxAsync(UserOrgaoSes.Email));

        Assert.Equal(necessidade.Id, criado.NecessidadePdticId);
        Assert.Equal("N04", criado.NecessidadePdticCodigo);
        Assert.Equal("Modernizar o atendimento", criado.NecessidadePdticDescricao);
        Assert.Equal("1.0", criado.NecessidadePdticVersao);
        var lido = await _sistemaService.GetSistemaAsync(criado.Id);
        Assert.Equal("N04", lido.NecessidadePdticCodigo);
    }

    [Fact]
    public async Task Sistema_SemNecessidade_CadastraComoAntes()
    {
        var criado = await _sistemaService.CriarSistemaAsync(OrgaoSes.Id, NovoSistemaDto(), await CtxAsync(UserOrgaoSes.Email));

        Assert.Null(criado.NecessidadePdticId);
        Assert.Null(criado.NecessidadePdticCodigo);
        Assert.Null(criado.NecessidadePdticDescricao);
        Assert.Null(criado.NecessidadePdticVersao);
    }

    [Fact]
    public async Task Contrato_ComNecessidade_GravaORetrato_ENaEdicaoTroca()
    {
        var pdtic = NovoPdtic(OrgaoSes, "2.0", PeDominios.SituacaoPdtic.Publicado);
        var primeira = NovaNecessidade(pdtic, "N01", "Contratar solução de triagem");
        var segunda = NovaNecessidade(pdtic, "N02", "Contratar atendimento por voz", ordem: 2);
        var ctx = await CtxAsync(UserOrgaoSes.Email);
        var dto = NovoContratoDto();
        dto.NecessidadePdticId = primeira.Id;

        var criado = await _contratoService.CriarContratoAsync(OrgaoSes.Id, dto, ctx);
        Assert.Equal(primeira.Id, criado.NecessidadePdticId);
        Assert.Equal("N01", criado.NecessidadePdticCodigo);
        Assert.Equal("Contratar solução de triagem", criado.NecessidadePdticDescricao);
        Assert.Equal("2.0", criado.NecessidadePdticVersao);

        var edicao = NovoContratoDto();
        edicao.NecessidadePdticId = segunda.Id;
        var editado = await _contratoService.AtualizarContratoAsync(criado.Id, edicao, ctx);
        Assert.Equal("N02", editado.NecessidadePdticCodigo);
        Assert.Equal("Contratar atendimento por voz", (await _contratoService.GetContratoAsync(criado.Id)).NecessidadePdticDescricao);
    }

    [Fact]
    public async Task Sistema_NecessidadeDeOutroOrgao_Recusada400ComMensagemClara()
    {
        var daSeec = NovaNecessidade(NovoPdtic(OrgaoSeec), "N01", "Necessidade da SEEC");
        var dto = NovoSistemaDto();
        dto.NecessidadePdticId = daSeec.Id;

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _sistemaService.CriarSistemaAsync(OrgaoSes.Id, dto, CtxAsync(UserOrgaoSes.Email).Result));

        Assert.Equal((int)ErrorCode.PgiaNecessidadePdticInvalida, ex.Error.Code);
        Assert.Equal("A necessidade escolhida é do PDTIC de outro órgão (SEEC). Escolha uma necessidade do PDTIC do próprio órgão (SES).",
            ex.Error.Message);
        Assert.False(await Context.PgiaSistemasIa.AnyAsync());

        // Pelo filtro do PGIA: 400 com { Code, Message }
        var resultado = Assert.IsType<BadRequestObjectResult>(Filtrar(ex));
        var corpo = Assert.IsType<PgiaErroResponse>(resultado.Value);
        Assert.Equal(710, corpo.Code);
        Assert.Contains("outro órgão (SEEC)", corpo.Message);
    }

    [Fact]
    public async Task Contrato_NecessidadeDeOutroOrgao_Recusada()
    {
        var daSeec = NovaNecessidade(NovoPdtic(OrgaoSeec), "N01", "Necessidade da SEEC");
        var dto = NovoContratoDto();
        dto.NecessidadePdticId = daSeec.Id;

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            _contratoService.CriarContratoAsync(OrgaoSes.Id, dto, CtxAsync(UserOrgaoSes.Email).Result));

        Assert.Equal((int)ErrorCode.PgiaNecessidadePdticInvalida, ex.Error.Code);
        Assert.Contains("outro órgão (SEEC)", ex.Error.Message);
        Assert.False(await Context.PgiaContratosIa.AnyAsync());
    }

    [Fact]
    public async Task Gravar_RegistroQueNaoENecessidade_InexistenteOuDePdticEncerrado_Recusado()
    {
        var ctx = await CtxAsync(UserOrgaoSes.Email);
        var risco = NovaNecessidade(NovoPdtic(OrgaoSes), "R01", "Um risco", secao: _secaoRiscos);
        var doEncerrado = NovaNecessidade(NovoPdtic(OrgaoSes, "0.9", PeDominios.SituacaoPdtic.Encerrado), "N01", "Antiga");

        foreach (var id in new[] { risco.Id, 999_999L })
        {
            var dto = NovoContratoDto();
            dto.NecessidadePdticId = id;
            var ex = await Assert.ThrowsAsync<ApiException>(() => _contratoService.CriarContratoAsync(OrgaoSes.Id, dto, ctx));
            Assert.Equal((int)ErrorCode.PgiaNecessidadePdticInvalida, ex.Error.Code);
            Assert.StartsWith("A necessidade escolhida não foi encontrada no PDTIC do órgão.", ex.Error.Message);
        }

        var encerrado = NovoContratoDto();
        encerrado.NecessidadePdticId = doEncerrado.Id;
        var exEncerrado = await Assert.ThrowsAsync<ApiException>(() => _contratoService.CriarContratoAsync(OrgaoSes.Id, encerrado, ctx));
        Assert.Equal("A necessidade escolhida é do PDTIC 0.9, que está encerrado. Escolha uma necessidade do PDTIC em elaboração ou vigente do órgão.",
            exEncerrado.Error.Message);
    }

    [Fact]
    public async Task Gravar_LigacaoNova_TabelasPeAusentes_409ComCorpo_SemLigacaoGravaNormalmente()
    {
        using var contexto = ContextoSemTabelasPe();
        var leitor = new PgiaNecessidadesPdticService(contexto);
        var contratos = new PgiaContratoService(new PgiaContratoRepositorio(contexto), leitor);
        var ctx = new PgiaUserContext { UserId = Guid.NewGuid(), Email = "admin@subgd.df.gov.br", Perfil = "admin" };

        var dto = NovoContratoDto();
        dto.NecessidadePdticId = 10;
        var ex = await Assert.ThrowsAsync<ApiException>(() => contratos.CriarContratoAsync(OrgaoSes.Id, dto, ctx));
        Assert.Equal((int)ErrorCode.PgiaNecessidadePdticIndisponivel, ex.Error.Code);

        var conflito = Assert.IsType<ConflictObjectResult>(Filtrar(ex));
        var corpo = Assert.IsType<PgiaErroResponse>(conflito.Value);
        Assert.Equal(711, corpo.Code);
        Assert.Contains("indisponíveis no momento", corpo.Message);

        // Quem não liga não passa pelas tabelas da Governança
        var semLigacao = await contratos.CriarContratoAsync(OrgaoSes.Id, NovoContratoDto(), ctx);
        Assert.Null(semLigacao.NecessidadePdticId);
    }

    // ── Editar e tirar ────────────────────────────────────────────────────────

    [Fact]
    public async Task Sistema_NuloTiraALigacao_AusenteNaoMuda()
    {
        var necessidade = NovaNecessidade(NovoPdtic(OrgaoSes), "N01", "Modernizar o atendimento");
        var ctx = await CtxAsync(UserOrgaoSes.Email);
        var dto = NovoSistemaDto();
        dto.NecessidadePdticId = necessidade.Id;
        var criado = await _sistemaService.CriarSistemaAsync(OrgaoSes.Id, dto, ctx);

        // Sem o campo (front antigo): a ligação fica
        var semCampo = EdicaoDe(criado);
        semCampo.Finalidade = "Apoiar o atendimento e a triagem";
        var editado = await _sistemaService.AtualizarSistemaAsync(criado.Id, semCampo, ctx);
        Assert.Equal("N01", editado.NecessidadePdticCodigo);
        Assert.Equal("Apoiar o atendimento e a triagem", editado.Finalidade);

        // Com o campo nulo: tira
        var tirar = EdicaoDe(editado);
        tirar.NecessidadePdticId = null;
        var semLigacao = await _sistemaService.AtualizarSistemaAsync(criado.Id, tirar, ctx);
        Assert.Null(semLigacao.NecessidadePdticId);
        Assert.Null(semLigacao.NecessidadePdticCodigo);
        Assert.Null(semLigacao.NecessidadePdticDescricao);
        Assert.Null(semLigacao.NecessidadePdticVersao);
        var gravado = await Context.PgiaSistemasIa.AsNoTracking().SingleAsync(s => s.Id == criado.Id);
        Assert.Null(gravado.NecessidadePdticRegistroId);
        Assert.Null(gravado.NecessidadePdticDescricao);
    }

    [Fact]
    public async Task Contrato_NuloTiraALigacao()
    {
        var necessidade = NovaNecessidade(NovoPdtic(OrgaoSes), "N01", "Contratar solução de triagem");
        var ctx = await CtxAsync(UserOrgaoSes.Email);
        var dto = NovoContratoDto();
        dto.NecessidadePdticId = necessidade.Id;
        var criado = await _contratoService.CriarContratoAsync(OrgaoSes.Id, dto, ctx);

        var tirar = NovoContratoDto();
        tirar.NecessidadePdticId = null;
        var editado = await _contratoService.AtualizarContratoAsync(criado.Id, tirar, ctx);

        Assert.Null(editado.NecessidadePdticId);
        Assert.Null(editado.NecessidadePdticCodigo);
        Assert.Null(editado.NecessidadePdticDescricao);
        Assert.Null(editado.NecessidadePdticVersao);
    }

    [Fact]
    public async Task MesmaLigacaoReenviada_DepoisDeApagarANecessidade_ORetratoFica()
    {
        var necessidade = NovaNecessidade(NovoPdtic(OrgaoSes), "N01", "Modernizar o atendimento");
        var ctx = await CtxAsync(UserOrgaoSes.Email);
        var dto = NovoSistemaDto();
        dto.NecessidadePdticId = necessidade.Id;
        var criado = await _sistemaService.CriarSistemaAsync(OrgaoSes.Id, dto, ctx);

        Context.PeRegistros.Remove(necessidade);
        await Context.SaveChangesAsync();

        var edicao = EdicaoDe(criado);
        edicao.NecessidadePdticId = necessidade.Id;
        var editado = await _sistemaService.AtualizarSistemaAsync(criado.Id, edicao, ctx);

        Assert.Equal(necessidade.Id, editado.NecessidadePdticId);
        Assert.Equal("N01", editado.NecessidadePdticCodigo);
        Assert.Equal("Modernizar o atendimento", editado.NecessidadePdticDescricao);
    }

    [Fact]
    public void Dto_AusenteENuloSaoDiferentes_NoCorpoJson()
    {
        var opcoes = new JsonSerializerOptions { PropertyNamingPolicy = null };

        var ausente = JsonSerializer.Deserialize<PgiaSistemaUpdateDTO>("{\"Denominacao\":\"X\"}", opcoes)!;
        Assert.False(ausente.NecessidadePdticIdInformada);

        var nulo = JsonSerializer.Deserialize<PgiaContratoUpdateDTO>("{\"NecessidadePdticId\":null}", opcoes)!;
        Assert.True(nulo.NecessidadePdticIdInformada);
        Assert.Null(nulo.NecessidadePdticId);

        var valor = JsonSerializer.Deserialize<PgiaSistemaCreateDTO>("{\"NecessidadePdticId\":42}", opcoes)!;
        Assert.True(valor.NecessidadePdticIdInformada);
        Assert.Equal(42, valor.NecessidadePdticId);

        // A marca não sai na resposta
        var json = JsonSerializer.Serialize(new PgiaContratoResponse { NecessidadePdticId = 42 }, opcoes);
        Assert.DoesNotContain("Informada", json);
        Assert.Contains("\"NecessidadePdticId\":42", json);
    }

    // ── Migration ─────────────────────────────────────────────────────────────

    [Fact]
    public void Migration_SoColunasNulaveisEChecksEmTabelasPgia()
    {
        var tipo = typeof(PgiaOrgao).Assembly.GetType("demanda_service.Migrations.PgiaNecessidadePdtic");
        Assert.NotNull(tipo);
        var migration = Activator.CreateInstance(tipo!)!;
        tipo!.GetProperty("ActiveProvider")!.SetValue(migration, "Npgsql.EntityFrameworkCore.PostgreSQL");
        var operacoes = ((IEnumerable)tipo.GetProperty("UpOperations")!.GetValue(migration)!).Cast<object>().ToList();

        Assert.All(operacoes, o => Assert.StartsWith("pgia_", (string)Valor(o, "Table")!));
        Assert.All(operacoes, o => Assert.Contains(o.GetType().Name, new[] { "AddColumnOperation", "AddCheckConstraintOperation" }));

        var colunas = operacoes.Where(o => o.GetType().Name == "AddColumnOperation").ToList();
        Assert.Equal(8, colunas.Count);
        Assert.All(colunas, c => Assert.True((bool)Valor(c, "IsNullable")!));
        Assert.Equal(new[] { "pgia_contrato_ia", "pgia_sistema_ia" },
            colunas.Select(c => (string)Valor(c, "Table")!).Distinct().OrderBy(t => t, StringComparer.Ordinal));

        Assert.Equal(new[] { "ck_pgia_contrato_necessidade_pdtic", "ck_pgia_sistema_necessidade_pdtic" },
            operacoes.Where(o => o.GetType().Name == "AddCheckConstraintOperation")
                .Select(o => (string)Valor(o, "Name")!).OrderBy(n => n, StringComparer.Ordinal));
    }

    private static object? Valor(object objeto, string propriedade) =>
        objeto.GetType().GetProperty(propriedade, BindingFlags.Public | BindingFlags.Instance)?.GetValue(objeto);

    // ── Intervalo do deploy e filtro de erros ─────────────────────────────────

    /// <summary>
    /// Contexto do intervalo do deploy: as tabelas do PGIA existem e qualquer consulta que toque
    /// uma entidade da Governança Estratégica falha como o PostgreSQL falharia (42P01).
    /// </summary>
    private AppDbContext ContextoSemTabelasPe()
    {
        var opcoes = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(NomeBanco)
            .AddInterceptors(new TabelasPeAusentes())
            // Cache de consultas próprio: a consulta compilada em outro teste não pula o interceptor
            .EnableServiceProviderCaching(false)
            .Options;
        return new AppDbContext(opcoes);
    }

    private sealed class TabelasPeAusentes : IQueryExpressionInterceptor
    {
        public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
        {
            var raizes = new RaizesDaConsulta();
            raizes.Visit(queryExpression);
            if (raizes.Tipos.Any(t => t.Namespace == typeof(PeRegistro).Namespace))
                throw new PostgresException("relation \"pe_pdtic\" does not exist", "ERROR", "ERROR", PostgresErrorCodes.UndefinedTable);
            return queryExpression;
        }
    }

    private sealed class RaizesDaConsulta : ExpressionVisitor
    {
        public List<Type> Tipos { get; } = new();

        protected override Expression VisitExtension(Expression node)
        {
            if (node is Microsoft.EntityFrameworkCore.Query.EntityQueryRootExpression raiz)
            {
                Tipos.Add(raiz.EntityType.ClrType);
                return node;
            }
            return base.VisitExtension(node);
        }
    }

    private static IActionResult? Filtrar(ApiException ex)
    {
        var contexto = new ExceptionContext(
            new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()),
            new List<IFilterMetadata>())
        { Exception = ex };
        new PgiaErrosAttribute().OnException(contexto);
        Assert.True(contexto.ExceptionHandled);
        return contexto.Result;
    }
}
