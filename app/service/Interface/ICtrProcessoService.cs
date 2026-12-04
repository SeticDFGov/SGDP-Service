using api.Common;
using api.Contratacoes;
using Models.Contratacoes;
using service.Contratacoes;

namespace service.Interface;

public interface ICtrProcessoService
{
    Task<PagedResponse<CtrProcessoResponse>> ListarAsync(CtrProcessoFiltro filtro);

    /// <summary>Siglas distintas dos processos ativos, ordenadas (autocompletar).</summary>
    Task<List<string>> ListarSiglasAsync();

    /// <summary>CSV da listagem filtrada, sem paginação (até 5.000 linhas).</summary>
    Task<byte[]> ExportarCsvAsync(CtrProcessoFiltro filtro);

    /// <summary>Entidade ativa (null quando inexistente ou excluída) — para o 404 do controller.</summary>
    Task<CtrProcesso?> GetEntidadeAsync(long id);

    Task<CtrProcessoResponse> GetAsync(long id);

    Task<CtrProcessoResponse> CriarAsync(CtrProcessoCreateDTO dto, CtrUserContext ctx);

    Task<CtrProcessoResponse> AtualizarAsync(long id, CtrProcessoUpdateDTO dto, CtrUserContext ctx);

    /// <summary>Soft delete: some das listas, a linha permanece auditável.</summary>
    Task ExcluirAsync(long id, CtrUserContext ctx);

    Task<CtrProcessoResponse> RegistrarCheckpointAsync(long id, CtrCheckpointDTO dto, CtrUserContext ctx);

    /// <summary>
    /// Marca o processo como contratação anterior ao regime (registro histórico) ou desfaz a
    /// marca, devolvendo-o à supervisão contínua.
    /// </summary>
    Task<CtrProcessoResponse> MarcarAnteriorAoRegimeAsync(long id, CtrAnteriorAoRegimeDTO dto, CtrUserContext ctx);

    Task<CtrPainelResponse> MontarPainelAsync(int diasSemMovimento);

    /// <summary>
    /// Relatório de tempos de tramitação dentro da SGDI: os processos que passam nos filtros da
    /// lista (com os de contrato assinado; sem origem escolhida, sem os registros históricos), os
    /// tempos de cada um, o resumo de cada trecho e o resumo por categoria (até 5.000 processos).
    /// </summary>
    Task<CtrRelatorioTemposResponse> MontarRelatorioTemposAsync(CtrProcessoFiltro filtro);

    /// <summary>
    /// Painel público (anônimo): os processos de supervisão contínua, em análise e assinados,
    /// só com os campos abertos (sem o valor).
    /// </summary>
    Task<CtrPainelPublicoResponse> MontarPainelPublicoAsync();
}
