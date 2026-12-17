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

    // Claims Stop Three Seconds Before The Card Closes
    private static readonly TimeSpan s_claimMargin = TimeSpan.FromSeconds(3);

    // A Player's Roll Is Answered Within Seconds Or Never
    private static readonly TimeSpan s_rollReplyAge = TimeSpan.FromSeconds(15);

    // Older Cards Came Replayed After A Reconnect, Long Closed
    private static readonly TimeSpan s_replayedAge = TimeSpan.FromMinutes(2);

    // Others Get 8 To 15 Quiet Seconds Before It Speaks
    private static readonly TimeSpan s_shortestQuiet = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan s_longestQuiet = TimeSpan.FromSeconds(15);

    // Alone Nobody Races, So Wishes Take Their Time
    private static readonly TimeSpan s_soloShortestClaim = TimeSpan.FromSeconds(1.8);
    private static readonly TimeSpan s_soloLongestClaim = TimeSpan.FromSeconds(9);

    // Laying Low, Steals Wait Longer
    private static readonly TimeSpan s_layLowShortestClaim = TimeSpan.FromSeconds(2.5);
    private static readonly TimeSpan s_layLowLongestClaim = TimeSpan.FromSeconds(4.5);
    private static readonly TimeSpan s_longestQuietWait = TimeSpan.FromMinutes(2);

    // Batches Start Two Minutes Before The Reset, Chat Or Not
    private static readonly TimeSpan s_latestRollStart = TimeSpan.FromMinutes(2);

    // How Often The Loop Comes Round
    private static readonly TimeSpan s_longestSleep = TimeSpan.FromMinutes(60);
    private static readonly TimeSpan s_shortestSleep = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan s_resetMargin = TimeSpan.FromSeconds(5);

    // Mudae's Minutes Round Up, One Minute Is Its Whole Error
    private static readonly TimeSpan s_rounding = TimeSpan.FromMinutes(1);

    // Each Failed Round Waits Twice As Long, To Two Hours
    private static readonly TimeSpan s_retryDelay = TimeSpan.FromMinutes(2);
    private const int MostDoublings = 6;

    // Rounds Without An Answer Before The Owner Reads It
    private const int FailuresToTell = 3;

    // Timers And Lists Are Rechecked 20 To 28 Hours On
    private static readonly TimeSpan s_dailyLeast = TimeSpan.FromHours(20);
    private static readonly TimeSpan s_dailySpread = TimeSpan.FromHours(8);

    // A Held Card Is Decided On Before Its Window Closes
    private static readonly TimeSpan s_closingTime = TimeSpan.FromSeconds(10);

    // An Unsettled Claim Gets A $tu
    private static readonly TimeSpan s_claimSettleTime = TimeSpan.FromSeconds(30);

    // A Tag This Soon After A Steal Gets A Reply
    private static readonly TimeSpan s_tagReplyWindow = TimeSpan.FromMinutes(5);

    // A Wish Off A List Rereads It
    private static readonly TimeSpan s_wishlistRetry = TimeSpan.FromMinutes(1);

    // Mudae Takes Any Emoji As A Claim
    private const string ClaimEmoji = "💖";

    // Silent Rolls Before A Batch Stops, Ids Kept Before Forgetting
    private const int MissesBeforeGivingUp = 3;
    private const int RememberedIds = 1000;

    // Rolls Stop At Mudae's Limit Reply Long Before This
    private const int MostHourlyRolls = 40;

    // Mudae's Own Default Until Its Limit Reply Says Otherwise
    private const int UsualHourlyRolls = 10;

    // A Claim's Worth Before Any Server Showed Its Cards
    private const int UsualClaimWorth = 300;

    // Mudae Pays Within Seconds, Later Payouts Were By Hand
    private static readonly TimeSpan s_payoutWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan s_payoutArrives = TimeSpan.FromSeconds(2);

    // Power Short By Seconds Is Waited For, Safely Past
    private static readonly TimeSpan s_powerMargin = TimeSpan.FromSeconds(1);

    // Only Config Goes Private, Play Goes Where Everyone Sees It
    private static readonly HashSet<string> s_privateCommands =
    [
        "$settings",
        "$overview",
        "$k",
        "$kt",
    ];

    // Buttons On A $mk Card, Measured In A Solo Server
    private const double ButtonsPerMk = 1.4;

    // One From $daily Every 20 Hours
    private const double RollsResetsPerDay = 1.2;

    // A Claim Is Spent Before A Third Of The Rolls
    private const double RolledShare = 0.7;

    // Ponytail: Low Claims Hold About Half The Value
    private const double DivorcedShare = 0.5;

    // Mudae Names Every Card, So Groups Stay Short
    private const int MostDivorced = 20;

    // Claimed Cards Among Rolls, Until This Server Showed Its Own
    private const double UsualClaimedShare = 0.02;
    private const int UsualRollsSeen = 200;

    // Sapphire, Ruby IV And Tower Floor 11 Together
    private const int MostMoreRolls = 8;

    // A Purchase Mudae Refused Is Tried Again Tomorrow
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

    // Cards $mk Spawned, So Their Kakera Counts As Its
    private readonly HashSet<ulong> _mkCards = [];
    private readonly HashSet<ulong> _claimedMessages = [];

    // Cards Still Free, Until Their Footer Names An Owner
    private readonly HashSet<ulong> _openCards = [];
    private readonly Dictionary<ulong, PendingClaim> _pendingClaims = [];

    // The Last Best Roll's Batch, Should Someone Be Faster
    private (List<Roll> Rolled, int RollsToCome)? _lastBatch;
    private readonly SemaphoreSlim _wake = new(0);

    // Who Rolled Each Card, For Kakera Added In An Edit
    private readonly Dictionary<ulong, ulong?> _rollers = [];

    // Spited Wishes, And Cards Waiting On A Fresh List
    private readonly Dictionary<ulong, Wishlist> _spiteWishes = [];
    private readonly HashSet<ulong> _staleWishlists = [];
    private readonly List<Roll> _spiteMisses = [];

    // Wished Yet Off A Fresh List: Series Wishes, Never Reread
    private readonly HashSet<(ulong Player, string Name)> _seriesWishes = [];

    // How Long Each Claim Took To Reach Discord
    private readonly Dictionary<ulong, TimeSpan> _sentIn = [];

    // Kakera Clicked Lately, Each Named When Mudae Pays Out
    private readonly List<Click> _clicks = [];

    // One Command And Its Answer At A Time
    private readonly SemaphoreSlim _speaking = new(1, 1);

    // Our Last Steal, Until A Tag Takes It
    private DateTimeOffset? _stoleAt;

    // When To Look Again, And Whether $tu Goes Too
    private DateTimeOffset? _checkSoonAt;
    private bool _forceTimers = true;
    private volatile bool _rulesRead;
    private volatile bool _kakeraRead;

    // An Unreadable $k Is Asked Once More, Then Daily
    private DateTimeOffset _kakeraRetryAt;
    private bool _kakeraFailed;

    // Asked On The Dashboard, Done On The Next Round
    private volatile bool _rollNow;
    private volatile bool _divorceNow;

    // Commands Mudae Refused In Private, Until Check Now
    private readonly HashSet<string> _refusedInPrivate = [];

    // When Another Player Last Wrote Here, As Ticks
    private long _lastOtherTicks;

    public ChannelStatus Status { get; private set; } =
        new() { Server = server, RollSeed = Random.Shared.Next() };

    // The Hours Whose Rest Was Logged And Whose Session Ran
    private long? _restLoggedFor;
    private long? _sessionRanFor;

    // Renamed Live When The Server Is Picked Again
    private ServerChannel Server => Status.Server;

    public ulong ChannelId => Server.ChannelId;

    // This Hour As The Settings Ask
    private RollPlan? Plan => Status.PlanRolls(agent.Settings.RollMode, agent.Settings.Mode);

    // Others Only See Us In Hours We Are Around
    private bool Around => Plan is not { Away: true } && !agent.Asleep;

    // Mudae's Default Of 30 Seconds Until $settings Is Read
    private TimeSpan ClaimWindow =>
        TimeSpan.FromSeconds(Status.Rules?.ClaimSeconds ?? 30) - s_claimMargin;

    #region Loop
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var processing = ProcessIncomingAsync(cancellationToken);
        var failures = 0;

        // Remembered Rules Always Hold, Checked Again After A Week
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

        // One Seed For Good, A Restart Keeps Each Hour's Plan
        var seed = memory.RollSeed ?? Random.Shared.Next();
        if (memory.RollSeed is null)
        {
            agent.Remember(remembered => remembered with { RollSeed = seed });
        }

        Update(status => status with { RollSeed = seed });
        // An Unsettled Purchase Is Looked At Again
        _kakeraRead = agent.Kakera is { ReadAt: not null, NoBuyingUntil: null };

        // A Book From Before Routes Gets One, Nothing Asked
        if (agent.Kakera is { Badges: not null, Route: null })
        {
            PlanUpgrades();
        }

        // The Hourly Count Spares Rolling Into The Limit After Restarts
        if (memory.RollsPerHour?.GetValueOrDefault(ChannelId) is { } perHour and > 0)
        {
            Update(status => status with { RollsPerHour = perHour });
        }

        // The Remembered Clock Gives Both Next Resets, Nothing Asked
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

        // Fresh Remembered Timers Spare The $tu A Start Would Send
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

        // Remembered Wishlists Spare A $wl After Each Restart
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
                // A Silent Mudae Counts As Failing, So Retries Slow Down
                if (await CycleAsync(cancellationToken))
                {
                    failures = 0;
                }
                else
                {
                    RequestCheck(DateTimeOffset.UtcNow + RetryDelay(++failures));
                    if (failures == FailuresToTell)
                    {
                        await RecordAsync(
                            ActivityKind.Problem,
                            $"Got No Answer from Mudae in #{Server.ChannelName}, It Needs the $ Prefix, English and That Channel Allowed"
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
                // Timeouts Too, Logged Once Per Failure Streak
                if (failures++ == 0)
                {
                    await RecordAsync(
                        ActivityKind.Problem,
                        $"Failed a Round with {exception.GetType().Name}, Retrying"
                    );
                }

                RequestCheck(DateTimeOffset.UtcNow + RetryDelay(failures));
                Update(status => status with { IsChecking = false });
            }

            // A Silent Mudae Is Left Alone Until The Retry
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
        // A Press Counts Once, Never Kept For A Later Round
        var rollNow = _rollNow;
        _rollNow = false;
        var divorceNow = _divorceNow;
        _divorceNow = false;

        // Restricted Or Asleep Sends Nothing, Timers Keep Ticking
        if (agent.SendsNothing)
        {
            var at = DateTimeOffset.UtcNow;
            Update(status => status.AdvancedTo(at, agent.Status.PremiumTier ?? 0));
            agent.UpdateAccount(status => status.AdvancedTo(at));
            return true;
        }

        // Spited Wishlists Come First, A Waiting Card May Need One
        await ReadSpiteWishesAsync(cancellationToken);

        // $tu At Once Only When Asked Or A Reset Unknown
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
        if (urgent && !await CheckAllAsync(cancellationToken))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        Update(status => status.AdvancedTo(now, agent.Status.PremiumTier ?? 0));
        agent.UpdateAccount(status => status.AdvancedTo(now));
        if (divorceNow)
        {
            await DivorceLowAsync(now: true, cancellationToken);
        }

        // Like A Player Online: Chores And Rolls Once An Hour
        var settings = agent.Settings;
        var plan = Plan;
        var canRoll =
            (Status.CanClaim == true && Status.RollsLeft != 0)
            || (settings.KakeraAndDailies && Status.MkRolls > 0);
        if (
            plan is { Rests: true } resting
            && canRoll
            && !rollNow
            && _restLoggedFor != resting.Hour
        )
        {
            _restLoggedFor = resting.Hour;
            await RecordAsync(ActivityKind.Roll, "Rested This Hour, Laying Low");
        }

        // Unknown Hours Go At Once, Resting And Night Ones Never
        var session =
            rollNow
            || plan is not { } due
            || (!due.Rests && now >= due.At && _sessionRanFor != due.Hour);
        if (!session)
        {
            return true;
        }

        // The Day's Drift Check Rides Along, At A Random Hour
        if (
            !urgent
            && Status.CheckedAt is { } checkedAt
            && now >= DailyCheckAt(checkedAt)
            && !await CheckAllAsync(cancellationToken)
        )
        {
            return false;
        }

        // Counted Once Mudae Answers, So A Retry Still Rolls
        _sessionRanFor = plan?.Hour;

        if (settings.KakeraAndDailies)
        {
            await UseDailyKakeraAsync(forClick: false, cancellationToken);
        }

        // A Rolls Reset Every 20 Hours, Mudae Only Reacts
        if (
            settings.KakeraAndDailies
            && agent.TryTakeDaily()
            && await SendAsync("$daily", cancellationToken)
        )
        {
            await RecordAsync(ActivityKind.Daily, "Used $daily, a Rolls Reset Went in Stock");
        }

        if (
            !_kakeraRead
            || agent.Kakera.ReadAt is not { } kakeraReadAt
            || MudaeMemory.IsStale(kakeraReadAt)
        )
        {
            await ReadKakeraAsync(cancellationToken);
        }

        // Newer Cards And Settings Count, A Purchase On Hold Stays
        if (agent.Kakera is { Badges: not null } book && !(book.NoBuyingUntil > now))
        {
            PlanUpgrades();
        }

        await DivorceLowAsync(now: false, cancellationToken);
        await BuyUpgradeAsync(cancellationToken);

        if (!canRoll)
        {
            return true;
        }

        await RollAsync(rollNow, cancellationToken);
        return true;
    }

    private async Task<bool> CheckAllAsync(CancellationToken cancellationToken)
    {
        // $tu First, So A Silent Mudae Hears Nothing Else
        if (await AskTimersAsync(cancellationToken) is not { } timers)
        {
            return false;
        }

        // Rules And Premium Due Are Asked Only Beside It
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

        // Read Last, The Rules Say On Which Minute Resets Land
        ApplyTimers(timers);
        return true;
    }

    private static DateTimeOffset DailyCheckAt(DateTimeOffset since)
    {
        return Chance.DueAfter(since, s_dailyLeast, s_dailySpread);
    }

    private static TimeSpan RetryDelay(int failures)
    {
        // Never On The Exact Minute, Like Someone Trying Again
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
        // Every Timer Wakes The Loop, So The Card Stays True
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
        // Check Now Reads Everything Again, The Private Channel Included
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
        RequestCheck(DateTimeOffset.UtcNow, forceTimers: false);
    }

    public void Rename(ServerChannel server)
    {
        Update(status => status with { Server = server });
    }

    public void RequestCheck(DateTimeOffset at, bool forceTimers = true)
    {
        // A Wake Is Kept Until The Loop Waits, Never Lost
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
        // Only Our Own $tu By Name, Others Ask There Too
        var reply = await CommandAsync(
            "$tu",
            (message, _) =>
                MudaeText.IsTimers(message.Content)
                && agent.IsMe(MudaeText.ParseTimers(message.Content).Owner),
            cancellationToken
        );
        if (reply is null)
        {
            agent.Logger.LogWarning("{Server}: Got No Reply To $tu", Server.GuildName);
            Update(status => status with { IsChecking = false });
        }

        return reply;
    }

    private void ReadTimers(DiscordMessage message)
    {
        // A $tu Typed By Hand Is Read Too, Nothing Sent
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

        // Another Player's $tu Still Tells The Server Wide Resets
        LearnClock(message, timers.ClaimResetMinutes, timers.RollsResetMinutes);
    }

    private void LearnClock(DiscordMessage message, int? claimMinutes, int? rollsMinutes)
    {
        // Fills Only Unknown Resets, A Known Clock Already Agrees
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
        // A Reset Learned Mid Wait Wakes The Loop On Time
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
                RollsLeft = timers.RollsLeft ?? status.RollsLeft,
                MkRolls = timers.MkRolls ?? 0,
                RollsResetAt = rollsResetAt ?? status.RollsResetAt,
                PowerCost = timers.PowerCost ?? status.PowerCost,
                OwnPowerCost = timers.OwnPowerCost ?? status.OwnPowerCost,
            };

            // Power From Its Line, Else From How Long Clicks Wait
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

        // More Left Than Known Means More An Hour Now
        if (timers.RollsLeft is { } left && left > Status.RollsPerHour)
        {
            RememberRollsPerHour(left);
        }
    }

    private DateTimeOffset? ResetAt(DiscordMessage reply, int? minutes)
    {
        // Minutes Round Up, The Reset Lands On The Server's Minute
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

        // $k Tells The Badges And Prices, $kt The Tower's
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

        // A Tower Never Seen May Be Locked, Badges Go On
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

        // Upgrades Bought Since Give More Rolls An Hour
        var more = agent.Kakera.MoreRolls - before.MoreRolls;
        if (before.Badges is not null && more > 0 && Status.RollsPerHour is { } perHour)
        {
            RememberRollsPerHour(perHour + more);
        }

        // Tried But Not Yet Seen, Mudae's Own Pages Tell
        if (before is { NoBuyingUntil: not null, Next: { } tried } && agent.Kakera.Has(tried))
        {
            agent.UpdateKakera(ChannelId, book => book with { NoBuyingUntil = null });
            await RecordAsync(ActivityKind.Upgrade, $"Bought {TextOf(tried)}");
        }

        PlanUpgrades();
        return true;
    }

    private void PlanUpgrades()
    {
        // What This Server, This Player And This Mode Bring In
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
        // Daily Or On Divorce Now, The First Only Pressed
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

        // Marked First, So A Failure Waits A Day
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
            await RecordAsync(ActivityKind.Problem, "Could Not Read the Harem to Divorce From");
            return;
        }

        // Notes And Keys Keep A Card, Mudae Names Them Itself
        var low = harem
            .Where(card => card.Kakera < settings.DivorceKakera && !card.Name.Contains('$'))
            .Chunk(MostDivorced);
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

                // A Yes Only To These Cards, Anything Else No
                if (reply is null || !MudaeText.AsksToDivorce(reply, names))
                {
                    agent.Logger.LogWarning(
                        "Declined A Divorce Question: {Text}",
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

        var listed = names.Count > 3 ? $"{names.Count} Cards" : string.Join(", ", names);
        if (done is null)
        {
            await RecordAsync(ActivityKind.Problem, $"Got No Confirmation for Divorcing {listed}");
            return false;
        }

        // Premium's Few Percent More Come With The Next $tu
        var worth = cards.Sum(card => card.Kakera);
        Earn(KakeraSource.Divorces, worth);
        await RecordAsync(
            ActivityKind.Kakera,
            $"Divorced {listed} for {Formatter.FormatKakera(worth)}"
        );
        return true;
    }

    private async Task BuyUpgradeAsync(CancellationToken cancellationToken)
    {
        // One A Session, Only With Its Whole Price In Hand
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

        // Never Tried Twice A Day, Whatever Mudae Answers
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

                // Never A Yes To More Than Planned
                return question is not null
                    && !(MudaeText.AskedPrice(question) > price)
                    && await SendAsync("y", cancellationToken, quiet: false);
            },
            cancellationToken
        );

        // Unheard, The Next Session Looks Again
        if (!await ReadKakeraAsync(cancellationToken))
        {
            _kakeraRead = false;
            return;
        }

        if (agent.Kakera.NoBuyingUntil is not null)
        {
            await RecordAsync(
                ActivityKind.Problem,
                $"Failed to Buy {TextOf(upgrade)}, Trying Again Tomorrow"
            );
            return;
        }

        // A Click May Cost Less Power Now
        if (await AskTimersAsync(cancellationToken) is { } timers)
        {
            ApplyTimers(timers);
        }
    }

    private async Task UseDailyKakeraAsync(bool forClick, CancellationToken cancellationToken)
    {
        // Kept For A Click Short Of Power, Unless Full
        if ((!forClick && !agent.Status.DailyKakeraFull) || !agent.TryTakeDailyKakera())
        {
            return;
        }

        // Its Reply Names Nobody, Only One Answering Ours Counts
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

        // Refused Or Unheard, The Next $tu Tells What Is Left
        if (MudaeText.DailyKakeraGain(reply?.Content) is not { } gain)
        {
            RequestCheck(DateTimeOffset.UtcNow + s_retryDelay);
            return;
        }

        var now = DateTimeOffset.UtcNow;
        Update(status => status.Refilled(now));
        Earn(KakeraSource.DailyKakera, gain, MudaeText.DailyKakeraTotal(reply!.Content));
        await RecordAsync(
            ActivityKind.Daily,
            $"Used $dk for {Formatter.FormatKakera(gain)}, {(forClick ? "Kakera Power Was Short" : "the Stock Was Full")}"
        );
    }

    private async Task ReadSpiteWishesAsync(CancellationToken cancellationToken)
    {
        // Read By Id In Private, Nobody Tagged Or Watching
        var settings = agent.Settings;
        if (!settings.Snipes || Server.PrivateChannelId is not { } privateId)
        {
            return;
        }

        List<ulong> read = [];
        foreach (var playerId in settings.Players ?? [])
        {
            if (WasRefused("$wl"))
            {
                break;
            }

            bool due;
            lock (_gate)
            {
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

                // A Silent Mudae Keeps The Old List Until Next Due
                wishlist = _spiteWishes[playerId] = new(
                    names ?? _spiteWishes.GetValueOrDefault(playerId)?.Names ?? [],
                    DateTimeOffset.UtcNow
                );
            }

            if (names is null)
            {
                agent.Logger.LogWarning("{Server}: Got No Wishlist To Spite", Server.GuildName);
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

        // Waiting Cards Are Claimed If Still Open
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

            // Still Off The Fresh List, So Next Rolls Ask Nothing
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

        // Never Read Publicly, So A Refusal Waits For Check Now
        if (MudaeText.IsRestricted(page.Content))
        {
            await NoteRefusedAsync("$wl");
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

        // Long Lists Run Over Pages, Turned By Mudae's Arrow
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

            // A Page That Never Came Keeps The Old List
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
        // Every Roll While The Claim Is Open, $mk Every Hour
        List<Roll> rolled = [];
        await RollBatchAsync(rolled, startsBatch: true, StockedRolls, cancellationToken);
        ClaimBest(rolled, LaterRolls + StockedRolls);

        // The Final Hour Found Nothing, So A Stocked Reset Goes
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

            // Mudae Refills $mk Along With The Rolls
            Update(status =>
                status with
                {
                    RollsLeft = status.RollsPerHour,
                    MkRolls = Math.Max(status.MkRolls, agent.Status.PremiumTier ?? 0),
                }
            );
            await RollBatchAsync(rolled, startsBatch: false, stockedRolls: 0, cancellationToken);
            var more = rolled.Count - before;
            await RecordAsync(
                ActivityKind.Daily,
                more > 0
                    ? $"Used $rolls for {more} More Rolls"
                    : "Used $rolls, but Got No New Rolls"
            );
            ClaimBest(rolled, LaterRolls);
        }

        if (rolled.Count == 0)
        {
            return;
        }

        // Hourly Rolls Show How Often This Server's Claimed Cards Come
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

        // Only Free Cards Count, $mk Spawns On Claimed Ones
        var claimable = rolled.Where(roll => !roll.Card.IsClaimed).ToList();
        RememberValues(claimable);
        var how = rollNow ? " on Roll Now" : "";
        if (claimable.Count == 0)
        {
            var (message, card, _) = rolled[^1];
            await RecordAsync(
                ActivityKind.Roll,
                $"Used $mk on [{card.Name}]{how}",
                LinkTo(message.Id)
            );
            return;
        }

        var count = rolled.Count == 1 ? "1 Card" : $"{rolled.Count} Cards";
        var (topMessage, top, _) = claimable.MaxBy(roll => roll.Card.Kakera)!;
        var kept = Status.CanClaim != true ? "" : ", Claim Kept";
        await RecordAsync(
            ActivityKind.Roll,
            $"Rolled {count}{how}, Best [{top.Name}] ({Formatter.FormatKakera(top.Kakera)}){kept}",
            LinkTo(topMessage.Id)
        );
    }

    private int? HoursToCome => Status.HoursToCome(agent.Settings.RollMode, agent.Settings.Mode);

    private int LaterRolls => (HoursToCome ?? 0) * (Status.RollsPerHour ?? UsualHourlyRolls);

    // A New Server Borrows Another's Values At First
    private List<int>? CardValues =>
        agent.Memory.CardValues is not { } known ? null
        : known.GetValueOrDefault(ChannelId) is { Count: >= Odds.FewestValues } own ? own
        : known.Values.MaxBy(values => values.Count);

    // One Stocked Reset Counts As Rolls To Come
    private int StockedRolls =>
        agent.Settings.KakeraAndDailies && agent.Status.RollsResetStock > 0
            ? Status.RollsPerHour ?? UsualHourlyRolls
            : 0;

    private void ClaimBest(List<Roll> rolled, int rollsToCome, bool closing = false)
    {
        // Taken Cards Are Out, Someone May Have Been Faster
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

        // Alone A Card Is Held To Its End, Others Snipe
        if (
            best is null
            || Status.CanClaim != true
            || (closing && agent.Settings.Solo && now - best.SeenAt < ClaimWindow - s_closingTime)
        )
        {
            return;
        }

        // The Best Open Card Goes Once Waiting Pays Less
        var waiting = Odds.BestOf(CardValues, rollsToCome) ?? UsualClaimWorth;
        if (best.Card.Kakera >= waiting)
        {
            _lastBatch = ([.. rolled], rollsToCome);
            _ = TryClaimAsync(best.Message, best.Card, ClaimReason.BestRoll, (int)waiting);
        }
    }

    private void RememberValues(List<Roll> claimable)
    {
        // What This Server's Cards Are Worth, The Newest Kept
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
        // The Picked Commands Take Turns, Premium $mk Rolls Come Last
        var rolls = agent.Settings.Rolls;

        // Only The First Roll Waits For Quiet
        var quiet = startsBatch;
        var speakBy = Status.RollsResetAt - s_latestRollStart;
        var known = Status.RollsLeft;
        var hourly = known ?? MostHourlyRolls;

        // $mk Only Spawns Kakera, Worthless Without Clicking It
        var mkRolls = agent.Settings.KakeraAndDailies ? Status.MkRolls : 0;
        var hourlyUsed = 0;
        var mkUsed = 0;
        var misses = 0;
        Update(status => status with { IsRolling = true });
        try
        {
            // A Spent Claim Ends The Hourly Rolls, Never $mk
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

                // Premium Ran Out, $overview Confirms Beside The Next $tu
                if (MudaeText.IsPremiumCommand(reply.Content))
                {
                    mkRolls = 0;
                    agent.UpdateAccount(status => status with { PremiumTier = 0 });
                    agent.Remember(memory => memory with { PremiumTier = 0, PremiumReadAt = null });
                    await RecordAsync(
                        ActivityKind.Problem,
                        "Mudae Says $mk Needs Premium, Stopped Using It"
                    );
                    break;
                }

                // The Limit Reply Says How Many Rolls And When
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

                rolled.Add(new Roll(reply, MudaeText.ParseRoll(reply)!, DateTimeOffset.UtcNow));

                // A Held Card About To Close Is Decided On Now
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
            // Rolls Unused By A Spent Claim Wait For The Next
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

    private async Task<TReply> AloneAsync<TReply>(
        Func<Task<TReply>> speak,
        CancellationToken cancellationToken
    )
    {
        // $dk Comes Mid Batch, Its Question Is Never Talked Over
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
        // A Refusal Counts Only Where Our Command Went Private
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

        // Refused In Private, Sent Again Where Mudae Plays
        await NoteRefusedAsync(command);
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
        // Config Goes Private, The Rest Like Any Player After Quiet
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

    private bool WasRefused(string command)
    {
        lock (_gate)
        {
            return _refusedInPrivate.Contains(command);
        }
    }

    private async Task NoteRefusedAsync(string command)
    {
        // Said Once Per Command, Check Now Tries Private Again
        bool first;
        lock (_gate)
        {
            first = _refusedInPrivate.Add(command);
        }

        if (first)
        {
            await RecordAsync(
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
        // Ready Before Mudae Can Answer, Unsent Waits Not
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
        // Runs On The Receive Loop, Claims Reserved At Once
        var now = DateTimeOffset.UtcNow;
        if (message.ChannelId != ChannelId)
        {
            // The Private Channel Only Answers Commands, A Hand $tu Too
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

                // A Tag Soon After A Steal Gets One Reply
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

        // Slash Commands Name Their Player, Prefix Ones Queue By Kind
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
                if (!card.IsClaimed)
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
            _ = OnHandClaimAsync(taken.Name, message.Id);
        }

        // Kakera First, So Its $dk Comes Before The Next Roll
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

        // Our $dk Nothing Waited For Was Typed By Hand
        if (
            !answered
            && roller == agent.Gateway.UserId
            && MudaeText.DailyKakeraGain(message.Content) is { } handGain
        )
        {
            _ = OnHandDailyKakeraAsync(handGain);
        }

        // Wanted Cards Are Reserved On Landing, Replayed Ones Never
        if (
            live
            && card is { IsClaimed: false }
            && ReasonToClaim(message, card, roller, settings) is { } reason
        )
        {
            // Laying Low Takes From Others Twice A Day, While Around
            var stolen = StolenToday();
            var why =
                settings.Solo || roller == agent.Gateway.UserId ? null
                : agent.Asleep ? "Asleep"
                : !Around ? "Away This Hour"
                : stolen >= UserSettings.LayLowSteals ? $"{stolen} Taken Today"
                : null;
            _ = why is null
                ? TryClaimAsync(message, card, reason)
                : RecordAsync(
                    ActivityKind.Claim,
                    $"Let [{card.Name}] ({Formatter.FormatKakera(card.Kakera)}) Go, {why}",
                    LinkTo(message.Id)
                );
        }

        _incoming.Writer.TryWrite(message);
    }

    private bool Answer(DiscordMessage message, ulong? roller)
    {
        // True When A Waiting Command Took The Reply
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
        // Only Our Own And The Picked Players' Rolls, Nobody Else's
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

        // Own Cards Wait For The Best Of The Batch
        if (roller != agent.Gateway.UserId && card.Kakera >= settings.ClaimKakera)
        {
            return ClaimReason.Kakera;
        }

        // Unmatched Picked Wishers Get Their List Reread, Series Never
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
        // Only Players Still Picked, Their Character Wishes And Starwishes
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
        // Own Rolls Always, Others' Only When Asked To, Unknown Never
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
        // Mudae Answers Commands In The Order They Were Sent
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
                await HandleAsync(message);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // One Bad Message Never Stops The Rest
                agent.Logger.LogWarning(
                    "Failed To Act On A Mudae Message With {Type}",
                    exception.GetType().Name
                );
            }
        }
    }

    private async Task HandleAsync(DiscordMessage message)
    {
        // Raw Replies For Tuning The Parser, Built Only When Shown
        if (agent.Logger.IsEnabled(LogLevel.Debug))
        {
            agent.Logger.LogDebug(
                "Read {Server} {Kind}: {Content} | {Author} | {Description} | {Footer} | {Buttons}",
                Server.GuildName,
                message.IsEdit ? "Edit" : "Message",
                message.Content,
                message.Embed?.AuthorName,
                message.Embed?.Description,
                message.Embed?.FooterText,
                string.Join(", ", message.Buttons.Select(button => button.EmojiName))
            );
        }

        // The Card's Footer Names Its Owner, Whatever The Claim Line
        if (message.IsEdit)
        {
            if (IsPendingClaim(message.Id) && MudaeText.ParseRoll(message) is { Owner: { } owner })
            {
                await SettleClaimAsync(message.Id, owner);
            }

            return;
        }

        if (MudaeText.Married(message.Content) is { } married)
        {
            await OnMarriedAsync(married.Owner, married.Name, message.Id);
            return;
        }

        if (MudaeText.KakeraGain(message.Content) is { } gain && agent.IsMe(gain.Owner))
        {
            await OnKakeraGainAsync(gain.Amount, gain.Color, gain.Free);
            return;
        }

        // Refusals Correct What The Last $tu Said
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
                await MissRefusedClaimsAsync();
            }

            if (MudaeText.KakeraRefusedMinutes(message.Content) is { } kakeraMinutes)
            {
                Update(status => status.WaitingForPower(kakeraMinutes, now));
            }
        }
        else if (MudaeText.ClaimRefusedMinutes(message.Content) is { } othersMinutes)
        {
            // Another Player's Refusal Names The Same Next Interval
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
            // The Claim Is Taken Before Anything Else Can Spend It
            bool spent;
            lock (_gate)
            {
                if (!Remember(_claimedMessages, message.Id))
                {
                    return;
                }

                // A Reset Passed Seconds Ago Counts, The Loop Wakes After
                Status = Status.AdvancedTo(DateTimeOffset.UtcNow, agent.Status.PremiumTier ?? 0);

                // Unknown Before The First $tu Still Tries, Mudae Refuses
                spent = Status.CanClaim != false;
                if (spent)
                {
                    Status = Status with { CanClaim = false };
                    _pendingClaims[message.Id] = new(card, reason, waiting);
                }
            }

            if (!spent)
            {
                await RecordMissAsync(message.Id, card);
                return;
            }

            // Solo Takes Its Time, Laying Low Steals Wait Longer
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
            if (MudaeText.ClaimButtonOf(message) is { } button)
            {
                await agent.Gateway.ClickAsync(message, button, after, CancellationToken.None);
            }
            else
            {
                await agent.Gateway.ReactAsync(message, ClaimEmoji, after, CancellationToken.None);
            }

            // From The Card's Own Time To Discord's Answer
            var sentIn = DateTimeOffset.UtcNow - message.SentAt;
            lock (_gate)
            {
                Cap(_sentIn);
                _sentIn[message.Id] = sentIn;
            }

            agent.Logger.LogInformation(
                "{Server}: Sent The Claim For {Name} In {Milliseconds} ms",
                Server.GuildName,
                card.Name,
                (int)sentIn.TotalMilliseconds
            );

            // Unsettled Gets A $tu, Without Messages The Next Tries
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
                "Failed To Claim {Name} With {Type}",
                card.Name,
                exception.GetType().Name
            );

            // Never Sent, So The Claim Is Still Open
            bool unsent;
            lock (_gate)
            {
                unsent = _pendingClaims.Remove(message.Id);
            }

            if (unsent)
            {
                Update(status => status with { CanClaim = true });
                RequestCheck(DateTimeOffset.UtcNow);
            }
        }
    }

    private async Task ClickKakeraAsync(DiscordMessage message)
    {
        try
        {
            // Free First, Then What Pays Most While Power Lasts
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

            // Own Rolls, And Own Cards Others Roll While Around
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

                lock (_gate)
                {
                    // A Waiting $dk Refills, So Power Is Spent Freely
                    var now = DateTimeOffset.UtcNow;
                    var refillWaits = agent.Status.DailyKakeraStock > 0;
                    if (
                        (!free && !Status.IsWorthClicking(color, halfCost, refillWaits, now))
                        || !Remember(_clickedButtons, button.CustomId)
                    )
                    {
                        continue;
                    }

                    // Power Is Taken Now, So Two Kakera Never Share It
                    if (!free)
                    {
                        Status = Status.PaidClick(now, halfCost);
                    }

                    _clicks.RemoveAll(click => now - click.At > s_payoutWait);
                    _clicks.Add(
                        new Click(
                            color,
                            message.Embed?.AuthorName ?? "a Card",
                            message.Id,
                            halfCost,
                            free,
                            now
                        )
                    );
                }

                agent.ChannelChanged();
                await agent.Gateway.ClickAsync(message, button, null, CancellationToken.None);

                // One Turning Out Free Pays Back Before The Next
                await Task.Delay(s_payoutArrives);
            }
        }
        catch (Exception exception)
        {
            agent.Logger.LogWarning("Failed To Click Kakera With {Type}", exception.GetType().Name);
        }
    }

    private async Task GatherPowerAsync(
        DiscordMessage message,
        MessageButton button,
        bool halfCost,
        bool ownRoll
    )
    {
        // Once Per Button, An Edit Never Spends Another $dk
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

        // Seconds Short Waits While The Card Is Open, Else $dk
        if (at < message.SentAt + ClaimWindow)
        {
            await Task.Delay(at - now + s_powerMargin);
        }
        else if (ownRoll)
        {
            await UseDailyKakeraAsync(forClick: true, CancellationToken.None);
        }
    }

    private async Task OnKakeraGainAsync(int amount, KakeraColor? color, bool free)
    {
        // Our Click By Colour, Else A Hand Click Paid Here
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

        // Ponytail: Every Paid Hand Click Costs The Full Rate
        if (click is null && !free && color is not null)
        {
            Update(status => status.PaidClick(now));
        }

        // One Not Shown As Free Gets Its Power Back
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
        var kind = color is { } known ? $" from {known} Kakera" : "";
        await RecordAsync(
            ActivityKind.Kakera,
            click is null
                ? $"Gained {Formatter.FormatKakera(amount)}{kind} by Hand"
                : $"Gained {Formatter.FormatKakera(amount)}{kind} on [{click.Card}]",
            click is null ? null : LinkTo(click.MessageId)
        );
    }

    private void Earn(KakeraSource source, int amount, int? balance = null)
    {
        // Mudae's Own Total Wins Over Our Count
        agent.UpdateKakera(ChannelId, book =>
        {
            var gained = book.Gained(source, amount, DateOnly.FromDateTime(DateTime.Now));
            return gained with { Balance = balance ?? gained.Balance };
        });
    }

    private async Task OnHandDailyKakeraAsync(int gain)
    {
        // By Hand, It Still Refills Power And Spends Stock
        var now = DateTimeOffset.UtcNow;
        Update(status => status.Refilled(now));
        agent.TryTakeDailyKakera();
        Earn(KakeraSource.DailyKakera, gain);
        await RecordAsync(
            ActivityKind.Daily,
            $"Used $dk for {Formatter.FormatKakera(gain)} by Hand"
        );
    }

    private async Task MissRefusedClaimsAsync()
    {
        // Mudae Refused Our Claim, So It Settles As Missed
        List<(ulong MessageId, RolledCard Card)> refused;
        lock (_gate)
        {
            refused = [.. _pendingClaims.Select(pending => (pending.Key, pending.Value.Card))];
            _pendingClaims.Clear();
        }

        foreach (var (messageId, card) in refused)
        {
            await RecordMissAsync(messageId, card);
        }
    }

    private Task RecordMissAsync(ulong messageId, RolledCard card)
    {
        return RecordAsync(
            ActivityKind.Claim,
            $"Missed [{card.Name}] ({Formatter.FormatKakera(card.Kakera)}), Claim on Cooldown",
            LinkTo(messageId)
        );
    }

    private async Task OnMarriedAsync(string owner, string name, ulong lineId)
    {
        // A Free Wish Claim Carries A Marker Before The Name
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
            await SettleClaimAsync(id, owner);
        }
        else if (agent.IsMe(owner))
        {
            await OnHandClaimAsync(character, lineId);
        }
    }

    private async Task OnHandClaimAsync(string character, ulong messageId)
    {
        // The Claim Line And The Footer Both Tell, Counted Once
        bool spends;
        lock (_gate)
        {
            spends = Status.CanClaim != false;
            Status = SpentClaim(Status);
        }

        if (spends)
        {
            agent.ChannelChanged();
            await RecordAsync(
                ActivityKind.Claim,
                $"Claimed [{character}] by Hand",
                LinkTo(messageId)
            );
        }
    }

    private bool Takes(ulong messageId)
    {
        // True Once Per Card, And Never For Our Own Claims
        lock (_gate)
        {
            return _openCards.Remove(messageId) && !_claimedMessages.Contains(messageId);
        }
    }

    private async Task SettleClaimAsync(ulong messageId, string owner)
    {
        // Settled Once, By The Card's Footer Or The Claim Message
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

        var (card, reason, waiting) = pending;
        var character = card.Name;
        if (!agent.IsMe(owner))
        {
            // Someone Was Faster, So Our Claim Is Still Open
            lock (_gate)
            {
                _openCards.Remove(messageId);
            }

            Update(status => status with { CanClaim = true });
            await RecordAsync(
                ActivityKind.Claim,
                $"Lost [{character}] ({Formatter.FormatKakera(card.Kakera)}) to {owner}{(sentIn is null ? "" : $", Ours in {sentIn}")}",
                LinkTo(messageId)
            );

            // That Batch's Next Best May Still Be Open
            if (reason == ClaimReason.BestRoll && _lastBatch is var (rolled, rollsToCome))
            {
                ClaimBest(rolled, rollsToCome);
            }

            return;
        }

        Update(SpentClaim);

        // A Card Someone Else Rolled Counts As Taken From Them
        ulong? roller;
        lock (_gate)
        {
            roller = _rollers.GetValueOrDefault(messageId);
        }

        if (roller != agent.Gateway.UserId)
        {
            NoteSteal();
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
        await agent.NotifyAsync(
            $"Claimed {character} ({worth})",
            $"<p>Claimed <a href=\"{link}\">{System.Net.WebUtility.HtmlEncode(character)}</a> ({worth}){took}, {why}.</p>"
        );
        await RecordAsync(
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
        // Kept In Memory, So A Restart Keeps The Day's Count
        var today = Today;
        agent.Remember(memory =>
            memory with
            {
                StoleOn = today,
                Stolen = memory.StoleOn == today ? memory.Stolen + 1 : 1,
            }
        );
    }

    // The Day Turns At Midnight Local Time
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private void NoteSteal()
    {
        lock (_gate)
        {
            _stoleAt = DateTimeOffset.UtcNow;
        }
    }

    private bool TookSteal(DateTimeOffset now)
    {
        // One Reply Per Steal, Only While Messages Go Out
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
            // A Message Like Any Other, After Quiet Seconds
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
            agent.Logger.LogWarning("Failed To Reply With {Type}", exception.GetType().Name);
        }
    }
    #endregion

    #region Helpers
    private Task RecordAsync(
        ActivityKind kind,
        string text,
        string? link = null,
        Claim? claim = null
    )
    {
        // Its Own Server, Even When Another Was Picked Meanwhile
        return agent.RecordAsync(kind, text, link, claim, Server.GuildId);
    }

    private string LinkTo(ulong messageId)
    {
        // Opens The Message In Discord, Its Bracketed Name Links Here
        return $"https://discord.com/channels/{Server.GuildId}/{ChannelId}/{messageId}";
    }

    private DateTimeOffset? Clocked(DateTimeOffset? reading, bool claim)
    {
        // Every Reading Checked Against The One Remembered Clock
        if (reading is not { } at)
        {
            return null;
        }

        // Only A Claim Reading Knows The Hours, So Starts One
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

        // Mudae Rounds Up, So Readings Err Late, Never Early
        if (off == s_rounding)
        {
            return expected;
        }

        if (off == -s_rounding)
        {
            SaveClock(clock - s_rounding, realign: true);
            return at;
        }

        // Anything Further Means The Server Moved Its Clock
        if (claim)
        {
            agent.Logger.LogWarning(
                "{Server}: The Reset Clock Moved By {Off}",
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

        // Shown Resets Follow The Corrected Clock, Ties Take The Earlier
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
        // Unknown Reset Lets The Next Try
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
        // Ponytail: Two Minutes At Most, Sooner When Time Runs Out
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
        // Ponytail: Forgets All Past A Thousand, Old Ids Never Return
        if (seen.Count > RememberedIds)
        {
            seen.Clear();
        }
    }

    private void Update(Func<ChannelStatus, ChannelStatus> change)
    {
        // A Change That Changes Nothing Redraws Nothing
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

    // Waiting Is What The Rolls To Come Would Have Paid
    private sealed record PendingClaim(RolledCard Card, ClaimReason Reason, int Waiting);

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
