using LetsSnipe.Web.Components.Shared.Common;

namespace LetsSnipe.Web.Components.Shared.Status;

public partial class RunButton : LiveComponent
{
    // Check Now Comes Back A Minute After The Last $tu
    protected override TimeSpan? TickEvery => TimeSpan.FromSeconds(5);

    private bool Checking => Agent.Status.Channel?.IsChecking == true;

    private void Start()
    {
        Agent.Apply(Agent.Settings with { Enabled = true });
    }

    private void Resume()
    {
        Agent.Apply(Agent.Settings with { Restricted = false });
        Agent.CheckNow();
    }

    private void Stop()
    {
        Agent.Apply(Agent.Settings with { Enabled = false });
    }
}
