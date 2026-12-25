using System.Threading.Channels;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Helpers;
using LetsSnipe.Data.Models;
using LetsSnipe.Data.ViewModels.Discord;
using LetsSnipe.Data.ViewModels.Mudae;
using LetsSnipe.Services.Discord;
using LetsSnipe.Services.Storage;
using Microsoft.Extensions.Logging;

namespace LetsSnipe.Services.Mudae;

internal sealed class MudaeChannel(MudaeAgent agent, ServerChannel server)
{
    private static readonly TimeSpan s_replyTimeout = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan s_claimMargin = TimeSpan.FromSeconds(3);

    private static readonly TimeSpan s_rollReplyAge = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan s_replayedAge = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan s_shortestQuiet = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan s_longestQuiet = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan s_soloShortestClaim = TimeSpan.FromSeconds(1.8);
    private static readonly TimeSpan s_soloLongestClaim = TimeSpan.FromSeconds(9);

    private static readonly TimeSpan s_layLowShortestClaim = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan s_layLowLongestClaim = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan s_longestQuietWait = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan s_latestRollStart = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan s_longestSleep = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan s_shortestSleep = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_resetMargin = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan s_rounding = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan s_retryDelay = TimeSpan.FromMinutes(2);
    private const int MostDoublings = 6;

    private const int FailuresToTell = 3;

    private static readonly TimeSpan s_dailyLeast = TimeSpan.FromHours(20);
    private static readonly TimeSpan s_dailySpread = TimeSpan.FromHours(8);

    private static readonly TimeSpan s_closingTime = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan s_claimSettleTime = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan s_tagReplyWindow = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan s_wishlistRetry = TimeSpan.FromMinutes(1);

    private const string ClaimEmoji = "💖";

    private const int MissesBeforeGivingUp = 3;
    private const int RememberedIds = 1000;

    private const int MostHourlyRolls = 40;

    private const int UsualHourlyRolls = 10;

    private const int UsualClaimWorth = 300;

    private static readonly TimeSpan s_payoutWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_payoutArrives = TimeSpan.FromSeconds(2);

    private static readonly TimeSpan s_powerMargin = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> s_privateCommands =
    [
        "$settings",
        "$overview",
        "$k",
        "$kt",
    ];

    private const double ButtonsPerMk = 1.4;

    private const double RollsResetsPerDay = 1.2;

    private const double RolledShare = 0.7;

    private const double DivorcedShare = 0.5;

    private const int MostDivorced = 20;

    private const double UsualClaimedShare = 0.02;
    private const int UsualRollsSeen = 200;

    private const int MostMoreRolls = 8;

    private static readonly TimeSpan s_buyingRest = TimeSpan.FromDays(1);
    private static readonly TimeSpan s_kakeraRest = TimeSpan.FromDays(1);

    private readonly Lock _gate = new();
    private readonly List<Waiter> _waiters = [];
    private readonly Queue<(ulong AuthorId, DateTimeOffset At)> _rollCommands = new();
    private readonly Queue<(ulong AuthorId, DateTimeOffset At)> _dailyKakeraCommands = new();
    private readonly Channel<DiscordMessage> _incoming = Channel.CreateUnbounded<DiscordMessage>(
        new UnboundedChannelOptions { SingleReader = true }
    );
    private readonly HashSet<string> _clickedButtons = [];
    private readonly HashSet<string> _poweredButtons = [];

    private readonly HashSet<ulong> _mkCards = [];
    private readonly HashSet<ulong> _claimedMessages = [];

    private readonly HashSet<ulong> _openCards = [];
    private readonly Dictionary<ulong, PendingClaim> _pendingClaims = [];

    private (List<Roll> Rolled, int RollsToCome)? _lastBatch;
    private readonly SemaphoreSlim _wake = new(0);

    private readonly Dictionary<ulong, ulong?> _rollers = [];

    private readonly Dictionary<ulong, Wishlist> _spiteWishes = [];
    private readonly HashSet<ulong> _staleWishlists = [];
    private readonly List<Roll> _spiteMisses = [];

    private readonly HashSet<(ulong Player, string Name)> _seriesWishes = [];

    private readonly Dictionary<ulong, TimeSpan> _sentIn = [];

    private readonly List<Click> _clicks = [];

    private readonly SemaphoreSlim _speaking = new(1, 1);

    private DateTimeOffset? _stoleAt;

    private DateTimeOffset? _checkSoonAt;
    private bool _forceTimers = true;
    private volatile bool _rulesRead;
    private volatile bool _kakeraRead;

    private DateTimeOffset _kakeraRetryAt;
    private bool _kakeraFailed;

    private volatile bool _rollNow;
    private volatile bool _divorceNow;

    private readonly HashSet<string> _refusedInPrivate = [];

    private long _lastOtherTicks;

    public ChannelStatus Status { get; private set; } = new() { Server = server };

    private long? _restLoggedFor;
    private long? _sessionRanFor;

    private ServerChannel Server => Status.Server;

    public ulong ChannelId => Server.ChannelId;

    private RollPlan? Plan => Status.PlanRolls(agent.Settings.RollMode, agent.Settings.Mode);

    private bool CanRoll =>
        Status is { CanClaim: true, RollsLeft: not 0 }
        || (agent.Settings.KakeraAndDailies && Status.MkRolls > 0);

    private bool Around => Plan is not { Away: true } && !agent.Asleep;

    private TimeSpan ClaimWindow =>
        TimeSpan.FromSeconds(Status.Rules?.ClaimSeconds ?? 30) - s_claimMargin;

    private int? HoursToCome => Status.HoursToCome(agent.Settings.RollMode, agent.Settings.Mode);

    private int LaterRolls => (HoursToCome ?? 0) * (Status.RollsPerHour ?? UsualHourlyRolls);

    private List<int>? CardValues =>
        agent.Memory.CardValues is not { } known ? null
        : known.GetValueOrDefault(ChannelId) is { Count: >= Odds.FewestValues } own ? own
        : known.Values.MaxBy(values => values.Count);

    private int StockedRolls =>
        agent.Settings.KakeraAndDailies && agent.Status.RollsResetStock > 0
            ? Status.RollsPerHour ?? UsualHourlyRolls
            : 0;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    #region Loop
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var processing = ProcessIncomingAsync(cancellationToken);
        var failures = 0;

        var memory = agent.Memory;
        var rules = memory.Rules?.GetValueOrDefault(ChannelId);
        _rulesRead =
            rules is { ResetMinute: not null }
            && memory.RulesReadAt?.GetValueOrDefault(ChannelId) is { } readAt
            && !MudaeMemory.IsStale(readAt);
        if (rules is not null)
        {
            Update(status => status with { Rules = rules });
        }

        var seed = memory.RollSeed ?? Random.Shared.Next();
        if (memory.RollSeed is null)
        {
            agent.Remember(remembered => remembered with { RollSeed = seed });
        }

        Update(status => status with { RollSeed = seed });
        _kakeraRead = agent.Kakera is { ReadAt: not null, NoBuyingUntil: null };

        if (agent.Kakera.Badges is not null)
        {
            PlanUpgrades();
        }

        if (memory.RollsPerHour?.GetValueOrDefault(ChannelId) is { } perHour and > 0)
        {
            Update(status => status with { RollsPerHour = perHour });
        }

        if (memory.ClaimResets is { } resets && resets.TryGetValue(ChannelId, out var clock))
        {
            var now = DateTimeOffset.UtcNow;
            Update(status =>
                status with
                {
                    ClaimResetAt = ChannelStatus.NextAfter(clock, status.ClaimEvery, now),
                    RollsResetAt = ChannelStatus.NextAfter(clock, ChannelStatus.RollsEvery, now),
                }
            );
        }

        if (
            memory.Timers is { } saved
            && saved.ChannelId == ChannelId
            && DateTimeOffset.UtcNow < DailyCheckAt(saved.CheckedAt)
        )
        {
            var now = DateTimeOffset.UtcNow;
            Update(status => saved.Into(status).AdvancedTo(now, memory.PremiumTier ?? 0));
            agent.UpdateAccount(account => saved.Into(account).AdvancedTo(now));
            lock (_gate)
            {
                _forceTimers = false;
            }
        }

