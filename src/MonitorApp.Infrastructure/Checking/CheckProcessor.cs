using Microsoft.EntityFrameworkCore;
using MonitorApp.Core.Alerts;
using MonitorApp.Core.Domain;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Alerts;
using MonitorApp.Infrastructure.Data;

namespace MonitorApp.Infrastructure.Checking;

/// Ejecuta un chequeo de un monitor y aplica sus consecuencias: historial, estado, incidentes y alertas.
public class CheckProcessor(AppDbContext db, ISiteChecker checker, AlertDispatcher alerts, TimeProvider time)
{
    public async Task ProcessAsync(Guid monitorId, CancellationToken ct)
    {
        var monitor = await db.Monitors.Include(m => m.Client).SingleOrDefaultAsync(m => m.Id == monitorId, ct);
        if (monitor is null || monitor.Status == MonitorStatus.Paused) return;

        var result = await checker.CheckAsync(monitor.Url, TimeSpan.FromSeconds(monitor.TimeoutSeconds), ct);
        var now = time.GetUtcNow();

        db.Checks.Add(new Check
        {
            MonitorId = monitor.Id, CheckedAt = now, Success = result.Success,
            StatusCode = result.StatusCode, ResponseTimeMs = result.ResponseTimeMs, Error = result.Error,
        });

        var eval = MonitorEvaluator.Evaluate(monitor.Status, monitor.ConsecutiveFailures, result.Success,
            TimeSpan.FromMinutes(monitor.IntervalMinutes));
        monitor.Status = eval.NewStatus;
        monitor.ConsecutiveFailures = eval.ConsecutiveFailures;
        monitor.LastCheckedAt = now;
        monitor.NextCheckAt = now + eval.NextCheckIn;

        AlertMessage? alert = null;
        switch (eval.Transition)
        {
            case StatusTransition.WentDown:
            {
                var cause = result.Error ?? "desconocida";
                var startedAt = await FirstFailureOfStreakAsync(monitor.Id, ct) ?? now;
                db.Incidents.Add(new Incident { MonitorId = monitor.Id, StartedAt = startedAt, Cause = cause });
                alert = new(StatusTransition.WentDown, monitor.Client.Name, monitor.Name, monitor.Url, cause, startedAt, null);
                break;
            }
            case StatusTransition.Recovered:
            {
                var open = await db.Incidents.Where(i => i.MonitorId == monitor.Id && i.EndedAt == null)
                    .OrderBy(i => i.StartedAt).ToListAsync(ct);
                foreach (var i in open) i.EndedAt = now;
                var startedAt = open.FirstOrDefault()?.StartedAt ?? now;
                alert = new(StatusTransition.Recovered, monitor.Client.Name, monitor.Name, monitor.Url, null, now, now - startedAt);
                break;
            }
        }

        await db.SaveChangesAsync(ct);
        if (alert is not null) alerts.Enqueue(alert);
    }

    /// Fecha del primer fallo desde el último éxito (sin contar el chequeo actual, aún no guardado).
    private async Task<DateTimeOffset?> FirstFailureOfStreakAsync(Guid monitorId, CancellationToken ct)
    {
        var lastSuccess = await db.Checks.Where(c => c.MonitorId == monitorId && c.Success)
            .MaxAsync(c => (DateTimeOffset?)c.CheckedAt, ct);
        return await db.Checks
            .Where(c => c.MonitorId == monitorId && !c.Success && (lastSuccess == null || c.CheckedAt > lastSuccess))
            .MinAsync(c => (DateTimeOffset?)c.CheckedAt, ct);
    }
}
