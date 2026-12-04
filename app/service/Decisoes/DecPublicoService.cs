using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Decisoes;

namespace service.Decisoes;

/// <summary>
/// Página pública (anônima): só documentos publicados, só os campos abertos, o vocabulário
/// ativo na ordem (mais, no fim da lista de desfechos, os desativados que algum documento
/// publicado ainda usa). Nada de quem enviou, quem conferiu, texto extraído, resposta da IA ou
/// trecho de sigilo.
/// </summary>
public class DecPublicoService
{
    private readonly AppDbContext _context;

    public DecPublicoService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<DecAcervoPublico> AcervoAsync()
    {
        var vocabulario = await _context.DecVocabulario.AsNoTracking()
            .Where(v => v.Ativo).OrderBy(v => v.Ordem).ThenBy(v => v.Id).ToListAsync();
        List<DecVocabulario> De(string lista) => vocabulario.Where(v => v.Lista == lista).ToList();

        var documentos = await _context.DecDocumentos.AsNoTracking()
            .Include(d => d.Tipo)
            .Include(d => d.Desfechos).ThenInclude(x => x.Termo)
            .Where(d => d.Situacao == DecDominios.Situacao.Publicado && d.ProcessoId != null)
            .ToListAsync();

        // Desfecho desativado que algum documento publicado ainda usa entra no fim da lista:
        // a página acha a categoria (a cor) e o "conta como suspensão" pelo nome
        var desativadosEmUso = documentos.SelectMany(d => d.Desfechos).Select(x => x.Termo)
            .Where(t => t != null && !t.Ativo).Select(t => t!)
            .GroupBy(t => t.Id).Select(g => g.First())
            .OrderBy(t => t.Ordem).ThenBy(t => t.Id).ToList();

        var ids = documentos.Select(d => d.ProcessoId!.Value).Distinct().ToList();
        var processos = await _context.DecProcessos.AsNoTracking()
            .Include(p => p.Emissor)
            .Include(p => p.Termos).ThenInclude(t => t.Termo)
            .Where(p => ids.Contains(p.Id))
            .ToListAsync();

        var porProcesso = documentos.GroupBy(d => d.ProcessoId!.Value).ToDictionary(g => g.Key, g => g
            .OrderBy(d => d.Data == null).ThenBy(d => d.Data).ThenBy(d => d.Id)
            .Select(Documento).ToList());

        var lista = processos.Select(p =>
        {
            var termos = p.Termos.OrderBy(t => t.Ordem).Where(t => t.Termo != null).ToList();
            return new
            {
                Ultima = porProcesso[p.Id].Max(d => d.Data),
                Publico = new DecProcessoPublico
                {
                    Numero = p.Numero,
                    Emissor = p.Emissor?.Nome ?? string.Empty,
                    OrgaoSigla = p.OrgaoSigla,
                    OrgaoNome = p.OrgaoNome,
                    Licitacao = p.Licitacao,
                    Modalidade = p.Modalidade,
                    Objeto = p.Objeto,
                    ValorEstimado = p.ValorEstimado,
                    Relator = p.Relator,
                    Tecnologias = termos.Where(t => t.Termo!.Lista == DecDominios.Lista.Tecnologias).Select(t => t.Termo!.Nome).ToList(),
                    Temas = termos.Where(t => t.Termo!.Lista == DecDominios.Lista.Temas).Select(t => t.Termo!.Nome).ToList(),
                    Situacao = p.Situacao,
                    Documentos = porProcesso[p.Id]
                }
            };
        })
        // Processo com movimento mais recente primeiro
        .OrderByDescending(x => x.Ultima ?? DateOnly.MinValue).ThenBy(x => x.Publico.Numero)
        .Select(x => x.Publico).ToList();

        return new DecAcervoPublico
        {
            Atualizado = await DecDocumentoService.AtualizadoEmAsync(_context),
            Vocabulario = new DecVocabularioPublico
            {
                Tecnologias = De(DecDominios.Lista.Tecnologias).Select(v => new DecTermoPublico { Nome = v.Nome, Descricao = v.Descricao }).ToList(),
                Temas = De(DecDominios.Lista.Temas).Select(v => new DecTermoPublico { Nome = v.Nome, Descricao = v.Descricao }).ToList(),
                Tipos = De(DecDominios.Lista.Tipos).Select(v => v.Nome).ToList(),
                Emissores = De(DecDominios.Lista.Emissores).Select(v => v.Nome).ToList(),
                Desfechos = De(DecDominios.Lista.Desfechos).Concat(desativadosEmUso).Select(v => new DecDesfechoPublico
                {
                    Nome = v.Nome,
                    Categoria = v.Categoria ?? DecDominios.Categoria.Neutro,
                    ContaComoSuspensao = v.ContaComoSuspensao ?? false,
                    Ativo = v.Ativo
                }).ToList()
            },
            Processos = lista
        };
    }

    private static DecDocumentoPublico Documento(DecDocumento d) => new()
    {
        Id = d.Id,
        Tipo = d.Tipo?.Nome,
        Numero = d.Numero,
        Data = d.Data,
        Sessao = d.Sessao,
        Unidade = d.Unidade,
        Desfechos = d.Desfechos.OrderBy(x => x.Ordem).Where(x => x.Termo != null).Select(x => x.Termo!.Nome).ToList(),
        Resumo = d.Resumo,
        Pontos = DecMapa.Lista(d.Pontos),
        NomeArquivo = d.NomeArquivo
    };
}