        lock (_gate)
        {
            foreach (var (playerId, list) in memory.Wishlists?.GetValueOrDefault(ChannelId) ?? [])
            {
                _spiteWishes[playerId] = list;
            }
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            if (!agent.Gateway.IsConnected)
            {
                await _wake.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
                continue;
            }

            lock (_gate)
            {
                _checkSoonAt = null;
            }

            try
            {
                if (await CycleAsync(cancellationToken))
                {
                    failures = 0;
                }
                else
                {
                    RequestCheck(DateTimeOffset.UtcNow + RetryDelay(++failures));
                    if (failures == FailuresToTell)
                    {
                        Record(
                            ActivityKind.Problem,
                            $"Got No Answer From Mudae in #{Server.ChannelName}, It Needs the $ Prefix, English and That Channel Allowed"
                        );
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                if (failures++ == 0)
                {
                    Record(
                        ActivityKind.Problem,
                        $"Failed a Round with {exception.GetType().Name}, Retrying"
                    );
                }

                RequestCheck(DateTimeOffset.UtcNow + RetryDelay(failures));
                Update(status => status with { IsChecking = false });
            }
            finally
            {
                Update(status => status with { IsDivorcing = _divorceNow });
            }

            await WaitForNextRunAsync(
                failures > 0 ? DateTimeOffset.UtcNow + RetryDelay(failures) : NextRunAt(),
                cancellationToken
            );
        }

        _incoming.Writer.TryComplete();
        await processing.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    private async Task<bool> CycleAsync(CancellationToken cancellationToken)
    {
        var rollNow = _rollNow;
        _rollNow = false;
        var divorceNow = _divorceNow;
        _divorceNow = false;

        if (agent.SendsNothing || agent.Replaced)
        {
            var at = DateTimeOffset.UtcNow;
            Update(status => status.AdvancedTo(at, agent.Status.PremiumTier ?? 0));
            agent.UpdateAccount(status => status.AdvancedTo(at));
            return true;
        }

        await ReadSpiteWishesAsync(cancellationToken);

        bool forced;
        lock (_gate)
        {
            forced = _forceTimers;
            _forceTimers = false;
        }

        var urgent =
            forced
            || Status.CheckedAt is null
            || Status.ClaimResetAt is null
            || (Status.CanClaim == true && Status.RollsResetAt is null);
        if (urgent)
        {
            if (!await CheckAllAsync(cancellationToken))
            {
                return false;
            }

            if (Status is { CanClaim: true, RollsLeft: > 0 })
            {
                _sessionRanFor = null;
            }
        }

        var now = DateTimeOffset.UtcNow;
        Update(status => status.AdvancedTo(now, agent.Status.PremiumTier ?? 0));
        agent.UpdateAccount(status => status.AdvancedTo(now));
        if (divorceNow)
        {
            await DivorceLowAsync(now: true, cancellationToken);
        }

        var settings = agent.Settings;
        var plan = Plan;
        if (
            plan is { Rests: true } resting
            && CanRoll
            && !rollNow
            && _restLoggedFor != resting.Hour
        )
        {
            _restLoggedFor = resting.Hour;
            Record(ActivityKind.Roll, "Rested This Hour, Laying Low");
        }

        var session =
            rollNow
            || plan is not { } due
            || (!due.Rests && now >= due.At && _sessionRanFor != due.Hour);
        if (!session)
        {
            return true;
        }

        if (
            !urgent
            && Status.CheckedAt is { } checkedAt
            && now >= DailyCheckAt(checkedAt)
            && !await CheckAllAsync(cancellationToken)
        )
        {
            return false;
        }

        _sessionRanFor = plan?.Hour;

        if (settings.KakeraAndDailies)
        {
            await UseDailyKakeraAsync(forClick: false, cancellationToken);
        }

        if (
            settings.KakeraAndDailies
            && agent.TryTakeDaily()
            && await SendAsync("$daily", cancellationToken)
        )
        {
            Record(ActivityKind.Daily, "Used $daily, a Rolls Reset Went in Stock");
        }

        if (
            !_kakeraRead
            || agent.Kakera.ReadAt is not { } kakeraReadAt
            || MudaeMemory.IsStale(kakeraReadAt)
        )
        {
            await ReadKakeraAsync(cancellationToken);
        }

        if (agent.Kakera is { Badges: not null } book && !(book.NoBuyingUntil > now))
        {
            PlanUpgrades();
        }

        await DivorceLowAsync(now: false, cancellationToken);
        await BuyUpgradeAsync(cancellationToken);
        await ClaimAgainAsync(cancellationToken);

        if (!CanRoll)
        {
            return true;
        }

        await RollAsync(rollNow, cancellationToken);
        return true;
    }

    private async Task<bool> CheckAllAsync(CancellationToken cancellationToken)
    {
        if (await AskTimersAsync(cancellationToken) is not { } timers)
        {
            return false;
        }

        if (agent.PremiumStale)
        {
            await ReadPremiumAsync(cancellationToken);
        }

        if (!_rulesRead)
        {
            _rulesRead = await ReadRulesAsync(cancellationToken);
        }

        if (!_kakeraRead)
        {
            await ReadKakeraAsync(cancellationToken);
        }

        ApplyTimers(timers);
        return true;
    }

    internal static DateTimeOffset DailyCheckAt(DateTimeOffset since)
    {
        return Chance.DueAfter(since, s_dailyLeast, s_dailySpread);
    }

    private static TimeSpan RetryDelay(int failures)
    {
        var delay = s_retryDelay * Math.Pow(2, Math.Clamp(failures - 1, 0, MostDoublings));
        return Chance.Between(delay, delay * 1.5);
    }

    private async Task WaitForNextRunAsync(
        DateTimeOffset nextRunAt,
        CancellationToken cancellationToken
    )
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            DateTimeOffset target;
            lock (_gate)
            {
                target = _checkSoonAt is { } soon && soon < nextRunAt ? soon : nextRunAt;
            }

            var wait = target - DateTimeOffset.UtcNow;
            if (wait <= TimeSpan.Zero)
            {
                return;
            }

            await _wake.WaitAsync(wait, cancellationToken);
        }
    }

    private DateTimeOffset NextRunAt()
    {
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset?[] times =
        [
            Status.ClaimResetAt,
            Status.RollsResetAt,
            Plan is { Rests: false } due && _sessionRanFor != due.Hour ? due.At : null,
        ];
        var wait = times.Where(time => time > now).Min() + s_resetMargin - now ?? s_longestSleep;
        return now
            + (
                wait < s_shortestSleep ? s_shortestSleep
                : wait > s_longestSleep ? s_longestSleep
                : wait
            );
    }

    public void CheckEverything()
    {
        _rulesRead = false;
        _kakeraRead = false;
        _kakeraRetryAt = default;
        _kakeraFailed = false;
        lock (_gate)
        {
            _refusedInPrivate.Clear();
            _spiteWishes.Clear();
            _seriesWishes.Clear();
        }

        Update(status => status with { IsChecking = true });
        RequestCheck(DateTimeOffset.UtcNow);
    }

    public void RollNow()
    {
        _rollNow = true;
        RequestCheck(DateTimeOffset.UtcNow, forceTimers: false);
    }

    public void DivorceNow()
    {
        _divorceNow = true;
        Update(status => status with { IsDivorcing = true });
        RequestCheck(DateTimeOffset.UtcNow, forceTimers: false);
    }

    public void Rename(ServerChannel server)
    {
        Update(status => status with { Server = server });
    }

    public void RequestCheck(DateTimeOffset at, bool forceTimers = true)
    {
        lock (_gate)
        {
            _checkSoonAt = _checkSoonAt is { } soon && soon < at ? soon : at;
            _forceTimers |= forceTimers;
        }

        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }
    #endregion

    #region Commands
    private async Task<bool> ReadRulesAsync(CancellationToken cancellationToken)
    {
        var reply = await CommandAsync(
            "$settings",
            (message, _) => MudaeText.ParseRules(message.Content) is not null,
            cancellationToken
        );
        if (MudaeText.ParseRules(reply?.Content) is not { } rules)
        {
            return false;
        }

        Update(status => status with { Rules = rules });
        agent.Remember(memory =>
            memory with
            {
                Rules = new(memory.Rules ?? []) { [ChannelId] = rules },
                RulesReadAt = new(memory.RulesReadAt ?? []) { [ChannelId] = DateTimeOffset.UtcNow },
            }
        );
        return true;
    }

    private async Task ReadPremiumAsync(CancellationToken cancellationToken)
    {
        var reply = await CommandAsync(
            "$overview",
            (message, _) => MudaeText.PremiumTierOf(message.Content) is not null,
            cancellationToken
        );
        if (MudaeText.PremiumTierOf(reply?.Content) is { } tier)
        {
            agent.UpdateAccount(status => status with { PremiumTier = tier });
            agent.Remember(memory =>
                memory with
                {
                    PremiumTier = tier,
                    PremiumReadAt = DateTimeOffset.UtcNow,
                }
            );
        }
    }

    private async Task<DiscordMessage?> AskTimersAsync(CancellationToken cancellationToken)
    {
        var reply = await CommandAsync(
            "$tu",
            (message, _) =>
                MudaeText.IsTimers(message.Content)
                && agent.IsMe(MudaeText.ParseTimers(message.Content).Owner),
            cancellationToken
        );
        if (reply is null)
        {
            agent.Logger.LogWarning("Got No Reply To $tu: Server={Server}", Server.GuildName);
            Update(status => status with { IsChecking = false });
        }

        return reply;
    }

    private void ReadTimers(DiscordMessage message)
    {
        if (message.IsEdit || !MudaeText.IsTimers(message.Content))
        {
            return;
        }

        var timers = MudaeText.ParseTimers(message.Content);
        if (agent.IsMe(timers.Owner) || (timers.Owner is null && message.ChannelId != ChannelId))
        {
            ApplyTimers(message);
            return;
        }

        LearnClock(message, timers.ClaimResetMinutes, timers.RollsResetMinutes);
    }

    private void LearnClock(DiscordMessage message, int? claimMinutes, int? rollsMinutes)
    {
        var claimResetAt = Clocked(ResetAt(message, claimMinutes), claim: true);
        var rollsResetAt = Clocked(ResetAt(message, rollsMinutes), claim: false);
        var filled = Status.ClaimResetAt is null ? claimResetAt : null;
        Update(status =>
            status with
            {
                ClaimResetAt = status.ClaimResetAt ?? claimResetAt,
                RollsResetAt = status.RollsResetAt ?? rollsResetAt,
            }
        );
        WakeAtReset(filled);
    }

    private void WakeAtReset(DateTimeOffset? resetAt)
    {
        if (resetAt is { } at)
        {
            RequestCheck(at + s_resetMargin, forceTimers: false);
        }
    }

