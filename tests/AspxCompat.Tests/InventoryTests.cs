using AspxCompat.Inventory;
using Xunit;

namespace AspxCompat.Tests;

public sealed class InventoryTests
{
    [Fact]
    public void Scan_reports_markup_and_system_web_usings_with_locations()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Pages");
        var path = Path.Combine(root, "Inventory.aspx");
        var before = File.ReadAllBytes(path);
        var report = InventoryScanner.Scan(root);

        Assert.True(report.MarkupFiles > 0);
        Assert.True(report.CSharpFiles > 0);
        var labels = Assert.Single(report.Findings, f => f.Kind == "control" && f.Name == "asp:label");
        Assert.Contains(labels.Locations, location => location.File == "Inventory.aspx" && location.Line == 5);
        Assert.DoesNotContain(report.Findings, f => f.Kind == "control" && f.Name == "asp:ignored");
        var expressions = Assert.Single(report.Findings, f => f.Kind == "server-expression" && f.Name == "<%:");
        Assert.Contains(expressions.Locations, location => location.File == "Inventory.aspx" && location.Line == 5);
        Assert.Contains(report.Findings, f => f.Kind == "system-web-using" && f.Name == "system.web.ui");
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact]
    public void Missing_directories_fail_explicitly()
    {
        var missing = Path.Combine(AppContext.BaseDirectory, Guid.NewGuid().ToString("N"));
        Assert.Throws<DirectoryNotFoundException>(() => InventoryScanner.Scan(missing));
    }
}
