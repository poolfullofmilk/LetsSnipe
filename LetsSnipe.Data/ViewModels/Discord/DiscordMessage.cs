namespace LetsSnipe.Data.ViewModels.Discord;

public sealed record DiscordMessage(
    ulong Id,
    ulong ChannelId,
    ulong? GuildId,
    ulong AuthorId,
    string Content,
    int Flags,
    MessageEmbed? Embed,
    IReadOnlyList<MessageButton> Buttons,
    IReadOnlyList<ulong> MentionIds,
    bool IsEdit = false,
    NamedItem? Player = null
)
{
    public const long DiscordEpoch = 1420070400000;

    public DateTimeOffset SentAt =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)(Id >> 22) + DiscordEpoch);
}
