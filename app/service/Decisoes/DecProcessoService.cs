using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Decisoes;

namespace service.Decisoes;

/// <summary>
/// Processos do módulo (agrupam os documentos). Número único (comparado sem espaços e sem
/// caixa). Sem ligação com a Supervisão Contínua nem com os órgãos do PGIA.
/// </summary>
public class DecProcessoService
{
    /// <summary>O maior valor que a coluna numeric(18,2) guarda.</summary>
    public const decimal ValorMaximo = 9_999_999_999_999_999.99m;

    private static readonly System.Globalization.CultureInfo Brasil = System.Globalization.CultureInfo.GetCultureInfo("pt-BR");

    private readonly AppDbContext _context;

    public DecProcessoService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<DecProcessoResponse>> ListarAsync(string? busca)
    {
        var processos = await _context.DecProcessos.AsNoTracking()
            .Include(p => p.Emissor)
            .Include(p => p.Termos).ThenInclude(t => t.Termo)
            .ToListAsync();

        // Busca sem caixa e sem acento, em memória (o acervo tem dezenas de processos)
        var chave = DecTexto.Normalizar(busca);
        if (chave.Length > 0)
            processos = processos.Where(p =>
                DecTexto.Normalizar($"{p.Numero} {p.OrgaoSigla} {p.OrgaoNome} {p.Objeto}").Contains(chave)
                || DecTexto.NormalizarNumero(p.Numero).Contains(DecTexto.NormalizarNumero(busca))).ToList();

        var estatisticas = await EstatisticasAsync(processos.Select(p => p.Id).ToList());
        return processos
            .Select(p => Mapear(p, estatisticas.GetValueOrDefault(p.Id)))
            .OrderByDescending(p => p.UltimaData ?? DateOnly.MinValue)
            .ThenByDescending(p => p.AlteradoEm)
            .ToList();
    }

    public async Task<DecProcessoDetalhe> ObterAsync(long id)
    {
        var processo = await CarregarAsync(id, rastrear: false);
        var estatisticas = await EstatisticasAsync(new List<long> { id });
        var documentos = await _context.DecDocumentos.AsNoTracking()
            .Include(d => d.Tipo)
            .Where(d => d.ProcessoId == id)
            .OrderBy(d => d.Data == null).ThenBy(d => d.Data).ThenBy(d => d.Id)
            .ToListAsync();
        return new DecProcessoDetalhe
        {
            Processo = Mapear(processo, estatisticas.GetValueOrDefault(id)),
            Documentos = documentos.Select(d => DecMapa.Resumo(d, processo)).ToList()
        };
    }

    public async Task<DecProcessoResponse> CriarAsync(DecProcessoForm form, string email)
    {
        var processo = await NovoAsync(form, email);
        await _context.SaveChangesAsync();
        return (await ObterAsync(processo.Id)).Processo;
    }

    /// <summary>Monta e acrescenta ao contexto, sem gravar (a conferência grava junto com o documento).</summary>
    public async Task<DecProcesso> NovoAsync(DecProcessoForm form, string email)
    {
        var agora = DateTime.UtcNow;
        var processo = new DecProcesso { CriadoEm = agora, CriadoPor = email };
        await AplicarAsync(processo, form, email, agora);
        _context.DecProcessos.Add(processo);
        return processo;
    }

    public async Task<DecProcessoResponse> AtualizarAsync(long id, DecProcessoForm form, string email)
    {
        var processo = await CarregarAsync(id, rastrear: true);
        await AplicarAsync(processo, form, email, DateTime.UtcNow);
        await _context.SaveChangesAsync();
        return (await ObterAsync(id)).Processo;
    }

    public async Task ExcluirAsync(long id)
    {
        var processo = await CarregarAsync(id, rastrear: true);
        if (await _context.DecDocumentos.AnyAsync(d => d.ProcessoId == id))
            throw new ApiException(ErrorCode.DecEmUso,
                "O processo tem documentos ligados. Ligue os documentos a outro processo ou exclua-os antes.");
        _context.DecProcessos.Remove(processo);
        await _context.SaveChangesAsync();
    }

    private async Task<DecProcesso> CarregarAsync(long id, bool rastrear)
    {
        var consulta = _context.DecProcessos.Include(p => p.Emissor).Include(p => p.Termos).ThenInclude(t => t.Termo).AsQueryable();
        if (!rastrear) consulta = consulta.AsNoTracking();
        return await consulta.FirstOrDefaultAsync(p => p.Id == id)
            ?? throw new ApiException(ErrorCode.DecNaoEncontrado, "Processo não encontrado.");
    }

