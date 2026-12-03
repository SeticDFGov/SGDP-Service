using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace service.Decisoes;

/// <summary>
/// Limite de CONCORRÊNCIA dos PDFs da página pública (singleton): no máximo
/// DownloadsSimultaneos saindo ao mesmo tempo, com uma fila curta (FilaDownloads); quem não
/// cabe na fila recebe 429. Soma-se ao limite por IP da janela de um minuto (Program.cs),
/// que não segura muitos downloads grandes abertos de IPs diferentes.
/// </summary>
public sealed class DecLimiteDownloads : IDisposable
{
    private readonly ConcurrencyLimiter _limitador;

    public DecLimiteDownloads(IOptions<DecOpcoes> opcoes)
        : this(opcoes.Value.Publico.DownloadsSimultaneos, opcoes.Value.Publico.FilaDownloads)
    {
    }

    public DecLimiteDownloads(int simultaneos, int fila)
    {
        _limitador = new ConcurrencyLimiter(new ConcurrencyLimiterOptions
        {
            PermitLimit = Math.Max(1, simultaneos),
            QueueLimit = Math.Max(0, fila),
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst
        });
    }

    /// <summary>Uma vaga (IsAcquired false quando nem a fila tem lugar). Devolva com Dispose.</summary>
    public ValueTask<RateLimitLease> EntrarAsync(CancellationToken ct) => _limitador.AcquireAsync(1, ct);

    public void Dispose() => _limitador.Dispose();
}
