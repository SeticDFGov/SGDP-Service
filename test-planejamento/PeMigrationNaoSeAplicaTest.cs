using System.Collections;
using System.Reflection;
using Models.Planejamento;
using Xunit;

namespace test.planejamento;

/// <summary>
/// Migration PeNaoSeAplicaItens (considerações da SBGP, 2026-12-03) por INSPEÇÃO das operações, lidas
/// por reflexão (o provider InMemory não executa migration), no padrão das migrations anteriores do
/// módulo. O que se prova: só mexe em tabelas pe_; apaga pe_orgao_passo_detalhe (a forma do passo, que
/// saiu); cria pe_pdtic_nao_se_aplica (PK identity, FK CASCADE para pe_pdtic e RESTRICT para pe_secao e
/// pe_campo, os dois índices únicos filtrados e os índices das FKs); pe_comentario fica (sem operação);
/// e o Down volta a versão do conteúdo semeado a 9 antes de desfazer o resto e recria a tabela da forma.
/// </summary>
public class PeMigrationNaoSeAplicaTest
{
    private const string NomeMigration = "demanda_service.Migrations.PeNaoSeAplicaItens";

    private static List<object> Operacoes(string lado = "UpOperations")
    {
        var tipo = typeof(PePdtic).Assembly.GetType(NomeMigration);
        Assert.NotNull(tipo);
        var migration = Activator.CreateInstance(tipo!)!;
        tipo!.GetProperty("ActiveProvider")!.SetValue(migration, "Npgsql.EntityFrameworkCore.PostgreSQL");
        return ((IEnumerable)tipo.GetProperty(lado)!.GetValue(migration)!).Cast<object>().ToList();
    }

    private static object? Valor(object objeto, string propriedade) =>
        objeto.GetType().GetProperty(propriedade, BindingFlags.Public | BindingFlags.Instance)?.GetValue(objeto);

    private static string? Texto(object objeto, string propriedade) => Valor(objeto, propriedade) as string;

    private static List<object> Lista(object objeto, string propriedade) => ((IEnumerable)Valor(objeto, propriedade)!).Cast<object>().ToList();

    private static string Tipo(object operacao) => operacao.GetType().Name;

    private static string? Tabela(object operacao) =>
        Texto(operacao, Tipo(operacao) is "CreateTableOperation" or "DropTableOperation" ? "Name" : "Table");

    [Fact]
    public void Up_SoTabelasPe_ApagaAFormaDoPasso_ECriaONaoSeAplicaDeSecaoECampo()
    {
        var operacoes = Operacoes();
        Assert.All(operacoes, o => Assert.Contains(Tabela(o), new[] { "pe_orgao_passo_detalhe", "pe_pdtic_nao_se_aplica" }));
        Assert.DoesNotContain(operacoes, o => Tipo(o) == "SqlOperation");
        Assert.DoesNotContain(operacoes, o => Tabela(o) == "pe_comentario");

        var apagada = Assert.Single(operacoes, o => Tipo(o) == "DropTableOperation");
        Assert.Equal("pe_orgao_passo_detalhe", Texto(apagada, "Name"));

        var tabela = Assert.Single(operacoes, o => Tipo(o) == "CreateTableOperation");
        Assert.Equal("pe_pdtic_nao_se_aplica", Texto(tabela, "Name"));
        var colunas = Lista(tabela, "Columns").ToDictionary(c => Texto(c, "Name")!, c => (Tipo: Texto(c, "ColumnType"), Nula: (bool)Valor(c, "IsNullable")!));
        Assert.Equal(new[] { "campo_id", "id", "marcado_em", "marcado_por", "pdtic_id", "secao_id" }, colunas.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.True(colunas["campo_id"].Nula);
        Assert.All(colunas.Where(c => c.Key != "campo_id"), c => Assert.False(c.Value.Nula));
        Assert.Equal("character varying(200)", colunas["marcado_por"].Tipo);
        Assert.Equal("pk_pe_pdtic_nao_se_aplica", Texto(Valor(tabela, "PrimaryKey")!, "Name"));
        var fks = Lista(tabela, "ForeignKeys")
            .Select(f => (Texto(f, "Name")!, Texto(f, "PrincipalTable")!, Valor(f, "OnDelete")!.ToString()!))
            .OrderBy(f => f.Item1, StringComparer.Ordinal)
            .ToList();
        Assert.Equal(new[]
        {
            ("fk_pe_pdtic_nao_se_aplica_campo", "pe_campo", "Restrict"),
            ("fk_pe_pdtic_nao_se_aplica_pdtic", "pe_pdtic", "Cascade"),
            ("fk_pe_pdtic_nao_se_aplica_secao", "pe_secao", "Restrict")
        }, fks);

        var indices = operacoes.Where(o => Tipo(o) == "CreateIndexOperation")
            .ToDictionary(o => Texto(o, "Name")!,
                o => (Colunas: string.Join(",", (string[])Valor(o, "Columns")!), Unico: (bool)Valor(o, "IsUnique")!, Filtro: Texto(o, "Filter")));
        Assert.Equal(("pdtic_id,secao_id", true, "campo_id IS NULL"), indices["ux_pe_pdtic_nao_se_aplica_secao"]);
        Assert.Equal(("pdtic_id,campo_id", true, "campo_id IS NOT NULL"), indices["ux_pe_pdtic_nao_se_aplica_campo"]);
        Assert.Equal(("secao_id", false, (string?)null), indices["ix_pe_pdtic_nao_se_aplica_secao"]);
        Assert.Equal(("campo_id", false, (string?)null), indices["ix_pe_pdtic_nao_se_aplica_campo"]);
        Assert.Equal(4, indices.Count);
    }

    [Fact]
    public void Down_VoltaAVersao9_ApagaATabelaNova_ERecriaAFormaDoPasso()
    {
        var operacoes = Operacoes("DownOperations");
        // Primeiro a versão do conteúdo semeado (só quando passou de 9), depois o resto
        var sql = Texto(operacoes[0], "Sql")!;
        Assert.Equal("SqlOperation", Tipo(operacoes[0]));
        Assert.Contains("UPDATE pe_configuracao SET valor = '9' WHERE chave = 'seed_modelo_versao'", sql);
        Assert.Contains("::int > 9", sql);
        Assert.All(operacoes.Skip(1), o => Assert.Contains(Tabela(o), new[] { "pe_orgao_passo_detalhe", "pe_pdtic_nao_se_aplica" }));
        Assert.Equal("pe_pdtic_nao_se_aplica", Texto(Assert.Single(operacoes, o => Tipo(o) == "DropTableOperation"), "Name"));
        Assert.Equal("pe_orgao_passo_detalhe", Texto(Assert.Single(operacoes, o => Tipo(o) == "CreateTableOperation"), "Name"));
    }
}
