using System.Collections.Concurrent;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace LetsSnipe.Web;

public sealed partial class PinGate
{
    // Five Wrong Tries Lock Sign In For Five Minutes
    private const int TriesBeforeLock = 5;
    private static readonly TimeSpan s_lockTime = TimeSpan.FromMinutes(5);

    // A Ticket Turns Into The Cookie Within A Minute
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

        // A Changed PIN Changes The Stamp, Signing Every Browser Out
        _stamp = _pin is null
            ? ""
            : Convert.ToHexString(SHA256.HashData([.. "LetsSnipe:"u8, .. _pin]));
    }

    // Remembered Browsers Stay Signed In This Long
    public static TimeSpan Remembered { get; } = TimeSpan.FromDays(30);

    // Others Stay Signed In Half A Day At Most
    public static TimeSpan Forgotten { get; } = TimeSpan.FromHours(12);

    // Open Only On This PC Without A PIN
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
                return (
                    null,
                    $"Too Many Tries, Wait {Math.Ceiling((_lockedUntil - now).TotalMinutes)} Min"
                );
            }

            // Digits Only, Whatever A Phone Keyboard Added Or Swapped
            var digits = string.Concat(
                (pin ?? "").Where(char.IsDigit).Select(digit => (int)char.GetNumericValue(digit))
            );
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(digits), _pin))
            {
                _wrongTries++;
                if (_wrongTries < TriesBeforeLock)
                {
                    return (null, $"Wrong PIN, {TriesBeforeLock - _wrongTries} Tries Left");
                }

                _wrongTries = 0;
                _lockedUntil = now + s_lockTime;
                return (null, $"Too Many Tries, Wait {s_lockTime.TotalMinutes} Min");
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

    public bool TryFinish(string? ticket, out bool remember)
    {
        // Each Ticket Works Once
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
        // Only Paths On This Site, Never Another One
        return returnUrl is ['/', not '/' and not '\\', ..] or "/" ? returnUrl : "/";
    }

    [GeneratedRegex(@"^\d{6}$")]
    private static partial Regex SixDigits();
}
