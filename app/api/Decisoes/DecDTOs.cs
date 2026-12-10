namespace api.Decisoes;

// Contrato servidor x telas: decisoes-tic/CONTRATO.md (PascalCase, datas puras em DateOnly).

/// <summary>Item do vocabulário controlado.</summary>
public class DecVocabularioItem
{
    public long Id { get; set; }
    public string Nome { get; set; } = string.Empty;
    public string? Descricao { get; set; }
    public int Ordem { get; set; }
    public bool Ativo { get; set; }
    public bool EmUso { get; set; }
    // Só desfechos
    public string? Categoria { get; set; }
    public bool? ContaComoSuspensao { get; set; }
}

/// <summary>As cinco listas, com ativos e inativos, por ordem.</summary>
public class DecVocabularioResponse
{
    public List<DecVocabularioItem> Tecnologias { get; set; } = new();
    public List<DecVocabularioItem> Temas { get; set; } = new();
    public List<DecVocabularioItem> Tipos { get; set; } = new();
    public List<DecVocabularioItem> Desfechos { get; set; } = new();
    public List<DecVocabularioItem> Emissores { get; set; } = new();
}

public class DecVocabularioForm
{
    public string? Nome { get; set; }
    public string? Descricao { get; set; }
    public int? Ordem { get; set; }
    public bool? Ativo { get; set; }
    public string? Categoria { get; set; }
    public bool? ContaComoSuspensao { get; set; }
}

public class DecSituacaoModulo
{
    public bool IaConfigurada { get; set; }
    public string? Modelo { get; set; }
    // Data do documento publicado mais recente (dia de Brasília)
    public DateOnly? PaginaPublicaAtualizadaEm { get; set; }
    // Limite diário de envio de quem consulta (dia de Brasília)
    public int LimiteDiario { get; set; }
    public int EnviosHoje { get; set; }
    public int EnviosRestantesHoje { get; set; }
}

/// <summary>Resultado do envio de um arquivo.</summary>
public class DecEnvioResultado
{
    public const string Aceito = "aceito";
    public const string Duplicado = "duplicado";
    public const string Recusado = "recusado";

    public string NomeArquivo { get; set; } = string.Empty;
    public string Resultado { get; set; } = Recusado;
    public string? Mensagem { get; set; }
    public long? DocumentoId { get; set; }
    public long? DocumentoExistenteId { get; set; }
}

public class DecDocumentoResumo
{
    public long Id { get; set; }
    public string NomeArquivo { get; set; } = string.Empty;
    public string Situacao { get; set; } = string.Empty;
    public string? Mensagem { get; set; }
    public long? ProcessoId { get; set; }
    public string? ProcessoNumero { get; set; }
    public string? OrgaoSigla { get; set; }
    public string? Tipo { get; set; }
    public string? Numero { get; set; }
    public DateOnly? Data { get; set; }
    public string EnviadoPor { get; set; } = string.Empty;
    public DateTime EnviadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
}

public class DecPaginaDocumentos
{
    public List<DecDocumentoResumo> Itens { get; set; } = new();
    public int Total { get; set; }
    public Dictionary<string, int> Contagens { get; set; } = new();
}

/// <summary>O que a IA devolveu, já validado no servidor (também guardado no documento).</summary>
public class DecSugestaoIa
{
    public string? Processo { get; set; }
    public string? Emissor { get; set; }
    public string? OrgaoSigla { get; set; }
    public string? OrgaoNome { get; set; }
    public string? Licitacao { get; set; }
    public string? Modalidade { get; set; }
    public string? Objeto { get; set; }
    public decimal? ValorEstimado { get; set; }
    public string? Relator { get; set; }
    public string? SituacaoSugerida { get; set; }
    public long? EmissorId { get; set; }
    public List<long> TecnologiaIds { get; set; } = new();
    public List<long> TemaIds { get; set; } = new();
    public long? TipoId { get; set; }
    public string? Numero { get; set; }
    public DateOnly? Data { get; set; }
    public string? Sessao { get; set; }
    public string? Unidade { get; set; }
    public List<long> DesfechoIds { get; set; } = new();
    public string? Resumo { get; set; }
    public List<string> Pontos { get; set; } = new();
    public DecDetalhe? Detalhe { get; set; }
    public List<string> IndiciosSigilo { get; set; } = new();
}

