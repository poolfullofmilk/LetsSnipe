using LetsSnipe.Data.Enums;
using LetsSnipe.Data.Models;
using LetsSnipe.Services.Storage;
using LetsSnipe.Web.Components.Shared.Common;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Pages;

public sealed partial class Dashboard : LiveComponent
{
    [Inject]
    public required History History { get; set; }

    private const int ShownRows = 1000;

    private static readonly TimeSpan s_retryDelay = TimeSpan.FromSeconds(15);

    private readonly CancellationTokenSource _closing = new();

    private List<Claim>? Claims { get; set; }
    private List<Activity>? Activity { get; set; }
    private bool _loading;
    private bool _loadAgain;
    private bool _failed;
    private int _rowsVersion;
    private string? _shownKey;

    private ulong? _shownGuild;

    private bool _claimsDue = true;

    private static DateTimeOffset Now => DateTimeOffset.UtcNow;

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
                : settings is { Enabled: true, Restricted: true }
                    ? (
                        "Discord refused a message, so only claims go on until you press Resume in the top right",
                        Severity.Warning
                    )
                : server.PrivateChannelId is null
                && settings is { Snipes: true, Players.Length: > 0 }
                    ? (
                        "Pick a private channel in Settings, the picked players' wishlists are read there",
                        Severity.Warning
                    )
                : !settings.Enabled
                    ? ("All set, press Start in the top right to begin", Severity.Info)
                : null;
        }
    }

    protected override async Task OnInitializedAsync()
    {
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
        var key =
            $"{StateNotice?.Text}|{Agent.Settings.Server?.ChannelId}|{_rowsVersion}|{_failed}";
        if (key == _shownKey)
        {
            return false;
        }

        _shownKey = key;
        return true;
    }

    private async Task LoadAsync()
    {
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

                var claimsDue = _claimsDue || Claims is null;
                _claimsDue = false;
                var claims = claimsDue
                    ? await History.RecentClaimsAsync(
                        guildId ?? 0,
                        ShownRows,
                        Claims?.FirstOrDefault()?.ClaimedAt,
                        _closing.Token
                    )
                    : [];
                var activity = await History.RecentActivityAsync(
                    guildId ?? 0,
                    ShownRows,
                    Activity?.FirstOrDefault()?.OccurredAt,
                    _closing.Token
                );
                _failed = false;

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
            _claimsDue = true;
            _failed = true;
            _ = RetryLaterAsync();
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task RetryLaterAsync()
    {
        await Task.Delay(s_retryDelay, _closing.Token);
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
            _closing.Cancel();
            History.Changed -= OnHistoryChanged;
            Agent.Changed -= OnServerChanged;
        }

        base.Dispose(disposing);
    }
}
