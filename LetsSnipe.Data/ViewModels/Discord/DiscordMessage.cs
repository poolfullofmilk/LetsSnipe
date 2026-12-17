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
    // Discord Snowflakes Count From The Start Of 2015
    public const long DiscordEpoch = 1420070400000;

    // Discord Ids Carry The Moment The Message Was Sent
    public DateTimeOffset SentAt =>
        DateTimeOffset.FromUnixTimeMilliseconds((long)(Id >> 22) + DiscordEpoch);
}
