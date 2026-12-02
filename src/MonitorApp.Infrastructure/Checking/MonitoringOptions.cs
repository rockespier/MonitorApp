namespace MonitorApp.Infrastructure.Checking;

public class MonitoringOptions
{
    public const string Section = "Monitoring";

    public int PollSeconds { get; set; } = 10;
    public int MaxConcurrency { get; set; } = 20;
    /// Id de zona horaria (Windows o IANA) usada en los mensajes de alerta.
    public string DisplayTimeZone { get; set; } = "UTC";
    public int RetentionDays { get; set; } = 90;

    public TimeZoneInfo GetDisplayTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(DisplayTimeZone);
}
