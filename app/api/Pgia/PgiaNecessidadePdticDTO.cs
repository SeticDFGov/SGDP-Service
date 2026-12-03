namespace api.Pgia;

/// <summary>
/// Necessidades do PDTIC atual do órgão (Governança Estratégica, seção <c>necessidades</c>),
/// para ligar um sistema de IA ou um contrato de IA a uma delas. A ligação é opcional:
/// sem PDTIC, ou no intervalo do deploy, a lista vem vazia com o motivo.
/// </summary>
public class PgiaNecessidadesPdticResponse
{
    public long OrgaoId { get; set; }

    // PgiaDominios.SituacaoNecessidadesPdtic: com_pdtic, sem_pdtic ou indisponivel
    public string Situacao { get; set; } = string.Empty;

    // Por que a lista está vazia (sem PDTIC, PDTIC sem necessidades ou indisponível); nulo com itens
    public string? Motivo { get; set; }

    // O PDTIC de onde vieram as necessidades: o em elaboração, se houver, senão o vigente
    public long? PdticId { get; set; }

    public string? PdticVersao { get; set; }

    // Rótulo da situação do PDTIC ("Em elaboração", "Publicado"...)
    public string? PdticSituacao { get; set; }

    public List<PgiaNecessidadePdticItem> Necessidades { get; set; } = new();
}

public class PgiaNecessidadePdticItem
{
    // Id do registro em pe_registro: é o valor de NecessidadePdticId nos cadastros
    public long Id { get; set; }

    public string? Codigo { get; set; }

    public string Descricao { get; set; } = string.Empty;

    // Campo "Priorizada?" da necessidade; nulo quando não foi respondido (ou o nível não tem o campo)
    public bool? Priorizada { get; set; }

    public string PdticVersao { get; set; } = string.Empty;
}

/// <summary>Retrato da necessidade escolhida, gravado no cadastro no momento da ligação.</summary>
public class PgiaNecessidadePdticRetrato
{
    public long RegistroId { get; set; }

    public string? Codigo { get; set; }

    public string Descricao { get; set; } = string.Empty;

    public string PdticVersao { get; set; } = string.Empty;
}
