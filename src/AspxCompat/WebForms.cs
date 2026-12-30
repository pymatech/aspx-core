using System.Collections;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Web;

namespace System.Web.UI
{
    public interface INamingContainer
    {
    }

    public sealed class ControlCollection(Control owner) : IReadOnlyList<Control>
    {
        private readonly List<Control> items = [];

        public int Count => items.Count;
        public Control this[int index] => items[index];
        public void Add(Control child) => AddAt(items.Count, child);

        public void AddAt(int index, Control child)
        {
            child.Parent?.Controls.Remove(child);
            items.Insert(index, child);
            child.Parent = owner;
        }

        public int IndexOf(Control child) => items.IndexOf(child);

        public void Remove(Control child)
        {
            if (items.Remove(child)) child.Parent = null;
        }

        public void Clear()
        {
            foreach (var child in items) child.Parent = null;
            items.Clear();
        }

        public IEnumerator<Control> GetEnumerator() => items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public class Control
    {
        private ControlCollection? controls;
        private string? autoId;
        private int nextAutoId;

        public string ID { get; set; } = "";
        public Control? Parent { get; internal set; }
        public ControlCollection Controls => controls ??= new ControlCollection(this);
        public virtual bool Visible { get; set; } = true;
        public Page Page => this as Page ?? Parent?.Page!;

        public event EventHandler? DataBinding;

        public Control? NamingContainer
        {
            get
            {
                for (var current = Parent; current != null; current = current.Parent)
                    if (current is INamingContainer) return current;
                return null;
            }
        }

        public string UniqueID =>
            NamingContainer is { } container and not UI.Page ? container.UniqueID + "$" + LocalId : LocalId;

        public virtual string ClientID
        {
            get
            {
                var container = NamingContainer;
                // Predictable client IDs omit the master page's automatic ID.
                while (container is MasterPage) container = container.NamingContainer;
                return container is null or UI.Page ? LocalId : container.ClientID + "_" + LocalId;
            }
        }

        private string LocalId
        {
            get
            {
                if (ID.Length > 0) return ID;
                if (autoId == null) AssignAutoId();
                return autoId!;
            }
        }

        internal void AssignAutoId(string? value = null)
        {
            if (value != null) autoId = value;
            else if (NamingContainer is { } container)
                autoId ??= "ctl" + (container.nextAutoId++).ToString("00", CultureInfo.InvariantCulture);
        }

        public virtual void DataBind()
        {
            OnDataBinding(EventArgs.Empty);
            foreach (var child in Controls.ToArray()) child.DataBind();
        }

        protected virtual void OnDataBinding(EventArgs e) => DataBinding?.Invoke(this, e);

        /// <summary>Finds a control by ID without searching inside nested naming containers.</summary>
        public virtual Control? FindControl(string id)
        {
            foreach (var child in Controls)
            {
                if (child.ID.Equals(id, StringComparison.OrdinalIgnoreCase)) return child;
                if (child is not INamingContainer && child.FindControl(id) is { } found) return found;
            }
            return null;
        }

        public virtual string Render() => RenderChildren();

        protected string RenderChildren()
        {
            if (controls == null) return "";
            var output = new StringBuilder();
            foreach (var child in controls)
                if (child.Visible) output.Append(child.Render());
            return output.ToString();
        }

        public string ResolveUrl(string url)
        {
            if (url == "~") return ApplicationPath;
            return url.StartsWith("~/", StringComparison.Ordinal) ? ApplicationPath + url[2..] : url;
        }

        public string GetRouteUrl(string routeName, object? routeParameters) =>
            (System.Web.HttpContext.Current ?? throw new InvalidOperationException("Route URLs require a current request."))
                .RouteUrl(routeName, routeParameters);

        private static string ApplicationPath => System.Web.HttpContext.Current?.ApplicationPath ?? "/";

        internal virtual void OnPreRenderControl()
        {
        }

        internal virtual void SaveState(Dictionary<string, string> state) => state["Visible"] = Visible ? "True" : "False";

        internal virtual void LoadState(IReadOnlyDictionary<string, string> state)
        {
            if (state.TryGetValue("Visible", out var visible)) Visible = visible == "True";
        }
    }

    public class TemplateControl : Control
    {
        public event EventHandler? Init;
        public event EventHandler? Load;
        public event EventHandler? PreRender;

        internal void RaiseInit() => Init?.Invoke(this, EventArgs.Empty);
        internal void RaiseLoad() => Load?.Invoke(this, EventArgs.Empty);
        internal void RaisePreRender() => PreRender?.Invoke(this, EventArgs.Empty);
    }

