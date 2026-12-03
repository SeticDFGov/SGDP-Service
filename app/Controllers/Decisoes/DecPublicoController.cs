using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using service;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>
/// Página pública do módulo Decisões e orientações de TIC: o acervo publicado e o PDF de
/// cada documento publicado. Único controller anônimo do módulo. Sem [Authorize] na classe
/// e com [AllowAnonymous] explícito em cada action, de propósito, e com limitador próprio
/// por IP. Não acrescente aqui action que devolva dado interno (quem enviou ou conferiu,
/// texto extraído, resposta da IA, trecho de sigilo, documento não publicado).
/// </summary>
[ApiController]
[Route("api/decisoes/publico")]
[EnableRateLimiting(PoliticaLimite)]
public class DecPublicoController : ControllerBase
{
    /// <summary>Política do limitador por IP (Program.cs): 120 requisições por minuto.</summary>
    public const string PoliticaLimite = "decisoes-publico";

    private readonly DecPublicoService _publico;
    private readonly DecDocumentoService _documentos;
    private readonly DecLimiteDownloads _downloads;

    public DecPublicoController(DecPublicoService publico, DecDocumentoService documentos, DecLimiteDownloads downloads)
    {
        _publico = publico;
        _documentos = documentos;
        _downloads = downloads;
    }

    /// <summary>Vocabulário ativo e os processos com documento publicado.</summary>
    [HttpGet("acervo")]
    [AllowAnonymous]
    public Task<IActionResult> Acervo() =>
        DecRespostas.ExecutarAsync(async () => Ok(await _publico.AcervoAsync()));

    /// <summary>
    /// O PDF de documento publicado (senão 404), como anexo com o nome original, por stream do
    /// banco, com ETag (o SHA-256), 304 quando o navegador já tem a cópia e cache público de 5
    /// minutos. Além do limite por IP, no máximo DownloadsSimultaneos PDFs saem ao mesmo tempo
    /// (com uma fila curta); acima disso, 429 com corpo.
    /// </summary>
    [HttpGet("documento/{id:long}/pdf")]
    [AllowAnonymous]
    public Task<IActionResult> Pdf(long id) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var info = await _documentos.InfoPdfAsync(id, somentePublicado: true, HttpContext.RequestAborted);
            using var vaga = await _downloads.EntrarAsync(HttpContext.RequestAborted);
            if (!vaga.IsAcquired)
                return DecRespostas.Corpo(StatusCodes.Status429TooManyRequests, ErrorCode.DecMuitosDownloads,
                    "Muitos downloads ao mesmo tempo. Tente de novo em alguns segundos.");
            return await DecRespostas.PdfAsync(HttpContext, info, anexo: true, cachePublico: true,
                (destino, ct) => _documentos.CopiarPdfAsync(id, destino, ct));
        });
}
