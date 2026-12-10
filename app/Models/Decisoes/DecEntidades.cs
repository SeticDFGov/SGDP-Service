namespace Models.Decisoes;

/// <summary>
/// Item do vocabulário controlado (tabela dec_vocabulario): tecnologias, temas, tipos de
/// documento, desfechos e emissores. Referência por id: renomear vale em todo lugar. Item em
/// uso não se apaga, desativa.
/// </summary>
public class DecVocabulario
{
    public long Id { get; set; }

    // DecDominios.Lista
    public string Lista { get; set; } = string.Empty;

    public string Nome { get; set; } = string.Empty;

    // Nome sem acento, sem caixa e com os espaços comprimidos: chave única na lista
    public string NomeNormalizado { get; set; } = string.Empty;

    // Só tecnologias e temas
    public string? Descricao { get; set; }

    public int Ordem { get; set; }

    public bool Ativo { get; set; }

    // Só desfechos (DecDominios.Categoria)
    public string? Categoria { get; set; }

    // Só desfechos: conta no número "com suspensão de certame" da página pública
    public bool? ContaComoSuspensao { get; set; }
}

/// <summary>
/// Processo (tabela dec_processo): agrupa os documentos, como no índice antigo. Sem ligação
/// com a Supervisão Contínua nem com o cadastro de órgãos do PGIA (decisão do usuário).
/// </summary>
public class DecProcesso
{
    public long Id { get; set; }

    public string Numero { get; set; } = string.Empty;

    // Número sem espaços e em minúsculas: chave única
    public string NumeroNormalizado { get; set; } = string.Empty;

    public long EmissorId { get; set; }
    public DecVocabulario? Emissor { get; set; }

    public string OrgaoSigla { get; set; } = string.Empty;
    public string? OrgaoNome { get; set; }
    public string? Licitacao { get; set; }
    public string? Modalidade { get; set; }
    public string Objeto { get; set; } = string.Empty;

    // Nulo quando sigiloso ou ausente
    public decimal? ValorEstimado { get; set; }

    public string? Relator { get; set; }

    // Estado atual em 1 a 2 frases
    public string? Situacao { get; set; }

    public DateTime CriadoEm { get; set; }
    public string CriadoPor { get; set; } = string.Empty;
    public DateTime AlteradoEm { get; set; }
    public string AlteradoPor { get; set; } = string.Empty;

    // Tecnologias e temas, na ordem escolhida
    public List<DecProcessoTermo> Termos { get; set; } = new();
}

/// <summary>Tecnologia ou tema de um processo (dec_processo_termo), com a ordem.</summary>
public class DecProcessoTermo
{
    public long ProcessoId { get; set; }
    public long TermoId { get; set; }
    public DecVocabulario? Termo { get; set; }
    public int Ordem { get; set; }
}

/// <summary>
/// Documento (tabela dec_documento): o PDF enviado e o que a pessoa conferiu. O binário fica
/// em <see cref="DecDocumentoArquivo"/> e o texto extraído em <see cref="DecDocumentoTexto"/>,
/// tabelas separadas e sem navegação daqui (nenhuma listagem arrasta o blob ou o texto).
/// </summary>
public class DecDocumento
{
    public long Id { get; set; }

    public long? ProcessoId { get; set; }
    public DecProcesso? Processo { get; set; }

    // Nome original do arquivo (só para exibição e para o Content-Disposition)
    public string NomeArquivo { get; set; } = string.Empty;

    // Nulos enquanto aguardando_pdf (importação)
    public long? TamanhoBytes { get; set; }
    public string? Sha256 { get; set; }

    // DecDominios.Situacao
    public string Situacao { get; set; } = DecDominios.Situacao.Recebido;

    // Explicação da situação (falha, sem texto, IA desligada)
    public string? Mensagem { get; set; }

    // ── Formulário (o que a pessoa salvou) ──
    public long? TipoId { get; set; }
    public DecVocabulario? Tipo { get; set; }
    public string? Numero { get; set; }
    public DateOnly? Data { get; set; }
    public string? Sessao { get; set; }
    public string? Unidade { get; set; }
    public string? Resumo { get; set; }
    // jsonb: string[]
    public string Pontos { get; set; } = "[]";
    public List<DecDocumentoDesfecho> Desfechos { get; set; } = new();
    // jsonb: DecDetalhe (o resumo detalhado da página pública; nulo sem ele)
    public string? Detalhe { get; set; }