    public class Page : TemplateControl, INamingContainer
    {
        private bool validated;
        private bool valid = true;

        public bool IsPostBack { get; internal set; }
        public string Title { get; set; } = "";
        public System.Web.HttpServerUtility Server { get; } = new();
        public System.Web.SessionState.HttpSessionState Session => System.Web.HttpContext.Current!.Session;
        public System.Web.HttpResponse Response => System.Web.HttpContext.Current!.Response;
        public MasterPage? Master { get; internal set; }
        public System.Web.Routing.RouteData RouteData { get; internal set; } = new();
        public System.Web.ModelBinding.ModelStateDictionary ModelState { get; } = new();

        public bool IsValid => validated
            ? valid
            : throw new InvalidOperationException("Page.IsValid cannot be called before validation is performed.");

        public void Validate()
        {
            validated = true;
            valid = true;
            foreach (var validator in Validators(this))
            {
                validator.Validate();
                valid &= validator.IsValid;
            }
        }

        internal static IEnumerable<System.Web.UI.WebControls.BaseValidator> Validators(Control control)
        {
            foreach (var child in control.Controls)
            {
                if (!child.Visible) continue;
                if (child is System.Web.UI.WebControls.BaseValidator validator) yield return validator;
                foreach (var nested in Validators(child)) yield return nested;
            }
        }
    }

    public class MasterPage : TemplateControl, INamingContainer
    {
        public System.Web.HttpServerUtility Server => Page.Server;
        public System.Web.SessionState.HttpSessionState Session => Page.Session;
        public System.Web.HttpResponse Response => Page.Response;
    }

    public class LiteralControl : Control
    {
        public LiteralControl()
        {
        }

        public LiteralControl(string text) => Text = text;

        public string Text { get; set; } = "";
        public override string Render() => Text;
    }
}

namespace System.Web.UI.HtmlControls
{
    public class HtmlForm : System.Web.UI.Control
    {
        internal string PageState { get; set; } = "";

        public override string Render()
        {
            var html = new StringBuilder("<form method=\"post\" id=\"").Append(HtmlEncoder.Default.Encode(ID.Length > 0 ? ID : "aspnetForm"))
                .Append("\"><input type=\"hidden\" name=\"__VIEWSTATE\" value=\"")
                .Append(HtmlEncoder.Default.Encode(PageState)).Append("\" />")
                .Append(RenderChildren());
            if (System.Web.UI.Page.Validators(this).Any())
                html.Append(System.Web.UI.WebControls.BaseValidator.ClientScript);
            return html.Append("</form>").ToString();
        }
    }

    public class HtmlHead : System.Web.UI.Control
    {
        public override string Render() => "<head>" + RenderChildren() + "</head>";
    }

    public class HtmlAnchor : System.Web.UI.Control
    {
        private readonly List<string> order = [];
        private readonly Dictionary<string, string> attributes = new(StringComparer.Ordinal);

        public string HRef { get => Get("href"); set => Set("href", value); }
        public string CssClass { get => Get("class"); set => Set("class", value); }
        public string Title { get => Get("title"); set => Set("title", value); }
        public string Target { get => Get("target"); set => Set("target", value); }

        private string Get(string name) => attributes.GetValueOrDefault(name, "");

        private void Set(string name, string value)
        {
            if (!attributes.ContainsKey(name)) order.Add(name);
            attributes[name] = value;
        }

        public override string Render()
        {
            var html = new StringBuilder("<a");
            if (ID.Length > 0) html.Append(" id=\"").Append(HtmlEncoder.Default.Encode(ClientID)).Append('"');
            foreach (var name in order)
            {
                var value = attributes[name];
                if (name == "href") value = ResolveUrl(value);
                html.Append(' ').Append(name).Append("=\"").Append(HtmlEncoder.Default.Encode(value)).Append('"');
            }
            return html.Append('>').Append(RenderChildren()).Append("</a>").ToString();
        }

        internal override void SaveState(Dictionary<string, string> state)
        {
            base.SaveState(state);
            foreach (var name in order) state["a:" + name] = attributes[name];
        }

        internal override void LoadState(IReadOnlyDictionary<string, string> state)
        {
            base.LoadState(state);
            foreach (var (key, value) in state)
                if (key.StartsWith("a:", StringComparison.Ordinal)) Set(key[2..], value);
        }
    }
}
