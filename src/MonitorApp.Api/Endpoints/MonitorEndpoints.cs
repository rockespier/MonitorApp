using Microsoft.EntityFrameworkCore;
using MonitorApp.Api.Contracts;
using MonitorApp.Core.Domain;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Data;

namespace MonitorApp.Api.Endpoints;

public static class MonitorEndpoints
{
    public static void MapMonitorEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/monitors");

        g.MapGet("/", async (AppDbContext db, TimeProvider time) =>
        {
            var now = time.GetUtcNow();
            var monitors = await db.Monitors.Include(m => m.Client).OrderBy(m => m.Client.Name).ThenBy(m => m.Name).ToListAsync();
            var incidents = await IncidentsSinceAsync(db, null, now.AddHours(-24));
            var result = new List<MonitorSummaryDto>(monitors.Count);
            foreach (var m in monitors)
            {
                var uptime = Uptime(incidents, m, now, TimeSpan.FromHours(24));
                result.Add(new(m.Id, m.ClientId, m.Client.Name, m.Name, m.Url, m.Status, uptime, await LastResponseMsAsync(db, m), m.LastCheckedAt));
            }
            return result;
        });

        g.MapGet("/{id:guid}", async (Guid id, AppDbContext db, TimeProvider time) =>
        {
            var m = await db.Monitors.Include(x => x.Client).SingleOrDefaultAsync(x => x.Id == id);
            if (m is null) return Results.NotFound();
            var now = time.GetUtcNow();
            var incidents = await IncidentsSinceAsync(db, id, now.AddDays(-30));
            return Results.Ok(new MonitorDetailDto(
                m.Id, m.ClientId, m.Client.Name, m.Name, m.Url, m.Status,
                Uptime(incidents, m, now, TimeSpan.FromHours(24)), await LastResponseMsAsync(db, m), m.LastCheckedAt,
                m.IntervalMinutes, m.TimeoutSeconds,
                Uptime(incidents, m, now, TimeSpan.FromDays(7)), Uptime(incidents, m, now, TimeSpan.FromDays(30))));
        });

        g.MapPost("/", async (MonitorRequest req, AppDbContext db, TimeProvider time) =>
        {
            if (await ValidateAsync(req, db) is { } invalid) return invalid;
            var now = time.GetUtcNow();
            var m = new SiteMonitor
            {
                ClientId = req.ClientId, Name = req.Name.Trim(), Url = req.Url.Trim(),
                IntervalMinutes = req.IntervalMinutes, TimeoutSeconds = req.TimeoutSeconds,
                Status = MonitorStatus.Pending, CreatedAt = now, NextCheckAt = now,
            };
            db.Monitors.Add(m);
            await db.SaveChangesAsync();
            return Results.Created($"/api/monitors/{m.Id}", new { id = m.Id });
        });

        g.MapPut("/{id:guid}", async (Guid id, MonitorRequest req, AppDbContext db, TimeProvider time) =>
        {
            if (!await db.Monitors.AnyAsync(m => m.Id == id)) return Results.NotFound();
            if (await ValidateAsync(req, db) is { } invalid) return invalid;
            return await MutateAsync(db, id, m =>
            {
                var url = req.Url.Trim();
                if (url != m.Url)
                {
                    m.ConsecutiveFailures = 0;
                    m.FailingSince = null;
                    if (m.Status != MonitorStatus.Paused) m.NextCheckAt = time.GetUtcNow();
                }
                (m.ClientId, m.Name, m.Url, m.IntervalMinutes, m.TimeoutSeconds) =
                    (req.ClientId, req.Name.Trim(), url, req.IntervalMinutes, req.TimeoutSeconds);
                return Task.CompletedTask;
            });
        });

        g.MapDelete("/{id:guid}", async (Guid id, AppDbContext db) =>
        {
            var deleted = await db.Monitors.Where(m => m.Id == id).ExecuteDeleteAsync();
            return deleted == 0 ? Results.NotFound() : Results.NoContent();
        });

        g.MapPost("/{id:guid}/pause", (Guid id, AppDbContext db, TimeProvider time) =>
            MutateAsync(db, id, async m =>
            {
                var now = time.GetUtcNow();
                foreach (var i in await db.Incidents.Where(i => i.MonitorId == id && i.EndedAt == null).ToListAsync())
                    i.EndedAt = now; // se cierra sin alerta de recuperación
                m.Status = MonitorStatus.Paused;
                m.ConsecutiveFailures = 0;
                m.FailingSince = null;
            }));

