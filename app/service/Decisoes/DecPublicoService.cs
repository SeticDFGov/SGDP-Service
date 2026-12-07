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
///
/// Desde 2026-12-07 a página lista as decisões (uma linha por documento de decisão), sem o
/// número do processo, sem o valor estimado e sem o PDF; os documentos que fundamentam a
/// decisão (relatório e voto, informação técnica, ofício) ficam de fora, e o número de processo
/// e o valor em reais escritos nos textos saem trocados (DecTextoPublico).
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
        documentos = documentos.Where(EhDecisao).ToList();

        // Desfecho desativado que algum documento publicado ainda usa entra no fim da lista:
        // a página acha a categoria pelo nome
        var desativadosEmUso = documentos.SelectMany(d => d.Desfechos).Select(x => x.Termo)
            .Where(t => t != null && !t.Ativo).Select(t => t!)
            .GroupBy(t => t.Id).Select(g => g.First())
            .OrderBy(t => t.Ordem).ThenBy(t => t.Id).ToList();

        var ids = documentos.Select(d => d.ProcessoId!.Value).Distinct().ToList();
        var processos = await _context.DecProcessos.AsNoTracking()
            .Include(p => p.Emissor)
            .Include(p => p.Termos).ThenInclude(t => t.Termo)
            .Where(p => ids.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);

        var decisoes = documentos
            .Where(d => processos.ContainsKey(d.ProcessoId!.Value))
            .OrderBy(d => d.Data == null).ThenByDescending(d => d.Data).ThenByDescending(d => d.Id)
            .Select(d => Decisao(d, processos[d.ProcessoId!.Value]))
            .ToList();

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
            Decisoes = decisoes
        };
    }

    /// <summary>Documento de decisão: tipo fora dos que fundamentam (sem tipo também conta).</summary>
    public static bool EhDecisao(DecDocumento d) =>
        d.Tipo == null || !DecDominios.TiposFundamento.Contains(DecTexto.Normalizar(d.Tipo.Nome));

    private static DecDecisaoPublica Decisao(DecDocumento d, DecProcesso p)
    {
        var termos = p.Termos.OrderBy(t => t.Ordem).Where(t => t.Termo != null).ToList();
        return new DecDecisaoPublica
        {
            Id = d.Id,
            Orgao = p.OrgaoSigla,
            OrgaoNome = p.OrgaoNome,
            Emissor = p.Emissor?.Nome ?? string.Empty,
            Objeto = DecTextoPublico.Sanear(p.Objeto) ?? string.Empty,
            Tipo = d.Tipo?.Nome,
            Decisao = DecTextoPublico.Sanear(d.Numero),
            Data = d.Data,
            Resumo = DecTextoPublico.Sanear(d.Resumo),
            Tecnologias = termos.Where(t => t.Termo!.Lista == DecDominios.Lista.Tecnologias).Select(t => t.Termo!.Nome).ToList(),
            Temas = termos.Where(t => t.Termo!.Lista == DecDominios.Lista.Temas).Select(t => t.Termo!.Nome).ToList(),
            Detalhe = DecTextoPublico.Sanear(DecDetalheRegras.Ler(d.Detalhe))
        };
    }
}
