using LetsSnipe.Data.ViewModels.Discord;
using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Shared.Common;

public sealed partial class ChannelSelect
{
    [Parameter]
    public required string Label { get; set; }

    [Parameter]
    public required List<NamedItem> Channels { get; set; }

    [Parameter]
    public ulong? PickedId { get; set; }

    [Parameter]
    public EventCallback<NamedItem> PickedChanged { get; set; }

    private NamedItem? PickedChannel => Channels.FirstOrDefault(channel => channel.Id == PickedId);

    private static string? ChannelText(NamedItem? channel)
    {
        return channel is null ? null : $"#{channel.Name}";
    }

    private Task PickAsync(NamedItem? channel)
    {
        return channel is null ? Task.CompletedTask : PickedChanged.InvokeAsync(channel);
    }
}
