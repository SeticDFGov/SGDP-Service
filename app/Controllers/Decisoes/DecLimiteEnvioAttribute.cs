using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>
/// Teto do corpo do envio de PDFs, calculado do limite diário configurado: min(10, limite)
/// arquivos de 25 MB mais a folga do multipart (<see cref="DecDocumentoService.LimiteRequisicaoBytes"/>).
/// Faz o papel do [RequestSizeLimit] e do [RequestFormLimits], que só aceitam constante.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DecLimiteEnvioAttribute : Attribute, IResourceFilter, IOrderedFilter
{
    // Antes do model binding, como os atributos do framework
    public int Order => 900;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var opcoes = context.HttpContext.RequestServices.GetRequiredService<IOptionsMonitor<DecOpcoes>>().CurrentValue;
        var limite = DecDocumentoService.LimiteRequisicaoBytes(opcoes.Envio.LimiteDiarioPorPessoa);

        var corpo = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (corpo is { IsReadOnly: false }) corpo.MaxRequestBodySize = limite;

        var formulario = context.HttpContext.Features.Get<IFormFeature>();
        if (formulario?.Form == null)
            context.HttpContext.Features.Set<IFormFeature>(new FormFeature(context.HttpContext.Request,
                new FormOptions { MultipartBodyLengthLimit = limite }));
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
