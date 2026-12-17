using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using api.Planejamento;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Planejamento;
using service.Pgia;

namespace service.Planejamento;

/// <summary>
/// As figuras dos fluxos do órgão (segunda rodada da SBGP, 2026-12-17, item 7): o PDTIC deixa de editar
/// os fluxos; cada fluxo mostra o desenho do sistema (o do modelo, com os nomes do dicionário do órgão)
/// e o órgão pode enviar uma imagem própria no lugar dele (PNG, JPEG ou SVG, até 5 MB), baixar a do
/// sistema e voltar a ela tirando a sua. Onde a imagem fica, sem migration:
/// <list type="bullet">
/// <item>o binário, em pe_arquivo e pe_arquivo_conteudo (como os anexos do módulo), com o registro como
/// dono (quem vê o órgão do PDTIC baixa);</item>
/// <item>a ligação com o fluxo, num registro da seção interna fluxos_orgao do passo 1.2 (campos fluxo
/// e imagem, mais a largura e a altura lidas no envio). A seção não aparece no documento nem na
/// planilha, e a revisão do PDTIC a copia como as outras (a imagem continua servindo às duas versões).</item>
/// </list>
/// O SVG do órgão passa por uma conferência no envio: XML bem formado com a raiz svg, sem DTD, sem
/// script, sem atributos de evento (on...), sem foreignObject, iframe, embed, object, set ou animate, sem
/// endereço externo (href só para "#..." ou imagem PNG ou JPEG embutida) e sem javascript:, @import ou
/// url() que não seja "#...". Baixar a imagem manda nosniff e uma política de conteúdo que não roda nada.
/// </summary>
public partial class PeFluxoService
{
    public const long TamanhoMaximoImagemBytes = 5L * 1024 * 1024;

    /// <summary>Folga do multipart no [RequestSizeLimit] da rota da imagem.</summary>
    public const long LimiteRequisicaoImagemBytes = TamanhoMaximoImagemBytes + (1L * 1024 * 1024);

    /// <summary>Proporção (largura sobre altura) acima da qual a imagem do órgão vai para a página deitada.</summary>
    public const double ProporcaoDaPaginaDeitada = 1.2;

    private const string ChaveLargura = "largura";
    private const string ChaveAltura = "altura";

    /// <summary>A imagem do órgão para um fluxo: o registro da seção interna, o arquivo e, no documento, o conteúdo.</summary>
    public sealed record ImagemDoFluxo(long RegistroId, long ArquivoId, string Nome, string TipoMime, long Tamanho, double? Largura,
        double? Altura, DateTime EnviadaEm, string EnviadaPor, byte[]? Conteudo)
    {
        public bool Larga => Largura is > 0 && Altura is > 0 && Largura / Altura > ProporcaoDaPaginaDeitada;

        public PeFluxoImagemResponse Resposta => new()
        {
            ArquivoId = ArquivoId,
            Nome = Nome,
            TipoMime = TipoMime,
            Tamanho = Tamanho,
            Largura = Largura,
            Altura = Altura,
            EnviadaEm = EnviadaEm,
            EnviadaPor = EnviadaPor,
            EnviadaPorNome = EnviadaPor
        };
    }

