using MonitorApp.Core.Domain;
using MonitorApp.Core.Monitoring;
using static MonitorApp.Core.Domain.MonitorStatus;
using static MonitorApp.Core.Monitoring.StatusTransition;

namespace MonitorApp.Tests.Core;

public class MonitorEvaluatorTests
{
    [Theory]
    [InlineData(Pending, 0, true, Up, 0, None, 5)]
    [InlineData(Up, 0, true, Up, 0, None, 5)]
    [InlineData(Up, 0, false, Up, 1, None, 0.5)]
    [InlineData(Up, 1, false, Down, 2, WentDown, 5)]
    [InlineData(Pending, 1, false, Down, 2, WentDown, 5)]
    [InlineData(Down, 2, false, Down, 3, None, 5)]
    [InlineData(Down, 3, true, Up, 0, Recovered, 5)]
    [InlineData(Up, 1, true, Up, 0, None, 5)]
    public void Evaluate_applies_confirmation_rules(
        MonitorStatus current, int failures, bool success,
        MonitorStatus expectedStatus, int expectedFailures, StatusTransition expectedTransition, double expectedNextMinutes)
    {
        var result = MonitorEvaluator.Evaluate(current, failures, success, TimeSpan.FromMinutes(5));

        Assert.Equal(expectedStatus, result.NewStatus);
        Assert.Equal(expectedFailures, result.ConsecutiveFailures);
        Assert.Equal(expectedTransition, result.Transition);
        Assert.Equal(TimeSpan.FromMinutes(expectedNextMinutes), result.NextCheckIn);
    }
}
