using System.Text.Json.Serialization;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.ViewModels.Discord;

namespace LetsSnipe.Services.Storage;

public sealed record UserSettings(
    bool Enabled = false,
    string? DiscordToken = null,
    ServerChannel? Server = null,
    PlayMode Mode = PlayMode.LayLow,
    string[]? RollCommands = null,
    RollMode RollMode = RollMode.Random,
    bool KakeraAndDailies = false,
    int ClaimKakera = 300,
    ulong[]? Players = null,
    string? TagReply = null,
    bool EmailClaims = true,
    bool Restricted = false,
    bool BuyUpgrades = false,
    bool DivorceCards = false,
    int DivorceKakera = 300,
    bool ClaimFromOthers = true
)
{
    // Laying Low Takes From Others Twice A Day At Most
    public const int LayLowSteals = 2;

    public const int ReplyLength = 200;

    // Mudae's Own Roll Commands, Prefix Included
    public static readonly string[] RollChoices =
    [
        "$wa",
        "$ha",
        "$ma",
        "$wg",
        "$hg",
        "$mg",
        "$w",
        "$h",
        "$m",
    ];

    // Never Empty, So A Batch Always Has Something To Send
    [JsonIgnore]
    public IReadOnlyList<string> Rolls => RollCommands is { Length: > 0 } rolls ? rolls : ["$wa"];

    [JsonIgnore]
    public bool Solo => Mode == PlayMode.Solo;

    // Laying Low May Take Others' Cards, Alone Nobody Rolls
    [JsonIgnore]
    public bool Snipes => !Solo && ClaimFromOthers;

    // Comma Separated Replies, One Picked At Random
    public static string? PickReply(string? replies)
    {
        var options = replies?.Split(
            ',',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
        ) ?? [];
        return options.Length > 0 ? options[Random.Shared.Next(options.Length)] : null;
    }

    public static UserSettings Load()
    {
        return JsonFile.Read("settings.json", new UserSettings()).Normalized();
    }

    public void Save()
    {
        JsonFile.Write("settings.json", this);
    }

    public UserSettings Normalized()
    {
        var reply = TagReply?.Trim();
        return this with
        {
            RollCommands =
            [
                .. RollChoices.Where(command => RollCommands?.Contains(command) == true),
            ],
            // The Roll Channel Is Never Private, Wishlists Would Show There
            Server =
                Server is { } server && server.PrivateChannelId == server.ChannelId
                    ? server with
                    {
                        PrivateChannelId = null,
                        PrivateChannelName = null,
                    }
                    : Server,
            Mode = Enum.IsDefined(Mode) ? Mode : PlayMode.LayLow,
            RollMode = Enum.IsDefined(RollMode) ? RollMode : RollMode.Random,
            ClaimKakera = Math.Clamp(ClaimKakera, 1, 100_000),
            DivorceKakera = Math.Clamp(DivorceKakera, 1, 100_000),
            // Nothing To Pick Means None, Long Ones Are Cut
            TagReply =
                PickReply(reply) is null ? null
                : reply!.Length > ReplyLength ? reply[..ReplyLength]
                : reply,
        };
    }
}
