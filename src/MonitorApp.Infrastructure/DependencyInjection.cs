using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MonitorApp.Core.Alerts;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Alerts;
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

        services.TryAddSingleton(TimeProvider.System);
        services.Configure<MonitoringOptions>(config.GetSection(MonitoringOptions.Section));
        services.Configure<TelegramOptions>(config.GetSection(TelegramOptions.Section));
        services.AddHttpClient<INotifier, TelegramNotifier>(c => c.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<AlertDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<AlertDispatcher>());

        services.AddScoped<CheckProcessor>();
        services.AddScoped<DailyMaintenance>();
        return services;
    }

    /// Servicios en segundo plano (chequeos y mantenimiento). Separado para poder omitirlo en tests de API.
    public static IServiceCollection AddMonitoringWorkers(this IServiceCollection services)
    {
        services.AddHostedService<CheckScheduler>();
        services.AddHostedService<DailyMaintenanceService>();
        return services;
    }
}
