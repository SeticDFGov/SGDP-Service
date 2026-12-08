using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>
/// Página pública do módulo Decisões e orientações de TIC: as decisões publicadas. Único
/// controller anônimo do módulo. Sem [Authorize] na classe e com [AllowAnonymous] explícito em
/// cada action, de propósito, e com limitador próprio por IP. Não acrescente aqui action que
/// devolva dado interno (quem enviou ou conferiu, texto extraído, resposta da IA, trecho de
/// sigilo, documento não publicado). Desde 2026-12-07 a página não oferece o PDF nem o número
/// do processo: o conteúdo completo fica nos sites dos órgãos de origem.
/// </summary>
[ApiController]
[Route("api/decisoes/publico")]
[EnableRateLimiting(PoliticaLimite)]
public class DecPublicoController : ControllerBase
{
    /// <summary>Política do limitador por IP (Program.cs): 120 requisições por minuto.</summary>
    public const string PoliticaLimite = "decisoes-publico";

    private readonly DecPublicoService _publico;
    private readonly DecRecomendacoesService _recomendacoes;

    public DecPublicoController(DecPublicoService publico, DecRecomendacoesService recomendacoes)
    {
        _publico = publico;
        _recomendacoes = recomendacoes;
    }

    /// <summary>Vocabulário ativo e as decisões publicadas.</summary>
    [HttpGet("acervo")]
    [AllowAnonymous]
    public Task<IActionResult> Acervo() =>
        DecRespostas.ExecutarAsync(async () => Ok(await _publico.AcervoAsync()));

    /// <summary>Recomendações e lições sem as repetidas (rota à parte: antes da migration, só ela responde 503).</summary>
    [HttpGet("recomendacoes")]
    [AllowAnonymous]
    public Task<IActionResult> Recomendacoes() =>
        DecRespostas.ExecutarAsync(async () => Ok(await _recomendacoes.PublicasAsync()));
}
