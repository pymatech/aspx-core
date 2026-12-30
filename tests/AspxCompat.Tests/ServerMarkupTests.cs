using System.Net;
using System.Security.Cryptography;
using AspxCompat;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AspxCompat.Tests;

public sealed class ServerMarkupTests : IDisposable
{
    private static readonly string Pages = Path.Combine(AppContext.BaseDirectory, "Pages");
    private readonly string temporary = Directory.CreateTempSubdirectory("aspx-markup-").FullName;

    public void Dispose() => Directory.Delete(temporary, recursive: true);

    private static IHost CreateServer(Action<AspxCompatibilityOptions> configure) =>
        new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .ConfigureServices(services => services.AddAspxCompatibility(configure))
            .Configure(app => app.UseAspxCompatibility())).Start();

    private static void Modern(AspxCompatibilityOptions options)
    {
        options.SetApplicationRoot(Pages);
        options.AddPage("/Modern.aspx", Path.Combine(Pages, "Modern.aspx"));
        options.AddNamespace("Fixtures.Helpers");
        options.AddMarkupSubstitute("test:Bundle", e =>
            $"<link href=\"{System.Web.VirtualPathUtility.ToAbsolute(e.Attributes["Path"])}\" />");
        options.AddMarkupSubstitute("test:Scripts", e =>
            e.InnerMarkup.Contains("Name=\"one\"") && !e.InnerMarkup.Contains("ignored") ? "<i>substituted</i>" : "wrong");
    }

    private static async Task<(string Html, string? Cookie)> Get(HttpClient client, string url, string? cookie = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (cookie != null) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var set = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.Single().Split(';')[0] : null;
        return (await response.Content.ReadAsStringAsync(), set);
    }

    [Fact]
    public async Task Server_markup_and_expressions_render_without_modifying_sources()
    {
        var files = new[] { "Modern.aspx", "Modern.aspx.cs", "Modern.master", "Modern.master.cs" }
            .Select(f => Path.Combine(Pages, f)).ToArray();
        var before = files.Select(f => SHA256.HashData(File.ReadAllBytes(f))).ToArray();
        using var server = CreateServer(options => { Modern(options); options.EnableSession(); });
        server.GetTestServer().BaseAddress = new Uri("http://localhost/app/");
        using var client = server.GetTestClient();
        var (html, _) = await Get(client, "Modern.aspx");

        Assert.Contains("<head>", html);
        Assert.Contains("<title>A &amp; B - Site</title>", html);
        Assert.Contains("href=\"/app/favicon.ico\"", html);
        Assert.Contains("<meta name=\"raw\" />", html);
        Assert.Contains("<link href=\"/app/Content/css\" />", html);
        Assert.Contains("<!-- visible comment A &amp; B -->", html);
        Assert.Contains("<i>substituted</i>", html);
        Assert.Contains("<a class=\"brand\" href=\"/app/\"><img src=\"/logo.png\" /></a>", html);
        Assert.Contains("<a href=\"A &amp; B\">literal</a>", html);
        Assert.Contains("var title = \"5\";", html);
        Assert.Contains("<h2>A &amp; B.</h2>", html);
        Assert.Contains("<p><em>raw</em></p>", html);
        Assert.Contains("<p><b>trusted</b></p>", html);
        Assert.Contains("imported namespace", html);
        Assert.Contains("<form method=\"post\" id=\"aspnetForm\">", html);
        Assert.DoesNotContain("<%", html);
        Assert.DoesNotContain("hidden", html.Replace("type=\"hidden\"", ""));
        Assert.DoesNotContain("runat", html);
        Assert.DoesNotContain("PlaceHolder", html);
        for (var i = 0; i < files.Length; i++)
            Assert.Equal(before[i], SHA256.HashData(File.ReadAllBytes(files[i])));
    }

    [Fact]
    public async Task Session_is_initialized_once_persisted_per_client_and_can_be_abandoned()
    {
        var starts = 0;
        System.Web.SessionState.HttpSessionState? latest = null;
        using var server = CreateServer(options =>
        {
            Modern(options);
            options.EnableSession(session =>
            {
                starts++;
                latest = session;
                session["Owner"] = "user" + starts;
            });
        });
        using var client = server.GetTestClient();

        var (first, cookie) = await Get(client, "/Modern.aspx");
        Assert.Contains("user1 visit 1", first);
        Assert.NotNull(cookie);
        var (second, reissued) = await Get(client, "/Modern.aspx", cookie);
        Assert.Contains("user1 visit 2", second);
        Assert.Null(reissued);
        Assert.Contains("user2 visit 1", (await Get(client, "/Modern.aspx")).Html);
        var (unknown, replacement) = await Get(client, "/Modern.aspx", ".AspxCompat.Session=chosen-by-client");
        Assert.Contains("user3 visit 1", unknown);
        Assert.DoesNotContain("chosen-by-client", replacement);

        latest!["command"] = "abandon";
        await Get(client, "/Modern.aspx", replacement);
        Assert.Contains("user4 visit 1", (await Get(client, "/Modern.aspx", replacement)).Html);
    }

    [Fact]
    public async Task Using_session_without_enabling_it_fails_explicitly()
    {
        using var server = CreateServer(Modern);
        using var client = server.GetTestClient();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/Modern.aspx"));
        Assert.Contains("Session state is not enabled", exception.Message);
    }

    [Theory]
    [InlineData(null, "<title>Static fallback</title>")]
    [InlineData("Title=\"From directive\" ", "<title>From directive</title>")]
    public async Task Server_head_title_prefers_page_title(string? title, string expected)
    {
        var markup = File.ReadAllText(Path.Combine(Pages, "Titles.aspx")).Replace("<%@ Page ", "<%@ Page " + title);
        File.WriteAllText(Path.Combine(temporary, "Titles.aspx"), markup);
        File.Copy(Path.Combine(Pages, "Titles.aspx.cs"), Path.Combine(temporary, "Titles.aspx.cs"));
        using var server = CreateServer(options => options.AddPage("/t.aspx", Path.Combine(temporary, "Titles.aspx")));
        using var client = server.GetTestClient();
        Assert.Contains(expected, await client.GetStringAsync("/t.aspx"));
    }

    [Theory]
    [InlineData("<% var x = 1; %>", "(3): Server code blocks, resource expressions")]
    [InlineData("<%$ AppSettings:x %>", "(3): Server code blocks, resource expressions")]
    [InlineData("<div><!-- <% Secret(); %> --></div>", "(3): Server code blocks, resource expressions")]
    [InlineData("<%-- open %>", "(3): Unterminated server comment")]
    [InlineData("<asp:Label ID=\"a\" runat=\"server\" Text='<%: 1 %>' />", "(3): Server expressions in server control attributes")]
    [InlineData("<webopt:BundleReference runat=\"server\" />", "(3): Unregistered server control 'webopt:BundleReference'")]
    [InlineData("<asp:PlaceHolder runat=\"server\">", "Missing closing tag for server element 'asp:PlaceHolder'")]
    [InlineData("<%: Missing %>", "Titles.aspx(3,")]
    [InlineData("<asp:ListView ID=\"l\" runat=\"server\"><ItemTemplate><asp:TextBox runat=\"server\" /></ItemTemplate></asp:ListView>",
        "'asp:TextBox' is not supported inside a data-bound template")]
    public async Task Unsupported_server_markup_fails_with_source_location(string markup, string expected)
    {
        var source = File.ReadAllText(Path.Combine(Pages, "Titles.aspx.cs"));
        File.WriteAllText(Path.Combine(temporary, "Titles.aspx.cs"), source);
        File.WriteAllText(Path.Combine(temporary, "Titles.aspx"),
            "<%@ Page Language=\"C#\" CodeBehind=\"Titles.aspx.cs\" Inherits=\"Fixtures.Titles\" %>\n<form id=\"f\" runat=\"server\">\n" + markup + "\n</form>");
        using var server = CreateServer(options => options.AddPage("/bad.aspx", Path.Combine(temporary, "Titles.aspx")));
        using var client = server.GetTestClient();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/bad.aspx"));
        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public async Task Markup_only_master_cannot_evaluate_expressions_as_the_page()
    {
        File.WriteAllText(Path.Combine(temporary, "Plain.master"),
            "<%@ Master Language=\"C#\" %>\n<form runat=\"server\"><%: Title %><asp:ContentPlaceHolder ID=\"Main\" runat=\"server\" /></form>");
        File.Copy(Path.Combine(Pages, "Titles.aspx.cs"), Path.Combine(temporary, "Titles.aspx.cs"));
        File.WriteAllText(Path.Combine(temporary, "Titles.aspx"),
            "<%@ Page Language=\"C#\" MasterPageFile=\"Plain.master\" CodeBehind=\"Titles.aspx.cs\" Inherits=\"Fixtures.Titles\" %>");
        using var server = CreateServer(options => options.AddPage("/bad.aspx", Path.Combine(temporary, "Titles.aspx")));
        using var client = server.GetTestClient();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/bad.aspx"));
        Assert.Contains("Plain.master(2): Server expressions in a master page require a code-behind", exception.Message);
    }
}
