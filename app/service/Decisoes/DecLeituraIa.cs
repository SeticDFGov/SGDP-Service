using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using api.Decisoes;
using Models.Decisoes;

namespace service.Decisoes;

/// <summary>A resposta da IA não pôde ser usada (conta como tentativa).</summary>
public sealed class DecRespostaIaInvalidaException : Exception
{
    public DecRespostaIaInvalidaException(string mensagem) : base(mensagem) { }
}

/// <summary>Processo já cadastrado cujo número bate com o achado no texto (vai no pedido à IA).</summary>
public sealed record DecProcessoConhecido(string Numero, string? Situacao, IReadOnlyList<string> Tecnologias, IReadOnlyList<string> Temas);

/// <summary>
/// Pedido à IA e validação da resposta: o prompt em pt-BR com o vocabulário ativo e as regras
/// de redação do índice antigo, o corte do texto acima do limite (começo e fim) e a leitura do
/// JSON devolvido (termos fora do vocabulário à parte, datas inválidas viram nulo, tamanhos
/// aparados). Funções puras, testáveis.
/// </summary>
public static class DecLeituraIa
{
    public const int MaxPontos = 6;
    public const int MaxIndicios = 10;

    /// <summary>
    /// Texto que vai à IA. Acima do limite, vai o começo (ementa, partes) e o fim (parte
    /// decisória), 60% e 40% do limite, com a marca do corte no meio.
    /// </summary>
    public static (string Texto, bool Parcial) Recortar(string texto, int limite)
    {
        if (limite < 1000) limite = 1000;
        if (texto.Length <= limite) return (texto, false);
        const string marca = "\n\n[... trecho do meio do documento omitido por tamanho ...]\n\n";
        var util = limite - marca.Length;
        var comeco = (int)(util * 0.6);
        var fim = util - comeco;
        return (texto[..comeco] + marca + texto[^fim..], true);
    }

    // ── Prompt ──

