using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using System.Web.SessionState;
using System.Web.UI;
using System.Web.UI.WebControls;

namespace AspxCompat;

internal sealed record PageState(string Path, Dictionary<string, string> Values, string[] Buttons, Dictionary<string, string>? CssClasses = null);

internal sealed class AspxMiddleware(
    RequestDelegate next,
    AspxCompatibilityOptions options,
    PageCompiler compiler,
    IDataProtectionProvider protection,
    SessionStore sessions)
{
    private readonly IDataProtector protector = protection.CreateProtector("AspxCompat.PageState.v1");
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    public async Task InvokeAsync(HttpContext context)
    {
        if (!options.Pages.TryGetValue(context.Request.Path.Value ?? "", out var file))
        {
            await next(context);
            return;
        }
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsPost(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = "GET, POST";
            return;
        }

        var applicationPath = context.Request.PathBase.ToUriComponent() + "/";
        var current = new System.Web.HttpContext(applicationPath);
        System.Web.HttpContext.Current = current;
        HttpSessionState? session = null;
        try
        {
            await ExecuteAsync(context, file, applicationPath, async () =>
            {
                if (options.SessionEnabled)
                    session = await sessions.AcquireAsync(context, current);
            });
        }
        finally
        {
            if (session != null) sessions.Release(session);
            System.Web.HttpContext.Current = null;
        }
    }

    private async Task ExecuteAsync(HttpContext context, string file, string applicationPath, Func<Task> acquireSession)
    {
        var compiled = compiler.Get(file);
        var page = (Page)ActivatorUtilities.CreateInstance(context.RequestServices, compiled.PageType);
        page.Title = compiled.Markup.Title;
        var master = compiled.MasterType != null
            ? (MasterPage)ActivatorUtilities.CreateInstance(context.RequestServices, compiled.MasterType)
            : compiled.Markup.HasMaster ? new MasterPage() : null;
        if (master != null)
        {
            page.Master = master;
            master.Page = page;
            foreach (var id in compiled.Markup.Master?.Placeholders ?? [])
                BindField(master, id, new ContentPlaceHolder { ID = id });
        }
        var controls = new Dictionary<string, WebControl>(StringComparer.OrdinalIgnoreCase);
        foreach (var definition in compiled.Markup.Controls)
        {
            var control = (WebControl)ActivatorUtilities.CreateInstance(context.RequestServices, definition.Type);
            control.ID = definition.Id;
            control.Text = definition.Text;
            control.CssClass = definition.CssClass;
            controls.Add(control.ID, control);
            TemplateControl owner = definition.IsMaster ? master! : page;
            BindField(owner, control.ID, control);
            if (definition.ClickHandler != null && control is Button button)
                button.Click += Handler(owner, definition.ClickHandler);
        }
        if (compiled.Markup.AutoEventWireup)
        {
            WireIfPresent(page, "Page_Init", h => page.Init += h);
            WireIfPresent(page, "Page_Load", h => page.Load += h);
            WireIfPresent(page, "Page_PreRender", h => page.PreRender += h);
        }
        if (master != null && compiled.Markup.Master?.AutoEventWireup == true)
        {
            WireIfPresent(master, "Page_Init", h => master.Init += h);
            WireIfPresent(master, "Page_Load", h => master.Load += h);
            WireIfPresent(master, "Page_PreRender", h => master.PreRender += h);
        }

        var route = context.Request.Path.Value!;
        IFormCollection? form = null;
        PageState? state = null;
        Button? clickedButton = null;
        page.IsPostBack = HttpMethods.IsPost(context.Request.Method);
        if (page.IsPostBack)
        {
            if (!context.Request.HasFormContentType)
            {
                await BadRequest(context, "A form-encoded postback is required.");
                return;
            }
            form = await context.Request.ReadFormAsync();
            if (!Single(form["__VIEWSTATE"], out var token))
            {
                await BadRequest(context, "A single page state field is required.");
                return;
            }
            try
            {
                state = JsonSerializer.Deserialize<PageState>(protector.Unprotect(token));
            }
            catch (Exception ex) when (ex is CryptographicException or JsonException or FormatException)
            {
                await BadRequest(context, "Invalid page state.");
                return;
            }
            if (state?.Path != route || state.Values == null || state.Buttons == null)
            {
                await BadRequest(context, "Page state does not belong to this page.");
                return;
            }
            var clicked = controls.Values.OfType<Button>().Where(b => form.ContainsKey(b.ID)).ToArray();
            if ((form.TryGetValue("__EVENTTARGET", out var target) && !StringValues.IsNullOrEmpty(target)) ||
                clicked.Length > 1 || clicked.Any(b => !state.Buttons.Contains(b.ID, StringComparer.OrdinalIgnoreCase) || !Single(form[b.ID], out _)))
            {
                await BadRequest(context, "Invalid or unsupported postback event.");
                return;
            }
            clickedButton = clicked.SingleOrDefault();
        }

        // The session lock and Session_Start are only needed once the request is known to be valid.
        await acquireSession();

        master?.RaiseInit();
        page.RaiseInit();
        if (form != null && state != null)
        {
            foreach (var control in controls.Values)
            {
                if (state.Values.TryGetValue(control.ID, out var value)) control.Text = value;
                if (state.CssClasses?.TryGetValue(control.ID, out var cssClass) == true) control.CssClass = cssClass;
                if (control is TextBox && form.TryGetValue(control.ID, out var posted))
                {
                    if (!Single(posted, out var text))
                    {
                        await BadRequest(context, $"Multiple values supplied for '{control.ID}'.");
                        return;
                    }
                    control.Text = text;
                }
            }
        }
        page.RaiseLoad();
        master?.RaiseLoad();
        clickedButton?.RaiseClick();
        page.RaisePreRender();
        master?.RaisePreRender();

        var nextState = new PageState(route,
            controls.Values.ToDictionary(c => c.ID, c => c.Text, StringComparer.OrdinalIgnoreCase),
            controls.Values.OfType<Button>().Select(b => b.ID).ToArray(),
            controls.Values.ToDictionary(c => c.ID, c => c.CssClass, StringComparer.OrdinalIgnoreCase));
        var protectedState = protector.Protect(JsonSerializer.Serialize(nextState));
        var output = new StringBuilder();
        foreach (var part in compiled.Markup.Parts)
        {
            switch (part)
            {
                case LiteralPart literal: output.Append(literal.Text); break;
                case FormStartPart start:
                    output.Append("<form method=\"post\" id=\"").Append(HtmlEncoder.Default.Encode(start.Id))
                        .Append("\"><input type=\"hidden\" name=\"__VIEWSTATE\" value=\"")
                        .Append(HtmlEncoder.Default.Encode(protectedState)).Append("\" />");
                    break;
                case FormEndPart: output.Append("</form>"); break;
                case ControlPart control: output.Append(controls[control.Control.Id].Render()); break;
                case ApplicationRootPart: output.Append(HtmlEncoder.Default.Encode(applicationPath)); break;
                case TitlePart title:
                    output.Append(page.Title.Length > 0 ? WebUtility.HtmlEncode(page.Title) : title.Fallback);
                    break;
                case SubstitutePart substitute:
                    output.Append(options.Substitutes[substitute.Element.TagName](substitute.Element));
                    break;
                case ExpressionPart expression:
                    var value = compiled.Expressions[expression.Index].Invoke(
                        expression.IsMaster ? master : page, BindingFlags.DoNotWrapExceptions, null, null, null);
                    // HtmlEncode(object) leaves IHtmlString values unencoded.
                    output.Append(expression.Encode || value is System.Web.IHtmlString
                        ? System.Web.HttpUtility.HtmlEncode(value)
                        : value?.ToString());
                    break;
            }
        }
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(output.ToString());
    }

    private static bool Single(StringValues values, out string value)
    {
        value = values.Count == 1 ? values[0] ?? "" : "";
        return values.Count == 1;
    }

    private static Task BadRequest(HttpContext context, string message)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return context.Response.WriteAsync(message);
    }

    private static void BindField(TemplateControl owner, string id, Control control)
    {
        var field = owner.GetType().GetField(id, InstanceMembers)
            ?? throw new InvalidOperationException($"Control field '{id}' was not found on {owner.GetType().FullName}.");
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
}
