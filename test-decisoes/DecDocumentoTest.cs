using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Models.Decisoes;
using service;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Envio, conferência, publicação, despublicação, ler de novo, liberação e exclusão.</summary>
public class DecDocumentoTest : DecTestBase
{
    // ── Envio ──

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task Envio_SemAsTresConfirmacoes_NaoGravaNada(bool a, bool b, bool c)
    {
        var form = new DecEnvioForm { ConfirmaSemChancelaSigilo = a, ConfirmaNaoSessaoReservada = b, ConfirmaSemValorSigiloso = c };
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().EnviarAsync(new[] { Arquivo("a.pdf") }, form, Email));
        Assert.Equal((int)ErrorCode.DecConfirmacoesFaltando, ex.Error.Code);
        Assert.Empty(Context.DecDocumentos);
    }

    [Fact]
    public async Task Envio_RecusaOQueNaoEhPdf_EOQuePassaDe25MB()
    {
        var naoPdf = System.Text.Encoding.ASCII.GetBytes("isto não é pdf");
        var r = await Documentos().EnviarAsync(new[]
        {
            new DecArquivoEnviado("planilha.xlsx", 10, PdfFalso("x")),
            new DecArquivoEnviado("falso.pdf", naoPdf.Length, naoPdf),
            new DecArquivoEnviado("grande.pdf", DecDocumentoService.LimiteArquivoBytes + 1, null),
            Arquivo("bom.pdf")
        }, Confirmado, Email);

        Assert.Equal(new[] { "recusado", "recusado", "recusado", "aceito" }, r.Select(x => x.Resultado));
        Assert.Contains("PDF", r[0].Mensagem);
        Assert.Contains("25 MB", r[2].Mensagem);
        var doc = Assert.Single(Context.DecDocumentos.AsNoTracking());
        Assert.Equal(DecDominios.Situacao.Recebido, doc.Situacao);
        Assert.Equal(Email, doc.EnviadoPor);
        Assert.Single(Context.DecDocumentoArquivos.AsNoTracking());
    }

    [Fact]
    public async Task Envio_MesmoConteudo_EhDuplicado_InclusiveNoMesmoLote()
    {
        var id = await EnviarAsync("original.pdf");
        var r = await Documentos().EnviarAsync(new[]
        {
            new DecArquivoEnviado("copia.pdf", 1, PdfFalso("original.pdf")),
            Arquivo("novo.pdf", "n1"),
            Arquivo("novo (1).pdf", "n1")
        }, Confirmado, Email);

        Assert.Equal(DecEnvioResultado.Duplicado, r[0].Resultado);
        Assert.Equal(id, r[0].DocumentoExistenteId);
        Assert.Contains("original.pdf", r[0].Mensagem);
        Assert.Equal(DecEnvioResultado.Aceito, r[1].Resultado);
        Assert.Equal(DecEnvioResultado.Duplicado, r[2].Resultado);
        Assert.Equal(r[1].DocumentoId, r[2].DocumentoExistenteId);
    }

    [Fact]
    public async Task Envio_NomeComCaminho_GuardaSoONome()
    {
        var r = await Documentos().EnviarAsync(new[] { Arquivo("..\\..\\pasta/Decisão nº 1.pdf") }, Confirmado, Email);
        Assert.Equal("Decisão nº 1.pdf", r.Single().NomeArquivo);
    }

    [Fact]
    public async Task Envio_MaisDeDezArquivos_EhRecusado()
    {
        var arquivos = Enumerable.Range(1, 11).Select(i => Arquivo($"{i}.pdf")).ToList();
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().EnviarAsync(arquivos, Confirmado, Email));
        Assert.Equal((int)ErrorCode.DecArquivoInvalido, ex.Error.Code);
    }

    // ── Lista ──

    [Fact]
    public async Task Lista_ContagensDeTodas_FiltroPorSituacao_ESituacaoDesconhecidaNaoAchaNada()
    {
        Semear(DecDominios.Situacao.Recebido, "a.pdf", enviadoEm: DateTime.UtcNow.AddMinutes(-3));
        Semear(DecDominios.Situacao.AguardandoConferencia, "b.pdf");
        Semear(DecDominios.Situacao.Falhou, "c.pdf");

        var todas = await Documentos().ListarAsync(new DecDocumentosConsulta());
        Assert.Equal(3, todas.Total);
        Assert.Equal(DecDominios.Situacao.Todas.Length, todas.Contagens.Count);
        Assert.Equal(1, todas.Contagens[DecDominios.Situacao.Falhou]);
        Assert.Equal(0, todas.Contagens[DecDominios.Situacao.Publicado]);

        var filtrada = await Documentos().ListarAsync(new DecDocumentosConsulta
        {
            Situacao = new List<string> { DecDominios.Situacao.Falhou, DecDominios.Situacao.AguardandoConferencia }
        });
        Assert.Equal(2, filtrada.Total);
        Assert.Equal(3, filtrada.Contagens.Values.Sum());

        var nada = await Documentos().ListarAsync(new DecDocumentosConsulta { Situacao = new List<string> { "inventada" } });
        Assert.Equal(0, nada.Total);

        var busca = await Documentos().ListarAsync(new DecDocumentosConsulta { Busca = "B.PDF" });
        Assert.Equal("b.pdf", Assert.Single(busca.Itens).NomeArquivo);
    }

    // ── Conferência e publicação ──

    [Theory]
    [InlineData(DecDominios.Situacao.Recebido)]
    [InlineData(DecDominios.Situacao.Lendo)]
    [InlineData(DecDominios.Situacao.RetidoSigilo)]
    [InlineData(DecDominios.Situacao.AguardandoPdf)]
    public async Task Salvar_ForaDasSituacoesEditaveis_Eh409(string situacao)
    {
        var id = Semear(situacao);
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, new DecDocumentoForm(), Email, false));
        Assert.Equal((int)ErrorCode.DecSituacaoInvalida, ex.Error.Code);
    }

    [Fact]
    public async Task Publicar_ExigeProcessoTipoDataEResumo_DizendoOQueFalta()
    {
        var id = Semear(DecDominios.Situacao.AguardandoConferencia);
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, new DecDocumentoForm { Resumo = "R." }, Email, true));
        Assert.Equal((int)ErrorCode.DecPublicacaoIncompleta, ex.Error.Code);
        Assert.Contains("o processo", ex.Message);
        Assert.Contains("o tipo", ex.Message);
        Assert.Contains("a data", ex.Message);
        Assert.DoesNotContain("o resumo", ex.Message);
        Assert.Equal(DecDominios.Situacao.AguardandoConferencia, Doc(id).Situacao);
    }

    [Fact]
    public async Task Rascunho_AceitaSemProcesso_EPublicarGravaQuemEQuando()
    {
        var processo = await ProcessoAsync();
        var id = Semear(DecDominios.Situacao.AguardandoConferencia);

        var rascunho = await Documentos().SalvarAsync(id, new DecDocumentoForm { Resumo = "Só o resumo." }, Email, false);
        Assert.Equal(DecDominios.Situacao.AguardandoConferencia, rascunho.Situacao);
        Assert.Null(rascunho.ProcessoId);

        Context.ChangeTracker.Clear();
        var publicado = await Documentos().SalvarAsync(id, FormCompleto(processo), Email, true);
        Assert.Equal(DecDominios.Situacao.Publicado, publicado.Situacao);
        Assert.Equal(Email, publicado.PublicadoPor);
        Assert.NotNull(publicado.PublicadoEm);
        Assert.Equal(new List<long> { DesfSuspensao }, publicado.DesfechoIds);
        Assert.Equal("DETRAN/DF", publicado.OrgaoSigla);
    }

    [Fact]
    public async Task Publicar_ComNovoProcesso_CriaELiga_EProcessoEExistenteJuntosEh400()
    {
        var id = Semear(DecDominios.Situacao.SemTexto);
        var form = FormCompleto(0);
        form.ProcessoId = null;
        form.NovoProcesso = new DecProcessoForm
        {
            Numero = "00060-00454657/2023-74", EmissorId = EmissorPgdf, OrgaoSigla = "PGDF", Objeto = "Parecer referencial",
            TemaIds = new List<long> { TemaPrecos }
        };
        var r = await Documentos().SalvarAsync(id, form, Email, true);
        Assert.Equal(DecDominios.Situacao.Publicado, r.Situacao);
        Assert.Equal("00060-00454657/2023-74", r.ProcessoNumero);

        var id2 = Semear(DecDominios.Situacao.AguardandoConferencia, "b.pdf");
        var ambos = FormCompleto(r.ProcessoId!.Value);
        ambos.NovoProcesso = form.NovoProcesso;
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id2, ambos, Email, false));
        Assert.Equal((int)ErrorCode.DecDadosInvalidos, ex.Error.Code);
    }

    [Fact]
    public async Task Publicar_ComIndicioDeSigiloDaIa_ExigeConferi()
    {
        var processo = await ProcessoAsync();
        var sugestao = DecMapa.Sugestao(new DecSugestaoIa { IndiciosSigilo = new List<string> { "valor estimado sigiloso" } });
        var id = Semear(DecDominios.Situacao.AguardandoConferencia, sugestao: sugestao);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, FormCompleto(processo), Email, true));
        Assert.Equal((int)ErrorCode.DecPublicacaoIncompleta, ex.Error.Code);
        Assert.Contains("indício", ex.Message);

        Context.ChangeTracker.Clear();
        var form = FormCompleto(processo);
        form.ConferiIndiciosSigilo = true;
        Assert.Equal(DecDominios.Situacao.Publicado, (await Documentos().SalvarAsync(id, form, Email, true)).Situacao);
    }

    [Fact]
    public async Task Salvar_ValidaPontosTermosETamanhos()
    {
        var id = Semear(DecDominios.Situacao.AguardandoConferencia);
        var sete = new DecDocumentoForm { Pontos = Enumerable.Range(1, 7).Select(i => $"p{i}").ToList() };
        Assert.Equal((int)ErrorCode.DecDadosInvalidos,
            (await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, sete, Email, false))).Error.Code);

        var tipoErrado = new DecDocumentoForm { TipoId = TecIa };
        Assert.Equal((int)ErrorCode.DecDadosInvalidos,
            (await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, tipoErrado, Email, false))).Error.Code);

        var longo = new DecDocumentoForm { Resumo = new string('r', 2001) };
        Assert.Equal((int)ErrorCode.DecDadosInvalidos,
            (await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, longo, Email, false))).Error.Code);
    }

    [Fact]
    public async Task Publicado_EditarValeNaHora_ENaoDeixaTirarORequisito()
    {
        var processo = await ProcessoAsync();
        var id = Semear(DecDominios.Situacao.AguardandoConferencia);
        await Documentos().SalvarAsync(id, FormCompleto(processo), Email, true);
        Context.ChangeTracker.Clear();

        var form = FormCompleto(processo);
        form.Resumo = "Resumo novo.";
        form.Processo = new DecAjusteProcesso { Situacao = "Suspenso.", TemaIds = new List<long> { TemaPrecos } };
        var r = await Documentos().SalvarAsync(id, form, Email, false);
        Assert.Equal(DecDominios.Situacao.Publicado, r.Situacao);
        Assert.Equal("Resumo novo.", r.Resumo);
        var p = await Processos().ObterAsync(processo);
        Assert.Equal("Suspenso.", p.Processo.Situacao);
        Assert.Equal(new List<long> { TecIa }, p.Processo.TecnologiaIds);
        Assert.Equal(new List<long> { TemaPrecos }, p.Processo.TemaIds);

        Context.ChangeTracker.Clear();
        form.Resumo = null;
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().SalvarAsync(id, form, Email, false));
        Assert.Equal((int)ErrorCode.DecPublicacaoIncompleta, ex.Error.Code);
    }

    [Fact]
    public async Task Despublicar_SoDoPublicado()
    {
        var processo = await ProcessoAsync();
        var id = Semear(DecDominios.Situacao.AguardandoConferencia);
        await Assert.ThrowsAsync<ApiException>(() => Documentos().DespublicarAsync(id));
        Context.ChangeTracker.Clear();
        await Documentos().SalvarAsync(id, FormCompleto(processo), Email, true);
        Context.ChangeTracker.Clear();
        Assert.Equal(DecDominios.Situacao.Despublicado, (await Documentos().DespublicarAsync(id)).Situacao);
    }

    [Theory]
    [InlineData(DecDominios.Situacao.Publicado)]
    [InlineData(DecDominios.Situacao.Lendo)]
    [InlineData(DecDominios.Situacao.AguardandoPdf)]
    public async Task LerDeNovo_Recusado(string situacao)
    {
        var id = Semear(situacao);
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().LerDeNovoAsync(id));
        Assert.Equal((int)ErrorCode.DecSituacaoInvalida, ex.Error.Code);
    }

    [Fact]
    public async Task LerDeNovo_VoltaARecebido_ZeraTentativas_EMantemOFormulario()
    {
        var id = Semear(DecDominios.Situacao.Falhou);
        await Documentos().SalvarAsync(id, new DecDocumentoForm { Resumo = "Meu resumo." }, Email, false);
        Context.ChangeTracker.Clear();
        var d = Context.DecDocumentos.Single(x => x.Id == id);
        d.Tentativas = 3;
        d.Mensagem = "falhou";
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var r = await Documentos().LerDeNovoAsync(id);
        Assert.Equal(DecDominios.Situacao.Recebido, r.Situacao);
        Assert.Equal("Meu resumo.", r.Resumo);
        Assert.Equal(0, Doc(id).Tentativas);
        Assert.Null(r.Mensagem);
    }

    [Fact]
    public async Task LiberarSigilo_SoDoRetido_RegistraQuemEQuando()
    {
        var outro = Semear(DecDominios.Situacao.AguardandoConferencia, "b.pdf");
        await Assert.ThrowsAsync<ApiException>(() => Documentos().LiberarSigiloAsync(outro, Email));

        var id = Semear(DecDominios.Situacao.RetidoSigilo);
        var r = await Documentos().LiberarSigiloAsync(id, Email);
        Assert.Equal(DecDominios.Situacao.Recebido, r.Situacao);
        Assert.Equal(Email, r.SigiloLiberadoPor);
        Assert.NotNull(r.SigiloLiberadoEm);
    }

    [Fact]
    public async Task Excluir_PublicadoEh409_ODemaisApagaComOBinario()
    {
        var processo = await ProcessoAsync();
        var publicado = Semear(DecDominios.Situacao.AguardandoConferencia, "p.pdf");
        await Documentos().SalvarAsync(publicado, FormCompleto(processo), Email, true);
        Context.ChangeTracker.Clear();
        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().ExcluirAsync(publicado));
        Assert.Equal((int)ErrorCode.DecSituacaoInvalida, ex.Error.Code);

        var id = Semear(DecDominios.Situacao.RetidoSigilo, "r.pdf");
        Context.DecDocumentoTextos.Add(new DecDocumentoTexto { DocumentoId = id, Texto = "texto", ExtraidoEm = DateTime.UtcNow });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
        await Documentos().ExcluirAsync(id);

        using var c = NovoContexto();
        Assert.False(c.DecDocumentos.Any(d => d.Id == id));
        Assert.False(c.DecDocumentoArquivos.Any(a => a.DocumentoId == id));
        Assert.False(c.DecDocumentoTextos.Any(a => a.DocumentoId == id));
        Assert.True(c.DecDocumentoArquivos.Any(a => a.DocumentoId == publicado));
    }

    [Fact]
    public async Task Obter_ProcessoSugerido_PeloNumeroAchadoNoTexto()
    {
        var processo = await ProcessoAsync("00600-00006975/2026-11-e");
        var id = Semear(DecDominios.Situacao.AguardandoConferencia);
        var d = Context.DecDocumentos.Single(x => x.Id == id);
        d.NumeroProcessoTexto = "00600 00006975/2026-11";
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        Assert.Equal(processo, (await Documentos().ObterAsync(id)).ProcessoSugeridoId);
    }

    [Fact]
    public async Task Pdf_DaConferenciaEmQualquerSituacao_EoPublicoSoDoPublicado()
    {
        var id = Semear(DecDominios.Situacao.AguardandoConferencia, "x.pdf");
        var info = await Documentos().InfoPdfAsync(id, somentePublicado: false);
        Assert.Equal("x.pdf", info.Nome);
        using var destino = new MemoryStream();
        await Documentos().CopiarPdfAsync(id, destino);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(destino.ToArray()));
        Assert.Equal(info.Tamanho, destino.Length);
        Assert.Equal(DecDocumentoService.Sha256(destino.ToArray()), info.Sha256);

        var ex = await Assert.ThrowsAsync<ApiException>(() => Documentos().InfoPdfAsync(id, somentePublicado: true));
        Assert.Equal((int)ErrorCode.DecNaoEncontrado, ex.Error.Code);
    }

    [Fact]
    public async Task Situacao_IaDesligadaSemUrlOuChave()
    {
        Assert.True((await Documentos().SituacaoAsync(Email)).IaConfigurada);
        Opcoes.CurrentValue.Ia.Chave = "";
        var s = await Documentos().SituacaoAsync(Email);
        Assert.False(s.IaConfigurada);
        Assert.Null(s.Modelo);
    }
}
