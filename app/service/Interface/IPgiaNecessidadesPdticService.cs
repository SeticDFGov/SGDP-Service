using api.Pgia;
using Models.Pgia;

namespace service.Interface;

/// <summary>
/// Leitura, pelo PGIA, das necessidades do PDTIC do órgão (Governança Estratégica) para a
/// ligação opcional de sistemas e contratos de IA.
/// </summary>
public interface IPgiaNecessidadesPdticService
{
    /// <summary>
    /// As necessidades do PDTIC atual do órgão (o em elaboração, senão o vigente). Sem PDTIC
    /// ou com as tabelas da Governança ausentes (intervalo do deploy), lista vazia com o motivo.
    /// </summary>
    Task<PgiaNecessidadesPdticResponse> ListarAsync(long orgaoId);

    /// <summary>
    /// Confere a necessidade escolhida (do PDTIC em elaboração ou vigente do mesmo órgão) e
    /// devolve o retrato a gravar. Recusa com 400 (<c>PgiaNecessidadePdticInvalida</c>) ou, no
    /// intervalo do deploy, 409 (<c>PgiaNecessidadePdticIndisponivel</c>).
    /// </summary>
    Task<PgiaNecessidadePdticRetrato> ResolverAsync(long registroId, long orgaoId);

    /// <summary>
    /// Aplica a ligação pedida no cadastro: não informada, não muda; nula, tira; a mesma que já
    /// está gravada, não muda (o retrato fica); outra, confere e grava o retrato novo.
    /// </summary>
    Task AplicarLigacaoAsync(IPgiaLigacaoNecessidadePdtic alvo, bool informada, long? registroId, long orgaoId);
}
