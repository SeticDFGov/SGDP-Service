using Microsoft.EntityFrameworkCore;

namespace Models.Decisoes;

/// <summary>
/// Mapeamento EF do módulo Decisões e orientações de TIC: tabelas dec_, colunas snake_case,
/// CHECKs gerados de <see cref="DecDominios"/> e constraints com o prefixo dec (pk_dec_*,
/// ck_dec_*, ux_dec_*, ix_dec_*, fk_dec_*) para a revisão do script da migration.
/// Nenhuma tabela de outro módulo é tocada.
/// </summary>
public static class DecModelConfiguration
{
    private static string EmLista(string coluna, IEnumerable<string> valores) =>
        $"{coluna} IN ({string.Join(",", valores.Select(v => $"'{v.Replace("'", "''")}'"))})";

    public static void ApplyDecConfiguration(this ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DecVocabulario>(entity =>
        {
            entity.ToTable("dec_vocabulario", t =>
            {
                t.HasCheckConstraint("ck_dec_vocabulario_lista", EmLista("lista", DecDominios.Lista.Todas));
                t.HasCheckConstraint("ck_dec_vocabulario_categoria",
                    "categoria IS NULL OR " + EmLista("categoria", DecDominios.Categoria.Todas));
                // Categoria e "conta como suspensão" são só dos desfechos, e andam juntas
                t.HasCheckConstraint("ck_dec_vocabulario_desfecho",
                    $"(lista = '{DecDominios.Lista.Desfechos}' AND categoria IS NOT NULL AND conta_como_suspensao IS NOT NULL) "
                    + $"OR (lista <> '{DecDominios.Lista.Desfechos}' AND categoria IS NULL AND conta_como_suspensao IS NULL)");
            });

            entity.HasKey(v => v.Id).HasName("pk_dec_vocabulario");
            entity.Property(v => v.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(v => v.Lista).HasColumnName("lista").HasMaxLength(20).IsRequired();
            entity.Property(v => v.Nome).HasColumnName("nome").HasMaxLength(120).IsRequired();
            entity.Property(v => v.NomeNormalizado).HasColumnName("nome_normalizado").HasMaxLength(120).IsRequired();
            entity.Property(v => v.Descricao).HasColumnName("descricao").HasMaxLength(500);
            entity.Property(v => v.Ordem).HasColumnName("ordem");
            entity.Property(v => v.Ativo).HasColumnName("ativo");
            entity.Property(v => v.Categoria).HasColumnName("categoria").HasMaxLength(20);
            entity.Property(v => v.ContaComoSuspensao).HasColumnName("conta_como_suspensao");

            // Nome repetido na lista (sem caixa e sem acento) não entra
            entity.HasIndex(v => new { v.Lista, v.NomeNormalizado }).IsUnique().HasDatabaseName("ux_dec_vocabulario_nome");
            entity.HasIndex(v => new { v.Lista, v.Ordem }).HasDatabaseName("ix_dec_vocabulario_lista_ordem");
        });

        modelBuilder.Entity<DecProcesso>(entity =>
        {
            entity.ToTable("dec_processo");
            entity.HasKey(p => p.Id).HasName("pk_dec_processo");
            entity.Property(p => p.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(p => p.Numero).HasColumnName("numero").HasMaxLength(40).IsRequired();
            entity.Property(p => p.NumeroNormalizado).HasColumnName("numero_normalizado").HasMaxLength(40).IsRequired();
            entity.Property(p => p.EmissorId).HasColumnName("emissor_id");
            entity.Property(p => p.OrgaoSigla).HasColumnName("orgao_sigla").HasMaxLength(40).IsRequired();
            entity.Property(p => p.OrgaoNome).HasColumnName("orgao_nome").HasMaxLength(200);
            entity.Property(p => p.Licitacao).HasColumnName("licitacao").HasMaxLength(200);
            entity.Property(p => p.Modalidade).HasColumnName("modalidade").HasMaxLength(200);
            entity.Property(p => p.Objeto).HasColumnName("objeto").HasMaxLength(1000).IsRequired();
            entity.Property(p => p.ValorEstimado).HasColumnName("valor_estimado").HasPrecision(18, 2);
            entity.Property(p => p.Relator).HasColumnName("relator").HasMaxLength(200);
            entity.Property(p => p.Situacao).HasColumnName("situacao").HasMaxLength(1000);
            entity.Property(p => p.CriadoEm).HasColumnName("criado_em");
            entity.Property(p => p.CriadoPor).HasColumnName("criado_por").HasMaxLength(200).IsRequired();
            entity.Property(p => p.AlteradoEm).HasColumnName("alterado_em");
            entity.Property(p => p.AlteradoPor).HasColumnName("alterado_por").HasMaxLength(200).IsRequired();

            entity.HasIndex(p => p.NumeroNormalizado).IsUnique().HasDatabaseName("ux_dec_processo_numero");
            entity.HasIndex(p => p.EmissorId).HasDatabaseName("ix_dec_processo_emissor");

            entity.HasOne(p => p.Emissor).WithMany().HasForeignKey(p => p.EmissorId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_dec_processo_emissor");
        });

        modelBuilder.Entity<DecProcessoTermo>(entity =>
        {
            entity.ToTable("dec_processo_termo");
            entity.HasKey(t => new { t.ProcessoId, t.TermoId }).HasName("pk_dec_processo_termo");
            entity.Property(t => t.ProcessoId).HasColumnName("processo_id");
            entity.Property(t => t.TermoId).HasColumnName("termo_id");
            entity.Property(t => t.Ordem).HasColumnName("ordem");
            entity.HasIndex(t => t.TermoId).HasDatabaseName("ix_dec_processo_termo_termo");

            entity.HasOne<DecProcesso>().WithMany(p => p.Termos).HasForeignKey(t => t.ProcessoId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_dec_processo_termo_processo");
            entity.HasOne(t => t.Termo).WithMany().HasForeignKey(t => t.TermoId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_dec_processo_termo_termo");
        });

        modelBuilder.Entity<DecDocumento>(entity =>
        {
            entity.ToTable("dec_documento", t =>
            {
                t.HasCheckConstraint("ck_dec_documento_situacao", EmLista("situacao", DecDominios.Situacao.Todas));
                // Fora da importação, o documento sempre tem o PDF (tamanho e resumo do conteúdo)
                t.HasCheckConstraint("ck_dec_documento_arquivo",
                    $"situacao = '{DecDominios.Situacao.AguardandoPdf}' OR (tamanho_bytes IS NOT NULL AND sha256 IS NOT NULL)");
            });

            entity.HasKey(d => d.Id).HasName("pk_dec_documento");
            entity.Property(d => d.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(d => d.ProcessoId).HasColumnName("processo_id");
            entity.Property(d => d.NomeArquivo).HasColumnName("nome_arquivo").HasMaxLength(255).IsRequired();
            entity.Property(d => d.TamanhoBytes).HasColumnName("tamanho_bytes");
            entity.Property(d => d.Sha256).HasColumnName("sha256").HasMaxLength(64);
            entity.Property(d => d.Situacao).HasColumnName("situacao").HasMaxLength(30).IsRequired();
            entity.Property(d => d.Mensagem).HasColumnName("mensagem").HasMaxLength(1000);
            entity.Property(d => d.TipoId).HasColumnName("tipo_id");
            entity.Property(d => d.Numero).HasColumnName("numero").HasMaxLength(120);
            entity.Property(d => d.Data).HasColumnName("data");
            entity.Property(d => d.Sessao).HasColumnName("sessao").HasMaxLength(120);
            entity.Property(d => d.Unidade).HasColumnName("unidade").HasMaxLength(200);
            entity.Property(d => d.Resumo).HasColumnName("resumo").HasMaxLength(2000);
            entity.Property(d => d.Pontos).HasColumnName("pontos").HasColumnType("jsonb").IsRequired();
            entity.Property(d => d.Sugestao).HasColumnName("sugestao").HasColumnType("jsonb");
            entity.Property(d => d.Detalhe).HasColumnName("detalhe").HasColumnType("jsonb");
            entity.Property(d => d.TermosForaDoVocabulario).HasColumnName("termos_fora_vocabulario").HasColumnType("jsonb").IsRequired();
            entity.Property(d => d.RespostaIa).HasColumnName("resposta_ia");
            entity.Property(d => d.ModeloIa).HasColumnName("modelo_ia").HasMaxLength(200);
            entity.Property(d => d.LidoEm).HasColumnName("lido_em");
            entity.Property(d => d.LeituraParcial).HasColumnName("leitura_parcial");
            entity.Property(d => d.NumeroProcessoTexto).HasColumnName("numero_processo_texto").HasMaxLength(40);
            entity.Property(d => d.TrechoSigilo).HasColumnName("trecho_sigilo").HasMaxLength(1000);
            entity.Property(d => d.SigiloLiberadoPor).HasColumnName("sigilo_liberado_por").HasMaxLength(200);
            entity.Property(d => d.SigiloLiberadoEm).HasColumnName("sigilo_liberado_em");
            entity.Property(d => d.IndiciosConferidos).HasColumnName("indicios_conferidos");
            entity.Property(d => d.Tentativas).HasColumnName("tentativas");
            entity.Property(d => d.ProximaTentativaEm).HasColumnName("proxima_tentativa_em");
            entity.Property(d => d.BloqueadoAte).HasColumnName("bloqueado_ate");
            // Quem gravar o resultado da leitura com a marca vencida (outra réplica pegou de
            // novo, ou o documento foi excluído) é recusado
            entity.Property(d => d.BloqueioId).HasColumnName("bloqueio_id").IsConcurrencyToken();
            entity.Property(d => d.Importado).HasColumnName("importado");
            entity.Property(d => d.EnviadoPor).HasColumnName("enviado_por").HasMaxLength(200).IsRequired();
            entity.Property(d => d.EnviadoEm).HasColumnName("enviado_em");
            entity.Property(d => d.AtualizadoEm).HasColumnName("atualizado_em");
            entity.Property(d => d.PublicadoPor).HasColumnName("publicado_por").HasMaxLength(200);
            entity.Property(d => d.PublicadoEm).HasColumnName("publicado_em");

            // Mesmo conteúdo (SHA-256) não entra duas vezes
            entity.HasIndex(d => d.Sha256).IsUnique().HasFilter("sha256 IS NOT NULL").HasDatabaseName("ux_dec_documento_sha256");
            // A importação não repete o documento do índice antigo (processo + nome do arquivo).
            // Só entre os importados: dois PDFs diferentes enviados com o mesmo nome no mesmo
            // processo são documentos distintos (o SHA-256 já barra o conteúdo repetido)
            entity.HasIndex(d => new { d.ProcessoId, d.NomeArquivo }).IsUnique().HasFilter("importado")
                .HasDatabaseName("ux_dec_documento_processo_nome");
            // A fila e a lista por situação
            entity.HasIndex(d => new { d.Situacao, d.EnviadoEm }).HasDatabaseName("ix_dec_documento_situacao");
            entity.HasIndex(d => d.ProcessoId).HasDatabaseName("ix_dec_documento_processo");
            entity.HasIndex(d => d.TipoId).HasDatabaseName("ix_dec_documento_tipo");

            entity.HasOne(d => d.Processo).WithMany().HasForeignKey(d => d.ProcessoId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_dec_documento_processo");
            entity.HasOne(d => d.Tipo).WithMany().HasForeignKey(d => d.TipoId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_dec_documento_tipo");
        });

        modelBuilder.Entity<DecDocumentoDesfecho>(entity =>
        {
            entity.ToTable("dec_documento_desfecho");
            entity.HasKey(d => new { d.DocumentoId, d.TermoId }).HasName("pk_dec_documento_desfecho");
            entity.Property(d => d.DocumentoId).HasColumnName("documento_id");
            entity.Property(d => d.TermoId).HasColumnName("termo_id");
            entity.Property(d => d.Ordem).HasColumnName("ordem");
            entity.HasIndex(d => d.TermoId).HasDatabaseName("ix_dec_documento_desfecho_termo");

            entity.HasOne<DecDocumento>().WithMany(d => d.Desfechos).HasForeignKey(d => d.DocumentoId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_dec_documento_desfecho_documento");
            entity.HasOne(d => d.Termo).WithMany().HasForeignKey(d => d.TermoId)
                .OnDelete(DeleteBehavior.Restrict).HasConstraintName("fk_dec_documento_desfecho_termo");
        });

        // Binário e texto em tabelas separadas, sem navegação do lado do documento
        modelBuilder.Entity<DecDocumentoArquivo>(entity =>
        {
            entity.ToTable("dec_documento_arquivo");
            entity.HasKey(a => a.DocumentoId).HasName("pk_dec_documento_arquivo");
            entity.Property(a => a.DocumentoId).HasColumnName("documento_id").ValueGeneratedNever();
            entity.Property(a => a.Conteudo).HasColumnName("conteudo").HasColumnType("bytea").IsRequired();
            entity.HasOne<DecDocumento>().WithOne().HasForeignKey<DecDocumentoArquivo>(a => a.DocumentoId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_dec_documento_arquivo_documento");
        });

        modelBuilder.Entity<DecDocumentoTexto>(entity =>
        {
            entity.ToTable("dec_documento_texto");
            entity.HasKey(a => a.DocumentoId).HasName("pk_dec_documento_texto");
            entity.Property(a => a.DocumentoId).HasColumnName("documento_id").ValueGeneratedNever();
            entity.Property(a => a.Texto).HasColumnName("texto").IsRequired();
            entity.Property(a => a.ExtraidoEm).HasColumnName("extraido_em");
            entity.HasOne<DecDocumento>().WithOne().HasForeignKey<DecDocumentoTexto>(a => a.DocumentoId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_dec_documento_texto_documento");
        });

        // Dicionário das recomendações
        modelBuilder.Entity<DecRecomendacao>(entity =>
        {
            entity.ToTable("dec_recomendacao");
            entity.HasKey(r => r.Id).HasName("pk_dec_recomendacao");
            entity.Property(r => r.Id).HasColumnName("id").UseIdentityByDefaultColumn();
            entity.Property(r => r.Texto).HasColumnName("texto").HasMaxLength(1000).IsRequired();
            entity.Property(r => r.TemaId).HasColumnName("tema_id");
            entity.Property(r => r.CriadoEm).HasColumnName("criado_em");
            entity.HasIndex(r => r.TemaId).HasDatabaseName("ix_dec_recomendacao_tema");
            entity.HasOne(r => r.Tema).WithMany().HasForeignKey(r => r.TemaId)
                .OnDelete(DeleteBehavior.SetNull).HasConstraintName("fk_dec_recomendacao_tema");
        });

        modelBuilder.Entity<DecRecomendacaoOrigem>(entity =>
        {
            entity.ToTable("dec_recomendacao_origem");
            entity.HasKey(o => new { o.Hash, o.Parte }).HasName("pk_dec_recomendacao_origem");
            entity.Property(o => o.Hash).HasColumnName("hash").HasMaxLength(64);
            entity.Property(o => o.Parte).HasColumnName("parte").ValueGeneratedNever();
            entity.Property(o => o.RecomendacaoId).HasColumnName("recomendacao_id");
            entity.Property(o => o.CriadoEm).HasColumnName("criado_em");
            entity.HasIndex(o => o.RecomendacaoId).HasDatabaseName("ix_dec_recomendacao_origem_recomendacao");
            entity.HasOne(o => o.Recomendacao).WithMany().HasForeignKey(o => o.RecomendacaoId)
                .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_dec_recomendacao_origem_recomendacao");
        });

        // LEGADO: contador do antigo limite diário de envio; mantido no modelo para não exigir migration
        modelBuilder.Entity<DecEnvioDiario>(entity =>
        {
            entity.ToTable("dec_envio_diario", t =>
                t.HasCheckConstraint("ck_dec_envio_diario_quantidade", "quantidade >= 0"));
            entity.HasKey(e => new { e.Usuario, e.Dia }).HasName("pk_dec_envio_diario");
            entity.Property(e => e.Usuario).HasColumnName("usuario").HasMaxLength(200);
            entity.Property(e => e.Dia).HasColumnName("dia");
            // Cinto de segurança além da trava de linha (e a garantia no provedor dos testes)
            entity.Property(e => e.Quantidade).HasColumnName("quantidade").IsConcurrencyToken();
        });
    }
}
