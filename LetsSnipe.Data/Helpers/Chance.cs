namespace LetsSnipe.Data.Helpers;

public static class Chance
{
    public static DateTimeOffset DueAfter(DateTimeOffset since, TimeSpan least, TimeSpan spread)
    {
        var share = new Random((int)(since.UtcTicks % int.MaxValue)).NextDouble();
        return since + least + (spread * share);
    }

    public static TimeSpan Between(TimeSpan least, TimeSpan most)
    {
        var share = Random.Shared.NextDouble();
        return least + ((most - least) * share * share);
    }

    public static Random Seeded(int seed, long key)
    {
        var mixed = (ulong)(uint)seed ^ ((ulong)key * 0x9E3779B97F4A7C15);
        mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9;
        mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
        return new Random((int)(mixed >> 33));
    }
}
