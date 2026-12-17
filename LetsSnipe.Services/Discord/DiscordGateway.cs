using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text.Json;
using LetsSnipe.Data.Helpers;
using LetsSnipe.Data.ViewModels.Discord;
using Microsoft.Extensions.Logging;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace LetsSnipe.Services.Discord;

public sealed class DiscordGateway(ILogger<DiscordGateway> logger) : IDisposable
{
    private const string GatewayUrl = "wss://gateway.discord.gg";
    private const string GatewayQuery = "/?v=10&encoding=json";

    // A Person's Account, So It Talks Like A Browser
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/142.0.0.0 Safari/537.36";

    // Codes After Which Resuming Is Pointless
    private const int AuthenticationFailed = 4004;
    private const int InvalidSequence = 4007;
    private const int SessionTimedOut = 4009;

    // Closing With 1000 Ends The Session, Any Other Code Resumes
    private const WebSocketCloseStatus ComesBack = (WebSocketCloseStatus)4000;

    private static readonly TimeSpan s_openTimeout = TimeSpan.FromSeconds(30);

    // Discord's Own Words When It Stops The Token
    private const string TokenRefused = "Discord Refused the Token";
    private const int VerifyAccount = 40002;
    private const int BlockedByAutoMod = 200000;
    private const int FlaggedByAutoMod = 200001;

    // Longer Rate Limits Fail At Once, Every Route Respecting Them
    private const string AnyRoute = "*";
    private static readonly TimeSpan s_longestRateWait = TimeSpan.FromSeconds(10);

    // Snipes Land 1.4 Seconds After The Card, Fast Yet Human
    public static readonly TimeSpan HumanPause = TimeSpan.FromMilliseconds(1400);

    // Other Presses And Replies Wait A Random Human Moment
    private static readonly TimeSpan s_shortestPress = TimeSpan.FromSeconds(1.1);
    private static readonly TimeSpan s_longestPress = TimeSpan.FromSeconds(2.4);
    private static readonly TimeSpan s_longestReply = TimeSpan.FromSeconds(3.5);

    // A Claim's Pause Never Drops Under This
    private static readonly TimeSpan s_shortestPause = TimeSpan.FromMilliseconds(800);
    private static readonly TimeSpan s_longestTrip = TimeSpan.FromSeconds(1);

    // A Reaction's Round Trip, Smoothed, As Ticks
    private long _tripTicks;

    private readonly HttpClient _http = CreateHttpClient();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _bucketResets = [];
    private string _token = "";
    private string? _sessionId;
    private string? _resumeUrl;
    private long? _sequence;
    private volatile bool _acknowledged = true;

    // Discord Itself Asked For A Reconnect, So No Backoff
    private volatile bool _asked;

    // Why Discord Stopped The Session's Token, Ending It At Once
    private volatile ClientWebSocket? _socket;
    private volatile string? _stopReason;

    public ulong UserId { get; private set; }

    public string? UserName { get; private set; }

    public string? GlobalName { get; private set; }

    // The Account As Shown, Name And Avatar
    public NamedItem? Account { get; private set; }

    public bool IsConnected { get; private set; }

    // A Resumed Session Gets Every Missed Event Replayed
    public bool Resumed { get; private set; }

    // Raised On The Receive Loop, Handlers Must Return Quickly
    public event Action<DiscordMessage>? MessageReceived;
    public event Action<bool>? ConnectionChanged;

    // Channels Worth Reading, Every Other Event Is Dropped Unparsed
    public Func<ulong, bool>? Watches { get; set; }

