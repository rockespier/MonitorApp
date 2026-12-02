using MonitorApp.Core.Monitoring;

namespace MonitorApp.Tests.Core;

public class UptimeCalculatorTests
{
    private static readonly DateTimeOffset From = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset To = From.AddHours(24);

    private static (DateTimeOffset, DateTimeOffset?) I(double startH, double? endH) =>
        (From.AddHours(startH), endH is null ? null : From.AddHours(endH.Value));

    [Fact]
    public void No_incidents_is_100() =>
        Assert.Equal(100.00m, UptimeCalculator.Calculate([], From, To));

    [Fact]
    public void One_hour_incident_inside_window() =>
        Assert.Equal(95.83m, UptimeCalculator.Calculate([I(10, 11)], From, To));

    [Fact]
    public void Incident_started_before_window_is_clipped() =>
        Assert.Equal(97.92m, UptimeCalculator.Calculate([I(-5, 0.5)], From, To));

    [Fact]
    public void Open_incident_counts_until_to() =>
        Assert.Equal(91.67m, UptimeCalculator.Calculate([I(22, null)], From, To));

    [Fact]
    public void Overlapping_incidents_are_not_double_counted() =>
        Assert.Equal(93.75m, UptimeCalculator.Calculate([I(10, 11), I(10.5, 11.5)], From, To));
}
