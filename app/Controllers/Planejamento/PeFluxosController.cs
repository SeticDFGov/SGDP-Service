using System.Text.Json;
using api.Planejamento;
using app.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using service.Interface;
using service.Planejamento;

namespace Controllers.Planejamento;

/// <summary>
/// Fluxos (E6): os fluxos do guia como modelo (o administrador do módulo edita; todo papel lê),
/// a figura do sistema de cada fluxo do PDTIC com a imagem que o órgão pode enviar no lugar dela
/// (desde a segunda rodada da SBGP; antes o órgão editava uma cópia) e o desenho automático em SVG (image/svg+xml); o cronograma sugerido do plano de
/// trabalho saiu em 2026-12-03. Desde a E9, a geometria do mesmo desenho (JSON), de onde o SVG sai, para o editor
/// visual. Definição inválida: 400 { Code, Message, Erros } (na geometria, só a ilegível). Sem
/// as tabelas pe_fluxo (o PR publica o código antes da migration) ou antes de o carregador
/// trazer os fluxos: 409 com corpo. Erros como { Code, Message } (<see cref="PeRespostas"/>).
/// </summary>
[ApiController]
[Authorize(Policy = ModulosSgdp.PoliticaPlanejamento)]
[Route("api/planejamento")]
public class PeFluxosController : ControllerBase
{
    private readonly IPeFluxoService _fluxos;
    private readonly IPePermissionService _permissoes;

    public PeFluxosController(IPeFluxoService fluxos, IPePermissionService permissoes)
    {
        _fluxos = fluxos;
        _permissoes = permissoes;
    }

    // ── Modelos (fluxos do guia) ────────────────────────────────────────────

    /// <summary>Os fluxos do guia como modelo: [ { Chave, Nome, FiguraGuia, Ordem, Definicao } ].</summary>
    [HttpGet("modelo/fluxos")]
    public Task<IActionResult> Modelos() =>
        Executar(async ctx => Ok(await _fluxos.ModelosAsync(ctx)));

    /// <summary>Grava o nome e a definição de um modelo ({ Nome, Definicao }); devolve o fluxo.</summary>
    [HttpPut("modelo/fluxos/{chave}")]
    public Task<IActionResult> SalvarModelo(string chave, [FromBody] JsonElement corpo) =>
        Executar(async ctx => Ok(await _fluxos.SalvarModeloAsync(chave, PeFluxoSalvarDTO.Ler(corpo), ctx)));

    /// <summary>O desenho do modelo (image/svg+xml), com os nomes padrão.</summary>
    [HttpGet("modelo/fluxos/{chave}/svg")]
    public Task<IActionResult> SvgDoModelo(string chave) =>
        Executar(async ctx => Svg(await _fluxos.SvgDoModeloAsync(chave, ctx)));

    /// <summary>A geometria do desenho do modelo (E9), com os nomes padrão: a mesma de onde sai o SVG.</summary>
    [HttpGet("modelo/fluxos/{chave}/geometria")]
    public Task<IActionResult> GeometriaDoModelo(string chave) =>
        Executar(async ctx => Ok(await _fluxos.GeometriaDoModeloAsync(chave, ctx)));

    // ── Fluxos do PDTIC ─────────────────────────────────────────────────────
    // Desde a segunda rodada da SBGP (2026-12-17) o órgão não edita mais os fluxos: saíram o PUT
    // pdtic/{id}/fluxos/{chave}, o POST .../restaurar e o GET .../geometria. Cada fluxo mostra a figura
    // do sistema (GET .../svg) e o órgão pode enviar uma imagem própria no lugar dela (.../imagem).

    /// <summary>Os fluxos do PDTIC: [ { Chave, Nome, FiguraGuia, Personalizado, Imagem, AlteradoEm, AlteradoPor, Ordem } ].</summary>
    [HttpGet("pdtic/{id:long}/fluxos")]
    public Task<IActionResult> DoPdtic(long id) =>
        Executar(async ctx => Ok(await _fluxos.DoPdticAsync(id, ctx)));

    /// <summary>O fluxo do PDTIC (o do modelo, com a imagem do órgão quando há).</summary>
    [HttpGet("pdtic/{id:long}/fluxos/{chave}")]
    public Task<IActionResult> Obter(long id, string chave) =>
        Executar(async ctx => Ok(await _fluxos.ObterAsync(id, chave, ctx)));

    /// <summary>A figura do sistema para o fluxo do PDTIC (image/svg+xml), com os nomes do dicionário do órgão.</summary>
    [HttpGet("pdtic/{id:long}/fluxos/{chave}/svg")]
    public Task<IActionResult> SvgDoPdtic(long id, string chave) =>
        Executar(async ctx => Svg(await _fluxos.SvgAsync(id, chave, ctx)));

