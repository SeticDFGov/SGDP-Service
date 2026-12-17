using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using api.Planejamento;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Planejamento;
using service.Interface;

namespace service.Planejamento;

/// <summary>
/// Os fluxos do guia como modelo e a cópia do órgão (E6):
/// <list type="bullet">
/// <item>Modelo: os fluxos do guia (figuras 4 a 22), semeados pelo carregador; o administrador
/// do módulo (e o admin geral) muda o nome e a definição, com histórico; todo papel lê.</item>
/// <item>Desde a segunda rodada da SBGP (2026-12-17), o órgão não edita mais os fluxos: cada fluxo do
/// PDTIC é o desenho do modelo (com os nomes do dicionário do órgão) e o órgão pode enviar uma imagem
/// própria no lugar dele (<see cref="EnviarImagemAsync"/>, em PeFluxoFiguras.cs). As cópias que o
/// órgão gravou antes (pe_fluxo) ficam no banco, sem uso.</item>
/// <item>Desenho: <see cref="PeFluxoDesenho"/>, com os nomes do dicionário do órgão (ou os
/// padrão, no modelo).</item>
/// <item>Geometria (E9): o mesmo desenho como dados, para o editor visual. O SVG e a geometria
/// de um fluxo saem da mesma chamada do layout (o SVG é escrito a partir da geometria), então
/// a tela e o PDF não divergem. A geometria de uma definição ainda não gravada não recusa a
/// definição incompleta: desenha o que dá e devolve os problemas em Erros (400 só quando a
/// definição é ilegível).</item>
/// </list>
/// Nada aqui está no caminho de cada requisição: só as actions dos fluxos e do documento leem
/// as tabelas pe_fluxo_modelo e pe_fluxo.
/// </summary>
public partial class PeFluxoService : IPeFluxoService
{
    public const string TipoSvg = "image/svg+xml";

    /// <summary>O nome do fluxo (e o título do desenho) tem até 200 caracteres.</summary>
    public const int MaximoNomeFluxo = 200;

    private const string NomeLongo = "O nome do fluxo passa de 200 caracteres.";

    private readonly AppDbContext _context;
    private readonly IPeRegistroService _registros;
    private readonly IPePermissionService _permissoes;

    public PeFluxoService(AppDbContext context, IPeRegistroService registros, IPePermissionService permissoes)
    {
        _context = context;
        _registros = registros;
        _permissoes = permissoes;
    }

    // ── Modelos ─────────────────────────────────────────────────────────────

    public async Task<List<PeFluxoModeloResponse>> ModelosAsync(PeUserContext ctx)
    {
        if (!_permissoes.PodeLerModelo(ctx)) throw SemPapel();
        var modelos = await _context.PeFluxosModelo.AsNoTracking().OrderBy(m => m.Ordem).ThenBy(m => m.Id).ToListAsync();
        if (modelos.Count == 0 && await AindaNaoCarregadosAsync(_context)) throw Indisponivel();
        var nomes = await PeNomes.CarregarAsync(_context, modelos.Select(m => m.AlteradoPor));
        return modelos.Select(m => Modelo(m, nomes)).ToList();
    }

