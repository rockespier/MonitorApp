using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MonitorApp.Core.Domain;

namespace MonitorApp.Tests.Api;

public class MonitorEndpointsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public MonitorEndpointsTests(ApiFactory f) => _f = f;

    private async Task<(HttpClient Http, Guid ClientId)> Setup()
    {
        var http = await _f.LoggedInClientAsync();
        var res = await http.PostAsJsonAsync("/api/clients", new { name = "C " + Guid.NewGuid().ToString("N")[..8] });
        var id = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        return (http, id);
    }

    private static object Body(Guid clientId, string url = "https://a.test", int interval = 5, int timeout = 30) =>
        new { clientId, name = "Web", url, intervalMinutes = interval, timeoutSeconds = timeout };

    [Theory]
    [InlineData("ftp://a.test", 5, 30)]
    [InlineData("no-es-url", 5, 30)]
    [InlineData("https://a.test", 0, 30)]
    [InlineData("https://a.test", 1441, 30)]
    [InlineData("https://a.test", 5, 90)]
    [InlineData("https://a.test", 5, 0)]
    public async Task Invalid_monitor_is_400(string url, int interval, int timeout)
    {
        var (http, clientId) = await Setup();
        var res = await http.PostAsJsonAsync("/api/monitors", Body(clientId, url, interval, timeout));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Unknown_client_is_400()
    {
        var (http, _) = await Setup();
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync("/api/monitors", Body(Guid.NewGuid()))).StatusCode);
    }

    [Fact]
    public async Task Created_monitor_is_pending_and_listed()
    {
        var (http, clientId) = await Setup();
        var res = await http.PostAsJsonAsync("/api/monitors", Body(clientId));
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var id = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var list = await http.GetFromJsonAsync<JsonElement>("/api/monitors");
        var row = list.EnumerateArray().Single(x => x.GetProperty("id").GetGuid() == id);
        Assert.Equal("Pending", row.GetProperty("status").GetString());
        Assert.Equal(clientId, row.GetProperty("clientId").GetGuid());
    }

    private async Task<Guid> SeedDownMonitorWithIncident(Guid clientId, DateTimeOffset createdAt, DateTimeOffset start, DateTimeOffset? end)
    {
        await using var ctx = _f.Db.CreateContext();
        var m = new SiteMonitor
        {
            ClientId = clientId, Name = "Seed", Url = "https://seed.test", Status = end is null ? MonitorStatus.Down : MonitorStatus.Up,
            ConsecutiveFailures = end is null ? 3 : 0, CreatedAt = createdAt, NextCheckAt = DateTimeOffset.UtcNow.AddHours(1),
        };
        ctx.Monitors.Add(m);
        ctx.Incidents.Add(new Incident { MonitorId = m.Id, StartedAt = start, EndedAt = end, Cause = "HTTP 500" });
        await ctx.SaveChangesAsync();
        return m.Id;
    }

    [Fact]
    public async Task Pausing_down_monitor_closes_incident_without_alert()
    {
        var (http, clientId) = await Setup();
        var now = DateTimeOffset.UtcNow;
        var id = await SeedDownMonitorWithIncident(clientId, now.AddDays(-1), now.AddMinutes(-30), null);
        var alertsBefore = _f.Alerts.Sent.Count;

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsync($"/api/monitors/{id}/pause", null)).StatusCode);

        await using var ctx = _f.Db.CreateContext();
        Assert.Equal(MonitorStatus.Paused, (await ctx.Monitors.SingleAsync(m => m.Id == id)).Status);
        Assert.NotNull((await ctx.Incidents.SingleAsync(i => i.MonitorId == id)).EndedAt);
        Assert.Equal(alertsBefore, _f.Alerts.Sent.Count);
    }

    [Theory]
    [InlineData("pause")]
    [InlineData("resume")]
    [InlineData("edit-url")]
    public async Task Pause_resume_and_url_change_reset_failing_streak(string action)
    {
        var (http, clientId) = await Setup();
        var now = DateTimeOffset.UtcNow;
        var id = await SeedDownMonitorWithIncident(clientId, now.AddDays(-1), now.AddMinutes(-30), null);
        await using (var seed = _f.Db.CreateContext())
        {
            (await seed.Monitors.SingleAsync(m => m.Id == id)).FailingSince = now.AddMinutes(-30);
            await seed.SaveChangesAsync();
        }

        var res = action switch
        {
            "edit-url" => await http.PutAsJsonAsync($"/api/monitors/{id}", Body(clientId, "https://otra.test")),
            _ => await http.PostAsync($"/api/monitors/{id}/{action}", null),
        };
        res.EnsureSuccessStatusCode();

        await using var ctx = _f.Db.CreateContext();
        var m = await ctx.Monitors.SingleAsync(x => x.Id == id);
        Assert.Null(m.FailingSince);
        Assert.Equal(0, m.ConsecutiveFailures);
    }

    [Fact]
    public async Task Resume_sets_pending_and_due_now()
    {
        var (http, clientId) = await Setup();
        var id = (await (await http.PostAsJsonAsync("/api/monitors", Body(clientId))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await http.PostAsync($"/api/monitors/{id}/pause", null);
        await http.PostAsync($"/api/monitors/{id}/resume", null);

        await using var ctx = _f.Db.CreateContext();
        var m = await ctx.Monitors.SingleAsync(x => x.Id == id);
        Assert.Equal(MonitorStatus.Pending, m.Status);
        Assert.True(m.NextCheckAt <= DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Detail_reports_uptime_from_incidents()
    {
        var (http, clientId) = await Setup();
        var now = DateTimeOffset.UtcNow;
        var id = await SeedDownMonitorWithIncident(clientId, now.AddDays(-10), now.AddHours(-3), now.AddHours(-2));

        var detail = await http.GetFromJsonAsync<JsonElement>($"/api/monitors/{id}");
        Assert.Equal(95.83m, detail.GetProperty("uptime24h").GetDecimal());
        Assert.Equal(5, detail.GetProperty("intervalMinutes").GetInt32());

        var incidents = await http.GetFromJsonAsync<JsonElement>($"/api/monitors/{id}/incidents");
        Assert.Equal(3600, incidents[0].GetProperty("durationSeconds").GetInt32());
    }

    [Fact]
    public async Task Response_times_rejects_out_of_range_hours()
    {
        var (http, clientId) = await Setup();
        var id = (await (await http.PostAsJsonAsync("/api/monitors", Body(clientId))).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync($"/api/monitors/{id}/response-times?hours=0")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/monitors/{id}/response-times?hours=24")).StatusCode);
    }

    [Fact]
    public async Task Unknown_monitor_is_404()
    {
        var (http, _) = await Setup();
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"/api/monitors/{Guid.NewGuid()}")).StatusCode);
    }
}
