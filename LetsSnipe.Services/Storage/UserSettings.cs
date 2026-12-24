using System.Text.Json.Serialization;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.ViewModels.Discord;
using Microsoft.Extensions.Logging;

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
    public const int LayLowSteals = 2;

    public const int ReplyLength = 200;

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

    [JsonIgnore]
    public IReadOnlyList<string> Rolls => RollCommands is { Length: > 0 } rolls ? rolls : ["$wa"];

    [JsonIgnore]
    public bool Solo => Mode == PlayMode.Solo;

    [JsonIgnore]
    public bool Snipes => !Solo && ClaimFromOthers;

    public static string? PickReply(string? replies)
    {
        var options = replies?.Split(
            ',',
            StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries
        ) ?? [];
        return options.Length > 0 ? options[Random.Shared.Next(options.Length)] : null;
    }

    public static UserSettings Load(ILogger logger)
    {
        return JsonFile.Read("settings.json", new UserSettings(), logger).Normalized();
    }

    public void Save(ILogger logger)
    {
        JsonFile.Write("settings.json", this, logger);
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
            TagReply =
                PickReply(reply) is null ? null
                : reply!.Length > ReplyLength ? reply[..ReplyLength]
                : reply,
        };
    }
}
