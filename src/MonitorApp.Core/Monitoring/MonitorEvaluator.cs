using MonitorApp.Core.Domain;

namespace MonitorApp.Core.Monitoring;

public enum StatusTransition { None, WentDown, Recovered }

public record MonitorEvaluation(MonitorStatus NewStatus, int ConsecutiveFailures, StatusTransition Transition, TimeSpan NextCheckIn);

public static class MonitorEvaluator
{
    public const int FailuresToConfirmDown = 2;
    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    public static MonitorEvaluation Evaluate(MonitorStatus current, int consecutiveFailures, bool success, TimeSpan interval)
    {
        if (success)
        {
            var transition = current == MonitorStatus.Down ? StatusTransition.Recovered : StatusTransition.None;
            return new(MonitorStatus.Up, 0, transition, interval);
        }

        var failures = consecutiveFailures + 1;
        if (current == MonitorStatus.Down)
            return new(MonitorStatus.Down, failures, StatusTransition.None, interval);
        if (failures >= FailuresToConfirmDown)
            return new(MonitorStatus.Down, failures, StatusTransition.WentDown, interval);
        return new(current, failures, StatusTransition.None, RetryDelay);
    }
}
