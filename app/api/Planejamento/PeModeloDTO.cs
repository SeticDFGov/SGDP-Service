using System.Text.Json;
using System.Text.Json.Serialization;
using service;

namespace api.Planejamento;

// ── GET api/planejamento/modelo ──────────────────────────────────────────────

/// <summary>
/// O catálogo inteiro do modelo (GET modelo): níveis, etapas com passos, seções,
/// campos e opções, e as seções fora do PDTIC (PETIC-DF e catálogo do DF). Os itens
/// apagados só vêm com ?incluirExcluidos=true (administrador).
/// </summary>
public class PeModeloResponse
{
    // F3: como os órgãos usam os níveis, "livre" ou "definido" (antes de a versão 8 do modelo inicial carregar, "definido")
    public string ModoNiveis { get; set; } = "definido";

    public List<PeNivelResponse> Niveis { get; set; } = new();

    public List<PeEtapaResponse> Etapas { get; set; } = new();

    // Escopos petic e df: sem Niveis (dicionário vazio) e com SituacaoGeral
    public List<PeSecaoResponse> SecoesForaDoPdtic { get; set; } = new();
}

public class PeNivelResponse
{
    public long Id { get; set; }

    public string Codigo { get; set; } = string.Empty;

    public string Nome { get; set; } = string.Empty;

    public string? Descricao { get; set; }

    public int Ordem { get; set; }

    public bool Ativo { get; set; }

    // Órgãos com este nível escolhido (nível em uso não é apagado, é desativado)
    public int Orgaos { get; set; }
}

public class PeEtapaResponse
{
    public long Id { get; set; }

    public string Chave { get; set; } = string.Empty;

    public string Titulo { get; set; } = string.Empty;

    public string? Descricao { get; set; }

    public string? ReferenciaGuia { get; set; }

    public int Ordem { get; set; }

    public bool Sistema { get; set; }

    public List<PePassoResponse> Passos { get; set; } = new();
}

public class PePassoResponse
{
    public long Id { get; set; }

    public long EtapaId { get; set; }

    public string Chave { get; set; } = string.Empty;

    public string Titulo { get; set; } = string.Empty;

    public string OQueFazer { get; set; } = string.Empty;

    public string? BaseLegal { get; set; }

    public string? ReferenciaGuia { get; set; }

    public string Tipo { get; set; } = string.Empty;

    // "I" a "IX", ou vários separados por vírgula ("V,VI,IX")
    public string? IncisoDecreto { get; set; }

    public bool Travado { get; set; }

    public bool AceitaNaoSeAplica { get; set; }

    public int Ordem { get; set; }

    public bool Sistema { get; set; }

    public bool Excluido { get; set; }

    // Id do nível (string no JSON) para a situação; todos os níveis aparecem
    public Dictionary<string, string> Niveis { get; set; } = new();

    public List<PeSecaoResponse> Secoes { get; set; } = new();
}

public class PeSecaoResponse
{
    public long Id { get; set; }

    // Nulo nas seções fora do PDTIC
    public long? PassoId { get; set; }

    public string Chave { get; set; } = string.Empty;

    public string Escopo { get; set; } = string.Empty;

    public string Titulo { get; set; } = string.Empty;

    public string? Ajuda { get; set; }

    public string Tipo { get; set; } = string.Empty;

    public string? PrefixoCodigo { get; set; }

    public int Ordem { get; set; }

    public bool NoDocumento { get; set; }

    public bool NaPlanilha { get; set; }

    public bool Travada { get; set; }

    public string? IncisoDecreto { get; set; }

    // Desde a E7 (rodada B): a seção é por ciclo (monitoramento ou avaliacao), ou nulo
    public string? PorCiclo { get; set; }

    public bool Sistema { get; set; }

    public bool Excluido { get; set; }

    // Só fora do PDTIC (escopos petic e df)
    public string? SituacaoGeral { get; set; }

