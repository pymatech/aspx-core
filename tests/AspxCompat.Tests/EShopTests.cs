using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AspxCompat;
using EShopHarness;
using log4net;
using log4net.Appender;
using log4net.Config;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AspxCompat.Tests;

public sealed class EShopFactAttribute : FactAttribute
{
    public static string Root { get; } = Path.GetFullPath(
        Environment.GetEnvironmentVariable("ESHOP_ROOT") is { Length: > 0 } configured
            ? configured
            : Path.Combine(AppContext.BaseDirectory,
                "../../../../../external/eShopModernizing/eShopLegacyWebFormsSolution/src/eShopLegacyWebForms"));

    public EShopFactAttribute()
    {
        if (!File.Exists(Path.Combine(Root, "About.aspx")))
            Skip = "eShop sources not found. Run examples/EShop/fetch-eshop.sh or set ESHOP_ROOT.";
    }
}

public sealed class EShopTests
{
    private static string Root => EShopFactAttribute.Root;

    private static IHost CreateServer() =>
        new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services => services.AddEShopCompatibility(Root))
            .Configure(app =>
            {
                app.UseEShopAssets(Root);
                app.UseAspxCompatibility();
            })).Start();

    private static Dictionary<string, string> HashSources() =>
        Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories)
            .ToDictionary(file => file, file => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))));

    [EShopFact]
    public async Task Unchanged_About_page_runs_with_its_real_master_and_codebehind()
    {
        var before = HashSources();
        var log = new MemoryAppender();
        BasicConfigurator.Configure(LogManager.GetRepository(typeof(EShopCompatibility).Assembly), log);
        using var server = CreateServer();
        using var client = server.GetTestClient();

        using var response = await client.GetAsync("/About.aspx");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Contains("<title>About - Catalog manager (Web Forms)</title>", html);
        Assert.Contains("<h2>About.</h2>", html);
        Assert.Contains("Your application description page.", html);
        Assert.Contains("Catalog manager <span>(Web Forms)</span>", html);
        Assert.Contains("<script src=\"/Scripts/modernizr-2.8.3.js\"></script>", html);
        Assert.Contains("href=\"/favicon.ico\"", html);
        Assert.Contains("<a href=\"/\">", html);
        Assert.DoesNotContain("<%", html);
        Assert.DoesNotContain("runat", html);
        Assert.Contains("Now loading... /About.aspx",
            log.GetEvents().Select(e => e.RenderedMessage));

        var session = SessionInfo(html);
        Assert.StartsWith(Environment.MachineName + ", ", session);
        using var again = new HttpRequestMessage(HttpMethod.Get, "/About.aspx");
        again.Headers.Add("Cookie", response.Headers.GetValues("Set-Cookie").Single().Split(';')[0]);
        using var second = await client.SendAsync(again);
        Assert.Equal(session, SessionInfo(await second.Content.ReadAsStringAsync()));

        var assets = Regex.Matches(html, "(?:src|href)=\"(/[^\"]+\\.[a-z]+)\"").Select(m => m.Groups[1].Value).ToArray();
        Assert.Contains("/Content/site.css", assets);
        Assert.Contains("/Scripts/jquery-3.3.1.js", assets);
        Assert.Contains("/images/brand.png", assets);
        foreach (var asset in assets)
        {
            using var served = await client.GetAsync(asset);
            Assert.True(served.IsSuccessStatusCode, asset);
        }
        foreach (var source in new[] { "/About.aspx.cs", "/Site.Master", "/Web.config", "/Content/%2e%2e/Web.config" })
        {
            using var hidden = await client.GetAsync(source);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }
        Assert.Equal(before, HashSources());
    }

    [EShopFact]
    public async Task About_page_without_substitutes_fails_explicitly()
    {
        using var server = new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services => services.AddAspxCompatibility(options =>
            {
                options.SetApplicationRoot(Root);
                options.AddPage("/About.aspx", Path.Combine(Root, "About.aspx"));
            }))
            .Configure(app => app.UseAspxCompatibility())).Start();
        using var client = server.GetTestClient();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/About.aspx"));
        Assert.Contains("Site.Master(15): Master page server control 'webopt:BundleReference' is not supported", exception.Message);
    }

    private static string SessionInfo(string html)
    {
        var match = Regex.Match(html, "<span id=\"[^\"]*SessionInfoLabel\"[^>]*>([^<]+)</span>");
        Assert.True(match.Success, html);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }
}
