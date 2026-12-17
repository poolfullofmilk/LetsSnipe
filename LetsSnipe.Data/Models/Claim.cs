using System.ComponentModel.DataAnnotations;
using LetsSnipe.Data.Enums;

namespace LetsSnipe.Data.Models;

public sealed class Claim
{
    public int Id { get; set; }

    // Where It Was Claimed
    public ulong GuildId { get; set; }
    public ulong ChannelId { get; set; }

    // Ponytail: Unused, Servers Are Told Apart By Id
    [MaxLength(100)]
    public string? ServerName { get; set; }

    [MaxLength(200)]
    public required string CharacterName { get; set; }

    [MaxLength(300)]
    public string? Series { get; set; }

    public int KakeraValue { get; set; }

    public ClaimReason Reason { get; set; }

    public bool IsWished { get; set; }

    public DateTimeOffset ClaimedAt { get; set; }

    // The Claimed Card In Discord
    [MaxLength(200)]
    public string? Link { get; set; }

    // Ponytail: Unused Since The Cleanup Went, Migrations Only Add
    public DateTimeOffset? DivorcedAt { get; set; }

    public int? DivorceKakera { get; set; }
}
