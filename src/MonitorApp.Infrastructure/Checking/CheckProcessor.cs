using Microsoft.EntityFrameworkCore;
using MonitorApp.Core.Alerts;
using MonitorApp.Core.Domain;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Alerts;
using MonitorApp.Infrastructure.Data;

namespace MonitorApp.Infrastructure.Checking;

/// Ejecuta un chequeo de un monitor y aplica sus consecuencias: historial, estado, incidentes y alertas.
/// Si el monitor cambió (pausa, edición, borrado) mientras el chequeo estaba en vuelo, el resultado se descarta.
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
        monitor.FailingSince = result.Success ? null : monitor.FailingSince ?? now;

        AlertMessage? alert = null;
        switch (eval.Transition)
        {
            case StatusTransition.WentDown:
            {
                var cause = result.Error ?? "desconocida";
                var startedAt = monitor.FailingSince ?? now;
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

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            // el monitor fue pausado, editado o borrado durante el chequeo: el resultado ya no aplica
            if (ex is DbUpdateConcurrencyException || !await MonitorExistsAsync(monitorId, ct)) return;
            throw;
        }
        if (alert is not null) alerts.Enqueue(alert);
    }

    private async Task<bool> MonitorExistsAsync(Guid id, CancellationToken ct)
    {
        db.ChangeTracker.Clear();
        return await db.Monitors.AnyAsync(m => m.Id == id, ct);
    }
}
