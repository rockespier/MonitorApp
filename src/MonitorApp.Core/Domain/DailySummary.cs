namespace MonitorApp.Core.Domain;

public class DailySummary
{
    public Guid MonitorId { get; set; }
    public DateOnly Date { get; set; }
    public decimal UptimePercent { get; set; }
    public int AvgResponseMs { get; set; }
}
