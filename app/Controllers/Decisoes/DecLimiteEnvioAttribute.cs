using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc.Filters;
using service.Decisoes;

namespace Controllers.Decisoes;

/// <summary>
/// Teto do corpo do envio de PDFs: até 10 arquivos de 25 MB mais a folga do multipart
/// (<see cref="DecDocumentoService.LimiteRequisicaoBytes"/>).
/// Faz o papel do [RequestSizeLimit] e do [RequestFormLimits], que só aceitam constante.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DecLimiteEnvioAttribute : Attribute, IResourceFilter, IOrderedFilter
{
    // Antes do model binding, como os atributos do framework
    public int Order => 900;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var corpo = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (corpo is { IsReadOnly: false }) corpo.MaxRequestBodySize = DecDocumentoService.LimiteRequisicaoBytes;

        var formulario = context.HttpContext.Features.Get<IFormFeature>();
        if (formulario?.Form == null)
            context.HttpContext.Features.Set<IFormFeature>(new FormFeature(context.HttpContext.Request,
                new FormOptions { MultipartBodyLengthLimit = DecDocumentoService.LimiteRequisicaoBytes }));
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
