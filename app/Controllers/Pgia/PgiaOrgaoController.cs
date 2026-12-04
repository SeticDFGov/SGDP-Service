using System.Security.Claims;
using api.Pgia;
using app.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using service.Interface;
using service.Pgia;

namespace Controllers.Pgia;

/// <summary>
/// Área do órgão no PGIA: dados do órgão, pessoas, designações (etapa 1 do
/// formulário) e painel de prazos. Toda ação valida papel e escopo de órgão
/// no PgiaPermissionService.
/// </summary>
[ApiController]
[PgiaErros]
[Authorize(Policy = ModulosSgdp.PoliticaPgia)]
[Route("api/pgia/orgao")]
public class PgiaOrgaoController : ControllerBase
{
    private readonly IPgiaOrgaoService _service;
    private readonly IPgiaPermissionService _permissionService;

    public PgiaOrgaoController(IPgiaOrgaoService service, IPgiaPermissionService permissionService)
    {
        _service = service;
        _permissionService = permissionService;
    }

    private string? GetUserEmail() => User.FindFirst(ClaimTypes.Email)?.Value;
    private string GetUserPerfil() => User.FindFirst(ClaimTypes.Role)?.Value ?? Perfis.Basico;

    private async Task<PgiaUserContext?> GetContextAsync()
    {
        var email = GetUserEmail();
        if (string.IsNullOrEmpty(email)) return null;
        return await _permissionService.GetContextAsync(email, GetUserPerfil());
    }

    /// <summary>
    /// Órgão vinculado à unidade do usuário, com as designações vigentes
    /// </summary>
    [HttpGet("meu-orgao")]
    public async Task<IActionResult> GetMeuOrgao()
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        // Qualquer papel PGIA (ou admin) pode ver o contexto do próprio órgão;
        // devolve Orgao nulo quando a unidade do usuário não tem órgão vinculado.
        if (string.IsNullOrEmpty(ctx.PapelEfetivo)) return Forbid();

