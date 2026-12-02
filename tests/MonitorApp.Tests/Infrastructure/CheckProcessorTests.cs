using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using MonitorApp.Core.Domain;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Checking;
using MonitorApp.Tests.Support;

namespace MonitorApp.Tests.Infrastructure;

public class CheckProcessorTests : IAsyncLifetime
{
    private readonly TestDatabase _db = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly ScriptedChecker _checker = new();
    private readonly SpyDispatcher _alerts = new();
    private Guid _monitorId;

    public async Task InitializeAsync()
    {
        await _db.InitializeAsync();
        await using var ctx = _db.CreateContext();
        var m = new SiteMonitor
        {
            Name = "Web", Url = "https://acme.test", Client = new Client { Name = "Acme" },
            Status = MonitorStatus.Up, CreatedAt = _time.GetUtcNow(), NextCheckAt = _time.GetUtcNow(),
        };
        ctx.Monitors.Add(m);
        await ctx.SaveChangesAsync();
        _monitorId = m.Id;
    }

    public Task DisposeAsync() => _db.DisposeAsync();

    private async Task Process(Action script)
    {
        script();
        await using var ctx = _db.CreateContext();
        await new CheckProcessor(ctx, _checker, _alerts, _time).ProcessAsync(_monitorId, default);
    }

    private async Task<SiteMonitor> Monitor()
    {
        await using var ctx = _db.CreateContext();
        return await ctx.Monitors.SingleAsync();
    }

    private async Task<List<Incident>> Incidents()
    {
        await using var ctx = _db.CreateContext();
        return await ctx.Incidents.ToListAsync();
    }

    [Fact]
    public async Task First_failure_schedules_retry_in_30s_without_alert()
    {
        await Process(() => _checker.Fail());

        var m = await Monitor();
        Assert.Equal(MonitorStatus.Up, m.Status);
        Assert.Equal(1, m.ConsecutiveFailures);
        Assert.Equal(_time.GetUtcNow().AddSeconds(30), m.NextCheckAt);
        Assert.Empty(await Incidents());
        Assert.Empty(_alerts.Sent);
    }

    [Fact]
    public async Task Two_failures_open_incident_from_first_failure_and_alert_once()
    {
        var firstFailure = _time.GetUtcNow();
        await Process(() => _checker.Fail());
        _time.Advance(TimeSpan.FromSeconds(30));
        await Process(() => _checker.Fail("HTTP 503"));

        var m = await Monitor();
        Assert.Equal(MonitorStatus.Down, m.Status);
        Assert.Equal(_time.GetUtcNow().AddMinutes(5), m.NextCheckAt);
        var incident = Assert.Single(await Incidents());
        Assert.Equal(firstFailure, incident.StartedAt);
        Assert.Null(incident.EndedAt);
        Assert.Equal("HTTP 503", incident.Cause);
        var alert = Assert.Single(_alerts.Sent);
        Assert.Equal(StatusTransition.WentDown, alert.Kind);
        Assert.Equal("Acme", alert.ClientName);
        Assert.Equal("HTTP 503", alert.Cause);
        Assert.Equal(firstFailure, alert.At);
    }

    [Fact]
    public async Task Recovery_closes_incident_and_alerts_duration()
    {
        var start = _time.GetUtcNow();
        await Process(() => _checker.Fail());
        _time.Advance(TimeSpan.FromSeconds(30));
        await Process(() => _checker.Fail());
        _time.Advance(TimeSpan.FromMinutes(10));
        await Process(() => _checker.Ok());

        Assert.Equal(MonitorStatus.Up, (await Monitor()).Status);
        var incident = Assert.Single(await Incidents());
        Assert.Equal(_time.GetUtcNow(), incident.EndedAt);
        var recovered = _alerts.Sent.Last();
        Assert.Equal(StatusTransition.Recovered, recovered.Kind);
        Assert.Equal(_time.GetUtcNow() - start, recovered.Duration);
    }

