using api.Planejamento;
using Models.Planejamento;

namespace service.Planejamento;

/// <summary>
/// As marcas de "não se aplica" de um PDTIC que valem (considerações da SBGP, 2026-12-03): as das
/// seções e as dos campos que o órgão vê e que aceitam a marca hoje (opcionais, não travados; o
/// campo, também não principal nem calculado). A marca que deixou de valer (o item passou a ser
/// obrigatório por um ajuste ou uma mudança do modelo, ou saiu do passo a passo) é ignorada e volta
/// a valer quando o item volta a aceitar, como o "não se aplica" do passo.
/// </summary>
public sealed class PeMarcasNaoSeAplica
{
    public static readonly PeMarcasNaoSeAplica Nenhuma = new(new List<PePdticNaoSeAplica>());

    public PeMarcasNaoSeAplica(List<PePdticNaoSeAplica> itens)
    {
        Itens = itens;
        Secoes = itens.Where(i => i.CampoId == null).Select(i => i.SecaoId).ToHashSet();
        Campos = itens.Where(i => i.CampoId != null).Select(i => i.CampoId!.Value).ToHashSet();
    }

    // As marcas que valem, na ordem em que foram lidas
    public List<PePdticNaoSeAplica> Itens { get; }

    // As seções inteiras marcadas
    public HashSet<long> Secoes { get; }

    // Os campos marcados
    public HashSet<long> Campos { get; }

    public bool Vazia => Itens.Count == 0;
}

/// <summary>
/// O "não se aplica" de seção e de campo do PDTIC (considerações da SBGP, 2026-12-03; decisão 1:
/// campo a campo, sem a forma do passo). Regras puras, sobre a trilha do órgão e as marcas lidas:
/// <list type="bullet">
/// <item>A marca (tabela pe_pdtic_nao_se_aplica) só é lida e gravada com a versão 10 do modelo
/// inicial carregada (<see cref="Ativo"/>), que só carrega com a migration PeNaoSeAplicaItens
/// aplicada (regra do deploy).</item>
/// <item>Aceita a marca a seção opcional para o órgão e não travada, e o campo opcional, não
/// travado, que não é o principal da seção nem calculado (<see cref="PeTrilhaSecao.AceitaNaoSeAplica"/>
/// e <see cref="PeTrilhaCampo.AceitaNaoSeAplica"/>). O obrigatório no nível base não aceita: o passo
/// opcional inteiro já tem o "não se aplica" do passo.</item>
/// <item>A seção marcada não pede registro nem os obrigatórios dos registros dela; o campo marcado não
/// é exigido. Vale na situação do passo, no envio ao CGTIC e na régua do nível alcançado, em que a
/// marca conta como atendido também nos níveis em que o item é obrigatório (<see cref="Aplicar"/>).</item>
/// </list>
/// </summary>
public static class PeNaoSeAplicaItens
{
    /// <summary>A versão 10 do modelo inicial carregada (a tabela das marcas existe).</summary>
    public static bool Ativo(IReadOnlyList<PeConfiguracao> configuracoes) =>
        (PeAcompanhamentoAtivo.Inteiro(configuracoes.FirstOrDefault(c => c.Chave == PeConfiguracao.ChaveVersaoModelo)?.Valor) ?? 0)
        >= PeCarregadorModelo.VersaoDasConsideracoes;

    /// <summary>409 PeModeloIndisponivel enquanto a versão 10 não foi carregada (o intervalo da atualização).</summary>
    public static void Exigir(PeModeloDados dados)
    {
        if (!dados.NaoSeAplicaItensAtivo)
            throw new ApiException(ErrorCode.PeModeloIndisponivel, "Esta parte do módulo está sendo atualizada. Tente de novo em alguns minutos.");
    }

    /// <summary>As marcas que valem na trilha dada (a do órgão do PDTIC; na régua sem órgão, a de referência).</summary>
    public static PeMarcasNaoSeAplica Validas(IEnumerable<PePdticNaoSeAplica> marcas, PeTrilhaOrgao trilha)
    {
        var validas = marcas.Where(m =>
        {
            if (trilha.Secao(m.SecaoId) is not { } visivel) return false;
            if (m.CampoId == null) return visivel.Secao.AceitaNaoSeAplica;
            return visivel.Secao.Campos.FirstOrDefault(c => c.Id == m.CampoId) is { AceitaNaoSeAplica: true };
        }).ToList();
        return validas.Count == 0 ? PeMarcasNaoSeAplica.Nenhuma : new PeMarcasNaoSeAplica(validas);
    }

    /// <summary>
    /// As seções como a análise usa, com as marcas aplicadas: a seção marcada deixa de pedir registro
    /// e os obrigatórios (fica completa), e o campo marcado deixa de ser obrigatório. Sem marca, a
    /// mesma lista.
    /// </summary>
    public static IReadOnlyList<PeSecaoDoDono> Aplicar(IReadOnlyList<PeSecaoDoDono> secoes, PeMarcasNaoSeAplica marcas)
    {
        if (marcas.Vazia) return secoes;
        return secoes.Select(s =>
        {
            var secaoMarcada = marcas.Secoes.Contains(s.Secao.Id);
            if (!secaoMarcada && !s.Visiveis.Any(v => v.Obrigatorio && marcas.Campos.Contains(v.Campo.Id))) return s;
            return new PeSecaoDoDono
            {
                Secao = s.Secao,
                Campos = s.Campos,
                Visiveis = s.Visiveis
                    .Select(v => v.Obrigatorio && (secaoMarcada || marcas.Campos.Contains(v.Campo.Id)) ? v with { Obrigatorio = false } : v)
                    .ToList(),
                Opcoes = s.Opcoes,
                Obrigatoria = s.Obrigatoria && !secaoMarcada,
                PorCiclo = s.PorCiclo
            };
        }).ToList();
    }

    /// <summary>Marca na trilha (resposta do GET modelo/trilha com o pdticId) as seções e os campos com a marca que vale.</summary>
    public static void Marcar(PeTrilhaOrgao trilha, PeMarcasNaoSeAplica marcas)
    {
        foreach (var secao in trilha.Passos.SelectMany(p => p.Secoes))
        {
            secao.NaoSeAplica = marcas.Secoes.Contains(secao.Id);
            foreach (var campo in secao.Campos) campo.NaoSeAplica = marcas.Campos.Contains(campo.Id);
        }
    }

    /// <summary>As marcas que valem nas seções de um passo, na forma da resposta.</summary>
    public static List<PeNaoSeAplicaItemResponse> DoPasso(PeTrilhaPasso passo, PeMarcasNaoSeAplica marcas, PeNomes nomes)
    {
        if (marcas.Vazia) return new List<PeNaoSeAplicaItemResponse>();
        var secoes = passo.Secoes.ToDictionary(s => s.Id);
        return marcas.Itens
            .Where(m => secoes.ContainsKey(m.SecaoId))
            .Select(m =>
            {
                var secao = secoes[m.SecaoId];
                return new PeNaoSeAplicaItemResponse
                {
                    SecaoId = secao.Id,
                    SecaoChave = secao.Chave,
                    CampoId = m.CampoId,
                    CampoChave = m.CampoId == null ? null : secao.Campos.First(c => c.Id == m.CampoId).Chave,
                    MarcadoEm = m.MarcadoEm,
                    MarcadoPor = m.MarcadoPor,
                    MarcadoPorNome = nomes.DeObrigatorio(m.MarcadoPor)
                };
            })
            .ToList();
    }
}
