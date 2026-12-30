using System.Net;
using System.Text.RegularExpressions;

namespace AspxCompat;

internal static partial class MarkupSyntax
{
    [GeneratedRegex(@"<!--[\s\S]*?-->|<%--[\s\S]*?--%>|<%[\s\S]*?%>|<![^>]*>|</?[A-Za-z][A-Za-z0-9:_-]*(?:<%[\s\S]*?%>|[^>""']|""(?:<%[\s\S]*?%>|[^""])*""|'(?:<%[\s\S]*?%>|[^'])*')*>", RegexOptions.CultureInvariant)]
    internal static partial Regex Tokens();

    [GeneratedRegex(@"<%--[\s\S]*?--%>|<%[\s\S]*?%>", RegexOptions.CultureInvariant)]
    internal static partial Regex ServerBlocks();

    [GeneratedRegex(@"^<(?<end>/)?(?<name>[A-Za-z][A-Za-z0-9:_-]*)(?<attrs>[\s\S]*?)(?<self>/)?>$", RegexOptions.CultureInvariant)]
    internal static partial Regex Tag();

    [GeneratedRegex(@"\G\s*(?<name>[A-Za-z_][A-Za-z0-9:_-]*)\s*=\s*(?:""(?<value>(?:<%[\s\S]*?%>|[^""])*)""|'(?<value>(?:<%[\s\S]*?%>|[^'])*)')", RegexOptions.CultureInvariant)]
    private static partial Regex Attribute();

    internal static Dictionary<string, string> Attributes(string source, Action<string> fail)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        while (i < source.Length)
        {
            if (string.IsNullOrWhiteSpace(source[i..])) break;
            var match = Attribute().Match(source, i);
            if (!match.Success) { fail("Attributes must have quoted values."); break; }
            var value = match.Groups["value"].Value;
            if (!result.TryAdd(match.Groups["name"].Value, value.StartsWith("<%", StringComparison.Ordinal) ? value : WebUtility.HtmlDecode(value)))
                fail($"Duplicate attribute '{match.Groups["name"].Value}'.");
            i += match.Length;
        }
        return result;
    }

    internal static bool HasRunAt(string attributes)
    {
        char quote = '\0';
        for (var i = 0; i < attributes.Length; i++)
        {
            var c = attributes[i];
            if (quote != '\0')
            {
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '\'' or '"') { quote = c; continue; }
            if ((i == 0 || char.IsWhiteSpace(attributes[i - 1])) &&
                attributes.AsSpan(i).StartsWith("runat", StringComparison.OrdinalIgnoreCase))
            {
                var end = i + 5;
                while (end < attributes.Length && char.IsWhiteSpace(attributes[end])) end++;
                if (end < attributes.Length && attributes[end] == '=') return true;
            }
        }
        return false;
    }
}
