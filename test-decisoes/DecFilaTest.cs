using api.Decisoes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Models;
using Models.Decisoes;
using service.Decisoes;

namespace test.decisoes;

/// <summary>Fila de leitura: escolha, retomada, tentativas, barreira, sem texto, IA desligada e leitura parcial.</summary>
public class DecFilaTest : DecTestBase
{
    private const string TextoBom =
        "TRIBUNAL DE CONTAS DO DISTRITO FEDERAL. PROCESSO Nº 00600-00006975/2026-11-e. Decisão sobre o pregão eletrônico do DETRAN, "
        + "que trata de monitoramento de tráfego e fiscalização eletrônica, com determinações ao órgão sobre o estudo técnico preliminar.";

    private const string RespostaBoa = """
        { "processo": "00600-00006975/2026-11-e", "emissor": "TCDF", "areas": ["Inteligência Artificial", "Blockchain"],
          "eixos": ["Planejamento e ETP"], "tipo": "Decisão", "numero": "Decisão nº 1/2026", "data": "2026-06-26",
          "desfechos": ["Suspensão cautelar"], "resumo": "Suspende o pregão.", "pontos": ["ETP sem estudo"], "indicios_sigilo": [] }
        """;

    public DecFilaTest()
    {
        Extrator.Texto = TextoBom;
    }

    private DecFilaProcessador FilaEm(DateTime agora)
    {
        var f = Fila();
        f.Agora = () => agora;
        return f;
    }

    [Fact]
    public async Task FilaVazia_DevolveFalso()
    {
        Semear(DecDominios.Situacao.AguardandoConferencia);
        Assert.False(await Fila().ProcessarProximoAsync(CancellationToken.None));
    }

    [Fact]
    public async Task PegaOMaisAntigo_ELevaAteAConferencia()
    {
        var novo = Semear(DecDominios.Situacao.Recebido, "novo.pdf", enviadoEm: DateTime.UtcNow);
        var antigo = Semear(DecDominios.Situacao.Recebido, "antigo.pdf", enviadoEm: DateTime.UtcNow.AddHours(-1));
        Ia.Respostas.Enqueue(RespostaBoa);

        Assert.True(await Fila().ProcessarProximoAsync(CancellationToken.None));

        var d = Doc(antigo);
        Assert.Equal(DecDominios.Situacao.AguardandoConferencia, d.Situacao);
        Assert.Equal(DecDominios.Situacao.Recebido, Doc(novo).Situacao);
        Assert.Equal(1, d.Tentativas);
        Assert.Null(d.BloqueioId);
        Assert.Equal("deepseek-flash", d.ModeloIa);
        Assert.Equal(RespostaBoa, d.RespostaIa);
        Assert.False(d.LeituraParcial);
        Assert.Equal("00600-00006975/2026-11-e", d.NumeroProcessoTexto);
        Assert.Contains("Tecnologia: Blockchain", DecMapa.Lista(d.TermosForaDoVocabulario));
        var s = DecMapa.Sugestao(d.Sugestao)!;
        Assert.Equal(EmissorTcdf, s.EmissorId);
        Assert.Equal(new List<long> { TecIa }, s.TecnologiaIds);

        // O formulário vem preenchido com a sugestão
        Assert.Equal(TipoDecisao, d.TipoId);
        Assert.Equal("Suspende o pregão.", d.Resumo);
        Assert.Equal(new DateOnly(2026, 6, 26), d.Data);
        Assert.Equal(DesfSuspensao, Assert.Single(d.Desfechos).TermoId);

        // O texto extraído fica guardado, à parte
        using var c = NovoContexto();
        Assert.Equal(TextoBom, c.DecDocumentoTextos.Single(t => t.DocumentoId == antigo).Texto);
    }

