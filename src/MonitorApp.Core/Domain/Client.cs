namespace MonitorApp.Core.Domain;

public class Client
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public string? Contact { get; set; }
    public string? Notes { get; set; }
    public List<SiteMonitor> Monitors { get; set; } = [];
}
