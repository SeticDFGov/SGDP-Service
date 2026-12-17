using api.Common;
using api.Planejamento;
using Models.Planejamento;
using service.Planejamento;

namespace service.Interface;

/// <summary>
/// O PDTIC de cada órgão (E4): abrir, ler, listar os atuais, a situação de cada passo da
/// trilha (com os avisos do guia), o "não se aplica", a conferência dos temas das ações e os
/// sistemas de IA do PGIA do órgão. A autorização fica aqui, pelo IPePermissionService;
/// erros como ApiException (1050 a 1069, e os anteriores do módulo).
/// </summary>
public interface IPePdticService
{
    /// <summary>
    /// Segunda rodada da SBGP: a priorização das necessidades no passo dela (3.2), com as necessidades do
    /// 2.6 na ordem da prioridade. 404 PePassoIndisponivel quando o passo ou a seção não aparece para o órgão.
    /// </summary>
    Task<PePriorizacaoResponse> PriorizacaoAsync(long id, PeUserContext ctx);

    /// <summary>
    /// Segunda rodada da SBGP: grava só os campos da priorização de uma necessidade (o mesmo registro do
    /// 2.6); a equipe do PDTIC e o admin geral, com o passo da priorização editável.
    /// </summary>
    Task<PePriorizacaoItemResponse> PriorizarAsync(long id, long registroId, PeRegistroSalvarDTO dto, PeUserContext ctx);

    /// <summary>
    /// O PDTIC atual do órgão (sem orgaoId, o da própria pessoa): a versão em elaboração (a
    /// revisão, quando há), senão a vigente; nulo quando não há nenhuma.
    /// </summary>
    Task<PePdticResponse?> AtualAsync(long? orgaoId, PeUserContext ctx);

    /// <summary>Todas as versões do PDTIC do órgão (sem orgaoId, o da própria pessoa), da mais nova para a mais antiga (E7).</summary>
    Task<List<PePdticResponse>> VersoesAsync(long? orgaoId, PeUserContext ctx);

    Task<PePdticResponse> ObterAsync(long id, PeUserContext ctx);

    /// <summary>A resposta do PDTIC sem conferir quem lê (quem chama já conferiu; o caminho da aprovação usa).</summary>
    Task<PePdticResponse> ResponderAsync(long id, PeUserContext ctx);

    /// <summary>
    /// Abre o PDTIC (versão 1.0, em elaboração), já com os princípios do art. 4º como sugestão no
    /// passo 1.8 (F2); 409 se o órgão já tem um em andamento (em elaboração ou vigente).
    /// </summary>
    Task<PePdticResponse> AbrirAsync(PePdticCriarDTO dto, PeUserContext ctx);

    /// <summary>
    /// Os PDTICs de todos os órgãos (papéis globais e admin geral), por sigla: sem filtro de
    /// situação, os atuais; com ele, os daquela situação, inclusive encerrado e substituído (F2).
    /// Cada item com o nível que aquela versão alcançou (F3), calculado para a página inteira.
    /// </summary>
    Task<PagedResponse<PePdticListaItemResponse>> ListarAsync(PePdticConsulta consulta, PeUserContext ctx);

    Task<PePdticSituacaoResponse> SituacaoAsync(long id, PeUserContext ctx);

    /// <summary>
    /// A situação dos passos já com o PDTIC e a trilha do órgão em mãos (sem conferir quem lê; a
    /// E7 e a E8 usam). Com ctx, o PodeEditar de cada passo; sem ele, falso.
    /// </summary>
    Task<PePdticSituacaoResponse> CalcularSituacaoAsync(PePdtic pdtic, PeTrilhaOrgao trilha, PeUserContext? ctx = null);

    /// <summary>A situação dos passos com o que falta em cada passo pendente (o envio ao CGTIC usa).</summary>
    Task<PeSituacaoDetalhada> DetalharSituacaoAsync(PePdtic pdtic, PeTrilhaOrgao trilha, PeUserContext? ctx = null);

