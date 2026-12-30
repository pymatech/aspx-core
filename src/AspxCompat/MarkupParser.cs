using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;

namespace AspxCompat;

internal sealed record ControlDefinition(string Id, Type Type, string Text, string CssClass, string? ClickHandler, bool IsMaster);
internal abstract record PagePart;
internal sealed record LiteralPart(string Text) : PagePart;
internal sealed record FormStartPart(string Id) : PagePart;
internal sealed record FormEndPart : PagePart;
internal sealed record ControlPart(ControlDefinition Control) : PagePart;
internal sealed record ParsedPage(string ClassName, string CodeFile, bool AutoEventWireup, IReadOnlyList<PagePart> Parts, IReadOnlyList<ControlDefinition> Controls, bool HasMaster, MasterDefinition? Master);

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

        void CheckLiteral(string literal, int position)
        {
            if (literal.Contains("<%", StringComparison.Ordinal))
                Fail(position, "Unterminated server expression or directive.");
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
            parts.Add(new LiteralPart(between));
            offset = token.Index + token.Length;
            var text = token.Value;

            if (text.StartsWith("<%", StringComparison.Ordinal))
            {
                if (!text.StartsWith("<%@", StringComparison.Ordinal))
                    Fail(token.Index, "Server expressions, code blocks, and server comments are not supported.");
                var directive = text[3..^2].Trim();
                if (!directive.StartsWith("Page ", StringComparison.OrdinalIgnoreCase) || className != null)
                    Fail(token.Index, "Only one Page directive is supported.");
                var attributes = Attributes(directive[5..], token.Index);
                CheckAttributes(attributes, token.Index, "Language", "AutoEventWireup", "CodeFile", "CodeBehind", "Inherits", "MasterPageFile");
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
            if (!tag.Success) { parts.Add(new LiteralPart(text)); continue; }
            var name = tag.Groups["name"].Value;
            var isEnd = tag.Groups["end"].Success;
            var isSelf = tag.Groups["self"].Success;

            if (isEnd && name.Equals("form", StringComparison.OrdinalIgnoreCase) && inForm)
            {
                inForm = false;
                parts.Add(new FormEndPart());
                continue;
            }

            var rawAttributes = tag.Groups["attrs"].Value;
            var isServer = MarkupSyntax.HasRunAt(rawAttributes);
            if (!isServer && !name.Contains(':'))
            {
                parts.Add(new LiteralPart(text));
                if (!isEnd && !isSelf && (name.Equals("script", StringComparison.OrdinalIgnoreCase) || name.Equals("style", StringComparison.OrdinalIgnoreCase)))
                {
                    var close = markup.IndexOf($"</{name}>", offset, StringComparison.OrdinalIgnoreCase);
                    if (close < 0) Fail(token.Index, $"Unterminated '{name}' element.");
                    var end = close + name.Length + 3;
                    parts.Add(new LiteralPart(markup[offset..end]));
                    while (index + 1 < tokens.Count && tokens[index + 1].Index < end) index++;
                    offset = end;
                }
                continue;
            }
            if (isEnd) { Fail(token.Index, $"Unexpected closing tag '{name}'."); continue; }
            var attrs = Attributes(rawAttributes, token.Index);
            if (!attrs.TryGetValue("runat", out var runat) || !runat.Equals("server", StringComparison.OrdinalIgnoreCase))
                Fail(token.Index, $"Server control '{name}' requires runat=\"server\".");

            if (name.Equals("form", StringComparison.OrdinalIgnoreCase))
            {
                CheckAttributes(attrs, token.Index, "id", "runat");
                if (inForm || sawForm || isSelf) Fail(token.Index, "Exactly one non-nested server form is supported.");
                var id = Required(attrs, "id", token.Index);
                inForm = sawForm = true;
                parts.Add(new FormStartPart(id));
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
        parts.Add(new LiteralPart(tail));
        if (className == null || codeFile == null) Fail(0, "A Page directive with Inherits and CodeFile or CodeBehind is required.");
        if (inForm || !sawForm) Fail(markup.Length, "A closed server form is required.");
        return new ParsedPage(className!, codeFile!, autoWire, parts, controls, document.HasMaster, document.Master);
    }
}
