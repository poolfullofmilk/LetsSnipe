namespace LetsSnipe.Data.ViewModels.Mudae;

public readonly record struct RollPlan(DateTimeOffset At, bool Rests, bool Away, long Hour);
