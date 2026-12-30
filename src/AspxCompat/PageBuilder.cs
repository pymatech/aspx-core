using System.Reflection;
using System.Web.UI;
using System.Web.UI.HtmlControls;
using System.Web.UI.WebControls;
using Microsoft.Extensions.DependencyInjection;

namespace AspxCompat;

/// <summary>Creates the control tree for one request.</summary>
internal sealed class PageBuilder(CompiledPage compiled, IServiceProvider services, AspxCompatibilityOptions options)
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private Page page = null!;
    private MasterPage? master;

    public Page Build()
    {
        page = (Page)ActivatorUtilities.CreateInstance(services, compiled.PageType);
        page.Title = compiled.Markup.Title;
        Control container = page;
        if (compiled.Markup.HasMaster)
        {
            master = compiled.MasterType != null
                ? (MasterPage)ActivatorUtilities.CreateInstance(services, compiled.MasterType)
                : new MasterPage();
            master.AssignAutoId("ctl00");
            page.Master = master;
            page.Controls.Add(master);
            container = master;
        }
        if (options.PropertyInjection)
        {
            Inject(page, typeof(Page));
            if (master != null) Inject(master, typeof(MasterPage));
        }
        Build(compiled.Markup.Nodes, container, inTemplate: false);
        if (compiled.Markup.AutoEventWireup)
        {
            WireIfPresent(page, "Page_Init", h => page.Init += h);
            WireIfPresent(page, "Page_Load", h => page.Load += h);
            WireIfPresent(page, "Page_PreRender", h => page.PreRender += h);
        }
        if (master != null && compiled.Markup.Master?.AutoEventWireup == true)
        {
            var target = master;
            WireIfPresent(target, "Page_Init", h => target.Init += h);
            WireIfPresent(target, "Page_Load", h => target.Load += h);
            WireIfPresent(target, "Page_PreRender", h => target.PreRender += h);
        }
        return page;
    }

    private void Inject(TemplateControl target, Type stopAt)
    {
        for (var type = target.GetType(); type != null && type != stopAt; type = type.BaseType)
            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
                if (property.SetMethod?.IsPublic == true && property.GetIndexParameters().Length == 0 &&
                    !property.PropertyType.IsValueType && property.PropertyType != typeof(string) &&
                    services.GetService(property.PropertyType) is { } service)
                    property.SetValue(target, service);
    }

    private void Build(IReadOnlyList<Node> nodes, Control parent, bool inTemplate)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case LiteralNode literal:
                    parent.Controls.Add(new LiteralControl(literal.Text));
                    break;
                case ApplicationRootNode:
                    parent.Controls.Add(new RenderedControl(() =>
                        System.Text.Encodings.Web.HtmlEncoder.Default.Encode(System.Web.HttpContext.Current!.ApplicationPath)));
                    break;
                case TitleNode title:
                    parent.Controls.Add(new RenderedControl(() =>
                        page.Title.Length > 0 ? System.Net.WebUtility.HtmlEncode(page.Title) : title.Fallback));
                    break;
                case SubstituteNode substitute:
                    parent.Controls.Add(new RenderedControl(() => options.Substitutes[substitute.Element.TagName](substitute.Element)));
                    break;
                case CodeNode code:
                    AddCode(code, parent);
                    break;
                case ControlNode control:
                    AddControl(control, parent, inTemplate);
                    break;
            }
        }
    }

    private void AddCode(CodeNode node, Control parent)
    {
        TemplateControl owner = node.IsMaster ? master! : page;
        var method = compiled.Expressions[node.Expression];
        if (node.DataBinding)
        {
            var literal = new LiteralControl();
            literal.DataBinding += (_, _) =>
            {
                var value = Evaluate(method, owner, literal);
                literal.Text = (node.Encode || value is System.Web.IHtmlString
                    ? System.Web.HttpUtility.HtmlEncode(value)
                    : value?.ToString()) ?? "";
            };
            parent.Controls.Add(literal);
            return;
        }
        RenderedControl rendered = null!;
        rendered = new RenderedControl(() =>
        {
            var value = Evaluate(method, owner, rendered);
            // HtmlEncode(object) leaves IHtmlString values unencoded.
            return (node.Encode || value is System.Web.IHtmlString
                ? System.Web.HttpUtility.HtmlEncode(value)
                : value?.ToString()) ?? "";
        });
        parent.Controls.Add(rendered);
    }

    private static object? Evaluate(MethodInfo method, TemplateControl owner, Control control)
    {
        var container = control;
        while (container is not ListViewDataItem && container.Parent != null) container = container.Parent;
        return method.Invoke(owner, BindingFlags.DoNotWrapExceptions, null,
            [container is ListViewDataItem ? container : control], null);
    }

    private void AddControl(ControlNode node, Control parent, bool inTemplate)
    {
        var control = (Control)ActivatorUtilities.CreateInstance(services, node.Type);
        TemplateControl owner = node.IsMaster ? master! : page;
        control.ID = node.Id;
        foreach (var (property, value) in node.Values)
            property.SetValue(control, MarkupParser.Convert(value, property.PropertyType));
        foreach (var (property, route) in node.RouteUrls)
            property.SetValue(control, control.GetRouteUrl(route, null));
        foreach (var (property, expression, encode) in node.Bindings)
        {
            var method = compiled.Expressions[expression];
            control.DataBinding += (_, _) =>
            {
                var value = Evaluate(method, owner, control);
                if (encode) value = System.Web.HttpUtility.HtmlEncode(value);
                property.SetValue(control, MarkupParser.Convert(value, property.PropertyType));
            };
        }
        parent.Controls.Add(control);
        if (control.ID.Length == 0) control.AssignAutoId();
        if (control is DropDownList list) list.Owner = owner;

        if (!inTemplate && node.Id.Length > 0)
            BindField(owner, node.Id, control, compiled.Markup.Fields.Any(f => f.Required && f.Id == node.Id && f.IsMaster == node.IsMaster));
        if (node.ClickHandler != null && control is Button button)
            button.Click += Handler(owner, node.ClickHandler);

        if (control is ListView listView)
        {
            Action<Control>? Template(string name) =>
                node.Templates.TryGetValue(name, out var nodes) ? container => Build(nodes, container, inTemplate: true) : null;
            listView.LayoutTemplate = Template("LayoutTemplate");
            listView.ItemTemplate = Template("ItemTemplate");
            listView.EmptyDataTemplate = Template("EmptyDataTemplate");
            return;
        }
        Build(node.Children, control, inTemplate);
    }

    private static void BindField(TemplateControl owner, string id, Control control, bool required)
    {
        var field = owner.GetType().GetField(id, InstanceMembers);
        if (field == null)
        {
            if (required && owner.GetType() != typeof(MasterPage))
                throw new InvalidOperationException($"Control field '{id}' was not found on {owner.GetType().FullName}.");
            return;
        }
        if (!field.FieldType.IsInstanceOfType(control))
            throw new InvalidOperationException($"Control field '{id}' has type '{field.FieldType.FullName}', which cannot hold '{control.GetType().FullName}'.");
        field.SetValue(owner, control);
    }

    private static EventHandler Handler(TemplateControl owner, string name)
    {
        var method = owner.GetType().GetMethod(name, InstanceMembers, binder: null, [typeof(object), typeof(EventArgs)], modifiers: null)
            ?? throw new InvalidOperationException($"Event handler '{name}(object, EventArgs)' was not found on {owner.GetType().FullName}.");
        return (EventHandler)method.CreateDelegate(typeof(EventHandler), owner);
    }

    private static void WireIfPresent(TemplateControl owner, string name, Action<EventHandler> subscribe)
    {
        if (owner.GetType().GetMethod(name, InstanceMembers, binder: null, [typeof(object), typeof(EventArgs)], modifiers: null) != null)
            subscribe(Handler(owner, name));
    }

    /// <summary>Output computed at render time; it carries no state.</summary>
    internal sealed class RenderedControl(Func<string> render) : Control
    {
        public override string Render() => render();
    }
}
