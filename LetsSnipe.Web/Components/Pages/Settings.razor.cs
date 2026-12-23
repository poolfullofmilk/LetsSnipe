using LetsShared.Look.Components;
using LetsSnipe.Data.Enums;
using LetsSnipe.Data.ViewModels.Discord;
using LetsSnipe.Services.Storage;
using LetsSnipe.Web.Components.Shared.Common;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace LetsSnipe.Web.Components.Pages;

public partial class Settings : LiveComponent
{
    [Inject]
    public required ISnackbar Snackbar { get; set; }

    private static readonly Dictionary<string, string> s_rollDescriptions = new()
    {
        ["$wa"] = "Anime Waifus",
        ["$ha"] = "Anime Husbandos",
        ["$ma"] = "Anime, Both",
        ["$wg"] = "Game Waifus",
        ["$hg"] = "Game Husbandos",
        ["$mg"] = "Game, Both",
        ["$w"] = "All Waifus",
        ["$h"] = "All Husbandos",
        ["$m"] = "Everyone",
    };

    private static readonly SegmentedButtonOption<PlayMode>[] s_playModes =
    [
        new(PlayMode.Solo, "Solo"),
        new(PlayMode.LayLow, "Lay Low"),
    ];

    private static readonly SegmentedButtonOption<RollMode>[] s_rollModes =
    [
        new(RollMode.First, "Early"),
        new(RollMode.Last, "Late"),
        new(RollMode.Random, "Any"),
    ];

    private static readonly Func<IReadOnlyList<string?>?, string?> s_pickedText = picked =>
        picked switch
        {
            null or [] => "",
            [{ } only] => only,
            _ => $"{picked.Count} Selected",
        };

    private List<NamedItem> _guilds = [];
    private List<NamedItem> _players = [];
    private List<NamedItem> _channels = [];
    private string? _tokenDraft;
    private bool _signingIn;

    private NamedItem? SelectedGuild =>
        _guilds.FirstOrDefault(guild => guild.Id == Agent.Settings.Server?.GuildId);

    private bool PastesToken
    {
        get => field || !Agent.HasToken;
        set;
    }

    private IReadOnlyCollection<NamedItem> PickedPlayers =>
        [.. _players.Where(player => Agent.Settings.Players?.Contains(player.Id) == true)];

    private IReadOnlyCollection<string> PickedRolls => [.. Agent.Settings.Rolls];

    private EventCallback<IReadOnlyCollection<NamedItem>> PlayersChanged =>
        EventCallback.Factory.Create<IReadOnlyCollection<NamedItem>>(this, SetPlayers);

    private EventCallback<IReadOnlyCollection<string>> RollsChanged =>
        EventCallback.Factory.Create<IReadOnlyCollection<string>>(this, SetRollCommands);

    private string[] ModeLines =>
        Agent.Settings.Solo
            ?
            [
                "For a server where only you play",
                "Rolls every hour and takes the best card of every claim",
                "Sleeps from about 1:00 to 7:00",
            ]
            :
            [
                "For a server where others play too",
                "Rolls in a quarter of the hours and takes your best card",
                "Sleeps from about midnight to 8:00",
                Agent.Settings.Snipes
                    ? $"Takes at most {UserSettings.LayLowSteals} cards a day from others"
                    : "Never touches what others roll",
            ];

    protected override object? RedrawKey =>
        (Agent.Settings.Mode, Agent.Settings.ClaimFromOthers, Agent.HasToken);

    protected override async Task OnInitializedAsync()
    {
        _guilds = [.. Agent.KnownGuilds];
        _players = Agent.KnownPlayers;
        if (Agent.Settings.Server is { } server)
        {
            if (_guilds.All(guild => guild.Id != server.GuildId))
            {
                _guilds.Add(new NamedItem(server.GuildId, server.GuildName, server.GuildIconUrl));
            }

            _channels = Agent.KnownChannels(server.GuildId) is { Count: > 0 } known
                ? known
                :
                [
                    new NamedItem(server.ChannelId, server.ChannelName),
                    .. server.PrivateChannelId is { } privateId
                        ? new[] { new NamedItem(privateId, server.PrivateChannelName ?? "") }
                        : [],
                ];
        }

        if (!RendererInfo.IsInteractive)
        {
            return;
        }

        await LoadServersAsync();
        _players = await Agent.PlayersAsync(CancellationToken.None);
    }