    private void ApplyTimers(DiscordMessage reply)
    {
        var timers = MudaeText.ParseTimers(reply.Content);
        var now = reply.SentAt;

        DateTimeOffset? At(int? minutes) => minutes is { } value ? now.AddMinutes(value) : null;
        var claimResetAt = Clocked(ResetAt(reply, timers.ClaimResetMinutes), claim: true);
        var rollsResetAt = Clocked(ResetAt(reply, timers.RollsResetMinutes), claim: false);
        Update(status =>
        {
            status = status with
            {
                CheckedAt = now,
                IsChecking = false,
                CanClaim = timers.CanClaim ?? status.CanClaim,
                ClaimResetAt = claimResetAt ?? status.ClaimResetAt,
                ClaimAgainAt = At(timers.ClaimAgainMinutes) ?? status.ClaimAgainAt,
                RollsLeft = timers.RollsLeft ?? status.RollsLeft,
                MkRolls = timers.MkRolls ?? 0,
                RollsResetAt = rollsResetAt ?? status.RollsResetAt,
                PowerCost = timers.PowerCost ?? status.PowerCost,
                OwnPowerCost = timers.OwnPowerCost ?? status.OwnPowerCost,
            };

            return timers.Power is { } power ? status.ReadPower(power, now)
                : timers.KakeraReactMinutes is { } wait ? status.WaitingForPower(wait, now)
                : status;
        });
        agent.UpdateAccount(account =>
            account with
            {
                DailyAt = (timers.DailyReady == true ? now : At(timers.DailyMinutes))
                    ?? account.DailyAt,
                RollsResetStock = timers.RollsResetStock ?? account.RollsResetStock,
                DailyKakeraAt = At(timers.DailyKakeraMinutes) ?? account.DailyKakeraAt,
                DailyKakeraStock = timers.DailyKakeraStock ?? account.DailyKakeraStock,
                DailyKakeraFull = timers.DailyKakeraFull,
            }
        );
        if (timers.Kakera is { } balance)
        {
            agent.UpdateKakera(ChannelId, book => book with { Balance = balance });
        }

        if (timers.RollsLeft is { } left && left > Status.RollsPerHour)
        {
            RememberRollsPerHour(left);
        }

        SettleOldClaims(now - s_claimSettleTime);
    }

    private DateTimeOffset? ResetAt(DiscordMessage reply, int? minutes)
    {
        if (minutes is not { } wait)
        {
            return null;
        }

        var estimate = reply.SentAt.AddMinutes(wait);
        var wholeMinute = new DateTimeOffset(
            estimate.UtcTicks - (estimate.UtcTicks % TimeSpan.TicksPerMinute),
            TimeSpan.Zero
        );
        if (Status.Rules?.ResetMinute is not { } minute)
        {
            return wholeMinute;
        }

        var onMinute = wholeMinute.AddMinutes(minute - wholeMinute.Minute);
        return (onMinute - estimate).TotalMinutes switch
        {
            > 30 => onMinute.AddHours(-1),
            < -30 => onMinute.AddHours(1),
            _ => onMinute,
        };
    }

    private async Task<bool> ReadKakeraAsync(CancellationToken cancellationToken)
    {
        if (DateTimeOffset.UtcNow < _kakeraRetryAt)
        {
            return false;
        }

        var page = await AloneAsync(
            () =>
                CommandAsync(
                    "$k",
                    (message, _) => MudaeText.ParseBadges(message) is not null,
                    cancellationToken
                ),
            cancellationToken
        );
        var tower = page is null
            ? null
            : await AloneAsync(
                () =>
                    CommandAsync(
                        "$kt",
                        (message, _) => MudaeText.ParseTower(message) is not null,
                        cancellationToken
                    ),
                cancellationToken
            );

        var before = agent.Kakera;
        if (
            page is null
            || MudaeText.ParseBadges(page) is not var (balance, badges)
            || (tower is null && before.TowerLevel is not null)
        )
        {
            _kakeraRetryAt = DateTimeOffset.UtcNow + (_kakeraFailed ? s_kakeraRest : TimeSpan.Zero);
            _kakeraFailed = true;
            return false;
        }

        var built = tower is null ? null : MudaeText.ParseTower(tower);
        agent.UpdateKakera(ChannelId, book =>
            book with
            {
                Balance = balance ?? book.Balance,
                Badges = badges,
                TowerLevel = built?.Level,
                FloorPrice = built?.Price,
                Floors = built?.Floors,
                ReadAt = DateTimeOffset.UtcNow,
            }
        );
        _kakeraRead = true;
        _kakeraFailed = false;

        var more = agent.Kakera.MoreRolls - before.MoreRolls;
        if (before.Badges is not null && more > 0 && Status.RollsPerHour is { } perHour)
        {
            RememberRollsPerHour(perHour + more);
        }

        if (before is { NoBuyingUntil: not null, Next: { } tried } && agent.Kakera.Has(tried))
        {
            agent.UpdateKakera(ChannelId, book => book with { NoBuyingUntil = null });
            Record(ActivityKind.Upgrade, $"Bought {TextOf(tried)}");
        }

        PlanUpgrades();
        return true;
    }

    private void PlanUpgrades()
    {
        var settings = agent.Settings;
        var play = settings.Mode;
        var premium = agent.Memory.PremiumTier ?? 0;
        var sessions = ChannelStatus.SessionsPerDay(play);
        var perHour = Status.RollsPerHour
            ?? agent.Memory.RollsPerHour?.GetValueOrDefault(ChannelId)
            ?? UsualHourlyRolls;
        var claimHours = Status.ClaimEvery.TotalHours;
        var rolled = claimHours * sessions / ChannelStatus.HoursAwake(play);
        var values = CardValues;
        var book = agent.Kakera;
        var plays = settings.KakeraAndDailies ? 1 : 0;
        var economy = new Economy
        {
            MkButtons = plays * premium * ButtonsPerMk * (sessions + RollsResetsPerDay),
            RollButtons =
                plays
                * perHour
                * sessions
                * RolledShare
                * (UsualClaimedShare * UsualRollsSeen + book.ClaimedSeen)
                / (UsualRollsSeen + book.RollsSeen),
            DailyKakera = plays * TimeSpan.FromDays(1) / agent.Status.DailyKakeraCooldown,
            Bonus = premium switch
            {
                0 => 0,
                1 => 0.05,
                2 => 0.15,
                _ => 0.25,
            },
            HoursAwake = ChannelStatus.HoursAwake(play),
            ClaimsPerDay = ChannelStatus.HoursAwake(play) / claimHours,
            DivorcedShare = settings.DivorceCards ? DivorcedShare : 0,
            ClaimWorth =
            [
                .. Enumerable
                    .Range(0, MostMoreRolls)
                    .Select(more =>
                        Odds.BestOf(values, Math.Max(1, (int)((perHour + more) * rolled)))
                        ?? UsualClaimWorth
                    ),
            ],
        };
        agent.UpdateKakera(ChannelId, kept =>
            kept with
            {
                Route = UpgradePlanner.Plan(kept, economy),
            }
        );
    }

    private static string TextOf(Upgrade upgrade)
    {
        return upgrade.Price is { } price
            ? $"{upgrade.Name} for {Formatter.FormatKakera(price)}"
            : upgrade.Name;
    }

    private void RememberRollsPerHour(int perHour)
    {
        Update(status => status with { RollsPerHour = perHour });
        agent.Remember(memory =>
            memory with
            {
                RollsPerHour = new(memory.RollsPerHour ?? []) { [ChannelId] = perHour },
            }
        );
    }

    private async Task DivorceLowAsync(bool now, CancellationToken cancellationToken)
    {
        var settings = agent.Settings;
        var at = DateTimeOffset.UtcNow;
        var last = agent.Kakera.DivorcedAt;
        if (!settings.DivorceCards || (!now && (last is null || at < DailyCheckAt(last.Value))))
        {
            if (settings.DivorceCards && last is null)
            {
                agent.UpdateKakera(ChannelId, book => book with { DivorcedAt = at });
            }

            return;
        }

        agent.UpdateKakera(ChannelId, book => book with { DivorcedAt = at });
        var owner = agent.Gateway.UserName;
        var harem = await AloneAsync(
            async () =>
                await ReadPagesAsync(
                    await WaitForAsync(
                        (message, _) => MudaeText.HaremOf(message, owner) is not null,
                        () => SendAsync("$mmnk=", cancellationToken),
                        acceptsEdits: false,
                        cancellationToken
                    ),
                    message => MudaeText.HaremOf(message, owner),
                    cancellationToken
                ),
            cancellationToken
        );
        if (harem is null)
        {
            Record(ActivityKind.Problem, "Could Not Read the Harem to Divorce From");
            return;
        }

        var low = harem
            .Where(card => card.Kakera < settings.DivorceKakera && !card.Name.Contains('$'))
            .Chunk(MostDivorced)
            .ToList();
        if (now && low.Count == 0)
        {
            Record(
                ActivityKind.Divorce,
                $"No Card Under {Formatter.FormatKakera(settings.DivorceKakera)} to Divorce"
            );
        }

        foreach (var cards in low)
        {
            if (!await DivorceAsync(cards, cancellationToken))
            {
                return;
            }
        }
    }

    private async Task<bool> DivorceAsync(
        (string Name, int Kakera)[] cards,
        CancellationToken cancellationToken
    )
    {
        List<string> names = [.. cards.Select(card => card.Name)];
        var done = await AloneAsync(
            async () =>
            {
                var reply = await WaitForAsync(
                    (message, _) =>
                        MudaeText.ParseRoll(message) is null
                        && (MudaeText.AsksToConfirm(message) || MudaeText.Mentions(message, names)),
                    () => SendAsync($"$divorce {string.Join("$", names)}", cancellationToken),
                    acceptsEdits: false,
                    cancellationToken
                );

                if (reply is null || !MudaeText.AsksToDivorce(reply, names))
                {
                    agent.Logger.LogWarning(
                        "Declined A Divorce Question: Text={Text}",
                        $"{reply?.Content} {reply?.Embed?.Description}"
                    );
                    if (reply is null || MudaeText.AsksToConfirm(reply))
                    {
                        await SendAsync("n", cancellationToken, quiet: false);
                    }

                    return null;
                }

                return await WaitForAsync(
                    (message, _) => MudaeText.IsDivorced(message),
                    () => SendAsync("y", cancellationToken, quiet: false),
                    acceptsEdits: false,
                    cancellationToken
                );
            },
            cancellationToken
        );

        var listed = string.Join(", ", names);
        if (done is null)
        {
            Record(ActivityKind.Problem, $"Got No Confirmation for Divorcing {listed}");
            return false;
        }

        var worth = MudaeText.DivorceGain(done.Content) ?? cards.Sum(card => card.Kakera);
        Earn(KakeraSource.Divorces, worth);
        Record(ActivityKind.Divorce, $"Divorced {listed} for {Formatter.FormatKakera(worth)}");
        return true;
    }

