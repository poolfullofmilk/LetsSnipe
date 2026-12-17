namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record Wishlist(IReadOnlyList<string> Names, DateTimeOffset ReadAt);