    // ── Leitura pela IA ──
    // jsonb: SugestaoIa validada (nulo sem leitura)
    public string? Sugestao { get; set; }
    // jsonb: string[]
    public string TermosForaDoVocabulario { get; set; } = "[]";
    // Resposta bruta do modelo (auditoria)
    public string? RespostaIa { get; set; }
    public string? ModeloIa { get; set; }
    public DateTime? LidoEm { get; set; }
    public bool LeituraParcial { get; set; }

    // Número de processo achado no texto (formatos do TCDF e da PGDF)
    public string? NumeroProcessoTexto { get; set; }

    // ── Barreira de sigilo ──
    public string? TrechoSigilo { get; set; }
    public string? SigiloLiberadoPor { get; set; }
    public DateTime? SigiloLiberadoEm { get; set; }
    // Indícios apontados pela IA conferidos por quem publicou
    public bool IndiciosConferidos { get; set; }

    // ── Fila ──
    public int Tentativas { get; set; }
    public DateTime? ProximaTentativaEm { get; set; }
    public DateTime? BloqueadoAte { get; set; }
    // Marca de quem pegou o documento (token de concorrência da gravação do resultado)
    public Guid? BloqueioId { get; set; }

    // Veio da importação do índice antigo (publicar não exige tipo nem data)
    public bool Importado { get; set; }

    // ── Auditoria ──
    public string EnviadoPor { get; set; } = string.Empty;
    public DateTime EnviadoEm { get; set; }
    public DateTime AtualizadoEm { get; set; }
    public string? PublicadoPor { get; set; }
    // A última publicação (fica depois de despublicar, como registro)
    public DateTime? PublicadoEm { get; set; }
}

/// <summary>Desfecho de um documento (dec_documento_desfecho), com a ordem.</summary>
public class DecDocumentoDesfecho
{
    public long DocumentoId { get; set; }
    public long TermoId { get; set; }
    public DecVocabulario? Termo { get; set; }
    public int Ordem { get; set; }
}

/// <summary>Binário do PDF (dec_documento_arquivo, bytea, 1:1 com o documento).</summary>
public class DecDocumentoArquivo
{
    public long DocumentoId { get; set; }
    public byte[] Conteudo { get; set; } = Array.Empty<byte>();
}

/// <summary>Texto extraído do PDF (dec_documento_texto, 1:1 com o documento). Nunca vai ao log.</summary>
public class DecDocumentoTexto
{
    public long DocumentoId { get; set; }
    public string Texto { get; set; } = string.Empty;
    public DateTime ExtraidoEm { get; set; }
}

/// <summary>Recomendação do dicionário (dec_recomendacao): a redação única de textos com o mesmo sentido.</summary>
public class DecRecomendacao
{
    public long Id { get; set; }
    public string Texto { get; set; } = string.Empty;
    public long? TemaId { get; set; }
    public DecVocabulario? Tema { get; set; }
    public DateTime CriadoEm { get; set; }
}

/// <summary>
/// Determinação ou lição já tratada pela IA (dec_recomendacao_origem), pelo SHA-256 do texto
/// normalizado. Uma linha por recomendação a que ela leva; sem recomendação, é só providência
/// do processo e fica fora da lista.
/// </summary>
public class DecRecomendacaoOrigem
{
    public string Hash { get; set; } = string.Empty;
    public int Parte { get; set; }
    public long? RecomendacaoId { get; set; }
    public DecRecomendacao? Recomendacao { get; set; }
    public DateTime CriadoEm { get; set; }
}

/// <summary>
/// Envios aceitos de uma pessoa num dia de Brasília (dec_envio_diario), para o limite diário.
/// Contador à parte de propósito: excluir o documento não devolve a vaga, e a importação do
/// índice antigo não passa por aqui. A linha é travada (FOR UPDATE) durante o envio, o que
/// serializa envios simultâneos da mesma pessoa.
/// </summary>
public class DecEnvioDiario
{
    // E-mail em minúsculas
    public string Usuario { get; set; } = string.Empty;
    public DateOnly Dia { get; set; }
    public int Quantidade { get; set; }
}
