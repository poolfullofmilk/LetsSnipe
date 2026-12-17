using System.ComponentModel.DataAnnotations;
using LetsSnipe.Data.Enums;

namespace LetsSnipe.Data.Models;

public sealed class Activity
{
    public int Id { get; set; }

    // The Server Picked When It Happened
    public ulong GuildId { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public ActivityKind Kind { get; set; }

    // Ponytail: Unused, Servers Are Told Apart By Id
    [MaxLength(100)]
    public string? ServerName { get; set; }

    [MaxLength(500)]
    public required string Text { get; set; }

    // The Card A Bracketed Part Of The Text Opens
    [MaxLength(200)]
    public string? Link { get; set; }
}
