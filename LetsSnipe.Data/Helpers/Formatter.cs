using System.Diagnostics;
using System.Globalization;

namespace LetsSnipe.Data.Helpers;

public static class Formatter
{
    private static readonly CultureInfo s_invariant = CultureInfo.InvariantCulture;

    static Formatter()
    {
        Debug.Assert(SelfTestPasses());
    }

    public static string FormatDuration(TimeSpan duration, bool seconds = true)
    {
        // Two Largest Parts Like 2h5m, Rounded Up Without Seconds
        var total = Math.Max(0, duration.TotalSeconds);
        var whole = seconds ? (long)Math.Round(total) : (long)Math.Ceiling(total / 60) * 60;
        var parts = new (long Amount, string Unit)[]
        {
            (whole / 86400, "d"),
            (whole / 3600 % 24, "h"),
            (whole / 60 % 60, "m"),
            (whole % 60, "s"),
        };
        var first = Array.FindIndex(parts, part => part.Amount > 0);
        if (first < 0)
        {
            return seconds ? "0s" : "0m";
        }

        return string.Concat(
            parts
                .Skip(first)
                .Take(2)
                .Where(part => part.Amount > 0)
                .Select(part => $"{part.Amount}{part.Unit}")
        );
    }

    public static string FormatTime(DateTimeOffset at, DateTimeOffset now)
    {
        // A Static Time, 13h27m Today, 23 Nov 13h27m Before
        var local = at.ToLocalTime();
        var time = local.ToString("H'h'mm'm'", s_invariant);
        return local.Date == now.ToLocalTime().Date
            ? time
            : $"{local.ToString("d MMM", s_invariant)} {time}";
    }

    public static string FormatNumber(int value)
    {
        return value.ToString("N0", s_invariant);
    }

    public static string FormatKakera(int value)
    {
        return FormatNumber(value) + " ka";
    }

    public static string FormatSeconds(TimeSpan duration)
    {
        // Two Decimals, Like 1.62 s, A Claim's Own Speed
        return duration.TotalSeconds.ToString("0.00", s_invariant) + " s";
    }

    private static bool SelfTestPasses()
    {
        var clock = new DateTime(2026, 11, 24, 13, 30, 0);
        var now = new DateTimeOffset(clock, TimeZoneInfo.Local.GetUtcOffset(clock));
        return FormatDuration(TimeSpan.Zero) == "0s"
            && FormatDuration(TimeSpan.FromSeconds(192)) == "3m12s"
            && FormatDuration(TimeSpan.FromMinutes(125.4)) == "2h5m"
            && FormatDuration(TimeSpan.FromHours(3)) == "3h"
            && FormatDuration(TimeSpan.FromSeconds(3601)) == "1h"
            && FormatDuration(TimeSpan.FromHours(30)) == "1d6h"
            && FormatDuration(TimeSpan.FromSeconds(-5)) == "0s"
            && FormatDuration(TimeSpan.FromSeconds(192), seconds: false) == "4m"
            && FormatDuration(TimeSpan.FromSeconds(30), seconds: false) == "1m"
            && FormatDuration(TimeSpan.FromMinutes(539.2), seconds: false) == "9h"
            && FormatDuration(TimeSpan.FromMinutes(538.5), seconds: false) == "8h59m"
            && FormatDuration(TimeSpan.Zero, seconds: false) == "0m"
            && FormatTime(now.AddMinutes(-23), now) == "13h07m"
            && FormatTime(now.AddDays(-1), now) == "23 Nov 13h30m"
            && FormatSeconds(TimeSpan.FromMilliseconds(1618)) == "1.62 s";
    }
}