    private async Task BuyUpgradeAsync(CancellationToken cancellationToken)
    {
        var before = agent.Kakera;
        if (
            !agent.Settings.BuyUpgrades
            || before.NoBuyingUntil > DateTimeOffset.UtcNow
            || before.Next is not { Price: { } price } upgrade
            || !(before.Balance >= price)
        )
        {
            return;
        }

        agent.UpdateKakera(ChannelId, book =>
            book with
            {
                NoBuyingUntil = DateTimeOffset.UtcNow + s_buyingRest,
            }
        );
        await AloneAsync(
            async () =>
            {
                var question = await WaitForAsync(
                    (message, _) => MudaeText.AsksToConfirm(message),
                    () => SendAsync(upgrade.Command, cancellationToken),
                    acceptsEdits: false,
                    cancellationToken
                );

                return question is not null
                    && !(MudaeText.AskedPrice(question) > price)
                    && await SendAsync("y", cancellationToken, quiet: false);
            },
            cancellationToken
        );

        if (!await ReadKakeraAsync(cancellationToken))
        {
            _kakeraRead = false;
            return;
        }

        if (agent.Kakera.NoBuyingUntil is not null)
        {
            Record(ActivityKind.Problem, $"Failed to Buy {TextOf(upgrade)}, Trying Again Tomorrow");
            return;
        }

        if (await AskTimersAsync(cancellationToken) is { } timers)
        {
            ApplyTimers(timers);
        }
    }

    private async Task UseDailyKakeraAsync(bool forClick, CancellationToken cancellationToken)
    {
        if (
            !(forClick ? agent.Kakera.RefillsPower : agent.Status.DailyKakeraFull)
            || !agent.TryTakeDailyKakera()
        )
        {
            return;
        }

        Task<DiscordMessage?> AskAsync(string text, bool first) =>
            WaitForAsync(
                (message, sender) =>
                    (
                        MudaeText.DailyKakeraGain(message.Content) is not null
                        && sender == agent.Gateway.UserId
                    ) || (first && MudaeText.AsksToUseDailyKakera(message.Content)),
                () => SendAsync(text, cancellationToken, quiet: first && !forClick),
                acceptsEdits: false,
                cancellationToken
            );
        var reply = await AloneAsync(
            async () =>
            {
                var answer = await AskAsync("$dk", first: true);
                return MudaeText.AsksToUseDailyKakera(answer?.Content)
                    ? await AskAsync("y", first: false)
                    : answer;
            },
            cancellationToken
        );

        if (MudaeText.DailyKakeraGain(reply?.Content) is not { } gain)
        {
            RequestCheck(DateTimeOffset.UtcNow + s_retryDelay);
            return;
        }

        RefillPower();
        Earn(KakeraSource.DailyKakera, gain, MudaeText.DailyKakeraTotal(reply!.Content));
        Record(
            ActivityKind.Daily,
            $"Used $dk for {Formatter.FormatKakera(gain)}, {(forClick ? "Kakera Power Was Short" : "the Stock Was Full")}"
        );
    }

    private async Task ClaimAgainAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var emerald = agent.Kakera.LevelOf(Badge.Emerald);
        if (
            !agent.Settings.KakeraAndDailies
            || Status.RollsLeft == 0
            || !Status.CanClaimAgain(emerald, now)
        )
        {
            return;
        }

        var refusal = await AloneAsync(
            () =>
                CommandAsync(
                    "$rt",
                    (message, _) => MudaeText.ParseTimers(message.Content).ClaimAgainMinutes > 0,
                    cancellationToken
                ),
            cancellationToken
        );
        var reply = refusal ?? await AskTimersAsync(cancellationToken);
        if (reply is null)
        {
            return;
        }

        var wait = MudaeText.ParseTimers(refusal?.Content).ClaimAgainMinutes is { } minutes
            ? TimeSpan.FromMinutes(minutes)
            : KakeraBook.ClaimAgainEvery(emerald);
        Update(status => status with { ClaimAgainAt = now + wait });
        if (refusal is not null)
        {
            return;
        }

