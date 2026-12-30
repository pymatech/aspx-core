# ASPX compatibility prototype

This prototype executes a small, explicitly supported subset of ASP.NET Web Forms
source in an ASP.NET Core application on .NET 10. It does **not** run .NET
Framework or provide complete Web Forms compatibility. Pages and code-behind
files are read without modification; generated control fields and the compiled
assembly exist only in memory.

## Run

Requires the .NET 10 SDK. From the repository root:

```sh
dotnet run --project examples/Host/Host.csproj
dotnet test tests/AspxCompat.Tests/AspxCompat.Tests.csproj
```

Open `/` at the URL printed by the host to navigate the sample pages.
`/Greeting.aspx` demonstrates a form and postback, `/Counter.aspx` uses an
unmodified Web Application-style code-behind and designer file, and
`/MasterDemo.aspx` demonstrates master-page code-behind, a shared status
control, and a postback, and `/SessionDemo.aspx` demonstrates server
expressions and session state. The
tests use an in-process ASP.NET Core server and run on macOS; they do not need
.NET Framework. They exercise GET, multiple postbacks, designer fields,
lifecycle ordering, DI control registration, state tampering, error reporting,
and fixture integrity.

## Run the eShop catalog application

The unchanged Web Forms pages, masters, code-behind, models, and mock catalog
service from
[eShopModernizing](https://github.com/dotnet-architecture/eShopModernizing)
(MIT license, .NET Framework 4.7.2) run through a separate harness:

```sh
./examples/EShop/fetch-eshop.sh   # pinned revision, into the ignored external/ directory
dotnet run --project examples/EShop
```

Open `/` for the paged catalog list. Create, details, edit, delete, About, and
Contact are linked from there or routed as in the original `RouteConfig`. Set
`ESHOP_ROOT` to use an existing copy of the `eShopLegacyWebForms` project
directory. The eShop tests are skipped when the sources are absent.

The harness declares in code what the application configures elsewhere: page
routes, `Session_Start`, and a singleton `CatalogServiceMock` injected into page
properties (in place of Autofac). `Global.asax` and the Entity Framework data
access are not compiled or run; data is in memory and lost on restart. Only the
asset folders are served.

These **test substitutes are not implementations** of the Framework features:

| Used by the application | Substitute |
| --- | --- |
| `Scripts.Render` | Only `~/bundles/modernizr`, as a single script tag |
| `webopt:BundleReference` | Only `~/Content/css`, as four unbundled stylesheet links |
| `asp:ScriptManager` | jQuery, Bootstrap, and Respond script tags; **Web Forms and MS Ajax client scripts are omitted** |

Unknown bundle paths or script names fail. Output has not been compared with
.NET Framework.

Behavior that comes from the application itself:

- Create and Save check `ModelState.IsValid`, not `Page.IsValid`, so the server
  validators do not stop the handler. Only client script blocks invalid input.
- Details and Delete render stored text in labels without encoding, and the
  create and edit pages disable request validation. Treat this as a stored
  cross-site scripting risk in the original application.
- The mock service attaches a new item's brand and type when the list loads.

## Register pages and controls

```csharp
builder.Services.AddAspxCompatibility(options =>
{
    options.SetApplicationRoot("/absolute/path/to/application");
    options.AddPage("/Greeting.aspx", "/absolute/path/Greeting.aspx");
    options.AddControl<MyControl>("example:MyControl");
    options.AddSourceFile("/absolute/path/Shared/Helper.cs");
    options.AddReference(typeof(MyService).Assembly);
});

var app = builder.Build();
app.UseStaticFiles();
app.UseAspxCompatibility();
```

Registered controls derive from `System.Web.UI.WebControls.WebControl`,
implement `Render()` (returning HTML), and are created using the current
request's DI scope. Register their constructor dependencies with the usual
`builder.Services` methods. The built-in controls listed below are registered
automatically. Only registered pages and routes are served; other requests
continue through the ASP.NET Core pipeline.

Further options:

```csharp
options.AddNamespace("My.Helpers");   // like <pages><namespaces> in web.config
options.AddMarkupSubstitute("vendor:Widget", element => "<div></div>");
options.EnableSession(session => session["User"] = "test", TimeSpan.FromMinutes(20));

// Call after SetApplicationRoot. "{id}" appears in Page.RouteData.Values.
options.MapPageRoute("Details", "Items/Details/{id}", "~/Items/Details.aspx");

// Set public page and master properties from request services.
options.InjectProperties();

// Compile early to register types that exist only in application source.
var application = options.CompileApplication();   // after all AddSourceFile/AddReference calls
builder.Services.AddSingleton(application.GetType("My.IService"), application.GetType("My.Service"));
```

A markup substitute replaces a server element with trusted HTML produced from
its `TagName`, `Attributes`, and `InnerMarkup`. It has no control instance,
lifecycle, state, or events. `EnableSession` takes the equivalent of
`Session_Start`; `Global.asax` is not executed.

Session state is held in the host's memory and objects are stored by reference,
never serialized, so large state objects are not copied per request. It is lost
on restart, is not shared between instances (multiple instances need sticky
routing), and there is no memory limit. Requests for one session run one at a
time. Clients that do not keep cookies get a new session on every request, each
retained until it expires.

CSS and other public assets are served by ASP.NET Core static-file middleware,
not the compatibility runtime. The sample host serves `wwwroot` with
`UseStaticFiles()`, and its pages link to `/css/site.css`. Existing ordinary
relative or absolute asset URLs work when the host serves files at those
URLs. Web Forms `~/` URLs are rewritten only on `link` elements inside a server
`head` and on `<a runat="server">`; bundling is not implemented. Keep
ASPX, code-behind, and other private files outside publicly served directories.

Shared source files are compiled with each page; register only files needed by
those pages, not other pages' code-behind files. `AddReference` accepts an
already loaded assembly with a file location; it does not make .NET Framework
binaries compatible with .NET 10. Dependencies must themselves work on .NET
10 and be loadable by the host. All registered source and referenced code is
trusted and runs with the host's permissions.

## Inventory a Web Forms application

```sh
dotnet run --project tools/AspxCompat.Inventory -- /path/to/legacy/application
```

The tool reads the directory without modifying it and prints JSON with counts
and file/line locations for markup controls, directives, server expressions,
server script blocks, and `System.Web` using directives.  It ignores `.git`,
`bin`, `obj`, and symbolic links. Names are normalized to lower case. This is a
lexical inventory, not a compiler or compatibility guarantee: it cannot
identify every API dependency and may misclassify unusual markup or C# comments.
Reports can contain sensitive file names; handle them as application data.

As a baseline, the unchanged eShopModernizing Web Forms application at revision
`63bc9ec4414d7e281dc9f9d7bdcf70030950457d` scans as 11 markup files and 36 C#
files. Its seven main pages run here (see above); the unused mobile master and
view switcher have not been tried.

## Current supported subset

- One C# `Page` directive, with `Inherits`, `CodeFile` or `CodeBehind`,
  `Language`, and optionally `AutoEventWireup`, `Title`, and `MasterPageFile`.
  `ValidateRequest` and `Debug` are accepted and have no effect. The
  code-behind must be a C# partial class in a file alongside the page.
- `<%: %>` (HTML encoded) and `<%= %>` expressions, `<%# %>` and `<%#: %>`
  data binding (with a typed `Item` in a `ListView` item template), and
  `<%-- --%>` comments. In server control attributes, only `<%# %>` and
  `<%$ RouteUrl:RouteName=... %>` are supported. `<% %>` code blocks, other
  resource expressions, and `Eval`/`DataBinder` are not.
- Controls: `asp:Label`, `TextBox`, `Button`, `HyperLink`, `Image`,
  `DropDownList` (including `DataSource` and `SelectMethod`), `ListView`
  (layout, item, and empty-data templates), `PlaceHolder`,
  `ContentPlaceHolder`, `RequiredFieldValidator`, and `RangeValidator`; server
  `head`, `<a runat="server">`, and one server `form`. Only the properties
  implemented on these classes can be set; others fail.
- Page and master code-behind fields, including existing designer files.
  Missing fields are generated in memory and incompatible types fail.
- One level of master page, with `asp:Content` and default placeholder
  content. Masters and placeholders are naming containers, so posted names and
  client IDs look like `ctl00$MainContent$Name` and `MainContent_Name`.
  Set the application root in code to resolve `~/` master paths. Relative
  master paths must remain inside that root (or the page's directory if no
  root was configured). Code-behind filenames are matched case-insensitively
  if there is no exact match, with ambiguous matches rejected.
- Page routes, `RouteData`, `GetRouteUrl`, `ResolveUrl`, `Response.Redirect`,
  `ModelState` (always valid unless code adds errors), `Page.IsValid`,
  `Page.Session`, `Server` encoding, and `VirtualPathUtility.ToAbsolute`.
- Init, saved state and posted values, Load, validation and button click, then
  PreRender. Init runs on the master first; Load and PreRender run on the page
  first. This is a limited lifecycle, not full Web Forms behavior.
- A protected, page-bound hidden field holding the properties that changed
  since the page was built, and the permitted button IDs. Missing, altered,
  cross-page, or duplicate state, unknown drop-down values, and invalid button
  events are rejected. This is a prototype-specific format, **not** Web Forms
  view state or event validation interoperability.
- `ListView` items are not kept in page state. A postback must bind the list
  again, or rendering fails. Input controls, buttons, and validators inside
  data-bound templates are rejected, so item commands are not supported.
- Validators use a small inline script in place of `WebUIValidation.js`.
  `Currency` checks in the browser assume `en-US` number formatting.

`Label.Text` is rendered as HTML, matching the relevant Web Forms behavior.
Encode untrusted text explicitly, as in the example. Static markup and custom
control rendering are the application's responsibility.

Pages are compiled on their first request and cached for the lifetime of the
host; restart after changing source. Diagnostics include file and line numbers
for supported parser errors and C# compilation errors. Compilation references
the .NET runtime, the compatibility library, registered control assemblies,
and explicitly registered assemblies.

Server code blocks, additional directives, nested master pages, user controls,
`GridView` and `Repeater`, `__doPostBack` events (such as `AutoPostBack`),
dynamic controls, `Request`, `Global.asax`, full lifecycle behavior, and
existing framework assemblies are not implemented. Unsupported constructs
should not be assumed to work; C# features depending on unimplemented APIs
produce compilation errors. Web application projects using `CodeBehind` also
need the referenced source file available to this prototype.

## Security and production status

**Experimental only; do not expose this prototype to untrusted users.** Page
source and registered controls execute as unrestricted code in the host process.
ASP.NET Core Data Protection authenticates the prototype's state, but it does
not bind it to a user or prevent replay or cross-site request forgery. Request
validation, authorization, full event validation, and other Web Forms security
semantics have not been implemented. Configure persistent/shared Data Protection
keys if experimenting across host restarts or instances. Treat compilation
errors as sensitive and use appropriate production error handling.
Hidden page state grows with control text; keep large objects in session, which
stays on the server. The session cookie is `HttpOnly` and `SameSite=Lax`, and
marked `Secure` only on HTTPS requests.

## Next milestones

1. Compare representative fixtures against .NET Framework 4.8 on Windows,
   including emitted IDs, lifecycle order, post data, and state semantics.
2. Run the inventory tool on the target application to rank missing features.
3. Implement `__doPostBack` events, `Repeater`/`GridView` with item commands,
   user controls, and the common `Request` APIs, in the order the inventory shows.
4. Add CSRF protection and request validation.
5. Add additional controls and APIs only as required by measured
   compatibility tests. Maintain a documented support matrix.
