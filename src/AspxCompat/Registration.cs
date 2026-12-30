using Microsoft.AspNetCore.Builder;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Web.SessionState;
using System.Web.UI.WebControls;

namespace AspxCompat;

public sealed record MarkupElement(string TagName, IReadOnlyDictionary<string, string> Attributes, string InnerMarkup);

public sealed class AspxCompatibilityOptions
{
    internal Dictionary<string, string> Pages { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, Type> Controls { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal List<PageRoute> Routes { get; } = [];
    internal List<string> SourceFiles { get; } = [];
    private Lazy<ApplicationAssembly>? application;
    internal ApplicationAssembly? Application =>
        SourceFiles.Count == 0 ? null : (application ??= new(() => PageCompiler.CompileApplication(this))).Value;
    internal bool PropertyInjection { get; private set; }
    internal List<Assembly> References { get; } = [];
    internal Dictionary<string, Func<MarkupElement, string>> Substitutes { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal List<string> Namespaces { get; } = [];
    internal bool SessionEnabled { get; private set; }
    internal Action<HttpSessionState>? SessionStart { get; private set; }
    internal TimeSpan SessionTimeout { get; private set; }
    internal string? ApplicationRoot { get; private set; }

    /// <summary>
    /// Replaces an otherwise unsupported server element with host-supplied HTML.
    /// The output is not encoded.
    /// </summary>
    public void AddMarkupSubstitute(string tagName, Func<MarkupElement, string> render)
    {
        if (string.IsNullOrWhiteSpace(tagName) || !tagName.Contains(':'))
            throw new ArgumentException("Element names must include a tag prefix.", nameof(tagName));
        ArgumentNullException.ThrowIfNull(render);
        Substitutes.Add(tagName, render);
    }

    /// <summary>Imports a namespace into server expressions, like web.config pages/namespaces.</summary>
    public void AddNamespace(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Split('.').Any(part => !SyntaxFacts.IsValidIdentifier(part)))
            throw new ArgumentException("A C# namespace name is required.", nameof(name));
        Namespaces.Add(name);
    }

    /// <summary>Enables in-process session state; objects are stored by reference and never serialized.</summary>
    public void EnableSession(Action<HttpSessionState>? onStart = null, TimeSpan? timeout = null)
    {
        SessionEnabled = true;
        SessionStart = onStart;
        SessionTimeout = timeout ?? TimeSpan.FromMinutes(20);
    }

    public void SetApplicationRoot(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!Directory.Exists(fullPath))
            throw new DirectoryNotFoundException($"The application root was not found: {fullPath}");
        ApplicationRoot = fullPath;
    }

    public void AddPage(string requestPath, string aspxPath)
    {
        if (!requestPath.StartsWith('/') || requestPath.Contains('?') || requestPath.Contains('#'))
            throw new ArgumentException("Page routes must be absolute URL paths without a query or fragment.", nameof(requestPath));
        Pages.Add(requestPath, Path.GetFullPath(aspxPath));
    }

    /// <summary>Maps a URL pattern such as "Catalog/Edit/{id}" to a page, like RouteCollection.MapPageRoute.</summary>
    public void MapPageRoute(string routeName, string routeUrl, string physicalFile)
    {
        if (ApplicationRoot == null)
            throw new InvalidOperationException("Call SetApplicationRoot before mapping page routes.");
        if (Routes.Any(r => r.Name.Equals(routeName, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"A route named '{routeName}' is already registered.", nameof(routeName));
        Routes.Add(PageRoute.Create(routeName, routeUrl, physicalFile));
    }

    internal string MapPath(string virtualPath) => Path.GetFullPath(virtualPath[2..], ApplicationRoot!);

    internal string RouteUrl(string routeName, object? parameters, string applicationPath) =>
        Routes.FirstOrDefault(r => r.Name.Equals(routeName, StringComparison.OrdinalIgnoreCase))?.Url(parameters, applicationPath)
        ?? throw new InvalidOperationException($"No route named '{routeName}' is registered.");

    /// <summary>
    /// Sets public properties declared by page and master code-behind from request services,
    /// like container property injection in Web Forms applications.
    /// </summary>
    public void InjectProperties() => PropertyInjection = true;

    /// <summary>
    /// Compiles the shared source files now and returns the assembly, so its types can be
    /// registered with dependency injection. No source files can be added afterwards.
    /// </summary>
    public Assembly CompileApplication() =>
        Application?.Assembly ?? throw new InvalidOperationException("Add source files before compiling the application.");

    public void AddControl<T>(string tagName) where T : WebControl
    {
        if (string.IsNullOrWhiteSpace(tagName) || !tagName.Contains(':'))
            throw new ArgumentException("Control names must include a tag prefix.", nameof(tagName));
        Controls.Add(tagName, typeof(T));
    }

    public void AddSourceFile(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!fullPath.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Source files must be C# files.", nameof(path));
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The shared source file was not found.", fullPath);
        if (application != null)
            throw new InvalidOperationException("Source files cannot be added after the application is compiled.");
        SourceFiles.Add(fullPath);
    }

    public void AddReference(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (assembly.IsDynamic || string.IsNullOrEmpty(assembly.Location))
            throw new ArgumentException("The reference must be a loaded assembly with a file location.", nameof(assembly));
        References.Add(assembly);
    }
}

public static class AspxCompatibilityExtensions
{
    public static IServiceCollection AddAspxCompatibility(this IServiceCollection services, Action<AspxCompatibilityOptions> configure)
    {
        var options = new AspxCompatibilityOptions();
        options.AddControl<Label>("asp:Label");
        options.AddControl<TextBox>("asp:TextBox");
        options.AddControl<Button>("asp:Button");
        options.AddControl<HyperLink>("asp:HyperLink");
        options.AddControl<Image>("asp:Image");
        options.AddControl<DropDownList>("asp:DropDownList");
        options.AddControl<RequiredFieldValidator>("asp:RequiredFieldValidator");
        options.AddControl<RangeValidator>("asp:RangeValidator");
        options.Controls.Add("asp:ListView", typeof(ListView));
        configure(options);
        services.AddSingleton(options);
        services.AddDataProtection();
        services.AddSingleton<PageCompiler>();
        services.AddSingleton<SessionStore>();
        return services;
    }

    public static IApplicationBuilder UseAspxCompatibility(this IApplicationBuilder app) =>
        app.UseMiddleware<AspxMiddleware>();
}
