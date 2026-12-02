namespace MonitorApp.Core.Domain;

public class Incident
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MonitorId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public required string Cause { get; set; }

    public TimeSpan? Duration => EndedAt - StartedAt;
}
