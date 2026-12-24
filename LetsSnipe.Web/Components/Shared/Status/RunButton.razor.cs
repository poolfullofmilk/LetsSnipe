using LetsSnipe.Web.Components.Shared.Common;

namespace LetsSnipe.Web.Components.Shared.Status;

public sealed partial class RunButton : LiveComponent
{
    protected override TimeSpan? TickEvery => TimeSpan.FromSeconds(5);

    private bool Checking => Agent.Status.Channel?.IsChecking == true;

    private bool CheckDisabled => !Checking && !Agent.CanCheck;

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
