namespace MonitorApp.Core.Domain;

public class SiteMonitor
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ClientId { get; set; }
    public Client Client { get; set; } = null!;
    public required string Name { get; set; }
    public required string Url { get; set; }
    public int IntervalMinutes { get; set; } = 5;
    public int TimeoutSeconds { get; set; } = 30;
    public MonitorStatus Status { get; set; } = MonitorStatus.Pending;
    public int ConsecutiveFailures { get; set; }
    /// Primer fallo de la racha actual; se limpia con un éxito, al pausar/reanudar o al cambiar la URL.
    public DateTimeOffset? FailingSince { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
    public DateTimeOffset NextCheckAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
