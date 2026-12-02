using System.Net;
using MonitorApp.Core.Monitoring;

namespace MonitorApp.Core.Alerts;

public static class AlertFormatter
{
    public static string Format(AlertMessage m, TimeZoneInfo tz)
    {
        var header = $"— {E(m.ClientName)} / {E(m.MonitorName)}\n{E(m.Url)}\n";
        return m.Kind == StatusTransition.Recovered
            ? $"🟢 <b>RECUPERADO</b> {header}Duración: {FormatDuration(m.Duration ?? TimeSpan.Zero)}"
            : $"🔴 <b>CAÍDO</b> {header}Causa: {E(m.Cause ?? "desconocida")}\nDesde: {TimeZoneInfo.ConvertTime(m.At, tz):yyyy-MM-dd HH:mm}";
    }

    public static string FormatDuration(TimeSpan d)
    {
        if (d.TotalDays >= 1) return $"{(int)d.TotalDays}d {d.Hours}h";
        if (d.TotalHours >= 1) return $"{(int)d.TotalHours}h {d.Minutes:00}m";
        if (d.TotalMinutes >= 1) return $"{d.Minutes}m {d.Seconds:00}s";
        return $"{d.Seconds}s";
    }

    private static string E(string s) => WebUtility.HtmlEncode(s);
}
