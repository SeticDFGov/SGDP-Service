using api.Decisoes;
using app.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>Processos do módulo Decisões (agrupam os documentos).</summary>
[ApiController]
[Authorize(Policy = ModulosSgdp.PoliticaDecisoes)]
[Route("api/decisoes/processos")]
public class DecProcessosController : ControllerBase
{
    private readonly DecProcessoService _service;

    public DecProcessosController(DecProcessoService service)
    {
        _service = service;
    }

    /// <summary>Busca por número, órgão e objeto, sem caixa e sem acento.</summary>
    [HttpGet]
    public Task<IActionResult> Listar([FromQuery] string? busca) =>
        DecRespostas.ExecutarAsync(async () => Ok(await _service.ListarAsync(busca)));

    [HttpGet("{id:long}")]
    public Task<IActionResult> Obter(long id) =>
        DecRespostas.ExecutarAsync(async () => Ok(await _service.ObterAsync(id)));

    [HttpPost]
    public Task<IActionResult> Criar([FromBody] DecProcessoForm form) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var email = DecRespostas.Email(User);
            if (email == null) return DecRespostas.SemEmail();
            return Ok(await _service.CriarAsync(form, email));
        });

    [HttpPut("{id:long}")]
    public Task<IActionResult> Atualizar(long id, [FromBody] DecProcessoForm form) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            var email = DecRespostas.Email(User);
            if (email == null) return DecRespostas.SemEmail();
            return Ok(await _service.AtualizarAsync(id, form, email));
        });

    [HttpDelete("{id:long}")]
    public Task<IActionResult> Excluir(long id) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            await _service.ExcluirAsync(id);
            return NoContent();
        });
}
