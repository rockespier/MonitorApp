using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MonitorApp.Core.Alerts;

namespace MonitorApp.Infrastructure.Alerts;

/// Cola en memoria de alertas: envía en orden, reintenta y nunca bloquea a quien encola.
public class AlertDispatcher(INotifier notifier, ILogger<AlertDispatcher> logger, TimeProvider time) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2)];

    private readonly Channel<AlertMessage> _queue = Channel.CreateUnbounded<AlertMessage>(new() { SingleReader = true });

    public virtual void Enqueue(AlertMessage message) => _queue.Writer.TryWrite(message);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var message in _queue.Reader.ReadAllAsync(stoppingToken))
                await DeliverAsync(message, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task DeliverAsync(AlertMessage message, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await notifier.SendAsync(message, ct);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                if (attempt >= RetryDelays.Length)
                {
                    logger.LogError(ex, "No se pudo enviar alerta {Kind} de {Client}/{Monitor} tras {Attempts} intentos",
                        message.Kind, message.ClientName, message.MonitorName, attempt + 1);
                    return;
                }
                logger.LogWarning(ex, "Fallo enviando alerta de {Monitor}; reintento en {Delay}", message.MonitorName, RetryDelays[attempt]);
                await Task.Delay(RetryDelays[attempt], time, ct);
            }
        }
    }
}
