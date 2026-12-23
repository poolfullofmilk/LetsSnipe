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
    private static readonly TimeSpan s_shortestGap = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan s_longestGap = TimeSpan.FromSeconds(2.6);

    private static readonly TimeSpan s_azureHandover = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan s_dailyCooldown = TimeSpan.FromHours(20);

    private static readonly TimeSpan s_listLifetime = TimeSpan.FromHours(1);

    private static readonly TimeSpan s_sessionGap = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan s_checkGap = TimeSpan.FromMinutes(1);

    private readonly Lock _gate = new();
    private readonly Lock _memoryGate = new();

    private static readonly TimeSpan s_saveDelay = TimeSpan.FromSeconds(2);
    private int _saveQueued;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly SemaphoreSlim _wake = new(0);
    private readonly List<Task> _loops = [];
    private readonly ConcurrentDictionary<string, DateTimeOffset> _listsReadAt = [];

    private volatile MudaeChannel? _channel;
    private CancellationTokenSource? _channelStop;

    private DateTimeOffset _lastCommandAt;
    private CancellationTokenSource? _session;
    private DateTimeOffset? _offlineSince;
    private DateTimeOffset? _startedAt;
    private DateTimeOffset _sessionStartedAt;

    private bool _restarted;

    private volatile string? _refusedToken;

    private volatile ulong[] _watched = [];
    private volatile bool _probing;

    public UserSettings Settings { get; private set; } = UserSettings.Load();

    public AgentStatus Status { get; private set; } = new();

    public ulong? OnlyUserId { get; set; }

    public Func<string, string, Task>? Notify { get; set; }

    public event Action? Changed;

    public bool HasToken => !string.IsNullOrWhiteSpace(Settings.DiscordToken);

    public bool CanStart => HasToken && Settings.Server is not null;

    public bool Asleep => Status.Channel?.SleepsAt(DateTimeOffset.UtcNow, Settings.Mode) == true;

    public bool SendsNothing => Settings.Restricted || Asleep;

    public bool CanCheck =>
        !SendsNothing
        && Status.State == AgentState.Connected
        && Status.Channel is { IsChecking: false } channel
        && !(DateTimeOffset.UtcNow - channel.CheckedAt < s_checkGap);

    public bool AwaitsFirstCheck =>
        Settings.Enabled && !SendsNothing && Status.Channel?.CheckedAt is null;

    public bool CanRollNow =>
        !SendsNothing
        && Status.State == AgentState.Connected
        && Status.Channel?.AdvancedTo(DateTimeOffset.UtcNow, Status.PremiumTier ?? 0)
            is { CanClaim: true, IsRolling: false, HasRolls: true };

    public bool CanDivorceNow =>
        !SendsNothing && Status.State == AgentState.Connected && Settings.DivorceCards;

    public IReadOnlyList<NamedItem> KnownGuilds => Memory.Guilds ?? [];

    public List<NamedItem> KnownChannels(ulong guildId)
    {
        return Memory.Channels?.GetValueOrDefault(guildId) ?? [];
    }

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
                ) { }
        }

        return KnownPlayers;
    }

    internal DiscordGateway Gateway => gateway;

    internal ILogger Logger => logger;

    internal MudaeMemory Memory { get; private set; } = MudaeMemory.Load();

    public void Apply(UserSettings settings)
    {
        var previous = Settings;
        Settings = settings.Normalized();
        Settings.Save();

        if (previous.DiscordToken != Settings.DiscordToken)
        {
            _listsReadAt.Clear();
        }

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
        var trimmed = token.Trim().Trim('"');
        if (await gateway.UserAsync(trimmed, cancellationToken) is not { } account)
        {
            return (null, false);
        }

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

            await MudaeChannel.WaitForQuietAsync(
                () => Interlocked.Read(ref lastOtherTicks),
                cancellationToken
            );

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
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested) { }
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
            await RecordAsync(
                ActivityKind.Connection,
                $"Stopped After {Formatter.FormatDuration(DateTimeOffset.UtcNow - startedAt)}"
            );
        }
    }

    private void SyncChannel(CancellationToken sessionToken)
    {
        var wanted = Settings.Server;
        MudaeChannel? kept = null;
        CancellationTokenSource? stopped = null;
        (MudaeChannel Channel, CancellationTokenSource Stop)? started = null;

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
        lock (_memoryGate)
        {
            Memory.Save();
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        SaveMemory();
    }

    private void RememberAccount(NamedItem account)
    {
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

    internal bool PremiumStale =>
        Memory.PremiumReadAt is not { } readAt || MudaeMemory.IsStale(readAt);

    internal void ChannelChanged()
    {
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
            logger.LogError("Failed To Save Activity With {Type}", exception.GetType().Name);
        }
    }

    #endregion

    internal async Task NotifyAsync(string subject, string html)
    {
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
        lock (_gate)
        {
            if (change(Status) is not { } next)
            {
                return false;
            }

            if (next == Status)
            {
                return true;
            }

            Status = next;
        }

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
