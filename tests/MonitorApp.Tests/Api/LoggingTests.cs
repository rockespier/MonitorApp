using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace MonitorApp.Tests.Api;

public class LoggingTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _f;
    public LoggingTests(ApiFactory f) => _f = f;

    [Theory]
    // HttpClientFactory registra la URL completa (incluido /bot<TOKEN>/) en Information
    [InlineData("System.Net.Http.HttpClient.INotifier.LogicalHandler")]
    [InlineData("System.Net.Http.HttpClient.INotifier.ClientHandler")]
    [InlineData("System.Net.Http.HttpClient.checker.LogicalHandler")]
    public void Http_client_request_urls_are_not_logged_at_information(string category)
    {
        _ = _f.CreateClient(); // construye el host
        var logger = _f.Services.GetRequiredService<ILoggerFactory>().CreateLogger(category);
        Assert.False(logger.IsEnabled(LogLevel.Information));
        Assert.True(logger.IsEnabled(LogLevel.Warning));
    }
}