    public async Task<PeFluxoModeloResponse> SalvarModeloAsync(string chave, PeFluxoSalvarDTO dto, PeUserContext ctx)
    {
        if (!_permissoes.PodeConfigurarModelo(ctx))
            throw new ApiException(ErrorCode.PeSemPermissao, "Só o administrador do módulo altera os fluxos do guia.");
        var modelo = await ModeloAsync(_context, chave, rastrear: true);
        var definicao = await LerValidaAsync(dto.Definicao, async () => PeFluxoNomes.Mapa(null, await CamposDoDicionarioAsync(_context)));
        var nome = NomeInformado(dto.Nome, modelo.Nome, modelo.Nome);
        var json = PeFluxoDefinicaoLeitor.ParaJson(definicao);
        if (nome == modelo.Nome && Canonico(json) == Canonico(modelo.Definicao))
            return Modelo(modelo, await PeNomes.CarregarAsync(_context, new[] { modelo.AlteradoPor }));

        var agora = DateTime.UtcNow;
        var antes = Retrato(modelo.Nome, modelo.Definicao);
        modelo.Nome = nome;
        modelo.Definicao = json;
        modelo.AlteradoEm = agora;
        modelo.AlteradoPor = ctx.Email;
        _context.PeModeloHistorico.Add(new PeModeloHistorico
        {
            Entidade = PeDominios.EntidadeHistorico.FluxoModelo,
            EntidadeId = modelo.Id,
            Acao = PeDominios.AcaoHistorico.Alteracao,
            Antes = antes,
            Depois = Retrato(modelo.Nome, modelo.Definicao),
            AlteradoEm = agora,
            AlteradoPor = ctx.Email
        });
        await _context.SaveChangesAsync();
        return Modelo(modelo, await PeNomes.CarregarAsync(_context, new[] { modelo.AlteradoPor }));
    }

    public async Task<string> SvgDoModeloAsync(string chave, PeUserContext ctx) =>
        (await DesenhoDoModeloAsync(chave, ctx)).Desenho.Svg;

    public async Task<PeFluxoGeometria> GeometriaDoModeloAsync(string chave, PeUserContext ctx)
    {
        var (desenho, definicao) = await DesenhoDoModeloAsync(chave, ctx);
        return ComOsErrosDaGuardada(desenho.Geometria, definicao);
    }

    /// <summary>O desenho do modelo com os nomes padrão (a fonte do SVG e da geometria).</summary>
    private async Task<(PeFluxoDesenho Desenho, string Definicao)> DesenhoDoModeloAsync(string chave, PeUserContext ctx)
    {
        if (!_permissoes.PodeLerModelo(ctx)) throw SemPapel();
        var modelo = await ModeloAsync(_context, chave);
        var campos = await CamposDoDicionarioAsync(_context);
        var desenho = PeFluxoDesenho.Desenhar(PeFluxoDefinicaoLeitor.DoBanco(modelo.Definicao), modelo.Nome, PeFluxoNomes.Mapa(null, campos));
        return (desenho, modelo.Definicao);
    }

    // ── Cópia do órgão ──────────────────────────────────────────────────────

    public async Task<List<PeFluxoResumoResponse>> DoPdticAsync(long pdticId, PeUserContext ctx)
    {
        var pdtic = await PePdticService.LerAsync(_context, _permissoes, pdticId, ctx);
        var modelos = await _context.PeFluxosModelo.AsNoTracking().OrderBy(m => m.Ordem).ThenBy(m => m.Id).ToListAsync();
        if (modelos.Count == 0 && await AindaNaoCarregadosAsync(_context)) throw Indisponivel();
        var imagens = await ImagensDoOrgaoAsync(_context, pdtic.Id);
        var nomes = await PeNomes.CarregarAsync(_context, imagens.Values.Select(i => i.EnviadaPor));
        return modelos.Select(m => Resumo(m, imagens.GetValueOrDefault(m.Chave), nomes)).ToList();
    }

    public async Task<PeFluxoResponse> ObterAsync(long pdticId, string chave, PeUserContext ctx)
    {
        var pdtic = await PePdticService.LerAsync(_context, _permissoes, pdticId, ctx);
        var modelo = await ModeloAsync(_context, chave);
        return await RespostaAsync(pdtic, modelo, ctx);
    }

    public async Task<string> SvgAsync(long pdticId, string chave, PeUserContext ctx) =>
        (await DesenhoDoPdticAsync(pdticId, chave, ctx)).Desenho.Svg;

