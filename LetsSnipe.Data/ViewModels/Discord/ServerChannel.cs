namespace LetsSnipe.Data.ViewModels.Discord;

public sealed record ServerChannel(
    ulong GuildId,
    string GuildName,
    string? GuildIconUrl,
    ulong ChannelId,
    string ChannelName,
    ulong? PrivateChannelId = null,
    string? PrivateChannelName = null
);
