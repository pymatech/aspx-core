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

    [EShopFact]
    public async Task Catalog_list_is_routed_paged_and_data_bound()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();

        var first = await client.GetStringAsync("/");
        Assert.Equal(10, Rows(first));
        Assert.Contains(".NET Bot Black Hoodie", first);
        Assert.Contains("src='/Pics/1.png'", first);
        Assert.Contains("href=\"/Catalog/Edit/1\"", first);
        Assert.Contains("href=\"/Catalog/Create\"", first);
        Assert.Contains("Showing 10 of 12 products - Page 1 - 2", first);
        Assert.Contains("class=\"esh-pager-item esh-pager-item--navigable esh-pager-item--hidden\" href=\"/Default/index/-1/size/10\"", first);
        Assert.Contains("class=\"esh-pager-item esh-pager-item--navigable\" href=\"/Default/index/1/size/10\"", first);
        Assert.DoesNotContain("<%", first);

        var second = await client.GetStringAsync("/Default/index/1/size/5");
        Assert.Equal(5, Rows(second));
        Assert.Contains("Showing 5 of 12 products - Page 2 - 3", second);
        Assert.Contains("href=\"/Default/index/0/size/5\"", second);
        Assert.Contains("href=\"/Default/index/2/size/5\"", second);

        Assert.Contains("<h2>Contact.</h2>", await client.GetStringAsync("/Contact.aspx"));
    }

    [EShopFact]
    public async Task Catalog_items_can_be_created_edited_and_deleted_without_changing_sources()
    {
        var before = HashSources();
        using var server = CreateServer();
        using var client = server.GetTestClient();

        var create = await client.GetStringAsync("/Catalog/Create");
        Assert.Contains(">Azure</option>", create);
        Assert.Contains("value=\"0.00\"", create);
        Assert.Contains("The Name field is required.", create);
        await PostBack(client, "/Catalog/Create", create, "[ Create ]",
            ("Name", "Test <Mug>"), ("Description", "Created"), ("Brand", "2"), ("Type", "1"),
            ("Price", "7.25"), ("Stock", "3"), ("Restock", "1"), ("Maxstock", "9"));

        // Like a browser following the redirect: the mock links brand and type when the list loads.
        Assert.Contains("Showing 10 of 13 products", await client.GetStringAsync("/"));
        var created = await client.GetStringAsync("/Catalog/Details/13");
        Assert.Contains("<span>Test <Mug></span>", created);
        Assert.Contains("<span class=\"esh-price\">7.25</span>", created);

        var edit = await client.GetStringAsync("/Catalog/Edit/13");
        Assert.Contains("value=\"Test &lt;Mug&gt;\"", edit);
        Assert.Contains("<option selected=\"selected\" value=\"2\">.NET</option>", edit);
        await PostBack(client, "/Catalog/Edit/13", edit, "[ Save ]",
            ("Name", "Renamed"), ("BrandDropDownList", "5"));

        await client.GetStringAsync("/");
        var edited = await client.GetStringAsync("/Catalog/Details/13");
        Assert.Contains("<span>Renamed</span>", edited);
        Assert.Contains("<span>Other</span>", edited);
        Assert.Contains("<span>Created</span>", edited);

        var delete = await client.GetStringAsync("/Catalog/Delete/13");
        Assert.Contains("<span>Renamed</span>", delete);
        await PostBack(client, "/Catalog/Delete/13", delete, "[ Delete ]");
        Assert.Contains("Showing 10 of 12 products", await client.GetStringAsync("/"));
        Assert.Equal(before, HashSources());
    }

    // Submits the rendered form the way a browser would, then expects Response.Redirect("~").
    private static async Task PostBack(HttpClient client, string url, string html, string button,
        params (string Id, string Value)[] changes)
    {
        var fields = new Dictionary<string, string>();
        foreach (Match input in Regex.Matches(html, "<input [^>]*>"))
        {
            var name = Attribute(input.Value, "name");
            if (name != null && (Attribute(input.Value, "type") != "submit" || Attribute(input.Value, "value") == button))
                fields[name] = Attribute(input.Value, "value") ?? "";
        }
        foreach (Match select in Regex.Matches(html, "<select name=\"([^\"]+)\".*?</select>", RegexOptions.Singleline))
        {
            var selected = Regex.Match(select.Value, "<option selected=\"selected\" value=\"([^\"]*)\"");
            fields[select.Groups[1].Value] = selected.Groups[1].Value;
        }
        foreach (var (id, value) in changes)
            fields[fields.Keys.Single(name => name.EndsWith("$" + id, StringComparison.Ordinal))] = value;

        using var response = await client.PostAsync(url, new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.ToString());
    }

    private static string? Attribute(string tag, string name)
    {
        var match = Regex.Match(tag, $"\\s{name}=\"([^\"]*)\"");
        return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Value) : null;
    }

    private static int Rows(string html) => Regex.Matches(html, "class=\"esh-thumbnail\"").Count;

    private static string SessionInfo(string html)
    {
        var match = Regex.Match(html, "<span id=\"[^\"]*SessionInfoLabel\"[^>]*>([^<]+)</span>");
        Assert.True(match.Success, html);
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }
}