    /// <summary>
    /// O desenho do fluxo do PDTIC: o do modelo, com os nomes do dicionário do órgão (desde a segunda
    /// rodada da SBGP, a cópia que o órgão gravou antes não vale mais).
    /// </summary>
    private async Task<(PeFluxoDesenho Desenho, string Definicao)> DesenhoDoPdticAsync(long pdticId, string chave, PeUserContext ctx)
    {
        var pdtic = await PePdticService.LerAsync(_context, _permissoes, pdticId, ctx);
        var modelo = await ModeloAsync(_context, chave);
        var (mapa, _) = await NomesDoOrgaoAsync(pdtic);
        var desenho = PeFluxoDesenho.Desenhar(PeFluxoDefinicaoLeitor.DoBanco(modelo.Definicao), modelo.Nome, mapa);
        return (desenho, modelo.Definicao);
    }

    // ── Prévia do editor ────────────────────────────────────────────────────

    public async Task<string> DesenhoAsync(PeFluxoDesenhoDTO dto, PeUserContext ctx)
    {
        if (!_permissoes.PodeLerModelo(ctx)) throw SemPapel();
        var definicao = PeFluxoDefinicaoLeitor.LerValida(dto.Definicao);
        var titulo = TituloDaPrevia(dto.Nome);
        var mapa = await MapaAsync(dto.PdticId, ctx);
        return PeFluxoDesenho.Desenhar(definicao, titulo, mapa).Svg;
    }

    /// <summary>
    /// A geometria de uma definição ainda não gravada (o editor visual pede a cada mudança). Não
    /// recusa a definição incompleta: o layout posiciona tudo (o elemento solto vai para o fim da
    /// raia dele, a ligação para o que não existe fica de fora) e os problemas vêm em Erros, com
    /// os textos da validação da E6. 400 só para a definição ilegível (fora do contrato ou além
    /// dos limites). Não grava nada.
    /// </summary>
    public async Task<PeFluxoGeometria> GeometriaAsync(PeFluxoDesenhoDTO dto, PeUserContext ctx)
    {
        if (!_permissoes.PodeLerModelo(ctx)) throw SemPapel();
        var lida = PeFluxoDefinicaoLeitor.Ler(dto.Definicao);
        var ilegiveis = lida.Ilegiveis.ToList();
        if (NomeDaPreviaLongo(dto.Nome)) ilegiveis.Add(NomeLongo);
        if (ilegiveis.Count > 0 || lida.Definicao == null)
            throw new PeFluxoInvalidoException(ilegiveis.Count > 0 ? ilegiveis : new List<string> { "Envie a definição do fluxo." });
        var mapa = await MapaAsync(dto.PdticId, ctx);
        var geometria = PeFluxoDesenho.Desenhar(lida.Definicao, dto.Nome, mapa).Geometria;
        // Os problemas com os nomes do desenho (o marcador sai como o desenho mostra; F1, D11)
        geometria.Erros = lida.Erros.Count == 0 ? lida.Erros : PeFluxoDefinicaoLeitor.Ler(dto.Definicao, mapa).Erros;
        return geometria;
    }

    public Task<PeFluxoValidacaoResponse> ValidarAsync(PeFluxoDesenhoDTO dto, PeUserContext ctx)
    {
        if (!_permissoes.PodeLerModelo(ctx)) throw SemPapel();
        var resultado = PeFluxoDefinicaoLeitor.Ler(dto.Definicao);
        return Task.FromResult(new PeFluxoValidacaoResponse
        {
            Valida = resultado.Valida,
            Erros = resultado.Erros,
            Definicao = resultado.Valida ? resultado.Definicao : null
        });
    }

    public async Task<List<PeFluxoNomeResponse>> NomesAsync(long? pdticId, PeUserContext ctx)
    {
        if (!_permissoes.PodeLerModelo(ctx)) throw SemPapel();
        if (pdticId is long id)
        {
            var pdtic = await PePdticService.LerAsync(_context, _permissoes, id, ctx);
            var (mapa, campos) = await NomesDoOrgaoAsync(pdtic);
            return PeFluxoNomes.Resposta(mapa, campos);
        }
        var doModelo = await CamposDoDicionarioAsync(_context);
        return PeFluxoNomes.Resposta(PeFluxoNomes.Mapa(null, doModelo), doModelo);
    }

