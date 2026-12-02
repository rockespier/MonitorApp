using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MonitorApp.Core.Domain;

namespace MonitorApp.Infrastructure.Data.Configurations;

public class SiteMonitorConfiguration : IEntityTypeConfiguration<SiteMonitor>
{
    public void Configure(EntityTypeBuilder<SiteMonitor> b)
    {
        b.ToTable("Monitors");
        b.Property(x => x.Name).HasMaxLength(200).IsRequired();
        b.Property(x => x.Url).HasMaxLength(2048).IsRequired();
        b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
        // Token de concurrencia (columna de sistema xmin): un chequeo en vuelo no pisa pausas/ediciones de la API
        b.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
        b.HasIndex(x => x.NextCheckAt).HasFilter("\"Status\" <> 'Paused'");
        b.HasMany<Check>().WithOne().HasForeignKey(x => x.MonitorId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany<Incident>().WithOne().HasForeignKey(x => x.MonitorId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany<DailySummary>().WithOne().HasForeignKey(x => x.MonitorId).OnDelete(DeleteBehavior.Cascade);
    }
}
