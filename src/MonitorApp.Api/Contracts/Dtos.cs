using MonitorApp.Core.Domain;

namespace MonitorApp.Api.Contracts;

public record LoginRequest(string Email, string Password);
public record MeDto(string Email);

public record ClientRequest(string Name, string? Contact, string? Notes);
public record ClientDto(Guid Id, string Name, string? Contact, string? Notes, int MonitorCount);

public record MonitorRequest(Guid ClientId, string Name, string Url, int IntervalMinutes, int TimeoutSeconds);

public record MonitorSummaryDto(
    Guid Id, Guid ClientId, string ClientName, string Name, string Url, MonitorStatus Status,
    decimal Uptime24h, int? LastResponseMs, DateTimeOffset? LastCheckedAt);

public record MonitorDetailDto(
    Guid Id, Guid ClientId, string ClientName, string Name, string Url, MonitorStatus Status,
    decimal Uptime24h, int? LastResponseMs, DateTimeOffset? LastCheckedAt,
    int IntervalMinutes, int TimeoutSeconds, decimal Uptime7d, decimal Uptime30d);

public record ResponseTimePointDto(DateTimeOffset At, int Ms, bool Success);

public record IncidentDto(Guid Id, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int? DurationSeconds, string Cause);
