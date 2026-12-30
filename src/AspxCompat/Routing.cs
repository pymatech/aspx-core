using System.Globalization;
using System.Text;

namespace System.Web.Routing
{
    public sealed class RouteData
    {
        public Dictionary<string, object?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    }
}

namespace System.Web.ModelBinding
{
    /// <summary>Model binding is not supported, so no model errors are ever recorded.</summary>
    public sealed class ModelStateDictionary
    {
        public bool IsValid => true;
    }
}

namespace AspxCompat
{
    internal sealed record PageRoute(string Name, string[] Segments, string VirtualPath)
    {
        private static bool IsParameter(string segment) => segment.Length > 2 && segment[0] == '{' && segment[^1] == '}';

        internal static PageRoute Create(string name, string pattern, string virtualPath)
        {
            var segments = pattern.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(s => !IsParameter(s) && (s.Contains('{') || s.Contains('}'))) || segments.Any(s => s.StartsWith("{*", StringComparison.Ordinal)))
                throw new ArgumentException($"Route pattern '{pattern}' supports only literal and whole {{parameter}} segments.", nameof(pattern));
            if (!virtualPath.StartsWith("~/", StringComparison.Ordinal) || !virtualPath.EndsWith(".aspx", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Route targets must be application-relative .aspx paths.", nameof(virtualPath));
            return new PageRoute(name, segments, virtualPath);
        }

        internal System.Web.Routing.RouteData? Match(string path)
        {
            var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != Segments.Length) return null;
            var data = new System.Web.Routing.RouteData();
            for (var i = 0; i < parts.Length; i++)
            {
                if (IsParameter(Segments[i])) data.Values[Segments[i][1..^1]] = parts[i];
                else if (!Segments[i].Equals(parts[i], StringComparison.OrdinalIgnoreCase)) return null;
            }
            return data;
        }

        internal string Url(object? parameters, string applicationPath)
        {
            var values = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            if (parameters is IEnumerable<KeyValuePair<string, object?>> pairs)
                foreach (var (key, value) in pairs) values[key] = value;
            else if (parameters != null)
                foreach (var property in parameters.GetType().GetProperties())
                    values[property.Name] = property.GetValue(parameters);

            var url = new StringBuilder(applicationPath);
            for (var i = 0; i < Segments.Length; i++)
            {
                if (i > 0) url.Append('/');
                if (!IsParameter(Segments[i])) { url.Append(Segments[i]); continue; }
                var key = Segments[i][1..^1];
                var text = values.Remove(key, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
                if (string.IsNullOrEmpty(text))
                    throw new InvalidOperationException($"Route '{Name}' requires a value for '{key}'.");
                url.Append(Uri.EscapeDataString(text));
            }
            var separator = '?';
            foreach (var (key, value) in values)
            {
                url.Append(separator).Append(Uri.EscapeDataString(key)).Append('=')
                    .Append(Uri.EscapeDataString(Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""));
                separator = '&';
            }
            return url.ToString();
        }
    }
}
