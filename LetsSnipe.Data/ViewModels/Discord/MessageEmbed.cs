namespace LetsSnipe.Data.ViewModels.Discord;

public sealed record MessageEmbed(
    string? AuthorName,
    string? Description,
    string? FooterText,
    bool HasImage
);
