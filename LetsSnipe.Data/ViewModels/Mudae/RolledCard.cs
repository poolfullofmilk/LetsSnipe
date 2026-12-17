namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record RolledCard(
    string Name,
    int Kakera,
    string? Owner,
    IReadOnlyList<ulong> WishedBy,
    IReadOnlyList<ulong> SeriesWishedBy,
    bool HasChaosKey = false
)
{
    public bool IsClaimed => Owner is not null;
}