    /// <summary>
    /// Envia (ou troca) a imagem do órgão para o fluxo: multipart, campo "arquivo", PNG, JPEG ou SVG até
    /// 5 MB. A equipe do PDTIC com o passo 1.2 editável. Devolve o fluxo como na lista.
    /// </summary>
    [HttpPut("pdtic/{id:long}/fluxos/{chave}/imagem")]
    [RequestSizeLimit(PeFluxoService.LimiteRequisicaoImagemBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = PeFluxoService.LimiteRequisicaoImagemBytes)]
    public Task<IActionResult> EnviarImagem(long id, string chave, IFormFile? arquivo) =>
        Executar(async ctx =>
        {
            if (arquivo == null) throw new service.ApiException(ErrorCode.PeArquivoInvalido, "Envie a imagem no campo \"arquivo\".");
            await using var conteudo = arquivo.OpenReadStream();
            var upload = new PeArquivoUpload { NomeOriginal = arquivo.FileName, Tamanho = arquivo.Length, Conteudo = conteudo };
            return Ok(await _fluxos.EnviarImagemAsync(id, chave, upload, ctx));
        });

    /// <summary>
    /// A imagem que o órgão enviou para o fluxo (com nosniff e uma política de conteúdo que não roda nada);
    /// 404 sem imagem.
    /// </summary>
    [HttpGet("pdtic/{id:long}/fluxos/{chave}/imagem")]
    public Task<IActionResult> Imagem(long id, string chave) =>
        Executar(async ctx =>
        {
            var imagem = await _fluxos.ImagemAsync(id, chave, ctx);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            Response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; sandbox";
            return File(imagem.Conteudo, imagem.TipoMime, imagem.Nome);
        });

    /// <summary>Tira a imagem do órgão: o fluxo volta à figura do sistema. Devolve o fluxo como na lista.</summary>
    [HttpDelete("pdtic/{id:long}/fluxos/{chave}/imagem")]
    public Task<IActionResult> ApagarImagem(long id, string chave) =>
        Executar(async ctx => Ok(await _fluxos.ApagarImagemAsync(id, chave, ctx)));

    // ── Editor ──────────────────────────────────────────────────────────────

    /// <summary>O desenho de uma definição ainda não gravada ({ Definicao, PdticId, Nome }), conferida antes.</summary>
    [HttpPost("fluxos/desenho")]
    public Task<IActionResult> Desenho([FromBody] JsonElement corpo) =>
        Executar(async ctx => Svg(await _fluxos.DesenhoAsync(PeFluxoDesenhoDTO.Ler(corpo), ctx)));

    /// <summary>
    /// A geometria de uma definição ainda não gravada ({ Definicao, PdticId, Nome }), a cada
    /// mudança do editor visual (E9): a definição incompleta também é desenhada, com os problemas
    /// em Erros; 400 { Code, Message, Erros } só para a ilegível. Não grava nada.
    /// </summary>
    [HttpPost("fluxos/geometria")]
    public Task<IActionResult> Geometria([FromBody] JsonElement corpo) =>
        Executar(async ctx => Ok(await _fluxos.GeometriaAsync(PeFluxoDesenhoDTO.Ler(corpo), ctx)));

    /// <summary>Confere uma definição sem gravar ({ Definicao }): { Valida, Erros, Definicao com os números }.</summary>
    [HttpPost("fluxos/validacao")]
    public Task<IActionResult> Validar([FromBody] JsonElement corpo) =>
        Executar(async ctx => Ok(await _fluxos.ValidarAsync(PeFluxoDesenhoDTO.Ler(corpo), ctx)));

    /// <summary>Os nomes do dicionário para raias e passos (?pdticId= traz os do órgão).</summary>
    [HttpGet("fluxos/nomes")]
    public Task<IActionResult> Nomes([FromQuery] long? pdticId) =>
        Executar(async ctx => Ok(await _fluxos.NomesAsync(pdticId, ctx)));

    // ── Apoio ───────────────────────────────────────────────────────────────

    private static IActionResult Svg(string svg) =>
        new ContentResult { Content = svg, ContentType = PeFluxoService.TipoSvg + "; charset=utf-8", StatusCode = StatusCodes.Status200OK };

    private Task<IActionResult> Executar(Func<PeUserContext, Task<IActionResult>> acao) =>
        PeRespostas.ExecutarAsync(async () =>
        {
            var ctx = await _permissoes.GetContextAsync(User);
            if (ctx == null) return PeRespostas.CadastroNaoEncontrado();
            return await acao(ctx);
        });
}
