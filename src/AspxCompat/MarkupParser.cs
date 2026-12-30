using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.UI;
using System.Web.UI.HtmlControls;
using System.Web.UI.WebControls;
using Microsoft.CodeAnalysis.CSharp;

namespace AspxCompat;

internal abstract record Node;
internal sealed record LiteralNode(string Text) : Node;
internal sealed record ApplicationRootNode : Node;
internal sealed record CodeNode(int Expression, bool Encode, bool DataBinding, bool IsMaster) : Node;
internal sealed record TitleNode(string Fallback) : Node;
internal sealed record SubstituteNode(MarkupElement Element) : Node;

internal sealed record ControlNode(Type Type, bool IsMaster) : Node
{
    public string Id { get; set; } = "";
    public string? ClickHandler { get; set; }
    public List<(PropertyInfo Property, string Value)> Values { get; } = [];
    public List<(PropertyInfo Property, int Expression, bool Encode)> Bindings { get; } = [];
    public List<(PropertyInfo Property, string Route)> RouteUrls { get; } = [];
    public List<Node> Children { get; } = [];
    public Dictionary<string, List<Node>> Templates { get; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Server code; <see cref="ItemType"/> is set for code inside an ItemTemplate with a typed list.</summary>
internal sealed record CodeExpression(int Index, string Code, bool IsMaster, string Path, int Line, bool InItemTemplate, string ItemType);
internal sealed record FieldDefinition(string Id, Type Type, bool IsMaster, bool Required);
internal sealed record ParsedPage(string ClassName, string CodeFile, bool AutoEventWireup, string Title, IReadOnlyList<Node> Nodes,
    IReadOnlyList<CodeExpression> Expressions, IReadOnlyList<FieldDefinition> Fields, bool HasMaster, MasterDefinition? Master);

internal static partial class MarkupParser
{
    private sealed record Frame(string Name, List<Node> Children)
    {
        public ControlNode? Control { get; init; }
        public bool IsTemplate { get; init; }
        public HashSet<string>? Ids { get; init; }
        public bool IsListView => Control?.Type == typeof(ListView);
        public bool IsTextBox => Control != null && typeof(TextBox).IsAssignableFrom(Control.Type);
    }

    private static readonly string[] TemplateNames = ["LayoutTemplate", "ItemTemplate", "EmptyDataTemplate"];

    [GeneratedRegex(@"^<%\$\s*RouteUrl\s*:\s*RouteName\s*=\s*(?<route>[A-Za-z_][A-Za-z0-9_]*)\s*%>$")]
    private static partial Regex RouteExpression();

    public static ParsedPage Parse(ComposedMarkup document, AspxCompatibilityOptions options)
    {
        var markup = document.Text;
        var root = new Frame("", []);
        var frames = new Stack<Frame>();
        frames.Push(root);
        var expressions = new List<CodeExpression>();
        var fields = new List<FieldDefinition>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (document.Master != null)
            ids.UnionWith(document.Master.Placeholders);
        string? className = null, codeFile = null;
        bool autoWire = true, sawForm = false, sawHeadTitle = false;
        var offset = 0;
        var tokens = MarkupSyntax.Tokens().Matches(markup);
        var title = "";

        void Fail(int position, string message) => throw document.Error(position, message);

        bool InFrame(string name) => frames.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

        void Add(Node node, int position)
        {
            var frame = frames.Peek();
            if (frame.IsListView)
            {
                if (node is LiteralNode literal && string.IsNullOrWhiteSpace(literal.Text)) return;
                Fail(position, "Only templates are supported inside 'asp:ListView'.");
            }
            if (frame.IsTextBox && node is not LiteralNode)
                Fail(position, "Only text is supported inside a TextBox.");
            frame.Children.Add(node);
        }

        int AddExpression(string code, int position)
        {
            code = code.Trim().TrimEnd(';');
            if (code.Length == 0) Fail(position, "Empty server expression.");
            var (path, line) = document.Locate(position);
            var template = frames.FirstOrDefault(f => f.IsTemplate);
            var inItem = template?.Name.Equals("ItemTemplate", StringComparison.OrdinalIgnoreCase) == true;
            var list = inItem ? frames.SkipWhile(f => f != template).Skip(1).First().Control! : null;
            var itemType = list?.Values.FirstOrDefault(v => v.Property.Name == nameof(ListView.ItemType)).Value ?? "";
            expressions.Add(new CodeExpression(expressions.Count, code, document.IsMasterSource(position), path, line, inItem, itemType));
            return expressions.Count - 1;
        }

        Dictionary<string, string> Attributes(string source, int position) =>
            MarkupSyntax.Attributes(source, message => Fail(position, message));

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
            if (literal.Length > 0) Add(new LiteralNode(literal), position);
        }

        // Literal markup may still contain server comments, output and data-binding expressions.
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
                if (value[2] is not ('=' or ':' or '#'))
                    Fail(position + block.Index, "Server code blocks, resource expressions, and nested directives are not supported.");
                var binding = value[2] == '#';
                var encode = value[2] == ':' || binding && value[3] == ':';
                var code = value[(binding && encode ? 4 : 3)..^2];
                Add(new CodeNode(AddExpression(code, position + block.Index), encode, binding, document.IsMasterSource(position + block.Index)), position + block.Index);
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

        void RegisterId(ControlNode control, string id, bool generateField, int position)
        {
            var template = frames.FirstOrDefault(f => f.IsTemplate);
            if (!SyntaxFacts.IsValidIdentifier(id) || id.StartsWith("__", StringComparison.Ordinal) || !(template?.Ids ?? ids).Add(id))
                Fail(position, $"Control ID '{id}' must be a unique C# identifier.");
            control.Id = id;
            if (template == null)
                fields.Add(new FieldDefinition(id, control.Type, control.IsMaster, generateField));
        }

        void SetAttribute(ControlNode control, string tagName, string name, string value, int position)
        {
            var property = FindProperty(control.Type, name);
            if (property == null)
            {
                Fail(position, $"Unsupported attribute '{name}'.");
                return;
            }
            if (value.Contains("<%", StringComparison.Ordinal))
            {
                var route = RouteExpression().Match(value);
                if (route.Success)
                    control.RouteUrls.Add((property, route.Groups["route"].Value));
                else if (value.StartsWith("<%#", StringComparison.Ordinal) && value.EndsWith("%>", StringComparison.Ordinal) &&
                    value.IndexOf("%>", StringComparison.Ordinal) == value.Length - 2)
                {
                    var encode = value[3] == ':';
                    control.Bindings.Add((property, AddExpression(value[(encode ? 4 : 3)..^2], position), encode));
                }
                else Fail(position, "Server expressions in server control attributes are not supported.");
                return;
            }
            try { Convert(value, property.PropertyType); }
            catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
            {
                Fail(position, $"'{value}' is not a valid value for attribute '{name}' of '{tagName}'.");
            }
            control.Values.Add((property, value));
        }

        void Close(Frame frame, int position)
        {
            if (frame.IsTextBox && frame.Children.Count > 0)
            {
                var text = string.Concat(frame.Children.Cast<LiteralNode>().Select(n => n.Text));
                frame.Children.Clear();
                frame.Control!.Values.Add((FindProperty(frame.Control.Type, "Text")!, text));
            }
            if (frame.Control?.Type == typeof(HtmlHead) && !sawHeadTitle)
                frame.Children.AddRange([new LiteralNode("<title>"), new TitleNode(""), new LiteralNode("</title>")]);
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
                // ValidateRequest and Debug are accepted; request validation is not implemented.
                CheckAttributes(attributes, token.Index, "Language", "AutoEventWireup", "CodeFile", "CodeBehind", "Inherits", "MasterPageFile",
                    "Title", "ValidateRequest", "Debug");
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
            var inHead = InFrame("head");

            if (isEnd)
            {
                var top = frames.Peek();
                if (top != root && name.Equals(top.Name, StringComparison.OrdinalIgnoreCase))
                {
                    Close(top, token.Index);
                    frames.Pop();
                    continue;
                }
                var isServerName = name.Contains(':') || name.Equals("form", StringComparison.OrdinalIgnoreCase);
                if (isServerName && InFrame(name))
                    Fail(token.Index, $"Missing closing tag for server element '{top.Name}'.");
                if (name.Contains(':')) Fail(token.Index, $"Unexpected closing tag '{name}'.");
                AddLiteral(text, token.Index);
                continue;
            }

            var rawAttributes = tag.Groups["attrs"].Value;
            var isServer = MarkupSyntax.HasRunAt(rawAttributes);

            if (frames.Peek().IsListView)
            {
                var template = TemplateNames.FirstOrDefault(t => t.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (template == null || rawAttributes.Trim().Length > 0)
                    Fail(token.Index, "Only templates are supported inside 'asp:ListView'.");
                var list = frames.Peek().Control!;
                var children = new List<Node>();
                if (!list.Templates.TryAdd(template!, children))
                    Fail(token.Index, $"Duplicate '{template}'.");
                if (!isSelf)
                    frames.Push(new Frame(template!, children) { IsTemplate = true, Ids = new(StringComparer.OrdinalIgnoreCase) });
                continue;
            }

            if (!isServer && !name.Contains(':'))
            {
                if (frames.Any(f => !f.IsTemplate && f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                    Fail(token.Index, $"A '{name}' element cannot be nested inside a server '{name}' element.");
                // HtmlHead resolves application-relative stylesheet and icon links.
                var appRoot = inHead && name.Equals("link", StringComparison.OrdinalIgnoreCase)
                    ? Regex.Match(text, @"(?<=\shref\s*=\s*[""'])~/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                    : Match.Empty;
                if (appRoot.Success)
                {
                    AddLiteral(text[..appRoot.Index], token.Index);
                    Add(new ApplicationRootNode(), token.Index);
                    AddLiteral(text[(appRoot.Index + 2)..], token.Index + appRoot.Index + 2);
                }
                else AddLiteral(text, token.Index);

                if (!isSelf && (name.Equals("script", StringComparison.OrdinalIgnoreCase) || name.Equals("style", StringComparison.OrdinalIgnoreCase)))
                {
                    var close = markup.IndexOf($"</{name}>", offset, StringComparison.OrdinalIgnoreCase);
                    if (close < 0) Fail(token.Index, $"Unterminated '{name}' element.");
                    var end = close + name.Length + 3;
                    AddLiteral(markup[offset..end], offset);
                    while (index + 1 < tokens.Count && tokens[index + 1].Index < end) index++;
                    offset = end;
                }
                else if (!isSelf && inHead && name.Equals("title", StringComparison.OrdinalIgnoreCase))
                {
                    sawHeadTitle = true;
                    var close = markup.IndexOf("</title>", offset, StringComparison.OrdinalIgnoreCase);
                    if (close < 0) Fail(token.Index, "Unterminated 'title' element.");
                    var content = markup[offset..close];
                    // A static title is replaced by Page.Title; one with expressions renders as written.
                    if (!content.Contains("<%", StringComparison.Ordinal))
                    {
                        Add(new TitleNode(content), token.Index);
                        while (index + 1 < tokens.Count && tokens[index + 1].Index < close) index++;
                        offset = close;
                    }
                }
                continue;
            }

            var attrs = Attributes(rawAttributes, token.Index);
            if (!attrs.TryGetValue("runat", out var runat) || !runat.Equals("server", StringComparison.OrdinalIgnoreCase))
                Fail(token.Index, $"Server control '{name}' requires runat=\"server\".");
            attrs.Remove("runat");

            if (options.Substitutes.ContainsKey(name))
            {
                if (attrs.ContainsKey("id"))
                    Fail(token.Index, $"Substituted element '{name}' cannot have an ID.");
                if (attrs.Values.Any(v => v.Contains("<%", StringComparison.Ordinal)))
                    Fail(token.Index, "Server expressions in server control attributes are not supported.");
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
                Add(new SubstituteNode(new MarkupElement(name, attrs, inner)), token.Index);
                continue;
            }

            var isMaster = document.IsMasterSource(token.Index);
            var isForm = name.Equals("form", StringComparison.OrdinalIgnoreCase);
            var isAnchor = name.Equals("a", StringComparison.OrdinalIgnoreCase);
            Type type;
            if (isForm) type = typeof(HtmlForm);
            else if (isAnchor) type = typeof(HtmlAnchor);
            else if (name.Equals("head", StringComparison.OrdinalIgnoreCase)) type = typeof(HtmlHead);
            else if (name.Equals("asp:PlaceHolder", StringComparison.OrdinalIgnoreCase)) type = typeof(PlaceHolder);
            else if (isMaster && name.Equals("asp:ContentPlaceHolder", StringComparison.OrdinalIgnoreCase)) type = typeof(ContentPlaceHolder);
            else
            {
                if (!InFrame("form")) Fail(token.Index, "Server controls must be inside the server form.");
                if (!options.Controls.TryGetValue(name, out type!))
                    Fail(token.Index, $"Unregistered server control '{name}'.");
            }

            var control = new ControlNode(type, isMaster);
            var id = attrs.GetValueOrDefault("id");
            attrs.Remove("id");
            var isElement = isForm || type == typeof(HtmlHead);

            if (type == typeof(HtmlHead))
            {
                CheckAttributes(attrs, token.Index);
                if (isSelf || inHead || id != null) Fail(token.Index, "A server head must have a closing tag and cannot be nested.");
            }
            else if (isForm)
            {
                CheckAttributes(attrs, token.Index);
                if (InFrame("form") || sawForm || isSelf) Fail(token.Index, "Exactly one non-nested server form is supported.");
                sawForm = true;
                control.Id = id ?? "";
                // Bound only when the code-behind or designer declares a matching field.
                if (id != null) fields.Add(new FieldDefinition(id, type, isMaster, false));
            }
            else if (type == typeof(ContentPlaceHolder))
            {
                // The composer validates master placeholders and their IDs.
                control.Id = id ?? "";
                if (document.Master != null) fields.Add(new FieldDefinition(control.Id, type, true, true));
            }
            else if (id != null)
                RegisterId(control, id, generateField: true, token.Index);

            var handler = attrs.GetValueOrDefault("onclick");
            if (attrs.Remove("onclick"))
            {
                if (!typeof(Button).IsAssignableFrom(type) || !SyntaxFacts.IsValidIdentifier(handler!))
                    Fail(token.Index, "OnClick requires a Button and a valid handler name.");
                control.ClickHandler = handler;
            }
            foreach (var (key, value) in attrs)
                if (!isElement) SetAttribute(control, name, key, value, token.Index);

            if (frames.Any(f => f.IsTemplate) && IsInput(type))
                Fail(token.Index, $"'{name}' is not supported inside a data-bound template.");
            var itemType = control.Values.FirstOrDefault(v => v.Property.Name == nameof(ListView.ItemType)).Value;
            if (itemType != null && itemType.Split('.').Any(part => !SyntaxFacts.IsValidIdentifier(part)))
                Fail(token.Index, "ItemType must be a C# qualified type name.");

            Add(control, token.Index);
            var allowsContent = isElement || isAnchor || type == typeof(PlaceHolder) || type == typeof(ContentPlaceHolder) || type == typeof(ListView) ||
                typeof(Label).IsAssignableFrom(type) || typeof(TextBox).IsAssignableFrom(type) || typeof(HyperLink).IsAssignableFrom(type);
            if (isSelf) continue;
            if (allowsContent)
            {
                frames.Push(new Frame(name, control.Children) { Control = control });
                continue;
            }
            if (index + 1 >= tokens.Count || !string.IsNullOrWhiteSpace(markup[offset..tokens[index + 1].Index]) ||
                !tokens[index + 1].Value.Equals($"</{name}>", StringComparison.OrdinalIgnoreCase))
                Fail(token.Index, $"Control '{name}' must be empty and have a matching closing tag.");
            offset = tokens[++index].Index + tokens[index].Length;
        }
        var tail = markup[offset..];
        CheckLiteral(tail, offset);
        AddLiteral(tail, offset);
        if (className == null || codeFile == null) Fail(0, "A Page directive with Inherits and CodeFile or CodeBehind is required.");
        if (frames.Peek() != root) Fail(markup.Length, $"Missing closing tag for server element '{frames.Peek().Name}'.");
        if (!sawForm) Fail(markup.Length, "A closed server form is required.");
        return new ParsedPage(className!, codeFile!, autoWire, title, root.Children, expressions, fields, document.MasterPath != null, document.Master);
    }

    private static bool IsInput(Type type) =>
        typeof(TextBox).IsAssignableFrom(type) || typeof(Button).IsAssignableFrom(type) ||
        typeof(DropDownList).IsAssignableFrom(type) || typeof(BaseValidator).IsAssignableFrom(type);

    private static PropertyInfo? FindProperty(Type type, string name)
    {
        if (type == typeof(HtmlAnchor) && name.Equals("class", StringComparison.OrdinalIgnoreCase))
            name = nameof(HtmlAnchor.CssClass);
        return type.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(p =>
            p.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && p.Name != nameof(Control.ID) &&
            p.SetMethod?.IsPublic == true &&
            (p.PropertyType == typeof(string) || p.PropertyType == typeof(bool) || p.PropertyType == typeof(int) || p.PropertyType.IsEnum));
    }

    internal static object? Convert(object? value, Type type)
    {
        if (type == typeof(string)) return System.Convert.ToString(value) ?? "";
        if (type.IsEnum)
        {
            var parsed = Enum.Parse(type, System.Convert.ToString(value)!, ignoreCase: true);
            return Enum.IsDefined(type, parsed) ? parsed : throw new FormatException();
        }
        return System.Convert.ChangeType(value, type);
    }
}
