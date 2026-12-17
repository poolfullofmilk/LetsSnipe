using LetsSnipe.Services.Mudae;
using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Shared.Common;

public abstract class LiveComponent : ComponentBase, IDisposable
{
    [Inject]
    public required MudaeAgent Agent { get; set; }

    private PeriodicTimer? _ticker;
    private object? _drawnKey;
    private int _queued;

    // Countdowns Redraw On This Beat, The Rest On Agent Changes
    protected virtual TimeSpan? TickEvery => null;

    // Set, Agent Changes Redraw Only When This Changes
    protected virtual object? RedrawKey => null;

    protected override void OnInitialized()
    {
        _drawnKey = RedrawKey;
        Agent.Changed += OnAgentChanged;
        if (TickEvery is { } beat && RendererInfo.IsInteractive)
        {
            _ticker = new PeriodicTimer(beat);
            _ = TickAsync(_ticker);
        }
    }

    private async Task TickAsync(PeriodicTimer ticker)
    {
        while (await ticker.WaitForNextTickAsync())
        {
            await InvokeAsync(StateHasChanged);
        }
    }

    private void OnAgentChanged()
    {
        // A Burst Of Changes Queues One Redraw, Never One Each
        if (Interlocked.Exchange(ref _queued, 1) == 1)
        {
            return;
        }

        _ = InvokeAsync(() =>
        {
            Volatile.Write(ref _queued, 0);
            var key = RedrawKey;
            if (key is null || !Equals(key, _drawnKey))
            {
                _drawnKey = key;
                StateHasChanged();
            }
        });
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            Agent.Changed -= OnAgentChanged;
            _ticker?.Dispose();
        }
    }
}
