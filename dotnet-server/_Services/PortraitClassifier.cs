using System.Text.RegularExpressions;

namespace dotnet_server._Services;

// Instagram does not label tattoo subject matter. This reads the caption and the
// image alt text for a portrait of a person, not for a vertical photo.
public static partial class PortraitClassifier
{
    public static bool IsPortrait(string? caption, string? altText)
    {
        var text = $"{caption}\n{altText}".Trim();
        return text.Length > 0 && PortraitPattern().IsMatch(text);
    }

    [GeneratedRegex(
        @"\bportraits?\b|\brealism\b|\blikeness(?:es)?\b|\bheadshots?\b|\bfaces?\b|may be an image of(?:(?!\btext\b).){0,48}\b(?:person|people|man|woman|face|child|boy|girl|human)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PortraitPattern();
}
