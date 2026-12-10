using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Models;

namespace service.Decisoes;

/// <summary>
/// Mantém o dicionário das recomendações: olha ao iniciar e a cada minuto se há determinação ou
/// lição publicada que a IA ainda não tratou (decisão nova ou editada) e só então a chama. Fica
/// fora da fila de leitura para não segurar os PDFs. Nunca derruba a API.
/// </summary>
public sealed class DecRecomendacoesHostedService : BackgroundService
{
    public static readonly TimeSpan Intervalo = TimeSpan.FromMinutes(1);

    /// <summary>Espera depois de falhas seguidas (a última se repete).</summary>
    public static readonly TimeSpan[] Esperas = { TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1) };

    private readonly IServiceScopeFactory _escopos;
    private readonly IOptionsMonitor<DecOpcoes> _opcoes;
    private readonly ILogger<DecRecomendacoesHostedService> _logger;
    private int _falhas;
    private bool _tabelas;

    public DecRecomendacoesHostedService(IServiceScopeFactory escopos, IOptionsMonitor<DecOpcoes> opcoes, ILogger<DecRecomendacoesHostedService> logger)
    {
        _escopos = escopos;
        _opcoes = opcoes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!stoppingToken.IsCancellationRequested)
        {
            var espera = await UmaVoltaAsync(stoppingToken);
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

    /// <summary>Uma volta: zero quando tratou um lote (pode haver outro), senão quanto esperar.</summary>
    public async Task<TimeSpan> UmaVoltaAsync(CancellationToken ct)
    {
        if (!_opcoes.CurrentValue.Ia.Configurada) return Intervalo;
        try
        {
            using var escopo = _escopos.CreateScope();
            // Antes da migration: confere sem erro no log do EF e espera
            if (!_tabelas && !await TabelasExistemAsync(escopo.ServiceProvider.GetRequiredService<AppDbContext>(), ct)) return Intervalo;
            _tabelas = true;
            var tratou = await escopo.ServiceProvider.GetRequiredService<DecRecomendacoesService>().ProcessarLoteAsync(ct);
            _falhas = 0;
            return tratou ? TimeSpan.Zero : Intervalo;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Intervalo;
        }
        catch (Exception ex)
        {
            var espera = Esperas[Math.Min(_falhas++, Esperas.Length - 1)];
            // Só as exceções do módulo levam a mensagem (nenhuma tem texto de documento)
            var motivo = ex is DecIaFalhouException or DecRespostaIaInvalidaException ? ex.Message : ex.GetType().Name;
            _logger.LogWarning("Decisões: o dicionário de recomendações falhou ({Motivo}). Nova tentativa em {Minutos} min.", motivo, espera.TotalMinutes);
            return espera;
        }
    }

    private static async Task<bool> TabelasExistemAsync(AppDbContext context, CancellationToken ct)
    {
        if (!context.Database.IsNpgsql()) return true;
        await context.Database.OpenConnectionAsync(ct);
        try
        {
            await using var comando = context.Database.GetDbConnection().CreateCommand();
            comando.CommandText = "SELECT to_regclass('dec_recomendacao_origem') IS NOT NULL";
            return await comando.ExecuteScalarAsync(ct) is true;
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }
}
