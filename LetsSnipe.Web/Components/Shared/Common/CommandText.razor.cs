using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Shared.Common;

public sealed partial class CommandText
{
    [Parameter]
    public required string Text { get; set; }

    [Parameter]
    public string? Link { get; set; }

    private IEnumerable<(string Part, bool IsCommand, bool IsLink)> Parts =>
        PartPattern()
            .Split(Text)
            .Where(part => part.Length > 0)
            .Select(part =>
                part.StartsWith('[') && part.EndsWith(']') ? (part[1..^1], false, Link is not null)
                : part.TrimEnd(')').EndsWith(" ka") ? (part.Trim('(', ')'), true, false)
                : (part, part.StartsWith('$'), false)
            );

    [GeneratedRegex(@"(\$[a-z]+|\[[^\]]+\]|\(?\b\d[\d,]* ka\b\)?)", RegexOptions.IgnoreCase)]
    private static partial Regex PartPattern();
}
