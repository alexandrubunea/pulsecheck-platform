namespace PulseCheck.Shared;

using Microsoft.EntityFrameworkCore;
using PulseCheck.Shared.Models;

public sealed class PulseDbContext(DbContextOptions<PulseDbContext> options) : DbContext(options)
{
    public DbSet<Target> Targets => Set<Target>();
    public DbSet<Result> CheckResults => Set<Result>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Building Target entity
        modelBuilder.Entity<Target>(b =>
            {
                b.ToTable("targets");
                b.HasKey(x => x.Id);
                b.Property(x => x.Name).HasMaxLength(120).IsRequired();
                b.Property(x => x.Url).HasMaxLength(2048).IsRequired();
                b.Property(x => x.IntervalSeconds).HasColumnName("interval_seconds");
                b.Property(x => x.CreatedAt).HasColumnName("created_at");
            });

        // Building CheckResult entity
        modelBuilder.Entity<Result>(b =>
            {
                b.ToTable("checks");
                b.HasKey(x => x.Id);
                b.Property(x => x.TargetId).HasColumnName("target_id");
                b.Property(x => x.CheckedAt).HasColumnName("checked_at");
                b.Property(x => x.StatusCode).HasColumnName("status_code");
                b.Property(x => x.LatencyMilliseconds).HasColumnName("latency_ms");
                b.Property(x => x.Success).HasColumnName("success");
                b.Property(x => x.ErrorMessage).HasColumnName("error_message");

                b.HasOne<Target>()
                    .WithMany()
                    .HasForeignKey(x => x.TargetId)
                    .OnDelete(DeleteBehavior.Cascade);

                b.HasIndex(x => new { x.TargetId, x.CheckedAt });
            });



    }
}