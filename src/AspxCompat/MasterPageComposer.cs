using System.Text;
using System.Text.RegularExpressions;

namespace AspxCompat;

internal sealed record SourceFragment(string Path, string Source, int Start, int Length);
internal sealed record MasterDefinition(string Path, string ClassName, string CodeFile, bool AutoEventWireup, List<string> Placeholders);

internal sealed class ComposedMarkup
{
    private readonly StringBuilder text = new();
    private readonly List<(int Offset, SourceFragment Fragment)> fragments = [];

    public string Text => text.ToString();
    public string? MasterPath { get; set; }
    public MasterDefinition? Master { get; set; }

    public void Append(SourceFragment fragment)
    {
        if (fragment.Length == 0 && fragments.Count > 0) return;
        fragments.Add((text.Length, fragment));
        text.Append(fragment.Source, fragment.Start, fragment.Length);
    }

    public InvalidOperationException Error(int offset, string message)
    {
        var (start, fragment) = fragments.Last(f => f.Offset <= offset);
        var position = fragment.Start + Math.Min(offset - start, fragment.Length);
        return MasterPageComposer.Error(fragment.Path, fragment.Source, position, message);
    }

    public (string Path, int Line) Locate(int offset)
    {
        var (start, fragment) = fragments.Last(f => f.Offset <= offset);
        var position = fragment.Start + Math.Min(offset - start, fragment.Length);
        return (fragment.Path, 1 + fragment.Source.AsSpan(0, position).Count('\n'));
    }

    public bool IsMasterSource(int offset) =>
        MasterPath != null && string.Equals(fragments.Last(f => f.Offset <= offset).Fragment.Path, MasterPath,
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}

internal static class MasterPageComposer
{
    internal static InvalidOperationException Error(string path, string source, int position, string message) =>
        new($"{path}({1 + source.AsSpan(0, position).Count('\n')}): {message}");

