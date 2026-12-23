using LetsSnipe.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace LetsSnipe.Data;

public sealed class LetsSnipeContext(DbContextOptions<LetsSnipeContext> options)
    : DbContext(options)
{
    public DbSet<Claim> Claims => Set<Claim>();

    public DbSet<Activity> Activities => Set<Activity>();

    public const string Schema = "letssnipe";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Claim>().HasIndex(claim => new { claim.GuildId, claim.ClaimedAt });
        modelBuilder
            .Entity<Activity>()
            .HasIndex(activity => new { activity.GuildId, activity.OccurredAt });
    }
}
