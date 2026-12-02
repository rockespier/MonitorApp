using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MonitorApp.Infrastructure.Alerts;
using MonitorApp.Tests.Support;

namespace MonitorApp.Tests.Api;

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminEmail = "admin@monitor.test";
    public const string AdminPassword = "Cl4ve-Segura!";

    public TestDatabase Db { get; } = new();
    public SpyDispatcher Alerts { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:Default", Db.ConnectionString);
        builder.UseSetting("Admin:Email", AdminEmail);
        builder.UseSetting("Admin:Password", AdminPassword);
        builder.UseSetting("Monitoring:EnableWorkers", "false");
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<AlertDispatcher>();
            s.AddSingleton<AlertDispatcher>(Alerts);
        });
    }

    public async Task<HttpClient> LoggedInClientAsync()
    {
        var client = CreateClient();
        var res = await client.PostAsJsonAsync("/api/auth/login", new { email = AdminEmail, password = AdminPassword });
        res.EnsureSuccessStatusCode();
        return client;
    }

    public Task InitializeAsync() => Db.InitializeAsync();
    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await Db.DisposeAsync();
    }
}
