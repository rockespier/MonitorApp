using MonitorApp.Core.Alerts;
using MonitorApp.Core.Monitoring;

namespace MonitorApp.Tests.Core;

public class AlertFormatterTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 1, 14, 5, 0, TimeSpan.Zero);

    [Fact]
    public void Formats_down_alert()
    {
        var m = new AlertMessage(StatusTransition.WentDown, "Acme", "Web principal", "https://acme.com", "HTTP 500", At, null);
        Assert.Equal(
            "🔴 <b>CAÍDO</b> — Acme / Web principal\nhttps://acme.com\nCausa: HTTP 500\nDesde: 2026-12-01 14:05",
            AlertFormatter.Format(m, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Formats_recovery_alert()
    {
        var m = new AlertMessage(StatusTransition.Recovered, "Acme", "Web principal", "https://acme.com", null, At, TimeSpan.FromMinutes(65));
        Assert.Equal(
            "🟢 <b>RECUPERADO</b> — Acme / Web principal\nhttps://acme.com\nDuración: 1h 05m",
            AlertFormatter.Format(m, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Uses_display_time_zone()
    {
        var lima = TimeZoneInfo.CreateCustomTimeZone("Lima", TimeSpan.FromHours(-5), "Lima", "Lima");
        var m = new AlertMessage(StatusTransition.WentDown, "A", "B", "https://a.test", "x", At, null);
        Assert.EndsWith("Desde: 2026-12-01 09:05", AlertFormatter.Format(m, lima));
    }

    [Fact]
    public void Escapes_html()
    {
        var m = new AlertMessage(StatusTransition.WentDown, "A&B", "<Web>", "https://a.test/?x=1&y=2", "x<y", At, null);
        var text = AlertFormatter.Format(m, TimeZoneInfo.Utc);
        Assert.Contains("A&amp;B / &lt;Web&gt;", text);
        Assert.Contains("https://a.test/?x=1&amp;y=2", text);
        Assert.Contains("Causa: x&lt;y", text);
    }

    [Theory]
    [InlineData(45, "45s")]
    [InlineData(200, "3m 20s")]
    [InlineData(65 * 60, "1h 05m")]
    [InlineData(52 * 3600, "2d 4h")]
    public void Formats_duration(int seconds, string expected) =>
        Assert.Equal(expected, AlertFormatter.FormatDuration(TimeSpan.FromSeconds(seconds)));
}
