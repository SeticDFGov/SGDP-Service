using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.Options;
using service;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>
/// Erros de binding e de validação de modelo do [ApiController] nos controllers do módulo
/// Decisões saem como { Code, Message } (400 DecDadosInvalidos; corpo acima do teto do
/// envio, 400 DecArquivoInvalido com o máximo de arquivos), como os demais erros do módulo. Os outros módulos continuam com a resposta padrão (o ProblemDetails do framework):
/// a fábrica original é guardada e usada para todo controller fora deste namespace.
/// </summary>
public static class DecErrosModelo
{
    public const string Mensagem = "Os dados enviados não estão no formato esperado. Confira os campos e tente de novo.";

    public static void Configurar(ApiBehaviorOptions opcoes)
    {
        var original = opcoes.InvalidModelStateResponseFactory;
        opcoes.InvalidModelStateResponseFactory = contexto =>
            !EhDoModulo(contexto.ActionDescriptor) ? original(contexto)
            : CorpoGrandeDemais(contexto.ModelState) ? RespostaCorpoGrande(contexto.HttpContext)
            : Resposta();
    }

    /// <summary>
    /// O formulário não foi lido porque o corpo passou do teto (do envio ou do multipart). O
    /// MVC guarda só a mensagem da ValueProviderException ("Failed to read the request form.
    /// Multipart body length limit ... exceeded." ou "... Request body too large ..."), então a
    /// conferência é pelo texto, com a exceção como segunda via.
    /// </summary>
    public static bool CorpoGrandeDemais(ModelStateDictionary estado) =>
        estado.Values.SelectMany(v => v.Errors).Any(e =>
            TextoDeCorpoGrande(e.ErrorMessage)
            || e.Exception is ValueProviderException { InnerException: BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } }
            || (e.Exception is ValueProviderException { InnerException: InvalidDataException invalido } && TextoDeCorpoGrande(invalido.Message)));

    private static bool TextoDeCorpoGrande(string? texto) =>
        !string.IsNullOrEmpty(texto)
        && (texto.Contains("body length limit", StringComparison.OrdinalIgnoreCase)
            || texto.Contains("request body too large", StringComparison.OrdinalIgnoreCase));

    private static IActionResult RespostaCorpoGrande(HttpContext http)
    {
        var limite = http.RequestServices?.GetService<IOptionsMonitor<DecOpcoes>>()?.CurrentValue.Envio.LimiteDiarioPorPessoa
            ?? DecDocumentoService.MaxArquivosPorEnvio;
        var arquivos = Math.Clamp(limite, 1, DecDocumentoService.MaxArquivosPorEnvio);
        return new BadRequestObjectResult(new
        {
            Code = (int)ErrorCode.DecArquivoInvalido,
            Message = $"O envio passa do tamanho aceito de cada vez: até {arquivos} arquivo{(arquivos == 1 ? "" : "s")} de 25 MB. Envie menos arquivos por vez."
        });
    }

    public static bool EhDoModulo(Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor acao) =>
        acao is ControllerActionDescriptor c && c.ControllerTypeInfo.Namespace == typeof(DecErrosModelo).Namespace;

    public static IActionResult Resposta() =>
        new BadRequestObjectResult(new { Code = (int)ErrorCode.DecDadosInvalidos, Message = Mensagem })
        {
            StatusCode = StatusCodes.Status400BadRequest
        };
}