    #region Gateway
    public async Task RunAsync(string token, CancellationToken cancellationToken)
    {
        // Runs Until Cancelled, Throws Only When The Token Is Refused
        _token = token;
        _sessionId = null;
        _stopReason = null;
        var failures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            // Only A Session Ready For A Minute Resets The Backoff
            var startedAt = DateTimeOffset.UtcNow;
            var ready = false;
            _asked = false;
            try
            {
                var closeCode = await RunSessionAsync(cancellationToken);
                ready = IsConnected;
                if (closeCode == AuthenticationFailed)
                {
                    _stopReason = TokenRefused;
                }

                if (closeCode is InvalidSequence or SessionTimedOut)
                {
                    _sessionId = null;
                }

                // Without A Code Discord Asked, Said Where It Did
                if (closeCode is not null)
                {
                    logger.LogInformation(
                        "Lost Discord Connection With Code {Code}, Reconnecting",
                        closeCode
                    );
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // A Dead Heartbeat Throws Cancelled, Anything Odd Retries Slower
                ready = IsConnected;
                if (failures == 0 || ready)
                {
                    logger.LogWarning(
                        "Failed To Reach Discord With {Type}",
                        exception.GetType().Name
                    );
                }
            }
            finally
            {
                SetConnected(false);
            }

            // A Refused Token Stops Here, Never Retried
            if (_stopReason is { } reason)
            {
                throw new UnauthorizedAccessException(reason);
            }

            var lasted = ready && DateTimeOffset.UtcNow - startedAt > TimeSpan.FromMinutes(1);
            failures = lasted ? 0 : failures + 1;

            // Asked By Discord, Reconnect At Once Unless It Keeps Asking
            if (_asked && failures < 3)
            {
                continue;
            }

            await Task.Delay(
                TimeSpan.FromSeconds(Math.Min(60, 2 << Math.Min(failures, 5))),
                cancellationToken
            );
        }
    }

    private async Task<int?> RunSessionAsync(CancellationToken cancellationToken)
    {
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("User-Agent", UserAgent);
        var resuming = _sessionId is not null && _resumeUrl is not null;
        var buffer = new byte[64 * 1024];

        // A Half Dead Network Never Hangs The Opening
        int interval;
        using (var opening = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            opening.CancelAfter(s_openTimeout);
            await socket.ConnectAsync(
                new Uri((resuming ? _resumeUrl : GatewayUrl) + GatewayQuery),
                opening.Token
            );
            using var hello = await ReceiveAsync(socket, buffer, opening.Token);
            interval = hello
                ?.RootElement.GetProperty("d")
                .GetProperty("heartbeat_interval")
                .GetInt32()
                ?? 41250;
        }

        using var session = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _acknowledged = true;
        var heartbeat = HeartbeatAsync(socket, interval, session.Token);
        _socket = socket;
        try
        {
            await SendJsonAsync(
                socket,
                resuming ? ResumePayload() : IdentifyPayload(),
                cancellationToken
            );
            while (await ReceiveAsync(socket, buffer, cancellationToken) is { } payload)
            {
                using (payload)
                {
                    if (!await HandleAsync(socket, payload.RootElement, cancellationToken))
                    {
                        break;
                    }
                }
            }
        }
        finally
        {
            _socket = null;
            await session.CancelAsync();
            await heartbeat.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await CloseQuietlyAsync(
                socket,
                cancellationToken.IsCancellationRequested
                    ? WebSocketCloseStatus.NormalClosure
                    : ComesBack
            );
        }

        return (int?)socket.CloseStatus;
    }

