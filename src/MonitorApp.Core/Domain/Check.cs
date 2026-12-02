namespace MonitorApp.Core.Domain;

public class Check
{
    public long Id { get; set; }
    public Guid MonitorId { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public bool Success { get; set; }
    public int? StatusCode { get; set; }
    public int ResponseTimeMs { get; set; }
    public string? Error { get; set; }
}
