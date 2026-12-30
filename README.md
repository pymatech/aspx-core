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
control, and a postback. The
tests use an in-process ASP.NET Core server and run on macOS; they do not need
.NET Framework. They exercise GET, multiple postbacks, designer fields,
lifecycle ordering, DI control registration, state tampering, error reporting,
and fixture integrity.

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
implement `Render()`, and are created using the current request's DI scope.
Register their constructor dependencies with the usual `builder.Services`
methods. Built-in `asp:Label`, `asp:TextBox`, and `asp:Button` are registered
automatically. Only explicitly registered routes are served; other requests
continue through the ASP.NET Core pipeline.

CSS and other public assets are served by ASP.NET Core static-file middleware,
not the compatibility runtime. The sample host serves `wwwroot` with
`UseStaticFiles()`, and its pages link to `/css/site.css`. Existing ordinary
relative or absolute asset URLs work when the host serves files at those
URLs; Web Forms `~/` URL rewriting and bundling are not implemented. Keep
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
server script blocks, and `System.Web` using directives. It ignores `.git`,
`bin`, `obj`, and symbolic links. Names are normalized to lower case. This is a
lexical inventory, not a compiler or compatibility guarantee: it cannot
identify every API dependency and may misclassify unusual markup or C# comments.
Reports can contain sensitive file names; handle them as application data.

As a baseline, the unchanged eShopModernizing Web Forms application at revision
`63bc9ec4414d7e281dc9f9d7bdcf70030950457d` scans as 11 markup files and 36 C#
files. It uses master pages, data-bound expressions, validators, and controls
not yet supported by this runtime; **the application does not yet run here**.

## Current supported subset

- One C# `Page` directive, with `Inherits`, `CodeFile` or `CodeBehind`,
  `Language`, and optionally `AutoEventWireup`. The code-behind must be a C#
  partial class in a file alongside the page.
- Literal HTML, one `<form runat="server">`, and empty `asp:Label`,
  `asp:TextBox`, and `asp:Button` controls with quoted attributes. Controls
  support `ID`, `Text`, `CssClass`, and `runat`; buttons also support `OnClick`. Explicit
  empty closing tags or self-closing tags are accepted. Server controls must
  have unique C# identifier IDs inside the form.
- Existing `<page>.aspx.designer.cs` fields are compiled alongside the
  code-behind; missing control fields are generated in memory. Incompatible
  field types fail explicitly.
- A `.master` page may contain a server form and named
  `asp:ContentPlaceHolder` elements. A page may fill those with
  `asp:Content`, including supported page controls; an unfilled placeholder
  renders its default content. Masters with a C# `CodeBehind` or `CodeFile`
  and `Inherits` also support the same flat controls and designer fields as
  pages. Master and page controls must have distinct IDs; naming containers
  are not implemented. Markup-only masters cannot contain master-owned server
  controls. `Page.Master` and `MasterPage.Page` link the two instances.
  Set the application root in code to resolve `~/` master paths. Relative
  master paths must remain inside that root (or the page's directory if no
  root was configured). Code-behind filenames are matched case-insensitively
  if there is no exact match, with ambiguous matches rejected.
- `Page.IsPostBack`, `Server.HtmlEncode`,
  automatic `Page_Init`, `Page_Load`, and `Page_PreRender`, and button click
  handlers. The prototype raises Init, restores saved text and posted text,
  raises Load and the clicked button event, then raises PreRender. With a
  master, Init runs on the master first; Load and PreRender run on the page
  first. This is a limited lifecycle, not full Web Forms behavior.
- A protected, page-bound hidden field for control text, CSS classes, and
  permitted button IDs. Missing, altered, cross-page, or duplicate state and invalid button
  events are rejected. This is a prototype-specific format, **not** Web Forms
  view state or event validation interoperability.

`Label.Text` is rendered as HTML, matching the relevant Web Forms behavior.
Encode untrusted text explicitly, as in the example. Static markup and custom
control rendering are the application's responsibility.

Pages are compiled on their first request and cached for the lifetime of the
host; restart after changing source. Diagnostics include file and line numbers
for supported parser errors and C# compilation errors. Compilation references
the .NET runtime, the compatibility library, registered control assemblies,
and explicitly registered assemblies.

Inline server code and expressions, additional directives, nested master pages, user
controls, nested server controls, HTML server controls,
arbitrary control properties/events, binding, validators, naming containers,
session, request/response APIs, full lifecycle behavior, and existing framework
assemblies are not implemented. Unsupported constructs should not be assumed to work; C#
features depending on unimplemented APIs produce compilation errors. Web
application projects using `CodeBehind` also need the referenced source file
available to this prototype.

## Security and production status

**Experimental only; do not expose this prototype to untrusted users.** Page
source and registered controls execute as unrestricted code in the host process.
ASP.NET Core Data Protection authenticates the prototype's state, but it does
not bind it to a user or prevent replay or cross-site request forgery. Request
validation, authorization, full event validation, and other Web Forms security
semantics have not been implemented. Configure persistent/shared Data Protection
keys if experimenting across host restarts or instances. Treat compilation
errors as sensitive and use appropriate production error handling.
The prototype has no session or server-side state store; its hidden state grows
with control text and is not a solution for a multi-megabyte application state
object.

## Next milestones

1. Compare representative fixtures against .NET Framework 4.8 on Windows,
   including emitted IDs, lifecycle order, post data, and state semantics.
2. Extend master pages, expressions, and application APIs as needed to run a
   simple eShop page unchanged; explicitly configure any test-only substitutes.
3. Implement naming containers, dynamic controls, state and event semantics,
   and security protections before adding data-bound controls.
4. Add additional controls and APIs only as required by measured
   compatibility tests. Maintain a documented support matrix.
