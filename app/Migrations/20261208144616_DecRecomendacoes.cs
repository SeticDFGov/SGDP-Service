using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace demanda_service.Migrations
{
    /// <inheritdoc />
    public partial class DecRecomendacoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dec_recomendacao",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    texto = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    tema_id = table.Column<long>(type: "bigint", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_recomendacao", x => x.id);
                    table.ForeignKey(
                        name: "fk_dec_recomendacao_tema",
                        column: x => x.tema_id,
                        principalTable: "dec_vocabulario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "dec_recomendacao_origem",
                columns: table => new
                {
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    parte = table.Column<int>(type: "integer", nullable: false),
                    recomendacao_id = table.Column<long>(type: "bigint", nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_recomendacao_origem", x => new { x.hash, x.parte });
                    table.ForeignKey(
                        name: "fk_dec_recomendacao_origem_recomendacao",
                        column: x => x.recomendacao_id,
                        principalTable: "dec_recomendacao",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_dec_recomendacao_tema",
                table: "dec_recomendacao",
                column: "tema_id");

            migrationBuilder.CreateIndex(
                name: "ix_dec_recomendacao_origem_recomendacao",
                table: "dec_recomendacao_origem",
                column: "recomendacao_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dec_recomendacao_origem");

            migrationBuilder.DropTable(
                name: "dec_recomendacao");
        }
    }
}