    [Fact]
    public async Task NaoPegaLendoComBloqueioValido_RetomaOVencido()
    {
        var agora = DateTime.UtcNow;
        var valido = Semear(DecDominios.Situacao.Lendo, "valido.pdf", enviadoEm: agora.AddHours(-2));
        var vencido = Semear(DecDominios.Situacao.Lendo, "vencido.pdf", enviadoEm: agora.AddHours(-1));
        Bloqueio(valido, agora.AddMinutes(5), 1);
        Bloqueio(vencido, agora.AddMinutes(-1), 1);
        Ia.Respostas.Enqueue(RespostaBoa);

        Assert.True(await FilaEm(agora).ProcessarProximoAsync(CancellationToken.None));
        Assert.Equal(DecDominios.Situacao.Lendo, Doc(valido).Situacao);
        Assert.Equal(DecDominios.Situacao.AguardandoConferencia, Doc(vencido).Situacao);
        Assert.Equal(2, Doc(vencido).Tentativas);
        Assert.False(await FilaEm(agora).ProcessarProximoAsync(CancellationToken.None));
    }

    [Fact]
    public async Task RetomadaQueJaGastouAsTresTentativas_VaiParaFalhou()
    {
        var agora = DateTime.UtcNow;
        var id = Semear(DecDominios.Situacao.Lendo);
        Bloqueio(id, agora.AddMinutes(-1), DecFilaProcessador.MaxTentativas);

        await FilaEm(agora).ProcessarProximoAsync(CancellationToken.None);
        Assert.Equal(DecDominios.Situacao.Falhou, Doc(id).Situacao);
        Assert.Empty(Ia.Pedidos);
    }

    private void Bloqueio(long id, DateTime ate, int tentativas)
    {
        var d = Context.DecDocumentos.Single(x => x.Id == id);
        d.BloqueadoAte = ate;
        d.BloqueioId = Guid.NewGuid();
        d.Tentativas = tentativas;
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
    }

    [Fact]
    public async Task TresTentativasComEsperaCrescente_DepoisFalhou()
    {
        var agora = new DateTime(2026, 12, 3, 13, 0, 0, DateTimeKind.Utc);
        var id = Semear(DecDominios.Situacao.Recebido, enviadoEm: agora.AddMinutes(-1));
        Ia.Respostas.Enqueue(new DecIaFalhouException("O serviço de IA respondeu com erro (HTTP 502)."));
        Ia.Respostas.Enqueue("   ");    // conteúdo em branco com finish_reason stop: conta tentativa
        Ia.Respostas.Enqueue("sem json nenhum");

        await FilaEm(agora).ProcessarProximoAsync(CancellationToken.None);
        var d1 = Doc(id);
        Assert.Equal(DecDominios.Situacao.Recebido, d1.Situacao);
        Assert.Equal(1, d1.Tentativas);
        Assert.Equal(agora + DecFilaProcessador.Esperas[0], d1.ProximaTentativaEm);
        Assert.Contains("HTTP 502", d1.Mensagem);

        // Antes da espera, nada a fazer
        Assert.False(await FilaEm(agora.AddSeconds(10)).ProcessarProximoAsync(CancellationToken.None));

        var t2 = agora + DecFilaProcessador.Esperas[0];
        await FilaEm(t2).ProcessarProximoAsync(CancellationToken.None);
        var d2 = Doc(id);
        Assert.Equal(2, d2.Tentativas);
        Assert.Equal(t2 + DecFilaProcessador.Esperas[1], d2.ProximaTentativaEm);
        Assert.Contains("branco", d2.Mensagem);

        await FilaEm(t2 + DecFilaProcessador.Esperas[1]).ProcessarProximoAsync(CancellationToken.None);
        var d3 = Doc(id);
        Assert.Equal(DecDominios.Situacao.Falhou, d3.Situacao);
        Assert.Equal(3, d3.Tentativas);
        Assert.Contains("3 vezes", d3.Mensagem);
        Assert.Equal(3, Ia.Pedidos.Count);
        Assert.Equal(1, Extrator.Chamadas);   // o texto foi extraído uma vez só
    }