    [Fact]
    public async Task After_restart_down_monitor_is_not_realerted_and_recovery_closes_existing_incident()
    {
        var start = _time.GetUtcNow().AddHours(-1);
        await using (var ctx = _db.CreateContext())
        {
            var m = await ctx.Monitors.SingleAsync();
            m.Status = MonitorStatus.Down;
            m.ConsecutiveFailures = 5;
            ctx.Incidents.Add(new Incident { MonitorId = m.Id, StartedAt = start, Cause = "HTTP 500" });
            await ctx.SaveChangesAsync();
        }

        await Process(() => _checker.Fail());
        Assert.Empty(_alerts.Sent);
        Assert.Single(await Incidents());

        await Process(() => _checker.Ok());
        var incident = Assert.Single(await Incidents());
        Assert.NotNull(incident.EndedAt);
        Assert.Equal(StatusTransition.Recovered, Assert.Single(_alerts.Sent).Kind);
    }

    [Fact]
    public async Task Each_check_is_recorded()
    {
        await Process(() => _checker.Ok());
        await Process(() => _checker.Fail());

        await using var ctx = _db.CreateContext();
        var checks = await ctx.Checks.OrderBy(c => c.Id).ToListAsync();
        Assert.Equal(2, checks.Count);
        Assert.True(checks[0].Success);
        Assert.Equal("HTTP 500", checks[1].Error);
    }

    [Fact]
    public async Task Pause_during_in_flight_check_is_not_overwritten_and_no_false_recovery()
    {
        await Process(() => _checker.Fail());
        _time.Advance(TimeSpan.FromSeconds(30));
        await Process(() => _checker.Fail()); // Down + incidente abierto
        _alerts.Sent.Clear();

        // Mientras el chequeo está en vuelo, el usuario pausa (cierra incidente y marca Paused)
        _checker.DuringCheck = async () =>
        {
            await using var api = _db.CreateContext();
            var m = await api.Monitors.SingleAsync();
            m.Status = MonitorStatus.Paused;
            m.ConsecutiveFailures = 0;
            foreach (var i in await api.Incidents.Where(i => i.EndedAt == null).ToListAsync()) i.EndedAt = _time.GetUtcNow();
            await api.SaveChangesAsync();
        };
        _time.Advance(TimeSpan.FromMinutes(5));
        await Process(() => _checker.Ok()); // el sitio volvió justo durante la pausa
        _checker.DuringCheck = null;

        Assert.Equal(MonitorStatus.Paused, (await Monitor()).Status);
        Assert.All(await Incidents(), i => Assert.NotNull(i.EndedAt));
        Assert.Empty(_alerts.Sent);
    }

    [Fact]
    public async Task Delete_during_in_flight_check_is_ignored()
    {
        _checker.DuringCheck = async () =>
        {
            await using var api = _db.CreateContext();
            api.Monitors.Remove(await api.Monitors.SingleAsync());
            await api.SaveChangesAsync();
        };
        await Process(() => _checker.Fail());

        await using var ctx = _db.CreateContext();
        Assert.Empty(await ctx.Monitors.ToListAsync());
        Assert.Empty(_alerts.Sent);
    }

    [Fact]
    public async Task Incident_start_ignores_failures_before_pause_or_url_change()
    {
        // Fallos viejos (p. ej. antes de una pausa) sin éxito posterior; FailingSince ya fue limpiado
        await using (var ctx = _db.CreateContext())
        {
            ctx.Checks.Add(new Check { MonitorId = _monitorId, CheckedAt = _time.GetUtcNow().AddDays(-4), Success = false, ResponseTimeMs = 1, Error = "viejo" });
            await ctx.SaveChangesAsync();
        }
        var firstNewFailure = _time.GetUtcNow();
        await Process(() => _checker.Fail());
        _time.Advance(TimeSpan.FromSeconds(30));
        await Process(() => _checker.Fail());

        Assert.Equal(firstNewFailure, Assert.Single(await Incidents()).StartedAt);
        Assert.Equal(firstNewFailure, Assert.Single(_alerts.Sent).At);
    }

    [Fact]
    public async Task Paused_monitor_is_ignored()
    {
        await using (var ctx = _db.CreateContext())
        {
            (await ctx.Monitors.SingleAsync()).Status = MonitorStatus.Paused;
            await ctx.SaveChangesAsync();
        }
        await Process(() => { });

        await using var read = _db.CreateContext();
        Assert.Empty(await read.Checks.ToListAsync());
    }
}
