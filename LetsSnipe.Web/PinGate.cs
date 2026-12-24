using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using LetsSnipe.Data.Helpers;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace LetsSnipe.Web;

public sealed partial class PinGate
{
    private const int TriesBeforeLock = 5;
    private static readonly TimeSpan s_lockTime = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan s_ticketLife = TimeSpan.FromMinutes(1);
    private const string PinClaim = "Pin";

    private readonly byte[]? _pin;
    private readonly string _stamp;
    private readonly ConcurrentDictionary<string, (bool Remember, DateTimeOffset At)> _tickets =
        new();
    private readonly Lock _gate = new();
    private int _wrongTries;
    private DateTimeOffset _lockedUntil;

    public PinGate(IConfiguration configuration, IHostEnvironment environment)
    {
        var pin = configuration["Pin"]?.Trim();
        _pin = pin is not null && SixDigits().IsMatch(pin) ? Encoding.UTF8.GetBytes(pin) : null;
        IsOpen = _pin is null && environment.IsDevelopment();

        _stamp = _pin is null
            ? ""
            : Convert.ToHexString(SHA256.HashData([.. "LetsSnipe:"u8, .. _pin]));
    }

    public static TimeSpan Remembered { get; } = TimeSpan.FromDays(30);

    public static TimeSpan Forgotten { get; } = TimeSpan.FromHours(12);

    public bool IsOpen { get; }

    public bool HasPin => _pin is not null;

    public (string? Ticket, string? Problem) TryPin(string? pin, bool remember)
    {
        if (_pin is null)
        {
            return (null, "No PIN Set Yet");
        }

        lock (_gate)
        {
            var now = DateTimeOffset.UtcNow;
            if (now < _lockedUntil)
            {
                return (null, LockedText(_lockedUntil - now));
            }

            var digits = string.Concat(
                (pin ?? "").Where(char.IsDigit).Select(digit => (int)char.GetNumericValue(digit))
            );
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(digits), _pin))
            {
                _wrongTries++;
                if (_wrongTries < TriesBeforeLock)
                {
                    var left = TriesBeforeLock - _wrongTries;
                    return (null, $"Wrong PIN, {left} {(left == 1 ? "Try" : "Tries")} Left");
                }

                _wrongTries = 0;
                _lockedUntil = now + s_lockTime;
                return (null, LockedText(s_lockTime));
            }

            _wrongTries = 0;
            foreach (var (old, entry) in _tickets)
            {
                if (now - entry.At > s_ticketLife)
                {
                    _tickets.TryRemove(old, out _);
                }
            }

            var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            _tickets[ticket] = (remember, now);
            return (ticket, null);
        }
    }

    private static string LockedText(TimeSpan left)
    {
        return $"Too Many Tries, Wait {Formatter.FormatDuration(left, seconds: false)}";
    }

    public bool TryFinish(string? ticket, out bool remember)
    {
        remember = false;
        if (ticket is null || !_tickets.TryRemove(ticket, out var entry))
        {
            return false;
        }

        remember = entry.Remember;
        return DateTimeOffset.UtcNow - entry.At < s_ticketLife;
    }

    public ClaimsPrincipal Principal()
    {
        return new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, "Owner"), new Claim(PinClaim, _stamp)],
                CookieAuthenticationDefaults.AuthenticationScheme
            )
        );
    }

    public bool Matches(ClaimsPrincipal? principal)
    {
        return HasPin && principal?.FindFirstValue(PinClaim) == _stamp;
    }

    public static string LocalOrHome(string? returnUrl)
    {
        return returnUrl is ['/', not '/' and not '\\', ..] or "/" ? returnUrl : "/";
    }

    [GeneratedRegex(@"^\d{6}$")]
    private static partial Regex SixDigits();
}