    [Fact]
    public async Task SemTexto_NaoVaiAIa()
    {
        Extrator.Texto = "  \n 12 \n";
        var id = Semear(DecDominios.Situacao.Recebido);
        await Fila().ProcessarProximoAsync(CancellationToken.None);
        Assert.Equal(DecDominios.Situacao.SemTexto, Doc(id).Situacao);
        Assert.Empty(Ia.Pedidos);
    }

    [Fact]
    public async Task PdfQueNaoAbre_Falhou_SemNovaTentativa()
    {
        Extrator.Erro = new InvalidOperationException("estrutura quebrada");
        var id = Semear(DecDominios.Situacao.Recebido);
        await Fila().ProcessarProximoAsync(CancellationToken.None);
        Assert.Equal(DecDominios.Situacao.Falhou, Doc(id).Situacao);
        Assert.Empty(Ia.Pedidos);
    }

    [Fact]
    public async Task Barreira_RetemSemChamarAIa_ELiberadoPassaDireto()
    {
        Extrator.Texto = TextoBom + " Documento com chancela de sigilo.";
        var id = Semear(DecDominios.Situacao.Recebido);
        await Fila().ProcessarProximoAsync(CancellationToken.None);
        var d = Doc(id);
        Assert.Equal(DecDominios.Situacao.RetidoSigilo, d.Situacao);
        Assert.Contains("chancela de sigilo", d.TrechoSigilo);
        Assert.Empty(Ia.Pedidos);

        Context.ChangeTracker.Clear();
        await Documentos().LiberarSigiloAsync(id, Email);
        Ia.Respostas.Enqueue(RespostaBoa);
        await Fila().ProcessarProximoAsync(CancellationToken.None);
        Assert.Equal(DecDominios.Situacao.AguardandoConferencia, Doc(id).Situacao);
        Assert.Null(Doc(id).TrechoSigilo);
        Assert.Single(Ia.Pedidos);
    }

    [Fact]
    public async Task IaDesligada_VaiParaAConferenciaSemSugestao()
    {
        Opcoes.CurrentValue.Ia = new DecOpcoesIa();
        var id = Semear(DecDominios.Situacao.Recebido);
        await Fila().ProcessarProximoAsync(CancellationToken.None);
        var d = Doc(id);
        Assert.Equal(DecDominios.Situacao.AguardandoConferencia, d.Situacao);
        Assert.Null(d.Sugestao);
        Assert.Contains("desligada", d.Mensagem);
        Assert.Empty(Ia.Pedidos);
    }

    [Fact]
    public async Task TextoAcimaDoLimite_LeituraParcial_ComecoEFim()
    {
        Opcoes.CurrentValue.Ia.LimiteCaracteres = 2000;
        Extrator.Texto = "EMENTA " + TextoBom + new string('x', 20000) + " DISPOSITIVO FINAL";
        Ia.Respostas.Enqueue(RespostaBoa);
        var id = Semear(DecDominios.Situacao.Recebido);
        await Fila().ProcessarProximoAsync(CancellationToken.None);

        Assert.True(Doc(id).LeituraParcial);
        var usuario = Assert.Single(Ia.Pedidos).Usuario;
        Assert.Contains("EMENTA", usuario);
        Assert.Contains("DISPOSITIVO FINAL", usuario);
        Assert.Contains("em parte", usuario);
    }

    [Fact]
    public async Task LerDeNovo_SubstituiASugestao_MasNaoOQueFoiSalvo()
    {
        Ia.Respostas.Enqueue(RespostaBoa);
        var id = Semear(DecDominios.Situacao.Recebido);
        await Fila().ProcessarProximoAsync(CancellationToken.None);
        Context.ChangeTracker.Clear();
        await Documentos().SalvarAsync(id, new DecDocumentoForm { Resumo = "Escrito pela pessoa.", TipoId = TipoInformacao }, Email, false);
        Context.ChangeTracker.Clear();
        await Documentos().LerDeNovoAsync(id);

        Ia.Respostas.Enqueue(RespostaBoa.Replace("Suspende o pregão.", "Outra leitura."));
        await Fila().ProcessarProximoAsync(CancellationToken.None);
        var d = Doc(id);
        Assert.Equal("Escrito pela pessoa.", d.Resumo);
        Assert.Equal(TipoInformacao, d.TipoId);
        Assert.Equal("Outra leitura.", DecMapa.Sugestao(d.Sugestao)!.Resumo);
    }

