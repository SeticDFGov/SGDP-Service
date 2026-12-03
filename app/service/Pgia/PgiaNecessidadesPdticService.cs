using System.Text.Json;
using api.Pgia;
using Microsoft.EntityFrameworkCore;
using Models;
using Models.Pgia;
using Models.Planejamento;
using service.Interface;
using service.Planejamento;

namespace service.Pgia;

/// <summary>
/// Leitura, pelo PGIA, das necessidades do PDTIC do órgão (Governança Estratégica, seção
/// <c>necessidades</c>, registros em <c>pe_registro</c>), para a ligação opcional de um sistema
/// de IA ou de um contrato de IA a uma delas. Só lê: nada aqui grava em tabela <c>pe_</c>, e as
/// rotas de sempre do PGIA não passam por aqui (a ligação gravada é um retrato nas colunas
/// <c>necessidade_pdtic_*</c> das tabelas do PGIA). No intervalo do deploy (código novo antes da
/// migration da Governança), a lista vem vazia com o motivo e a gravação de uma ligação nova
/// responde 409 com corpo.
/// </summary>
public class PgiaNecessidadesPdticService : IPgiaNecessidadesPdticService
{
    private const string CampoDescricao = "descricao";
    private const string CampoPriorizada = "priorizada";

    private const string MensagemIndisponivel =
        "As necessidades do PDTIC estão indisponíveis no momento. Tente de novo em alguns minutos; o cadastro pode ser feito sem a ligação.";

    private readonly AppDbContext _context;

    public PgiaNecessidadesPdticService(AppDbContext context)
    {
        _context = context;
    }

    public async Task<PgiaNecessidadesPdticResponse> ListarAsync(long orgaoId)
    {
        var resposta = new PgiaNecessidadesPdticResponse { OrgaoId = orgaoId };
        try
        {
            var pdtic = await PdticAtualAsync(orgaoId);
            if (pdtic == null)
            {
                resposta.Situacao = PgiaDominios.SituacaoNecessidadesPdtic.SemPdtic;
                resposta.Motivo = "O órgão não tem PDTIC em elaboração nem vigente na Governança Estratégica.";
                return resposta;
            }

            resposta.Situacao = PgiaDominios.SituacaoNecessidadesPdtic.ComPdtic;
            resposta.PdticId = pdtic.Id;
            resposta.PdticVersao = pdtic.Versao;
            resposta.PdticSituacao = PeDominios.SituacaoPdtic.Rotulo(pdtic.Situacao);

            var registros = await _context.PeRegistros.AsNoTracking()
                .Where(r => r.PdticId == pdtic.Id
                    && r.Secao!.Escopo == PeDominios.Escopo.Pdtic
                    && r.Secao.Chave == PeDominios.ChavePdtic.SecaoNecessidades
                    && r.Secao.ExcluidoEm == null)
                .OrderBy(r => r.Ordem).ThenBy(r => r.Id)
                .Select(r => new { r.Id, r.Codigo, r.Dados })
                .ToListAsync();

            resposta.Necessidades = registros.Select(r => new PgiaNecessidadePdticItem
            {
                Id = r.Id,
                Codigo = r.Codigo,
                Descricao = Texto(r.Dados, CampoDescricao),
                Priorizada = Booleano(r.Dados, CampoPriorizada),
                PdticVersao = pdtic.Versao
            }).ToList();

            if (resposta.Necessidades.Count == 0)
                resposta.Motivo = $"O PDTIC {pdtic.Versao} do órgão ainda não tem necessidades cadastradas.";
            return resposta;
        }
        catch (Exception ex) when (PeBanco.TabelaAusente(ex))
        {
            return new PgiaNecessidadesPdticResponse
            {
                OrgaoId = orgaoId,
                Situacao = PgiaDominios.SituacaoNecessidadesPdtic.Indisponivel,
                Motivo = MensagemIndisponivel
            };
        }
    }

    public Task AplicarLigacaoAsync(IPgiaLigacaoNecessidadePdtic alvo, bool informada, long? registroId, long orgaoId) =>
        AplicarLigacaoAsync(alvo, informada, registroId, id => ResolverAsync(id, orgaoId));

    /// <summary>
    /// A regra da ligação, com quem confere a necessidade à parte: só uma ligação nova (outra
    /// necessidade) chega a ler as tabelas da Governança.
    /// </summary>
    public static async Task AplicarLigacaoAsync(IPgiaLigacaoNecessidadePdtic alvo, bool informada, long? registroId,
        Func<long, Task<PgiaNecessidadePdticRetrato>> resolver)
    {
        // Ausente no corpo: a ligação gravada não muda (o front antigo não manda o campo)
        if (!informada) return;

        if (registroId == null)
        {
            alvo.NecessidadePdticRegistroId = null;
            alvo.NecessidadePdticCodigo = null;
            alvo.NecessidadePdticDescricao = null;
            alvo.NecessidadePdticVersao = null;
            return;
        }

        // A mesma ligação reenviada (a tela manda o valor atual a cada edição): o retrato fica,
        // mesmo que a necessidade tenha sido apagada ou a versão do PDTIC substituída depois
        if (alvo.NecessidadePdticRegistroId == registroId) return;

        var retrato = await resolver(registroId.Value);
        alvo.NecessidadePdticRegistroId = retrato.RegistroId;
        alvo.NecessidadePdticCodigo = retrato.Codigo;
        alvo.NecessidadePdticDescricao = retrato.Descricao;
        alvo.NecessidadePdticVersao = retrato.PdticVersao;
    }

