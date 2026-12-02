namespace MonitorApp.Core.Monitoring;

public record SiteCheckResult(bool Success, int? StatusCode, int ResponseTimeMs, string? Error);

public interface ISiteChecker
{
    /// No lanza por fallos del sitio; solo propaga la cancelación de <paramref name="ct"/>.
    Task<SiteCheckResult> CheckAsync(string url, TimeSpan timeout, CancellationToken ct);
}
