using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AspxCompat;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AspxCompat.Tests;

public sealed class PageTests
{
    private static readonly string Pages = Path.Combine(AppContext.BaseDirectory, "Pages");

    private static IHost CreateServer(Action<AspxCompatibilityOptions>? configure = null, Action<IServiceCollection>? servicesConfigure = null)
    {
        return new HostBuilder().ConfigureWebHost(web => web.UseTestServer()
            .UseContentRoot(AppContext.BaseDirectory)
            .UseWebRoot("wwwroot")
            .ConfigureServices(services =>
            {
                servicesConfigure?.Invoke(services);
                services.AddAspxCompatibility(options =>
                {
                    options.SetApplicationRoot(Pages);
                    options.AddPage("/", Path.Combine(Pages, "Home.aspx"));
                    options.AddPage("/Default.aspx", Path.Combine(Pages, "Home.aspx"));
                    options.AddPage("/Greeting.aspx", Path.Combine(Pages, "Greeting.aspx"));
                    options.AddPage("/Counter.aspx", Path.Combine(Pages, "Counter.aspx"));
                    options.AddPage("/MasterDemo.aspx", Path.Combine(Pages, "MasterDemo.aspx"));
                    options.AddPage("/SessionDemo.aspx", Path.Combine(Pages, "SessionDemo.aspx"));
                    options.EnableSession(session => session["Started"] = DateTime.Now);
                    options.AddPage("/MasterLifecycle.aspx", Path.Combine(Pages, "MasterLifecycle.aspx"));
                    options.AddPage("/Lifecycle.aspx", Path.Combine(Pages, "Lifecycle.aspx"));
                    options.AddPage("/Unsupported.aspx", Path.Combine(Pages, "Unsupported.aspx"));
                    options.AddPage("/Malformed.aspx", Path.Combine(Pages, "Malformed.aspx"));
                    options.AddPage("/Literal.aspx", Path.Combine(Pages, "Literal.aspx"));
                    options.AddPage("/Custom.aspx", Path.Combine(Pages, "Custom.aspx"));
                    options.AddPage("/Designer.aspx", Path.Combine(Pages, "Designer.aspx"));
                    options.AddPage("/Styled.aspx", Path.Combine(Pages, "Styled.aspx"));
                    options.AddPage("/IncorrectDesigner.aspx", Path.Combine(Pages, "IncorrectDesigner.aspx"));
                    configure?.Invoke(options);
                });
            })
            .Configure(app =>
            {
                app.UseStaticFiles();
                app.UseAspxCompatibility();
                app.Run(context => { context.Response.StatusCode = 404; return Task.CompletedTask; });
            })).Start();
    }

