using MonitorApp.Core.Monitoring;

namespace MonitorApp.Core.Alerts;

public record AlertMessage(
    StatusTransition Kind,
    string ClientName,
    string MonitorName,
    string Url,
    string? Cause,
    DateTimeOffset At,
    TimeSpan? Duration);

public interface INotifier
{
    /// Lanza si el envío falla.
    Task SendAsync(AlertMessage message, CancellationToken ct);
}
