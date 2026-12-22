using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace demanda_service.Migrations
{
    /// <inheritdoc />
    public partial class DecTecnologiasMicrocomputadoresEquipamentos : Migration
    {
        /// <summary>
        /// Duas tecnologias novas antes da última da lista (Outros/Fora de TIC), que anda duas
        /// posições. Não duplica se a tecnologia já existir (por exemplo, cadastrada pela tela).
        /// </summary>
        public const string NovasTecnologias = """
                UPDATE dec_vocabulario
                SET ordem = ordem + 2
                WHERE lista = 'tecnologias' AND ordem >= 12
                  AND NOT EXISTS (
                      SELECT 1 FROM dec_vocabulario
                      WHERE lista = 'tecnologias' AND nome_normalizado = 'microcomputadores');

                INSERT INTO dec_vocabulario (lista, nome, nome_normalizado, descricao, ordem, ativo, categoria, conta_como_suspensao)
                SELECT 'tecnologias', 'Microcomputadores', 'microcomputadores',
                       'Computadores de mesa, notebooks e estações de trabalho.', 12, TRUE, NULL, NULL
                WHERE NOT EXISTS (
                    SELECT 1 FROM dec_vocabulario
                    WHERE lista = 'tecnologias' AND nome_normalizado = 'microcomputadores');

                INSERT INTO dec_vocabulario (lista, nome, nome_normalizado, descricao, ordem, ativo, categoria, conta_como_suspensao)
                SELECT 'tecnologias', 'Equipamentos de escritório', 'equipamentos de escritorio',
                       'Impressoras, scanners e outros equipamentos de escritório.', 13, TRUE, NULL, NULL
                WHERE NOT EXISTS (
                    SELECT 1 FROM dec_vocabulario
                    WHERE lista = 'tecnologias' AND nome_normalizado = 'equipamentos de escritorio');
                """;

        public const string RemoverNovasTecnologias = """
                DELETE FROM dec_vocabulario
                WHERE lista = 'tecnologias'
                  AND nome_normalizado IN ('microcomputadores', 'equipamentos de escritorio');

                UPDATE dec_vocabulario
                SET ordem = ordem - 2
                WHERE lista = 'tecnologias' AND ordem >= 14;
                """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(NovasTecnologias);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RemoverNovasTecnologias);
        }
    }
}
