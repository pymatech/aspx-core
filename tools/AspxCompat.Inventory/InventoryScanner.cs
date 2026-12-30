using System.Text.RegularExpressions;

namespace AspxCompat.Inventory;

public sealed record InventoryLocation(string File, int Line);
public sealed record InventoryFinding(string Kind, string Name, int Count, IReadOnlyList<InventoryLocation> Locations);
public sealed record InventoryReport(string Root, int MarkupFiles, int CSharpFiles, IReadOnlyList<InventoryFinding> Findings);

public static partial class InventoryScanner
{
    [GeneratedRegex(@"<!--[\s\S]*?-->|<%--[\s\S]*?--%>|<(?<raw>script|style)\b(?<rawattrs>(?:[^>""']|""[^""]*""|'[^']*')*)>[\s\S]*?</\k<raw>\s*>|<%@\s*(?<directive>[A-Za-z]+)\b|<%(?<expression>#:|#|:|=|\$|)|<\s*(?<control>[A-Za-z][A-Za-z0-9_-]*:[A-Za-z][A-Za-z0-9_-]*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MarkupTokens();

    [GeneratedRegex(@"(?m)^[ \t]*(?:global[ \t]+)?using[ \t]+(?:[A-Za-z_][A-Za-z0-9_]*[ \t]*=[ \t]*)?(?<name>System\.Web(?:\.[A-Za-z_][A-Za-z0-9_]*)*)[ \t]*;", RegexOptions.CultureInvariant)]
    private static partial Regex SystemWebUsings();

    private static readonly HashSet<string> MarkupExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".aspx", ".ascx", ".master", ".asax" };
    private static readonly HashSet<string> ExcludedDirectories = new(StringComparer.OrdinalIgnoreCase)
        { ".git", "bin", "obj" };

    public static InventoryReport Scan(string root)
    {
        root = Path.GetFullPath(root);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException($"Application directory not found: {root}");
        var groups = new Dictionary<(string Kind, string Name), List<InventoryLocation>>();
        var markupFiles = 0;
        var csharpFiles = 0;
        var pending = new Stack<string>();
        pending.Push(root);

        void Add(string kind, string name, string file, int line)
        {
            var key = (kind, name.ToLowerInvariant());
            if (!groups.TryGetValue(key, out var locations))
                groups.Add(key, locations = []);
            locations.Add(new InventoryLocation(Path.GetRelativePath(root, file).Replace('\\', '/'), line));
        }

        while (pending.TryPop(out var directory))
        {
            foreach (var child in Directory.EnumerateDirectories(directory))
            {
                if (!ExcludedDirectories.Contains(Path.GetFileName(child)) &&
                    (File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                    pending.Push(child);
            }
            foreach (var file in Directory.EnumerateFiles(directory))
            {
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0) continue;
                var extension = Path.GetExtension(file);
                var isMarkup = MarkupExtensions.Contains(extension);
                if (!isMarkup && !extension.Equals(".cs", StringComparison.OrdinalIgnoreCase)) continue;
                if (isMarkup) markupFiles++; else csharpFiles++;
                var text = File.ReadAllText(file);
                var matches = isMarkup ? MarkupTokens().Matches(text) : SystemWebUsings().Matches(text);
                var line = 1;
                var previous = 0;
                foreach (Match match in matches)
                {
                    line += text.AsSpan(previous, match.Index - previous).Count('\n');
                    previous = match.Index;
                    if (!isMarkup)
                        Add("system-web-using", match.Groups["name"].Value, file, line);
                    else if (match.Groups["directive"].Success)
                        Add("directive", match.Groups["directive"].Value, file, line);
                    else if (match.Groups["expression"].Success)
                        Add("server-expression", "<%" + match.Groups["expression"].Value, file, line);
                    else if (match.Groups["control"].Success)
                        Add("control", match.Groups["control"].Value, file, line);
                    else if (match.Groups["raw"].Success &&
                             Regex.IsMatch(match.Groups["rawattrs"].Value, @"\brunat\s*=\s*['""]server['""]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                        Add("server-script", match.Groups["raw"].Value, file, line);
                }
            }
        }

        var findings = groups.Select(pair => new InventoryFinding(pair.Key.Kind, pair.Key.Name, pair.Value.Count,
                pair.Value.OrderBy(location => location.File, StringComparer.Ordinal).ThenBy(location => location.Line).ToArray()))
            .OrderBy(finding => finding.Kind, StringComparer.Ordinal)
            .ThenByDescending(finding => finding.Count)
            .ThenBy(finding => finding.Name, StringComparer.Ordinal)
            .ToArray();
        return new InventoryReport(root, markupFiles, csharpFiles, findings);
    }
}
