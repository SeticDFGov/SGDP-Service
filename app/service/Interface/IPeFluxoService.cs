using api.Planejamento;
using service.Planejamento;

namespace service.Interface;

/// <summary>
/// Os fluxos do módulo Governança Estratégica (E6): os fluxos do guia como modelo (o
/// administrador do módulo edita), a cópia que o órgão adapta no PDTIC dele (só existe quando
/// ele muda alguma coisa) e o desenho automático em SVG (com os nomes do dicionário do órgão; o
/// cronograma sugerido do plano de trabalho saiu em 2026-12-03). Desde a E9, a geometria do mesmo desenho (de onde o
/// SVG sai) para o editor visual. Autorização aqui, pelo IPePermissionService; erros como
/// ApiException (1090 a 1099 e os anteriores do módulo).
/// </summary>
public interface IPeFluxoService
{
    /// <summary>Os fluxos do guia como modelo, na ordem (qualquer papel do módulo lê).</summary>
    Task<List<PeFluxoModeloResponse>> ModelosAsync(PeUserContext ctx);

    /// <summary>Grava o nome e a definição de um modelo (pe_admin e admin geral), com histórico.</summary>
    Task<PeFluxoModeloResponse> SalvarModeloAsync(string chave, PeFluxoSalvarDTO dto, PeUserContext ctx);

    /// <summary>O desenho do modelo, com os nomes padrão no lugar dos marcadores.</summary>
    Task<string> SvgDoModeloAsync(string chave, PeUserContext ctx);

    /// <summary>Os fluxos do PDTIC (todos os modelos, com a imagem que o órgão enviou, quando há).</summary>
    Task<List<PeFluxoResumoResponse>> DoPdticAsync(long pdticId, PeUserContext ctx);

    /// <summary>O fluxo do PDTIC: o modelo (desde a segunda rodada da SBGP o órgão não edita o fluxo), com a imagem do órgão.</summary>
    Task<PeFluxoResponse> ObterAsync(long pdticId, string chave, PeUserContext ctx);

    /// <summary>O desenho do sistema para o fluxo do PDTIC (o do modelo), com os nomes do dicionário do órgão.</summary>
    Task<string> SvgAsync(long pdticId, string chave, PeUserContext ctx);

    /// <summary>
    /// Segunda rodada da SBGP: envia (ou troca) a imagem do órgão para o fluxo (PNG, JPEG ou SVG, até 5 MB;
    /// o SVG passa por uma conferência que recusa script, eventos e endereços externos). A equipe do
    /// PDTIC, com o passo da metodologia (1.2) editável. Devolve o fluxo do PDTIC.
    /// </summary>
    Task<PeFluxoResumoResponse> EnviarImagemAsync(long pdticId, string chave, PeArquivoUpload upload, PeUserContext ctx);

    /// <summary>A imagem que o órgão enviou para o fluxo (404 PeArquivoNaoEncontrado sem imagem).</summary>
    Task<PeArquivoDownload> ImagemAsync(long pdticId, string chave, PeUserContext ctx);

    /// <summary>Tira a imagem do órgão: o fluxo volta a mostrar a figura do sistema. Sem imagem, não faz nada.</summary>
    Task<PeFluxoResumoResponse> ApagarImagemAsync(long pdticId, string chave, PeUserContext ctx);

    /// <summary>O desenho de uma definição ainda não gravada (prévia do editor); confere antes (400 com Erros).</summary>
    Task<string> DesenhoAsync(PeFluxoDesenhoDTO dto, PeUserContext ctx);

    /// <summary>Confere uma definição sem gravar: os erros ou, sem erro, a definição numerada.</summary>
    Task<PeFluxoValidacaoResponse> ValidarAsync(PeFluxoDesenhoDTO dto, PeUserContext ctx);

    /// <summary>Os nomes do dicionário que raias e passos podem usar (com os do órgão, quando há o PDTIC).</summary>
    Task<List<PeFluxoNomeResponse>> NomesAsync(long? pdticId, PeUserContext ctx);

    /// <summary>
    /// A geometria do desenho automático de uma definição ainda não gravada (E9, o editor
    /// visual): desenha também a definição incompleta, com os problemas em Erros; 400 só para a
    /// definição ilegível. Mesma permissão da prévia em SVG.
    /// </summary>
    Task<PeFluxoGeometria> GeometriaAsync(PeFluxoDesenhoDTO dto, PeUserContext ctx);

    /// <summary>A geometria do modelo, com os nomes padrão (a mesma de onde sai o SVG do modelo).</summary>
    Task<PeFluxoGeometria> GeometriaDoModeloAsync(string chave, PeUserContext ctx);

}