    public Dictionary<string, string> Niveis { get; set; } = new();

    public List<PeCampoResponse> Campos { get; set; } = new();
}

public class PeCampoResponse
{
    public long Id { get; set; }

    public long SecaoId { get; set; }

    public string Chave { get; set; } = string.Empty;

    public string Rotulo { get; set; } = string.Empty;

    public string? Ajuda { get; set; }

    public string Tipo { get; set; } = string.Empty;

    // Objeto JSON, conforme o tipo
    public JsonElement Config { get; set; }

    public bool Principal { get; set; }

    // Travado (o tema das ações) ou principal de seção travada: não desliga
    public bool Travado { get; set; }

    public int Ordem { get; set; }

    public bool NoDocumento { get; set; }

    public bool NaPlanilha { get; set; }

    public string? Largura { get; set; }

    public bool Sistema { get; set; }

    public bool Excluido { get; set; }

    public string? SituacaoGeral { get; set; }

    public Dictionary<string, string> Niveis { get; set; } = new();

    public List<PeOpcaoResponse> Opcoes { get; set; } = new();
}

public class PeOpcaoResponse
{
    public long Id { get; set; }

    public long CampoId { get; set; }

    public string Valor { get; set; } = string.Empty;

    public string Rotulo { get; set; } = string.Empty;

    public int Ordem { get; set; }

    public bool Ativa { get; set; }

    public string? Cor { get; set; }

    // Os três temas do decreto: não são desativados nem apagados
    public bool Travada { get; set; }

    public bool Sistema { get; set; }
}

// ── GET api/planejamento/modelo/trilha ───────────────────────────────────────

/// <summary>
/// A trilha resolvida de um órgão (a tela diz "passo a passo"): só os itens visíveis (situação
/// diferente de desligado), já na ordem e numerados pela posição (etapa N, passo N.M). Desde a
/// F3, com o modo dos níveis; no modo livre, o nível é o base (o padrão) e, desde as considerações
/// da SBGP (2026-12-03), cada passo traz as seções e os campos de todos os níveis em que está ligado,
/// com o obrigatório do nível mínimo (sem a forma do passo). Com o pdticId, cada seção e cada campo
/// dizem se estão marcados "não se aplica" naquele PDTIC.
/// </summary>
public class PeTrilhaResponse
{
    public long OrgaoId { get; set; }

    public string OrgaoSigla { get; set; } = string.Empty;

    public string OrgaoNome { get; set; } = string.Empty;

    // F3: "livre" ou "definido"
    public string ModoNiveis { get; set; } = "definido";

    // No modo livre, o nível base (o primeiro ativo pela ordem)
    public long NivelId { get; set; }

    public string NivelNome { get; set; } = string.Empty;

    // O órgão não tem nível escolhido: vale o primeiro nível ativo pela ordem (no modo livre, sempre verdadeiro)
    public bool NivelPadrao { get; set; }

    // Falso quando o nível do órgão foi desativado (o órgão continua nele até a troca; no modo livre, sempre verdadeiro)
    public bool NivelAtivo { get; set; } = true;

    public List<PeTrilhaEtapa> Etapas { get; set; } = new();
}

public class PeTrilhaEtapa
{
    public int Numero { get; set; }

    public long Id { get; set; }

    public string Chave { get; set; } = string.Empty;

    public string Titulo { get; set; } = string.Empty;

    public string? Descricao { get; set; }

    public string? ReferenciaGuia { get; set; }

    public List<PeTrilhaPasso> Passos { get; set; } = new();
}

public class PeTrilhaPasso
{
    // "N.M" pela posição entre os passos visíveis
    public string Numero { get; set; } = string.Empty;

    public long Id { get; set; }

    public string Chave { get; set; } = string.Empty;

    public string Titulo { get; set; } = string.Empty;

    public string OQueFazer { get; set; } = string.Empty;

    public string? BaseLegal { get; set; }

    public string? ReferenciaGuia { get; set; }

