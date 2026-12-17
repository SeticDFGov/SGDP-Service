using System.Text.Json;
using Models.Planejamento;

namespace service.Planejamento;

/// <summary>
/// O passo em que um campo é preenchido, quando não é o passo da seção dele (segunda rodada da SBGP,
/// 2026-12-17, versão 11 do modelo inicial; decisão D2). No modelo inicial são as notas e o resultado
/// da priorização das necessidades (prioridade_simples, gravidade, urgencia, tendencia, prioridade e
/// priorizada): a seção necessidades é cadastrada no 2.6 e os campos da priorização são preenchidos
/// no 3.2, no mesmo registro. O modelo exprime isso no atributo passoEdicao do campo no JSON; o
/// carregador grava a lista em pe_configuracao (chave campos_passo_edicao), sem migration, e o
/// <see cref="PeModeloDados"/> a lê junto com o modelo. Efeitos:
/// <list type="bullet">
/// <item>Trilha: o campo traz PassoEdicao (a chave do passo em que é preenchido) e o passo de destino
/// traz a vista da seção (Vistas: a seção, o passo dela e os campos); quando o passo de destino não
/// aparece para o órgão, o campo volta a ser preenchido no passo da seção.</item>
/// <item>Situação: o passo da seção não cobra esses campos; o passo de destino cobra os obrigatórios
/// deles em cada registro da seção.</item>
/// <item>Gravação pelas rotas de sempre: no PUT, a chave ausente em Dados mantém o valor; nunca são
/// exigidos ao gravar. O passo de destino grava só eles, pela rota própria (a priorização).</item>
/// </list>
/// </summary>
public static class PePassoEdicao
{
    public const string Chave = "campos_passo_edicao";

    public sealed record Item(string Secao, string Campo, string Passo);

    private static readonly JsonSerializerOptions Opcoes = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Os itens gravados (vazio sem a configuração, antes de o carregador trazer a versão 11).</summary>
    public static List<Item> Ler(IEnumerable<PeConfiguracao> configuracoes)
    {
        var valor = configuracoes.FirstOrDefault(c => c.Chave == Chave)?.Valor;
        if (string.IsNullOrWhiteSpace(valor)) return new List<Item>();
        try
        {
            return JsonSerializer.Deserialize<List<Item>>(valor, Opcoes)?.Where(i => i.Secao != null && i.Campo != null && i.Passo != null).ToList()
                   ?? new List<Item>();
        }
        catch (JsonException)
        {
            return new List<Item>();
        }
    }

    /// <summary>
    /// O passo de cada campo pelo id (só os campos e os passos que existem e não estão apagados, e o
    /// passo que não é o da seção).
    /// </summary>
    public static Dictionary<long, long> Resolver(IEnumerable<Item> itens, IReadOnlyList<PeSecao> secoes, IReadOnlyList<PeCampo> campos,
        IReadOnlyList<PePasso> passos)
    {
        var saida = new Dictionary<long, long>();
        foreach (var item in itens)
        {
            var secao = secoes.FirstOrDefault(s => s.Chave == item.Secao && s.ExcluidoEm == null);
            var campo = secao == null ? null : campos.FirstOrDefault(c => c.SecaoId == secao.Id && c.Chave == item.Campo && c.ExcluidoEm == null);
            var passo = passos.FirstOrDefault(p => p.Chave == item.Passo && p.ExcluidoEm == null);
            if (campo == null || passo == null || passo.Id == secao!.PassoId || campo.Principal) continue;
            saida[campo.Id] = passo.Id;
        }
        return saida;
    }
}