    public async Task<PeFluxoResumoResponse> EnviarImagemAsync(long pdticId, string chave, PeArquivoUpload upload, PeUserContext ctx)
    {
        var (pdtic, secaoId) = await PdticParaTrocarImagemAsync(pdticId, ctx);
        var modelo = await ModeloAsync(_context, chave);
        var (conteudo, nome, mime, largura, altura) = await LerImagemAsync(upload);

        var agora = DateTime.UtcNow;
        var arquivo = new PeArquivo
        {
            Nome = nome,
            TipoMime = mime,
            Tamanho = conteudo.Length,
            Hash = Convert.ToHexString(SHA256.HashData(conteudo)).ToLowerInvariant(),
            CriadoEm = agora,
            CriadoPor = ctx.Email
        };
        _context.PeArquivosConteudo.Add(new PeArquivoConteudo { Arquivo = arquivo, Conteudo = conteudo });

        // Duas gravações (o id do registro vira o dono do arquivo; o CHECK ck_pe_arquivo_dono pede o tipo e o
        // id juntos), numa transação só no banco relacional
        await using var transacao = _context.Database.IsRelational() ? await _context.Database.BeginTransactionAsync() : null;
        var registros = await _context.PeRegistros.Where(r => r.PdticId == pdtic.Id && r.SecaoId == secaoId).ToListAsync();
        var registro = registros.FirstOrDefault(r => FluxoDo(r) == modelo.Chave);
        if (registro == null)
        {
            registro = new PeRegistro
            {
                SecaoId = secaoId,
                PdticId = pdtic.Id,
                Ordem = registros.Count == 0 ? 1 : registros.Max(r => r.Ordem) + 1,
                CriadoEm = agora,
                CriadoPor = ctx.Email
            };
            _context.PeRegistros.Add(registro);
        }
        else
        {
            registro.AlteradoEm = agora;
            registro.AlteradoPor = ctx.Email;
        }
        // A imagem de antes fica no banco (a revisão pode ter copiado o registro para outra versão)
        await _context.SaveChangesAsync();
        registro.Dados = new JsonObject
        {
            [PeDominios.FluxosDoOrgao.CampoFluxo] = modelo.Chave,
            [PeDominios.FluxosDoOrgao.CampoImagem] = new JsonObject { ["ArquivoId"] = arquivo.Id, ["Nome"] = arquivo.Nome },
            [ChaveLargura] = largura,
            [ChaveAltura] = altura
        }.ToJsonString(PeModeloService.JsonHistorico);
        arquivo.DonoTipo = PeDominios.DonoArquivo.Registro;
        arquivo.DonoId = registro.Id;
        Tocar(pdtic, ctx, agora);
        await _context.SaveChangesAsync();
        if (transacao != null) await transacao.CommitAsync();
        await PeValidacaoDaEquipe.MarcarMudancaNosFluxosAsync(_context, pdtic, agora);
        return await ResumoDoPdticAsync(pdtic.Id, modelo);
    }

    public async Task<PeArquivoDownload> ImagemAsync(long pdticId, string chave, PeUserContext ctx)
    {
        var pdtic = await PePdticService.LerAsync(_context, _permissoes, pdticId, ctx);
        var modelo = await ModeloAsync(_context, chave);
        var imagem = (await ImagensDoOrgaoAsync(_context, pdtic.Id, comConteudo: true)).GetValueOrDefault(modelo.Chave)
            ?? throw new ApiException(ErrorCode.PeArquivoNaoEncontrado, "Este fluxo não tem imagem do órgão: vale a figura do sistema.");
        return new PeArquivoDownload(imagem.Conteudo!, imagem.TipoMime, imagem.Nome);
    }

    public async Task<PeFluxoResumoResponse> ApagarImagemAsync(long pdticId, string chave, PeUserContext ctx)
    {
        var (pdtic, secaoId) = await PdticParaTrocarImagemAsync(pdticId, ctx);
        var modelo = await ModeloAsync(_context, chave);
        var registro = (await _context.PeRegistros.Where(r => r.PdticId == pdtic.Id && r.SecaoId == secaoId).ToListAsync())
            .FirstOrDefault(r => FluxoDo(r) == modelo.Chave);
        if (registro != null)
        {
            // O registro sai; o arquivo fica (pode servir à outra versão do PDTIC, que a revisão copiou)
            _context.PeRegistros.Remove(registro);
            var agora = DateTime.UtcNow;
            Tocar(pdtic, ctx, agora);
            await _context.SaveChangesAsync();
            await PeValidacaoDaEquipe.MarcarMudancaNosFluxosAsync(_context, pdtic, agora);
        }
        return await ResumoDoPdticAsync(pdtic.Id, modelo);
    }

