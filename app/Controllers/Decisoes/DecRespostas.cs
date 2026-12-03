using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using service;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>
/// Respostas de erro dos controllers do módulo Decisões, sempre como { Code, Message }
/// (faixa 1200 a 1219 do ErrorCode), nunca um 500 sem corpo:
/// <list type="bullet">
/// <item>ApiException: 404 (não encontrado), 409 (situação que não aceita a operação,
/// conflito), 429 (downloads simultâneos), 503 (indisponível) e 400 para o resto;</item>
/// <item>tabela ou coluna dec_ que ainda não existe (o PR publica o código antes da
/// migration, que só roda no merge): 503 DecIndisponivel;</item>
/// <item>DbUpdateException: classificado por <see cref="DecErroBanco.Classificar(DbUpdateException)"/>
/// (concorrência 409, unicidade 409 ou 400 conforme a restrição, CHECK e faixa numérica 400,
/// o resto 500 DecErroInesperado, sempre com corpo).</item>
/// </list>
/// </summary>
internal static class DecRespostas
{
    public const string MensagemIndisponivel = "O módulo de decisões e orientações está sendo atualizado. Tente de novo em alguns minutos.";

    public static async Task<IActionResult> ExecutarAsync(Func<Task<IActionResult>> acao)
    {
        try
        {
            return await acao();
        }
        catch (ApiException ex)
        {
            return Erro(ex);
        }
        catch (Exception ex) when (DecBanco.TabelaAusente(ex))
        {
            return Corpo(StatusCodes.Status503ServiceUnavailable, ErrorCode.DecIndisponivel, MensagemIndisponivel);
        }
        catch (DbUpdateException ex)
        {
            var erro = DecErroBanco.Classificar(ex);
            return Corpo(erro.Status, erro.Codigo, erro.Mensagem);
        }
    }

    public static int Status(ErrorCode codigo) => codigo switch
    {
        ErrorCode.DecNaoEncontrado => StatusCodes.Status404NotFound,
        ErrorCode.DecSituacaoInvalida or ErrorCode.DecConflito => StatusCodes.Status409Conflict,
        ErrorCode.DecIndisponivel => StatusCodes.Status503ServiceUnavailable,
        ErrorCode.DecMuitosDownloads => StatusCodes.Status429TooManyRequests,
        ErrorCode.DecErroInesperado => StatusCodes.Status500InternalServerError,
        _ => StatusCodes.Status400BadRequest
    };

    public static IActionResult Erro(ApiException ex) =>
        new ObjectResult(new { ex.Error.Code, ex.Error.Message }) { StatusCode = Status((ErrorCode)ex.Error.Code) };

    public static IActionResult Corpo(int status, ErrorCode codigo, string mensagem) =>
        new ObjectResult(new { Code = (int)codigo, Message = mensagem }) { StatusCode = status };

    /// <summary>E-mail de quem chama (o mesmo claim dos outros módulos).</summary>
    public static string? Email(ClaimsPrincipal user) => user.FindFirst(ClaimTypes.Email)?.Value;

    public static IActionResult SemEmail() =>
        Corpo(StatusCodes.Status401Unauthorized, ErrorCode.DecDadosInvalidos, "Seu login não trouxe o e-mail. Saia e entre de novo.");

    /// <summary>
    /// O PDF por stream (sem carregar o binário inteiro): Content-Disposition (inline ou anexo)
    /// com o nome original (filename em ASCII e filename* em UTF-8, RFC 6266), nosniff,
    /// Content-Length e ETag (o SHA-256 do conteúdo). Com If-None-Match igual, 304 sem corpo.
    /// Cache: público curto (5 min) na página pública; sem cache na conferência.
    /// </summary>
    public static async Task<IActionResult> PdfAsync(HttpContext http, DecPdfInfo info, bool anexo, bool cachePublico,
        Func<Stream, CancellationToken, Task> copiar)
    {
        var resposta = http.Response;
        var etag = new EntityTagHeaderValue($"\"{info.Sha256}\"");
        resposta.Headers[HeaderNames.ETag] = etag.ToString();
        resposta.Headers[HeaderNames.CacheControl] = cachePublico ? CachePublico : "no-store";
        resposta.Headers[HeaderNames.XContentTypeOptions] = "nosniff";

        var seNaoBater = http.Request.GetTypedHeaders().IfNoneMatch;
        if (seNaoBater != null && seNaoBater.Any(e => e.Equals(EntityTagHeaderValue.Any) || e.Compare(etag, useStrongComparison: false)))
            return new StatusCodeResult(StatusCodes.Status304NotModified);

        var disposicao = new ContentDispositionHeaderValue(anexo ? "attachment" : "inline");
        disposicao.SetHttpFileName(info.Nome);
        resposta.Headers[HeaderNames.ContentDisposition] = disposicao.ToString();
        resposta.ContentType = "application/pdf";
        resposta.ContentLength = info.Tamanho;
        try
        {
            await copiar(resposta.Body, http.RequestAborted);
        }
        catch when (!resposta.HasStarted)
        {
            // Nada foi escrito ainda: limpa os cabeçalhos do PDF e deixa a resposta de erro sair
            resposta.Clear();
            throw;
        }
        return new EmptyResult();
    }

    public const string CachePublico = "public, max-age=300";

    /// <summary>O arquivo do multipart, lido só quando o serviço pedir (até o limite; o que passa não é lido).</summary>
    public static DecArquivoEnviado Preguicoso(IFormFile arquivo) =>
        new(arquivo.FileName, arquivo.Length, null, ct => LerAsync(arquivo, ct));

    private static async Task<byte[]?> LerAsync(IFormFile arquivo, CancellationToken ct)
    {
        if (arquivo.Length > DecDocumentoService.LimiteArquivoBytes) return null;
        using var memoria = new MemoryStream((int)arquivo.Length);
        await arquivo.CopyToAsync(memoria, ct);
        return memoria.ToArray();
    }

    public static async Task<string> LerTextoAsync(IFormFile arquivo, CancellationToken ct)
    {
        using var leitor = new StreamReader(arquivo.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await leitor.ReadToEndAsync(ct);
    }
}