    public async Task<PgiaNecessidadePdticRetrato> ResolverAsync(long registroId, long orgaoId)
    {
        try
        {
            var registro = await _context.PeRegistros.AsNoTracking()
                .Where(r => r.Id == registroId && r.PdticId != null
                    && r.Secao!.Escopo == PeDominios.Escopo.Pdtic
                    && r.Secao.Chave == PeDominios.ChavePdtic.SecaoNecessidades)
                .Select(r => new
                {
                    r.Id,
                    r.Codigo,
                    r.Dados,
                    PdticOrgaoId = r.Pdtic!.OrgaoId,
                    PdticVersao = r.Pdtic.Versao,
                    PdticSituacao = r.Pdtic.Situacao
                })
                .FirstOrDefaultAsync()
                ?? throw new ApiException(ErrorCode.PgiaNecessidadePdticInvalida,
                    "A necessidade escolhida não foi encontrada no PDTIC do órgão. Atualize a lista e escolha de novo.");

            if (registro.PdticOrgaoId != orgaoId)
            {
                var siglas = await _context.PgiaOrgaos.AsNoTracking()
                    .Where(o => o.Id == registro.PdticOrgaoId || o.Id == orgaoId)
                    .Select(o => new { o.Id, o.Sigla })
                    .ToListAsync();
                var daNecessidade = siglas.FirstOrDefault(o => o.Id == registro.PdticOrgaoId)?.Sigla ?? "outro órgão";
                var doCadastro = siglas.FirstOrDefault(o => o.Id == orgaoId)?.Sigla ?? "órgão do cadastro";
                throw new ApiException(ErrorCode.PgiaNecessidadePdticInvalida,
                    $"A necessidade escolhida é do PDTIC de outro órgão ({daNecessidade}). Escolha uma necessidade do PDTIC do próprio órgão ({doCadastro}).");
            }

            if (PeDominios.SituacaoPdtic.Encerradas.Contains(registro.PdticSituacao))
                throw new ApiException(ErrorCode.PgiaNecessidadePdticInvalida,
                    $"A necessidade escolhida é do PDTIC {registro.PdticVersao}, que está {PeDominios.SituacaoPdtic.RotuloMinusculo(registro.PdticSituacao)}. Escolha uma necessidade do PDTIC em elaboração ou vigente do órgão.");

            var descricao = Texto(registro.Dados, CampoDescricao);
            return new PgiaNecessidadePdticRetrato
            {
                RegistroId = registro.Id,
                Codigo = registro.Codigo,
                Descricao = descricao.Length == 0 ? "(necessidade sem descrição)" : descricao,
                PdticVersao = registro.PdticVersao
            };
        }
        catch (Exception ex) when (PeBanco.TabelaAusente(ex))
        {
            throw new ApiException(ErrorCode.PgiaNecessidadePdticIndisponivel,
                "As necessidades do PDTIC estão indisponíveis no momento. Grave sem a ligação ou tente de novo em alguns minutos.");
        }
    }

    /// <summary>
    /// O PDTIC atual do órgão, como o <c>GET api/planejamento/pdtic/atual</c> da Governança: a
    /// versão em elaboração (a revisão, quando há uma), senão a vigente; nunca a encerrada nem a
    /// substituída.
    /// </summary>
    private async Task<PePdtic?> PdticAtualAsync(long orgaoId)
    {
        var atuais = await _context.PePdtics.AsNoTracking()
            .Where(p => p.OrgaoId == orgaoId && !PeDominios.SituacaoPdtic.Encerradas.Contains(p.Situacao))
            .OrderByDescending(p => p.Id)
            .ToListAsync();
        return atuais.FirstOrDefault(p => PeDominios.SituacaoPdtic.DaElaboracao.Contains(p.Situacao)) ?? atuais.FirstOrDefault();
    }

    private static string Texto(string dados, string campo)
    {
        var valor = Valor(dados, campo);
        return valor is { ValueKind: JsonValueKind.String } texto ? (texto.GetString() ?? string.Empty).Trim() : string.Empty;
    }

    private static bool? Booleano(string dados, string campo) => Valor(dados, campo)?.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    private static JsonElement? Valor(string dados, string campo)
    {
        if (string.IsNullOrWhiteSpace(dados)) return null;
        try
        {
            using var doc = JsonDocument.Parse(dados);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(campo, out var valor)
                ? valor.Clone()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
