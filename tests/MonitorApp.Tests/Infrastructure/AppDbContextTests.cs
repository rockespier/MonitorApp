using Microsoft.EntityFrameworkCore;
using MonitorApp.Core.Domain;
using MonitorApp.Tests.Support;

namespace MonitorApp.Tests.Infrastructure;

public class AppDbContextTests : IAsyncLifetime
{
    private readonly TestDatabase _db = new();
    public Task InitializeAsync() => _db.InitializeAsync();
    public Task DisposeAsync() => _db.DisposeAsync();

    [Fact]
    public async Task Persists_and_reloads_full_graph()
    {
        var now = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var client = new Client { Name = "Acme", Contact = "ops@acme.test" };
        var monitor = new SiteMonitor { Name = "Web", Url = "https://acme.test", Client = client, CreatedAt = now, NextCheckAt = now };
        await using (var ctx = _db.CreateContext())
        {
            ctx.Clients.Add(client);
            ctx.Monitors.Add(monitor);
            ctx.Checks.Add(new Check { MonitorId = monitor.Id, CheckedAt = now, Success = false, StatusCode = 500, ResponseTimeMs = 120, Error = "HTTP 500" });
            ctx.Incidents.Add(new Incident { MonitorId = monitor.Id, StartedAt = now, Cause = "HTTP 500" });
            ctx.DailySummaries.Add(new DailySummary { MonitorId = monitor.Id, Date = new DateOnly(2026, 11, 30), UptimePercent = 99.5m, AvgResponseMs = 200 });
            await ctx.SaveChangesAsync();
        }

        await using var read = _db.CreateContext();
        var m = await read.Monitors.Include(x => x.Client).SingleAsync();
        Assert.Equal("Acme", m.Client.Name);
        Assert.Equal(MonitorStatus.Pending, m.Status);
        Assert.Equal(now, m.NextCheckAt);
        var check = await read.Checks.SingleAsync();
        Assert.Equal(500, check.StatusCode);
        Assert.Null((await read.Incidents.SingleAsync()).EndedAt);
        Assert.Equal(99.5m, (await read.DailySummaries.SingleAsync()).UptimePercent);
    }

    [Fact]
    public async Task Client_name_is_unique()
    {
        await using var ctx = _db.CreateContext();
        ctx.Clients.Add(new Client { Name = "Acme" });
        ctx.Clients.Add(new Client { Name = "Acme" });
        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
    }

    [Fact]
    public async Task Url_longer_than_2048_is_rejected()
    {
        await using var ctx = _db.CreateContext();
        var client = new Client { Name = "Acme" };
        ctx.Monitors.Add(new SiteMonitor { Name = "Web", Url = "https://a.test/" + new string('x', 2048), Client = client });
        await Assert.ThrowsAsync<DbUpdateException>(() => ctx.SaveChangesAsync());
    }

    [Fact]
    public async Task Deleting_client_with_monitors_is_restricted()
    {
        await using (var ctx = _db.CreateContext())
        {
            ctx.Monitors.Add(new SiteMonitor { Name = "Web", Url = "https://a.test", Client = new Client { Name = "Acme" } });
            await ctx.SaveChangesAsync();
        }
        await using var del = _db.CreateContext();
        del.Clients.Remove(await del.Clients.SingleAsync());
        await Assert.ThrowsAsync<DbUpdateException>(() => del.SaveChangesAsync());
    }
}
