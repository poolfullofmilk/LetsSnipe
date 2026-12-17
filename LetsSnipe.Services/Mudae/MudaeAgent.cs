using System.Collections.Concurrent;
using System.Net;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Helpers;
using LetsSnipe.Data.Models;
using LetsSnipe.Data.ViewModels.Discord;
using LetsSnipe.Data.ViewModels.Mudae;
using LetsSnipe.Services.Discord;
using LetsSnipe.Services.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LetsSnipe.Services.Mudae;

public sealed class MudaeAgent(DiscordGateway gateway, History history, ILogger<MudaeAgent> logger)
    : BackgroundService
{
    // Mudae Drops Close Commands, Typing Never Keeps Perfect Time
    private static readonly TimeSpan s_shortestGap = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan s_longestGap = TimeSpan.FromSeconds(2.6);

    // Azure Starts The New Container Before It Stops The Old
    private static readonly TimeSpan s_azureHandover = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_dailyCooldown = TimeSpan.FromHours(20);

    // Discord's Lists Rarely Change, So Asked Again After This
    private static readonly TimeSpan s_listLifetime = TimeSpan.FromHours(1);

    // Start And Stop Sign In Twice A Minute At Most
    private static readonly TimeSpan s_sessionGap = TimeSpan.FromSeconds(30);

    // Check Now Rests A Minute After Any $tu
    private static readonly TimeSpan s_checkGap = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Lock _memoryGate = new();

    // Memory Writes Wait This Long, So A Burst Writes Once
    private static readonly TimeSpan s_saveDelay = TimeSpan.FromSeconds(2);
    private int _saveQueued;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0);
    private readonly List<Task> _loops = [];
    private readonly ConcurrentDictionary<string, DateTimeOffset> _listsReadAt = [];

    // The Picked Server's Loop, Replaced When Its Roll Channel Changes
    private volatile MudaeChannel? _channel;
    private CancellationTokenSource? _channelStop;

    // The Command Gap, The Session And Its Connection
    private DateTimeOffset _lastCommandAt;
    private CancellationTokenSource? _session;
    private DateTimeOffset? _offlineSince;
    private DateTimeOffset? _startedAt;
    private DateTimeOffset _sessionStartedAt;

    // Running At App Start, So The First Row Says Restart
    private bool _restarted;

    // A Refused Token Stays Stopped Until Another Is Pasted
    private volatile string? _refusedToken;

    // What The Gateway Reads, Everything While Probing For DMs
    private volatile ulong[] _watched = [];
    private volatile bool _probing;

    public UserSettings Settings { get; private set; } = UserSettings.Load();

    public AgentStatus Status { get; private set; } = new();

    // Only This Discord Account May Sign In, Set In Azure
    public ulong? OnlyUserId { get; set; }

    // Mails Each Claim, Set When Azure Has An Email Service
    public Func<string, string, Task>? Notify { get; set; }

    public event Action? Changed;

    public bool HasToken => !string.IsNullOrWhiteSpace(Settings.DiscordToken);

    // Ready To Start Once Signed In With A Channel Picked
    public bool CanStart => HasToken && Settings.Server is not null;

    // Laying Low Sleeps At Night, Like Anyone
    public bool Asleep => Status.Channel?.SleepsAt(DateTimeOffset.UtcNow, Settings.Mode) == true;

    // Restricted By Discord Or Asleep, No Message Goes Out
    public bool SendsNothing => Settings.Restricted || Asleep;

    // Presses Never Pile Up, Each Sends $tu, $settings And Wishlists
    public bool CanCheck =>
        !SendsNothing
        && Status.State == AgentState.Connected
        && Status.Channel is { IsChecking: false } channel
        && !(DateTimeOffset.UtcNow - channel.CheckedAt < s_checkGap);

    // Values Spin Until The First $tu, Never Without Messages
    public bool AwaitsFirstCheck =>
        Settings.Enabled && !SendsNothing && Status.Channel?.CheckedAt is null;

    // Roll Now Acts Only While Rolls And The Claim Wait
    public bool CanRollNow =>
        !SendsNothing
        && Status.State == AgentState.Connected
        && Status.Channel?.AdvancedTo(DateTimeOffset.UtcNow, Status.PremiumTier ?? 0)
            is { CanClaim: true, IsRolling: false, HasRolls: true };

    public bool CanDivorceNow =>
        !SendsNothing && Status.State == AgentState.Connected && Settings.DivorceCards;

    // The Last Lists Read, Shown At Once While Discord Answers
    public IReadOnlyList<NamedItem> KnownGuilds => Memory.Guilds ?? [];

    public List<NamedItem> KnownChannels(ulong guildId)
    {
        return Memory.Channels?.GetValueOrDefault(guildId) ?? [];
    }

    // The Picked Server's Members, Else Players Seen Rolling There
    public List<NamedItem> KnownPlayers
    {
        get
        {
            var memory = Memory;
            var picked = Settings.Players ?? [];
            var guildId = Settings.Server?.GuildId ?? 0;
            var rollers = memory.Rollers?.GetValueOrDefault(guildId) ?? [];
            return
            [
                .. (
                    memory.Members?.GetValueOrDefault(guildId)
                    ??
                    [
                        .. (memory.Players ?? []).Values.Where(player =>
                            rollers.Contains(player.Id) || picked.Contains(player.Id)
                        ),
                    ]
                )
                    .Where(player => player.Id != memory.Account?.Id)
                    .DistinctBy(player => player.Id)
                    .OrderBy(player => player.Name, StringComparer.CurrentCultureIgnoreCase),
            ];
        }
    }

    public async Task<List<NamedItem>> PlayersAsync(CancellationToken cancellationToken)
    {
        // Without Sniping Nobody Is Picked, So Members Are Never Asked
        if (Settings is { Server: { } server, Snipes: true })
        {
            try
            {
                var guildId = server.GuildId;
                await ReadListAsync(
                    $"Members {guildId}",
                    Memory.Members?.GetValueOrDefault(guildId),
                    token => gateway.MembersAsync(token, guildId, cancellationToken),
                    (memory, members) =>
                        memory with
                        {
                            Members = new(memory.Members ?? []) { [guildId] = members },
                        }
                );
            }
            catch (Exception exception)
                when (exception
                        is HttpRequestException
                            or UnauthorizedAccessException
                            or TaskCanceledException
                )
            {
                // Ponytail: Members Need Moderator Rights, Else Only Rollers Show
            }
        }

        return KnownPlayers;
    }

    internal DiscordGateway Gateway => gateway;

    internal ILogger Logger => logger;

    // What Mudae Told Us That Outlives A Restart
    internal MudaeMemory Memory { get; private set; } = MudaeMemory.Load();

    public void Apply(UserSettings settings)
    {
        var previous = Settings;
        Settings = settings.Normalized();
        Settings.Save();

        // Another Account Reads Its Own Lists
        if (previous.DiscordToken != Settings.DiscordToken)
        {
            _listsReadAt.Clear();
        }

        // Start, Stop Or Another Account Reconnects, Channels Change Live
        if (
            previous.Enabled != Settings.Enabled
            || previous.DiscordToken != Settings.DiscordToken
            || Settings.Server is null
        )
        {
            _session?.Cancel();
        }
        else if (_session is { } session)
        {
            SyncChannel(session.Token);
        }

        Wake();
        ChannelChanged();
        Changed?.Invoke();
    }

    public void CheckNow()
    {
        if (CanCheck)
        {
            _channel?.CheckEverything();
        }
    }

    public void RollNow()
    {
        // The Dashboard's Roll Now, Done On The Next Round
        if (CanRollNow)
        {
            _channel?.RollNow();
        }
    }

    public void DivorceNow()
    {
        if (CanDivorceNow)
        {
            _channel?.DivorceNow();
        }
    }

    public async Task<(NamedItem? Account, bool Kept)> SignInAsync(
        string token,
        CancellationToken cancellationToken
    )
    {
        // Discord Checks The Token Before It Is Kept, Nothing Starts
        var trimmed = token.Trim().Trim('"');
        if (await gateway.UserAsync(trimmed, cancellationToken) is not { } account)
        {
            return (null, false);
        }

        // Another Account Is Never Kept
        if (OnlyUserId is { } only && account.Id != only)
        {
            return (account, false);
        }

        RememberAccount(account);
        _refusedToken = null;
        Apply(Settings with { DiscordToken = trimmed });
        return (account, true);
    }

    public Task<List<NamedItem>> GuildsAsync(CancellationToken cancellationToken)
    {
        return ReadListAsync(
            "Guilds",
            Memory.Guilds,
            token => gateway.GuildsAsync(token, cancellationToken),
            (memory, guilds) => memory with { Guilds = guilds }
        );
    }

    public Task<List<NamedItem>> TextChannelsAsync(
        ulong guildId,
        CancellationToken cancellationToken
    )
    {
        return ReadListAsync(
            $"Channels {guildId}",
            Memory.Channels?.GetValueOrDefault(guildId),
            token => gateway.TextChannelsAsync(token, guildId, cancellationToken),
            (memory, channels) =>
                memory with
                {
                    Channels = new(memory.Channels ?? []) { [guildId] = channels },
                }
        );
    }

    private async Task<List<NamedItem>> ReadListAsync(
        string key,
        List<NamedItem>? known,
        Func<string, Task<List<NamedItem>>> read,
        Func<MudaeMemory, List<NamedItem>, MudaeMemory> change
    )
    {
        // A List Read Minutes Ago Is Reused, Sparing A Call
        if (
            known is not null
            && _listsReadAt.TryGetValue(key, out var readAt)
            && DateTimeOffset.UtcNow - readAt < s_listLifetime
        )
        {
            return known;
        }

        if (Settings.DiscordToken is not { } token)
        {
            return known ?? [];
        }

        var fresh = await read(token);
        _listsReadAt[key] = DateTimeOffset.UtcNow;

        // Written Only When Discord's List Changed
        if (known is null || !known.SequenceEqual(fresh))
        {
            Remember(memory => change(memory, fresh));
        }

        return fresh;
    }

    public async Task<List<DiscordMessage>> ProbeAsync(
        string command,
        ulong? channelId,
        CancellationToken cancellationToken
    )
    {
        // Everything Mudae Says For Five Seconds, DMs Included
        var target = channelId ?? Settings.Server?.ChannelId ?? 0;
        List<DiscordMessage> replies = [];
        var lastOtherTicks = DateTimeOffset.UtcNow.UtcTicks;
        void Collect(DiscordMessage message)
        {
            if (
                message.ChannelId == target
                && !message.IsEdit
                && message.AuthorId != MudaeText.MudaeId
                && message.AuthorId != gateway.UserId
            )
            {
                Interlocked.Exchange(ref lastOtherTicks, DateTimeOffset.UtcNow.UtcTicks);
            }

            if (
                message.AuthorId == MudaeText.MudaeId
                && (message.ChannelId == target || message.GuildId is null)
            )
            {
                lock (replies)
                {
                    replies.Add(message);
                }
            }
        }

        gateway.MessageReceived += Collect;
        _probing = true;

        // Paused, So The Probe Connects For Itself
        using var probeSession = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var connection =
            !gateway.IsConnected && Settings.DiscordToken is { } token
                ? gateway.RunAsync(token, probeSession.Token)
                : Task.CompletedTask;
        try
        {
            for (var waited = 0; !gateway.IsConnected && waited < 100; waited++)
            {
                await Task.Delay(200, cancellationToken);
            }

            // Other Players Get Ten Quiet Seconds Here Too
            await MudaeChannel.WaitForQuietAsync(
                () => Interlocked.Read(ref lastOtherTicks),
                cancellationToken
            );

            // One Command Per Line, So A y Answers In Time
            foreach (var line in command.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                await SendCommandAsync(target, line.Trim(), cancellationToken);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }

            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
        }
        finally
        {
            _probing = false;
            gateway.MessageReceived -= Collect;
            await probeSession.CancelAsync();
            await connection.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

            // The Paused Status Comes Back
            Wake();
        }

        return replies;
    }

    #region Session
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        gateway.MessageReceived += OnMessage;
        gateway.ConnectionChanged += OnConnectionChanged;
        gateway.Watches = channelId => _probing || Array.IndexOf(_watched, channelId) >= 0;
        ChannelChanged();
        if (Memory.Account is { } remembered)
        {
            RememberAccount(remembered);
        }

        // So Two Containers Never Play At Once During A Restart
        _restarted = Settings.Enabled;
        if (Environment.GetEnvironmentVariable("WEBSITE_SITE_NAME") is not null && Settings.Enabled)
        {
            UpdateAccount(status => status with { State = AgentState.Connecting });
            await Task.Delay(s_azureHandover, stoppingToken);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var token = Settings.DiscordToken;
            AgentState? blocked =
                !Settings.Enabled ? AgentState.Paused
                : string.IsNullOrWhiteSpace(token) ? AgentState.MissingToken
                : Settings.Server is null ? AgentState.MissingChannel
                : token == _refusedToken ? AgentState.TokenRejected
                : null;
            if (blocked is { } state)
            {
                UpdateAccount(status => status with { State = state });
                await SleepAsync(stoppingToken);
                continue;
            }

            // Woken Early By A Change, Then Weighed Again
            var wait = _sessionStartedAt + s_sessionGap - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                UpdateAccount(status => status with { State = AgentState.Connecting });
                await _wake.WaitAsync(wait, stoppingToken);
                continue;
            }

            _sessionStartedAt = DateTimeOffset.UtcNow;
            await RunSessionAsync(token!, stoppingToken);
        }
    }

    private async Task RunSessionAsync(string token, CancellationToken stoppingToken)
    {
        using var session = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        _session = session;
        SyncChannel(session.Token);

        // A Fresh Start Logs Started, The Premium Tier From Memory
        _startedAt = null;
        _offlineSince = null;
        var memory = Memory;
        UpdateAccount(status =>
            status with
            {
                State = AgentState.Connecting,
                PremiumTier = memory.PremiumTier,
            }
        );
        string? refused = null;
        try
        {
            await gateway.RunAsync(token, session.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // Stopped Or Another Token
        }
        catch (UnauthorizedAccessException exception)
        {
            refused = exception.Message;
        }

        await session.CancelAsync();
        List<Task> loops;
        lock (_gate)
        {
            loops = [.. _loops];
            _loops.Clear();
        }

        await Task.WhenAll(loops).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _session = null;
        _channel = null;
        _channelStop = null;
        ChannelChanged();

        if (refused is not null)
        {
            _refusedToken = token;
            await RecordAsync(ActivityKind.Problem, $"Stopped, {refused}");
        }
        else if (!Settings.Enabled && _startedAt is { } startedAt)
        {
            // Stop Was Pressed, The Row Says How Long It Played
            await RecordAsync(
                ActivityKind.Connection,
                $"Stopped After {Formatter.FormatDuration(DateTimeOffset.UtcNow - startedAt)}"
            );
        }
    }

    private void SyncChannel(CancellationToken sessionToken)
    {
        // Another Roll Channel Starts Over, A Private One Changes Live
        var wanted = Settings.Server;
        MudaeChannel? kept = null;
        CancellationTokenSource? stopped = null;
        (MudaeChannel Channel, CancellationTokenSource Stop)? started = null;

        // Decided Locked, So Two Changes Never Start Two Loops
        lock (_gate)
        {
            if (sessionToken.IsCancellationRequested)
            {
                return;
            }

            _watched = wanted switch
            {
                null => [],
                { PrivateChannelId: { } privateId } => [wanted.ChannelId, privateId],
                _ => [wanted.ChannelId],
            };
            if (wanted is not null && _channel?.ChannelId == wanted.ChannelId)
            {
                kept = _channel;
            }
            else
            {
                stopped = _channelStop;
                started = wanted is null
                    ? null
                    : (
                        new MudaeChannel(this, wanted),
                        CancellationTokenSource.CreateLinkedTokenSource(sessionToken)
                    );
                _channel = started?.Channel;
                _channelStop = started?.Stop;
            }
        }

        // Ponytail: Stop Sources Stay Undisposed, The Session's Frees Them
        stopped?.Cancel();
        kept?.Rename(wanted!);
        if (started is { } added)
        {
            var loop = added.Channel.RunAsync(added.Stop.Token);
            lock (_gate)
            {
                _loops.Add(loop);
            }
        }

        ChannelChanged();
    }

    private Task SleepAsync(CancellationToken cancellationToken)
    {
        // Woken By A Settings Change, Never Lost Before The Wait
        return _wake.WaitAsync(cancellationToken);
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }
    #endregion

    #region Gateway Events
    private void OnMessage(DiscordMessage message)
    {
        if (_channel is { } channel && channel.Owns(message.ChannelId))
        {
            channel.OnMessage(message);
        }
    }

    private void OnConnectionChanged(bool connected)
    {
        var now = DateTimeOffset.UtcNow;
        if (!connected)
        {
            _offlineSince ??= now;
            UpdateAccount(status => status with { State = AgentState.Connecting });
            return;
        }

        var account = gateway.Account ?? new NamedItem(gateway.UserId, "Unknown");
        var offlineSince = _offlineSince;
        _offlineSince = null;
        UpdateAccount(status => status with { State = AgentState.Connected });
        RememberAccount(account);

        // A Real Outage Gets A Row, Lost Events A $tu
        if (_startedAt is null)
        {
            _startedAt = now;
            var why = _restarted ? " After a Restart" : "";
            _restarted = false;
            _ = RecordAsync(ActivityKind.Connection, $"Started{why}, Signed in as {account.Name}");
        }
        else if (offlineSince is { } since && now - since > TimeSpan.FromMinutes(1))
        {
            if (!gateway.Resumed)
            {
                _channel?.RequestCheck(now);
            }

            _ = RecordAsync(
                ActivityKind.Connection,
                $"Reconnected After {Formatter.FormatDuration(now - since)} Offline"
            );
        }
    }
    #endregion

    #region Shared With Channels
    internal async Task<bool> SendCommandAsync(
        ulong channelId,
        string command,
        CancellationToken cancellationToken,
        ulong? replyTo = null
    )
    {
        // One At A Time, False When Not Sent
        await _commandLock.WaitAsync(cancellationToken);
        try
        {
            var gap =
                _lastCommandAt
                + Chance.Between(s_shortestGap, s_longestGap)
                - DateTimeOffset.UtcNow;
            if (gap > TimeSpan.Zero)
            {
                await Task.Delay(gap, cancellationToken);
            }

            // Restricted Never Sends, Checked Last So Nothing Queued Slips
            if (Settings.Restricted)
            {
                return false;
            }

            await gateway.SendAsync(channelId, command, replyTo, cancellationToken);
            _lastCommandAt = DateTimeOffset.UtcNow;
            return true;
        }
        catch (HttpRequestException exception)
            when (exception.StatusCode == HttpStatusCode.Forbidden)
        {
            // Only Claims From Now On, Until Resume Is Pressed
            _lastCommandAt = DateTimeOffset.UtcNow;
            if (!Settings.Restricted)
            {
                Apply(Settings with { Restricted = true });
                _ = RecordAsync(
                    ActivityKind.Problem,
                    "Discord Refused a Message, Only Claiming Until Resumed"
                );
            }

            return false;
        }
        finally
        {
            _commandLock.Release();
        }
    }

    // The Picked Server's Kakera, Badges And What Comes Next
    public KakeraBook Kakera =>
        Memory.Kakera?.GetValueOrDefault(Settings.Server?.ChannelId ?? 0) ?? new KakeraBook();

    internal void UpdateKakera(ulong channelId, Func<KakeraBook, KakeraBook> change)
    {
        Remember(memory =>
            memory with
            {
                Kakera = new(memory.Kakera ?? [])
                {
                    [channelId] = change(memory.Kakera?.GetValueOrDefault(channelId) ?? new()),
                },
            }
        );
        Changed?.Invoke();
    }

    internal void Remember(Func<MudaeMemory, MudaeMemory> change)
    {
        lock (_memoryGate)
        {
            Memory = change(Memory);
        }

        // A Burst Of Changes Writes The File Once, Moments Later
        if (Interlocked.Exchange(ref _saveQueued, 1) == 0)
        {
            _ = SaveSoonAsync();
        }
    }

    private async Task SaveSoonAsync()
    {
        await Task.Delay(s_saveDelay);
        Volatile.Write(ref _saveQueued, 0);
        SaveMemory();
    }

    private void SaveMemory()
    {
        // Saved Inside Its Own Lock, So Writes Never Cross
        lock (_memoryGate)
        {
            Memory.Save();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // A Write Still Waiting Is Never Lost On Shutdown
        await base.StopAsync(cancellationToken);
        SaveMemory();
    }

    private void RememberAccount(NamedItem account)
    {
        // Shown While Paused, And Never Offered As A Player
        if (Memory.Account != account)
        {
            Remember(memory => memory with { Account = account });
        }

        UpdateAccount(status =>
            status with
            {
                UserName = account.Name,
                AvatarUrl = account.IconUrl,
            }
        );
    }

    internal void SawPlayer(ulong guildId, NamedItem? player)
    {
        // Saved Off The Receive Loop, Only When New Or Renamed
        if (
            player is null
            || player.Id == gateway.UserId
            || (
                Memory.Players?.GetValueOrDefault(player.Id) == player
                && Memory.Rollers?.GetValueOrDefault(guildId)?.Contains(player.Id) == true
            )
        )
        {
            return;
        }

        _ = Task.Run(() =>
            Remember(memory =>
                memory with
                {
                    Players = new Dictionary<ulong, NamedItem>(memory.Players ?? [])
                    {
                        [player.Id] = player,
                    },
                    Rollers = new(memory.Rollers ?? [])
                    {
                        [guildId] =
                        [
                            .. memory.Rollers?.GetValueOrDefault(guildId) ?? [],
                            player.Id,
                        ],
                    },
                }
            )
        );
    }

    internal bool TryTakeDaily()
    {
        // The Account's $daily Puts A Rolls Reset In Stock
        var now = DateTimeOffset.UtcNow;
        return TryUpdateAccount(status =>
            status.DailyAt <= now
                ? status with
                {
                    DailyAt = now + s_dailyCooldown,
                    RollsResetStock = status.RollsResetStock + 1,
                }
                : null
        );
    }

    internal bool TryTakeRollsReset()
    {
        // One Stocked Reset, Spent With $rolls
        return TryUpdateAccount(status =>
            status.RollsResetStock > 0
                ? status with
                {
                    RollsResetStock = status.RollsResetStock - 1,
                }
                : null
        );
    }

    internal bool TryTakeDailyKakera()
    {
        // One $dk From The Stock, A Full Stock Starts Refilling
        var now = DateTimeOffset.UtcNow;
        return TryUpdateAccount(status =>
            status.DailyKakeraStock > 0
                ? status with
                {
                    DailyKakeraStock = status.DailyKakeraStock - 1,
                    DailyKakeraFull = false,
                    DailyKakeraAt = status.DailyKakeraFull
                        ? now + status.DailyKakeraCooldown
                        : status.DailyKakeraAt,
                }
                : null
        );
    }

    // The Remembered Tier Always Holds, Read Again About Weekly
    internal bool PremiumStale =>
        Memory.PremiumReadAt is not { } readAt || MudaeMemory.IsStale(readAt);

    internal void ChannelChanged()
    {
        // The Running Loop's Status, While Stopped The Picked Server's Last
        var server = Settings.Server;
        UpdateAccount(status =>
            status with
            {
                Channel = _channel?.Status
                    ?? (
                        server is null ? null
                        : status.Channel?.Server.ChannelId == server.ChannelId
                            ? status.Channel with
                            {
                                Server = server,
                            }
                        : new ChannelStatus { Server = server }
                    ),
            }
        );
    }

    internal bool IsMe(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var trimmed = name.Trim().TrimStart('@');
        return string.Equals(trimmed, gateway.UserName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, gateway.GlobalName, StringComparison.OrdinalIgnoreCase)
            || name.Contains($"<@{gateway.UserId}>", StringComparison.Ordinal);
    }

    internal async Task RecordAsync(
        ActivityKind kind,
        string text,
        string? link = null,
        Claim? claim = null,
        ulong? guildId = null
    )
    {
        logger.LogInformation("{Text}", text);
        try
        {
            // Account Wide Rows Go To The Server Picked Right Now
            await history.AddActivityAsync(
                guildId ?? Settings.Server?.GuildId ?? 0,
                kind,
                text,
                link,
                claim,
                CancellationToken.None
            );
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A Lost Row Never Stops The Agent
            logger.LogError("Failed To Save Activity With {Type}", exception.GetType().Name);
        }
    }

    #endregion

    internal async Task NotifyAsync(string subject, string html)
    {
        // Only When On, A Failing Mail Stops Nothing
        try
        {
            if (Settings.EmailClaims && Notify is { } notify)
            {
                await notify(subject, html);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Failed To Mail A Claim With {Type}", exception.GetType().Name);
        }
    }

    internal void UpdateAccount(Func<AgentStatus, AgentStatus> change)
    {
        TryUpdateAccount(change);
    }

    private bool TryUpdateAccount(Func<AgentStatus, AgentStatus?> change)
    {
        // Null From The Change Means Nothing Was Taken
        lock (_gate)
        {
            if (change(Status) is not { } next)
            {
                return false;
            }

            // Taken Though Equal, Only A Real Change Redraws
            if (next == Status)
            {
                return true;
            }

            Status = next;
        }

        // Timers Outlive A Stop, So A Start Asks Mudae Nothing
        if (SavedTimers.Of(Status) is { } saved && saved != Memory.Timers)
        {
            Remember(memory => memory with { Timers = saved });
        }

        Changed?.Invoke();
        return true;
    }

    public override void Dispose()
    {
        _commandLock.Dispose();
        _wake.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }
}
