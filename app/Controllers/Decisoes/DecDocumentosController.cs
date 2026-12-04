using api.Decisoes;
using app.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using service;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>
/// Documentos do módulo Decisões e orientações de TIC: envio dos PDFs (com as três
/// confirmações de sigilo), lista, conferência, publicação e o resto do ciclo. Erros como
/// { Code, Message } (<see cref="DecRespostas"/>).
/// </summary>
[ApiController]
[Authorize(Policy = ModulosSgdp.PoliticaDecisoes)]
[Route("api/decisoes/documentos")]
public class DecDocumentosController : ControllerBase
{
    private readonly DecDocumentoService _service;

    public DecDocumentosController(DecDocumentoService service)
    {
        _service = service;
    }

    /// <summary>
    /// Envia um ou mais PDFs (campo "arquivos") com as três confirmações. Um resultado por
    /// arquivo, na ordem. O corpo tem teto de min(10, limite diário) x 25 MB mais a folga
    /// (<see cref="DecLimiteEnvioAttribute"/>); cada arquivo só é lido quando há vaga, um por vez.
    /// </summary>
    [HttpPost]
    [DecLimiteEnvio]
    public Task<IActionResult> Enviar([FromForm] DecEnvioForm confirmacoes, [FromForm] List<IFormFile>? arquivos) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var email = DecRespostas.Email(User);
            if (email == null) return DecRespostas.SemEmail();
            var lista = (arquivos ?? new List<IFormFile>()).Select(DecRespostas.Preguicoso).ToList();
            return Ok(await _service.EnviarAsync(lista, confirmacoes, email, HttpContext.RequestAborted));
        });

    /// <summary>Lista paginada, com as contagens de todas as situações.</summary>
    [HttpGet]
    public Task<IActionResult> Listar([FromQuery] DecDocumentosConsulta consulta) =>
        DecRespostas.ExecutarAsync(async () => Ok(await _service.ListarAsync(consulta)));

    [HttpGet("{id:long}")]
    public Task<IActionResult> Obter(long id) =>
        DecRespostas.ExecutarAsync(async () => Ok(await _service.ObterAsync(id)));

    /// <summary>O PDF (inline), em qualquer situação, para a conferência.</summary>
    [HttpGet("{id:long}/pdf")]
    public Task<IActionResult> Pdf(long id) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var info = await _service.InfoPdfAsync(id, somentePublicado: false, HttpContext.RequestAborted);
            return await DecRespostas.PdfAsync(HttpContext, info, anexo: false, cachePublico: false,
                (destino, ct) => _service.CopiarPdfAsync(id, destino, ct));
        });

    /// <summary>Salva o formulário (rascunho; em publicado, a mudança vale na página na hora).</summary>
    [HttpPut("{id:long}")]
    public Task<IActionResult> Salvar(long id, [FromBody] DecDocumentoForm form) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var email = DecRespostas.Email(User);
            if (email == null) return DecRespostas.SemEmail();
            return Ok(await _service.SalvarAsync(id, form, email, publicar: false));
        });

    /// <summary>Salva e publica (exige processo, tipo, data e resumo).</summary>
    [HttpPost("{id:long}/publicar")]
    public Task<IActionResult> Publicar(long id, [FromBody] DecDocumentoForm form) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var email = DecRespostas.Email(User);
            if (email == null) return DecRespostas.SemEmail();
            return Ok(await _service.SalvarAsync(id, form, email, publicar: true));
        });

    [HttpPost("{id:long}/despublicar")]
    public Task<IActionResult> Despublicar(long id) =>
        DecRespostas.ExecutarAsync(async () => Ok(await _service.DespublicarAsync(id)));

    [HttpPost("{id:long}/ler-de-novo")]
    public Task<IActionResult> LerDeNovo(long id) =>
        DecRespostas.ExecutarAsync(async () => Ok(await _service.LerDeNovoAsync(id)));

    /// <summary>"Verifiquei, é público": registra quem e quando e devolve o documento à fila.</summary>
    [HttpPost("{id:long}/liberar-sigilo")]
    public Task<IActionResult> LiberarSigilo(long id) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var email = DecRespostas.Email(User);
            if (email == null) return DecRespostas.SemEmail();
            return Ok(await _service.LiberarSigiloAsync(id, email));
        });

    [HttpDelete("{id:long}")]
    public Task<IActionResult> Excluir(long id) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            await _service.ExcluirAsync(id);
            return NoContent();
        });
}