    // ── Documento (E5): o desenho do bloco de fluxo ─────────────────────────

    /// <summary>
    /// O desenho de um fluxo para o documento: o nome com a figura, o SVG, o tamanho e a descrição. Desde a
    /// segunda rodada da SBGP, com a imagem que o órgão enviou (Imagem; Personalizado = tem imagem): o
    /// documento a mostra no lugar do desenho do sistema.
    /// </summary>
    public sealed record ParaDocumento(string Nome, string Svg, double Largura, double Altura, bool Personalizado, List<string> Descricao,
        ImagemDoFluxo? Imagem = null);

    /// <summary>
    /// Os desenhos dos fluxos que o documento de um PDTIC mostra (a cópia do órgão ou o modelo),
    /// com os nomes do dicionário (os marcadores do documento; sem valor, o nome padrão).
    /// </summary>
    public static async Task<Dictionary<string, ParaDocumento>> ParaDocumentoAsync(AppDbContext context, long pdticId,
        IReadOnlyCollection<string> chaves, IReadOnlyDictionary<string, string?> marcadores, IEnumerable<PeCampo> camposDoDicionario)
    {
        var saida = new Dictionary<string, ParaDocumento>();
        if (chaves.Count == 0) return saida;
        var modelos = await context.PeFluxosModelo.AsNoTracking().Where(m => chaves.Contains(m.Chave)).ToListAsync();
        if (modelos.Count == 0) return saida;
        var imagens = await ImagensDoOrgaoAsync(context, pdticId, comConteudo: true);
        var mapa = PeFluxoNomes.Mapa(marcadores, camposDoDicionario);
        foreach (var modelo in modelos)
        {
            var imagem = imagens.GetValueOrDefault(modelo.Chave);
            var desenho = PeFluxoDesenho.Desenhar(PeFluxoDefinicaoLeitor.DoBanco(modelo.Definicao), modelo.Nome, mapa);
            var legenda = PeFluxoDesenho.ResolverNome(modelo.Nome, mapa);
            if (!string.IsNullOrWhiteSpace(modelo.FiguraGuia))
                legenda += imagem != null
                    ? $" (adaptado da {modelo.FiguraGuia.Trim().ToLower(CultureInfo.GetCultureInfo("pt-BR"))} do guia)"
                    : $" ({modelo.FiguraGuia.Trim().ToLower(CultureInfo.GetCultureInfo("pt-BR"))} do guia)";
            saida[modelo.Chave] = new ParaDocumento(legenda, desenho.Svg, desenho.Largura, desenho.Altura, imagem != null, desenho.Descricao, imagem);
        }
        return saida;
    }

    /// <summary>Os campos de texto do dicionário de nomes (os que o administrador criou entram como nome).</summary>
    public static List<PeCampo> CamposDoDicionario(PeModeloDados dados)
    {
        var secao = dados.SecaoPorChave(PeDominios.DicionarioNomes.Secao);
        return secao == null ? new List<PeCampo>() : dados.CamposDaSecao(secao.Id, incluirExcluidos: false).ToList();
    }

    // ── Apoio ───────────────────────────────────────────────────────────────

    private async Task<PeFluxoResponse> RespostaAsync(PePdtic pdtic, PeFluxoModelo modelo, PeUserContext ctx)
    {
        var imagem = (await ImagensDoOrgaoAsync(_context, pdtic.Id)).GetValueOrDefault(modelo.Chave);
        var nomes = await PeNomes.CarregarAsync(_context, new[] { imagem?.EnviadaPor });
        return new PeFluxoResponse
        {
            Chave = modelo.Chave,
            Nome = modelo.Nome,
            FiguraGuia = modelo.FiguraGuia,
            Definicao = PeFluxoDefinicaoLeitor.DoBanco(modelo.Definicao),
            Personalizado = imagem != null,
            ModeloMudou = false,
            PodeEditar = await PodeTrocarImagemAsync(pdtic, ctx),
            AlteradoEm = imagem?.EnviadaEm,
            AlteradoPor = imagem?.EnviadaPor,
            AlteradoPorNome = nomes.De(imagem?.EnviadaPor),
            Imagem = Imagem(imagem, nomes)
        };
    }

