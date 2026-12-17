using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;

namespace LetsSnipe.Web.Components.Shared.Common;

public partial class CommandText
{
    [Parameter]
    public required string Text { get; set; }

    // Where The Bracketed Part Leads, Plain Text Without It
    [Parameter]
    public string? Link { get; set; }

    // Commands And Kakera Read Like Code, [Names] Link
    private IEnumerable<(string Part, bool IsCommand, bool IsLink)> Parts =>
        PartPattern()
            .Split(Text)
            .Where(part => part.Length > 0)
            .Select(part =>
                part.StartsWith('[') && part.EndsWith(']') ? (part[1..^1], false, true)
                : part.TrimEnd(')').EndsWith(" ka") ? (part.Trim('(', ')'), true, false)
                : (part, part.StartsWith('$'), false)
            );

    // An Amount's Brackets Go, Its Chip Sets It Apart
    [GeneratedRegex(@"(\$[a-z]+|\[[^\]]+\]|\(?\b\d[\d,]* ka\b\)?)", RegexOptions.IgnoreCase)]
    private static partial Regex PartPattern();
}