    private static string State(string html)
    {
        var match = Regex.Match(html, "name=\"__VIEWSTATE\" value=\"([^\"]+)\"");
        Assert.True(match.Success, "Page state field not found.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static FormUrlEncodedContent Form(params (string Name, string Value)[] values) =>
        new(values.Select(v => new KeyValuePair<string, string>(v.Name, v.Value)));

    [Fact]
    public async Task Original_page_runs_get_and_post_without_modifying_sources()
    {
        var files = new[] { "Greeting.aspx", "Greeting.aspx.cs" }.Select(f => Path.Combine(Pages, f)).ToArray();
        var before = files.Select(f => SHA256.HashData(File.ReadAllBytes(f))).ToArray();
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var get = await client.GetAsync("/Greeting.aspx");
        var initial = await get.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        Assert.Contains("Enter your name.", initial);

        var post = await client.PostAsync("/Greeting.aspx", Form(
            ("__VIEWSTATE", State(initial)), ("Name", "<Rob & Co>"), ("Submit", "Greet")));
        var result = await post.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Contains("Hello, &lt;Rob &amp; Co&gt;", result);
        Assert.Contains("value=\"&lt;Rob &amp; Co&gt;\"", result);
        for (var i = 0; i < files.Length; i++)
            Assert.Equal(before[i], SHA256.HashData(File.ReadAllBytes(files[i])));

        var next = await client.PostAsync("/Greeting.aspx", Form(("__VIEWSTATE", State(result)), ("Name", "Jane"), ("Submit", "Greet")));
        Assert.Contains("Hello, Jane", await next.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Home_page_links_to_working_samples_and_uses_default_master_content()
    {
        var files = new[] { "Site.Master", "Site.Master.cs", "Home.aspx", "Home.aspx.cs" }
            .Select(f => Path.Combine(Pages, f)).ToArray();
        var before = files.Select(f => SHA256.HashData(File.ReadAllBytes(f))).ToArray();
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var home = await client.GetStringAsync("/");
        Assert.Contains("Explore the samples", home);
        Assert.Contains("Experimental compatibility runtime.", home);
        foreach (var route in new[] { "/Greeting.aspx", "/Counter.aspx", "/MasterDemo.aspx", "/SessionDemo.aspx" })
        {
            Assert.Contains($"href=\"{route}\"", home);
            using var response = await client.GetAsync(route);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Contains("Explore the samples", await client.GetStringAsync("/Default.aspx"));
        for (var i = 0; i < files.Length; i++)
            Assert.Equal(before[i], SHA256.HashData(File.ReadAllBytes(files[i])));
    }

    [Fact]
    public async Task Master_content_controls_handle_postback_and_replace_named_placeholder()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var initial = await client.GetStringAsync("/MasterDemo.aspx");
        Assert.Contains("ASPX compatibility samples", initial);
        Assert.Contains("Enter a name.", initial);
        Assert.Contains("Master: first request", initial);
        Assert.Contains("This footer comes from the content page.", initial);
        Assert.DoesNotContain("Experimental compatibility runtime.", initial);
        using var post = await client.PostAsync("/MasterDemo.aspx", Form(
            ("__VIEWSTATE", State(initial)), ("ctl00$MainContent$Name", "<Pat>"), ("ctl00$MainContent$Submit", "Show")));
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        var result = await post.Content.ReadAsStringAsync();
        Assert.Contains("Hello, &lt;Pat&gt;", result);
        Assert.Contains("Master: postback", result);
    }

    [Fact]
    public async Task Script_text_does_not_create_master_placeholders_or_content()
    {
        using var server = CreateServer(options => options.AddPage("/script.aspx", Path.Combine(Pages, "ScriptContent.aspx")));
        using var client = server.GetTestClient();
        var result = await client.GetStringAsync("/script.aspx");
        Assert.Contains("const placeholder = '<asp:ContentPlaceHolder ID=\"Fake\" runat=\"server\" />';", result);
        Assert.Contains("const content = '<asp:Content ContentPlaceHolderID=\"Fake\" runat=\"server\"></asp:Content>';", result);
    }

    [Theory]
    [InlineData("MissingContent.aspx", "No content placeholder named 'NotPresent'")]
    [InlineData("DuplicateContent.aspx", "Duplicate content for placeholder 'MainContent'")]
    [InlineData("OutsideRoot.aspx", "MasterPageFile must be within the application root")]
    [InlineData("BadMasterContent.aspx", "BadMasterContent.aspx(3): Unregistered server control")]
    [InlineData("UnsupportedMasterPage.aspx", "UnsupportedMaster.master(1): Unsupported attribute 'MasterPageFile'")]
    [InlineData("MasterWithControl.aspx", "MasterWithControl.master(3): Master page server control 'asp:Label' is not supported")]
    [InlineData("Collision.aspx", "Control ID 'MainContent' must be a unique C# identifier")]
    [InlineData("IncorrectMaster.aspx", "Control field 'Status' has type 'System.String'")]
    public async Task Invalid_master_pages_fail_with_source_diagnostics(string file, string expected)
    {
        using var server = CreateServer(options => options.AddPage("/bad.aspx", Path.Combine(Pages, file)));
        using var client = server.GetTestClient();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/bad.aspx"));
        Assert.Contains(expected, exception.Message);
    }

    [Fact]
    public async Task Master_codebehind_and_controls_follow_page_lifecycle_and_handle_events()
    {
        var files = new[] { "Interactive.master", "Interactive.master.cs", "Interactive.master.designer.cs", "MasterLifecycle.aspx", "MasterLifecycle.aspx.cs" }
            .Select(f => Path.Combine(Pages, f)).ToArray();
        var before = files.Select(f => SHA256.HashData(File.ReadAllBytes(f))).ToArray();
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var initial = await client.GetStringAsync("/MasterLifecycle.aspx");
        Assert.Contains(">MI PI PL ML PP MP</span>", initial);
        Assert.Contains("Content ready", initial);
        using var response = await client.PostAsync("/MasterLifecycle.aspx", Form(
            ("__VIEWSTATE", State(initial)), ("ctl00$MasterButton", "Master event")));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(">MI PI PL ML MC PP MP</span>", await response.Content.ReadAsStringAsync());
        for (var i = 0; i < files.Length; i++)
            Assert.Equal(before[i], SHA256.HashData(File.ReadAllBytes(files[i])));
    }

    [Fact]
    public async Task Master_without_designer_respects_disabled_auto_wireup_and_handles_explicit_events()
    {
        using var server = CreateServer(options => options.AddPage("/manual.aspx", Path.Combine(Pages, "ManualMaster.aspx")));
        using var client = server.GetTestClient();
        var initial = await client.GetStringAsync("/manual.aspx");
        Assert.Contains("No master lifecycle events", initial);
        using var response = await client.PostAsync("/manual.aspx", Form(
            ("__VIEWSTATE", State(initial)), ("ctl00$MasterButton", "Master event")));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(">MC </span>", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Markup_only_master_is_linked_to_the_page()
    {
        using var server = CreateServer(options => options.AddPage("/markup-master.aspx", Path.Combine(Pages, "MarkupOnlyMaster.aspx")));
        using var client = server.GetTestClient();
        Assert.Contains("Master linked", await client.GetStringAsync("/markup-master.aspx"));
    }

    [Fact]
    public async Task Designer_backed_counter_preserves_state_across_multiple_postbacks()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var initial = await client.GetStringAsync("/Counter.aspx");
        Assert.Contains(">0</span>", initial);
        using var first = await client.PostAsync("/Counter.aspx", Form(("__VIEWSTATE", State(initial)), ("Increment", "Add one")));
        var firstHtml = await first.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains(">1</span>", firstHtml);
        using var second = await client.PostAsync("/Counter.aspx", Form(("__VIEWSTATE", State(firstHtml)), ("Increment", "Add one")));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Contains(">2</span>", await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Lifecycle_restores_state_before_load_and_dispatches_click_before_prerender()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var initial = await client.GetStringAsync("/Lifecycle.aspx");
        Assert.Contains(">ILP</span>", initial);
        var post = await client.PostAsync("/Lifecycle.aspx", Form(("__VIEWSTATE", State(initial)), ("Update", "Update")));
        var result = await post.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Contains(">ILPLCP</span>", result);
    }

    [Fact]
    public async Task Postbacks_reject_missing_tampered_cross_page_and_duplicate_state()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var state = State(await client.GetStringAsync("/Greeting.aspx"));
        var tampered = state[..(state.Length / 2)] + (state[state.Length / 2] == 'A' ? "B" : "A") + state[(state.Length / 2 + 1)..];
        using var missing = await client.PostAsync("/Greeting.aspx", Form(("Name", "x")));
        using var modified = await client.PostAsync("/Greeting.aspx", Form(("__VIEWSTATE", tampered)));
        using var crossPage = await client.PostAsync("/Lifecycle.aspx", Form(("__VIEWSTATE", state)));
        using var duplicate = await client.PostAsync("/Greeting.aspx", Form(("__VIEWSTATE", state), ("__VIEWSTATE", state)));
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, modified.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, crossPage.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task Unsupported_controls_report_file_and_line()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/Unsupported.aspx"));
        Assert.Contains("Unsupported.aspx(3)", exception.Message);
        Assert.Contains("Unregistered server control 'asp:GridView'", exception.Message);
    }

    [Fact]
    public async Task Unterminated_server_markup_is_not_sent_as_literal_html()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/Malformed.aspx"));
        Assert.Contains("Unterminated server control tag", exception.Message);
        Assert.Contains("Malformed.aspx", exception.Message);
    }

    [Fact]
    public async Task Literal_attributes_and_script_contents_are_not_treated_as_server_controls()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var result = await client.GetStringAsync("/Literal.aspx");
        Assert.Contains("<div title=\" runat=not-an-attribute\">literal</div>", result);
        Assert.Contains("<script>const text = '<asp:Label ID=\"NotAControl\" runat=\"server\" />';</script>", result);
    }

    [Fact]
    public async Task Only_registered_paths_and_methods_are_served()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        using var missing = await client.GetAsync("/Greeting.aspx.cs");
        using var source = await client.GetAsync("/Pages/Home.aspx.cs");
        using var master = await client.GetAsync("/Pages/Site.Master");
        using var method = await client.PutAsync("/Greeting.aspx", null);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, source.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, master.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, method.StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/Greeting.aspx")]
    [InlineData("/Counter.aspx")]
    [InlineData("/MasterDemo.aspx")]
    [InlineData("/SessionDemo.aspx")]
    public async Task Sample_pages_reference_a_served_stylesheet(string route)
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var page = await client.GetStringAsync(route);
        var stylesheet = Regex.Match(page, "<link rel=\"stylesheet\" href=\"([^\"]+)\"");
        Assert.True(stylesheet.Success);
        using var response = await client.GetAsync(WebUtility.HtmlDecode(stylesheet.Groups[1].Value));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
        Assert.NotEmpty(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Control_css_classes_are_encoded_and_restored_after_postback()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var initial = await client.GetStringAsync("/Styled.aspx");
        Assert.Contains("class=\"entry-control\"", initial);
        Assert.Contains("class=\"button-control\"", initial);
        var initialClass = Regex.Match(initial, "<span id=\"Result\" class=\"([^\"]*)\"");
        Assert.True(initialClass.Success);
        Assert.Equal("notice \"highlight\"", WebUtility.HtmlDecode(initialClass.Groups[1].Value));

        using var first = await client.PostAsync("/Styled.aspx", Form(
            ("__VIEWSTATE", State(initial)), ("Entry", "Updated"), ("Apply", "Apply")));
        var afterClick = await first.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Contains("<span id=\"Result\" class=\"updated\">Updated</span>", afterClick);

        using var second = await client.PostAsync("/Styled.aspx", Form(
            ("__VIEWSTATE", State(afterClick)), ("Entry", "Updated")));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Contains("<span id=\"Result\" class=\"updated\">Updated</span>", await second.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Routed_page_binds_templates_validates_and_redirects()
    {
        using var server = CreateServer(options => options.MapPageRoute("Rows", "rows/{count}", "~/Binding.aspx"));
        using var client = server.GetTestClient();
        var two = await client.GetStringAsync("/rows/2");
        Assert.Contains("<ul><li>&lt;row 1&gt;</li><li>&lt;row 2&gt;</li></ul>", Regex.Replace(two, @">\s+<", "><"));
        Assert.DoesNotContain("No rows", two);
        Assert.Contains("No rows", await client.GetStringAsync("/rows/0"));

        Task<HttpResponseMessage> Submit(string amount, string color) => client.PostAsync("/rows/2", Form(
            ("__VIEWSTATE", State(two)), ("Amount", amount), ("Colors", color), ("Submit", "Go")));

        var invalid = await (await Submit("50", "Blue")).Content.ReadAsStringAsync();
        Assert.Contains(">invalid</span>", invalid);
        Assert.DoesNotContain("display:none", Regex.Match(invalid, "<span[^>]*>Out of range</span>").Value);
        Assert.Contains(">Out of range</span>", invalid);
        Assert.Contains(">Blue</span>", await (await Submit("5", "Blue")).Content.ReadAsStringAsync());

        using var unknownOption = await Submit("5", "Green");
        Assert.Equal(HttpStatusCode.BadRequest, unknownOption.StatusCode);
        using var redirect = await Submit("1", "Red");
        Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
        Assert.Equal("/rows/0", redirect.Headers.Location?.ToString());
    }

    [Fact]
    public async Task Controls_are_registered_in_code_and_created_using_request_services()
    {
        using var server = CreateServer(
            options => options.AddControl<Badge>("demo:Badge"),
            services => services.AddScoped<Decoration>());
        using var client = server.GetTestClient();
        var result = await client.GetStringAsync("/Custom.aspx");
        Assert.Contains("<strong>DI: works</strong>", result);
    }

    [Fact]
    public async Task Designer_fields_shared_source_and_explicit_references_work_without_changing_originals()
    {
        var files = new[] { "Designer.aspx", "Designer.aspx.cs", "Designer.aspx.designer.cs", "Shared/Message.cs" }
            .Select(f => Path.Combine(Pages, f)).ToArray();
        var before = files.Select(f => SHA256.HashData(File.ReadAllBytes(f))).ToArray();
        using var server = CreateServer(options =>
        {
            options.AddSourceFile(files[3]);
            options.AddReference(typeof(Decoration).Assembly);
        });
        using var client = server.GetTestClient();
        var initial = await client.GetStringAsync("/Designer.aspx");
        Assert.Contains("DI: ready", initial);
        using var post = await client.PostAsync("/Designer.aspx", Form(
            ("__VIEWSTATE", State(initial)), ("Input", "<world>"), ("Submit", "Apply")));
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Contains("DI: &lt;world&gt;", await post.Content.ReadAsStringAsync());
        for (var i = 0; i < files.Length; i++)
            Assert.Equal(before[i], SHA256.HashData(File.ReadAllBytes(files[i])));
    }

    [Fact]
    public async Task Missing_shared_code_and_incompatible_designer_fields_fail_explicitly()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/Designer.aspx"));
        Assert.Contains("Designer.aspx.cs", missing.Message);
        Assert.Contains("FixtureSupport", missing.Message);
        var mismatch = await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("/IncorrectDesigner.aspx"));
        Assert.Contains("Control field 'Output' has type", mismatch.Message);
        Assert.Contains("TextBox", mismatch.Message);
        Assert.Contains("Label", mismatch.Message);
    }

    [Fact]
    public async Task Invalid_or_unsupported_postback_events_are_rejected()
    {
        using var server = CreateServer();
        using var client = server.GetTestClient();
        var state = State(await client.GetStringAsync("/Lifecycle.aspx"));
        using var multiple = await client.PostAsync("/Lifecycle.aspx", Form(("__VIEWSTATE", state), ("Update", "Update"), ("Other", "Other")));
        using var duplicate = await client.PostAsync("/Lifecycle.aspx", Form(("__VIEWSTATE", state), ("Update", "Update"), ("Update", "Update")));
        using var eventTarget = await client.PostAsync("/Lifecycle.aspx", Form(("__VIEWSTATE", state), ("__EVENTTARGET", "Update")));
        Assert.Equal(HttpStatusCode.BadRequest, multiple.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, eventTarget.StatusCode);
    }
}

public sealed class Decoration
{
    public string Prefix => "DI: ";
}

public sealed class Badge(Decoration decoration) : System.Web.UI.WebControls.Label
{
    public override string Render() => $"<strong>{decoration.Prefix}{Text}</strong>";
}
