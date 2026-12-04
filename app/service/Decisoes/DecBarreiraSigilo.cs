using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace service.Decisoes;

/// <summary>
/// Barreira de sigilo: roda sobre o texto extraído ANTES de qualquer chamada à IA (o
/// provedor fica fora do GDF). Achou uma expressão, o documento fica retido_sigilo e o
/// trecho aparece na tela; a pessoa exclui ou declara que conferiu e é público.
///
/// Calibrada contra os 40 PDFs do índice antigo (decisoes-tic/material-original), que são
/// todos públicos: vários citam "sigilo" em contexto legal (o "Termo de Confidencialidade e
/// Sigilo" exigido da licitante, o orçamento que "poderá ter caráter sigiloso" do art. 24 da
/// Lei nº 14.133/2021, o dever de "guardar sigilo" do contratado, a "cota reservada" das
/// microempresas, a "capacidade reservada" em nuvem). Por isso a palavra solta não retém: só
/// as expressões que marcam o próprio documento como sigiloso, inclusive as que o
/// COMO-ATUALIZAR.md do índice manda conferir (chancela de sigilo, sessão reservada, anexo
/// sujeito a sigilo, valor estimado sigiloso). Nenhum dos 40 fica retido (há teste).
///
/// As expressões valem sobre o texto normalizado (<see cref="Normalizar"/>): sem acento,
/// sem caixa, sem os caracteres invisíveis (hífen opcional U+00AD, espaço de largura zero),
/// com qualquer espaço Unicode como espaço, com a hifenização do fim de linha desfeita
/// ("sigi-" + quebra + "loso") e com qualquer espaço ou nenhum entre as palavras das
/// expressões compostas (o PDF quebra as linhas em qualquer lugar, e às vezes cola as
/// palavras). Os carimbos RESERVADO e SECRETO valem só em caixa alta, sozinhos na linha. O
/// nome do arquivo também passa pela barreira (<see cref="VerificarNome"/>).
/// </summary>
public static class DecBarreiraSigilo
{
    /// <summary>Expressão que retém e o motivo, em linguagem simples (SobreCaixa: vale no texto com a caixa original).</summary>
    public sealed record Regra(string Motivo, Regex Expressao, bool SobreCaixa = false);

    private const RegexOptions Opcoes = RegexOptions.Compiled | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Limite = TimeSpan.FromSeconds(2);

    // Entre as palavras de uma expressão composta: qualquer espaço (inclusive a quebra de
    // linha) ou nenhum ("chanceladesigilo", quando a extração cola as palavras)
    private const string E = @"\s*";

    private static Regex Rx(string padrao) => new(padrao, Opcoes, Limite);

