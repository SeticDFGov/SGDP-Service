using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace demanda_service.Migrations
{
    /// <inheritdoc />
    public partial class DecDecisoesTic : Migration
    {
        /// <summary>Carga inicial do vocabulário (47 itens: 12, 13, 7, 13 e 2).</summary>
        public const string VocabularioInicial = """
                INSERT INTO dec_vocabulario (lista, nome, nome_normalizado, descricao, ordem, ativo, categoria, conta_como_suspensao) VALUES
                ('tecnologias', 'Inteligência Artificial', 'inteligencia artificial', 'Agentes, modelos de linguagem (LLM), aprendizado de máquina.', 1, TRUE, NULL, NULL),
                ('tecnologias', 'Dados e Analytics', 'dados e analytics', 'Big Data, plataformas de dados, BI e análise.', 2, TRUE, NULL, NULL),
                ('tecnologias', 'Redes e Conectividade', 'redes e conectividade', 'Redes locais e de longa distância, links, Wi-Fi, telefonia.', 3, TRUE, NULL, NULL),
                ('tecnologias', 'Segurança da Informação', 'seguranca da informacao', 'Cibersegurança, firewall, proteção e classificação de dados.', 4, TRUE, NULL, NULL),
                ('tecnologias', 'Nuvem, Datacenter e Virtualização', 'nuvem, datacenter e virtualizacao', 'Nuvem pública ou privada, virtualização, infraestrutura de datacenter.', 5, TRUE, NULL, NULL),
                ('tecnologias', 'Armazenamento', 'armazenamento', 'Storage, backup, all-flash.', 6, TRUE, NULL, NULL),
                ('tecnologias', 'Software e Licenciamento', 'software e licenciamento', 'Licenças, subscrições, suporte de fabricante.', 7, TRUE, NULL, NULL),
                ('tecnologias', 'Sistemas de Gestão', 'sistemas de gestao', 'Gestão de estratégia, portfólio, projetos, processos e riscos.', 8, TRUE, NULL, NULL),
                ('tecnologias', 'Trânsito e Monitoramento', 'transito e monitoramento', 'Fiscalização eletrônica, monitoramento de tráfego.', 9, TRUE, NULL, NULL),
                ('tecnologias', 'Serviços de TI / UST', 'servicos de ti / ust', 'Serviços técnicos remunerados por UST ou métricas similares.', 10, TRUE, NULL, NULL),
                ('tecnologias', 'Comunicação Digital', 'comunicacao digital', 'Comunicação eletrônica de atos entre o TCDF e os jurisdicionados.', 11, TRUE, NULL, NULL),
                ('tecnologias', 'Fora de TIC', 'fora de tic', 'Deliberações de outras matérias com orientação de interesse geral.', 12, TRUE, NULL, NULL),
                ('temas', 'Planejamento e ETP', 'planejamento e etp', 'O ETP deve demonstrar a necessidade, as alternativas consideradas e a justificativa técnica e econômica da solução escolhida. Ter os documentos não basta: a análise precisa estar neles.', 1, TRUE, NULL, NULL),
                ('temas', 'Dimensionamento de quantitativos', 'dimensionamento de quantitativos', 'Cada quantitativo deve ser rastreável: necessidade → dado usado → método de cálculo → número final, com memória de cálculo, histórico de consumo e inventários.', 2, TRUE, NULL, NULL),
                ('temas', 'Adequação tecnológica', 'adequacao tecnologica', 'O desempenho, a capacidade e a complexidade contratados devem ser necessários e economicamente justificados para a finalidade.', 3, TRUE, NULL, NULL),
                ('temas', 'Requisitos técnicos e habilitação', 'requisitos tecnicos e habilitacao', 'Exigências técnicas e de habilitação devem ser pertinentes, proporcionais e objetivamente definidas, sem restringir a competitividade.', 4, TRUE, NULL, NULL),
                ('temas', 'Pesquisa de preços', 'pesquisa de precos', 'A pesquisa de preços deve usar fontes diversas, independentes, tecnicamente comparáveis e rastreáveis.', 5, TRUE, NULL, NULL),
                ('temas', 'Coerência ETP/TR/Edital', 'coerencia etp/tr/edital', 'ETP, TR e edital devem ser coerentes entre si. Modelos reaproveitados exigem revisão integral.', 6, TRUE, NULL, NULL),
                ('temas', 'Parcelamento e lote único', 'parcelamento e lote unico', 'A escolha entre parcelar ou contratar em lote único deve partir das características do objeto e do mercado, e ser fundamentada.', 7, TRUE, NULL, NULL),
                ('temas', 'Inteligência Artificial', 'inteligencia artificial', 'Contratações com IA exigem clareza sobre contexto de uso, governança de dados, riscos e resultados esperados.', 8, TRUE, NULL, NULL),
                ('temas', 'UST e métricas', 'ust e metricas', 'A métrica de remuneração deve ligar o pagamento a entregas e resultados verificáveis.', 9, TRUE, NULL, NULL),
                ('temas', 'Índice de reajuste', 'indice de reajuste', 'O índice de reajuste deve ser compatível com o objeto e com o regime jurídico (ex.: ICTI/IPEA para serviços de TIC).', 10, TRUE, NULL, NULL),
                ('temas', 'Sistema de Registro de Preços', 'sistema de registro de precos', 'Cabimento e uso adequado do Sistema de Registro de Preços.', 11, TRUE, NULL, NULL),
                ('temas', 'Reavaliação diante de irregularidade', 'reavaliacao diante de irregularidade', 'Ao tomar ciência de indícios de irregularidade, o gestor deve reavaliar o ato de forma motivada (Decisão nº 2.645/2026).', 12, TRUE, NULL, NULL),
                ('temas', 'Procedimentos e normativos', 'procedimentos e normativos', 'Normas, procedimentos e orientações gerais do TCDF e da PGDF.', 13, TRUE, NULL, NULL),
                ('tipos', 'Decisão', 'decisao', NULL, 1, TRUE, NULL, NULL),
                ('tipos', 'Despacho Singular', 'despacho singular', NULL, 2, TRUE, NULL, NULL),
                ('tipos', 'Relatório/Voto', 'relatorio/voto', NULL, 3, TRUE, NULL, NULL),
                ('tipos', 'Informação técnica', 'informacao tecnica', NULL, 4, TRUE, NULL, NULL),
                ('tipos', 'Ofício', 'oficio', NULL, 5, TRUE, NULL, NULL),
                ('tipos', 'Resolução', 'resolucao', NULL, 6, TRUE, NULL, NULL),
                ('tipos', 'Parecer', 'parecer', NULL, 7, TRUE, NULL, NULL),
                ('desfechos', 'Suspensão cautelar', 'suspensao cautelar', NULL, 1, TRUE, 'suspensao', TRUE),
                ('desfechos', 'Manutenção da suspensão', 'manutencao da suspensao', NULL, 2, TRUE, 'suspensao', TRUE),
                ('desfechos', 'Levantamento da suspensão', 'levantamento da suspensao', NULL, 3, TRUE, 'favoravel', TRUE),
                ('desfechos', 'Diligência/audiência', 'diligencia/audiencia', NULL, 4, TRUE, 'providencia', FALSE),
                ('desfechos', 'Determinação', 'determinacao', NULL, 5, TRUE, 'providencia', FALSE),
                ('desfechos', 'Recomendação', 'recomendacao', NULL, 6, TRUE, 'providencia', FALSE),
                ('desfechos', 'Ciência/conhecimento', 'ciencia/conhecimento', NULL, 7, TRUE, 'neutro', FALSE),
                ('desfechos', 'Arquivamento', 'arquivamento', NULL, 8, TRUE, 'favoravel', FALSE),
                ('desfechos', 'Representação procedente', 'representacao procedente', NULL, 9, TRUE, 'suspensao', FALSE),
                ('desfechos', 'Representação improcedente', 'representacao improcedente', NULL, 10, TRUE, 'favoravel', FALSE),
                ('desfechos', 'Referendo de cautelar', 'referendo de cautelar', NULL, 11, TRUE, 'neutro', FALSE),
                ('desfechos', 'Normativo aprovado', 'normativo aprovado', NULL, 12, TRUE, 'neutro', FALSE),
                ('desfechos', 'Orientação geral', 'orientacao geral', NULL, 13, TRUE, 'neutro', FALSE),
                ('emissores', 'TCDF', 'tcdf', NULL, 1, TRUE, NULL, NULL),
                ('emissores', 'PGDF', 'pgdf', NULL, 2, TRUE, NULL, NULL);
                """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_pedido_acesso_modulo",
                table: "pedido_acesso");

            migrationBuilder.DropCheckConstraint(
                name: "ck_acesso_modulo_modulo",
                table: "acesso_modulo");

            migrationBuilder.CreateTable(
                name: "dec_envio_diario",
                columns: table => new
                {
                    usuario = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    dia = table.Column<DateOnly>(type: "date", nullable: false),
                    quantidade = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_envio_diario", x => new { x.usuario, x.dia });
                    table.CheckConstraint("ck_dec_envio_diario_quantidade", "quantidade >= 0");
                });

            migrationBuilder.CreateTable(
                name: "dec_vocabulario",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    lista = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    nome = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    nome_normalizado = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    descricao = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ordem = table.Column<int>(type: "integer", nullable: false),
                    ativo = table.Column<bool>(type: "boolean", nullable: false),
                    categoria = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    conta_como_suspensao = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_vocabulario", x => x.id);
                    table.CheckConstraint("ck_dec_vocabulario_categoria", "categoria IS NULL OR categoria IN ('suspensao','favoravel','providencia','neutro')");
                    table.CheckConstraint("ck_dec_vocabulario_desfecho", "(lista = 'desfechos' AND categoria IS NOT NULL AND conta_como_suspensao IS NOT NULL) OR (lista <> 'desfechos' AND categoria IS NULL AND conta_como_suspensao IS NULL)");
                    table.CheckConstraint("ck_dec_vocabulario_lista", "lista IN ('tecnologias','temas','tipos','desfechos','emissores')");
                });

            migrationBuilder.CreateTable(
                name: "dec_processo",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    numero = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    numero_normalizado = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    emissor_id = table.Column<long>(type: "bigint", nullable: false),
                    orgao_sigla = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    orgao_nome = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    licitacao = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    modalidade = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    objeto = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    valor_estimado = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    relator = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    situacao = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    criado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    criado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    alterado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    alterado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_processo", x => x.id);
                    table.ForeignKey(
                        name: "fk_dec_processo_emissor",
                        column: x => x.emissor_id,
                        principalTable: "dec_vocabulario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dec_documento",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    processo_id = table.Column<long>(type: "bigint", nullable: true),
                    nome_arquivo = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    tamanho_bytes = table.Column<long>(type: "bigint", nullable: true),
                    sha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    situacao = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    mensagem = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    tipo_id = table.Column<long>(type: "bigint", nullable: true),
                    numero = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    data = table.Column<DateOnly>(type: "date", nullable: true),
                    sessao = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    unidade = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    resumo = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    pontos = table.Column<string>(type: "jsonb", nullable: false),
                    sugestao = table.Column<string>(type: "jsonb", nullable: true),
                    termos_fora_vocabulario = table.Column<string>(type: "jsonb", nullable: false),
                    resposta_ia = table.Column<string>(type: "text", nullable: true),
                    modelo_ia = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    lido_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    leitura_parcial = table.Column<bool>(type: "boolean", nullable: false),
                    numero_processo_texto = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    trecho_sigilo = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    sigilo_liberado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    sigilo_liberado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    indicios_conferidos = table.Column<bool>(type: "boolean", nullable: false),
                    tentativas = table.Column<int>(type: "integer", nullable: false),
                    proxima_tentativa_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    bloqueado_ate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    bloqueio_id = table.Column<Guid>(type: "uuid", nullable: true),
                    importado = table.Column<bool>(type: "boolean", nullable: false),
                    enviado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    enviado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    atualizado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    publicado_por = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    publicado_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_documento", x => x.id);
                    table.CheckConstraint("ck_dec_documento_arquivo", "situacao = 'aguardando_pdf' OR (tamanho_bytes IS NOT NULL AND sha256 IS NOT NULL)");
                    table.CheckConstraint("ck_dec_documento_situacao", "situacao IN ('recebido','lendo','aguardando_conferencia','retido_sigilo','sem_texto','falhou','publicado','despublicado','aguardando_pdf')");
                    table.ForeignKey(
                        name: "fk_dec_documento_processo",
                        column: x => x.processo_id,
                        principalTable: "dec_processo",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_dec_documento_tipo",
                        column: x => x.tipo_id,
                        principalTable: "dec_vocabulario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dec_processo_termo",
                columns: table => new
                {
                    processo_id = table.Column<long>(type: "bigint", nullable: false),
                    termo_id = table.Column<long>(type: "bigint", nullable: false),
                    ordem = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_processo_termo", x => new { x.processo_id, x.termo_id });
                    table.ForeignKey(
                        name: "fk_dec_processo_termo_processo",
                        column: x => x.processo_id,
                        principalTable: "dec_processo",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_dec_processo_termo_termo",
                        column: x => x.termo_id,
                        principalTable: "dec_vocabulario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dec_documento_arquivo",
                columns: table => new
                {
                    documento_id = table.Column<long>(type: "bigint", nullable: false),
                    conteudo = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_documento_arquivo", x => x.documento_id);
                    table.ForeignKey(
                        name: "fk_dec_documento_arquivo_documento",
                        column: x => x.documento_id,
                        principalTable: "dec_documento",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "dec_documento_desfecho",
                columns: table => new
                {
                    documento_id = table.Column<long>(type: "bigint", nullable: false),
                    termo_id = table.Column<long>(type: "bigint", nullable: false),
                    ordem = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_documento_desfecho", x => new { x.documento_id, x.termo_id });
                    table.ForeignKey(
                        name: "fk_dec_documento_desfecho_documento",
                        column: x => x.documento_id,
                        principalTable: "dec_documento",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_dec_documento_desfecho_termo",
                        column: x => x.termo_id,
                        principalTable: "dec_vocabulario",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "dec_documento_texto",
                columns: table => new
                {
                    documento_id = table.Column<long>(type: "bigint", nullable: false),
                    texto = table.Column<string>(type: "text", nullable: false),
                    extraido_em = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dec_documento_texto", x => x.documento_id);
                    table.ForeignKey(
                        name: "fk_dec_documento_texto_documento",
                        column: x => x.documento_id,
                        principalTable: "dec_documento",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "ck_pedido_acesso_modulo",
                table: "pedido_acesso",
                sql: "modulo IN ('demandas','pgia','contratacoes','planejamento','decisoes')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_acesso_modulo_modulo",
                table: "acesso_modulo",
                sql: "modulo IN ('demandas','pgia','contratacoes','planejamento','decisoes','administracao')");

            migrationBuilder.CreateIndex(
                name: "ix_dec_documento_processo",
                table: "dec_documento",
                column: "processo_id");

            migrationBuilder.CreateIndex(
                name: "ix_dec_documento_situacao",
                table: "dec_documento",
                columns: new[] { "situacao", "enviado_em" });

            migrationBuilder.CreateIndex(
                name: "ix_dec_documento_tipo",
                table: "dec_documento",
                column: "tipo_id");

            migrationBuilder.CreateIndex(
                name: "ux_dec_documento_processo_nome",
                table: "dec_documento",
                columns: new[] { "processo_id", "nome_arquivo" },
                unique: true,
                filter: "importado");

            migrationBuilder.CreateIndex(
                name: "ux_dec_documento_sha256",
                table: "dec_documento",
                column: "sha256",
                unique: true,
                filter: "sha256 IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_dec_documento_desfecho_termo",
                table: "dec_documento_desfecho",
                column: "termo_id");

            migrationBuilder.CreateIndex(
                name: "ix_dec_processo_emissor",
                table: "dec_processo",
                column: "emissor_id");

            migrationBuilder.CreateIndex(
                name: "ux_dec_processo_numero",
                table: "dec_processo",
                column: "numero_normalizado",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dec_processo_termo_termo",
                table: "dec_processo_termo",
                column: "termo_id");

            migrationBuilder.CreateIndex(
                name: "ix_dec_vocabulario_lista_ordem",
                table: "dec_vocabulario",
                columns: new[] { "lista", "ordem" });

            migrationBuilder.CreateIndex(
                name: "ux_dec_vocabulario_nome",
                table: "dec_vocabulario",
                columns: new[] { "lista", "nome_normalizado" },
                unique: true);

            // Vocabulário inicial: exatamente o taxonomia.js do índice antigo (tecnologias = "areas",
            // temas = "eixos", tipos e desfechos, na ordem do arquivo), as categorias dos desfechos
            // do item 5.9 do desenho e os emissores TCDF e PGDF. Nome normalizado = sem acento,
            // minúsculas e espaços comprimidos (DecTexto.Normalizar), escrito aqui por extenso
            migrationBuilder.Sql(VocabularioInicial);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dec_documento_arquivo");

            migrationBuilder.DropTable(
                name: "dec_documento_desfecho");

            migrationBuilder.DropTable(
                name: "dec_documento_texto");

            migrationBuilder.DropTable(
                name: "dec_envio_diario");

            migrationBuilder.DropTable(
                name: "dec_processo_termo");

            migrationBuilder.DropTable(
                name: "dec_documento");

            migrationBuilder.DropTable(
                name: "dec_processo");

            migrationBuilder.DropTable(
                name: "dec_vocabulario");

            migrationBuilder.DropCheckConstraint(
                name: "ck_pedido_acesso_modulo",
                table: "pedido_acesso");

            migrationBuilder.DropCheckConstraint(
                name: "ck_acesso_modulo_modulo",
                table: "acesso_modulo");

            migrationBuilder.AddCheckConstraint(
                name: "ck_pedido_acesso_modulo",
                table: "pedido_acesso",
                sql: "modulo IN ('demandas','pgia','contratacoes','planejamento')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_acesso_modulo_modulo",
                table: "acesso_modulo",
                sql: "modulo IN ('demandas','pgia','contratacoes','planejamento','administracao')");
        }
    }
}
