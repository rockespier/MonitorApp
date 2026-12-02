using MonitorApp.Core.Alerts;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Alerts;

namespace MonitorApp.Tests.Support;

public sealed class ScriptedChecker : ISiteChecker
{
    public Queue<SiteCheckResult> Results { get; } = new();

    public void Ok() => Results.Enqueue(new(true, 200, 100, null));
    public void Fail(string error = "HTTP 500") => Results.Enqueue(new(false, 500, 100, error));

    /// Se ejecuta mientras el chequeo está "en vuelo" (simula cambios concurrentes desde la API).
    public Func<Task>? DuringCheck { get; set; }

    public async Task<SiteCheckResult> CheckAsync(string url, TimeSpan timeout, CancellationToken ct)
    {
        if (DuringCheck is { } during) await during();
        return Results.Dequeue();
    }
}

/// AlertDispatcher que solo captura lo encolado (no se arranca).
public sealed class SpyDispatcher() : AlertDispatcher(new NullNotifier(), new TestLogger<AlertDispatcher>(), TimeProvider.System)
{
    public List<AlertMessage> Sent { get; } = [];
    public override void Enqueue(AlertMessage message)
    {
        lock (Sent) Sent.Add(message);
    }

    private sealed class NullNotifier : INotifier
    {
        public Task SendAsync(AlertMessage m, CancellationToken ct) => Task.CompletedTask;
    }
}
