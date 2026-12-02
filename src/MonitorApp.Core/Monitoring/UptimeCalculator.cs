namespace MonitorApp.Core.Monitoring;

public static class UptimeCalculator
{
    public static decimal Calculate(IEnumerable<(DateTimeOffset Start, DateTimeOffset? End)> incidents, DateTimeOffset from, DateTimeOffset to)
    {
        var window = to - from;
        if (window <= TimeSpan.Zero) return 100m;

        var down = TimeSpan.Zero;
        DateTimeOffset? curStart = null, curEnd = null;
        foreach (var (s, e) in incidents
                     .Select(i => (Start: Max(i.Start, from), End: Min(i.End ?? to, to)))
                     .Where(i => i.End > i.Start)
                     .OrderBy(i => i.Start))
        {
            if (curEnd is null || s > curEnd)
            {
                if (curEnd is not null) down += curEnd.Value - curStart!.Value;
                (curStart, curEnd) = (s, e);
            }
            else if (e > curEnd) curEnd = e;
        }
        if (curEnd is not null) down += curEnd.Value - curStart!.Value;

        var up = 100m * (decimal)((window - down).TotalSeconds / window.TotalSeconds);
        return Math.Round(up, 2, MidpointRounding.AwayFromZero);
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;
}
