using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;
using System.Web.UI.WebControls;

namespace AspxCompat;

public sealed class AspxCompatibilityOptions
{
    internal Dictionary<string, string> Pages { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string, Type> Controls { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal List<string> SourceFiles { get; } = [];
    internal List<Assembly> References { get; } = [];
    internal string? ApplicationRoot { get; private set; }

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
        configure(options);
        services.AddSingleton(options);
        services.AddDataProtection();
        services.AddSingleton<PageCompiler>();
        return services;
    }

    public static IApplicationBuilder UseAspxCompatibility(this IApplicationBuilder app) =>
        app.UseMiddleware<AspxMiddleware>();
}