    public static string PromptSistema(IReadOnlyList<DecVocabulario> ativos)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Você lê documentos do Tribunal de Contas do Distrito Federal (TCDF) e de outros órgãos e fontes (como a PGDF e o Ministério da Gestão e da Inovação em Serviços Públicos, MGI), como decisões, pareceres, portarias e normas, sobre contratações de tecnologia da informação e comunicação (TIC) e prepara o registro de um índice público mantido pela SGDI do Governo do Distrito Federal.");
        sb.AppendLine();
        sb.AppendLine("Regras de redação:");
        sb.AppendLine("- Escreva em português do Brasil, em linguagem simples e direta.");
        sb.AppendLine("- Seja fiel ao texto. Não invente nada: o que o documento não diz fica nulo (null) ou com a lista vazia.");
        sb.AppendLine("- resumo: de 2 a 4 frases, com o que o documento analisa ou decide.");
        sb.AppendLine("- pontos: até 6 itens concretos (achados, determinações, exigências), cada um com uma frase.");
        sb.AppendLine("- detalhe: para todo tipo de documento, menos relatório/voto, informação técnica e ofício (nestes, null). contexto, analise_tecnica (null se não houver), relatorio_voto e decisao_final: um parágrafo curto cada; determinacoes: até 8 itens de uma frase, com o que o documento manda ou recomenda; licoes: de 2 a 4 orientações práticas para quem planeja contratações de TIC, tiradas do documento. Sem valores em reais e sem número de processo.");
        sb.AppendLine("- situacao_sugerida: o estado atual do processo em 1 ou 2 frases, a partir deste documento.");
        sb.AppendLine("- Não use travessão; use vírgula, ponto ou dois pontos.");
        sb.AppendLine("- valor_estimado: número em reais (ex.: 1234567.89), ou null se o valor for sigiloso ou não aparecer.");
        sb.AppendLine("- data: a data do documento no formato AAAA-MM-DD, ou null.");
        sb.AppendLine("- processo: o número do processo no formato em que aparece (TCDF: 00600-00006975/2026-11-e; PGDF: 00060-00454657/2023-74).");
        sb.AppendLine("- areas (tecnologias), eixos (temas), tipo, desfechos e emissor: use SOMENTE os nomes das listas abaixo, escritos exatamente como estão. Se nada servir, deixe a lista vazia.");
        sb.AppendLine("- indicios_sigilo: se o documento parecer sigiloso (chancela de sigilo, sessão reservada, anexo sujeito a sigilo, valor estimado sigiloso, acesso restrito), copie o trecho curto que indica isso; senão, lista vazia.");
        sb.AppendLine();
        AnexarLista(sb, "Tecnologias (campo areas)", ativos, DecDominios.Lista.Tecnologias, true);
        AnexarLista(sb, "Temas (campo eixos)", ativos, DecDominios.Lista.Temas, true);
        AnexarLista(sb, "Tipos de documento (campo tipo)", ativos, DecDominios.Lista.Tipos, false);
        AnexarLista(sb, "Desfechos (campo desfechos)", ativos, DecDominios.Lista.Desfechos, false);
        AnexarLista(sb, "Emissores (campo emissor)", ativos, DecDominios.Lista.Emissores, false);
        sb.AppendLine("Responda somente com um objeto JSON válido, sem texto antes ou depois, exatamente neste formato json (os valores são só exemplo):");
        sb.AppendLine(ExemploJson);
        return sb.ToString();
    }

    public const string ExemploJson = """
{
  "processo": "00600-00006975/2026-11-e",
  "emissor": "TCDF",
  "orgao_sigla": "DETRAN/DF",
  "orgao_nome": "Departamento de Trânsito do Distrito Federal",
  "licitacao": "Pregão Eletrônico nº 90015/2026",
  "modalidade": "Pregão eletrônico",
  "objeto": "Uma frase com o objeto da contratação.",
  "valor_estimado": 1234567.89,
  "relator": "Conselheiro Fulano de Tal",
  "areas": ["Trânsito e Monitoramento"],
  "eixos": ["Planejamento e ETP"],
  "situacao_sugerida": "Suspenso até ulterior deliberação.",
  "tipo": "Decisão",
  "numero": "Decisão nº 3060/2026",
  "data": "2026-09-16",
  "sessao": "Sessão Ordinária nº 5480",
  "unidade": "Plenário",
  "desfechos": ["Manutenção da suspensão", "Determinação"],
  "resumo": "De 2 a 4 frases fiéis ao texto.",
  "pontos": ["Até 6 itens concretos."],
  "detalhe": {
    "contexto": "Um parágrafo.",
    "analise_tecnica": null,
    "relatorio_voto": "Um parágrafo.",
    "decisao_final": "Um parágrafo.",
    "determinacoes": ["Até 8 itens."],
    "licoes": ["De 2 a 4 itens."]
  },
  "indicios_sigilo": []
}
""";

    private static void AnexarLista(StringBuilder sb, string titulo, IReadOnlyList<DecVocabulario> ativos, string lista, bool comDescricao)
    {
        sb.AppendLine(titulo + ":");
        foreach (var item in ativos.Where(v => v.Lista == lista).OrderBy(v => v.Ordem).ThenBy(v => v.Id))
            sb.AppendLine(comDescricao && !string.IsNullOrWhiteSpace(item.Descricao)
                ? $"- {item.Nome}: {item.Descricao}"
                : $"- {item.Nome}");
        sb.AppendLine();
    }

    public static string PromptUsuario(string nomeArquivo, string texto, bool parcial, DecProcessoConhecido? processo)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Arquivo: {nomeArquivo}");
        if (parcial)
            sb.AppendLine("Atenção: o documento é longo e vai em parte (o começo e o fim). Não suponha o que está no trecho omitido.");
        if (processo != null)
        {
            sb.AppendLine($"Este documento parece ser do processo {processo.Numero}, já cadastrado no índice.");
            sb.AppendLine($"Situação atual registrada: {processo.Situacao ?? "(sem situação)"}");
            sb.AppendLine($"Tecnologias atuais: {(processo.Tecnologias.Count == 0 ? "(nenhuma)" : string.Join("; ", processo.Tecnologias))}");
            sb.AppendLine($"Temas atuais: {(processo.Temas.Count == 0 ? "(nenhum)" : string.Join("; ", processo.Temas))}");
            sb.AppendLine("Em situacao_sugerida, escreva a situação atualizada depois deste documento; em areas e eixos, as que valem para o processo com este documento.");
        }
        sb.AppendLine();
        sb.AppendLine("Texto do documento:");
        sb.AppendLine("<<<");
        sb.AppendLine(texto);
        sb.AppendLine(">>>");
        sb.AppendLine();
        sb.AppendLine("Devolva o objeto json no formato pedido.");
        return sb.ToString();
    }

    // ── Validação da resposta ──

    /// <summary>
    /// Lê o JSON devolvido pelo modelo (tolera cercas de código e texto em volta do objeto) e
    /// valida contra o vocabulário ativo. Lança <see cref="DecRespostaIaInvalidaException"/>
    /// quando não há objeto JSON utilizável (inclusive o conteúdo em branco que a DeepSeek
    /// devolve quando o modelo não produziu JSON válido).
    /// </summary>
    public static (DecSugestaoIa Sugestao, List<string> ForaDoVocabulario) Validar(string? conteudo, IReadOnlyList<DecVocabulario> ativos)
    {
        var json = ExtrairObjetoJson(conteudo);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            throw new DecRespostaIaInvalidaException("A IA devolveu um JSON inválido.");
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new DecRespostaIaInvalidaException("A IA não devolveu um objeto JSON.");

            var raiz = doc.RootElement;
            var fora = new List<string>();
            var s = new DecSugestaoIa
            {
                Processo = DecTexto.Aparar(Texto(raiz, "processo"), 40),
                OrgaoSigla = DecTexto.Aparar(Texto(raiz, "orgao_sigla"), 40),
                OrgaoNome = DecTexto.Aparar(Texto(raiz, "orgao_nome"), 200),
                Licitacao = DecTexto.Aparar(Texto(raiz, "licitacao"), 200),
                Modalidade = DecTexto.Aparar(Texto(raiz, "modalidade"), 200),
                Objeto = DecTexto.Aparar(Texto(raiz, "objeto"), 1000),
                ValorEstimado = Valor(raiz, "valor_estimado"),
                Relator = DecTexto.Aparar(Texto(raiz, "relator"), 200),
                SituacaoSugerida = DecTexto.Aparar(Texto(raiz, "situacao_sugerida"), 1000),
                Numero = DecTexto.Aparar(Texto(raiz, "numero"), 120),
                Data = Data(Texto(raiz, "data")),
                Sessao = DecTexto.Aparar(Texto(raiz, "sessao"), 120),
                Unidade = DecTexto.Aparar(Texto(raiz, "unidade"), 200),
                Resumo = DecTexto.Aparar(Texto(raiz, "resumo"), 2000),
                Pontos = Lista(raiz, "pontos").Select(p => DecTexto.Aparar(p, 500)!).Take(MaxPontos).ToList(),
                IndiciosSigilo = Lista(raiz, "indicios_sigilo").Select(p => DecTexto.Aparar(p, 500)!).Take(MaxIndicios).ToList(),
            };

            if (Propriedade(raiz, "detalhe") is { ValueKind: JsonValueKind.Object } x)
            {
                string? Parte(string nome) => DecTexto.Aparar(Texto(x, nome), DecDetalheRegras.TamanhoTexto);
                List<string> Itens(string nome, int maximo) =>
                    Lista(x, nome).Select(i => DecTexto.Aparar(i, DecDetalheRegras.TamanhoItem)!).Take(maximo).ToList();
                s.Detalhe = DecDetalheRegras.Normalizar(new DecDetalhe
                {
                    Contexto = Parte("contexto"),
                    AnaliseTecnica = Parte("analise_tecnica"),
                    RelatorioVoto = Parte("relatorio_voto"),
                    DecisaoFinal = Parte("decisao_final"),
                    Determinacoes = Itens("determinacoes", DecDetalheRegras.MaxDeterminacoes),
                    Licoes = Itens("licoes", DecDetalheRegras.MaxLicoes)
                });
            }

            var emissor = DecTexto.Aparar(Texto(raiz, "emissor"), 120);
            s.Emissor = emissor;
            if (emissor != null)
            {
                s.EmissorId = Casar(ativos, DecDominios.Lista.Emissores, emissor);
                if (s.EmissorId == null) fora.Add($"Emissor: {emissor}");
            }

            var tipo = DecTexto.Aparar(Texto(raiz, "tipo"), 120);
            if (tipo != null)
            {
                s.TipoId = Casar(ativos, DecDominios.Lista.Tipos, tipo);
                if (s.TipoId == null) fora.Add($"Tipo: {tipo}");
            }

            s.TecnologiaIds = CasarLista(ativos, DecDominios.Lista.Tecnologias, Lista(raiz, "areas"), "Tecnologia", fora);
            s.TemaIds = CasarLista(ativos, DecDominios.Lista.Temas, Lista(raiz, "eixos"), "Tema", fora);
            s.DesfechoIds = CasarLista(ativos, DecDominios.Lista.Desfechos, Lista(raiz, "desfechos"), "Desfecho", fora);

            return (s, fora.Distinct().ToList());
        }
    }

    /// <summary>O objeto JSON da resposta: sem cercas de código e sem texto em volta.</summary>
    public static string ExtrairObjetoJson(string? conteudo)
    {
        if (string.IsNullOrWhiteSpace(conteudo))
            throw new DecRespostaIaInvalidaException("A IA devolveu uma resposta em branco.");

        var texto = conteudo.Trim();
        var cerca = Regex.Match(texto, @"```(?:json|JSON)?\s*(.*?)```", RegexOptions.Singleline);
        if (cerca.Success) texto = cerca.Groups[1].Value.Trim();

        var inicio = texto.IndexOf('{');
        var fim = texto.LastIndexOf('}');
        if (inicio < 0 || fim <= inicio)
            throw new DecRespostaIaInvalidaException("A IA não devolveu um objeto JSON.");
        return texto[inicio..(fim + 1)];
    }

    private static JsonElement? Propriedade(JsonElement raiz, string nome)
    {
        foreach (var p in raiz.EnumerateObject())
        {
            if (string.Equals(p.Name, nome, StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.Name.Replace("_", ""), nome.Replace("_", ""), StringComparison.OrdinalIgnoreCase))
                return p.Value;
        }
        return null;
    }

    private static string? Texto(JsonElement raiz, string nome)
    {
        var v = Propriedade(raiz, nome);
        return v?.ValueKind switch
        {
            JsonValueKind.String => v.Value.GetString(),
            JsonValueKind.Number => v.Value.GetRawText(),
            _ => null
        };
    }

    private static List<string> Lista(JsonElement raiz, string nome)
    {
        var v = Propriedade(raiz, nome);
        if (v == null) return new List<string>();
        if (v.Value.ValueKind == JsonValueKind.String)
            return string.IsNullOrWhiteSpace(v.Value.GetString()) ? new List<string>() : new List<string> { v.Value.GetString()! };
        if (v.Value.ValueKind != JsonValueKind.Array) return new List<string>();
        return v.Value.EnumerateArray()
            .Where(e => e.ValueKind == JsonValueKind.String)
            .Select(e => e.GetString())
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e!.Trim())
            .ToList();
    }

    private static decimal? Valor(JsonElement raiz, string nome)
    {
        var v = Propriedade(raiz, nome);
        decimal? valor = null;
        if (v?.ValueKind == JsonValueKind.Number && v.Value.TryGetDecimal(out var numero)) valor = numero;
        else if (v?.ValueKind == JsonValueKind.String) valor = ValorDeTexto(v.Value.GetString());
        if (valor == null || valor < 0) return null;
        var arredondado = Math.Round(valor.Value, 2);
        return arredondado > DecProcessoService.ValorMaximo ? null : arredondado;
    }

    /// <summary>"R$ 1.234.567,89", "1234567.89" ou "1234567,89"; o resto vira nulo.</summary>
    public static decimal? ValorDeTexto(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var t = texto.Replace("R$", "").Replace(" ", "").Trim();
        if (t.Contains(',')) t = t.Replace(".", "").Replace(",", ".");
        return decimal.TryParse(t, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    /// <summary>Só AAAA-MM-DD que é uma data de verdade; o resto vira nulo.</summary>
    public static DateOnly? Data(string? texto)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        return DateOnly.TryParseExact(texto.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    }

    private static long? Casar(IReadOnlyList<DecVocabulario> ativos, string lista, string nome)
    {
        var chave = DecTexto.Normalizar(nome);
        return ativos.FirstOrDefault(v => v.Lista == lista && v.Ativo && v.NomeNormalizado == chave)?.Id;
    }

    private static List<long> CasarLista(IReadOnlyList<DecVocabulario> ativos, string lista, List<string> nomes, string rotulo, List<string> fora)
    {
        var ids = new List<long>();
        foreach (var nome in nomes)
        {
            var aparado = DecTexto.Aparar(nome, 120)!;
            var id = Casar(ativos, lista, aparado);
            if (id == null) fora.Add($"{rotulo}: {aparado}");
            else if (!ids.Contains(id.Value)) ids.Add(id.Value);
        }
        return ids;
    }
}
