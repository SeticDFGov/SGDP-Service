using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace service.Decisoes;

/// <summary>
/// Serviço de fundo da fila de leitura do módulo Decisões. Processa um documento por vez,
/// sem esperar enquanto houver fila, e consulta a cada <c>Decisoes:Fila:IntervaloSegundos</c>
/// quando ela está vazia. Regra do deploy: sem as tabelas dec_ (o PR publica o código antes
/// da migration), registra um aviso uma vez só e volta a olhar a cada minuto, sem erro no log
/// a cada volta. Nunca derruba a API e nunca registra o texto do documento.
/// </summary>
public sealed class DecFilaHostedService : BackgroundService
{
    public static readonly TimeSpan EsperaSemTabela = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan EsperaDepoisDeErro = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _escopos;
    private readonly IOptionsMonitor<DecOpcoes> _opcoes;
    private readonly ILogger<DecFilaHostedService> _logger;
    private bool _avisouSemTabela;
    private string? _ultimoErro;

    public DecFilaHostedService(IServiceScopeFactory escopos, IOptionsMonitor<DecOpcoes> opcoes, ILogger<DecFilaHostedService> logger)
    {
        _escopos = escopos;
        _opcoes = opcoes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Sai do caminho do boot antes de qualquer trabalho
        await Task.Yield();

        while (!stoppingToken.IsCancellationRequested)
        {
            var espera = await UmaVoltaAsync(stoppingToken);
            if (espera == TimeSpan.Zero) continue;
            try
            {
                await Task.Delay(espera, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Uma volta: zero quando processou (a próxima vem logo), senão quanto esperar.</summary>
    public async Task<TimeSpan> UmaVoltaAsync(CancellationToken ct)
    {
        var intervalo = TimeSpan.FromSeconds(Math.Max(1, _opcoes.CurrentValue.Fila.IntervaloSegundos));
        try
        {
            using var escopo = _escopos.CreateScope();
            var processador = escopo.ServiceProvider.GetRequiredService<DecFilaProcessador>();
            var processou = await processador.ProcessarProximoAsync(ct);
            if (_avisouSemTabela)
            {
                _logger.LogInformation("Decisões: as tabelas do módulo apareceram; a fila de leitura começou.");
                _avisouSemTabela = false;
            }
            _ultimoErro = null;
            return processou ? TimeSpan.Zero : intervalo;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return intervalo;
        }
        catch (Exception ex) when (DecBanco.TabelaAusente(ex))
        {
            if (!_avisouSemTabela)
            {
                _logger.LogWarning("Decisões: as tabelas do módulo ainda não existem (migration pendente). A fila de leitura espera e tenta de novo a cada minuto.");
                _avisouSemTabela = true;
            }
            return EsperaSemTabela;
        }
        catch (Exception ex)
        {
            // Mesmo erro seguido (banco fora do ar, por exemplo) vai ao log uma vez
            var assinatura = ex.GetType().FullName + ":" + ex.Message;
            if (assinatura != _ultimoErro)
            {
                _logger.LogError("Decisões: erro na fila de leitura ({Tipo}: {Mensagem}). Nova tentativa em 30 segundos.", ex.GetType().Name, ex.Message);
                _ultimoErro = assinatura;
            }
            return EsperaDepoisDeErro;
        }
    }
}
