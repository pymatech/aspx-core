using System.Text.Encodings.Web;

namespace System.Web.UI
{
    public class Control
    {
        public string ID { get; set; } = "";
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

    public class Page : TemplateControl
    {
        public bool IsPostBack { get; internal set; }
        public string Title { get; set; } = "";
        public System.Web.HttpServerUtility Server { get; } = new();
        public System.Web.SessionState.HttpSessionState Session => System.Web.HttpContext.Current!.Session;
        public MasterPage? Master { get; internal set; }
    }

    public class MasterPage : TemplateControl
    {
        public Page Page { get; internal set; } = null!;
        public System.Web.HttpServerUtility Server => Page.Server;
        public System.Web.SessionState.HttpSessionState Session => Page.Session;
    }
}

namespace System.Web.UI.WebControls
{
    public class ContentPlaceHolder : System.Web.UI.Control
    {
    }

    public abstract class WebControl : System.Web.UI.Control
    {
        public string Text { get; set; } = "";
        public string CssClass { get; set; } = "";
        public abstract string Render();

        protected static string Attribute(string value) => HtmlEncoder.Default.Encode(value);
        protected string CssClassAttribute() => string.IsNullOrEmpty(CssClass) ? "" : $" class=\"{Attribute(CssClass)}\"";
    }

    public class Label : WebControl
    {
        public override string Render() => $"<span id=\"{Attribute(ID)}\"{CssClassAttribute()}>{Text}</span>";
    }

    public class TextBox : WebControl
    {
        public override string Render() => $"<input name=\"{Attribute(ID)}\" type=\"text\" id=\"{Attribute(ID)}\" value=\"{Attribute(Text)}\"{CssClassAttribute()} />";
    }

    public class Button : WebControl
    {
        public event EventHandler? Click;
        internal void RaiseClick() => Click?.Invoke(this, EventArgs.Empty);
        public override string Render() => $"<input type=\"submit\" name=\"{Attribute(ID)}\" value=\"{Attribute(Text)}\" id=\"{Attribute(ID)}\"{CssClassAttribute()} />";
    }
}