    private async Task<bool> HandleAsync(
        ClientWebSocket socket,
        JsonElement payload,
        CancellationToken cancellationToken
    )
    {
        // False Ends The Session, Which Then Resumes Or Starts Over
        switch (payload.GetProperty("op").GetInt32())
        {
            case 0:
                if (
                    payload.TryGetProperty("s", out var sequence)
                    && sequence.ValueKind == JsonValueKind.Number
                )
                {
                    _sequence = sequence.GetInt64();
                }

                Dispatch(payload.GetProperty("t").GetString(), payload.GetProperty("d"));
                return true;
            case 1:
                await SendJsonAsync(socket, new { op = 1, d = _sequence }, cancellationToken);
                return true;
            case 7:
                _asked = true;
                logger.LogInformation("Discord Asked To Reconnect, Resuming");
                return false;
            case 9:
                // Not Resumable Means A Fresh Identify After A Short Wait
                var resumable = payload.GetProperty("d").ValueKind == JsonValueKind.True;
                _asked = true;
                if (!resumable)
                {
                    _sessionId = null;
                }

                logger.LogInformation(
                    "Discord Ended The Session, {Next}",
                    resumable ? "Resuming" : "Signing In Again"
                );
                await Task.Delay(
                    Chance.Between(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5)),
                    cancellationToken
                );
                return false;
            case 11:
                _acknowledged = true;
                return true;
            default:
                return true;
        }
    }

    private void Dispatch(string? type, JsonElement data)
    {
        switch (type)
        {
            case "READY":
                _sessionId = data.GetProperty("session_id").GetString();
                _resumeUrl = data.GetProperty("resume_gateway_url").GetString();
                var user = data.GetProperty("user");
                Account = PlayerOf(user);
                UserId = Account.Id;
                UserName = TextOf(user, "username");
                GlobalName = TextOf(user, "global_name");
                logger.LogInformation("Connected To Discord As {User}", UserName);
                Resumed = false;
                SetConnected(true);
                break;
            case "RESUMED":
                Resumed = true;
                SetConnected(true);
                break;
            case "MESSAGE_CREATE" or "MESSAGE_UPDATE":
                // One Odd Message Never Ends The Connection
                try
                {
                    if (IsWatched(data) && MessageOf(data) is { } message)
                    {
                        MessageReceived?.Invoke(message with { IsEdit = type == "MESSAGE_UPDATE" });
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(
                        "Failed To Read A Message With {Type}",
                        exception.GetType().Name
                    );
                }

                break;
        }
    }

    private async Task HeartbeatAsync(
        ClientWebSocket socket,
        int interval,
        CancellationToken cancellationToken
    )
    {
        await Task.Delay(
            TimeSpan.FromMilliseconds(interval * Random.Shared.NextDouble()),
            cancellationToken
        );
        while (!cancellationToken.IsCancellationRequested)
        {
            // No Answer To The Last Beat Means A Dead Connection
            if (!_acknowledged)
            {
                socket.Abort();
                return;
            }

            _acknowledged = false;
            await SendJsonAsync(socket, new { op = 1, d = _sequence }, cancellationToken);
            await Task.Delay(interval, cancellationToken);
        }
    }

    private object IdentifyPayload()
    {
        // Presence Unknown, So The Owner's Own Status Stays
        return new
        {
            op = 2,
            d = new
            {
                token = _token,
                capabilities = 0,
                properties = new
                {
                    os = "Windows",
                    browser = "Chrome",
                    device = "",
                },
                presence = new
                {
                    status = "unknown",
                    since = 0,
                    activities = Array.Empty<object>(),
                    afk = false,
                },
                compress = false,
            },
        };
    }

    private object ResumePayload()
    {
        return new
        {
            op = 6,
            d = new
            {
                token = _token,
                session_id = _sessionId,
                seq = _sequence,
            },
        };
    }

    private async Task SendJsonAsync(
        ClientWebSocket socket,
        object payload,
        CancellationToken cancellationToken
    )
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload);
        await _sendLock.WaitAsync(cancellationToken);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private static async Task<JsonDocument?> ReceiveAsync(
        ClientWebSocket socket,
        byte[] buffer,
        CancellationToken cancellationToken
    )
    {
        // Most Events Fit One Frame, Parsed Straight From The Buffer
        var result = await socket.ReceiveAsync(buffer, cancellationToken);
        if (result.MessageType == WebSocketMessageType.Close)
        {
            return null;
        }

        if (result.EndOfMessage)
        {
            return JsonDocument.Parse(buffer.AsMemory(0, result.Count));
        }

        // Ready Can Run To Megabytes, So Frames Are Joined First
        using var stream = new MemoryStream();
        stream.Write(buffer, 0, result.Count);
        while (!result.EndOfMessage)
        {
            result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            stream.Write(buffer, 0, result.Count);
        }

        stream.Position = 0;
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }

    private bool IsWatched(JsonElement data)
    {
        // Only The Channel Id Is Read Before Deciding
        return Watches is not { } watches
            || (data.TryGetProperty("channel_id", out var channel) && watches(IdOf(channel)));
    }

    private static async Task CloseQuietlyAsync(ClientWebSocket socket, WebSocketCloseStatus status)
    {
        // A Failed Close Changes Nothing, The Socket Is Gone
        try
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await socket.CloseOutputAsync(status, null, timeout.Token);
            }
        }
        catch (Exception exception)
            when (exception is WebSocketException or OperationCanceledException) { }
    }

    private void SetConnected(bool connected)
    {
        if (IsConnected == connected)
        {
            return;
        }

        IsConnected = connected;
        ConnectionChanged?.Invoke(connected);
    }
    #endregion

    #region Messages
    public async Task SendAsync(
        ulong channelId,
        string content,
        ulong? replyTo,
        CancellationToken cancellationToken
    )
    {
        // A Reply Waits Like A Human Typing It
        object body = new
        {
            content,
            nonce = NewNonce(),
            tts = false,
            flags = 0,
        };
        if (replyTo is { } messageId)
        {
            await Task.Delay(Chance.Between(s_shortestPress, s_longestReply), cancellationToken);
            body = new
            {
                content,
                nonce = NewNonce(),
                tts = false,
                flags = 0,
                message_reference = new
                {
                    message_id = messageId.ToString(CultureInfo.InvariantCulture),
                },
            };
        }

        (
            await RequestAsync(
                HttpMethod.Post,
                $"channels/{channelId}/messages",
                body,
                _token,
                cancellationToken,
                read: false
            )
        )?.Dispose();
    }

    public async Task ReactAsync(
        DiscordMessage message,
        string emoji,
        TimeSpan afterCard,
        CancellationToken cancellationToken
    )
    {
        // Claims React, Timed From The Card's Own Post
        await PauseAsync(message.SentAt, afterCard, cancellationToken);
        var sentAt = Stopwatch.GetTimestamp();
        (
            await RequestAsync(
                HttpMethod.Put,
                $"channels/{message.ChannelId}/messages/{message.Id}/reactions/{Uri.EscapeDataString(emoji)}/@me",
                null,
                _token,
                cancellationToken,
                read: false
            )
        )?.Dispose();
        NoteTrip(Stopwatch.GetElapsedTime(sentAt));
    }

    private async Task PauseAsync(
        DateTimeOffset? landedAt,
        TimeSpan pause,
        CancellationToken cancellationToken
    )
    {
        // From The Card's Own Time, So Delivery Lag Counts Too
        var wait = landedAt is { } at
            ? at
                + pause
                - DateTimeOffset.UtcNow
                - (TimeSpan.FromTicks(Interlocked.Read(ref _tripTicks)) / 2)
            : pause;
        await Task.Delay(
            TimeSpan.FromTicks(Math.Clamp(wait.Ticks, s_shortestPause.Ticks, pause.Ticks)),
            cancellationToken
        );
    }

    private void NoteTrip(TimeSpan trip)
    {
        // Rate Limit Waits Are Not The Network, So Skipped
        if (trip < s_longestTrip)
        {
            var last = Interlocked.Read(ref _tripTicks);
            Interlocked.Exchange(
                ref _tripTicks,
                last == 0 ? trip.Ticks : ((last * 3) + trip.Ticks) / 4
            );
        }
    }

    public async Task ClickAsync(
        DiscordMessage message,
        MessageButton button,
        TimeSpan? afterCard,
        CancellationToken cancellationToken
    )
    {
        // Claims Count From The Card's Post, Other Presses From Now
        await PauseAsync(
            afterCard is null ? null : message.SentAt,
            afterCard ?? Chance.Between(s_shortestPress, s_longestPress),
            cancellationToken
        );
        var sentAt = Stopwatch.GetTimestamp();
        (
            await RequestAsync(
                HttpMethod.Post,
                "interactions",
                new
                {
                    type = 3,
                    nonce = NewNonce(),
                    guild_id = message.GuildId?.ToString(CultureInfo.InvariantCulture),
                    channel_id = message.ChannelId.ToString(CultureInfo.InvariantCulture),
                    message_flags = message.Flags,
                    message_id = message.Id.ToString(CultureInfo.InvariantCulture),
                    application_id = message.AuthorId.ToString(CultureInfo.InvariantCulture),
                    session_id = _sessionId,
                    data = new { component_type = 2, custom_id = button.CustomId },
                },
                _token,
                cancellationToken,
                read: false
            )
        )?.Dispose();
        NoteTrip(Stopwatch.GetElapsedTime(sentAt));
    }

    public async Task<NamedItem?> UserAsync(string token, CancellationToken cancellationToken)
    {
        // Null When Discord Refuses The Token
        try
        {
            using var reply = await RequestAsync(
                HttpMethod.Get,
                "users/@me",
                null,
                token,
                cancellationToken
            );
            return PlayerOf(reply!.RootElement);
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public async Task<List<NamedItem>> GuildsAsync(
        string token,
        CancellationToken cancellationToken
    )
    {
        using var reply = await RequestAsync(
            HttpMethod.Get,
            "users/@me/guilds",
            null,
            token,
            cancellationToken
        );
        return
        [
            .. reply!
                .RootElement.EnumerateArray()
                .Select(guild =>
                {
                    var id = IdOf(guild.GetProperty("id"));
                    return new NamedItem(
                        id,
                        TextOf(guild, "name") ?? "Unnamed",
                        CdnUrl("icons", id, TextOf(guild, "icon"))
                    );
                })
                .OrderBy(guild => guild.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    public async Task<List<NamedItem>> MembersAsync(
        string token,
        ulong guildId,
        CancellationToken cancellationToken
    )
    {
        // Ponytail: One Page Of A Thousand, Needs Server Moderator Rights
        using var reply = await RequestAsync(
            HttpMethod.Post,
            $"guilds/{guildId}/members-search",
            new { limit = 1000 },
            token,
            cancellationToken
        );
        return
        [
            .. reply!
                .RootElement.GetProperty("members")
                .EnumerateArray()
                .Select(member => member.GetProperty("member").GetProperty("user"))
                .Where(user => !(user.TryGetProperty("bot", out var bot) && bot.GetBoolean()))
                .Select(PlayerOf),
        ];
    }

    public async Task<List<NamedItem>> TextChannelsAsync(
        string token,
        ulong guildId,
        CancellationToken cancellationToken
    )
    {
        // Text Channels In Sidebar Order, A Line After Each Category
        using var reply = await RequestAsync(
            HttpMethod.Get,
            $"guilds/{guildId}/channels",
            null,
            token,
            cancellationToken
        );
        var all = reply!.RootElement.EnumerateArray().ToList();
        int PositionOf(JsonElement channel) =>
            channel.TryGetProperty("position", out var position) ? position.GetInt32() : 0;
        ulong? ParentOf(JsonElement channel) =>
            channel.TryGetProperty("parent_id", out var parent)
            && parent.ValueKind == JsonValueKind.String
                ? IdOf(parent)
                : null;
        var categories = all.Where(channel => channel.GetProperty("type").GetInt32() == 4)
            .OrderBy(PositionOf)
            .Select(channel => (ulong?)IdOf(channel.GetProperty("id")))
            .Prepend(null);
        List<NamedItem> items = [];
        foreach (var category in categories)
        {
            var group = all.Where(channel =>
                    channel.GetProperty("type").GetInt32() == 0 && ParentOf(channel) == category
                )
                .OrderBy(PositionOf)
                .Select(channel => new NamedItem(
                    IdOf(channel.GetProperty("id")),
                    TextOf(channel, "name") ?? "Unnamed"
                ))
                .ToList();
            if (group.Count > 0)
            {
                group[^1] = group[^1] with { EndsGroup = true };
                items.AddRange(group);
            }
        }

        if (items.Count > 0)
        {
            items[^1] = items[^1] with { EndsGroup = false };
        }

        return items;
    }

    private async Task<JsonDocument?> RequestAsync(
        HttpMethod method,
        string path,
        object? body,
        string token,
        CancellationToken cancellationToken,
        bool read = true
    )
    {
        // Ponytail: Method And First Two Path Parts Approximate The Bucket
        var route = $"{method} {string.Join('/', path.Split('/').Take(2))}";
        for (var attempt = 0; ; attempt++)
        {
            // Brief Limits Are Waited Out, Long Ones Refused Without Asking
            var wait = WaitBefore(route);
            if (wait > s_longestRateWait)
            {
                throw new HttpRequestException(
                    "Discord Is Holding Requests Off",
                    null,
                    HttpStatusCode.TooManyRequests
                );
            }

            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken);
            }

            using var request = new HttpRequestMessage(method, path)
            {
                Version = HttpVersion.Version20,
                VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            };
            request.Headers.TryAddWithoutValidation("Authorization", token);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            using var response = await _http.SendAsync(request, cancellationToken);
            NoteLimits(route, response);
            if (response.StatusCode == HttpStatusCode.TooManyRequests && attempt < 2)
            {
                continue;
            }

            // A Refused Message Is A Restriction, Only Claims Go On
            var restricted =
                response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden
                && await IsRestrictionAsync(response, cancellationToken);
            if (
                method == HttpMethod.Post
                && path.EndsWith("/messages", StringComparison.Ordinal)
                && (restricted || response.StatusCode == HttpStatusCode.Forbidden)
            )
            {
                throw new HttpRequestException(
                    "Discord Refused a Message",
                    null,
                    HttpStatusCode.Forbidden
                );
            }

            // A Refused Token, Or Restrictions Elsewhere, Stop Everything
            var stop =
                response.StatusCode == HttpStatusCode.Unauthorized ? TokenRefused
                : restricted ? "Discord Asked to Verify the Account"
                : null;
            if (stop is not null)
            {
                if (token == _token)
                {
                    _stopReason = stop;
                    _socket?.Abort();
                }

                throw new UnauthorizedAccessException(stop);
            }

            // A Body Nobody Reads Is Never Parsed
            response.EnsureSuccessStatusCode();
            if (!read || response.StatusCode == HttpStatusCode.NoContent)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
    }

    private static async Task<bool> IsRestrictionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        // A Captcha, A Verify Ask Or AutoMod Blocking A Message
        try
        {
            using var error = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken
            );
            var root = error.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && (
                    root.TryGetProperty("captcha_key", out _)
                    || (
                        root.TryGetProperty("code", out var code)
                        && code.ValueKind == JsonValueKind.Number
                        && code.GetInt32() is VerifyAccount or BlockedByAutoMod or FlaggedByAutoMod
                    )
                );
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private TimeSpan WaitBefore(string route)
    {
        // The Route's Own Limit Or One Holding Every Route
        var now = DateTimeOffset.UtcNow;
        return new[] { route, AnyRoute }.Max(key =>
                _bucketResets.TryGetValue(key, out var resetAt) ? resetAt : now
            ) - now;
    }

    private void NoteLimits(string route, HttpResponseMessage response)
    {
        var headers = response.Headers;
        var now = DateTimeOffset.UtcNow;

        // Without Discord's Bucket It Is Global Or Cloudflare's
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            var everyRoute =
                !headers.Contains("X-RateLimit-Bucket")
                || HeaderOf(headers, "X-RateLimit-Global") == "true";
            _bucketResets[everyRoute ? AnyRoute : route] =
                now + (headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1));
            return;
        }

        // An Emptied Bucket Waits Its Refill, Never Drawing A 429
        if (
            HeaderOf(headers, "X-RateLimit-Remaining") == "0"
            && double.TryParse(
                HeaderOf(headers, "X-RateLimit-Reset-After"),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var seconds
            )
        )
        {
            _bucketResets[route] = now + TimeSpan.FromSeconds(seconds);
        }
    }

    private static string? HeaderOf(HttpResponseHeaders headers, string name)
    {
        return headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
    }

    private static DiscordMessage? MessageOf(JsonElement data)
    {
        // Partial Updates Without An Author Are Skipped
        if (
            !data.TryGetProperty("id", out var id)
            || !data.TryGetProperty("channel_id", out var channel)
            || !data.TryGetProperty("author", out var author)
        )
        {
            return null;
        }

        var embed =
            data.TryGetProperty("embeds", out var embeds)
            && embeds.ValueKind == JsonValueKind.Array
            && embeds.GetArrayLength() > 0
                ? EmbedOf(embeds[0])
                : null;

        // Who Is Behind It, For Mudae The Slash Command's User
        var player =
            data.TryGetProperty("interaction_metadata", out var interaction)
            && interaction.ValueKind == JsonValueKind.Object
            && interaction.TryGetProperty("user", out var user)
                ? user
                : author;
        return new DiscordMessage(
            IdOf(id),
            IdOf(channel),
            data.TryGetProperty("guild_id", out var guild) ? IdOf(guild) : null,
            IdOf(author.GetProperty("id")),
            TextOf(data, "content") ?? "",
            data.TryGetProperty("flags", out var flags) && flags.ValueKind == JsonValueKind.Number
                ? flags.GetInt32()
                : 0,
            embed,
            ButtonsOf(data),
            data.TryGetProperty("mentions", out var mentions)
            && mentions.ValueKind == JsonValueKind.Array
                ? [.. mentions.EnumerateArray().Select(mention => IdOf(mention.GetProperty("id")))]
                : [],
            Player: PlayerOf(player)
        );
    }

    private static NamedItem PlayerOf(JsonElement user)
    {
        // The Display Name People See, Else The Username
        var id = IdOf(user.GetProperty("id"));
        return new NamedItem(
            id,
            TextOf(user, "global_name") ?? TextOf(user, "username") ?? "Unknown",
            CdnUrl("avatars", id, TextOf(user, "avatar"))
        );
    }

    private static string? CdnUrl(string kind, ulong id, string? hash)
    {
        return hash is null ? null : $"https://cdn.discordapp.com/{kind}/{id}/{hash}.png?size=64";
    }

    private static MessageEmbed EmbedOf(JsonElement embed)
    {
        // Help Pages Keep Their Text In Fields, Cards Have None
        var fields = embed.TryGetProperty("fields", out var items)
            ? string.Join(
                "\n",
                items
                    .EnumerateArray()
                    .Select(field => $"{TextOf(field, "name")}\n{TextOf(field, "value")}")
            )
            : "";
        var description = string.Join(
            "\n",
            new[] { TextOf(embed, "title"), TextOf(embed, "description"), fields }.Where(part =>
                !string.IsNullOrEmpty(part)
            )
        );
        return new MessageEmbed(
            embed.TryGetProperty("author", out var author) ? TextOf(author, "name") : null,
            description.Length > 0 ? description : null,
            embed.TryGetProperty("footer", out var footer) ? TextOf(footer, "text") : null,
            embed.TryGetProperty("image", out _)
        );
    }

    private static List<MessageButton> ButtonsOf(JsonElement data)
    {
        // Buttons Sit In Rows, Each Row Holds Up To Five
        List<MessageButton> buttons = [];
        if (
            !data.TryGetProperty("components", out var rows)
            || rows.ValueKind != JsonValueKind.Array
        )
        {
            return buttons;
        }

        foreach (var row in rows.EnumerateArray())
        {
            if (
                !row.TryGetProperty("components", out var items)
                || items.ValueKind != JsonValueKind.Array
            )
            {
                continue;
            }

            foreach (var item in items.EnumerateArray())
            {
                if (
                    item.GetProperty("type").GetInt32() != 2
                    || TextOf(item, "custom_id") is not { } customId
                )
                {
                    continue;
                }

                buttons.Add(
                    new MessageButton(
                        customId,
                        item.TryGetProperty("emoji", out var emoji) ? TextOf(emoji, "name") : null,
                        item.TryGetProperty("disabled", out var disabled)
                            && disabled.ValueKind == JsonValueKind.True,
                        item.TryGetProperty("style", out var style) && style.GetInt32() == 3
                    )
                );
            }
        }

        return buttons;
    }

    private static string? TextOf(JsonElement element, string name)
    {
        return
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static ulong IdOf(JsonElement element)
    {
        return ulong.Parse(element.GetString() ?? "0", CultureInfo.InvariantCulture);
    }

    private static string NewNonce()
    {
        return (
            (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - DiscordMessage.DiscordEpoch) << 22
        ).ToString(CultureInfo.InvariantCulture);
    }

    private static HttpClient CreateHttpClient()
    {
        // HTTP/2 Pings Keep It Open, Claims Skip The Handshake
        var handler = new SocketsHttpHandler
        {
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(10),
            KeepAlivePingPolicy = HttpKeepAlivePingPolicy.Always,
            PooledConnectionIdleTimeout = TimeSpan.FromHours(1),
        };
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://discord.com/api/v10/"),
            Timeout = TimeSpan.FromSeconds(15),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        return client;
    }
    #endregion

    public void Dispose()
    {
        _http.Dispose();
        _sendLock.Dispose();
        GC.SuppressFinalize(this);
    }
}