    /// <summary>
    /// As imagens do órgão nos fluxos de um PDTIC, pela chave do fluxo (vazio antes da versão 11 do
    /// modelo inicial, sem a seção interna). Com comConteudo, também o binário (o documento e o download);
    /// só a imagem de um PDTIC do mesmo órgão vale (a revisão copia o registro com a imagem da versão revista).
    /// </summary>
    internal static async Task<Dictionary<string, ImagemDoFluxo>> ImagensDoOrgaoAsync(AppDbContext context, long pdticId, bool comConteudo = false)
    {
        var saida = new Dictionary<string, ImagemDoFluxo>();
        var secaoId = await context.PeSecoes.AsNoTracking()
            .Where(s => s.Chave == PeDominios.FluxosDoOrgao.Secao && s.ExcluidoEm == null)
            .Select(s => (long?)s.Id)
            .FirstOrDefaultAsync();
        if (secaoId == null) return saida;
        var registros = await context.PeRegistros.AsNoTracking().Where(r => r.PdticId == pdticId && r.SecaoId == secaoId).ToListAsync();
        if (registros.Count == 0) return saida;

        var porArquivo = new Dictionary<long, (string Fluxo, PeRegistro Registro, JsonObject Dados)>();
        foreach (var registro in registros)
        {
            var dados = PeRegistroDados.Ler(registro.Dados);
            var fluxo = PeRegistroDados.Texto(dados[PeDominios.FluxosDoOrgao.CampoFluxo]);
            if (fluxo == null || dados[PeDominios.FluxosDoOrgao.CampoImagem] is not JsonObject imagem
                || imagem["ArquivoId"] is not JsonValue valor || !valor.TryGetValue<long>(out var arquivoId)) continue;
            porArquivo[arquivoId] = (fluxo, registro, dados);
        }
        var ids = porArquivo.Keys.ToList();
        var arquivos = await context.PeArquivos.AsNoTracking().Where(a => ids.Contains(a.Id)).ToListAsync();
        var orgao = await context.PePdtics.AsNoTracking().Where(p => p.Id == pdticId).Select(p => p.OrgaoId).FirstAsync();
        var conteudos = new Dictionary<long, byte[]>();
        var validos = new List<PeArquivo>();
        foreach (var arquivo in arquivos)
            if (await PeRegistroService.DoMesmoOrgaoAsync(context, arquivo, orgao)) validos.Add(arquivo);
        if (comConteudo && validos.Count > 0)
        {
            var idsValidos = validos.Select(a => a.Id).ToList();
            conteudos = await context.PeArquivosConteudo.AsNoTracking().Where(c => idsValidos.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Conteudo);
        }
        foreach (var arquivo in validos)
        {
            var (fluxo, registro, dados) = porArquivo[arquivo.Id];
            saida[fluxo] = new ImagemDoFluxo(registro.Id, arquivo.Id, arquivo.Nome, arquivo.TipoMime, arquivo.Tamanho,
                Numero(dados[ChaveLargura]), Numero(dados[ChaveAltura]),
                registro.AlteradoEm ?? registro.CriadoEm, registro.AlteradoPor ?? registro.CriadoPor, conteudos.GetValueOrDefault(arquivo.Id));
        }
        return saida;
    }

    private static double? Numero(JsonNode? no) =>
        no is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    private static string? FluxoDo(PeRegistro registro) =>
        PeRegistroDados.Texto(PeRegistroDados.Ler(registro.Dados)[PeDominios.FluxosDoOrgao.CampoFluxo]);

    private async Task<PeFluxoResumoResponse> ResumoDoPdticAsync(long pdticId, PeFluxoModelo modelo)
    {
        var imagem = (await ImagensDoOrgaoAsync(_context, pdticId)).GetValueOrDefault(modelo.Chave);
        return Resumo(modelo, imagem, await PeNomes.CarregarAsync(_context, new[] { imagem?.EnviadaPor }));
    }

    private static PeFluxoResumoResponse Resumo(PeFluxoModelo modelo, ImagemDoFluxo? imagem, PeNomes nomes) => new()
    {
        Chave = modelo.Chave,
        Nome = modelo.Nome,
        FiguraGuia = modelo.FiguraGuia,
        Personalizado = imagem != null,
        ModeloMudou = false,
        AlteradoEm = imagem?.EnviadaEm,
        AlteradoPor = imagem?.EnviadaPor,
        AlteradoPorNome = nomes.De(imagem?.EnviadaPor),
        Ordem = modelo.Ordem,
        Imagem = Imagem(imagem, nomes)
    };

    private static PeFluxoImagemResponse? Imagem(ImagemDoFluxo? imagem, PeNomes nomes)
    {
        if (imagem == null) return null;
        var resposta = imagem.Resposta;
        resposta.EnviadaPorNome = nomes.De(imagem.EnviadaPor) ?? imagem.EnviadaPor;
        return resposta;
    }

    /// <summary>A equipe do PDTIC (e o admin geral) troca a imagem com o passo da seção interna (1.2) editável.</summary>
    private async Task<bool> PodeTrocarImagemAsync(PePdtic pdtic, PeUserContext ctx)
    {
        if (!_permissoes.PodeEditarPdtic(ctx, pdtic.OrgaoId)) return false;
        var trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
        return trilha.Secao(PeDominios.FluxosDoOrgao.Secao) is { } visivel
               && PeEdicaoPdtic.Recusa(pdtic, PeEdicaoPdtic.GrupoDoPasso(trilha, visivel.Passo), visivel.Passo.Chave) == null;
    }