    [Fact]
    public async Task ProcessoJaCadastrado_VaiNoPedidoAIa()
    {
        var processo = await ProcessoAsync();
        Ia.Respostas.Enqueue(RespostaBoa);
        Semear(DecDominios.Situacao.Recebido);
        await Fila().ProcessarProximoAsync(CancellationToken.None);
        var usuario = Assert.Single(Ia.Pedidos).Usuario;
        Assert.Contains("já cadastrado", usuario);
        Assert.Contains("Inteligência Artificial", usuario);
        Assert.True(processo > 0);
    }

    [Fact]
    public async Task DocumentoExcluidoDuranteALeitura_ResultadoDescartadoSemErro()
    {
        var id = Semear(DecDominios.Situacao.Recebido);
        Ia.Respostas.Enqueue(RespostaBoa);
        Ia.AoPedir = () =>
        {
            using var c = NovoContexto();
            c.DecDocumentos.Remove(c.DecDocumentos.Single(x => x.Id == id));
            c.SaveChanges();
        };

        Assert.True(await Fila().ProcessarProximoAsync(CancellationToken.None));
        using var c2 = NovoContexto();
        Assert.False(c2.DecDocumentos.Any(x => x.Id == id));
    }

    [Fact]
    public async Task OutraReplicaRetomou_ResultadoDescartado()
    {
        var id = Semear(DecDominios.Situacao.Recebido);
        Ia.Respostas.Enqueue(RespostaBoa);
        Ia.AoPedir = () =>
        {
            // Bloqueio vencido e retomado por outra réplica: o bloqueio_id mudou
            using var c = NovoContexto();
            c.DecDocumentos.Single(x => x.Id == id).BloqueioId = Guid.NewGuid();
            c.SaveChanges();
        };

        Assert.True(await Fila().ProcessarProximoAsync(CancellationToken.None));
        Assert.Equal(DecDominios.Situacao.Lendo, Doc(id).Situacao);
        Assert.Null(Doc(id).Sugestao);
    }

    // ── Serviço hospedado ──

    private sealed class LogContador : ILogger<DecFilaHostedService>
    {
        public List<(LogLevel Nivel, string Mensagem)> Linhas { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Linhas.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task ServicoHospedado_ProcessaEmSequencia_EEsperaQuandoAFilaEsvazia()
    {
        var servicos = new ServiceCollection();
        servicos.AddSingleton<IDecExtratorPdf>(Extrator);
        servicos.AddSingleton<IDecIaCliente>(Ia);
        servicos.AddSingleton<Microsoft.Extensions.Options.IOptionsMonitor<DecOpcoes>>(Opcoes);
        servicos.AddLogging();
        servicos.AddScoped(_ => NovoContexto());
        servicos.AddScoped<DecVocabularioService>();
        servicos.AddScoped<DecFilaProcessador>();
        var provedor = servicos.BuildServiceProvider();
        var log = new LogContador();
        var hospedado = new DecFilaHostedService(provedor.GetRequiredService<IServiceScopeFactory>(), Opcoes, log);

        Ia.Respostas.Enqueue(RespostaBoa);
        Semear(DecDominios.Situacao.Recebido);
        Assert.Equal(TimeSpan.Zero, await hospedado.UmaVoltaAsync(CancellationToken.None));
        Assert.Equal(TimeSpan.FromSeconds(5), await hospedado.UmaVoltaAsync(CancellationToken.None));
        Assert.DoesNotContain(log.Linhas, l => l.Nivel >= LogLevel.Warning);
    }
}
