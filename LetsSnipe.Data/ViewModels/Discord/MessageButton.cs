namespace LetsSnipe.Data.ViewModels.Discord;

public sealed record MessageButton(string CustomId, string? EmojiName, bool Disabled, bool Green);