    private async Task<(PePdtic Pdtic, long SecaoId)> PdticParaTrocarImagemAsync(long pdticId, PeUserContext ctx)
    {
        var pdtic = await PePdticService.LerAsync(_context, _permissoes, pdticId, ctx, rastrear: true);
        if (!_permissoes.PodeEditarPdtic(ctx, pdtic.OrgaoId))
            throw new ApiException(ErrorCode.PeSemPermissao, "Só a equipe do PDTIC envia a imagem de um fluxo.");
        var trilha = await PeTrilhaOrgao.DoPdticAsync(_context, pdtic);
        var visivel = trilha.Secao(PeDominios.FluxosDoOrgao.Secao)
            ?? throw new ApiException(ErrorCode.PeModeloIndisponivel,
                "As imagens dos fluxos ainda não estão disponíveis para o órgão. Tente de novo em alguns minutos.");
        if (PeEdicaoPdtic.Recusa(pdtic, PeEdicaoPdtic.GrupoDoPasso(trilha, visivel.Passo), visivel.Passo.Chave) is string fechado)
            throw PeEdicaoPdtic.Fechado(fechado);
        return (pdtic, visivel.Secao.Id);
    }

    /// <summary>Lê e confere a imagem enviada: tipo pela extensão, conteúdo do tipo, até 5 MB e o SVG seguro.</summary>
    private static async Task<(byte[] Conteudo, string Nome, string Mime, double? Largura, double? Altura)> LerImagemAsync(PeArquivoUpload upload)
    {
        if (upload.Tamanho <= 0) throw ImagemInvalida("Envie a imagem no campo \"arquivo\".");
        if (upload.Tamanho > TamanhoMaximoImagemBytes) throw ImagemInvalida("A imagem passa de 5 MB.");
        var nome = PgiaDocumentoService.SanearNomeArquivo(upload.NomeOriginal);
        if (string.IsNullOrWhiteSpace(nome)) throw ImagemInvalida("A imagem enviada não tem nome.");
        var extensao = Path.GetExtension(nome).ToLowerInvariant();
        var mime = extensao switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".svg" => TipoSvg,
            _ => throw ImagemInvalida($"Tipo de imagem não aceito ({(extensao.Length == 0 ? "sem extensão" : extensao)}). Envie PNG, JPEG ou SVG.")
        };
        byte[] conteudo;
        using (var memoria = new MemoryStream())
        {
            await upload.Conteudo.CopyToAsync(memoria);
            conteudo = memoria.ToArray();
        }
        if (conteudo.Length == 0) throw ImagemInvalida("A imagem está vazia.");
        if (conteudo.Length > TamanhoMaximoImagemBytes) throw ImagemInvalida("A imagem passa de 5 MB.");

