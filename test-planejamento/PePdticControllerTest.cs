using System.Text.Json;
using api.Planejamento;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using service;
using Xunit;

namespace test.planejamento;

/// <summary>
/// As rotas da E4 como o front chama (PePdticController e as rotas do PDTIC no
/// PeRegistrosController): 201 ao abrir e ao comentar, 204 sem PDTIC atual, 200 nas leituras e
/// erros sempre como { Code, Message } com 400, 403, 404 ou 409.
/// </summary>
public class PePdticControllerTest : PePdticTestBase
{
    private static JsonElement Json(object valor) => JsonSerializer.SerializeToElement(valor);

    [Fact]
    public async Task Abrir201_Repetir409_Atual200Ou204()
    {
        var orgao = ControladorPdtic(UserOrgaoSes);

        Assert.Equal(StatusCodes.Status204NoContent, Resultado(await orgao.Atual(null)).Status);

        // Corpo vazio vale como { OrgaoId: null }
        var (status, corpo) = Resultado(await orgao.Abrir(default));
        Assert.Equal(StatusCodes.Status201Created, status);
        var pdtic = Assert.IsType<PePdticResponse>(corpo);
        Assert.Equal("1.0", pdtic.Versao);

        (status, corpo) = Resultado(await orgao.Abrir(Json(new { OrgaoId = (long?)null })));
        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal(Codigo(ErrorCode.PePdticJaExiste), CodigoDe(corpo));

        (status, corpo) = Resultado(await orgao.Atual(null));
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Equal(pdtic.Id, Assert.IsType<PePdticResponse>(corpo).Id);

        // Corpo que não é objeto: 400 com mensagem
        (status, corpo) = Resultado(await ControladorPdtic(UserAdminGeral).Abrir(Json(new[] { 1 })));
        Assert.Equal(StatusCodes.Status400BadRequest, status);
        Assert.Equal(Codigo(ErrorCode.PeDadosInvalidos), CodigoDe(corpo));
    }

    [Fact]
    public async Task Leituras_EOsErrosComCorpo()
    {
        var pdtic = await AbrirSesAsync();

        Assert.Equal(StatusCodes.Status200OK, Resultado(await ControladorPdtic(UserConsultaSes).Obter(pdtic.Id)).Status);
        var (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSeec).Obter(pdtic.Id));
        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Equal(Codigo(ErrorCode.PeSemPermissao), CodigoDe(corpo));
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).Obter(999));
        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.Equal(Codigo(ErrorCode.PePdticNaoEncontrado), CodigoDe(corpo));

        var situacao = Assert.IsType<PePdticSituacaoResponse>(Resultado(await ControladorPdtic(UserPeSgdi).Situacao(pdtic.Id)).Valor);
        Assert.Equal("1.1", situacao.ProximoPasso);
        Assert.IsType<PeTemasResponse>(Resultado(await ControladorPdtic(UserPeSgdi).Temas(pdtic.Id)).Valor);
        SistemaPgia(OrgaoSes, "Triagem");
        Assert.Single(Assert.IsType<List<PeSistemaIaPgiaResponse>>(Resultado(await ControladorPdtic(UserConsultaSes).SistemasIa(pdtic.Id)).Valor));

        // A lista dos atuais é dos papéis globais
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).Listar(new PePdticConsulta()));
        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Equal(StatusCodes.Status200OK, Resultado(await ControladorPdtic(UserPeCgtic).Listar(new PePdticConsulta())).Status);
    }

    [Fact]
    public async Task NaoSeAplica_409ComCorpo_ERotasDasSecoesEDosCampos()
    {
        var pdtic = await AbrirSesAsync();
        var passo = Passo("preparacao.abrangencia").Id;

        var (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).MarcarNaoSeAplica(pdtic.Id, passo, Json(new { Justificativa = "Não há" })));
        Assert.Equal(StatusCodes.Status409Conflict, status);
        Assert.Equal(Codigo(ErrorCode.PeNaoSeAplicaRecusado), CodigoDe(corpo));
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).MarcarNaoSeAplica(pdtic.Id, 999_999, Json(new { Justificativa = "x" })));
        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.Equal(Codigo(ErrorCode.PePassoIndisponivel), CodigoDe(corpo));

        // Desde 2026-12-03: o "não se aplica" de seção e de campo (corpo vazio), com a situação do passo
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).MarcarCampoNaoSeAplica(pdtic.Id, "abrangencia", "unidades"));
        Assert.Equal(StatusCodes.Status200OK, status);
        var marcado = Assert.IsType<PePassoSituacaoResponse>(corpo);
        Assert.Equal(("abrangencia", "unidades"), (Assert.Single(marcado.NaoSeAplicaItens).SecaoChave, marcado.NaoSeAplicaItens[0].CampoChave));
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).DesmarcarCampoNaoSeAplica(pdtic.Id, "abrangencia", "unidades"));
        Assert.Equal(StatusCodes.Status200OK, status);
        Assert.Empty(Assert.IsType<PePassoSituacaoResponse>(corpo).NaoSeAplicaItens);
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).MarcarSecaoNaoSeAplica(pdtic.Id, "abrangencia"));
        Assert.Equal((StatusCodes.Status409Conflict, Codigo(ErrorCode.PeNaoSeAplicaRecusado)), (status, CodigoDe(corpo)));
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).MarcarCampoNaoSeAplica(pdtic.Id, "abrangencia", "nao_existe"));
        Assert.Equal((StatusCodes.Status404NotFound, Codigo(ErrorCode.PeCampoIndisponivel)), (status, CodigoDe(corpo)));
        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).DesmarcarSecaoNaoSeAplica(pdtic.Id, "nao_existe"));
        Assert.Equal((StatusCodes.Status404NotFound, Codigo(ErrorCode.PeSecaoIndisponivel)), (status, CodigoDe(corpo)));
        (status, corpo) = Resultado(await ControladorPdtic(UserConsultaSes).MarcarCampoNaoSeAplica(pdtic.Id, "abrangencia", "unidades"));
        Assert.Equal((StatusCodes.Status403Forbidden, Codigo(ErrorCode.PeSemPermissao)), (status, CodigoDe(corpo)));

        (status, corpo) = Resultado(await ControladorPdtic(UserOrgaoSes).ConsolidadoDaSecao("necessidades", "xlsx"));
        Assert.Equal(StatusCodes.Status403Forbidden, status);
        Assert.Equal(Codigo(ErrorCode.PeSemPermissao), CodigoDe(corpo));
    }

    [Fact]
    public async Task SemCadastro_404_ComCorpo()
    {
        var principal = PrincipalDe("kc-ninguem", "ninguem@df.gov.br", app.Auth.Perfis.Basico);
        var controlador = new Controllers.Planejamento.PePdticController(Pdtics, Planilhas, Permissoes, Aprovacao)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = principal } }
        };
        var (status, corpo) = Resultado(await controlador.Atual(null));
        Assert.Equal(StatusCodes.Status404NotFound, status);
        Assert.Equal(Codigo(ErrorCode.PeUsuarioNaoEncontrado), CodigoDe(corpo));
    }
}