        return Ok(await _service.GetMeuOrgaoAsync(ctx));
    }

    /// <summary>
    /// Órgãos visíveis ao usuário (todos para SGDI/CGTIC/admin; o próprio para o órgão)
    /// </summary>
    [HttpGet("orgaos")]
    public async Task<IActionResult> ListarOrgaos()
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanView(ctx, PgiaResources.Orgao)) return Forbid();

        return Ok(await _service.ListarOrgaosAsync(ctx));
    }

    /// <summary>
    /// Atualiza os dados do órgão (etapa 1: identificação do órgão ou entidade).
    /// Escrita da SGDI (ou admin), em qualquer órgão: a SGDI entrega o órgão pronto.
    /// O papel do órgão só visualiza — recebe Forbid aqui.
    /// </summary>
    [HttpPut("{orgaoId:long}/dados")]
    public async Task<IActionResult> AtualizarDados(long orgaoId, [FromBody] PgiaOrgaoDadosDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        // CanEdit(OrgaoDados) admite só sgdi/admin; CanAccessOrgao é sempre verdadeiro
        // para esses papéis (qualquer órgão) e barra qualquer outro que apareça na matriz
        if (!_permissionService.CanEdit(ctx, PgiaResources.OrgaoDados)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.AtualizarDadosOrgaoAsync(orgaoId, dto, ctx.Email));
    }

    /// <summary>
    /// Necessidades do PDTIC atual do órgão (Governança Estratégica: o em elaboração, senão o
    /// vigente), para a ligação opcional no cadastro de sistemas e de contratos de IA. Para quem
    /// cadastra ou edita sistemas ou contratos do órgão. Sem PDTIC, ou com as tabelas da
    /// Governança ausentes (intervalo do deploy), 200 com a lista vazia e o motivo.
    /// </summary>
    [HttpGet("{orgaoId:long}/necessidades-pdtic")]
    public async Task<IActionResult> ListarNecessidadesPdtic(long orgaoId,
        [FromServices] IPgiaNecessidadesPdticService necessidadesPdtic)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!PodeLigarNecessidadePdtic(ctx)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await necessidadesPdtic.ListarAsync(orgaoId));
    }

    private bool PodeLigarNecessidadePdtic(PgiaUserContext ctx) =>
        _permissionService.CanCreate(ctx, PgiaResources.Sistema) || _permissionService.CanEdit(ctx, PgiaResources.Sistema)
        || _permissionService.CanCreate(ctx, PgiaResources.Contrato) || _permissionService.CanEdit(ctx, PgiaResources.Contrato);

    /// <summary>
    /// Pessoas do órgão (usuários da unidade vinculada, com dados de agente público)
    /// </summary>
    [HttpGet("{orgaoId:long}/pessoas")]
    public async Task<IActionResult> ListarPessoas(long orgaoId)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanView(ctx, PgiaResources.AgenteInfo)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.ListarPessoasAsync(orgaoId));
    }

    /// <summary>
    /// Salva matrícula, cargo e vínculo de uma pessoa do órgão (art. 3º).
    /// Escrita da SGDI (ou admin), em qualquer órgão; o papel do órgão só visualiza
    /// a lista de pessoas e recebe Forbid aqui.
    /// </summary>
    [HttpPut("{orgaoId:long}/pessoas/{userId:guid}/info")]
    public async Task<IActionResult> SalvarAgenteInfo(long orgaoId, Guid userId, [FromBody] PgiaAgenteInfoDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        // Mesmo par de gates do PUT de dados do órgão: CanEdit(AgenteInfo) é só
        // sgdi/admin e CanAccessOrgao libera qualquer órgão para esses papéis
        if (!_permissionService.CanEdit(ctx, PgiaResources.AgenteInfo)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        await _service.SalvarAgenteInfoAsync(orgaoId, userId, dto, ctx.Email);
        return Ok();
    }

    /// <summary>
    /// Histórico de designações de Responsável de IA do órgão (art. 10)
    /// </summary>
    [HttpGet("{orgaoId:long}/responsavel-ia")]
    public async Task<IActionResult> ListarResponsaveisIa(long orgaoId)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanView(ctx, PgiaResources.Designacao)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.ListarResponsaveisIaAsync(orgaoId));
    }

    /// <summary>
    /// Designa o Responsável de IA do órgão; a designação anterior fica no histórico
    /// </summary>
    [HttpPost("{orgaoId:long}/responsavel-ia")]
    public async Task<IActionResult> DesignarResponsavelIa(long orgaoId, [FromBody] PgiaResponsavelIaCreateDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanCreate(ctx, PgiaResources.Designacao)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.DesignarResponsavelIaAsync(orgaoId, dto, ctx.Email));
    }

    /// <summary>
    /// Histórico de designações de Encarregado de Dados do órgão (art. 11)
    /// </summary>
    [HttpGet("{orgaoId:long}/encarregado-dados")]
    public async Task<IActionResult> ListarEncarregadosDados(long orgaoId)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanView(ctx, PgiaResources.Designacao)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.ListarEncarregadosDadosAsync(orgaoId));
    }

    /// <summary>
    /// Designa o Encarregado de Dados (DPO) do órgão
    /// </summary>
    [HttpPost("{orgaoId:long}/encarregado-dados")]
    public async Task<IActionResult> DesignarEncarregadoDados(long orgaoId, [FromBody] PgiaDesignacaoCreateDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanCreate(ctx, PgiaResources.Designacao)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.DesignarEncarregadoDadosAsync(orgaoId, dto, ctx.Email));
    }

    /// <summary>
    /// Completa (ato pendente da carga da planilha) ou corrige o ato de uma designação
    /// de Responsável de IA. Exige todos os campos; salvo, o ato deixa de ser pendente.
    /// O órgão (no próprio órgão), a SGDI e o admin.
    /// </summary>
    [HttpPut("{orgaoId:long}/responsavel-ia/{designacaoId:long}")]
    public async Task<IActionResult> AtualizarResponsavelIa(long orgaoId, long designacaoId, [FromBody] PgiaResponsavelIaAtualizarDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanEdit(ctx, PgiaResources.Designacao)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.AtualizarResponsavelIaAsync(orgaoId, designacaoId, dto, ctx.Email));
    }

    /// <summary>
    /// Completa ou corrige o ato de uma designação de Encarregado de Dados
    /// </summary>
    [HttpPut("{orgaoId:long}/encarregado-dados/{designacaoId:long}")]
    public async Task<IActionResult> AtualizarEncarregadoDados(long orgaoId, long designacaoId, [FromBody] PgiaDesignacaoAtualizarDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanEdit(ctx, PgiaResources.Designacao)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.AtualizarEncarregadoDadosAsync(orgaoId, designacaoId, dto, ctx.Email));
    }

    /// <summary>
    /// Histórico de designações de Curador de Dados de Negócio do órgão
    /// </summary>
    [HttpGet("{orgaoId:long}/curador-dados")]
    public async Task<IActionResult> ListarCuradoresDados(long orgaoId)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanView(ctx, PgiaResources.CuradorDados)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.ListarCuradoresDadosAsync(orgaoId));
    }

    /// <summary>
    /// Designa o Curador de Dados de Negócio do órgão (titular ou suplente)
    /// </summary>
    [HttpPost("{orgaoId:long}/curador-dados")]
    public async Task<IActionResult> DesignarCuradorDados(long orgaoId, [FromBody] PgiaDesignacaoCreateDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanCreate(ctx, PgiaResources.CuradorDados)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.DesignarCuradorDadosAsync(orgaoId, dto, ctx.Email));
    }

    /// <summary>
    /// Completa ou corrige o ato de uma designação de Curador de Dados de Negócio
    /// </summary>
    [HttpPut("{orgaoId:long}/curador-dados/{designacaoId:long}")]
    public async Task<IActionResult> AtualizarCuradorDados(long orgaoId, long designacaoId, [FromBody] PgiaDesignacaoAtualizarDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanEdit(ctx, PgiaResources.CuradorDados)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.AtualizarCuradorDadosAsync(orgaoId, designacaoId, dto, ctx.Email));
    }

    /// <summary>
    /// Painel de prazos de conformidade do órgão (arts. 26, § 3º, 35 e 37)
    /// </summary>
    [HttpGet("{orgaoId:long}/prazos")]
    public async Task<IActionResult> ListarPrazos(long orgaoId)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanView(ctx, PgiaResources.Prazo)) return Forbid();
        if (!_permissionService.CanAccessOrgao(ctx, orgaoId)) return Forbid();

        return Ok(await _service.ListarPrazosOrgaoAsync(orgaoId));
    }

    /// <summary>
    /// Obrigações centrais (linhas-modelo e obrigações da SGDI), visíveis a SGDI/CGTIC/admin
    /// </summary>
    [HttpGet("prazos/centrais")]
    public async Task<IActionResult> ListarPrazosCentrais()
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanView(ctx, PgiaResources.Prazo)) return Forbid();
        // Escopo central: só quem enxerga todos os órgãos
        if (ctx.PapelEfetivo is not (Perfis.Admin or PapeisPgia.Sgdi or PapeisPgia.Cgtic)) return Forbid();

        return Ok(await _service.ListarPrazosCentraisAsync());
    }

    /// <summary>
    /// Marca (ou desmarca) o cumprimento de uma obrigação com prazo
    /// </summary>
    [HttpPut("prazos/{prazoId:long}/cumprimento")]
    public async Task<IActionResult> MarcarCumprimento(long prazoId, [FromBody] PgiaMarcarCumprimentoDTO dto)
    {
        var ctx = await GetContextAsync();
        if (ctx == null) return Unauthorized();
        if (!_permissionService.CanEdit(ctx, PgiaResources.Prazo)) return Forbid();

        var prazo = await _service.GetPrazoAsync(prazoId);
        if (prazo == null) return NotFound();

        // Obrigações centrais (orgao_id nulo) só pela SGDI ou admin;
        // as do órgão, por quem tem acesso àquele órgão.
        if (prazo.OrgaoId == null)
        {
            if (ctx.PapelEfetivo is not (Perfis.Admin or PapeisPgia.Sgdi)) return Forbid();
        }
        else if (!_permissionService.CanAccessOrgao(ctx, prazo.OrgaoId.Value))
        {
            return Forbid();
        }

        return Ok(await _service.MarcarCumprimentoAsync(prazoId, dto, ctx.Email));
    }
}
