using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace demanda_service.Migrations
{
    /// <summary>
    /// Governança Estratégica, considerações da SBGP (2026-12-03): campo a campo, sem a forma do
    /// passo. Só objetos do módulo: apaga pe_orgao_passo_detalhe (a forma escolhida de cada passo, que
    /// ficou sem uso; com as FKs RESTRICT para pgia_orgao, pe_passo e pe_nivel, as linhas velhas só
    /// atrapalhariam) e cria pe_pdtic_nao_se_aplica (o "não se aplica" de cada seção e de cada campo
    /// num PDTIC: FK CASCADE para pe_pdtic, RESTRICT para pe_secao e pe_campo, um índice único por
    /// seção e outro por campo e os índices das FKs). A tabela pe_comentario fica, sem uso.
    /// </summary>
    public partial class PeNaoSeAplicaItens : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "pe_orgao_passo_detalhe");

            migrationBuilder.CreateTable(
                name: "pe_pdtic_nao_se_aplica",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    pdtic_id = table.Column<long>(type: "bigint", nullable: false),
                    secao_id = table.Column<long>(type: "bigint", nullable: false),
                    campo_id = table.Column<long>(type: "bigint", nullable: true),
                    marcado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    marcado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pe_pdtic_nao_se_aplica", x => x.id);
                    table.ForeignKey(
                        name: "fk_pe_pdtic_nao_se_aplica_campo",
                        column: x => x.campo_id,
                        principalTable: "pe_campo",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pe_pdtic_nao_se_aplica_pdtic",
                        column: x => x.pdtic_id,
                        principalTable: "pe_pdtic",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_pe_pdtic_nao_se_aplica_secao",
                        column: x => x.secao_id,
                        principalTable: "pe_secao",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pe_pdtic_nao_se_aplica_campo",
                table: "pe_pdtic_nao_se_aplica",
                column: "campo_id");

            migrationBuilder.CreateIndex(
                name: "ix_pe_pdtic_nao_se_aplica_secao",
                table: "pe_pdtic_nao_se_aplica",
                column: "secao_id");

            migrationBuilder.CreateIndex(
                name: "ux_pe_pdtic_nao_se_aplica_campo",
                table: "pe_pdtic_nao_se_aplica",
                columns: new[] { "pdtic_id", "campo_id" },
                unique: true,
                filter: "campo_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_pe_pdtic_nao_se_aplica_secao",
                table: "pe_pdtic_nao_se_aplica",
                columns: new[] { "pdtic_id", "secao_id" },
                unique: true,
                filter: "campo_id IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A versão do conteúdo semeado volta a 9 (a da revisão de 2026-10-20), para que esta
            // migration, aplicada de novo, deixe o carregador trazer a versão 10 outra vez (sem a
            // marca da versão 10, a API não lê a tabela que sai aqui). O modelo reestruturado fica
            // (o código da versão 9 não o desfaz) e as formas escolhidas não voltam (a tabela volta vazia)
            migrationBuilder.Sql(
                "UPDATE pe_configuracao SET valor = '9' WHERE chave = 'seed_modelo_versao' " +
                "AND CASE WHEN (valor #>> '{}') ~ '^[0-9]+$' THEN (valor #>> '{}')::int > 9 ELSE false END;");

            migrationBuilder.DropTable(
                name: "pe_pdtic_nao_se_aplica");

            migrationBuilder.CreateTable(
                name: "pe_orgao_passo_detalhe",
                columns: table => new
                {
                    orgao_id = table.Column<long>(type: "bigint", nullable: false),
                    passo_id = table.Column<long>(type: "bigint", nullable: false),
                    nivel_id = table.Column<long>(type: "bigint", nullable: false),
                    alterado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    alterado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_pe_orgao_passo_detalhe", x => new { x.orgao_id, x.passo_id });
                    table.ForeignKey(
                        name: "fk_pe_orgao_passo_detalhe_nivel",
                        column: x => x.nivel_id,
                        principalTable: "pe_nivel",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pe_orgao_passo_detalhe_orgao",
                        column: x => x.orgao_id,
                        principalTable: "pgia_orgao",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_pe_orgao_passo_detalhe_passo",
                        column: x => x.passo_id,
                        principalTable: "pe_passo",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_pe_orgao_passo_detalhe_nivel",
                table: "pe_orgao_passo_detalhe",
                column: "nivel_id");

            migrationBuilder.CreateIndex(
                name: "ix_pe_orgao_passo_detalhe_passo",
                table: "pe_orgao_passo_detalhe",
                column: "passo_id");
        }
    }
}