    public string Tipo { get; set; } = string.Empty;

    public string? IncisoDecreto { get; set; }

    public bool Travado { get; set; }

    public bool AceitaNaoSeAplica { get; set; }

    // obrigatorio ou opcional
    public string Situacao { get; set; } = string.Empty;

    public bool AjustadoParaOrgao { get; set; }

    public List<PeTrilhaSecao> Secoes { get; set; } = new();

    // Desde a segunda rodada da SBGP (2026-12-17): as seções de outro passo que este passo preenche em
    // parte (no modelo inicial, o 3.2 com as notas da priorização das necessidades do 2.6), com os
    // campos preenchidos aqui; vazia nos outros passos
    public List<PeTrilhaVista> Vistas { get; set; } = new();
}

/// <summary>
/// A vista de uma seção de outro passo (segunda rodada da SBGP): os registros são os da seção (o mesmo
/// registro), e este passo preenche só os campos listados (o PassoEdicao deles é este passo). As
/// definições dos campos vêm na seção, no passo dela.
/// </summary>
public class PeTrilhaVista
{
    public long SecaoId { get; set; }

    public string SecaoChave { get; set; } = string.Empty;

    public string SecaoTitulo { get; set; } = string.Empty;

    // O passo em que a seção é cadastrada (chave e número no passo a passo do órgão)
    public string PassoChave { get; set; } = string.Empty;

    public string PassoNumero { get; set; } = string.Empty;

    // As chaves dos campos preenchidos neste passo, na ordem da seção
    public List<string> Campos { get; set; } = new();
}

public class PeTrilhaSecao
{
    public long Id { get; set; }

    public string Chave { get; set; } = string.Empty;

    public string Titulo { get; set; } = string.Empty;

    public string? Ajuda { get; set; }

    public string Tipo { get; set; } = string.Empty;

    public string? PrefixoCodigo { get; set; }

    // obrigatorio ou opcional
    public string Situacao { get; set; } = string.Empty;

    public bool Travada { get; set; }

    // Desde a E7 (rodada B): monitoramento ou avaliacao quando os registros são de um ciclo
    // (as rotas de registros pedem ?cicloId=), ou nulo
    public string? PorCiclo { get; set; }

    // Desde a F1: a seção sai nas planilhas (a do passo, a completa e a consolidada); o front
    // conta por ela quantas seções o CSV do passo leva (uma: o CSV; mais de uma: o .zip)
    public bool NaPlanilha { get; set; }

    // Desde 2026-12-03: a seção aceita o "não se aplica" no PDTIC (opcional para o órgão e não travada)
    public bool AceitaNaoSeAplica => Situacao == "opcional" && !Travada;

    // Desde 2026-12-03, só com o pdticId: a seção está marcada "não se aplica" no PDTIC
    public bool NaoSeAplica { get; set; }

    public List<PeTrilhaCampo> Campos { get; set; } = new();
}

public class PeTrilhaCampo
{
    public long Id { get; set; }

    public string Chave { get; set; } = string.Empty;

    public string Rotulo { get; set; } = string.Empty;

    public string? Ajuda { get; set; }

    public string Tipo { get; set; } = string.Empty;

    public JsonElement Config { get; set; }

    public bool Obrigatorio { get; set; }

    public bool Principal { get; set; }

    // Só no servidor: travado (ou principal de seção travada) e campo de uma seção do PDTIC
    [JsonIgnore]
    public bool Travado { get; set; }

    [JsonIgnore]
    public bool DoPdtic { get; set; }

    public string? Largura { get; set; }

    // Desde 2026-12-03: o campo aceita o "não se aplica" no PDTIC (opcional para o órgão, não travado,
    // não é o principal da seção nem calculado)
    public bool AceitaNaoSeAplica => DoPdtic && !Obrigatorio && !Travado && !Principal && Tipo != "calculado";

    // Desde 2026-12-03, só com o pdticId: o campo está marcado "não se aplica" no PDTIC
    public bool NaoSeAplica { get; set; }

