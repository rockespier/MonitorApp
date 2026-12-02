using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MonitorApp.Core.Domain;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Data;

namespace MonitorApp.Infrastructure.Checking;

/// Genera resúmenes diarios (días UTC completos) y aplica la retención de chequeos. Idempotente.
public class DailyMaintenance(AppDbContext db, TimeProvider time, IOptions<MonitoringOptions> options)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var monitors = await db.Monitors.Select(m => new { m.Id, m.CreatedAt }).ToListAsync(ct);
        foreach (var m in monitors)
        {
            var last = await db.DailySummaries.Where(s => s.MonitorId == m.Id).MaxAsync(s => (DateOnly?)s.Date, ct);
            var day = last?.AddDays(1) ?? DateOnly.FromDateTime(m.CreatedAt.UtcDateTime);
            for (; day < today; day = day.AddDays(1))
                db.DailySummaries.Add(await SummarizeAsync(m.Id, m.CreatedAt, day, ct));
        }
        await db.SaveChangesAsync(ct);

        var cutoff = now.AddDays(-options.Value.RetentionDays);
        await db.Checks.Where(c => c.CheckedAt < cutoff).ExecuteDeleteAsync(ct);
    }

    private async Task<DailySummary> SummarizeAsync(Guid monitorId, DateTimeOffset createdAt, DateOnly day, CancellationToken ct)
    {
        var dayStart = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var dayEnd = dayStart.AddDays(1);
        var from = createdAt > dayStart ? createdAt : dayStart;

        var incidents = await db.Incidents
            .Where(i => i.MonitorId == monitorId && i.StartedAt < dayEnd && (i.EndedAt == null || i.EndedAt > from))
            .Select(i => new { i.StartedAt, i.EndedAt }).ToListAsync(ct);
        var avg = await db.Checks
            .Where(c => c.MonitorId == monitorId && c.Success && c.CheckedAt >= dayStart && c.CheckedAt < dayEnd)
            .AverageAsync(c => (double?)c.ResponseTimeMs, ct);

        return new DailySummary
        {
            MonitorId = monitorId,
            Date = day,
            UptimePercent = UptimeCalculator.Calculate(incidents.Select(i => (i.StartedAt, i.EndedAt)), from, dayEnd),
            AvgResponseMs = (int)Math.Round(avg ?? 0),
        };
    }
}

public class DailyMaintenanceService(IServiceScopeFactory scopes, TimeProvider time, ILogger<DailyMaintenanceService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), time);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<DailyMaintenance>().RunAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error en mantenimiento diario");
            }
        } while (await Next(timer, stoppingToken));
    }

    private static async Task<bool> Next(PeriodicTimer timer, CancellationToken ct)
    {
        try { return await timer.WaitForNextTickAsync(ct); }
        catch (OperationCanceledException) { return false; }
    }
}
