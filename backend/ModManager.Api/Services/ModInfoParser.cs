using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ModManager.Api.Services;

public sealed record ParsedModInfo(
    string? Name,
    string? Version,
    string? Author,
    string? Description);

public static class ModInfoParser
{
    public static ParsedModInfo Parse(string modInfoPath)
    {
        if (!File.Exists(modInfoPath))
            return new ParsedModInfo(null, null, null, null);

        try
        {
            var doc = XDocument.Load(modInfoPath);
            var root = doc.Root;
            if (root is null)
                return ParseFallback(File.ReadAllText(modInfoPath));

            return new ParsedModInfo(
                ReadElement(root, "Name"),
                ReadElement(root, "Version"),
                ReadElement(root, "Author"),
                ReadElement(root, "Description"));
        }
        catch
        {
            return ParseFallback(File.ReadAllText(modInfoPath));
        }
    }

    private static ParsedModInfo ParseFallback(string xml)
    {
        return new ParsedModInfo(
            ReadAttribute(xml, "Name"),
            ReadAttribute(xml, "Version"),
            ReadAttribute(xml, "Author"),
            ReadAttribute(xml, "Description"));
    }

    private static string? ReadElement(XElement root, string name)
    {
        var element = root.Elements().FirstOrDefault(e =>
            e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));

        if (element is null)
            return null;

        return element.Attribute("value")?.Value
            ?? element.Attribute("Value")?.Value
            ?? (string.IsNullOrWhiteSpace(element.Value) ? null : element.Value.Trim());
    }

    private static string? ReadAttribute(string xml, string name)
    {
        var pattern = $@"<{name}\s+[^>]*value\s*=\s*""([^""]*)""";
        var match = Regex.Match(xml, pattern, RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : null;
    }
}