    // Desde a segunda rodada da SBGP (2026-12-17): a chave do passo em que o campo é preenchido, quando
    // não é o passo da seção (as notas da priorização, no 3.2); nulo = o passo da seção. O passo da
    // seção não cobra o campo, e a tela dele não o mostra
    public string? PassoEdicao { get; set; }

    // Só as opções ativas, na ordem
    public List<PeTrilhaOpcao> Opcoes { get; set; } = new();
}

public class PeTrilhaOpcao
{
    public string Valor { get; set; } = string.Empty;

    public string Rotulo { get; set; } = string.Empty;

    public string? Cor { get; set; }
}

// ── Escrita do modelo (administrador) ────────────────────────────────────────

/// <summary>
/// Corpo dos PUT de um item: só os campos editáveis. Campo ausente do JSON não muda
/// nada; campo presente com nulo (ou texto vazio) limpa o que é opcional e é recusado
/// no que é obrigatório (título, rótulo, nome). O controller lê o JSON e marca o que
/// veio em <see cref="Informados"/>; quem monta o objeto em C# (testes) deixa nulo, e
/// aí todos contam como informados.
/// </summary>
public abstract class PeCorpoParcial
{
    private static readonly JsonSerializerOptions Opcoes = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    [JsonIgnore]
    public HashSet<string>? Informados { get; set; }

    public bool Informou(string propriedade) => Informados == null || Informados.Contains(propriedade);

    public static T Ler<T>(JsonElement corpo) where T : PeCorpoParcial
    {
        if (corpo.ValueKind != JsonValueKind.Object)
            throw new ApiException(ErrorCode.PeDadosInvalidos, "Envie os dados como um objeto JSON.");
        PeCorpo.ConferirTexto(corpo);

        T? dto;
        try
        {
            dto = corpo.Deserialize<T>(Opcoes);
        }
        catch (JsonException)
        {
            throw new ApiException(ErrorCode.PeDadosInvalidos, "Algum dado veio num formato que não serve. Confira e tente de novo.");
        }
        if (dto == null)
            throw new ApiException(ErrorCode.PeDadosInvalidos, "Envie os dados como um objeto JSON.");

        var nomes = typeof(T).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        dto.Informados = corpo.EnumerateObject()
            .Select(p => nomes.TryGetValue(p.Name, out var nome) ? nome : null)
            .Where(n => n != null)
            .Select(n => n!)
            .ToHashSet();
        return dto;
    }
}

public class PeNivelCriarDTO
{
    public string? Nome { get; set; }

    public string? Descricao { get; set; }

    // Opcional: sem ele o servidor gera a partir do nome
    public string? Codigo { get; set; }

    // Opcional: copia a situação de cada passo, seção e campo deste nível
    public long? CopiarDe { get; set; }
}

public class PeNivelAtualizarDTO : PeCorpoParcial
{
    public string? Nome { get; set; }

    public string? Descricao { get; set; }

    // false desativa (o último nível ativo não pode ser desativado)
    public bool? Ativo { get; set; }
}

/// <summary>Nova ordem de um grupo de itens: todos os ids do grupo, na ordem desejada.</summary>
public class PeOrdemDTO
{
    public List<long>? Ids { get; set; }
}

public class PeEtapaAtualizarDTO : PeCorpoParcial
{
    public string? Titulo { get; set; }

    public string? Descricao { get; set; }

    public string? ReferenciaGuia { get; set; }

    // Posição da etapa (1 = primeira); as outras são renumeradas
    public int? Ordem { get; set; }
}

public class PePassoCriarDTO
{
    public long EtapaId { get; set; }

    public string? Titulo { get; set; }

    public string? OQueFazer { get; set; }

    public string? BaseLegal { get; set; }

    public string? ReferenciaGuia { get; set; }

    public bool? AceitaNaoSeAplica { get; set; }
}