public class DecDocumentoResponse : DecDocumentoResumo
{
    /// <summary>Veio da importação do índice antigo: publicar não exige tipo nem data.</summary>
    public bool Importado { get; set; }
    public long TamanhoBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public long? TipoId { get; set; }
    public string? Sessao { get; set; }
    public string? Unidade { get; set; }
    public List<long> DesfechoIds { get; set; } = new();
    public string? Resumo { get; set; }
    public List<string> Pontos { get; set; } = new();
    public DecDetalhe? Detalhe { get; set; }
    public DecSugestaoIa? Sugestao { get; set; }
    public List<string> TermosForaDoVocabulario { get; set; } = new();
    public bool LeituraParcial { get; set; }
    public string? ModeloIa { get; set; }
    public DateTime? LidoEm { get; set; }
    public string? TrechoSigilo { get; set; }
    public string? SigiloLiberadoPor { get; set; }
    public DateTime? SigiloLiberadoEm { get; set; }
    public long? ProcessoSugeridoId { get; set; }
    public string? PublicadoPor { get; set; }
    public DateTime? PublicadoEm { get; set; }
}

/// <summary>Ajustes no processo ligado, feitos na conferência (nulo = não mexe).</summary>
public class DecAjusteProcesso
{
    public string? Situacao { get; set; }
    public List<long>? TecnologiaIds { get; set; }
    public List<long>? TemaIds { get; set; }
}

public class DecDocumentoForm
{
    public long? ProcessoId { get; set; }
    public DecProcessoForm? NovoProcesso { get; set; }
    public long? TipoId { get; set; }
    public string? Numero { get; set; }
    public DateOnly? Data { get; set; }
    public string? Sessao { get; set; }
    public string? Unidade { get; set; }
    public List<long>? DesfechoIds { get; set; }
    public string? Resumo { get; set; }
    public List<string>? Pontos { get; set; }
    /// <summary>Resumo detalhado da página pública (nulo = não mexe; tudo vazio = tira).</summary>
    public DecDetalhe? Detalhe { get; set; }
    public DecAjusteProcesso? Processo { get; set; }
    public bool ConferiIndiciosSigilo { get; set; }
}

public class DecProcessoForm
{
    public string? Numero { get; set; }
    public long? EmissorId { get; set; }
    public string? OrgaoSigla { get; set; }
    public string? OrgaoNome { get; set; }
    public string? Licitacao { get; set; }
    public string? Modalidade { get; set; }
    public string? Objeto { get; set; }
    public decimal? ValorEstimado { get; set; }
    public string? Relator { get; set; }
    public string? Situacao { get; set; }
    public List<long>? TecnologiaIds { get; set; }
    public List<long>? TemaIds { get; set; }
}

public class DecProcessoResponse
{
    public long Id { get; set; }
    public string Numero { get; set; } = string.Empty;
    public long EmissorId { get; set; }
    public string Emissor { get; set; } = string.Empty;
    public string OrgaoSigla { get; set; } = string.Empty;
    public string? OrgaoNome { get; set; }
    public string? Licitacao { get; set; }
    public string? Modalidade { get; set; }
    public string Objeto { get; set; } = string.Empty;
    public decimal? ValorEstimado { get; set; }
    public string? Relator { get; set; }
    public string? Situacao { get; set; }
    public List<long> TecnologiaIds { get; set; } = new();
    public List<long> TemaIds { get; set; } = new();
    public List<string> Tecnologias { get; set; } = new();
    public List<string> Temas { get; set; } = new();
    public int TotalDocumentos { get; set; }
    public int DocumentosPublicados { get; set; }
    public DateOnly? UltimaData { get; set; }
    public DateTime CriadoEm { get; set; }
    public DateTime AlteradoEm { get; set; }
}

public class DecProcessoDetalhe
{
    public DecProcessoResponse Processo { get; set; } = new();
    public List<DecDocumentoResumo> Documentos { get; set; } = new();
}

// ── Página pública ──

public class DecTermoPublico
{
    public string Nome { get; set; } = string.Empty;
    public string? Descricao { get; set; }
}

public class DecDesfechoPublico
{
    public string Nome { get; set; } = string.Empty;
    public string Categoria { get; set; } = string.Empty;
    public bool ContaComoSuspensao { get; set; }
    /// <summary>Falso no desfecho desativado que algum documento publicado ainda usa (vem no fim da lista).</summary>
    public bool Ativo { get; set; }
}

