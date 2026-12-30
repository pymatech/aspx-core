using System.Text;
using System.Text.RegularExpressions;
using AspxCompat;
using Microsoft.Extensions.FileProviders;

namespace EShopHarness;

/// <summary>
/// Everything needed to run the unchanged eShopLegacyWebForms pages with the application's
/// own mock catalog service, registered in code. The substitutes stand in for .NET
/// Framework-only packages and are test aids, not implementations of bundling or ScriptManager.
/// </summary>
public static class EShopCompatibility
{
    public const string Revision = "63bc9ec4414d7e281dc9f9d7bdcf70030950457d";
    private static readonly string[] AssetDirectories = ["Content", "Scripts", "images", "fonts", "Pics"];

    // The Entity Framework files in these folders are not needed by the mock service.
    private static readonly string[] SourceFiles =
    [
        "Models/CatalogItem.cs",
        "Models/CatalogBrand.cs",
        "Models/CatalogType.cs",
        "Models/Infrastructure/PreconfiguredData.cs",
        "Services/ICatalogService.cs",
        "Services/CatalogServiceMock.cs",
        "ViewModel/PaginatedItemsViewModel.cs"
    ];

    private static readonly string[] Pages =
    [
        "Default.aspx", "About.aspx", "Contact.aspx",
        "Catalog/Create.aspx", "Catalog/Details.aspx", "Catalog/Edit.aspx", "Catalog/Delete.aspx"
    ];

    public static IServiceCollection AddEShopCompatibility(this IServiceCollection services, string applicationRoot) =>
        services.AddAspxCompatibility(options =>
        {
            options.SetApplicationRoot(applicationRoot);
            foreach (var page in Pages)
                options.AddPage("/" + page, Path.Combine(applicationRoot, page));
            foreach (var source in SourceFiles)
                options.AddSourceFile(Path.Combine(applicationRoot, source));
            options.AddReference(typeof(log4net.ILog).Assembly);
            options.AddReference(typeof(System.Web.Optimization.Scripts).Assembly);
            options.AddNamespace("System.Web.Optimization");

            // Stands in for the Autofac modules: a singleton mock service, injected into page properties.
            var application = options.CompileApplication();
            services.AddSingleton(
                application.GetType("eShopLegacyWebForms.Services.ICatalogService"),
                application.GetType("eShopLegacyWebForms.Services.CatalogServiceMock"));
            options.InjectProperties();

            // Mirrors App_Start/RouteConfig.cs.
            options.MapPageRoute("Default", "", "~/Default.aspx");
            options.MapPageRoute("ProductsByPageRoute", "Default/index/{index}/size/{size}", "~/Default.aspx");
            options.MapPageRoute("CreateProductRoute", "Catalog/Create", "~/Catalog/Create.aspx");
            options.MapPageRoute("EditProductRoute", "Catalog/Edit/{id}", "~/Catalog/Edit.aspx");
            options.MapPageRoute("ProductDetailsRoute", "Catalog/Details/{id}", "~/Catalog/Details.aspx");
            options.MapPageRoute("DeleteProductRoute", "Catalog/Delete/{id}", "~/Catalog/Delete.aspx");

            // Mirrors Session_Start in the application's Global.asax.cs, which is not compiled.
            options.EnableSession(session =>
            {
                session["MachineName"] = Environment.MachineName;
                session["SessionStartTime"] = DateTime.Now;
            });
            options.AddMarkupSubstitute("webopt:BundleReference", RenderStyleBundle);
            options.AddMarkupSubstitute("asp:ScriptManager", RenderScriptManager);
        });

    public static IApplicationBuilder UseEShopAssets(this IApplicationBuilder app, string applicationRoot)
    {
        // Only asset folders are public; the application root holds source and configuration.
        foreach (var directory in AssetDirectories)
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(Path.GetFullPath(Path.Combine(applicationRoot, directory))),
                RequestPath = "/" + directory
            });
        return app.Use(async (context, next) =>
        {
            if (context.Request.Path != "/favicon.ico")
            {
                await next(context);
                return;
            }
            context.Response.ContentType = "image/x-icon";
            await context.Response.SendFileAsync(Path.GetFullPath(Path.Combine(applicationRoot, "favicon.ico")));
        });
    }

    // Matches the "~/Content/css" StyleBundle in App_Start/BundleConfig.cs, unbundled as in debug mode.
    private static string RenderStyleBundle(MarkupElement element)
    {
        var path = element.Attributes.GetValueOrDefault("Path");
        if (path != "~/Content/css")
            throw new NotSupportedException($"No substitute is defined for style bundle '{path}'.");
        var html = new StringBuilder();
        foreach (var file in new[] { "bootstrap.css", "custom.css", "base.css", "site.css" })
            html.Append("<link href=\"").Append(System.Web.VirtualPathUtility.ToAbsolute("~/Content/" + file))
                .Append("\" rel=\"stylesheet\" />\n");
        return html.ToString();
    }

    private static string RenderScriptManager(MarkupElement element)
    {
        var html = new StringBuilder("<!-- ScriptManager substitute: Web Forms client scripts are omitted -->\n");
        foreach (Match reference in Regex.Matches(element.InnerMarkup, "<asp:ScriptReference\\s+Name=\"([^\"]+)\""))
        {
            var name = reference.Groups[1].Value;
            var file = name switch
            {
                "jquery" => "jquery-3.3.1.js",
                "bootstrap" => "bootstrap.js",
                "respond" => "respond.js",
                "MsAjaxBundle" or "WebFormsBundle" or "WebForms.js" or "WebUIValidation.js" or "MenuStandards.js"
                    or "GridView.js" or "DetailsView.js" or "TreeView.js" or "WebParts.js" or "Focus.js" => null,
                _ => throw new NotSupportedException($"No substitute is defined for script reference '{name}'.")
            };
            if (file != null)
                html.Append("<script src=\"").Append(System.Web.VirtualPathUtility.ToAbsolute("~/Scripts/" + file))
                    .Append("\"></script>\n");
        }
        return html.ToString();
    }
}
