using AspxCompat;
using EShopHarness;
using log4net;
using log4net.Config;

var builder = WebApplication.CreateBuilder(args);
var root = Path.GetFullPath(
    Environment.GetEnvironmentVariable("ESHOP_ROOT") is { Length: > 0 } configured
        ? configured
        : Path.Combine(builder.Environment.ContentRootPath,
            "../../external/eShopModernizing/eShopLegacyWebFormsSolution/src/eShopLegacyWebForms"));
if (!File.Exists(Path.Combine(root, "About.aspx")))
    throw new DirectoryNotFoundException(
        $"eShopLegacyWebForms was not found at '{root}'. Run examples/EShop/fetch-eshop.sh or set ESHOP_ROOT.");

BasicConfigurator.Configure(LogManager.GetRepository(typeof(Program).Assembly));
builder.Services.AddEShopCompatibility(root);

var app = builder.Build();
app.UseEShopAssets(root);
app.UseAspxCompatibility();
// Harness convenience: Default.aspx is not supported yet.
app.MapGet("/", () => Results.Redirect("/About.aspx"));
app.Run();