public class PePassoAtualizarDTO : PeCorpoParcial
{
    public string? Titulo { get; set; }

    public string? OQueFazer { get; set; }

    public string? BaseLegal { get; set; }

    public string? ReferenciaGuia { get; set; }

    public bool? AceitaNaoSeAplica { get; set; }

    // Só passo criado pelo administrador muda de chave; o tipo não muda em nenhum
    public string? Chave { get; set; }

    public string? Tipo { get; set; }
}

/// <summary>
/// Situação em cada nível ({ "Niveis": { "3": "obrigatorio" } }; os níveis ausentes não
/// mudam) ou, nas seções e campos fora do PDTIC, a situação geral.
/// </summary>
public class PeSituacoesDTO
{
    public Dictionary<string, string?>? Niveis { get; set; }

    public string? SituacaoGeral { get; set; }
}

public class PeSecaoCriarDTO
{
    // Seção do PDTIC: o passo. Fora do PDTIC: nulo, com o Escopo (petic ou df)
    public long? PassoId { get; set; }

    public string? Escopo { get; set; }

    public string? Titulo { get; set; }

    public string? Ajuda { get; set; }

    public string? Tipo { get; set; }

    public string? PrefixoCodigo { get; set; }

    // Opcional: sem ela o servidor gera a partir do título
    public string? Chave { get; set; }
}

public class PeSecaoAtualizarDTO : PeCorpoParcial
{
    public string? Titulo { get; set; }

    public string? Ajuda { get; set; }

    public string? Tipo { get; set; }

    public string? PrefixoCodigo { get; set; }

    public bool? NoDocumento { get; set; }

    public bool? NaPlanilha { get; set; }

    public string? Chave { get; set; }
}

public class PeCampoCriarDTO
{
    public long SecaoId { get; set; }

    // Opcional: sem ela o servidor gera a partir do rótulo
    public string? Chave { get; set; }

    public string? Rotulo { get; set; }

    public string? Ajuda { get; set; }

    public string? Tipo { get; set; }

    public JsonElement? Config { get; set; }

    public string? Largura { get; set; }
}

public class PeCampoAtualizarDTO : PeCorpoParcial
{
    public string? Rotulo { get; set; }

    public string? Ajuda { get; set; }

    public string? Tipo { get; set; }

    public JsonElement? Config { get; set; }

    public string? Largura { get; set; }

    public bool? NoDocumento { get; set; }

    public bool? NaPlanilha { get; set; }

    public string? Chave { get; set; }
}

public class PeOpcaoCriarDTO
{
    // Opcional: sem ele o servidor gera a partir do rótulo
    public string? Valor { get; set; }

    public string? Rotulo { get; set; }

    public string? Cor { get; set; }
}

public class PeOpcaoAtualizarDTO : PeCorpoParcial
{
    public string? Rotulo { get; set; }

    public string? Cor { get; set; }

    public bool? Ativa { get; set; }
}

// ── Histórico do modelo ──────────────────────────────────────────────────────

/// <summary>
/// Filtros do histórico do modelo (GET modelo/historico). O parâmetro da action se chama
/// "consulta", nunca o nome de uma propriedade (armadilha do model binding).
/// </summary>
public class PeHistoricoConsulta
{
    // PeDominios.EntidadeHistorico; vazio = todas
    public string? Entidade { get; set; }

    public long? EntidadeId { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 20;
}

public class PeHistoricoResponse
{
    public long Id { get; set; }

    public string Entidade { get; set; } = string.Empty;

    public long EntidadeId { get; set; }

    public string Acao { get; set; } = string.Empty;

    // Objetos JSON; nulos na criação (Antes) e na remoção (Depois)
    public JsonElement? Antes { get; set; }

    public JsonElement? Depois { get; set; }

    public DateTime AlteradoEm { get; set; }

