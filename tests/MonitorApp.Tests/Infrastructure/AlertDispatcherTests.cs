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

    /// Registra cada delay pedido (al crear el timer o vía Change) y solo avanza el reloj exactamente ese delay.
    private sealed class StepTimeProvider() : FakeTimeProvider(DateTimeOffset.UnixEpoch)
    {
        public List<TimeSpan> Requested { get; } = [];

        private void Record(TimeSpan dueTime)
        {
            if (dueTime != Timeout.InfiniteTimeSpan) lock (Requested) Requested.Add(dueTime);
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new RecordingTimer(base.CreateTimer(callback, state, dueTime, period), this);
            Record(dueTime); // después de programarlo, para no adelantar el reloj antes de tiempo
            return timer;
        }

        private sealed class RecordingTimer(ITimer inner, StepTimeProvider owner) : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                var changed = inner.Change(dueTime, period);
                owner.Record(dueTime);
                return changed;
            }
            public void Dispose() => inner.Dispose();
            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }

    private static async Task RunUntil(StepTimeProvider time, Func<bool> done)
    {
        var handled = 0;
        for (var i = 0; i < 5000 && !done(); i++)
        {
            await Task.Delay(1);
            TimeSpan? next = null;
            lock (time.Requested) if (time.Requested.Count > handled) next = time.Requested[handled++];
            if (next is { } d) time.Advance(d);
        }
    }

    [Fact]
    public async Task Retries_after_5s_then_30s_and_delivers()
    {
        var time = new StepTimeProvider();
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
        var time = new StepTimeProvider();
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
