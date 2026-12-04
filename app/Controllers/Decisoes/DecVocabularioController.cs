using api.Decisoes;
using app.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>Vocabulário controlado (as cinco listas) e a situação do módulo.</summary>
[ApiController]
[Authorize(Policy = ModulosSgdp.PoliticaDecisoes)]
[Route("api/decisoes")]
public class DecVocabularioController : ControllerBase
{
    private readonly DecVocabularioService _vocabulario;
    private readonly DecDocumentoService _documentos;

    public DecVocabularioController(DecVocabularioService vocabulario, DecDocumentoService documentos)
    {
        _vocabulario = vocabulario;
        _documentos = documentos;
    }

    /// <summary>IA ligada ou não, o modelo, a data da página pública e o limite diário de quem consulta.</summary>
    [HttpGet("situacao")]
    public Task<IActionResult> Situacao() =>
        DecRespostas.ExecutarAsync(async () => Ok(await _documentos.SituacaoAsync(DecRespostas.Email(User))));

    /// <summary>As cinco listas, com ativos e inativos, por ordem.</summary>
    [HttpGet("vocabulario")]
    public Task<IActionResult> Obter() =>
        DecRespostas.ExecutarAsync(async () => Ok(await _vocabulario.ObterAsync()));

    [HttpPost("vocabulario/{lista}")]
    public Task<IActionResult> Criar(string lista, [FromBody] DecVocabularioForm form) =>
        DecRespostas.ExecutarAsync(async () => Ok(await _vocabulario.CriarAsync(lista, form)));

    [HttpPut("vocabulario/{lista}/{id:long}")]
    public Task<IActionResult> Atualizar(string lista, long id, [FromBody] DecVocabularioForm form) =>
        DecRespostas.ExecutarAsync(async () => Ok(await _vocabulario.AtualizarAsync(lista, id, form)));

    /// <summary>Apaga item sem uso; em uso: 400 (desative).</summary>
    [HttpDelete("vocabulario/{lista}/{id:long}")]
    public Task<IActionResult> Excluir(string lista, long id) =>
        DecRespostas.ExecutarAsync(async () =>
        {
            await _vocabulario.ExcluirAsync(lista, id);
            return NoContent();
        });
}