    private async Task AplicarAsync(DecProcesso processo, DecProcessoForm form, string email, DateTime agora)
    {
        var numero = Obrigatorio(form.Numero, 40, "o número do processo");
        var normalizado = DecTexto.NormalizarNumero(numero);
        if (await _context.DecProcessos.AnyAsync(p => p.NumeroNormalizado == normalizado && p.Id != processo.Id))
            throw new ApiException(ErrorCode.DecNomeRepetido, $"Já existe um processo com o número {numero}.");

        if (form.EmissorId == null)
            throw new ApiException(ErrorCode.DecDadosInvalidos, "Escolha o emissor.");
        await GarantirTermosAsync(new[] { form.EmissorId.Value }, DecDominios.Lista.Emissores, "emissor");

        var tecnologias = (form.TecnologiaIds ?? new List<long>()).Distinct().ToList();
        var temas = (form.TemaIds ?? new List<long>()).Distinct().ToList();
        await GarantirTermosAsync(tecnologias, DecDominios.Lista.Tecnologias, "tecnologia");
        await GarantirTermosAsync(temas, DecDominios.Lista.Temas, "tema");

        var valor = form.ValorEstimado == null ? (decimal?)null : Math.Round(form.ValorEstimado.Value, 2);
        if (valor < 0)
            throw new ApiException(ErrorCode.DecDadosInvalidos, "O valor estimado não pode ser negativo.");
        if (valor > ValorMaximo)
            throw new ApiException(ErrorCode.DecDadosInvalidos, $"O valor estimado vai até R$ {ValorMaximo.ToString("N2", Brasil)}.");

        processo.Numero = numero;
        processo.NumeroNormalizado = normalizado;
        processo.EmissorId = form.EmissorId.Value;
        processo.OrgaoSigla = Obrigatorio(form.OrgaoSigla, 40, "a sigla do órgão");
        processo.OrgaoNome = Opcional(form.OrgaoNome, 200, "O nome do órgão");
        processo.Licitacao = Opcional(form.Licitacao, 200, "A licitação");
        processo.Modalidade = Opcional(form.Modalidade, 200, "A modalidade");
        processo.Objeto = Obrigatorio(form.Objeto, 1000, "o objeto");
        processo.ValorEstimado = valor;
        processo.Relator = Opcional(form.Relator, 200, "O relator");
        processo.Situacao = Opcional(form.Situacao, 1000, "A situação");
        processo.AlteradoEm = agora;
        processo.AlteradoPor = email;
        DefinirTermos(processo, tecnologias.Concat(temas).ToList());
    }

    /// <summary>Troca as tecnologias e os temas (a ordem da lista vale).</summary>
    public static void DefinirTermos(DecProcesso processo, List<long> ids)
    {
        processo.Termos.RemoveAll(t => !ids.Contains(t.TermoId));
        for (var i = 0; i < ids.Count; i++)
        {
            var existente = processo.Termos.FirstOrDefault(t => t.TermoId == ids[i]);
            if (existente == null) processo.Termos.Add(new DecProcessoTermo { ProcessoId = processo.Id, TermoId = ids[i], Ordem = i });
            else existente.Ordem = i;
        }
    }

    /// <summary>Os ids existem e são da lista certa (inativo vale: continua onde já estava).</summary>
    public async Task GarantirTermosAsync(IEnumerable<long> ids, string lista, string rotulo)
    {
        var lidos = ids.Distinct().ToList();
        if (lidos.Count == 0) return;
        var achados = await _context.DecVocabulario.CountAsync(v => lidos.Contains(v.Id) && v.Lista == lista);
        if (achados != lidos.Count)
            throw new ApiException(ErrorCode.DecDadosInvalidos, $"Há {rotulo} fora do vocabulário. Atualize a tela e escolha de novo.");
    }

    private static string Obrigatorio(string? valor, int limite, string nome)
    {
        var v = valor?.Trim();
        if (string.IsNullOrEmpty(v)) throw new ApiException(ErrorCode.DecDadosInvalidos, $"Informe {nome}.");
        if (v.Length > limite) throw new ApiException(ErrorCode.DecDadosInvalidos, $"Use até {limite} caracteres em {nome}.");
        return v;
    }

    private static string? Opcional(string? valor, int limite, string nome)
    {
        var v = string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
        if (v?.Length > limite) throw new ApiException(ErrorCode.DecDadosInvalidos, $"{nome} tem até {limite} caracteres.");
        return v;
    }

    private sealed record Estatistica(int Total, int Publicados, DateOnly? UltimaData);

    private async Task<Dictionary<long, Estatistica>> EstatisticasAsync(List<long> ids)
    {
        var linhas = await _context.DecDocumentos.AsNoTracking()
            .Where(d => d.ProcessoId != null && ids.Contains(d.ProcessoId.Value))
            .Select(d => new { d.ProcessoId, d.Situacao, d.Data })
            .ToListAsync();
        return linhas.GroupBy(l => l.ProcessoId!.Value).ToDictionary(g => g.Key, g => new Estatistica(
            g.Count(),
            g.Count(l => l.Situacao == DecDominios.Situacao.Publicado),
            g.Max(l => l.Data)));
    }

    private static DecProcessoResponse Mapear(DecProcesso p, Estatistica? e)
    {
        var termos = p.Termos.OrderBy(t => t.Ordem).ToList();
        var tecnologias = termos.Where(t => t.Termo?.Lista == DecDominios.Lista.Tecnologias).ToList();
        var temas = termos.Where(t => t.Termo?.Lista == DecDominios.Lista.Temas).ToList();
        return new DecProcessoResponse
        {
            Id = p.Id,
            Numero = p.Numero,
            EmissorId = p.EmissorId,
            Emissor = p.Emissor?.Nome ?? string.Empty,
            OrgaoSigla = p.OrgaoSigla,
            OrgaoNome = p.OrgaoNome,
            Licitacao = p.Licitacao,
            Modalidade = p.Modalidade,
            Objeto = p.Objeto,
            ValorEstimado = p.ValorEstimado,
            Relator = p.Relator,
            Situacao = p.Situacao,
            TecnologiaIds = tecnologias.Select(t => t.TermoId).ToList(),
            TemaIds = temas.Select(t => t.TermoId).ToList(),
            Tecnologias = tecnologias.Select(t => t.Termo!.Nome).ToList(),
            Temas = temas.Select(t => t.Termo!.Nome).ToList(),
            TotalDocumentos = e?.Total ?? 0,
            DocumentosPublicados = e?.Publicados ?? 0,
            UltimaData = e?.UltimaData,
            CriadoEm = p.CriadoEm,
            AlteradoEm = p.AlteradoEm
        };
    }
}