    public static ComposedMarkup Compose(string page, string pagePath, AspxCompatibilityOptions options)
    {
        var tokens = Tokens(page, pagePath);
        var directive = tokens.FirstOrDefault(t => t.Value.StartsWith("<%@", StringComparison.Ordinal) &&
            t.Value[3..^2].TrimStart().StartsWith("Page ", StringComparison.OrdinalIgnoreCase));
        if (directive == null)
            return Single(pagePath, page);
        var pageDirective = directive.Value[3..^2].Trim();
        var pageAttributes = MarkupSyntax.Attributes(pageDirective[5..],
            message => throw Error(pagePath, page, directive.Index, message));
        if (!pageAttributes.TryGetValue("MasterPageFile", out var masterFile))
            return Single(pagePath, page);

        var root = options.ApplicationRoot ?? Path.GetDirectoryName(pagePath)!;
        var isAppRelative = masterFile.StartsWith("~/", StringComparison.Ordinal);
        if (isAppRelative && options.ApplicationRoot == null)
            throw Error(pagePath, page, directive.Index, "SetApplicationRoot is required for application-relative master paths.");
        var relativeFile = isAppRelative ? masterFile[2..] : masterFile;
        if (string.IsNullOrWhiteSpace(relativeFile) || Path.IsPathRooted(relativeFile) ||
            relativeFile.Contains('\\') || relativeFile.Contains('?') || relativeFile.Contains('#') ||
            !relativeFile.EndsWith(".master", StringComparison.OrdinalIgnoreCase))
            throw Error(pagePath, page, directive.Index, "MasterPageFile must be a relative .master path.");
        var masterPath = Path.GetFullPath(relativeFile, isAppRelative ? root : Path.GetDirectoryName(pagePath)!);
        var relativeToRoot = Path.GetRelativePath(root, masterPath);
        if (relativeToRoot == ".." || relativeToRoot.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            Path.IsPathRooted(relativeToRoot))
            throw Error(pagePath, page, directive.Index, "MasterPageFile must be within the application root.");
        var master = File.ReadAllText(masterPath);

        var contents = ReadContents(page, pagePath, tokens, directive);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var placeholders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new ComposedMarkup { MasterPath = masterPath };
        result.Append(new SourceFragment(pagePath, page, directive.Index, directive.Length));
        var masterTokens = Tokens(master, masterPath);
        var offset = 0;
        var foundDirective = false;
        for (var i = 0; i < masterTokens.Count; i++)
        {
            var token = masterTokens[i];
            if (token.Value.StartsWith("<%@", StringComparison.Ordinal))
            {
                var directiveText = token.Value[3..^2].Trim();
                if (foundDirective || !directiveText.StartsWith("Master ", StringComparison.OrdinalIgnoreCase))
                    throw Error(masterPath, master, token.Index, "Exactly one Master directive is supported.");
                var attrs = MarkupSyntax.Attributes(directiveText[7..], message => throw Error(masterPath, master, token.Index, message));
                CheckAttributes(attrs, masterPath, master, token.Index, "Language", "CodeBehind", "CodeFile", "Inherits", "AutoEventWireup");
                if (attrs.TryGetValue("Language", out var language) && !language.Equals("C#", StringComparison.OrdinalIgnoreCase))
                    throw Error(masterPath, master, token.Index, "Only C# master pages are supported.");
                if (attrs.ContainsKey("CodeBehind") && attrs.ContainsKey("CodeFile"))
                    throw Error(masterPath, master, token.Index, "Specify only one of CodeFile and CodeBehind.");
                var masterClass = attrs.GetValueOrDefault("Inherits");
                var masterCode = attrs.GetValueOrDefault("CodeBehind") ?? attrs.GetValueOrDefault("CodeFile");
                var autoWire = true;
                if (attrs.TryGetValue("AutoEventWireup", out var autoWireValue) && !bool.TryParse(autoWireValue, out autoWire))
                    throw Error(masterPath, master, token.Index, "AutoEventWireup must be true or false.");
                if (masterClass != null || masterCode != null)
                {
                    if (string.IsNullOrWhiteSpace(masterClass) || masterClass.Split('.').Any(part => !Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(part)))
                        throw Error(masterPath, master, token.Index, "Inherits must be a C# qualified type name.");
                    if (string.IsNullOrWhiteSpace(masterCode) || Path.GetFileName(masterCode) != masterCode || !masterCode.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                        throw Error(masterPath, master, token.Index, "CodeFile or CodeBehind must name a C# file in the master page directory.");
                    result.Master = new MasterDefinition(masterPath, masterClass, masterCode, autoWire, []);
                }
                foundDirective = true;
                result.Append(new SourceFragment(masterPath, master, offset, token.Index - offset));
                offset = token.Index + token.Length;
                continue;
            }
            var tag = MarkupSyntax.Tag().Match(token.Value);
            if (!tag.Success) continue;
            var name = tag.Groups["name"].Value;
            var isEnd = tag.Groups["end"].Success;
            if (!isEnd && options.Substitutes.ContainsKey(name))
            {
                // The substitute owns its child markup.
                if (!tag.Groups["self"].Success)
                    i = FindClosing(masterTokens, i + 1, name, masterPath, master, token.Index);
                continue;
            }
            if (!isEnd && name.Equals("asp:ContentPlaceHolder", StringComparison.OrdinalIgnoreCase))
            {
                var attrs = MarkupSyntax.Attributes(tag.Groups["attrs"].Value, message => throw Error(masterPath, master, token.Index, message));
                CheckAttributes(attrs, masterPath, master, token.Index, "ID", "runat");
                RequireServer(attrs, masterPath, master, token.Index);
                var id = Required(attrs, "ID", masterPath, master, token.Index);
                if (result.Master != null && !Microsoft.CodeAnalysis.CSharp.SyntaxFacts.IsValidIdentifier(id))
                    throw Error(masterPath, master, token.Index, $"Content placeholder ID '{id}' must be a C# identifier.");
                if (!placeholders.Add(id))
                    throw Error(masterPath, master, token.Index, $"Duplicate content placeholder '{id}'.");
                result.Master?.Placeholders.Add(id);
                var end = token.Index + token.Length;
                var defaultStart = end;
                // The placeholder tags stay around the content so it remains a naming container.
                result.Append(new SourceFragment(masterPath, master, offset, token.Index - offset));
                if (!tag.Groups["self"].Success)
                {
                    var closing = FindClosing(masterTokens, i + 1, "asp:ContentPlaceHolder", masterPath, master, token.Index);
                    ValidateMasterContent(masterTokens, i + 1, closing, masterPath, master, options, result.Master != null);
                    end = masterTokens[closing].Index + masterTokens[closing].Length;
                    var defaultLength = masterTokens[closing].Index - defaultStart;
                    result.Append(new SourceFragment(masterPath, master, token.Index, token.Length));
                    result.Append(contents.TryGetValue(id, out var content) ? content : new SourceFragment(masterPath, master, defaultStart, defaultLength));
                    result.Append(new SourceFragment(masterPath, master, masterTokens[closing].Index, masterTokens[closing].Length));
                    i = closing;
                }
                else
                {
                    var open = token.Value[..^2].TrimEnd() + ">";
                    result.Append(Generated(masterPath, master, token.Index, open));
                    if (contents.TryGetValue(id, out var content)) result.Append(content);
                    result.Append(Generated(masterPath, master, token.Index, "</asp:ContentPlaceHolder>"));
                }
                if (contents.ContainsKey(id)) used.Add(id);
                offset = end;
            }
            else
                ValidateMasterTag(tag, masterPath, master, token.Index, options, result.Master != null);
        }
        if (!foundDirective)
            throw Error(masterPath, master, 0, "A Master directive is required.");
        result.Append(new SourceFragment(masterPath, master, offset, master.Length - offset));
        foreach (var (id, content) in contents)
            if (!used.Contains(id))
                throw Error(pagePath, page, content.Start, $"No content placeholder named '{id}' exists in the master page.");
        return result;
    }

    // Text that is not in the file, reported at the line of the tag it completes.
    private static SourceFragment Generated(string path, string source, int position, string text)
    {
        var lines = new string('\n', source.AsSpan(0, position).Count('\n'));
        return new SourceFragment(path, lines + text, lines.Length, text.Length);
    }

    private static Dictionary<string, SourceFragment> ReadContents(string page, string path, List<Match> tokens, Match directive)
    {
        var contents = new Dictionary<string, SourceFragment>(StringComparer.OrdinalIgnoreCase);
        var offset = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (!string.IsNullOrWhiteSpace(page[offset..token.Index]))
                throw Error(path, page, offset, "Only Content controls are allowed outside a master page.");
            if (token == directive || token.Value.StartsWith("<%--", StringComparison.Ordinal) && token.Value.EndsWith("--%>", StringComparison.Ordinal))
            {
                offset = token.Index + token.Length;
                continue;
            }
            var tag = MarkupSyntax.Tag().Match(token.Value);
            if (!tag.Success || tag.Groups["end"].Success ||
                !tag.Groups["name"].Value.Equals("asp:Content", StringComparison.OrdinalIgnoreCase))
                throw Error(path, page, token.Index, "Only Content controls are allowed outside a master page.");
            var attrs = MarkupSyntax.Attributes(tag.Groups["attrs"].Value, message => throw Error(path, page, token.Index, message));
            CheckAttributes(attrs, path, page, token.Index, "ID", "ContentPlaceHolderID", "runat");
            RequireServer(attrs, path, page, token.Index);
            var id = Required(attrs, "ContentPlaceHolderID", path, page, token.Index);
            var start = token.Index + token.Length;
            var end = start;
            if (!tag.Groups["self"].Success)
            {
                var closing = FindClosing(tokens, i + 1, "asp:Content", path, page, token.Index);
                end = tokens[closing].Index;
                offset = end + tokens[closing].Length;
                i = closing;
            }
            else offset = start;
            if (!contents.TryAdd(id, new SourceFragment(path, page, start, end - start)))
                throw Error(path, page, token.Index, $"Duplicate content for placeholder '{id}'.");
        }
        if (!string.IsNullOrWhiteSpace(page[offset..]))
            throw Error(path, page, offset, "Only Content controls are allowed outside a master page.");
        return contents;
    }

