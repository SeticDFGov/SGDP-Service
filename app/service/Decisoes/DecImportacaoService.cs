using System.Globalization;
using System.Text.Json;
using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Decisoes;

namespace service.Decisoes;

/// <summary>
/// Importação do índice antigo (pasta "Pareceres TCDF" com o acervo.js), feita uma vez pelo
/// admin do SGDP. Idempotente: processo pelo número, documento pelo processo + nome do
/// arquivo. Os PDFs chegam depois, um por requisição, e são publicados direto (já foram
/// conferidos no índice antigo): não passam pela IA nem pela barreira.
/// </summary>
public class DecImportacaoService
{
    private const string Prefixo = "window.ACERVO";

    private readonly AppDbContext _context;

    public DecImportacaoService(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>O objeto JSON depois de "window.ACERVO =", sem o ";" do fim.</summary>
    public static JsonDocument LerAcervo(string conteudo)
    {
        var texto = (conteudo ?? string.Empty).TrimStart('\uFEFF').Trim();
        var inicio = texto.IndexOf(Prefixo, StringComparison.Ordinal);
        if (inicio >= 0)
        {
            var igual = texto.IndexOf('=', inicio + Prefixo.Length);
            if (igual < 0) throw new ApiException(ErrorCode.DecArquivoInvalido, "O acervo.js não tem a atribuição window.ACERVO =.");
            texto = texto[(igual + 1)..].Trim();
        }
        texto = texto.TrimEnd().TrimEnd(';').TrimEnd();
        try
        {
            return JsonDocument.Parse(texto, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException)
        {
            throw new ApiException(ErrorCode.DecArquivoInvalido, "O acervo.js não pôde ser lido: o conteúdo depois de window.ACERVO = não é um JSON válido.");
        }
    }

    /// <summary>Os nomes da chave "arquivos" do fora-do-indice.json (vazio sem o arquivo).</summary>
    public static HashSet<string> LerForaDoIndice(string? conteudo)
    {
        var nomes = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(conteudo)) return nomes;
        try
        {
            using var doc = JsonDocument.Parse(conteudo.TrimStart('\uFEFF'), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("arquivos", out var arquivos))
            {
                if (arquivos.ValueKind == JsonValueKind.Object)
                    foreach (var p in arquivos.EnumerateObject()) nomes.Add(p.Name);
                else if (arquivos.ValueKind == JsonValueKind.Array)
                    foreach (var a in arquivos.EnumerateArray())
                        if (a.ValueKind == JsonValueKind.String) nomes.Add(a.GetString()!);
            }
        }
        catch (JsonException)
        {
            throw new ApiException(ErrorCode.DecArquivoInvalido, "O fora-do-indice.json não é um JSON válido.");
        }
        return nomes;
    }

    /// <summary>
    /// Cria o que falta. Com <paramref name="atualizarExistentes"/>, o documento que já existe
    /// (mesmo processo e nome de arquivo) recebe do arquivo o resumo, o detalhe e a data, quando o
    /// arquivo os traz e eles mudaram; o resto do documento e o processo não mudam.
    /// </summary>
    public async Task<DecImportacaoAcervoResultado> ImportarAcervoAsync(string acervo, string? foraDoIndice, string email,
        bool atualizarExistentes = false)
    {
        var ignorar = LerForaDoIndice(foraDoIndice);
        using var doc = LerAcervo(acervo);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("processos", out var processosJson)
            || processosJson.ValueKind != JsonValueKind.Array)
            throw new ApiException(ErrorCode.DecArquivoInvalido, "O acervo.js não tem a lista \"processos\".");

        var vocabulario = await _context.DecVocabulario.AsNoTracking().ToListAsync();
        var r = new DecImportacaoAcervoResultado();

        long? Termo(string lista, string? nome, string rotulo, string contexto)
        {
            var chave = DecTexto.Normalizar(nome);
            if (chave.Length == 0) return null;
            var achado = vocabulario.FirstOrDefault(v => v.Lista == lista && v.NomeNormalizado == chave);
            if (achado == null) r.Avisos.Add($"{contexto}: {rotulo} \"{nome}\" não está no vocabulário e foi ignorado.");
            return achado?.Id;
        }

        var agora = DateTime.UtcNow;
        foreach (var p in processosJson.EnumerateArray())
        {
            var numero = Texto(p, "processo");
            if (string.IsNullOrWhiteSpace(numero))
            {
                r.Avisos.Add("Um processo sem número foi ignorado.");
                continue;
            }
            numero = numero.Trim();
            var normalizado = DecTexto.NormalizarNumero(numero);
            var contexto = $"Processo {numero}";

            var processo = await _context.DecProcessos.Include(x => x.Termos).FirstOrDefaultAsync(x => x.NumeroNormalizado == normalizado);
            if (processo != null)
            {
                r.ProcessosExistentes++;
            }
            else
            {
                var emissorId = Termo(DecDominios.Lista.Emissores, Texto(p, "emissor"), "emissor", contexto);
                if (emissorId == null)
                {
                    r.Avisos.Add($"{contexto}: sem emissor conhecido; o processo e os documentos dele não foram importados.");
                    continue;
                }
                var sigla = DecTexto.Aparar(Texto(p, "orgao_sigla"), 40);
                if (sigla == null) r.Avisos.Add($"{contexto}: sem sigla do órgão; ficou \"Não informado\".");
                processo = new DecProcesso
                {
                    Numero = DecTexto.Aparar(numero, 40)!,
                    NumeroNormalizado = DecTexto.NormalizarNumero(DecTexto.Aparar(numero, 40)),
                    EmissorId = emissorId.Value,
                    OrgaoSigla = sigla ?? "Não informado",
                    OrgaoNome = DecTexto.Aparar(Texto(p, "orgao_nome"), 200),
                    Licitacao = DecTexto.Aparar(Texto(p, "licitacao"), 200),
                    Modalidade = DecTexto.Aparar(Texto(p, "modalidade"), 200),
                    Objeto = DecTexto.Aparar(Texto(p, "objeto"), 1000) ?? "Não informado",
                    ValorEstimado = Valor(p, r, contexto),
                    Relator = DecTexto.Aparar(Texto(p, "relator"), 200),
                    Situacao = DecTexto.Aparar(Texto(p, "situacao"), 1000),
                    CriadoEm = agora,
                    CriadoPor = email,
                    AlteradoEm = agora,
                    AlteradoPor = email
                };
                var termos = new List<long>();
                foreach (var nome in Lista(p, "areas"))
                    if (Termo(DecDominios.Lista.Tecnologias, nome, "tecnologia", contexto) is long id && !termos.Contains(id)) termos.Add(id);
                foreach (var nome in Lista(p, "eixos"))
                    if (Termo(DecDominios.Lista.Temas, nome, "tema", contexto) is long id && !termos.Contains(id)) termos.Add(id);
                DecProcessoService.DefinirTermos(processo, termos);
                _context.DecProcessos.Add(processo);
                try
                {
                    await _context.SaveChangesAsync();
                    r.ProcessosCriados++;
                }
                catch (DbUpdateException ex) when (DecBanco.ViolacaoUnica(ex, DecBanco.IndiceProcessoNumero))
                {
                    // Outra importação criou o mesmo processo no mesmo instante: usa o dela
                    foreach (var t in processo.Termos) _context.Entry(t).State = EntityState.Detached;
                    _context.Entry(processo).State = EntityState.Detached;
                    var chave = processo.NumeroNormalizado;
                    processo = await _context.DecProcessos.Include(x => x.Termos).FirstAsync(x => x.NumeroNormalizado == chave);
                    r.ProcessosExistentes++;
                }
            }

            if (!p.TryGetProperty("documentos", out var documentos) || documentos.ValueKind != JsonValueKind.Array) continue;
            foreach (var d in documentos.EnumerateArray())
            {
                var arquivo = Texto(d, "arquivo")?.Trim();
                if (string.IsNullOrEmpty(arquivo))
                {
                    r.Avisos.Add($"{contexto}: um documento sem nome de arquivo foi ignorado.");
                    continue;
                }
                if (ignorar.Contains(arquivo))
                {
                    r.Avisos.Add($"{contexto}: \"{arquivo}\" está no fora-do-indice.json e foi ignorado.");
                    continue;
                }
                var nome = DecTexto.SanearNomeArquivo(arquivo);
                var processoId = processo.Id;
                var dc = $"{contexto}, \"{nome}\"";
                var data = Texto(d, "data");
                DateOnly? dataLida = DateOnly.TryParseExact(data, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : null;
                var detalhe = Detalhe(d, r, dc);

                var existente = await _context.DecDocumentos.FirstOrDefaultAsync(x => x.ProcessoId == processoId && x.NomeArquivo == nome);
                if (existente != null)
                {
                    if (atualizarExistentes && Atualizar(existente, Texto(d, "resumo"), dataLida, detalhe))
                    {
                        existente.AtualizadoEm = agora;
                        await _context.SaveChangesAsync();
                        r.DocumentosAtualizados++;
                    }
                    else
                    {
                        r.DocumentosExistentes++;
                    }
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(data) && dataLida == null) r.Avisos.Add($"{dc}: data \"{data}\" inválida, ficou em branco.");

                var documento = new DecDocumento
                {
                    ProcessoId = processoId,
                    NomeArquivo = nome,
                    Situacao = DecDominios.Situacao.AguardandoPdf,
                    TipoId = Termo(DecDominios.Lista.Tipos, Texto(d, "tipo"), "tipo", dc),
                    Numero = DecTexto.Aparar(Texto(d, "numero"), DecDocumentoService.TamanhoNumero),
                    Data = dataLida,
                    Sessao = DecTexto.Aparar(Texto(d, "sessao"), DecDocumentoService.TamanhoSessao),
                    Unidade = DecTexto.Aparar(Texto(d, "unidade"), DecDocumentoService.TamanhoUnidade),
                    Resumo = DecTexto.Aparar(Texto(d, "resumo"), DecDocumentoService.TamanhoResumo),
                    Pontos = DecMapa.Lista(Lista(d, "pontos").Select(x => DecTexto.Aparar(x, DecDocumentoService.TamanhoPonto))
                        .Where(x => x != null).Select(x => x!).Take(DecLeituraIa.MaxPontos)),
                    Detalhe = DecDetalheRegras.Gravar(detalhe),
                    Mensagem = "Importado do índice antigo. Falta o PDF.",
                    Importado = true,
                    EnviadoPor = email,
                    EnviadoEm = agora,
                    AtualizadoEm = agora
                };
                var desfechos = new List<long>();
                foreach (var x in Lista(d, "desfechos"))
                    if (Termo(DecDominios.Lista.Desfechos, x, "desfecho", dc) is long id && !desfechos.Contains(id)) desfechos.Add(id);
                for (var i = 0; i < desfechos.Count; i++)
                    documento.Desfechos.Add(new DecDocumentoDesfecho { TermoId = desfechos[i], Ordem = i });
                _context.DecDocumentos.Add(documento);
                try
                {
                    await _context.SaveChangesAsync();
                }
                catch (DbUpdateException ex) when (DecBanco.ViolacaoUnica(ex, DecBanco.IndiceProcessoNome))
                {
                    // Outra importação gravou o mesmo documento no mesmo instante: já existente
                    _context.Entry(documento).State = EntityState.Detached;
                    foreach (var x in documento.Desfechos) _context.Entry(x).State = EntityState.Detached;
                    r.DocumentosExistentes++;
                    continue;
                }
                r.DocumentosCriados++;
            }
        }

        r.ArquivosEsperados = await PendentesAsync();
        return r;
    }

    public Task<List<string>> PendentesAsync() =>
        _context.DecDocumentos.AsNoTracking()
            .Where(d => d.Situacao == DecDominios.Situacao.AguardandoPdf)
            .OrderBy(d => d.NomeArquivo).Select(d => d.NomeArquivo).Distinct().ToListAsync();

    public async Task<DecImportacaoPdfResultado> ImportarPdfAsync(DecArquivoEnviado arquivo, string email, CancellationToken ct = default)
    {
        var nome = DecTexto.SanearNomeArquivo(arquivo.Nome);
        var r = new DecImportacaoPdfResultado { NomeArquivo = nome };

        var esperados = await _context.DecDocumentos
            .Where(d => d.NomeArquivo == nome && d.Situacao == DecDominios.Situacao.AguardandoPdf)
            .OrderBy(d => d.Id).ToListAsync();
        if (esperados.Count == 0)
        {
            if (await _context.DecDocumentos.AnyAsync(d => d.NomeArquivo == nome))
            {
                r.Resultado = DecImportacaoPdfResultado.JaTinha;
                r.Mensagem = "O PDF deste documento já foi importado.";
            }
            else
            {
                r.Resultado = DecImportacaoPdfResultado.NaoEsperado;
                r.Mensagem = "Nenhum documento do índice espera um arquivo com este nome.";
            }
            return r;
        }

        var recusa = DecDocumentoService.MotivoRecusa(nome, arquivo.Tamanho);
        var conteudo = recusa == null ? await arquivo.LerAsync(ct) : null;
        recusa ??= DecDocumentoService.MotivoRecusaConteudo(conteudo);
        if (recusa != null || conteudo == null)
        {
            r.Resultado = DecImportacaoPdfResultado.NaoEsperado;
            r.Mensagem = recusa ?? "Não foi possível ler o arquivo.";
            return r;
        }

        var hash = DecDocumentoService.Sha256(conteudo);
        var outro = await _context.DecDocumentos.AsNoTracking().Where(d => d.Sha256 == hash)
            .Select(d => d.NomeArquivo).FirstOrDefaultAsync();
        if (outro != null)
        {
            r.Resultado = DecImportacaoPdfResultado.NaoEsperado;
            r.Mensagem = $"O mesmo conteúdo já está no módulo, como \"{outro}\".";
            return r;
        }

        // O índice antigo não repete arquivo entre processos; se repetir, o primeiro recebe o PDF
        var documento = esperados[0];
        var agora = DateTime.UtcNow;
        documento.TamanhoBytes = conteudo.LongLength;
        documento.Sha256 = hash;
        documento.Situacao = DecDominios.Situacao.Publicado;
        documento.Mensagem = null;
        documento.PublicadoPor = email;
        documento.PublicadoEm = agora;
        documento.AtualizadoEm = agora;
        _context.DecDocumentoArquivos.Add(new DecDocumentoArquivo { DocumentoId = documento.Id, Conteudo = conteudo });
        await _context.SaveChangesAsync();

        r.Resultado = DecImportacaoPdfResultado.Publicado;
        r.Mensagem = esperados.Count > 1
            ? $"Publicado. Outros {esperados.Count - 1} documentos esperam um arquivo com o mesmo nome."
            : "Publicado.";
        return r;
    }

    /// <summary>Aplica ao documento existente o resumo, a data e o detalhe do arquivo; diz se algo mudou.</summary>
    private static bool Atualizar(DecDocumento documento, string? resumo, DateOnly? data, DecDetalhe? detalhe)
    {
        var mudou = false;
        var novoResumo = DecTexto.Aparar(resumo, DecDocumentoService.TamanhoResumo);
        if (novoResumo != null && novoResumo != documento.Resumo)
        {
            documento.Resumo = novoResumo;
            mudou = true;
        }
        if (data != null && data != documento.Data)
        {
            documento.Data = data;
            mudou = true;
        }
        var novoDetalhe = DecDetalheRegras.Gravar(detalhe);
        if (novoDetalhe != null && novoDetalhe != documento.Detalhe)
        {
            documento.Detalhe = novoDetalhe;
            mudou = true;
        }
        return mudou;
    }

    /// <summary>
    /// O "detalhe" do documento no acervo.js (chaves contexto, analise_tecnica, relatorio_voto,
    /// decisao_final, determinacoes e licoes). Fora dos limites: aviso e fica sem o detalhe.
    /// </summary>
    private static DecDetalhe? Detalhe(JsonElement d, DecImportacaoAcervoResultado r, string contexto)
    {
        if (!d.TryGetProperty("detalhe", out var x) || x.ValueKind != JsonValueKind.Object) return null;
        try
        {
            return DecDetalheRegras.Normalizar(new DecDetalhe
            {
                Contexto = Texto(x, "contexto"),
                AnaliseTecnica = Texto(x, "analise_tecnica"),
                RelatorioVoto = Texto(x, "relatorio_voto"),
                DecisaoFinal = Texto(x, "decisao_final"),
                Determinacoes = Lista(x, "determinacoes").ToList(),
                Licoes = Lista(x, "licoes").ToList()
            });
        }
        catch (ApiException ex)
        {
            r.Avisos.Add($"{contexto}: o detalhe foi ignorado ({ex.Error.Message})");
            return null;
        }
    }

    private static string? Texto(JsonElement e, string nome) =>
        e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>O valor estimado (negativo, acima do que a coluna guarda ou ilegível: em branco, com aviso).</summary>
    private static decimal? Valor(JsonElement e, DecImportacaoAcervoResultado r, string contexto)
    {
        if (!e.TryGetProperty("valor_estimado", out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d) && d >= 0 && d <= DecProcessoService.ValorMaximo)
        {
            var arredondado = Math.Round(d, 2);
            if (arredondado <= DecProcessoService.ValorMaximo) return arredondado;
        }
        r.Avisos.Add($"{contexto}: valor estimado \"{v.GetRawText()}\" fora do aceito (de 0 a {DecProcessoService.ValorMaximo.ToString("N2", CultureInfo.GetCultureInfo("pt-BR"))}); ficou em branco.");
        return null;
    }

    private static IEnumerable<string> Lista(JsonElement e, string nome) =>
        e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : Enumerable.Empty<string>();
}