    Task<PePassoSituacaoResponse> MarcarNaoSeAplicaAsync(long id, long passoId, PeNaoSeAplicaDTO dto, PeUserContext ctx);

    Task<PePassoSituacaoResponse> DesmarcarNaoSeAplicaAsync(long id, long passoId, PeUserContext ctx);

    /// <summary>
    /// Desde 2026-12-03: marca a seção (campoChave nulo) ou o campo como "não se aplica" no PDTIC;
    /// devolve a situação do passo da seção. Marcar de novo não muda nada.
    /// </summary>
    Task<PePassoSituacaoResponse> MarcarItemNaoSeAplicaAsync(long id, string secaoChave, string? campoChave, PeUserContext ctx);

    /// <summary>Desde 2026-12-03: desfaz o "não se aplica" da seção ou do campo (sem marca, não faz nada); devolve a situação do passo.</summary>
    Task<PePassoSituacaoResponse> DesmarcarItemNaoSeAplicaAsync(long id, string secaoChave, string? campoChave, PeUserContext ctx);

    /// <summary>F3: marca o passo como validado pela equipe (PUT pdtic/{id}/passos/{passoId}/validacao).</summary>
    Task<PePassoSituacaoResponse> ValidarPassoAsync(long id, long passoId, PeUserContext ctx);

    /// <summary>F3: desfaz a validação da equipe (DELETE pdtic/{id}/passos/{passoId}/validacao).</summary>
    Task<PePassoSituacaoResponse> DesfazerValidacaoAsync(long id, long passoId, PeUserContext ctx);

    Task<PeTemasResponse> TemasAsync(long id, PeUserContext ctx);

    Task<List<PeSistemaIaPgiaResponse>> SistemasIaAsync(long id, PeUserContext ctx);
}

/// <summary>
/// O caminho da aprovação do PDTIC (E7, rodada A): a prévia do envio, enviar ao CGTIC,
/// publicar, encerrar, revisar e registrar o PDTIC aprovado fora do sistema. A decisão do
/// CGTIC fica no IPeDeliberacaoService. Erros como ApiException (1100 a 1119, e os anteriores
/// do módulo); o envio com pendências lança PePendenciasException, e a publicação e o registro
/// externo sem os dados, PeValidacaoException (com Campos).
/// </summary>
public interface IPePdticAprovacaoService
{
    /// <summary>O que falta para enviar ao CGTIC, passo a passo, e se quem chama pode enviar agora.</summary>
    Task<PeEnvioResponse> EnvioAsync(long id, PeUserContext ctx);

    /// <summary>Envia ao CGTIC (a equipe do órgão, em elaboração ou devolvido): gera o PDF enviado e cria a deliberação.</summary>
    Task<PePdticResponse> EnviarAsync(long id, PeUserContext ctx);

    /// <summary>Registra a publicação (a equipe do órgão, com o PDTIC aprovado, a data e o endereço).</summary>
    Task<PePdticResponse> PublicarAsync(long id, PeUserContext ctx);

    /// <summary>Encerra (a equipe, com a aprovação da autoridade máxima; o administrador, com o motivo, depois da vigência).</summary>
    Task<PePdticResponse> EncerrarAsync(long id, PeEncerrarDTO dto, PeUserContext ctx);

    /// <summary>Abre a revisão do PDTIC vigente (a versão seguinte, em elaboração, com a cópia dos dados); devolve o PDTIC novo.</summary>
    Task<PePdticResponse> RevisarAsync(long id, PeRevisaoDTO dto, PeUserContext ctx);

    /// <summary>Registra o PDTIC aprovado fora do sistema (já publicado), para o órgão acompanhar.</summary>
    Task<PePdticResponse> RegistrarExternoAsync(PeRegistroExternoDTO dto, PeUserContext ctx);
}
