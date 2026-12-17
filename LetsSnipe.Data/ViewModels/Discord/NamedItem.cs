namespace LetsSnipe.Data.ViewModels.Discord;

public sealed record NamedItem(
    ulong Id,
    string Name,
    string? IconUrl = null,
    bool EndsGroup = false
);
