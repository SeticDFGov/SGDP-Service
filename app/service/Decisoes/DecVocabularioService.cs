using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Decisoes;

namespace service.Decisoes;

/// <summary>
/// Vocabulário controlado (as cinco listas). Referência por id: renomear vale em todo lugar;
/// item em uso não se apaga, desativa (some das sugestões da IA e dos filtros da página
/// pública, e continua nos documentos e processos que o usam).
/// </summary>
public class DecVocabularioService
{
    public const int TamanhoNome = 120;
    public const int TamanhoDescricao = 500;

    private readonly AppDbContext _context;

    public DecVocabularioService(AppDbContext context)
    {
        _context = context;
    }

    public static string ListaValida(string? lista)
    {
        var l = (lista ?? string.Empty).Trim().ToLowerInvariant();
        if (!DecDominios.Lista.Todas.Contains(l))
            throw new ApiException(ErrorCode.DecNaoEncontrado,
                "Lista do vocabulário inexistente. Use tecnologias, temas, tipos, desfechos ou emissores.");
        return l;
    }

    /// <summary>Itens ativos de todas as listas (vão no pedido à IA e na validação da resposta).</summary>
    public Task<List<DecVocabulario>> AtivosAsync(CancellationToken ct = default) =>
        _context.DecVocabulario.AsNoTracking().Where(v => v.Ativo).OrderBy(v => v.Ordem).ThenBy(v => v.Id).ToListAsync(ct);

    public async Task<DecVocabularioResponse> ObterAsync()
    {
        var itens = await _context.DecVocabulario.AsNoTracking().OrderBy(v => v.Ordem).ThenBy(v => v.Id).ToListAsync();
        var emUso = await EmUsoAsync();
        List<DecVocabularioItem> De(string lista) => itens.Where(i => i.Lista == lista).Select(i => Mapear(i, emUso.Contains(i.Id))).ToList();
        return new DecVocabularioResponse
        {
            Tecnologias = De(DecDominios.Lista.Tecnologias),
            Temas = De(DecDominios.Lista.Temas),
            Tipos = De(DecDominios.Lista.Tipos),
            Desfechos = De(DecDominios.Lista.Desfechos),
            Emissores = De(DecDominios.Lista.Emissores)
        };
    }

    /// <summary>Ids em uso: tecnologias e temas de processos, tipos e desfechos de documentos, emissores de processos.</summary>
    private async Task<HashSet<long>> EmUsoAsync(long? apenas = null)
    {
        var usados = new HashSet<long>();
        var termos = _context.DecProcessoTermos.Select(t => t.TermoId);
        var desfechos = _context.DecDocumentoDesfechos.Select(d => d.TermoId);
        var tipos = _context.DecDocumentos.Where(d => d.TipoId != null).Select(d => d.TipoId!.Value);
        var emissores = _context.DecProcessos.Select(p => p.EmissorId);
        if (apenas != null)
        {
            var id = apenas.Value;
            termos = termos.Where(t => t == id);
            desfechos = desfechos.Where(t => t == id);
            tipos = tipos.Where(t => t == id);
            emissores = emissores.Where(t => t == id);
        }
        usados.UnionWith(await termos.Distinct().ToListAsync());
        usados.UnionWith(await desfechos.Distinct().ToListAsync());
        usados.UnionWith(await tipos.Distinct().ToListAsync());
        usados.UnionWith(await emissores.Distinct().ToListAsync());
        return usados;
    }

    public async Task<DecVocabularioItem> CriarAsync(string lista, DecVocabularioForm form)
    {
        lista = ListaValida(lista);
        var nome = NomeValido(form.Nome);
        var normalizado = DecTexto.Normalizar(nome);
        await GarantirNomeLivreAsync(lista, normalizado, null);

        var item = new DecVocabulario
        {
            Lista = lista,
            Nome = nome,
            NomeNormalizado = normalizado,
            Descricao = DecDominios.Lista.TemDescricao(lista) ? DescricaoValida(form.Descricao) : null,
            Ativo = form.Ativo ?? true,
            Ordem = form.Ordem ?? (await _context.DecVocabulario.Where(v => v.Lista == lista).MaxAsync(v => (int?)v.Ordem) ?? 0) + 1
        };

        if (lista == DecDominios.Lista.Desfechos)
        {
            if (form.Categoria == null || form.ContaComoSuspensao == null)
                throw new ApiException(ErrorCode.DecDadosInvalidos,
                    "Informe a categoria (suspensao, favoravel, providencia ou neutro) e se o desfecho conta como suspensão de certame.");
            item.Categoria = CategoriaValida(form.Categoria);
            item.ContaComoSuspensao = form.ContaComoSuspensao;
        }

        _context.DecVocabulario.Add(item);
        await _context.SaveChangesAsync();
        return Mapear(item, false);
    }

