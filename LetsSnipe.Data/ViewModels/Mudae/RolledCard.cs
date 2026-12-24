namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record RolledCard(
    string Name,
    int Kakera,
    string? Owner,
    IReadOnlyList<ulong> WishedBy,
    IReadOnlyList<ulong> SeriesWishedBy,
    bool HasChaosKey = false,
    bool IsEvent = false
)
{
    public bool IsClaimed => Owner is not null;

    public bool IsClaimable => !IsClaimed && !IsEvent;
}