    public static readonly IReadOnlyList<Regra> Regras = new List<Regra>
    {
        new("chancela de sigilo", Rx($@"\bchancela{E}de{E}sigilo")),
        new("sessão reservada", Rx($@"\bsess(?:ao|oes)(?:\s+[a-z]+)?{E}reservad[ao]s?\b")),
        new("documento sujeito a sigilo", Rx($@"\bsujeit[ao]s?{E}(?:a|ao){E}sigilo")),
        // "Valor estimado: sigiloso", "valor estimado sigiloso", "orçamento estimado sigiloso"
        // (até duas palavras entre o valor e o sigiloso; a frase da lei, "o orçamento estimado
        // da contratação poderá ter caráter sigiloso", não retém)
        new("valor sigiloso", Rx($@"\b(?:valor|valores|orcamento|preco)[\s:\-(]*(?:[a-z]+[\s:\-(]+){{0,2}}?(?:e{E})?sigilos[ao]s?\b")),
        new("documento sigiloso", Rx($@"\b(?:documento|documentos|processo|processos|autos|peca|pecas|anexo|anexos){E}sigilos[ao]s?\b")),
        new("informação sigilosa", Rx($@"\binformac(?:ao|oes){E}sigilos[ao]s?\b")),
        new("documento de acesso restrito", Rx($@"\b(?:documento|processo|autos|peca|anexo){E}(?:de|com){E}acesso{E}restrito\b")),
        new("nível de acesso restrito ou sigiloso", Rx($@"\bnivel{E}de{E}acesso\s*:?\s*(?:restrito|sigiloso)\b")),
        new("grau de sigilo", Rx($@"\bgrau{E}de{E}sigilo\b")),
        new("informação classificada", Rx($@"\b(?:classificad[ao]s?{E}(?:como|no{E}grau{E}de|em{E}grau{E}de){E}(?:sigilos|reservad|secret|ultrassecret)|informac(?:ao|oes){E}classificad[ao]s?)")),
        new("tramitação em sigilo", Rx($@"\b(?:tramit[a-z]*|mantid[ao]s?|juntad[ao]s?|autuad[ao]s?|classificad[ao]s?)\s+(?:em|sob){E}(?:sigilo|segredo|carater{E}sigiloso)\b")),
        new("caráter sigiloso ou reservado", Rx($@"\b(?:em|de)\s+carater{E}(?:sigiloso|reservado|confidencial)\b")),
        new("segredo de justiça", Rx($@"\bsegredo{E}de{E}justica\b")),
        new("não publicar", Rx($@"\bnao{E}publicar\b")),
        // Carimbo sozinho numa linha (cabeçalho ou rodapé): SIGILOSO, CONFIDENCIAL. "Reservada"
        // sozinha numa linha não serve: é célula de tabela ("Capacidade / reservada" em nuvem)
        new("carimbo de sigilo", new Regex(@"(?m)^[ \t]*(?:documento[ \t]+)?(?:sigiloso|sigilosa|confidencial)[ \t]*\r?$", Opcoes, Limite)),
        // RESERVADO, SECRETO e ULTRASSECRETO (os graus da Lei de Acesso à Informação) só como
        // carimbo: em caixa alta e sozinhos na linha
        new("carimbo de grau de sigilo", new Regex(@"(?m)^[ \t]*(?:DOCUMENTO[ \t]+)?(?:RESERVAD[OA]|SECRET[OA]|ULTRASSECRET[OA])[ \t]*\r?$", Opcoes, Limite), SobreCaixa: true),
    };

    /// <summary>No nome do arquivo, além das regras do texto: a palavra de sigilo em qualquer lugar.</summary>
    private static readonly Regra RegraDoNome =
        new("palavra de sigilo", Rx(@"\b(?:sigilos[ao]s?|confidencia(?:l|is)|secret[ao]s?|ultrassecret[ao]s?)\b"));

    /// <summary>Resultado: o motivo e o trecho que disparou (com o contexto), ou nulo.</summary>
    public sealed record Achado(string Motivo, string Trecho);

    /// <summary>Procura as expressões no texto. Nulo quando o texto está livre.</summary>
    public static Achado? Verificar(string? texto) => Verificar(texto, Regras);

    /// <summary>
    /// O nome do arquivo (sem a extensão, com "_", "-" e "." como espaço) pelas mesmas regras,
    /// mais a palavra de sigilo solta ("parecer_sigiloso.pdf").
    /// </summary>
    public static Achado? VerificarNome(string? nome)
    {
        if (string.IsNullOrWhiteSpace(nome)) return null;
        var semExtensao = Path.GetExtension(nome).Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? nome[..^4] : nome;
        var texto = Regex.Replace(semExtensao, @"[_\-.]", " ");
        return Verificar(texto, Regras.Append(RegraDoNome).ToList());
    }

    private static Achado? Verificar(string? texto, IReadOnlyList<Regra> regras)
    {
        if (string.IsNullOrWhiteSpace(texto)) return null;
        var plano = Normalizar(texto);

        foreach (var regra in regras)
        {
            Match m;
            try
            {
                m = regra.Expressao.Match(regra.SobreCaixa ? plano.Caixa : plano.Minusculo);
            }
            catch (RegexMatchTimeoutException)
            {
                // Na dúvida, retém (o texto patológico vai para a conferência humana)
                return new Achado(regra.Motivo, "O texto não pôde ser verificado por inteiro.");
            }
            if (m.Success)
            {
                var inicio = plano.Origem[m.Index];
                var ultimo = plano.Origem[m.Index + Math.Max(0, m.Length - 1)];
                var fim = ultimo + (char.IsHighSurrogate(texto[ultimo]) && ultimo + 1 < texto.Length ? 2 : 1);
                return new Achado(regra.Motivo, Trecho(texto, inicio, fim - inicio));
            }
        }
        return null;
    }

