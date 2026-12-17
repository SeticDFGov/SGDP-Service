using System.Text.Json;
using api.Planejamento;
using Models.Planejamento;

namespace service.Planejamento;

/// <summary>
/// A priorização das necessidades no passo dela (segunda rodada da SBGP, 2026-12-17; decisão D2): as
/// notas GUT, a prioridade calculada, a prioridade simples e o "Priorizada?" deixam de ser preenchidos
/// no cadastro da necessidade (2.6) e passam ao 3.2, no mesmo registro da seção necessidades. O 3.2 é o
/// passo de destino da vista (PeTrilhaVista); a gravação passa pelo motor de registros só com os
/// campos da vista (<see cref="service.Interface.IPeRegistroService.AtualizarCamposAsync"/>).
/// </summary>
public partial class PePdticService
{
    public async Task<PePriorizacaoResponse> PriorizacaoAsync(long id, PeUserContext ctx)
    {
        var pdtic = await LerAsync(_context, _permissoes, id, ctx);
        var trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
        var (passo, vista) = VistaDaPriorizacao(trilha);
        var lista = await _registros.ListarAsync(PeDono.DoPdtic(pdtic.Id), vista.SecaoChave, ctx);
        var campos = CamposDaVista(lista.Secao.Campos, vista);
        var principal = lista.Secao.Campos.FirstOrDefault(c => c.Principal);
        return new PePriorizacaoResponse
        {
            PassoId = passo.Id,
            PassoNumero = passo.Numero,
            SecaoChave = vista.SecaoChave,
            SecaoTitulo = vista.SecaoTitulo,
            PassoDaSecaoNumero = vista.PassoNumero,
            PodeEditar = _permissoes.PodeEditarPdtic(ctx, pdtic.OrgaoId)
                         && PeEdicaoPdtic.Editavel(pdtic, PeEdicaoPdtic.GrupoDoPasso(trilha, passo), passo.Chave),
            Campos = campos,
            Itens = Ordenar(lista.Registros).Select(r => Item(r, campos, principal)).ToList()
        };
    }

    public async Task<PePriorizacaoItemResponse> PriorizarAsync(long id, long registroId, PeRegistroSalvarDTO dto, PeUserContext ctx)
    {
        var pdtic = await LerAsync(_context, _permissoes, id, ctx);
        if (!_permissoes.PodeEditarPdtic(ctx, pdtic.OrgaoId))
            throw new ApiException(ErrorCode.PeSemPermissao, "Só a equipe do PDTIC prioriza as necessidades.");
        var trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
        var (passo, vista) = VistaDaPriorizacao(trilha);
        if (PeEdicaoPdtic.Recusa(pdtic, PeEdicaoPdtic.GrupoDoPasso(trilha, passo), passo.Chave) is string fechado)
            throw PeEdicaoPdtic.Fechado(fechado);
        if (dto.Dados == null)
            throw new ApiException(ErrorCode.PeDadosInvalidos, "Envie as notas da priorização em \"Dados\".");

        var permitidos = vista.Campos.ToHashSet(StringComparer.Ordinal);
        var fora = dto.Dados.Keys.Where(k => !permitidos.Contains(k)).ToList();
        if (dto.Vinculos is { Count: > 0 }) fora.AddRange(dto.Vinculos.Keys.Where(k => !permitidos.Contains(k)));
        if (fora.Count > 0)
            throw new PeValidacaoException(fora.Distinct().ToDictionary(k => k, _ => "Este campo não é preenchido na priorização."));

        var gravado = await _registros.AtualizarCamposAsync(PeDono.DoPdtic(pdtic.Id), vista.SecaoChave, registroId,
            new PeRegistroSalvarDTO { Dados = dto.Dados }, permitidos, passo.Id, ctx);
        var secao = trilha.Secao(vista.SecaoId)!.Value.Secao;
        return Item(gravado, CamposDaVista(secao.Campos, vista), secao.Campos.FirstOrDefault(c => c.Principal));
    }

    /// <summary>O passo da priorização e a vista dele sobre as necessidades; sem eles para o órgão, 404.</summary>
    private static (PeTrilhaPasso Passo, PeTrilhaVista Vista) VistaDaPriorizacao(PeTrilhaOrgao trilha)
    {
        var passo = trilha.Passos.FirstOrDefault(p => p.Chave == PeDominios.Priorizacao.Passo);
        var vista = passo?.Vistas.FirstOrDefault(v => v.SecaoChave == PeDominios.Priorizacao.Secao);
        if (passo == null || vista == null)
            throw new ApiException(ErrorCode.PePassoIndisponivel, "A priorização das necessidades não aparece para o órgão.");
        return (passo, vista);
    }

    private static List<PeTrilhaCampo> CamposDaVista(IEnumerable<PeTrilhaCampo> campos, PeTrilhaVista vista) =>
        campos.Where(c => vista.Campos.Contains(c.Chave)).ToList();

    /// <summary>
    /// A ordem da prioridade: a calculada (da maior para a menor), depois a simples (alta, média e baixa)
    /// e, sem nota, a ordem do cadastro.
    /// </summary>
    internal static IEnumerable<PeRegistroResponse> Ordenar(IEnumerable<PeRegistroResponse> registros)
    {
        static decimal? Calculada(PeRegistroResponse r) =>
            r.Dados.TryGetValue(PeDominios.Priorizacao.CampoPrioridade, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDecimal() : null;
        static int Simples(PeRegistroResponse r) =>
            r.Dados.TryGetValue(PeDominios.Priorizacao.CampoPrioridadeSimples, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() switch { "alta" => 0, "media" => 1, "baixa" => 2, _ => 3 }
                : 3;
        return registros
            .OrderBy(r => Calculada(r) == null ? 1 : 0)
            .ThenByDescending(r => Calculada(r) ?? 0)
            .ThenBy(Simples)
            .ThenBy(r => r.Ordem)
            .ThenBy(r => r.Id);
    }

    private static PePriorizacaoItemResponse Item(PeRegistroResponse registro, IReadOnlyList<PeTrilhaCampo> campos, PeTrilhaCampo? principal)
    {
        var chaves = campos.Select(c => c.Chave).ToHashSet();
        var descricao = principal == null
            ? string.Empty
            : registro.Rotulos.TryGetValue(principal.Chave, out var rotulo) ? rotulo
            : registro.Dados.TryGetValue(principal.Chave, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() ?? string.Empty
            : string.Empty;
        return new PePriorizacaoItemResponse
        {
            RegistroId = registro.Id,
            Codigo = registro.Codigo,
            Descricao = descricao,
            Dados = registro.Dados.Where(d => chaves.Contains(d.Key)).ToDictionary(d => d.Key, d => d.Value),
            Rotulos = registro.Rotulos.Where(d => chaves.Contains(d.Key)).ToDictionary(d => d.Key, d => d.Value),
            Faltam = campos.Where(c => c.Obrigatorio && !c.NaoSeAplica && c.Tipo != PeDominios.TipoCampo.Calculado && !registro.Dados.ContainsKey(c.Chave))
                .Select(c => c.Chave).ToList()
        };
    }
}
