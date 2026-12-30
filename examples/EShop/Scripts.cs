namespace System.Web.Optimization;

/// <summary>Test substitute for the .NET Framework bundling helper used by Site.Master.</summary>
public static class Scripts
{
    public static IHtmlString Render(string path) => path == "~/bundles/modernizr"
        ? new HtmlString($"<script src=\"{VirtualPathUtility.ToAbsolute("~/Scripts/modernizr-2.8.3.js")}\"></script>")
        : throw new NotSupportedException($"No substitute is defined for script bundle '{path}'.");
}
