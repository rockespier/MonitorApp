using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using MonitorApp.Core.Alerts;
using MonitorApp.Core.Monitoring;
using MonitorApp.Infrastructure.Alerts;
using MonitorApp.Tests.Support;

namespace MonitorApp.Tests.Infrastructure;

public class AlertDispatcherTests
{
    private sealed class FlakyNotifier(FakeTimeProvider time, int failuresBeforeSuccess) : INotifier
    {
        private readonly object _lock = new();
        public List<(string Monitor, DateTimeOffset At)> Attempts { get; } = [];
        public List<string> Delivered { get; } = [];

        public Task SendAsync(AlertMessage m, CancellationToken ct)
        {
            lock (_lock)
            {
                Attempts.Add((m.MonitorName, time.GetUtcNow()));
                if (Attempts.Count(a => a.Monitor == m.MonitorName) <= failuresBeforeSuccess)
                    throw new InvalidOperationException("telegram caído");
                Delivered.Add(m.MonitorName);
            }
            return Task.CompletedTask;
        }
    }

    private static AlertMessage Msg(string monitor) =>
        new(StatusTransition.WentDown, "Acme", monitor, "https://a.test", "HTTP 500", DateTimeOffset.UnixEpoch, null);

    private static async Task RunUntil(FakeTimeProvider time, Func<bool> done)
    {
        for (var i = 0; i < 2000 && !done(); i++)
        {
            await Task.Delay(1);
            time.Advance(TimeSpan.FromSeconds(1));
        }
    }

    [Fact]
    public async Task Retries_after_5s_then_30s_and_delivers()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var notifier = new FlakyNotifier(time, failuresBeforeSuccess: 2);
        var sut = new AlertDispatcher(notifier, new TestLogger<AlertDispatcher>(), time);
        await sut.StartAsync(default);

        sut.Enqueue(Msg("Web"));
        await RunUntil(time, () => notifier.Delivered.Count == 1);
        await sut.StopAsync(default);

        Assert.Equal(["Web"], notifier.Delivered);
        var at = notifier.Attempts.Select(a => a.At).ToList();
        Assert.Equal(3, at.Count);
        Assert.Equal(TimeSpan.FromSeconds(5), at[1] - at[0]);
        Assert.Equal(TimeSpan.FromSeconds(30), at[2] - at[1]);
    }

    [Fact]
    public async Task Gives_up_after_four_attempts_logs_error_and_sends_next()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var notifier = new FlakyNotifier(time, failuresBeforeSuccess: 4);
        var logger = new TestLogger<AlertDispatcher>();
        var sut = new AlertDispatcher(notifier, logger, time);
        await sut.StartAsync(default);

        sut.Enqueue(Msg("A"));
        sut.Enqueue(Msg("B"));
        await RunUntil(time, () => notifier.Attempts.Any(a => a.Monitor == "B"));
        await sut.StopAsync(default);

        Assert.Equal(4, notifier.Attempts.Count(a => a.Monitor == "A"));
        Assert.DoesNotContain("A", notifier.Delivered);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error && e.Message.Contains("A"));
        Assert.Contains(notifier.Attempts, a => a.Monitor == "B");
    }
}
