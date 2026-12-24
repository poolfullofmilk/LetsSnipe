using LetsSnipe.Data.Helpers;
using LetsSnipe.Data.ViewModels.Discord;
using LetsSnipe.Data.ViewModels.Mudae;
using Microsoft.Extensions.Logging;

namespace LetsSnipe.Services.Storage;

public sealed record MudaeMemory(
    int? PremiumTier = null,
    DateTimeOffset? PremiumReadAt = null,
    Dictionary<ulong, ServerRules>? Rules = null,
    Dictionary<ulong, DateTimeOffset>? RulesReadAt = null,
    Dictionary<ulong, NamedItem>? Players = null,
    Dictionary<ulong, HashSet<ulong>>? Rollers = null,
    NamedItem? Account = null,
    List<NamedItem>? Guilds = null,
    Dictionary<ulong, List<NamedItem>>? Channels = null,
    Dictionary<ulong, List<NamedItem>>? Members = null,
    Dictionary<ulong, Dictionary<ulong, Wishlist>>? Wishlists = null,
    Dictionary<ulong, int>? RollsPerHour = null,
    Dictionary<ulong, DateTimeOffset>? ClaimResets = null,
    int? RollSeed = null,
    DateOnly? StoleOn = null,
    int Stolen = 0,
    SavedTimers? Timers = null,
    Dictionary<ulong, List<int>>? CardValues = null,
    Dictionary<ulong, KakeraBook>? Kakera = null
)
{
    public static bool IsStale(DateTimeOffset readAt)
    {
        return DateTimeOffset.UtcNow
            >= Chance.DueAfter(readAt, TimeSpan.FromDays(6), TimeSpan.FromDays(2));
    }

    public static MudaeMemory Load(ILogger logger)
    {
        return JsonFile.Read("memory.json", new MudaeMemory(), logger);
    }

    public void Save(ILogger logger)
    {
        JsonFile.Write("memory.json", this, logger);
    }
}