    private static List<Match> Tokens(string source, string path)
    {
        var matches = MarkupSyntax.Tokens().Matches(source);
        var tokens = new List<Match>();
        for (var i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            tokens.Add(match);
            var tag = MarkupSyntax.Tag().Match(match.Value);
            if (!tag.Success || tag.Groups["end"].Success || tag.Groups["self"].Success ||
                MarkupSyntax.HasRunAt(tag.Groups["attrs"].Value)) continue;
            var name = tag.Groups["name"].Value;
            if (!name.Equals("script", StringComparison.OrdinalIgnoreCase) && !name.Equals("style", StringComparison.OrdinalIgnoreCase)) continue;
            var close = source.IndexOf($"</{name}>", match.Index + match.Length, StringComparison.OrdinalIgnoreCase);
            if (close < 0) throw Error(path, source, match.Index, $"Unterminated '{name}' element.");
            var end = close + name.Length + 3;
            while (i + 1 < matches.Count && matches[i + 1].Index < end) i++;
        }
        return tokens;
    }

    private static int FindClosing(List<Match> tokens, int start, string name, string path, string source, int position)
    {
        for (var i = start; i < tokens.Count; i++)
        {
            var tag = MarkupSyntax.Tag().Match(tokens[i].Value);
            if (!tag.Success || !tag.Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (!tag.Groups["end"].Success)
                throw Error(path, source, tokens[i].Index, $"Nested '{name}' elements are not supported.");
            return i;
        }
        throw Error(path, source, position, $"Missing closing tag for '{name}'.");
    }

    private static void ValidateMasterContent(List<Match> tokens, int start, int end, string path, string source, AspxCompatibilityOptions options, bool hasMasterClass)
    {
        for (var i = start; i < end; i++)
        {
            var tag = MarkupSyntax.Tag().Match(tokens[i].Value);
            if (!tag.Success) continue;
            var name = tag.Groups["name"].Value;
            if (options.Substitutes.ContainsKey(name))
            {
                if (!tag.Groups["end"].Success && !tag.Groups["self"].Success)
                    i = FindClosing(tokens, i + 1, name, path, source, tokens[i].Index);
                continue;
            }
            ValidateMasterTag(tag, path, source, tokens[i].Index, options, hasMasterClass);
        }
    }

    private static void ValidateMasterTag(Match tag, string path, string source, int position, AspxCompatibilityOptions options, bool hasMasterClass)
    {
        var name = tag.Groups["name"].Value;
        if (name.Equals("asp:PlaceHolder", StringComparison.OrdinalIgnoreCase) ||
            name.Contains(':') && hasMasterClass && options.Controls.ContainsKey(name))
            return;
        if (name.Contains(':') || MarkupSyntax.HasRunAt(tag.Groups["attrs"].Value) &&
            !new[] { "form", "head", "a" }.Contains(name, StringComparer.OrdinalIgnoreCase))
            throw Error(path, source, position, $"Master page server control '{name}' is not supported.");
    }

    private static void CheckAttributes(Dictionary<string, string> attrs, string path, string source, int position, params string[] allowed)
    {
        foreach (var key in attrs.Keys)
            if (!allowed.Contains(key, StringComparer.OrdinalIgnoreCase))
                throw Error(path, source, position, $"Unsupported attribute '{key}'.");
    }

    private static string Required(Dictionary<string, string> attrs, string name, string path, string source, int position) =>
        attrs.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw Error(path, source, position, $"Missing required attribute '{name}'.");

    private static void RequireServer(Dictionary<string, string> attrs, string path, string source, int position)
    {
        if (!attrs.TryGetValue("runat", out var value) || !value.Equals("server", StringComparison.OrdinalIgnoreCase))
            throw Error(path, source, position, "runat=\"server\" is required.");
    }

    private static ComposedMarkup Single(string path, string source)
    {
        var result = new ComposedMarkup();
        result.Append(new SourceFragment(path, source, 0, source.Length));
        return result;
    }
}
