using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Models;
using LetsSnipe.Services.Storage;
using LetsSnipe.Web.Components.Shared.Common;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Pages;

public partial class Dashboard : LiveComponent
{
    [Inject]
    public required History History { get; set; }

    // Ponytail: Newest Thousand Each, Virtualized, Older Rows Stay Stored
    private const int ShownRows = 1000;

    // A Failed Load Tries Again After This
    private static readonly TimeSpan s_retryDelay = TimeSpan.FromSeconds(15);

    private List<Claim>? Claims { get; set; }
    private List<Activity>? Activity { get; set; }
    private bool _loading;
    private bool _loadAgain;
    private int _rowsVersion;
    private string? _shownKey;

    // Whose Rows These Are, Another Server Starts Over
    private ulong? _shownGuild;

    // Claims Read Again Only Once One Was Saved
    private bool _claimsDue = true;

    // Rows Show When They Happened, Today Without The Day
    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

    // What Stops The Agent, Said Once Above Everything
    private (string Text, Severity Severity)? StateNotice
    {
        get
        {
            var settings = Agent.Settings;
            var server = settings.Server;
            return Agent.Status.State == AgentState.TokenRejected
                    ? (
                        "Discord refused the token or asked to verify the account, paste it again in Settings once that is sorted",
                        Severity.Error
                    )
                : !Agent.HasToken
                    ? ("Paste your Discord token in Settings to start", Severity.Warning)
                : server is null
                    ? ("Pick your server and Mudae's channel in Settings", Severity.Warning)
                : server.PrivateChannelId is null
                && settings is { Snipes: true, Players.Length: > 0 }
                    ? (
                        "Pick a private channel in Settings, the picked players' wishlists are read there",
                        Severity.Warning
                    )
                : settings.Restricted
                    ? (
                        "Discord refused a message, so only claims go on until you press Resume in the top right",
                        Severity.Warning
                    )
                : !settings.Enabled
                    ? ("All set, press Start in the top right to begin", Severity.Info)
                : null;
        }
    }

    protected override async Task OnInitializedAsync()
    {
        // Prerendered Tables Draw No Rows, Only The Live Page Reads
        if (!RendererInfo.IsInteractive)
        {
            return;
        }

        History.Changed += OnHistoryChanged;
        Agent.Changed += OnServerChanged;
        await LoadAsync();
    }

    protected override bool ShouldRender()
    {
        // Only Its Notice, Servers And Rows, The Cards Redraw Themselves
        var key = $"{StateNotice?.Text}|{Agent.Settings.Server?.ChannelId}|{_rowsVersion}";
        if (key == _shownKey)
        {
            return false;
        }

        _shownKey = key;
        return true;
    }

    private async Task LoadAsync()
    {
        // One Load At A Time, Changes Meanwhile Load Once More
        if (_loading)
        {
            _loadAgain = true;
            return;
        }

        _loading = true;
        try
        {
            do
            {
                // Another Server's Rows Go At Once
                _loadAgain = false;
                var guildId = Agent.Settings.Server?.GuildId;
                if (guildId != _shownGuild)
                {
                    _shownGuild = guildId;
                    Claims = null;
                    Activity = null;
                    _rowsVersion++;
                    StateHasChanged();
                }

                // Only Rows Newer Than The Shown Ones, Put On Top
                var claimsDue = _claimsDue || Claims is null;
                _claimsDue = false;
                var claims = claimsDue
                    ? await History.RecentClaimsAsync(
                        guildId ?? 0,
                        ShownRows,
                        Claims?.FirstOrDefault()?.ClaimedAt,
                        CancellationToken.None
                    )
                    : [];
                var activity = await History.RecentActivityAsync(
                    guildId ?? 0,
                    ShownRows,
                    Activity?.FirstOrDefault()?.OccurredAt,
                    CancellationToken.None
                );

                // Picked Another Server Meanwhile, So Read That One
                if (guildId != Agent.Settings.Server?.GuildId)
                {
                    _loadAgain = true;
                    continue;
                }

                if (Claims is null || Activity is null || claims.Count + activity.Count > 0)
                {
                    Claims = [.. claims, .. (Claims ?? []).Take(ShownRows - claims.Count)];
                    Activity = [.. activity, .. (Activity ?? []).Take(ShownRows - activity.Count)];
                    _rowsVersion++;
                }
            } while (_loadAgain);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A Slow Database Keeps The Spinner, Then Tries Again
            _claimsDue = true;
            _ = RetryLaterAsync();
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task RetryLaterAsync()
    {
        await Task.Delay(s_retryDelay);
        OnHistoryChanged(true);
    }

    private void OnServerChanged()
    {
        if (Agent.Settings.Server?.GuildId != _shownGuild)
        {
            OnHistoryChanged(true);
        }
    }

    private void OnHistoryChanged(bool claim)
    {
        // Claims Are Read Only When One Came, Activity Always
        _ = InvokeAsync(async () =>
        {
            _claimsDue |= claim;
            await LoadAsync();
            StateHasChanged();
        });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            History.Changed -= OnHistoryChanged;
            Agent.Changed -= OnServerChanged;
        }

        base.Dispose(disposing);
    }
}