    public async Task<DecVocabularioItem> AtualizarAsync(string lista, long id, DecVocabularioForm form)
    {
        lista = ListaValida(lista);
        var item = await _context.DecVocabulario.FirstOrDefaultAsync(v => v.Id == id && v.Lista == lista)
            ?? throw new ApiException(ErrorCode.DecNaoEncontrado, "Item do vocabulário não encontrado.");

        var nome = NomeValido(form.Nome);
        var normalizado = DecTexto.Normalizar(nome);
        await GarantirNomeLivreAsync(lista, normalizado, id);
        item.Nome = nome;
        item.NomeNormalizado = normalizado;
        if (DecDominios.Lista.TemDescricao(lista)) item.Descricao = DescricaoValida(form.Descricao);
        if (form.Ordem != null) item.Ordem = form.Ordem.Value;
        if (form.Ativo != null) item.Ativo = form.Ativo.Value;
        if (lista == DecDominios.Lista.Desfechos)
        {
            if (form.Categoria != null) item.Categoria = CategoriaValida(form.Categoria);
            if (form.ContaComoSuspensao != null) item.ContaComoSuspensao = form.ContaComoSuspensao;
        }

        await _context.SaveChangesAsync();
        return Mapear(item, (await EmUsoAsync(id)).Contains(id));
    }

    public async Task ExcluirAsync(string lista, long id)
    {
        lista = ListaValida(lista);
        var item = await _context.DecVocabulario.FirstOrDefaultAsync(v => v.Id == id && v.Lista == lista)
            ?? throw new ApiException(ErrorCode.DecNaoEncontrado, "Item do vocabulário não encontrado.");
        if ((await EmUsoAsync(id)).Contains(id))
            throw new ApiException(ErrorCode.DecEmUso,
                $"\"{item.Nome}\" está em uso e não pode ser apagado. Desative o item: ele some das sugestões e dos filtros novos.");
        _context.DecVocabulario.Remove(item);
        await _context.SaveChangesAsync();
    }

    private async Task GarantirNomeLivreAsync(string lista, string normalizado, long? id)
    {
        if (await _context.DecVocabulario.AnyAsync(v => v.Lista == lista && v.NomeNormalizado == normalizado && v.Id != id))
            throw new ApiException(ErrorCode.DecNomeRepetido, "Já existe um item com esse nome nesta lista.");
    }

    private static string NomeValido(string? nome)
    {
        var n = string.Join(' ', (nome ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (n.Length == 0) throw new ApiException(ErrorCode.DecDadosInvalidos, "Informe o nome.");
        if (n.Length > TamanhoNome) throw new ApiException(ErrorCode.DecDadosInvalidos, $"O nome tem até {TamanhoNome} caracteres.");
        return n;
    }

    private static string? DescricaoValida(string? descricao)
    {
        var d = string.IsNullOrWhiteSpace(descricao) ? null : descricao.Trim();
        if (d?.Length > TamanhoDescricao)
            throw new ApiException(ErrorCode.DecDadosInvalidos, $"A descrição tem até {TamanhoDescricao} caracteres.");
        return d;
    }

    private static string CategoriaValida(string categoria)
    {
        var c = categoria.Trim().ToLowerInvariant();
        if (!DecDominios.Categoria.Todas.Contains(c))
            throw new ApiException(ErrorCode.DecDadosInvalidos, "Categoria inválida. Use suspensao, favoravel, providencia ou neutro.");
        return c;
    }

    public static DecVocabularioItem Mapear(DecVocabulario v, bool emUso) => new()
    {
        Id = v.Id,
        Nome = v.Nome,
        Descricao = v.Descricao,
        Ordem = v.Ordem,
        Ativo = v.Ativo,
        EmUso = emUso,
        Categoria = v.Categoria,
        ContaComoSuspensao = v.ContaComoSuspensao
    };
}
