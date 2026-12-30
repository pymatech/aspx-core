using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace AspxCompat;

internal sealed record ControlDefinition(string Id, Type Type, string Text, string CssClass, string? ClickHandler, bool IsMaster);
internal abstract record PagePart;
internal sealed record LiteralPart(string Text) : PagePart;
internal sealed record FormStartPart(string Id) : PagePart;
internal sealed record FormEndPart : PagePart;
internal sealed record ControlPart(ControlDefinition Control) : PagePart;
internal sealed record ExpressionPart(int Index, string Code, bool Encode, bool IsMaster, string Path, int Line) : PagePart;
internal sealed record ApplicationRootPart : PagePart;
internal sealed record TitlePart(string Fallback) : PagePart;
internal sealed record SubstitutePart(MarkupElement Element) : PagePart;
internal sealed record ParsedPage(string ClassName, string CodeFile, bool AutoEventWireup, string Title, IReadOnlyList<PagePart> Parts, IReadOnlyList<ControlDefinition> Controls, bool HasMaster, MasterDefinition? Master);

internal static class MarkupParser
{
    public static ParsedPage Parse(ComposedMarkup document, AspxCompatibilityOptions options)
    {
        var markup = document.Text;
        var parts = new List<PagePart>();
        var controls = new List<ControlDefinition>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (document.Master != null)
            ids.UnionWith(document.Master.Placeholders);
        string? className = null, codeFile = null;
        bool autoWire = true, inForm = false, sawForm = false;
        var offset = 0;
        var tokens = MarkupSyntax.Tokens().Matches(markup);
        var title = "";
        var openElements = new Stack<string>();
        var expressions = 0;
        var sawHeadTitle = false;

        void Fail(int position, string message)
        {
            throw document.Error(position, message);
        }

        Dictionary<string, string> Attributes(string source, int position)
        {
            return MarkupSyntax.Attributes(source, message => Fail(position, message));
        }

        void CheckAttributes(Dictionary<string, string> attributes, int position, params string[] allowed)
        {
            foreach (var key in attributes.Keys)
                if (!allowed.Contains(key, StringComparer.OrdinalIgnoreCase))
                    Fail(position, $"Unsupported attribute '{key}'.");
        }

        void AddText(string literal, int position)
        {
            if (literal.Contains("<%", StringComparison.Ordinal))
                Fail(position, "Unterminated server expression or directive.");
            if (literal.Length > 0) parts.Add(new LiteralPart(literal));
        }

        // Literal markup may still contain server comments and output expressions.
        void AddLiteral(string literal, int position)
        {
            var start = 0;
            foreach (Match block in MarkupSyntax.ServerBlocks().Matches(literal))
            {
                AddText(literal[start..block.Index], position + start);
                start = block.Index + block.Length;
                var value = block.Value;
                if (value.StartsWith("<%--", StringComparison.Ordinal))
                {
                    if (!value.EndsWith("--%>", StringComparison.Ordinal))
                        Fail(position + block.Index, "Unterminated server comment.");
                    continue;
                }
                if (value[2] is not ('=' or ':'))
                    Fail(position + block.Index, "Server code blocks, data binding, resource expressions, and nested directives are not supported.");
                var code = value[3..^2].Trim().TrimEnd(';');
                if (code.Length == 0)
                    Fail(position + block.Index, "Empty server expression.");
                var (path, line) = document.Locate(position + block.Index);
                parts.Add(new ExpressionPart(expressions++, code, value[2] == ':', document.IsMasterSource(position + block.Index), path, line));
            }
            AddText(literal[start..], position + start);
        }

        void CheckLiteral(string literal, int position)
        {
            if (Regex.IsMatch(literal, @"<\s*/?\s*[A-Za-z][A-Za-z0-9_-]*:[A-Za-z]", RegexOptions.CultureInvariant) ||
                Regex.IsMatch(literal, @"<\s*[A-Za-z][^>]*\brunat\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                Fail(position, "Unterminated server control tag.");
        }

        string Required(Dictionary<string, string> attributes, string name, int position)
        {
            if (!attributes.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
            {
                Fail(position, $"Missing required attribute '{name}'.");
                return "";
            }
            return value;
        }

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            var between = markup[offset..token.Index];
            CheckLiteral(between, offset);
            AddLiteral(between, offset);
            offset = token.Index + token.Length;
            var text = token.Value;

            if (text.StartsWith("<%@", StringComparison.Ordinal))
            {
                var directive = text[3..^2].Trim();
                if (!directive.StartsWith("Page ", StringComparison.OrdinalIgnoreCase) || className != null)
                    Fail(token.Index, "Only one Page directive is supported.");
                var attributes = Attributes(directive[5..], token.Index);
                CheckAttributes(attributes, token.Index, "Language", "AutoEventWireup", "CodeFile", "CodeBehind", "Inherits", "MasterPageFile", "Title");
                title = attributes.GetValueOrDefault("Title", "");
                if (!string.Equals(Required(attributes, "Language", token.Index), "C#", StringComparison.OrdinalIgnoreCase))
                    Fail(token.Index, "Only C# pages are supported.");
                className = Required(attributes, "Inherits", token.Index);
                if (className.Split('.').Any(part => !SyntaxFacts.IsValidIdentifier(part)))
                    Fail(token.Index, "Inherits must be a C# qualified type name.");
                if (attributes.ContainsKey("CodeFile") && attributes.ContainsKey("CodeBehind"))
                    Fail(token.Index, "Specify only one of CodeFile and CodeBehind.");
                codeFile = attributes.GetValueOrDefault("CodeFile") ?? attributes.GetValueOrDefault("CodeBehind");
                if (string.IsNullOrWhiteSpace(codeFile) || Path.GetFileName(codeFile) != codeFile || !codeFile.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                    Fail(token.Index, "CodeFile or CodeBehind must name a C# file in the page directory.");
                if (attributes.TryGetValue("AutoEventWireup", out var value) && !bool.TryParse(value, out autoWire))
                    Fail(token.Index, "AutoEventWireup must be true or false.");
                continue;
            }

            var tag = MarkupSyntax.Tag().Match(text);
            if (!tag.Success) { AddLiteral(text, token.Index); continue; }
            var name = tag.Groups["name"].Value;
            var isEnd = tag.Groups["end"].Success;
            var isSelf = tag.Groups["self"].Success;
            var inHead = openElements.Contains("head", StringComparer.OrdinalIgnoreCase);

            if (isEnd && name.Equals("form", StringComparison.OrdinalIgnoreCase) && inForm)
            {
                inForm = false;
                parts.Add(new FormEndPart());
                continue;
            }

            if (isEnd && openElements.TryPeek(out var open) && name.Equals(open, StringComparison.OrdinalIgnoreCase))
            {
                openElements.Pop();
                if (name.Equals("head", StringComparison.OrdinalIgnoreCase) && !sawHeadTitle)
                {
                    parts.Add(new LiteralPart("<title>"));
                    parts.Add(new TitlePart(""));
                    parts.Add(new LiteralPart("</title>"));
                }
                if (!name.Contains(':')) parts.Add(new LiteralPart(text));
                continue;
            }

            var rawAttributes = tag.Groups["attrs"].Value;
            var isServer = MarkupSyntax.HasRunAt(rawAttributes);
            if (!isServer && !name.Contains(':'))
            {
                if (openElements.Contains(name, StringComparer.OrdinalIgnoreCase))
                    Fail(token.Index, $"A '{name}' element cannot be nested inside a server '{name}' element.");
                // HtmlHead resolves application-relative stylesheet and icon links.
                var appRoot = inHead && name.Equals("link", StringComparison.OrdinalIgnoreCase)
                    ? Regex.Match(text, @"(?<=\shref\s*=\s*[""'])~/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                    : Match.Empty;
                if (appRoot.Success)
                {
                    AddLiteral(text[..appRoot.Index], token.Index);
                    parts.Add(new ApplicationRootPart());
                    AddLiteral(text[(appRoot.Index + 2)..], token.Index + appRoot.Index + 2);
                }
                else AddLiteral(text, token.Index);

                if (!isEnd && !isSelf && (name.Equals("script", StringComparison.OrdinalIgnoreCase) || name.Equals("style", StringComparison.OrdinalIgnoreCase)))
                {
                    var close = markup.IndexOf($"</{name}>", offset, StringComparison.OrdinalIgnoreCase);
                    if (close < 0) Fail(token.Index, $"Unterminated '{name}' element.");
                    var end = close + name.Length + 3;
                    AddLiteral(markup[offset..end], offset);
                    while (index + 1 < tokens.Count && tokens[index + 1].Index < end) index++;
                    offset = end;
                }
                else if (!isEnd && !isSelf && inHead && name.Equals("title", StringComparison.OrdinalIgnoreCase))
                {
                    sawHeadTitle = true;
                    var close = markup.IndexOf("</title>", offset, StringComparison.OrdinalIgnoreCase);
                    if (close < 0) Fail(token.Index, "Unterminated 'title' element.");
                    var content = markup[offset..close];
                    // A static title is replaced by Page.Title; one with expressions renders as written.
                    if (!content.Contains("<%", StringComparison.Ordinal))
                    {
                        parts.Add(new TitlePart(content));
                        while (index + 1 < tokens.Count && tokens[index + 1].Index < close) index++;
                        offset = close;
                    }
                }
                continue;
            }
            if (isEnd) { Fail(token.Index, $"Unexpected closing tag '{name}'."); continue; }
            if (rawAttributes.Contains("<%", StringComparison.Ordinal))
                Fail(token.Index, "Server expressions in server control attributes are not supported.");
            var attrs = Attributes(rawAttributes, token.Index);
            if (!attrs.TryGetValue("runat", out var runat) || !runat.Equals("server", StringComparison.OrdinalIgnoreCase))
                Fail(token.Index, $"Server control '{name}' requires runat=\"server\".");

            if (options.Substitutes.ContainsKey(name))
            {
                if (attrs.ContainsKey("id"))
                    Fail(token.Index, $"Substituted element '{name}' cannot have an ID.");
                attrs.Remove("runat");
                var inner = "";
                if (!isSelf)
                {
                    var closing = index + 1;
                    while (closing < tokens.Count && !MarkupSyntax.Tag().Match(tokens[closing].Value).Groups["name"].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
                        closing++;
                    if (closing == tokens.Count || !MarkupSyntax.Tag().Match(tokens[closing].Value).Groups["end"].Success)
                        Fail(token.Index, $"Substituted element '{name}' must have a matching closing tag and cannot be nested.");
                    inner = Regex.Replace(markup[offset..tokens[closing].Index], @"<%--[\s\S]*?--%>", "");
                    if (inner.Contains("<%", StringComparison.Ordinal))
                        Fail(token.Index, $"Server code inside substituted element '{name}' is not supported.");
                    index = closing;
                    offset = tokens[closing].Index + tokens[closing].Length;
                }
                parts.Add(new SubstitutePart(new MarkupElement(name, attrs, inner)));
                continue;
            }

            if (name.Equals("head", StringComparison.OrdinalIgnoreCase))
            {
                CheckAttributes(attrs, token.Index, "runat");
                if (isSelf || inHead) Fail(token.Index, "A server head must have a closing tag and cannot be nested.");
                openElements.Push(name);
                parts.Add(new LiteralPart("<head>"));
                continue;
            }

            if (name.Equals("a", StringComparison.OrdinalIgnoreCase))
            {
                CheckAttributes(attrs, token.Index, "runat", "href", "class", "title", "target");
                parts.Add(new LiteralPart("<a"));
                foreach (var (key, value) in attrs)
                {
                    if (key.Equals("runat", StringComparison.OrdinalIgnoreCase)) continue;
                    parts.Add(new LiteralPart($" {key.ToLowerInvariant()}=\""));
                    var isAppRelative = key.Equals("href", StringComparison.OrdinalIgnoreCase) && value.StartsWith("~/", StringComparison.Ordinal);
                    if (isAppRelative) parts.Add(new ApplicationRootPart());
                    parts.Add(new LiteralPart(HtmlEncoder.Default.Encode(isAppRelative ? value[2..] : value) + "\""));
                }
                parts.Add(new LiteralPart(isSelf ? "></a>" : ">"));
                if (!isSelf) openElements.Push(name);
                continue;
            }

            if (name.Equals("asp:PlaceHolder", StringComparison.OrdinalIgnoreCase))
            {
                CheckAttributes(attrs, token.Index, "runat");
                if (!isSelf) openElements.Push(name);
                continue;
            }

            if (name.Equals("form", StringComparison.OrdinalIgnoreCase))
            {
                CheckAttributes(attrs, token.Index, "id", "runat");
                if (inForm || sawForm || isSelf) Fail(token.Index, "Exactly one non-nested server form is supported.");
                inForm = sawForm = true;
                parts.Add(new FormStartPart(attrs.GetValueOrDefault("id", "aspnetForm")));
                continue;
            }

            if (!inForm) Fail(token.Index, "Server controls must be inside the server form.");
            if (!options.Controls.TryGetValue(name, out var type))
            {
                Fail(token.Index, $"Unregistered server control '{name}'.");
                continue;
            }
            CheckAttributes(attrs, token.Index, "id", "runat", "text", "cssclass", "onclick");
            var controlId = Required(attrs, "id", token.Index);
            if (!SyntaxFacts.IsValidIdentifier(controlId) || controlId.StartsWith("__", StringComparison.Ordinal) || !ids.Add(controlId))
                Fail(token.Index, $"Control ID '{controlId}' must be a unique C# identifier.");
            var handler = attrs.GetValueOrDefault("onclick");
            if (handler != null && (!typeof(System.Web.UI.WebControls.Button).IsAssignableFrom(type) || !SyntaxFacts.IsValidIdentifier(handler)))
                Fail(token.Index, "OnClick requires a Button and a valid handler name.");
            var control = new ControlDefinition(controlId, type, attrs.GetValueOrDefault("text", ""), attrs.GetValueOrDefault("cssclass", ""), handler, document.IsMasterSource(token.Index));
            controls.Add(control);
            parts.Add(new ControlPart(control));
            if (!isSelf)
            {
                if (index + 1 >= tokens.Count || !string.IsNullOrWhiteSpace(markup[offset..tokens[index + 1].Index]) ||
                    !tokens[index + 1].Value.Equals($"</{name}>", StringComparison.OrdinalIgnoreCase))
                    Fail(token.Index, $"Control '{name}' must be empty and have a matching closing tag.");
                offset = tokens[++index].Index + tokens[index].Length;
            }
        }
        var tail = markup[offset..];
        CheckLiteral(tail, offset);
        AddLiteral(tail, offset);
        if (className == null || codeFile == null) Fail(0, "A Page directive with Inherits and CodeFile or CodeBehind is required.");
        if (openElements.Count > 0) Fail(markup.Length, $"Missing closing tag for server element '{openElements.Peek()}'.");
        if (inForm || !sawForm) Fail(markup.Length, "A closed server form is required.");
        return new ParsedPage(className!, codeFile!, autoWire, title, parts, controls, document.MasterPath != null, document.Master);
    }
}