    private static PeFluxoModeloResponse Modelo(PeFluxoModelo m, PeNomes nomes) => new()
    {
        Chave = m.Chave,
        Nome = m.Nome,
        FiguraGuia = m.FiguraGuia,
        Ordem = m.Ordem,
        Definicao = PeFluxoDefinicaoLeitor.DoBanco(m.Definicao),
        AlteradoEm = m.AlteradoEm,
        AlteradoPor = m.AlteradoPor,
        AlteradoPorNome = nomes.De(m.AlteradoPor)
    };

    /// <summary>Gravar um fluxo toca o PDTIC (alterado em e por), com a situação como token de concorrência.</summary>
    private static void Tocar(PePdtic pdtic, PeUserContext ctx, DateTime agora)
    {
        pdtic.AlteradoEm = agora;
        pdtic.AlteradoPor = ctx.Email;
    }

    /// <summary>O modelo pela chave; sem ele, 404 (ou 409, antes de o carregador trazer os fluxos).</summary>
    internal static async Task<PeFluxoModelo> ModeloAsync(AppDbContext context, string chave, bool rastrear = false)
    {
        var texto = (chave ?? string.Empty).Trim();
        var consulta = rastrear ? context.PeFluxosModelo : context.PeFluxosModelo.AsNoTracking();
        var modelo = await consulta.FirstOrDefaultAsync(m => m.Chave == texto);
        if (modelo != null) return modelo;
        if (await AindaNaoCarregadosAsync(context)) throw Indisponivel();
        throw new ApiException(ErrorCode.PeFluxoNaoEncontrado, "Fluxo não encontrado. Atualize a tela.");
    }

    /// <summary>A versão do modelo inicial gravada ainda é anterior à que traz os fluxos do guia.</summary>
    private static async Task<bool> AindaNaoCarregadosAsync(AppDbContext context)
    {
        var valor = await context.PeConfiguracoes.AsNoTracking()
            .Where(c => c.Chave == PeConfiguracao.ChaveVersaoModelo)
            .Select(c => c.Valor)
            .FirstOrDefaultAsync();
        return !int.TryParse(valor, NumberStyles.None, CultureInfo.InvariantCulture, out var versao) || versao < PeCarregadorModelo.VersaoDosFluxos;
    }

    private static ApiException Indisponivel() => new(ErrorCode.PeModeloIndisponivel,
        "Os fluxos do guia ainda não foram carregados. Tente de novo em alguns minutos.");

    private static ApiException SemPapel() => new(ErrorCode.PeSemPermissao,
        "Você ainda não tem papel na Governança Estratégica. Fale com o administrador do módulo.");

    private static string NomeInformado(string? informado, string atual, string doModelo)
    {
        if (informado == null) return atual;
        var nome = PeFluxoDefinicaoLeitor.Limpar(informado);
        if (nome.Length == 0) return doModelo;
        if (nome.Length > MaximoNomeFluxo) throw new PeFluxoInvalidoException(new[] { NomeLongo });
        return nome;
    }

    private static bool NomeDaPreviaLongo(string? nome) =>
        nome != null && PeFluxoDefinicaoLeitor.Limpar(nome).Length > MaximoNomeFluxo;

    /// <summary>
    /// O nome do fluxo na prévia (o título do desenho), como veio; com mais de 200 caracteres,
    /// 400 (o nome gigante travaria a quebra das linhas).
    /// </summary>
    private static string? TituloDaPrevia(string? nome) =>
        NomeDaPreviaLongo(nome) ? throw new PeFluxoInvalidoException(new[] { NomeLongo }) : nome;

