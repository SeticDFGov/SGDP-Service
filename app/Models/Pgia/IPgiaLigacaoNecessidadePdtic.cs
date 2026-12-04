namespace Models.Pgia;

/// <summary>
/// Cadastro do PGIA que pode ser ligado a uma necessidade do PDTIC do órgão (Governança
/// Estratégica): o sistema de IA e o contrato de IA. O id do registro em <c>pe_registro</c> fica
/// sem FK entre módulos, e o retrato (código, descrição e versão do PDTIC) é gravado no momento
/// da ligação, para a tela não depender das tabelas <c>pe_</c> e o dado sobreviver se o registro
/// for apagado ou a versão do PDTIC for substituída.
/// </summary>
public interface IPgiaLigacaoNecessidadePdtic
{
    long? NecessidadePdticRegistroId { get; set; }

    string? NecessidadePdticCodigo { get; set; }

    string? NecessidadePdticDescricao { get; set; }

    string? NecessidadePdticVersao { get; set; }
}
