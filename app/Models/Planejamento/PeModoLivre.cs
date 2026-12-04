namespace Models.Planejamento;

/// <summary>
/// O "não se aplica" de uma seção ou de um campo num PDTIC (considerações da SBGP, 2026-12-03:
/// campo a campo, sem a forma do passo). Uma linha por PDTIC e seção (CampoId nulo: a seção
/// inteira) ou por PDTIC e campo (com o SecaoId do campo). Só seção ou campo opcional para o órgão
/// aceita (o obrigatório no nível base, o travado e o principal da seção, não). A marca não exige o
/// item no envio, na situação do passo nem no nível alcançado (conta como atendido na régua).
/// Desfazer apaga a linha. Só é lida e gravada com a versão 10 do modelo inicial carregada (regra
/// do deploy). Tabela pe_pdtic_nao_se_aplica; mapeamento em PeModelConfiguration.
/// </summary>
public class PePdticNaoSeAplica
{
    public long Id { get; set; }

    public long PdticId { get; set; }

    public PePdtic? Pdtic { get; set; }

    public long SecaoId { get; set; }

    public PeSecao? Secao { get; set; }

    // Nulo: a seção inteira
    public long? CampoId { get; set; }

    public PeCampo? Campo { get; set; }

    public DateTime MarcadoEm { get; set; }

    public string MarcadoPor { get; set; } = string.Empty;
}

/// <summary>
/// A validação da equipe num passo da elaboração do PDTIC (F3): quem marcou e quando e, se os
/// dados do passo mudaram depois, a data da primeira mudança. São colunas novas de
/// pe_pdtic_passo, mapeadas por table splitting (a mesma linha do "não se aplica"), para as
/// consultas de sempre não selecionarem as colunas novas: no intervalo do deploy (o PR publica o
/// código antes da migration, que só roda no merge), o "não se aplica" continua funcionando. Só é
/// lida e gravada com a versão 8 do modelo inicial carregada. Marcar num passo sem linha cria a
/// linha (com o "não se aplica" desmarcado); desmarcar põe as três colunas em nulo.
/// </summary>
public class PePdticPassoValidacao
{
    public long PdticId { get; set; }

    public long PassoId { get; set; }

    public PePdticPasso? Linha { get; set; }

    // validado_em e validado_por (juntos; o CHECK do banco confere)
    public DateTime ValidadoEm { get; set; }

    public string ValidadoPor { get; set; } = string.Empty;

    // validacao_alterada_em: a primeira mudança nos dados do passo depois da validação (só com a validação)
    public DateTime? AlteradaEm { get; set; }
}
