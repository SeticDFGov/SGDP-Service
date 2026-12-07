using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using service;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>
/// Importação do índice antigo (acervo.js e os PDFs), só para o admin do SGDP. Idempotente:
/// pode ser repetida sem duplicar processo nem documento.
/// </summary>
[ApiController]
[Authorize(Roles = "admin")]
[Route("api/decisoes/importacao")]
public class DecImportacaoController : ControllerBase
{
    private const long LimiteIndiceBytes = 5L * 1024 * 1024;

    private readonly DecImportacaoService _service;

    public DecImportacaoController(DecImportacaoService service)
    {
        _service = service;
    }

    /// <summary>
    /// Lê o acervo.js (campo "acervo") e o fora-do-indice.json opcional (campo "foraDoIndice").
    /// Com "atualizarExistentes" verdadeiro, os documentos que já existem recebem do arquivo o
    /// resumo, o detalhe e a data.
    /// </summary>
    [HttpPost("acervo")]
    [RequestSizeLimit(2 * LimiteIndiceBytes + 1024 * 1024)]
    public Task<IActionResult> Acervo(IFormFile? acervo, IFormFile? foraDoIndice, [FromForm] bool atualizarExistentes = false) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var email = DecRespostas.Email(User);
            if (email == null) return DecRespostas.SemEmail();
            if (acervo == null || acervo.Length == 0)
                throw new ApiException(ErrorCode.DecArquivoInvalido, "Envie o acervo.js no campo \"acervo\".");
            if (acervo.Length > LimiteIndiceBytes || foraDoIndice?.Length > LimiteIndiceBytes)
                throw new ApiException(ErrorCode.DecArquivoInvalido, "Os arquivos do índice têm até 5 MB.");
            var texto = await DecRespostas.LerTextoAsync(acervo, HttpContext.RequestAborted);
            var fora = foraDoIndice == null ? null : await DecRespostas.LerTextoAsync(foraDoIndice, HttpContext.RequestAborted);
            return Ok(await _service.ImportarAcervoAsync(texto, fora, email, atualizarExistentes));
        });

    /// <summary>Um PDF por requisição (campo "arquivo"): casa pelo nome e publica.</summary>
    [HttpPost("pdf")]
    [RequestSizeLimit(DecDocumentoService.LimiteArquivoBytes + 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = DecDocumentoService.LimiteArquivoBytes + 1024 * 1024)]
    public Task<IActionResult> Pdf(IFormFile? arquivo) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var email = DecRespostas.Email(User);
            if (email == null) return DecRespostas.SemEmail();
            if (arquivo == null || arquivo.Length == 0)
                throw new ApiException(ErrorCode.DecArquivoInvalido, "Envie o PDF no campo \"arquivo\".");
            return Ok(await _service.ImportarPdfAsync(DecRespostas.Preguicoso(arquivo), email, HttpContext.RequestAborted));
        });

    /// <summary>Nomes dos arquivos que o índice ainda espera.</summary>
    [HttpGet("pendentes")]
    public Task<IActionResult> Pendentes() =>
        DecRespostas.ExecutarAsync(async () => Ok(await _service.PendentesAsync()));
}
