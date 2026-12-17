using LetsSnipe.Data.Models;
using Microsoft.EntityFrameworkCore;

namespace LetsSnipe.Data;

public sealed class LetsSnipeContext(DbContextOptions<LetsSnipeContext> options)
    : DbContext(options)
{
    public DbSet<Claim> Claims => Set<Claim>();

    public DbSet<Activity> Activities => Set<Activity>();

    // Its Own Schema In The Shared Database
    public const string Schema = "letssnipe";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);

        // One Server At A Time, Newest First
        modelBuilder.Entity<Claim>().HasIndex(claim => new { claim.GuildId, claim.ClaimedAt });
        modelBuilder
            .Entity<Activity>()
            .HasIndex(activity => new { activity.GuildId, activity.OccurredAt });
    }
}