    /// <summary>
    /// A geometria de uma definição guardada, com os problemas dela pela validação de hoje
    /// (vazio: ela foi conferida quando foi gravada).
    /// </summary>
    private static PeFluxoGeometria ComOsErrosDaGuardada(PeFluxoGeometria geometria, string? definicao)
    {
        try
        {
            using var documento = JsonDocument.Parse(string.IsNullOrWhiteSpace(definicao) ? "null" : definicao);
            geometria.Erros = PeFluxoDefinicaoLeitor.Ler(documento.RootElement).Erros;
        }
        catch (JsonException)
        {
            geometria.Erros = PeFluxoDefinicaoLeitor.Ler(null).Erros;
        }
        return geometria;
    }

    /// <summary>
    /// A definição válida; com problema, 400 com as mensagens nos nomes que o desenho mostra (o
    /// dicionário do órgão ou os nomes padrão; F1, D11). Os nomes só são lidos quando há problema.
    /// </summary>
    private static async Task<PeFluxoDefinicao> LerValidaAsync(JsonElement? json, Func<Task<Dictionary<string, string?>>> nomes)
    {
        var lida = PeFluxoDefinicaoLeitor.Ler(json);
        if (lida.Valida) return lida.Definicao!;
        var erros = lida.Erros.Count > 0 ? PeFluxoDefinicaoLeitor.Ler(json, await nomes()).Erros : lida.Erros;
        throw new PeFluxoInvalidoException(erros.Count > 0 ? erros : new List<string> { "Envie a definição do fluxo." });
    }

    private async Task<Dictionary<string, string?>> MapaAsync(long? pdticId, PeUserContext ctx)
    {
        if (pdticId is long id)
        {
            var pdtic = await PePdticService.LerAsync(_context, _permissoes, id, ctx);
            return (await NomesDoOrgaoAsync(pdtic)).Mapa;
        }
        return PeFluxoNomes.Mapa(null, await CamposDoDicionarioAsync(_context));
    }

    /// <summary>Os nomes do dicionário do órgão (os marcadores do documento, com os nomes padrão onde falta).</summary>
    private async Task<(Dictionary<string, string?> Mapa, List<PeCampo> Campos)> NomesDoOrgaoAsync(PePdtic pdtic)
    {
        var trilha = await PeTrilhaOrgao.CarregarAsync(_context, pdtic.OrgaoId, soAtivo: false);
        var (dicionario, _) = await PeDocumentoService.DicionarioAsync(_registros, pdtic, trilha);
        var marcadores = PeDocumentoService.Marcadores(pdtic, trilha.Orgao, dicionario);
        var campos = CamposDoDicionario(trilha.Dados);
        return (PeFluxoNomes.Mapa(marcadores, campos), campos);
    }

    private static async Task<List<PeCampo>> CamposDoDicionarioAsync(AppDbContext context)
    {
        var secao = await context.PeSecoes.AsNoTracking().FirstOrDefaultAsync(s => s.Chave == PeDominios.DicionarioNomes.Secao);
        return secao == null
            ? new List<PeCampo>()
            : await context.PeCampos.AsNoTracking().Where(c => c.SecaoId == secao.Id && c.ExcluidoEm == null).ToListAsync();
    }

    /// <summary>A definição no JSON canônico, normalizada e numerada (o jsonb reordena as chaves).</summary>
    public static string Canonico(string? definicao) =>
        PeDocMarcadores.Canonico(JsonNode.Parse(PeFluxoDefinicaoLeitor.ParaJson(PeFluxoDefinicaoLeitor.DoBanco(definicao))));

    /// <summary>SHA-256 do modelo (nome e definição canônica): o "modelo mudou" da cópia do órgão.</summary>
    public static string HashDoModelo(PeFluxoModelo modelo) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(modelo.Nome.Trim() + "\n" + Canonico(modelo.Definicao)))).ToLowerInvariant();

    private static string Retrato(string nome, string definicao) =>
        JsonSerializer.Serialize(new { Nome = nome, Definicao = JsonNode.Parse(definicao) }, PeModeloService.JsonHistorico);
}