    private static string? NameOf(NamedItem? item)
    {
        return item?.Name;
    }

    private async Task LoadServersAsync()
    {
        if (!Agent.HasToken)
        {
            return;
        }

        try
        {
            _guilds = await Agent.GuildsAsync(CancellationToken.None);

            if (
                Agent.Settings.Server is { } server
                && _guilds.Any(guild => guild.Id == server.GuildId)
            )
            {
                _channels = await Agent.TextChannelsAsync(server.GuildId, CancellationToken.None);
            }
        }
        catch (Exception exception)
            when (exception
                    is HttpRequestException
                        or UnauthorizedAccessException
                        or TaskCanceledException
            )
        {
            Snackbar.Add("Unable to load your Discord servers right now", Severity.Warning);
        }
    }

    private async Task SignInAsync(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        _signingIn = true;
        _tokenDraft = token;
        try
        {
            var (account, kept) = await Agent.SignInAsync(token, CancellationToken.None);
            if (!kept)
            {
                Snackbar.Add(
                    account is null
                        ? "Discord refused that token"
                        : $"Only your own account may sign in, not {account.Name}",
                    Severity.Warning
                );
                return;
            }

            PastesToken = false;
            Snackbar.Add($"Signed in as {account!.Name}", Severity.Success);
            await LoadServersAsync();
        }
        catch (Exception exception)
            when (exception is HttpRequestException or TaskCanceledException)
        {
            Snackbar.Add("Unable to reach Discord right now", Severity.Warning);
        }
        finally
        {
            _signingIn = false;
            _tokenDraft = null;
        }
    }

    private async Task ApplyAsync(UserSettings settings)
    {
        Agent.Apply(settings);
        _players = await Agent.PlayersAsync(CancellationToken.None);
    }

    private async Task SetGuildAsync(NamedItem? guild)
    {
        if (guild is null || guild.Id == Agent.Settings.Server?.GuildId)
        {
            return;
        }

        List<NamedItem> channels;
        try
        {
            channels = await Agent.TextChannelsAsync(guild.Id, CancellationToken.None);
        }
        catch (Exception exception)
            when (exception
                    is HttpRequestException
                        or UnauthorizedAccessException
                        or TaskCanceledException
            )
        {
            Snackbar.Add(
                $"Unable to load the channels of {guild.Name} right now",
                Severity.Warning
            );
            return;
        }

        var channel = channels.FirstOrDefault(item =>
            item.Name.Contains("mudae", StringComparison.OrdinalIgnoreCase)
            || item.Name.Contains("waifu", StringComparison.OrdinalIgnoreCase)
        ) ?? channels.FirstOrDefault();
        if (channel is null)
        {
            Snackbar.Add($"{guild.Name} has no text channel to play in", Severity.Warning);
            return;
        }

        _channels = channels;
        Agent.Apply(
            Agent.Settings with
            {
                Server = new ServerChannel(
                    guild.Id,
                    guild.Name,
                    guild.IconUrl,
                    channel.Id,
                    channel.Name
                ),
                Players = null,
                ClaimFromOthers = false,
            }
        );
        _players = await Agent.PlayersAsync(CancellationToken.None);
    }

    private void SetChannel(NamedItem channel, bool isPrivate)
    {
        if (Agent.Settings.Server is not { } server)
        {
            return;
        }

        Agent.Apply(
            Agent.Settings with
            {
                Server = isPrivate
                    ? server with
                    {
                        PrivateChannelId = channel.Id,
                        PrivateChannelName = channel.Name,
                    }
                    : server with
                    {
                        ChannelId = channel.Id,
                        ChannelName = channel.Name,
                    },
            }
        );
    }

    private void SetRollCommands(IReadOnlyCollection<string> commands)
    {
        if (commands.Count == 0)
        {
            Snackbar.Add("Keep at least one roll command", Severity.Warning);
            return;
        }

        Agent.Apply(Agent.Settings with { RollCommands = [.. commands] });
    }

    private void SetPlayers(IReadOnlyCollection<NamedItem> picked)
    {
        Agent.Apply(Agent.Settings with { Players = [.. picked.Select(player => player.Id)] });
    }
}