        if (mime == TipoSvg)
        {
            var (largura, altura) = ConferirSvg(conteudo);
            return (conteudo, nome, mime, largura, altura);
        }
        var tamanho = PeImagemPdf.Tamanho(conteudo);
        var bate = mime == "image/png"
            ? conteudo.Length >= 8 && conteudo[0] == 0x89 && conteudo[1] == 0x50 && conteudo[2] == 0x4E && conteudo[3] == 0x47
            : conteudo.Length >= 3 && conteudo[0] == 0xFF && conteudo[1] == 0xD8 && conteudo[2] == 0xFF;
        if (!bate || tamanho == null)
            throw ImagemInvalida($"O conteúdo não é {(mime == "image/png" ? "PNG" : "JPEG")}, apesar do nome. Confira a imagem e envie de novo.");
        return (conteudo, nome, mime, tamanho.Value.Largura, tamanho.Value.Altura);
    }

    private static readonly HashSet<string> ElementosProibidos = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "foreignObject", "iframe", "embed", "object", "set", "animate", "handler", "listener", "audio", "video"
    };

    /// <summary>
    /// Confere o SVG do órgão (ver o resumo da classe) e devolve a largura e a altura (viewBox, senão os
    /// atributos width e height), ou nulos. Recusa com PeArquivoInvalido o que não passa.
    /// </summary>
    internal static (double? Largura, double? Altura) ConferirSvg(byte[] conteudo)
    {
        var configuracao = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            MaxCharactersInDocument = TamanhoMaximoImagemBytes * 2
        };
        double? largura = null, altura = null;
        var raiz = true;
        try
        {
            using var leitor = XmlReader.Create(new MemoryStream(conteudo), configuracao);
            while (leitor.Read())
            {
                switch (leitor.NodeType)
                {
                    case XmlNodeType.ProcessingInstruction:
                        throw ImagemInvalida("O SVG traz uma instrução de processamento (como uma folha de estilo externa). Envie um SVG simples.");
                    case XmlNodeType.Text or XmlNodeType.CDATA when TextoPerigoso(leitor.Value):
                        throw ImagemInvalida("O SVG traz um estilo com endereço externo ou código. Envie um SVG simples.");
                    case XmlNodeType.Element:
                    {
                        if (raiz)
                        {
                            if (!string.Equals(leitor.LocalName, "svg", StringComparison.Ordinal))
                                throw ImagemInvalida("O arquivo não é um SVG (a raiz não é <svg>).");
                            (largura, altura) = TamanhoDaRaiz(leitor);
                            raiz = false;
                        }
                        if (ElementosProibidos.Contains(leitor.LocalName))
                            throw ImagemInvalida($"O SVG traz o elemento <{leitor.LocalName}>, que não é aceito. Envie um SVG só com o desenho.");
                        if (leitor.HasAttributes)
                            for (var i = 0; i < leitor.AttributeCount; i++)
                            {
                                leitor.MoveToAttribute(i);
                                var nome = leitor.LocalName;
                                var valor = leitor.Value;
                                if (nome.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                                    throw ImagemInvalida("O SVG traz um atributo de evento (on...), que não é aceito. Envie um SVG só com o desenho.");
                                if (nome.Equals("href", StringComparison.OrdinalIgnoreCase) && !EnderecoInterno(valor))
                                    throw ImagemInvalida("O SVG aponta para um endereço externo. Envie um SVG com tudo dentro dele.");
                                if (TextoPerigoso(valor))
                                    throw ImagemInvalida("O SVG traz um estilo com endereço externo ou código. Envie um SVG simples.");
                            }
                        leitor.MoveToElement();
                        break;
                    }
                }
            }
        }
        catch (XmlException)
        {
            throw ImagemInvalida("O SVG não abre (o conteúdo não é um XML válido, ou traz DTD). Confira o arquivo e envie de novo.");
        }
        if (raiz) throw ImagemInvalida("O arquivo não é um SVG (a raiz não é <svg>).");
        return (largura, altura);
    }

    private static (double? Largura, double? Altura) TamanhoDaRaiz(XmlReader leitor)
    {
        var viewBox = leitor.GetAttribute("viewBox");
        if (viewBox != null)
        {
            var partes = viewBox.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (partes.Length == 4
                && double.TryParse(partes[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var l)
                && double.TryParse(partes[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && l > 0 && a > 0)
                return (l, a);
        }
        return (Medida(leitor.GetAttribute("width")), Medida(leitor.GetAttribute("height")));
    }

    private static double? Medida(string? valor)
    {
        if (valor == null) return null;
        var m = Regex.Match(valor.Trim(), @"^([0-9]+(?:\.[0-9]+)?)(px)?$");
        return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0 ? d : null;
    }

    /// <summary>href aceito: só "#..." ou imagem PNG ou JPEG embutida.</summary>
    private static bool EnderecoInterno(string valor)
    {
        var v = SemEspacos(valor);
        return v.StartsWith('#') || v.StartsWith("data:image/png;base64,", StringComparison.Ordinal)
               || v.StartsWith("data:image/jpeg;base64,", StringComparison.Ordinal);
    }

    /// <summary>javascript:, @import, expression() ou url() que não seja "#..." (estilo e atributos).</summary>
    private static bool TextoPerigoso(string valor)
    {
        var v = SemEspacos(valor);
        if (v.Contains("javascript:", StringComparison.Ordinal) || v.Contains("vbscript:", StringComparison.Ordinal)
            || v.Contains("@import", StringComparison.Ordinal) || v.Contains("expression(", StringComparison.Ordinal))
            return true;
        foreach (Match m in Regex.Matches(v, @"url\(([^)]*)\)"))
        {
            var alvo = m.Groups[1].Value.Trim('\'', '"');
            if (!alvo.StartsWith('#')) return true;
        }
        return false;
    }

    private static string SemEspacos(string valor)
    {
        var sb = new StringBuilder(valor.Length);
        foreach (var c in valor)
            if (!char.IsWhiteSpace(c) && !char.IsControl(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static ApiException ImagemInvalida(string mensagem) => new(ErrorCode.PeArquivoInvalido, mensagem);
}