    /// <summary>
    /// O texto normalizado em duas versões do mesmo tamanho (com a caixa original e em
    /// minúsculas) e, para cada caractere delas, a posição no original (para mostrar o trecho
    /// como está no PDF).
    /// </summary>
    public sealed record TextoNormalizado(string Caixa, string Minusculo, int[] Origem);

    /// <summary>
    /// Normaliza por code point (Rune), sem lançar em par substituto solto: tira os
    /// caracteres de formatação (Cf: U+00AD, espaço de largura zero, BOM), decompõe por
    /// compatibilidade (FormKD: ligaduras, letras matemáticas como U+1D465) e tira os acentos,
    /// troca todo espaço Unicode (Zs, inclusive o NBSP) por espaço e desfaz a hifenização do
    /// fim de linha (letra, hífen, quebra de linha, letra).
    /// </summary>
    public static TextoNormalizado Normalizar(string texto)
    {
        var chars = new List<char>(texto.Length);
        var origem = new List<int>(texto.Length);
        var posicao = 0;
        foreach (var rune in texto.EnumerateRunes())
        {
            var aqui = posicao;
            posicao += rune.Utf16SequenceLength;
            var categoria = Rune.GetUnicodeCategory(rune);
            if (categoria == UnicodeCategory.Format) continue;
            if (categoria == UnicodeCategory.SpaceSeparator)
            {
                chars.Add(' ');
                origem.Add(aqui);
                continue;
            }
            if (rune.IsAscii)
            {
                chars.Add((char)rune.Value);
                origem.Add(aqui);
                continue;
            }
            foreach (var c in rune.ToString().Normalize(NormalizationForm.FormKD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                chars.Add(c);
                origem.Add(aqui);
            }
        }

        // Hifenização do fim de linha: "sigi-" + quebra + "loso" vira "sigiloso"
        var caixa = new StringBuilder(chars.Count);
        var mapa = new List<int>(chars.Count);
        for (var i = 0; i < chars.Count; i++)
        {
            if ((chars[i] == '-' || chars[i] == '\u2010') && caixa.Length > 0 && char.IsLetter(caixa[^1])
                && FimDaHifenizacao(chars, i + 1) is int depois && depois < chars.Count && char.IsLetter(chars[depois]))
            {
                i = depois - 1;
                continue;
            }
            caixa.Append(chars[i]);
            mapa.Add(origem[i]);
        }

        var minusculo = new StringBuilder(caixa.Length);
        for (var i = 0; i < caixa.Length; i++) minusculo.Append(char.ToLowerInvariant(caixa[i]));
        return new TextoNormalizado(caixa.ToString(), minusculo.ToString(), mapa.ToArray());
    }

    /// <summary>Depois do hífen: espaços, uma quebra de linha e espaços; a posição seguinte, ou nulo sem a quebra.</summary>
    private static int? FimDaHifenizacao(List<char> chars, int i)
    {
        while (i < chars.Count && (chars[i] == ' ' || chars[i] == '\t')) i++;
        if (i < chars.Count && chars[i] == '\r') i++;
        if (i >= chars.Count || chars[i] != '\n') return null;
        i++;
        while (i < chars.Count && (chars[i] == ' ' || chars[i] == '\t')) i++;
        return i;
    }

    /// <summary>O texto normalizado em minúsculas (o que as regras sem caixa veem).</summary>
    public static string Planificar(string texto) => Normalizar(texto).Minusculo;

    /// <summary>O trecho do original com até 150 caracteres de cada lado, numa linha só.</summary>
    private static string Trecho(string original, int inicio, int tamanho)
    {
        const int contexto = 150;
        var de = Math.Max(0, inicio - contexto);
        var ate = Math.Min(original.Length, inicio + tamanho + contexto);
        if (de > 0 && char.IsLowSurrogate(original[de])) de--;
        if (ate < original.Length && char.IsLowSurrogate(original[ate])) ate++;
        var trecho = Regex.Replace(original[de..ate], @"\s+", " ").Trim();
        if (de > 0) trecho = "..." + trecho;
        if (ate < original.Length) trecho += "...";
        return trecho.Length <= 1000 ? trecho : trecho[..1000];
    }
}
