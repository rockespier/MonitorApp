using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MonitorApp.Core.Domain;

namespace MonitorApp.Infrastructure.Data.Configurations;

public class CheckConfiguration : IEntityTypeConfiguration<Check>
{
    public void Configure(EntityTypeBuilder<Check> b)
    {
        b.Property(x => x.Error).HasMaxLength(1000);
        b.HasIndex(x => new { x.MonitorId, x.CheckedAt });
    }
}

public class IncidentConfiguration : IEntityTypeConfiguration<Incident>
{
    public void Configure(EntityTypeBuilder<Incident> b)
    {
        b.Property(x => x.Cause).HasMaxLength(1000).IsRequired();
        b.Ignore(x => x.Duration);
        b.HasIndex(x => new { x.MonitorId, x.StartedAt });
    }
}

public class DailySummaryConfiguration : IEntityTypeConfiguration<DailySummary>
{
    public void Configure(EntityTypeBuilder<DailySummary> b)
    {
        b.HasKey(x => new { x.MonitorId, x.Date });
        b.Property(x => x.UptimePercent).HasPrecision(5, 2);
    }
}