        g.MapPost("/{id:guid}/resume", (Guid id, AppDbContext db, TimeProvider time) =>
            MutateAsync(db, id, m =>
            {
                m.Status = MonitorStatus.Pending;
                m.ConsecutiveFailures = 0;
                m.FailingSince = null;
                m.NextCheckAt = time.GetUtcNow();
                return Task.CompletedTask;
            }));

        g.MapGet("/{id:guid}/response-times", async (Guid id, int? hours, AppDbContext db, TimeProvider time) =>
        {
            var h = hours ?? 24;
            if (h is < 1 or > 720) return Results.ValidationProblem(new Dictionary<string, string[]> { ["hours"] = ["Entre 1 y 720"] });
            if (!await db.Monitors.AnyAsync(m => m.Id == id)) return Results.NotFound();
            var from = time.GetUtcNow().AddHours(-h);
            var points = await db.Checks.Where(c => c.MonitorId == id && c.CheckedAt >= from).OrderBy(c => c.CheckedAt)
                .Select(c => new ResponseTimePointDto(c.CheckedAt, c.ResponseTimeMs, c.Success)).ToListAsync();
            return Results.Ok(points);
        });

        g.MapGet("/{id:guid}/incidents", async (Guid id, int? take, AppDbContext db) =>
        {
            if (!await db.Monitors.AnyAsync(m => m.Id == id)) return Results.NotFound();
            var list = await db.Incidents.Where(i => i.MonitorId == id).OrderByDescending(i => i.StartedAt)
                .Take(Math.Clamp(take ?? 50, 1, 500)).ToListAsync();
            return Results.Ok(list.Select(i => new IncidentDto(i.Id, i.StartedAt, i.EndedAt,
                i.Duration is { } d ? (int)d.TotalSeconds : null, i.Cause)));
        });
    }

    /// Aplica un cambio al monitor; si choca con un chequeo que guardó en paralelo (xmin), recarga y reintenta.
    private static async Task<IResult> MutateAsync(AppDbContext db, Guid id, Func<SiteMonitor, Task> apply)
    {
        for (var attempt = 1; ; attempt++)
        {
            var m = await db.Monitors.SingleOrDefaultAsync(x => x.Id == id);
            if (m is null) return Results.NotFound();
            await apply(m);
            try
            {
                await db.SaveChangesAsync();
                return Results.Ok(new { id });
            }
            catch (DbUpdateConcurrencyException) when (attempt < 5)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private record IncidentSpan(Guid MonitorId, DateTimeOffset StartedAt, DateTimeOffset? EndedAt);

    private static Task<List<IncidentSpan>> IncidentsSinceAsync(AppDbContext db, Guid? monitorId, DateTimeOffset from) =>
        db.Incidents.Where(i => (monitorId == null || i.MonitorId == monitorId) && (i.EndedAt == null || i.EndedAt > from))
            .Select(i => new IncidentSpan(i.MonitorId, i.StartedAt, i.EndedAt)).ToListAsync();

    private static decimal Uptime(List<IncidentSpan> incidents, SiteMonitor m, DateTimeOffset now, TimeSpan window)
    {
        var from = now - window;
        if (m.CreatedAt > from) from = m.CreatedAt;
        return UptimeCalculator.Calculate(incidents.Where(i => i.MonitorId == m.Id).Select(i => (i.StartedAt, i.EndedAt)), from, now);
    }

    private static async Task<int?> LastResponseMsAsync(AppDbContext db, SiteMonitor m) =>
        m.LastCheckedAt is null
            ? null
            : await db.Checks.Where(c => c.MonitorId == m.Id).OrderByDescending(c => c.CheckedAt)
                .Select(c => (int?)c.ResponseTimeMs).FirstOrDefaultAsync();

    private static async Task<IResult?> ValidateAsync(MonitorRequest req, AppDbContext db)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Trim().Length > 200) errors["name"] = ["Obligatorio, máximo 200 caracteres"];
        if (string.IsNullOrWhiteSpace(req.Url) || req.Url.Trim().Length > 2048
            || !Uri.TryCreate(req.Url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            errors["url"] = ["Debe ser una URL http:// o https:// válida"];
        if (req.IntervalMinutes is < 1 or > 1440) errors["intervalMinutes"] = ["Entre 1 y 1440 minutos"];
        if (req.TimeoutSeconds is < 1 or > 60) errors["timeoutSeconds"] = ["Entre 1 y 60 segundos"];
        else if (req.TimeoutSeconds >= req.IntervalMinutes * 60) errors["timeoutSeconds"] = ["Debe ser menor que el intervalo"];
        if (!await db.Clients.AnyAsync(c => c.Id == req.ClientId)) errors["clientId"] = ["Cliente inexistente"];
        return errors.Count > 0 ? Results.ValidationProblem(errors) : null;
    }
}
