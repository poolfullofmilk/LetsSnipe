using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Shared.Common;

public sealed partial class HistoryTable<T>
{
    private const float RowHeight = 33;

    [Parameter]
    public required string Title { get; set; }

    [Parameter]
    public IReadOnlyList<T>? Items { get; set; }

    [Parameter]
    public bool Failed { get; set; }

    [Parameter]
    public required RenderFragment HeaderContent { get; set; }

    [Parameter]
    public required RenderFragment<T> RowTemplate { get; set; }

    [Parameter]
    public required string EmptyIcon { get; set; }

    [Parameter]
    public required string EmptyText { get; set; }

    private bool Loading => (Items is null && !Failed) || !RendererInfo.IsInteractive;

    private static string? StripeOf(T item, int index)
    {
        return index % 2 == 0 ? "stripe" : null;
    }
}
