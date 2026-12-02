using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonitorApp.Core.Domain;
using MonitorApp.Infrastructure.Data;

namespace MonitorApp.Infrastructure.Checking;

/// Cada PollSeconds busca monitores vencidos y los chequea en paralelo (cada uno en su propio scope).
public class CheckScheduler(
    IServiceScopeFactory scopes, IOptions<MonitoringOptions> options, TimeProvider time, ILogger<CheckScheduler> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var o = options.Value;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(o.PollSeconds), time);
        do
        {
            try
            {
                await RunOnceAsync(o.MaxConcurrency, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error en el ciclo de chequeos");
            }
        } while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }

    public async Task RunOnceAsync(int maxConcurrency, CancellationToken ct)
    {
        List<Guid> due;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = time.GetUtcNow();
            due = await db.Monitors.Where(m => m.Status != MonitorStatus.Paused && m.NextCheckAt <= now)
                .OrderBy(m => m.NextCheckAt).Select(m => m.Id).ToListAsync(ct);
        }

        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = maxConcurrency, CancellationToken = ct },
            async (id, token) =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<CheckProcessor>().ProcessAsync(id, token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
                {
                    logger.LogError(ex, "Error chequeando monitor {MonitorId}", id);
                }
            });
    }
}
