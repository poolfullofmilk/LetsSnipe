using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Shared.Common;

public partial class HistoryTable<T>
{
    // A One Line Row As Drawn, Wrapped Ones Are Measured
    private const float RowHeight = 33;

    [Parameter]
    public required string Title { get; set; }

    // Null While Loading
    [Parameter]
    public IReadOnlyList<T>? Items { get; set; }

    [Parameter]
    public required RenderFragment HeaderContent { get; set; }

    [Parameter]
    public required RenderFragment<T> RowTemplate { get; set; }

    [Parameter]
    public required string EmptyIcon { get; set; }

    [Parameter]
    public required string EmptyText { get; set; }

    // Prerendered Pages Draw No Virtual Rows Until Interactive
    private bool Loading => Items is null || !RendererInfo.IsInteractive;

    private static string? StripeOf(T item, int index)
    {
        // Striped By Row, So Recycled Rows Never Flip While Scrolling
        return index % 2 == 0 ? "stripe" : null;
    }
}
