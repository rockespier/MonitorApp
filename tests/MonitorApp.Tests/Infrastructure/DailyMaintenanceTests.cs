using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using MonitorApp.Core.Domain;
using MonitorApp.Infrastructure.Checking;
using MonitorApp.Tests.Support;

namespace MonitorApp.Tests.Infrastructure;

public class DailyMaintenanceTests : IAsyncLifetime
{
    private readonly TestDatabase _db = new();
    // "Hoy" = 2026-12-03 10:00 UTC → anteayer = 12-01, ayer = 12-02
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset DayBeforeYesterday = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly FakeTimeProvider _time = new(Now);
    private Guid _monitorId;

    public async Task InitializeAsync()
    {
        await _db.InitializeAsync();
        await using var ctx = _db.CreateContext();
        var m = new SiteMonitor
        {
            Name = "Web", Url = "https://a.test", Client = new Client { Name = "Acme" },
            CreatedAt = DayBeforeYesterday, NextCheckAt = Now,
        };
        ctx.Monitors.Add(m);
        var yesterday = DayBeforeYesterday.AddDays(1);
        ctx.Incidents.Add(new Incident { MonitorId = m.Id, StartedAt = yesterday.AddHours(10), EndedAt = yesterday.AddHours(11), Cause = "x" });
        ctx.Checks.Add(new Check { MonitorId = m.Id, CheckedAt = yesterday.AddHours(1), Success = true, ResponseTimeMs = 100 });
        ctx.Checks.Add(new Check { MonitorId = m.Id, CheckedAt = yesterday.AddHours(2), Success = true, ResponseTimeMs = 300 });
        ctx.Checks.Add(new Check { MonitorId = m.Id, CheckedAt = yesterday.AddHours(10.5), Success = false, ResponseTimeMs = 9000 });
        ctx.Checks.Add(new Check { MonitorId = m.Id, CheckedAt = Now.AddDays(-91), Success = true, ResponseTimeMs = 1 });
        ctx.Checks.Add(new Check { MonitorId = m.Id, CheckedAt = Now.AddDays(-89), Success = true, ResponseTimeMs = 1 });
        await ctx.SaveChangesAsync();
        _monitorId = m.Id;
    }

    public Task DisposeAsync() => _db.DisposeAsync();

    private async Task Run()
    {
        await using var ctx = _db.CreateContext();
        await new DailyMaintenance(ctx, _time, Options.Create(new MonitoringOptions { RetentionDays = 90 })).RunAsync(default);
    }

    [Fact]
    public async Task Creates_summaries_for_complete_days_only()
    {
        await Run();

        await using var ctx = _db.CreateContext();
        var s = await ctx.DailySummaries.OrderBy(x => x.Date).ToListAsync();
        Assert.Equal([new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2)], s.Select(x => x.Date));
        Assert.Equal(100.00m, s[0].UptimePercent);
        Assert.Equal(0, s[0].AvgResponseMs);
        Assert.Equal(95.83m, s[1].UptimePercent);
        Assert.Equal(200, s[1].AvgResponseMs);
    }

    [Fact]
    public async Task Is_idempotent()
    {
        await Run();
        await Run();

        await using var ctx = _db.CreateContext();
        Assert.Equal(2, await ctx.DailySummaries.CountAsync());
    }

    [Fact]
    public async Task Deletes_checks_older_than_retention()
    {
        await Run();

        await using var ctx = _db.CreateContext();
        var dates = await ctx.Checks.Select(c => c.CheckedAt).ToListAsync();
        Assert.DoesNotContain(Now.AddDays(-91), dates);
        Assert.Contains(Now.AddDays(-89), dates);
    }
}
