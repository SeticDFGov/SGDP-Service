using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace service.Decisoes;

/// <summary>Apoio de banco do módulo Decisões e orientações de TIC.</summary>
public static class DecBanco
{
    /// <summary>
    /// A consulta bateu numa tabela (42P01) ou numa coluna (42703) que ainda não existe no
    /// PostgreSQL: é o intervalo do deploy, entre publicar o código (PR) e rodar a migration
    /// (merge). As rotas respondem 503 com corpo e o serviço de fundo espera, sem 500.
    /// </summary>
    public static bool TabelaAusente(Exception? ex)
    {
        for (var atual = ex; atual != null; atual = atual.InnerException)
        {
            if (atual is DecTabelaAusenteException) return true;
            if (atual is PostgresException { SqlState: PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn })
                return true;
        }
        return false;
    }

    // Nomes das restrições únicas que o módulo trata pelo nome
    public const string IndiceSha256 = "ux_dec_documento_sha256";
    public const string IndiceProcessoNome = "ux_dec_documento_processo_nome";
    public const string IndiceProcessoNumero = "ux_dec_processo_numero";
    public const string IndiceVocabularioNome = "ux_dec_vocabulario_nome";
    public const string ChaveEnvioDiario = "pk_dec_envio_diario";

    /// <summary>O erro do PostgreSQL por trás da exceção (nulo em outro banco).</summary>
    public static PostgresException? Postgres(Exception? ex)
    {
        for (var atual = ex; atual != null; atual = atual.InnerException)
            if (atual is PostgresException pg) return pg;
        return null;
    }

    /// <summary>Violação de unicidade (23505) na restrição dada.</summary>
    public static bool ViolacaoUnica(DbUpdateException ex, string restricao) =>
        Postgres(ex) is { SqlState: PostgresErrorCodes.UniqueViolation } pg && pg.ConstraintName == restricao;
}

/// <summary>Como um erro de gravação vira resposta (status, código e mensagem).</summary>
public sealed record DecErroBanco(int Status, ErrorCode Codigo, string Mensagem)
{
    public const string MensagemConcorrencia =
        "Outra pessoa (ou a leitura automática) mudou este item ao mesmo tempo. Atualize a tela e tente de novo.";

    /// <summary>
    /// Classifica o erro do SaveChanges: só a concorrência otimista (token de concorrência) é
    /// "outra pessoa mudou"; violação de unicidade (23505) tem a mensagem de cada restrição;
    /// CHECK, número fora da faixa e texto longo demais (23514, 22003, 22001) são dados
    /// inválidos; chave estrangeira (23503) é item ligado que sumiu; o resto é 500 com corpo.
    /// </summary>
    public static DecErroBanco Classificar(string? sqlState, string? restricao, bool concorrencia)
    {
        if (concorrencia) return new(409, ErrorCode.DecConflito, MensagemConcorrencia);
        return sqlState switch
        {
            PostgresErrorCodes.UniqueViolation => restricao switch
            {
                DecBanco.IndiceSha256 => new(409, ErrorCode.DecConflito,
                    "Este PDF já está no módulo: outra pessoa o enviou ao mesmo tempo. Atualize a tela."),
                DecBanco.IndiceProcessoNumero => new(400, ErrorCode.DecNomeRepetido, "Já existe um processo com este número."),
                DecBanco.IndiceVocabularioNome => new(400, ErrorCode.DecNomeRepetido, "Já existe um item com este nome nesta lista."),
                DecBanco.IndiceProcessoNome => new(409, ErrorCode.DecConflito, "Este processo já tem um documento com o mesmo nome de arquivo."),
                DecBanco.ChaveEnvioDiario => new(409, ErrorCode.DecConflito, "Outro envio seu estava em andamento. Tente de novo."),
                _ => new(409, ErrorCode.DecConflito, "Outra pessoa gravou o mesmo item ao mesmo tempo. Atualize a tela e tente de novo.")
            },
            PostgresErrorCodes.CheckViolation or PostgresErrorCodes.NumericValueOutOfRange or PostgresErrorCodes.StringDataRightTruncation =>
                new(400, ErrorCode.DecDadosInvalidos,
                    "Os dados enviados não estão no formato esperado (um valor fora do limite ou fora da lista). Confira os campos e tente de novo."),
            PostgresErrorCodes.ForeignKeyViolation => new(409, ErrorCode.DecConflito,
                "Um item ligado a este (processo, termo do vocabulário ou documento) foi excluído ao mesmo tempo. Atualize a tela e tente de novo."),
            _ => new(500, ErrorCode.DecErroInesperado,
                "Não foi possível gravar agora. Tente de novo; se o erro continuar, avise o suporte.")
        };
    }

    public static DecErroBanco Classificar(DbUpdateException ex)
    {
        var pg = DecBanco.Postgres(ex);
        return Classificar(pg?.SqlState, pg?.ConstraintName, ex is DbUpdateConcurrencyException);
    }
}

/// <summary>As tabelas dec_ ainda não existem (conferido antes da consulta, sem erro do EF no log).</summary>
public sealed class DecTabelaAusenteException : Exception
{
    public DecTabelaAusenteException() : base("As tabelas do módulo Decisões ainda não existem.") { }
}
