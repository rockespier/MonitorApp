using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Checking;
using MonitorApp.Infrastructure.Data;

namespace MonitorApp.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(config.GetConnectionString("Default")));

        services.AddHttpClient(HttpSiteChecker.ClientName, c =>
            {
                c.Timeout = Timeout.InfiniteTimeSpan; // el timeout lo controla cada monitor
                c.DefaultRequestHeaders.UserAgent.ParseAdd("MonitorApp/1.0");
                c.DefaultRequestHeaders.CacheControl = new() { NoCache = true };
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 10,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            });
        services.AddSingleton<ISiteChecker, HttpSiteChecker>();
        return services;
    }
}
