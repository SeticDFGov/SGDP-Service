using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace demanda_service.Migrations
{
    /// <inheritdoc />
    public partial class PgiaNecessidadePdtic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "necessidade_pdtic_codigo",
                table: "pgia_sistema_ia",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "necessidade_pdtic_descricao",
                table: "pgia_sistema_ia",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "necessidade_pdtic_registro_id",
                table: "pgia_sistema_ia",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "necessidade_pdtic_versao",
                table: "pgia_sistema_ia",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "necessidade_pdtic_codigo",
                table: "pgia_contrato_ia",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "necessidade_pdtic_descricao",
                table: "pgia_contrato_ia",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "necessidade_pdtic_registro_id",
                table: "pgia_contrato_ia",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "necessidade_pdtic_versao",
                table: "pgia_contrato_ia",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_pgia_sistema_necessidade_pdtic",
                table: "pgia_sistema_ia",
                sql: "(necessidade_pdtic_registro_id IS NULL AND necessidade_pdtic_codigo IS NULL AND necessidade_pdtic_descricao IS NULL AND necessidade_pdtic_versao IS NULL) OR (necessidade_pdtic_registro_id IS NOT NULL AND necessidade_pdtic_descricao IS NOT NULL AND necessidade_pdtic_versao IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pgia_contrato_necessidade_pdtic",
                table: "pgia_contrato_ia",
                sql: "(necessidade_pdtic_registro_id IS NULL AND necessidade_pdtic_codigo IS NULL AND necessidade_pdtic_descricao IS NULL AND necessidade_pdtic_versao IS NULL) OR (necessidade_pdtic_registro_id IS NOT NULL AND necessidade_pdtic_descricao IS NOT NULL AND necessidade_pdtic_versao IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pgia_sistema_necessidade_pdtic",
                table: "pgia_sistema_ia");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pgia_contrato_necessidade_pdtic",
                table: "pgia_contrato_ia");

            migrationBuilder.DropColumn(
                name: "necessidade_pdtic_codigo",
                table: "pgia_sistema_ia");

            migrationBuilder.DropColumn(
                name: "necessidade_pdtic_descricao",
                table: "pgia_sistema_ia");

            migrationBuilder.DropColumn(
                name: "necessidade_pdtic_registro_id",
                table: "pgia_sistema_ia");

            migrationBuilder.DropColumn(
                name: "necessidade_pdtic_versao",
                table: "pgia_sistema_ia");

            migrationBuilder.DropColumn(
                name: "necessidade_pdtic_codigo",
                table: "pgia_contrato_ia");

            migrationBuilder.DropColumn(
                name: "necessidade_pdtic_descricao",
                table: "pgia_contrato_ia");

            migrationBuilder.DropColumn(
                name: "necessidade_pdtic_registro_id",
                table: "pgia_contrato_ia");

            migrationBuilder.DropColumn(
                name: "necessidade_pdtic_versao",
                table: "pgia_contrato_ia");
        }
    }
}