        ApplyTimers(reply);
        if (Status.CanClaim == true)
        {
            Record(ActivityKind.Daily, "Used $rt, One More Claim Before the Reset");
        }
    }

    private void RefillPower()
    {
        if (agent.Kakera.RefillsPower)
        {
            var now = DateTimeOffset.UtcNow;
            Update(status => status.Refilled(now));
        }
    }

    private async Task ReadSpiteWishesAsync(CancellationToken cancellationToken)
    {
        var settings = agent.Settings;
        if (!settings.Snipes || Server.PrivateChannelId is not { } privateId)
        {
            return;
        }

        List<ulong> read = [];
        foreach (var playerId in settings.Players ?? [])
        {
            bool due;
            lock (_gate)
            {
                if (_refusedInPrivate.Contains("$wl"))
                {
                    break;
                }

                var now = DateTimeOffset.UtcNow;
                var known = _spiteWishes.GetValueOrDefault(playerId);
                due =
                    known is null
                    || now >= DailyCheckAt(known.ReadAt)
                    || (_staleWishlists.Contains(playerId) && now - known.ReadAt > s_wishlistRetry);
            }

            if (!due)
            {
                continue;
            }

            var names = await ReadWishlistAsync(privateId, playerId, cancellationToken);
            Wishlist wishlist;
            lock (_gate)
            {
                _staleWishlists.Remove(playerId);

                wishlist = _spiteWishes[playerId] = new(
                    names ?? _spiteWishes.GetValueOrDefault(playerId)?.Names ?? [],
                    DateTimeOffset.UtcNow
                );
            }

            if (names is null)
            {
                agent.Logger.LogWarning(
                    "Got No Wishlist To Spite: Server={Server}",
                    Server.GuildName
                );
                continue;
            }

            read.Add(playerId);
            agent.Remember(memory =>
            {
                var lists = new Dictionary<ulong, Dictionary<ulong, Wishlist>>(
                    memory.Wishlists ?? []
                );
                lists[ChannelId] = new(lists.GetValueOrDefault(ChannelId) ?? [])
                {
                    [playerId] = wishlist,
                };
                return memory with { Wishlists = lists };
            });
        }

        List<Roll> misses;
        lock (_gate)
        {
            misses = [.. _spiteMisses];
            _spiteMisses.Clear();
        }

        foreach (var (message, card, seenAt) in misses)
        {
            if (IsSpiteWish(card.Name, settings))
            {
                if (DateTimeOffset.UtcNow - seenAt < ClaimWindow)
                {
                    _ = TryClaimAsync(message, card, ClaimReason.Spite);
                }

                continue;
            }

            lock (_gate)
            {
                Cap(_seriesWishes);
                foreach (var wisher in card.WishedBy.Where(read.Contains))
                {
                    _seriesWishes.Add((wisher, card.Name));
                }
            }
        }
    }

    private async Task<List<string>?> ReadWishlistAsync(
        ulong privateId,
        ulong playerId,
        CancellationToken cancellationToken
    )
    {
        var page = await WaitForAsync(
            (message, _) =>
                message.ChannelId == privateId
                && (
                    MudaeText.WishlistOf(message) is not null
                    || MudaeText.IsRestricted(message.Content)
                ),
            () => agent.SendCommandAsync(privateId, $"$wl {playerId}", cancellationToken),
            acceptsEdits: false,
            cancellationToken
        );
        if (page is null)
        {
            return null;
        }

        if (MudaeText.IsRestricted(page.Content))
        {
            NoteRefused("$wl");
            return null;
        }

        return await ReadPagesAsync(page, MudaeText.WishlistOf, cancellationToken);
    }

    private async Task<List<T>?> ReadPagesAsync<T>(
        DiscordMessage? page,
        Func<DiscordMessage, IEnumerable<T>?> read,
        CancellationToken cancellationToken
    )
    {
        if (page is null)
        {
            return null;
        }

        List<T> items = [.. read(page) ?? []];
        while (
            MudaeText.PageOf(page?.Embed?.FooterText) is { } at
            && at.Page < at.Pages
            && page!.Buttons.FirstOrDefault(button => button.EmojiName == "wright") is { } next
        )
        {
            var shown = page;
            page = await WaitForAsync(
                (message, _) =>
                    message.Id == shown.Id
                    && MudaeText.PageOf(message.Embed?.FooterText)?.Page == at.Page + 1,
                async () =>
                {
                    await agent.Gateway.ClickAsync(shown, next, null, cancellationToken);
                    return true;
                },
                acceptsEdits: true,
                cancellationToken
            );

            if (page is null)
            {
                return null;
            }

            items.AddRange(read(page) ?? []);
        }

        return items;
    }

    private async Task RollAsync(bool rollNow, CancellationToken cancellationToken)
    {
        List<Roll> rolled = [];
        await RollBatchAsync(rolled, startsBatch: true, StockedRolls, cancellationToken);
        ClaimBest(rolled, LaterRolls + StockedRolls);

        if (
            Status.CanClaim == true
            && HoursToCome == 0
            && agent.Settings.KakeraAndDailies
            && agent.TryTakeRollsReset()
            && await AloneAsync(
                () => SendAsync("$rolls", cancellationToken, quiet: false),
                cancellationToken
            )
        )
        {
            var before = rolled.Count;

            Update(status =>
                status with
                {
                    RollsLeft = status.RollsPerHour,
                    MkRolls = Math.Max(status.MkRolls, agent.Status.PremiumTier ?? 0),
                }
            );
            await RollBatchAsync(rolled, startsBatch: false, stockedRolls: 0, cancellationToken);
            ClaimBest(rolled, LaterRolls);
            var more = rolled.Count - before;
            Record(
                ActivityKind.Daily,
                more switch
                {
                    0 => "Used $rolls, Got No New Rolls",
                    1 => "Used $rolls for 1 More Roll",
                    _ => $"Used $rolls for {more} More Rolls",
                }
            );
        }

        if (rolled.Count == 0)
        {
            return;
        }

        List<RolledCard> hourly;
        lock (_gate)
        {
            hourly =
            [
                .. rolled
                    .Where(roll => !_mkCards.Contains(roll.Message.Id))
                    .Select(roll => roll.Card),
            ];
        }

        agent.UpdateKakera(ChannelId, book =>
            book.Saw(hourly.Count, hourly.Count(card => card.IsClaimed))
        );

        var claimable = rolled.Where(roll => roll.Card.IsClaimable).ToList();
        RememberValues(claimable);
        var how = rollNow ? " on Roll Now" : "";
        var count = rolled.Count == 1 ? "1 Card" : $"{rolled.Count} Cards";
        if (claimable.Count == 0)
        {
            var (message, card, _) = rolled[^1];
            Record(
                ActivityKind.Roll,
                hourly.Count > 0
                    ? $"Rolled {count}{how}, None Free"
                    : $"Used $mk on [{card.Name}]{how}",
                LinkTo(message.Id)
            );
            return;
        }

        var (topMessage, top, _) = claimable.MaxBy(roll => roll.Card.Kakera)!;
        var kept = Status.CanClaim != true ? "" : ", Claim Kept";
        Record(
            ActivityKind.Roll,
            $"Rolled {count}{how}, Best [{top.Name}] ({Formatter.FormatKakera(top.Kakera)}){kept}",
            LinkTo(topMessage.Id)
        );
    }

    private void ClaimBest(List<Roll> rolled, int rollsToCome, bool closing = false)
    {
        var now = DateTimeOffset.UtcNow;
        Roll? best;
        lock (_gate)
        {
            best = rolled
                .Where(roll =>
                    _openCards.Contains(roll.Message.Id) && now - roll.SeenAt < ClaimWindow
                )
                .MaxBy(roll => roll.Card.Kakera);
        }

        if (
            best is null
            || Status.CanClaim != true
            || (closing && agent.Settings.Solo && now - best.SeenAt < ClaimWindow - s_closingTime)
        )
        {
            return;
        }

        var waiting = Odds.BestOf(CardValues, rollsToCome) ?? UsualClaimWorth;
        if (best.Card.Kakera >= waiting)
        {
            _lastBatch = ([.. rolled], rollsToCome);
            _ = TryClaimAsync(best.Message, best.Card, ClaimReason.BestRoll, (int)waiting);
        }
    }

    private void RememberValues(List<Roll> claimable)
    {
        agent.Remember(memory =>
        {
            var known = memory.CardValues?.GetValueOrDefault(ChannelId) ?? [];
            return memory with
            {
                CardValues = new(memory.CardValues ?? [])
                {
                    [ChannelId] =
                    [
                        .. known
                            .Concat(claimable.Select(roll => roll.Card.Kakera))
                            .TakeLast(Odds.MostValues),
                    ],
                },
            };
        });
    }

    private async Task RollBatchAsync(
        List<Roll> rolled,
        bool startsBatch,
        int stockedRolls,
        CancellationToken cancellationToken
    )
    {
        var rolls = agent.Settings.Rolls;

        var quiet = startsBatch;
        var speakBy = Status.RollsResetAt - s_latestRollStart;
        var known = Status.RollsLeft;
        var hourly = known ?? MostHourlyRolls;

        var mkRolls = agent.Settings.KakeraAndDailies ? Status.MkRolls : 0;
        var hourlyUsed = 0;
        var mkUsed = 0;
        var misses = 0;
        Update(status => status with { IsRolling = true });
        try
        {
            while (misses < MissesBeforeGivingUp)
            {
                var hourlyRoll = Status.CanClaim == true && hourlyUsed < hourly;
                if (!hourlyRoll && mkUsed >= mkRolls)
                {
                    break;
                }

                var command = hourlyRoll ? rolls[hourlyUsed % rolls.Count] : "$mk";
                var waitsForQuiet = quiet;
                var reply = await AloneAsync(
                    () =>
                        CommandAsync(
                            command,
                            (message, roller) =>
                                (
                                    roller == agent.Gateway.UserId
                                    && (
                                        MudaeText.ParseRoll(message) is not null
                                        || MudaeText.IsRollLimit(message.Content)
                                    )
                                ) || (!hourlyRoll && MudaeText.IsPremiumCommand(message.Content)),
                            cancellationToken,
                            waitsForQuiet,
                            speakBy
                        ),
                    cancellationToken
                );
                quiet = false;
                if (reply is null)
                {
                    misses++;
                    continue;
                }

                if (MudaeText.IsPremiumCommand(reply.Content))
                {
                    mkRolls = 0;
                    agent.UpdateAccount(status => status with { PremiumTier = 0 });
                    agent.Remember(memory => memory with { PremiumTier = 0, PremiumReadAt = null });
                    Record(ActivityKind.Problem, "Mudae Says $mk Needs Premium, Stopped Using It");
                    break;
                }

                if (MudaeText.IsRollLimit(reply.Content))
                {
                    hourly = hourlyUsed;
                    var limit = MudaeText.ParseTimers(reply.Content);
                    var resetAt = Clocked(ResetAt(reply, limit.RollsResetMinutes), claim: false);
                    if (limit.RollsPerHour is { } perHour && perHour != Status.RollsPerHour)
                    {
                        RememberRollsPerHour(perHour);
                    }

                    Update(status =>
                        status with
                        {
                            RollsPerHour = limit.RollsPerHour ?? status.RollsPerHour,
                            RollsResetAt = resetAt ?? status.RollsResetAt,
                        }
                    );
                    continue;
                }

                hourlyUsed += hourlyRoll ? 1 : 0;
                mkUsed += hourlyRoll ? 0 : 1;
                if (!hourlyRoll)
                {
                    lock (_gate)
                    {
                        Remember(_mkCards, reply.Id);
                    }
                }

                var card = MudaeText.ParseRoll(reply)!;
                rolled.Add(new Roll(reply, card, DateTimeOffset.UtcNow));
                if (card.IsEvent && await TakeEventAsync(reply, card, cancellationToken))
                {
                    known = null;
                    hourly = MostHourlyRolls;
                }

                var batchLeft = Math.Min(hourly, Status.RollsPerHour ?? hourly) - hourlyUsed;
                ClaimBest(
                    rolled,
                    Math.Max(batchLeft, 0) + LaterRolls + stockedRolls,
                    closing: true
                );
            }
        }
        finally
        {
            int? rollsLeft =
                hourlyUsed >= hourly ? 0
                : known is not null ? hourly - hourlyUsed
                : null;
            Update(status =>
                status with
                {
                    IsRolling = false,
                    RollsLeft = rollsLeft,
                    MkRolls = Math.Max(mkRolls - mkUsed, 0),
                }
            );
        }
    }

    private async Task<bool> TakeEventAsync(
        DiscordMessage message,
        RolledCard card,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await PressAsync(message, Chance.Between(s_soloShortestClaim, s_soloLongestClaim));
        }
        catch (HttpRequestException exception)
        {
            agent.Logger.LogWarning(
                "Failed To Take An Event Card: Name={Name}, Error={Type}",
                card.Name,
                exception.GetType().Name
            );
            return false;
        }

        Record(
            ActivityKind.Daily,
            $"Took the Free Event Card [{card.Name}] for More Rolls",
            LinkTo(message.Id)
        );
        await Task.Delay(s_payoutArrives, cancellationToken);
        return true;
    }

    private Task PressAsync(DiscordMessage message, TimeSpan after)
    {
        return MudaeText.ClaimButtonOf(message) is { } button
            ? agent.Gateway.ClickAsync(message, button, after, CancellationToken.None)
            : agent.Gateway.ReactAsync(message, ClaimEmoji, after);
    }

    private async Task<TReply> AloneAsync<TReply>(
        Func<Task<TReply>> speak,
        CancellationToken cancellationToken
    )
    {
        await _speaking.WaitAsync(cancellationToken);
        try
        {
            return await speak();
        }
        finally
        {
            _speaking.Release();
        }
    }

    private async Task<DiscordMessage?> CommandAsync(
        string command,
        Func<DiscordMessage, ulong?, bool> matches,
        CancellationToken cancellationToken,
        bool quiet = true,
        DateTimeOffset? speakBy = null
    )
    {
        var privateId = PrivateTargetOf(command);
        var reply = await WaitForAsync(
            (message, roller) =>
                matches(message, roller)
                || (message.ChannelId == privateId && MudaeText.IsRestricted(message.Content)),
            () => SendAsync(command, cancellationToken, quiet, speakBy),
            acceptsEdits: false,
            cancellationToken
        );
        if (reply is null || reply.ChannelId != privateId || !MudaeText.IsRestricted(reply.Content))
        {
            return reply;
        }

        NoteRefused(command);
        return await CommandAsync(command, matches, cancellationToken, quiet, speakBy);
    }

    private ulong? PrivateTargetOf(string command)
    {
        lock (_gate)
        {
            return
                s_privateCommands.Contains(command)
                && !_refusedInPrivate.Contains(command)
                && !agent.Settings.Solo
                ? Server.PrivateChannelId
                : null;
        }
    }

    private async Task<bool> SendAsync(
        string command,
        CancellationToken cancellationToken,
        bool quiet = true,
        DateTimeOffset? speakBy = null
    )
    {
        if (PrivateTargetOf(command) is { } privateId)
        {
            return await agent.SendCommandAsync(privateId, command, cancellationToken);
        }

        if (quiet)
        {
            await WaitForQuietAsync(cancellationToken, speakBy);
        }

        return await agent.SendCommandAsync(Server.ChannelId, command, cancellationToken);
    }

    private void NoteRefused(string command)
    {
        bool first;
        lock (_gate)
        {
            first = _refusedInPrivate.Add(command);
        }

        if (first)
        {
            Record(
                ActivityKind.Problem,
                command == "$wl"
                    ? "Mudae Refused $wl in the Private Channel, Wishlists Wait for Check Now"
                    : $"Mudae Refused {command} in the Private Channel, Sent in the Roll Channel"
            );
        }
    }

    private async Task<DiscordMessage?> WaitForAsync(
        Func<DiscordMessage, ulong?, bool> matches,
        Func<Task<bool>> send,
        bool acceptsEdits,
        CancellationToken cancellationToken
    )
    {
        var waiter = new Waiter(
            matches,
            acceptsEdits,
            new TaskCompletionSource<DiscordMessage>(
                TaskCreationOptions.RunContinuationsAsynchronously
            )
        );
        lock (_gate)
        {
            _waiters.Add(waiter);
        }

        try
        {
            return await send()
                ? await waiter.Reply.Task.WaitAsync(s_replyTimeout, cancellationToken)
                : null;
        }
        catch (TimeoutException)
        {
            return null;
        }
        finally
        {
            lock (_gate)
            {
                _waiters.Remove(waiter);
            }
        }
    }
    #endregion

    #region Messages
    public bool Owns(ulong channelId)
    {
        return channelId == ChannelId || channelId == Server.PrivateChannelId;
    }

    public void OnMessage(DiscordMessage message)
    {
        var now = DateTimeOffset.UtcNow;
        if (MudaeText.ChangesBadges(message.Content, message.AuthorId == agent.Gateway.UserId))
        {
            _kakeraRead = false;
        }

        if (message.ChannelId != ChannelId)
        {
            if (message.AuthorId == MudaeText.MudaeId && !Answer(message, null))
            {
                ReadTimers(message);
            }

            return;
        }

        if (message.AuthorId != MudaeText.MudaeId)
        {
            if (!message.IsEdit && message.AuthorId != agent.Gateway.UserId)
            {
                Interlocked.Exchange(ref _lastOtherTicks, now.UtcTicks);

                if (message.MentionIds.Contains(agent.Gateway.UserId) && TookSteal(now))
                {
                    _ = ReplyAsync(message, agent.Settings.TagReply);
                }
            }

            if (!message.IsEdit && MudaeText.IsRollCommand(message.Content))
            {
                lock (_gate)
                {
                    _rollCommands.Enqueue((message.AuthorId, now));
                }

                agent.SawPlayer(Server.GuildId, message.Player);
            }
            else if (!message.IsEdit && MudaeText.IsDailyKakeraCommand(message.Content))
            {
                lock (_gate)
                {
                    _dailyKakeraCommands.Enqueue((message.AuthorId, now));
                }
            }

            return;
        }

        var card = message.IsEdit ? null : MudaeText.ParseRoll(message);
        var slashPlayer =
            message.Player is { } player && player.Id != MudaeText.MudaeId ? player : null;
        var roller =
            message.IsEdit ? null
            : card is not null || MudaeText.IsRollLimit(message.Content)
                ? slashPlayer?.Id ?? TakeSender(_rollCommands, now)
            : MudaeText.DailyKakeraGain(message.Content) is not null
                ? slashPlayer?.Id ?? TakeSender(_dailyKakeraCommands, now)
            : null;
        if (card is not null)
        {
            agent.SawPlayer(Server.GuildId, slashPlayer);
            lock (_gate)
            {
                Cap(_rollers);
                _rollers[message.Id] = roller;
                if (card.IsClaimable)
                {
                    Remember(_openCards, message.Id);
                }
            }
        }
        else if (
            message.IsEdit
            && MudaeText.ParseRoll(message) is { IsClaimed: true } taken
            && Takes(message.Id)
            && agent.IsMe(taken.Owner)
        )
        {
            OnHandClaim(taken.Name, message.Id);
        }

        var settings = agent.Settings;
        var live = now - message.SentAt < s_replayedAge;
        if (live && settings is { KakeraAndDailies: true, Restricted: false })
        {
            _ = ClickKakeraAsync(message);
        }

        var answered = Answer(message, roller);
        if (!answered)
        {
            ReadTimers(message);
        }

        if (
            !answered
            && roller == agent.Gateway.UserId
            && MudaeText.DailyKakeraGain(message.Content) is { } handGain
        )
        {
            OnHandDailyKakera(handGain);
        }

        if (
            live
            && card is { IsClaimable: true }
            && ReasonToClaim(message, card, roller, settings) is { } reason
        )
        {
            var stolen = StolenToday();
            var why =
                settings.Solo || roller == agent.Gateway.UserId ? null
                : agent.Asleep ? "Asleep"
                : !Around ? "Away This Hour"
                : stolen >= UserSettings.LayLowSteals ? $"{stolen} Taken Today"
                : null;
            if (why is null)
            {
                _ = TryClaimAsync(message, card, reason);
            }
            else
            {
                Record(
                    ActivityKind.Claim,
                    $"Let [{card.Name}] ({Formatter.FormatKakera(card.Kakera)}) Go, {why}",
                    LinkTo(message.Id)
                );
            }
        }

        _incoming.Writer.TryWrite(message);
    }

    private bool Answer(DiscordMessage message, ulong? roller)
    {
        lock (_gate)
        {
            if (
                _waiters.FirstOrDefault(waiter =>
                    (waiter.AcceptsEdits || !message.IsEdit) && waiter.Matches(message, roller)
                )
                is not { } waiter
            )
            {
                return false;
            }

            _waiters.Remove(waiter);
            waiter.Reply.TrySetResult(message);
            return true;
        }
    }

    private ClaimReason? ReasonToClaim(
        DiscordMessage message,
        RolledCard card,
        ulong? roller,
        UserSettings settings
    )
    {
        if (!MayStealFrom(roller, settings))
        {
            return null;
        }

        if (card.WishedBy.Contains(agent.Gateway.UserId))
        {
            return ClaimReason.Wish;
        }

        if (!settings.Snipes)
        {
            return null;
        }

        if (IsSpiteWish(card.Name, settings))
        {
            return ClaimReason.Spite;
        }

        if (roller != agent.Gateway.UserId && card.Kakera >= settings.ClaimKakera)
        {
            return ClaimReason.Kakera;
        }

        if (Server.PrivateChannelId is null || agent.SendsNothing)
        {
            return null;
        }

        lock (_gate)
        {
            var unmatched = card
                .WishedBy.Where(id =>
                    settings.Players?.Contains(id) == true
                    && !card.SeriesWishedBy.Contains(id)
                    && !_seriesWishes.Contains((id, card.Name))
                )
                .ToList();
            if (unmatched.Count == 0)
            {
                return null;
            }

            _staleWishlists.UnionWith(unmatched);
            _spiteMisses.Add(new Roll(message, card, DateTimeOffset.UtcNow));
        }

        RequestCheck(DateTimeOffset.UtcNow, forceTimers: false);
        return null;
    }

    private bool IsSpiteWish(string name, UserSettings settings)
    {
        lock (_gate)
        {
            return (settings.Players ?? []).Any(playerId =>
                _spiteWishes.TryGetValue(playerId, out var wishes)
                && wishes.Names.Contains(name, StringComparer.OrdinalIgnoreCase)
            );
        }
    }

    private bool MayStealFrom(ulong? roller, UserSettings settings)
    {
        return roller is { } id
            && (
                id == agent.Gateway.UserId
                || (
                    settings.Snipes
                    && (
                        settings.Players is not { Length: > 0 } picked
                        || Array.IndexOf(picked, id) >= 0
                    )
                )
            );
    }

    private ulong? TakeSender(
        Queue<(ulong AuthorId, DateTimeOffset At)> commands,
        DateTimeOffset now
    )
    {
        lock (_gate)
        {
            while (commands.TryPeek(out var oldest) && now - oldest.At > s_rollReplyAge)
            {
                commands.Dequeue();
            }

            return commands.TryDequeue(out var next) ? next.AuthorId : null;
        }
    }

    private async Task ProcessIncomingAsync(CancellationToken cancellationToken)
    {
        await foreach (var message in _incoming.Reader.ReadAllAsync(cancellationToken))
        {
            try
            {
                Handle(message);
            }
            catch (Exception exception)
            {
                agent.Logger.LogWarning(
                    "Failed To Act On A Mudae Message: Error={Type}",
                    exception.GetType().Name
                );
            }
        }
    }

    private void Handle(DiscordMessage message)
    {
        if (agent.Logger.IsEnabled(LogLevel.Debug))
        {
            agent.Logger.LogDebug(
                "Read A Message: Server={Server}, Kind={Kind}, Content={Content}, Author={Author}, Description={Description}, Footer={Footer}, Buttons={Buttons}",
                Server.GuildName,
                message.IsEdit ? "Edit" : "Message",
                message.Content,
                message.Embed?.AuthorName,
                message.Embed?.Description,
                message.Embed?.FooterText,
                string.Join(", ", message.Buttons.Select(button => button.EmojiName))
            );
        }

        if (message.IsEdit)
        {
            if (IsPendingClaim(message.Id) && MudaeText.ParseRoll(message) is { Owner: { } owner })
            {
                SettleClaim(message.Id, owner);
            }

            return;
        }

        if (MudaeText.Married(message.Content) is { } married)
        {
            OnMarried(married.Owner, married.Name, message.Id);
            return;
        }

        if (MudaeText.KakeraGain(message.Content) is { } gain && agent.IsMe(gain.Owner))
        {
            OnKakeraGain(gain.Amount, gain.Color, gain.Free);
            return;
        }

        if (
            message.MentionIds.Contains(agent.Gateway.UserId)
            || agent.IsMe(MudaeText.OwnerOf(message.Content))
        )
        {
            var now = DateTimeOffset.UtcNow;
            if (MudaeText.ClaimRefusedMinutes(message.Content) is { } claimMinutes)
            {
                var resetAt = Clocked(ResetAt(message, claimMinutes), claim: true);
                Update(status => status with { CanClaim = false, ClaimResetAt = resetAt });
                WakeAtReset(resetAt);
                MissRefusedClaims();
            }

            if (MudaeText.KakeraRefusedMinutes(message.Content) is { } kakeraMinutes)
            {
                Update(status => status.WaitingForPower(kakeraMinutes, now));
            }
        }
        else if (MudaeText.ClaimRefusedMinutes(message.Content) is { } othersMinutes)
        {
            LearnClock(message, othersMinutes, null);
        }
    }

    private async Task TryClaimAsync(
        DiscordMessage message,
        RolledCard card,
        ClaimReason reason,
        int waiting = 0
    )
    {
        try
        {
            bool spent;
            lock (_gate)
            {
                if (!Remember(_claimedMessages, message.Id))
                {
                    return;
                }

                Status = Status.AdvancedTo(DateTimeOffset.UtcNow, agent.Status.PremiumTier ?? 0);

                spent = Status.CanClaim != false;
                if (spent)
                {
                    Status = Status with { CanClaim = false };
                    _pendingClaims[message.Id] = new(card, reason, waiting, DateTimeOffset.UtcNow);
                }
            }

            if (!spent)
            {
                RecordMiss(message.Id, card);
                return;
            }

            ulong? roller;
            lock (_gate)
            {
                roller = _rollers.GetValueOrDefault(message.Id);
            }

            var settings = agent.Settings;
            var after =
                settings.Solo ? Chance.Between(s_soloShortestClaim, s_soloLongestClaim)
                : roller != agent.Gateway.UserId
                    ? Chance.Between(s_layLowShortestClaim, s_layLowLongestClaim)
                : DiscordGateway.HumanPause;
            await PressAsync(message, after);

            var sentIn = DateTimeOffset.UtcNow - message.SentAt;
            lock (_gate)
            {
                Cap(_sentIn);
                _sentIn[message.Id] = sentIn;
            }

            agent.Logger.LogInformation(
                "Sent A Claim: Server={Server}, Name={Name}, Took={Milliseconds} ms",
                Server.GuildName,
                card.Name,
                (int)sentIn.TotalMilliseconds
            );

            agent.ChannelChanged();
            await Task.Delay(s_claimSettleTime);
            if (IsPendingClaim(message.Id))
            {
                if (agent.SendsNothing)
                {
                    Update(SpentClaim);
                }

                RequestCheck(DateTimeOffset.UtcNow);
            }
        }
        catch (Exception exception)
        {
            agent.Logger.LogWarning(
                "Failed To Claim: Name={Name}, Error={Type}",
                card.Name,
                exception.GetType().Name
            );

            bool unsent;
            lock (_gate)
            {
                unsent = _pendingClaims.Remove(message.Id);
            }

            if (unsent)
            {
                Update(status => status with { CanClaim = true });
                RequestCheck(DateTimeOffset.UtcNow);
                Record(
                    ActivityKind.Problem,
                    $"Failed to Claim [{card.Name}] ({Formatter.FormatKakera(card.Kakera)}) with {exception.GetType().Name}",
                    LinkTo(message.Id)
                );
            }
        }
    }

    private async Task ClickKakeraAsync(DiscordMessage message)
    {
        try
        {
            var kakera = message
                .Buttons.Where(button => !button.Disabled)
                .Select(button =>
                    (Button: button, Color: MudaeText.KakeraColorOf(button.EmojiName))
                )
                .Where(item => item.Color is not null)
                .Select(item =>
                    (
                        item.Button,
                        Color: item.Color!.Value,
                        Free: item.Button.Green || item.Color == KakeraColor.Purple
                    )
                )
                .OrderByDescending(item => item.Free)
                .ThenByDescending(item => item.Color)
                .ToList();
            ulong? roller;
            lock (_gate)
            {
                if (kakera.Count == 0 || !_rollers.TryGetValue(message.Id, out roller))
                {
                    return;
                }
            }

            var card = MudaeText.ParseRoll(message);
            var ownCard = agent.IsMe(card?.Owner);
            var halfCost = ownCard && card!.HasChaosKey;
            var settings = agent.Settings;
            if (
                roller != agent.Gateway.UserId
                && !(ownCard && Around && (settings.Solo || settings.Snipes))
            )
            {
                return;
            }

            foreach (var (button, color, free) in kakera)
            {
                if (!free && color > KakeraColor.Teal)
                {
                    await GatherPowerAsync(
                        message,
                        button,
                        halfCost,
                        roller == agent.Gateway.UserId
                    );
                }

                Click click;
                lock (_gate)
                {
                    var now = DateTimeOffset.UtcNow;
                    var refillWaits =
                        agent.Kakera.RefillsPower && agent.Status.DailyKakeraStock > 0;
                    if (
                        (!free && !Status.IsWorthClicking(color, halfCost, refillWaits, now))
                        || !Remember(_clickedButtons, button.CustomId)
                    )
                    {
                        continue;
                    }

                    if (!free)
                    {
                        Status = Status.PaidClick(now, halfCost);
                    }

                    _clicks.RemoveAll(recent => now - recent.At > s_payoutWait);
                    click = new Click(
                        color,
                        message.Embed?.AuthorName ?? "a Card",
                        message.Id,
                        halfCost,
                        free,
                        now
                    );
                    _clicks.Add(click);
                }

                agent.ChannelChanged();
                try
                {
                    await agent.Gateway.ClickAsync(message, button, null, CancellationToken.None);
                }
                catch (Exception exception)
                    when (exception is HttpRequestException or UnauthorizedAccessException)
                {
                    TakeBack(click);
                    throw;
                }

                await Task.Delay(s_payoutArrives);
            }
        }
        catch (Exception exception)
        {
            agent.Logger.LogWarning(
                "Failed To Click Kakera: Error={Type}",
                exception.GetType().Name
            );
        }
    }

    private void TakeBack(Click click)
    {
        bool unpaid;
        lock (_gate)
        {
            unpaid = _clicks.Remove(click);
        }

        if (unpaid && !click.Free)
        {
            Update(status => status.FreeClick(DateTimeOffset.UtcNow, click.HalfCost));
        }
    }

    private async Task GatherPowerAsync(
        DiscordMessage message,
        MessageButton button,
        bool halfCost,
        bool ownRoll
    )
    {
        var now = DateTimeOffset.UtcNow;
        DateTimeOffset at;
        lock (_gate)
        {
            if (
                Status.AffordableAt(halfCost) is not { } affordableAt
                || affordableAt <= now
                || !Remember(_poweredButtons, button.CustomId)
            )
            {
                return;
            }

            at = affordableAt;
        }

        if (at < message.SentAt + ClaimWindow)
        {
            await Task.Delay(at - now + s_powerMargin);
        }
        else if (ownRoll)
        {
            await UseDailyKakeraAsync(forClick: true, CancellationToken.None);
        }
    }

    private void OnKakeraGain(int amount, KakeraColor? color, bool free)
    {
        Click? click;
        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            _clicks.RemoveAll(recent => now - recent.At > s_payoutWait);
            click = _clicks.Find(recent => recent.Color == color);
            if (click is not null)
            {
                _clicks.Remove(click);
            }
        }

        if (click is null && !free && color is not null)
        {
            Update(status => status.PaidClick(now));
        }

        if (click is { Free: false } && free)
        {
            Update(status => status.FreeClick(now, click.HalfCost));
        }

        bool spawned;
        lock (_gate)
        {
            spawned = click is not null && _mkCards.Contains(click.MessageId);
        }

        Earn(spawned ? KakeraSource.MkRolls : KakeraSource.Rolls, amount);
        var kind = color is { } known ? $" From {known} Kakera" : "";
        Record(
            ActivityKind.Kakera,
            click is null
                ? $"Gained {Formatter.FormatKakera(amount)}{kind} by Hand"
                : $"Gained {Formatter.FormatKakera(amount)}{kind} on [{click.Card}]",
            click is null ? null : LinkTo(click.MessageId)
        );
    }

    private void Earn(KakeraSource source, int amount, int? balance = null)
    {
        agent.UpdateKakera(ChannelId, book =>
        {
            var gained = book.Gained(source, amount, DateOnly.FromDateTime(DateTime.Now));
            return gained with { Balance = balance ?? gained.Balance };
        });
    }

    private void OnHandDailyKakera(int gain)
    {
        RefillPower();
        agent.TryTakeDailyKakera();
        Earn(KakeraSource.DailyKakera, gain);
        Record(ActivityKind.Daily, $"Used $dk for {Formatter.FormatKakera(gain)} by Hand");
    }

    private void MissRefusedClaims()
    {
        List<(ulong MessageId, RolledCard Card)> refused;
        lock (_gate)
        {
            refused = [.. _pendingClaims.Select(pending => (pending.Key, pending.Value.Card))];
            _pendingClaims.Clear();
        }

        foreach (var (messageId, card) in refused)
        {
            RecordMiss(messageId, card);
        }
    }

    private void SettleOldClaims(DateTimeOffset before)
    {
        List<(ulong MessageId, RolledCard Card)> old;
        lock (_gate)
        {
            old =
            [
                .. _pendingClaims
                    .Where(pending => pending.Value.At < before)
                    .Select(pending => (pending.Key, pending.Value.Card)),
            ];
        }

        foreach (var (messageId, card) in old)
        {
            if (Status.CanClaim == false)
            {
                SettleClaim(messageId, agent.Gateway.UserName!);
                continue;
            }

            lock (_gate)
            {
                _pendingClaims.Remove(messageId);
            }

            RecordMiss(messageId, card, "Mudae Never Confirmed It");
        }
    }

    private void RecordMiss(ulong messageId, RolledCard card, string why = "Claim on Cooldown")
    {
        Record(
            ActivityKind.Claim,
            $"Missed [{card.Name}] ({Formatter.FormatKakera(card.Kakera)}), {why}",
            LinkTo(messageId)
        );
    }

    private void OnMarried(string owner, string name, ulong lineId)
    {
        var character = name.Replace("(Free)", "", StringComparison.OrdinalIgnoreCase).Trim();
        ulong? messageId;
        lock (_gate)
        {
            messageId = _pendingClaims
                .Where(pending =>
                    string.Equals(
                        pending.Value.Card.Name,
                        character,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                .Select(pending => (ulong?)pending.Key)
                .FirstOrDefault();
        }

        if (messageId is { } id)
        {
            SettleClaim(id, owner);
        }
        else if (agent.IsMe(owner))
        {
            OnHandClaim(character, lineId);
        }
    }

    private void OnHandClaim(string character, ulong messageId)
    {
        bool spends;
        lock (_gate)
        {
            spends = Status.CanClaim != false;
            Status = SpentClaim(Status);
        }

        if (spends)
        {
            agent.ChannelChanged();
            Record(ActivityKind.Claim, $"Claimed [{character}] by Hand", LinkTo(messageId));
        }
    }

    private bool Takes(ulong messageId)
    {
        lock (_gate)
        {
            return _openCards.Remove(messageId) && !_claimedMessages.Contains(messageId);
        }
    }

    private void SettleClaim(ulong messageId, string owner)
    {
        PendingClaim? pending;
        string? sentIn;
        lock (_gate)
        {
            _sentIn.Remove(messageId, out var sent);
            sentIn = sent > TimeSpan.Zero ? Formatter.FormatSeconds(sent) : null;
            if (!_pendingClaims.Remove(messageId, out pending))
            {
                return;
            }
        }

        var (card, reason, waiting, _) = pending;
        var character = card.Name;
        if (!agent.IsMe(owner))
        {
            lock (_gate)
            {
                _openCards.Remove(messageId);
            }

            Update(status => status with { CanClaim = true });
            if (reason == ClaimReason.BestRoll && _lastBatch is var (rolled, rollsToCome))
            {
                ClaimBest(rolled, rollsToCome);
            }

            Record(
                ActivityKind.Claim,
                $"Lost [{character}] ({Formatter.FormatKakera(card.Kakera)}) to {owner}{(sentIn is null ? "" : $", Ours in {sentIn}")}",
                LinkTo(messageId)
            );
            return;
        }

        Update(SpentClaim);

        ulong? roller;
        lock (_gate)
        {
            roller = _rollers.GetValueOrDefault(messageId);
        }

        if (roller != agent.Gateway.UserId)
        {
            CountSteal();
        }

        var why = reason switch
        {
            ClaimReason.Wish => "on the Wishlist",
            ClaimReason.Kakera =>
                $"Over the {Formatter.FormatKakera(agent.Settings.ClaimKakera)} Line",
            ClaimReason.Spite => "on a Picked Player's Wishlist",
            _ when waiting > 0 =>
                $"Best Roll, Waiting Pays About {Formatter.FormatKakera(waiting)}",
            _ => "Best Roll",
        };
        var link = LinkTo(messageId);
        var worth = Formatter.FormatKakera(card.Kakera);
        var took = sentIn is null ? "" : $" in {sentIn}";
        _ = agent.NotifyAsync(
            $"Claimed {character} ({worth})",
            $"<p>Claimed <a href=\"{link}\">{System.Net.WebUtility.HtmlEncode(character)}</a> ({worth}){took}, {why}</p>"
        );
        Record(
            ActivityKind.Claim,
            $"Claimed [{character}] ({worth}){took}, {why}",
            link,
            new Claim
            {
                ChannelId = ChannelId,
                CharacterName = character,
                KakeraValue = card.Kakera,
                Reason = reason,
                Link = link,
            }
        );
    }
    #endregion

    #region Steals
    private int StolenToday()
    {
        return agent.Memory is { StoleOn: { } on, Stolen: var stolen } && on == Today ? stolen : 0;
    }

    private void CountSteal()
    {
        lock (_gate)
        {
            _stoleAt = DateTimeOffset.UtcNow;
        }

        var today = Today;
        agent.Remember(memory =>
            memory with
            {
                StoleOn = today,
                Stolen = memory.StoleOn == today ? memory.Stolen + 1 : 1,
            }
        );
    }

    private bool TookSteal(DateTimeOffset now)
    {
        if (agent.Settings.TagReply is null || agent.SendsNothing)
        {
            return false;
        }

        lock (_gate)
        {
            if (_stoleAt is not { } at || now - at > s_tagReplyWindow)
            {
                return false;
            }

            _stoleAt = null;
            return true;
        }
    }

    private async Task ReplyAsync(DiscordMessage message, string? replies)
    {
        try
        {
            if (UserSettings.PickReply(replies) is not { } text)
            {
                return;
            }

            await WaitForQuietAsync(CancellationToken.None);
            if (!agent.SendsNothing)
            {
                await agent.SendCommandAsync(
                    message.ChannelId,
                    text,
                    CancellationToken.None,
                    message.Id
                );
            }
        }
        catch (Exception exception)
        {
            agent.Logger.LogWarning("Failed To Reply: Error={Type}", exception.GetType().Name);
        }
    }
    #endregion

    #region Helpers
    private void Record(ActivityKind kind, string text, string? link = null, Claim? claim = null)
    {
        agent.Record(kind, text, link, claim, Server.GuildId);
    }

    private string LinkTo(ulong messageId)
    {
        return $"https://discord.com/channels/{Server.GuildId}/{ChannelId}/{messageId}";
    }

    private DateTimeOffset? Clocked(DateTimeOffset? reading, bool claim)
    {
        if (reading is not { } at)
        {
            return null;
        }

        if (
            agent.Memory.ClaimResets is not { } resets
            || !resets.TryGetValue(ChannelId, out var clock)
        )
        {
            if (claim)
            {
                SaveClock(at);
            }

            return at;
        }

        var every = claim ? Status.ClaimEvery : ChannelStatus.RollsEvery;
        var expected = clock + (every * Math.Round((at - clock) / every));
        var off = at - expected;
        if (off == TimeSpan.Zero)
        {
            return at;
        }

        if (off == s_rounding)
        {
            return expected;
        }

        if (off == -s_rounding)
        {
            SaveClock(clock - s_rounding, realign: true);
            return at;
        }

        if (claim)
        {
            agent.Logger.LogWarning(
                "Moved The Reset Clock: Server={Server}, By={Off}",
                Server.GuildName,
                off
            );
            SaveClock(at, realign: true);
        }

        return at;
    }

    private void SaveClock(DateTimeOffset clock, bool realign = false)
    {
        agent.Remember(memory =>
            memory with
            {
                ClaimResets = new(memory.ClaimResets ?? []) { [ChannelId] = clock },
            }
        );
        if (!realign)
        {
            return;
        }

        DateTimeOffset? Nearest(DateTimeOffset? shown, TimeSpan every) =>
            shown is { } at
                ? clock
                    + (
                        every
                        * Math.Round((at - clock) / every, MidpointRounding.ToNegativeInfinity)
                    )
                : null;
        Update(status =>
            status with
            {
                ClaimResetAt = Nearest(status.ClaimResetAt, status.ClaimEvery),
                RollsResetAt = Nearest(status.RollsResetAt, ChannelStatus.RollsEvery),
            }
        );
        WakeAtReset(Status.RollsResetAt ?? Status.ClaimResetAt);
    }

    private static ChannelStatus SpentClaim(ChannelStatus status)
    {
        return status with { CanClaim = status.ClaimResetAt is null ? null : false };
    }

    private bool IsPendingClaim(ulong messageId)
    {
        lock (_gate)
        {
            return _pendingClaims.ContainsKey(messageId);
        }
    }

    private Task WaitForQuietAsync(
        CancellationToken cancellationToken,
        DateTimeOffset? speakBy = null
    )
    {
        return WaitForQuietAsync(
            () => Interlocked.Read(ref _lastOtherTicks),
            cancellationToken,
            speakBy
        );
    }

    internal static async Task WaitForQuietAsync(
        Func<long> lastOtherTicks,
        CancellationToken cancellationToken,
        DateTimeOffset? speakBy = null
    )
    {
        var quietTime = Chance.Between(s_shortestQuiet, s_longestQuiet);
        var giveUpAt = DateTimeOffset.UtcNow + s_longestQuietWait;
        if (speakBy < giveUpAt)
        {
            giveUpAt = speakBy.Value;
        }
        while (true)
        {
            var quietAt = new DateTimeOffset(lastOtherTicks(), TimeSpan.Zero) + quietTime;
            var now = DateTimeOffset.UtcNow;
            if (now >= quietAt || now >= giveUpAt)
            {
                break;
            }

            await Task.Delay((quietAt < giveUpAt ? quietAt : giveUpAt) - now, cancellationToken);
        }
    }

    private static bool Remember<T>(HashSet<T> seen, T item)
    {
        Cap(seen);
        return seen.Add(item);
    }

    private static void Cap<T>(ICollection<T> seen)
    {
        if (seen.Count > RememberedIds)
        {
            seen.Clear();
        }
    }

    private void Update(Func<ChannelStatus, ChannelStatus> change)
    {
        bool changed;
        lock (_gate)
        {
            var next = change(Status);
            changed = next != Status;
            Status = next;
        }

        if (changed)
        {
            agent.ChannelChanged();
        }
    }
    #endregion

    private sealed record Roll(DiscordMessage Message, RolledCard Card, DateTimeOffset SeenAt);

    private sealed record PendingClaim(
        RolledCard Card,
        ClaimReason Reason,
        int Waiting,
        DateTimeOffset At
    );

    private sealed record Click(
        KakeraColor Color,
        string Card,
        ulong MessageId,
        bool HalfCost,
        bool Free,
        DateTimeOffset At
    );

    private sealed record Waiter(
        Func<DiscordMessage, ulong?, bool> Matches,
        bool AcceptsEdits,
        TaskCompletionSource<DiscordMessage> Reply
    );
}