public class DecVocabularioPublico
{
    public List<DecTermoPublico> Tecnologias { get; set; } = new();
    public List<DecTermoPublico> Temas { get; set; } = new();
    public List<string> Tipos { get; set; } = new();
    public List<string> Emissores { get; set; } = new();
    public List<DecDesfechoPublico> Desfechos { get; set; } = new();
}

/// <summary>
/// Uma decisão na página pública (só os documentos de decisão: decisão, despacho singular,
/// parecer, resolução). Sem número do processo, sem valor estimado e sem o PDF (pedido de
/// 2026-12-07, a partir do material do cliente); número de processo e valor em reais escritos
/// nos textos saem trocados (DecTextoPublico).
/// </summary>
public class DecDecisaoPublica
{
    public long Id { get; set; }
    public string Orgao { get; set; } = string.Empty;
    public string? OrgaoNome { get; set; }
    public string Emissor { get; set; } = string.Empty;
    public string Objeto { get; set; } = string.Empty;
    public string? Tipo { get; set; }
    /// <summary>O número da decisão ("Decisão nº 3398/2026").</summary>
    public string? Decisao { get; set; }
    public DateOnly? Data { get; set; }
    public string? Resumo { get; set; }
    public List<string> Tecnologias { get; set; } = new();
    public List<string> Temas { get; set; } = new();
    public DecDetalhe? Detalhe { get; set; }
}

public class DecAcervoPublico
{
    public DateOnly? Atualizado { get; set; }
    public DecVocabularioPublico Vocabulario { get; set; } = new();
    /// <summary>Da mais recente para a mais antiga (sem data no fim).</summary>
    public List<DecDecisaoPublica> Decisoes { get; set; } = new();
}

/// <summary>Recomendações e lições das decisões publicadas, sem as repetidas (dicionário feito pela IA).</summary>
public class DecRecomendacoesPublicas
{
    public List<DecRecomendacaoPublica> Itens { get; set; } = new();
    /// <summary>Textos publicados que a IA ainda não tratou.</summary>
    public int Pendentes { get; set; }
}

public class DecRecomendacaoPublica
{
    public string Texto { get; set; } = string.Empty;
    public string? Tema { get; set; }
    /// <summary>Ids das decisões de onde ela vem (a página filtra por eles).</summary>
    public List<long> Decisoes { get; set; } = new();
}

/// <summary>Resumo detalhado de uma decisão: as seis seções da página pública.</summary>
public class DecDetalhe
{
    public string? Contexto { get; set; }
    /// <summary>O que a unidade técnica apontou (nulo quando não há).</summary>
    public string? AnaliseTecnica { get; set; }
    public string? RelatorioVoto { get; set; }
    public string? DecisaoFinal { get; set; }
    public List<string> Determinacoes { get; set; } = new();
    public List<string> Licoes { get; set; } = new();
}

// ── Importação do índice antigo ──

public class DecImportacaoAcervoResultado
{
    public int ProcessosCriados { get; set; }
    public int ProcessosExistentes { get; set; }
    public int DocumentosCriados { get; set; }
    public int DocumentosExistentes { get; set; }
    /// <summary>Documentos existentes que receberam o resumo, o detalhe e a data do arquivo (com AtualizarExistentes).</summary>
    public int DocumentosAtualizados { get; set; }
    public List<string> Avisos { get; set; } = new();
    public List<string> ArquivosEsperados { get; set; } = new();
}

public class DecImportacaoPdfResultado
{
    public const string Publicado = "publicado";
    public const string JaTinha = "ja_tinha";
    public const string NaoEsperado = "nao_esperado";

    public string NomeArquivo { get; set; } = string.Empty;
    public string Resultado { get; set; } = NaoEsperado;
    public string? Mensagem { get; set; }
}

/// <summary>Corpo do erro (400, 404, 409, 503): o número do ErrorCode e a mensagem.</summary>
public class DecErro
{
    public int Code { get; set; }
    public string Message { get; set; } = string.Empty;
}

/// <summary>Campos do envio multipart (os arquivos vêm em "arquivos").</summary>
public class DecEnvioForm
{
    public bool ConfirmaSemChancelaSigilo { get; set; }
    public bool ConfirmaNaoSessaoReservada { get; set; }
    public bool ConfirmaSemValorSigiloso { get; set; }
}

/// <summary>Filtros da lista de documentos (o parâmetro da action se chama "consulta").</summary>
public class DecDocumentosConsulta
{
    public List<string>? Situacao { get; set; }
    public string? Busca { get; set; }
    public int Pagina { get; set; } = 1;
    public int Tamanho { get; set; } = 20;
}
