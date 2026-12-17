using LetsSnipe.Data.Enums;
using MudBlazor;

namespace LetsSnipe.Web.Theming;

public static class StatusTheme
{
    public static Color ColorOf(ActivityKind kind)
    {
        return kind switch
        {
            ActivityKind.Claim or ActivityKind.Upgrade => Color.Success,
            ActivityKind.Kakera or ActivityKind.Daily => Color.Info,
            ActivityKind.Problem => Color.Error,
            _ => Color.Default,
        };
    }

    public static string IconOf(ActivityKind kind)
    {
        return kind switch
        {
            ActivityKind.Connection => Icons.Material.Rounded.Link,
            ActivityKind.Roll => Icons.Material.Rounded.Casino,
            ActivityKind.Claim => Icons.Material.Rounded.Favorite,
            ActivityKind.Kakera => Icons.Material.Rounded.Diamond,
            ActivityKind.Daily => Icons.Material.Rounded.CalendarToday,
            ActivityKind.Upgrade => Icons.Material.Rounded.WorkspacePremium,
            ActivityKind.Divorce => Icons.Material.Rounded.HeartBroken,
            _ => Icons.Material.Rounded.Warning,
        };
    }

    public static Color ColorOf(AgentState state)
    {
        return state switch
        {
            AgentState.Connected => Color.Success,
            AgentState.MissingToken or AgentState.MissingChannel => Color.Warning,
            AgentState.TokenRejected => Color.Error,
            _ => Color.Default,
        };
    }

    public static string IconOf(AgentState state)
    {
        return state switch
        {
            AgentState.Connected => Icons.Material.Rounded.CheckCircle,
            AgentState.Paused => Icons.Material.Rounded.PauseCircle,
            AgentState.Connecting => Icons.Material.Rounded.Sync,
            AgentState.TokenRejected => Icons.Material.Rounded.Error,
            _ => Icons.Material.Rounded.Warning,
        };
    }

    public static string TextOf(AgentState state)
    {
        // Once Connected The Chip Names The Account Itself
        return state switch
        {
            AgentState.Connected => "Connected",
            AgentState.Paused => "Paused",
            AgentState.MissingToken => "No Discord Token",
            AgentState.MissingChannel => "No Channel Picked",
            AgentState.TokenRejected => "Token Refused",
            _ => "Connecting",
        };
    }

    public static string TextOf(KakeraSource source)
    {
        return source switch
        {
            KakeraSource.MkRolls => "$mk",
            KakeraSource.DailyKakera => "$dk",
            KakeraSource.Divorces => "Divorces",
            _ => "Own Cards",
        };
    }

    public static string TextOf(ClaimReason reason)
    {
        return reason switch
        {
            ClaimReason.Wish => "Wish",
            ClaimReason.Kakera => "Value",
            ClaimReason.Spite => "Their Wish",
            _ => "Best Roll",
        };
    }
}
