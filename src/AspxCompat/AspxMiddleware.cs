using System.Security.Cryptography;
using System.Text.Json;
using System.Web.Routing;
using System.Web.SessionState;
using System.Web.UI;
using System.Web.UI.HtmlControls;
using System.Web.UI.WebControls;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace AspxCompat;

internal sealed record PageState(string Path, Dictionary<string, Dictionary<string, string>> Controls, string[] Buttons);

internal sealed class AspxMiddleware(
    RequestDelegate next,
    AspxCompatibilityOptions options,
    PageCompiler compiler,
    IDataProtectionProvider protection,
    SessionStore sessions)
{
    private readonly IDataProtector protector = protection.CreateProtector("AspxCompat.PageState.v2");

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "";
        var routeData = new RouteData();
        if (!options.Pages.TryGetValue(path, out var file))
        {
            foreach (var route in options.Routes)
            {
                if (route.Match(path) is not { } match) continue;
                file = options.MapPath(route.VirtualPath);
                routeData = match;
                break;
            }
            if (file == null)
            {
                await next(context);
                return;
            }
        }
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsPost(context.Request.Method))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = "GET, POST";
            return;
        }

        var applicationPath = context.Request.PathBase.ToUriComponent() + "/";
        var current = new System.Web.HttpContext(applicationPath, options.RouteUrl);
        System.Web.HttpContext.Current = current;
        HttpSessionState? session = null;
        try
        {
            await ExecuteAsync(context, file, routeData, current, async () =>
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

    private async Task ExecuteAsync(HttpContext context, string file, RouteData routeData, System.Web.HttpContext current, Func<Task> acquireSession)
    {
        var compiled = compiler.Get(file);
        var page = new PageBuilder(compiled, context.RequestServices, options).Build();
        page.RouteData = routeData;
        var master = page.Master;
        var path = context.Request.Path.Value!;
        IFormCollection? form = null;
        PageState? state = null;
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
            if (state?.Path != path || state.Controls == null || state.Buttons == null)
            {
                await BadRequest(context, "Page state does not belong to this page.");
                return;
            }
            if (form.TryGetValue("__EVENTTARGET", out var target) && !StringValues.IsNullOrEmpty(target))
            {
                await BadRequest(context, "Invalid or unsupported postback event.");
                return;
            }
        }

        // The session lock and Session_Start are only needed once the request is known to be valid.
        await acquireSession();

        var initial = Snapshot(page);
        try
        {
            master?.RaiseInit();
            page.RaiseInit();
            Button? clickedButton = null;
            if (form != null && state != null)
            {
                foreach (var (id, control) in StatefulControls(page))
                    if (state.Controls.TryGetValue(id, out var saved))
                        control.LoadState(saved);
                var controls = StatefulControls(page).ToArray();
                foreach (var (id, control) in controls)
                {
                    if (control is not (TextBox or DropDownList) || !form.TryGetValue(id, out var posted)) continue;
                    var input = (WebControl)control;
                    if (!input.Visible || !input.Enabled || input is TextBox { ReadOnly: true }) continue;
                    if (!Single(posted, out var value))
                    {
                        await BadRequest(context, $"Multiple values supplied for '{id}'.");
                        return;
                    }
                    if (input is DropDownList list)
                    {
                        if (!list.LoadPostData(value))
                        {
                            await BadRequest(context, $"Invalid value supplied for '{id}'.");
                            return;
                        }
                    }
                    else input.Text = value;
                }
                var clicked = controls.Where(c => c.Control is Button && form.ContainsKey(c.Id)).ToArray();
                if (clicked.Length > 1 || clicked.Any(c => !state.Buttons.Contains(c.Id, StringComparer.Ordinal) || !Single(form[c.Id], out _)))
                {
                    await BadRequest(context, "Invalid or unsupported postback event.");
                    return;
                }
                clickedButton = (Button?)clicked.SingleOrDefault().Control;
            }
            page.RaiseLoad();
            master?.RaiseLoad();
            if (clickedButton != null)
            {
                if (clickedButton.CausesValidation) page.Validate();
                clickedButton.RaiseClick();
            }
            page.RaisePreRender();
            master?.RaisePreRender();
            PreRender(page);
        }
        catch (System.Web.ResponseEndedException)
        {
        }
        if (current.Response.RedirectLocation is { } location)
        {
            context.Response.StatusCode = StatusCodes.Status302Found;
            context.Response.Headers.Location = location;
            return;
        }

        var changes = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (id, values) in Snapshot(page))
        {
            var before = initial.GetValueOrDefault(id);
            var changed = values.Where(v => before == null || !before.TryGetValue(v.Key, out var old) || old != v.Value)
                .ToDictionary(v => v.Key, v => v.Value);
            if (changed.Count > 0) changes[id] = changed;
        }
        var buttons = StatefulControls(page).Where(c => c.Control is Button { Visible: true, Enabled: true }).Select(c => c.Id).ToArray();
        var protectedState = protector.Protect(JsonSerializer.Serialize(new PageState(path, changes, buttons)));
        SetState(page, protectedState);
        var output = page.Render();
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.WriteAsync(output);
    }

    // Data-bound list items are rebuilt by binding, so they are not walked.
    private static IEnumerable<(string Id, Control Control)> StatefulControls(Control parent)
    {
        foreach (var child in parent.Controls)
        {
            if (child is LiteralControl or PageBuilder.RenderedControl) continue;
            if (child is not MasterPage) yield return (child.UniqueID, child);
            if (child is System.Web.UI.WebControls.ListView) continue;
            foreach (var nested in StatefulControls(child)) yield return nested;
        }
    }

    private static Dictionary<string, Dictionary<string, string>> Snapshot(Page page)
    {
        var snapshot = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (var (id, control) in StatefulControls(page))
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            control.SaveState(values);
            snapshot[id] = values;
        }
        return snapshot;
    }

    private static void PreRender(Control control)
    {
        if (!control.Visible) return;
        control.OnPreRenderControl();
        foreach (var child in control.Controls.ToArray()) PreRender(child);
    }

    private static void SetState(Control control, string state)
    {
        if (control is HtmlForm form) form.PageState = state;
        foreach (var child in control.Controls) SetState(child, state);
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
}