    public string AlteradoPor { get; set; } = string.Empty;
    // F1 (C19): o nome da pessoa (o do cadastro do usuário; sem nome, o e-mail)
    public string AlteradoPorNome { get; set; } = string.Empty;
}

// ── Órgãos: nível e ajustes ──────────────────────────────────────────────────

/// <summary>Filtros da lista de órgãos (parte da sigla ou do nome).</summary>
public class PeOrgaosConsulta
{
    public string? Filtro { get; set; }
}

public class PeOrgaoNivelResponse
{
    public long OrgaoId { get; set; }

    public string Sigla { get; set; } = string.Empty;

    public string Nome { get; set; } = string.Empty;

    // Nulo só quando não há nível ativo algum (modelo ainda não carregado)
    public long? NivelId { get; set; }

    public string? NivelNome { get; set; }

    // Sem nível escolhido: vale o primeiro nível ativo pela ordem
    public bool NivelPadrao { get; set; }

    // Falso quando o nível escolhido foi desativado depois
    public bool NivelAtivo { get; set; } = true;

    // Quantos ajustes o órgão tem por cima do nível
    public int Ajustes { get; set; }

    // F3: o nível que o PDTIC do órgão alcançou (o vigente ou o da elaboração); nulo sem PDTIC,
    // sem nível alcançado ou no PDTIC registrado fora do sistema
    public long? NivelAlcancadoId { get; set; }

    public string? NivelAlcancadoNome { get; set; }
}

/// <summary>PUT modelo/modo-niveis (F3): { Modo } com "livre" ou "definido".</summary>
public class PeModoNiveisDTO
{
    public string? Modo { get; set; }
}

/// <summary>Resposta do PUT modelo/modo-niveis (F3).</summary>
public class PeModoNiveisResponse
{
    public string ModoNiveis { get; set; } = string.Empty;
}

public class PeOrgaoNivelDTO
{
    // Desde a F1: nulo devolve o órgão ao nível padrão (com a justificativa)
    public long? NivelId { get; set; }

    // Obrigatória
    public string? Justificativa { get; set; }
}

public class PeOrgaoNivelHistoricoResponse
{
    public long? NivelAnteriorId { get; set; }

    public string? NivelAnterior { get; set; }

    // O nível anterior era o padrão (o órgão ainda não tinha nível escolhido)
    public bool NivelAnteriorPadrao { get; set; }

    public long? NivelNovoId { get; set; }

    public string? NivelNovo { get; set; }

    // F1 (A21): o órgão voltou ao nível padrão nesta troca (a escolha saiu)
    public bool NivelNovoPadrao { get; set; }

    public string? Justificativa { get; set; }

    public DateTime DefinidoEm { get; set; }

    public string DefinidoPor { get; set; } = string.Empty;
    // F1 (C19): o nome da pessoa (o do cadastro do usuário; sem nome, o e-mail)
    public string DefinidoPorNome { get; set; } = string.Empty;
}

/// <summary>Um ajuste do órgão, como o PUT recebe (Situacao nula remove o ajuste).</summary>
public class PeOrgaoAjusteDTO
{
    public string? AlvoTipo { get; set; }

    public long AlvoId { get; set; }

    public string? Situacao { get; set; }

    public string? Justificativa { get; set; }
}

public class PeOrgaoAjusteResponse
{
    public string AlvoTipo { get; set; } = string.Empty;

    public long AlvoId { get; set; }

    public string Situacao { get; set; } = string.Empty;

    public string? Justificativa { get; set; }

    // Título do passo ou da seção, rótulo do campo
    public string? AlvoTitulo { get; set; }

    // O item foi apagado depois do ajuste (o ajuste fica guardado, sem efeito)
    public bool AlvoExcluido { get; set; }

    public DateTime AlteradoEm { get; set; }

    public string AlteradoPor { get; set; } = string.Empty;
    // F1 (C19): o nome da pessoa (o do cadastro do usuário; sem nome, o e-mail)
    public string AlteradoPorNome { get; set; } = string.Empty;
}
