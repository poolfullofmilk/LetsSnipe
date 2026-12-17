using LetsSnipe.Data.Enums;

namespace LetsSnipe.Data.ViewModels.Mudae;

public sealed record Upgrade(
    string Name,
    string Command,
    int? Price,
    int? TowerFloor = null,
    Badge? Badge = null,
    int Level = 0
);
