using System.Collections.Concurrent;
using System.Net;
using System.Web.SessionState;

namespace System.Web
{
    public class HtmlString(string value) : IHtmlString
    {
        public string ToHtmlString() => value;
        public override string ToString() => value;
    }

    public sealed class HttpServerUtility
    {
        public string HtmlEncode(string value) => WebUtility.HtmlEncode(value);
    }

    /// <summary>The subset of the Web Forms request context available to compiled pages.</summary>
    public sealed class HttpContext
    {
        private static readonly AsyncLocal<HttpContext?> current = new();
        private HttpSessionState? session;

        internal HttpContext(string applicationPath, Func<string, object?, string, string>? routeUrls = null)
        {
            ApplicationPath = applicationPath;
            this.routeUrls = routeUrls;
        }

        private readonly Func<string, object?, string, string>? routeUrls;

        public static HttpContext? Current
        {
            get => current.Value;
            internal set => current.Value = value;
        }

        internal string ApplicationPath { get; }

        public HttpResponse Response { get; } = new();

        internal string RouteUrl(string routeName, object? parameters) =>
            routeUrls?.Invoke(routeName, parameters, ApplicationPath)
            ?? throw new InvalidOperationException($"No route named '{routeName}' is registered.");

        public HttpSessionState Session
        {
            get => session ?? throw new InvalidOperationException("Session state is not enabled. Call EnableSession when registering ASPX compatibility.");
            internal set => session = value;
        }
    }

    internal sealed class ResponseEndedException : Exception;

    public sealed class HttpResponse
    {
        internal string? RedirectLocation { get; private set; }

        public bool IsRequestBeingRedirected => RedirectLocation != null;

        public void Redirect(string url) => Redirect(url, endResponse: true);

        public void Redirect(string url, bool endResponse)
        {
            ArgumentNullException.ThrowIfNull(url);
            if (url.Contains('\r') || url.Contains('\n'))
                throw new ArgumentException("Redirect URLs cannot contain line breaks.", nameof(url));
            RedirectLocation = url == "~" || url.StartsWith("~/", StringComparison.Ordinal)
                ? HttpContext.Current!.ApplicationPath + url[Math.Min(url.Length, 2)..]
                : url;
            if (endResponse) throw new ResponseEndedException();
        }
    }

    public static class VirtualPathUtility
    {
        public static string ToAbsolute(string virtualPath)
        {
            if (virtualPath.StartsWith('/')) return virtualPath;
            if (!virtualPath.StartsWith("~/", StringComparison.Ordinal))
                throw new ArgumentException("The path must be rooted or application-relative.", nameof(virtualPath));
            var context = HttpContext.Current
                ?? throw new InvalidOperationException("Application-relative paths require a current request.");
            return context.ApplicationPath + virtualPath[2..];
        }
    }
}

namespace System.Web.SessionState
{
    public sealed class HttpSessionState
    {
        private readonly ConcurrentDictionary<string, object?> values = new(StringComparer.OrdinalIgnoreCase);

        internal HttpSessionState(string sessionId) => SessionID = sessionId;

        internal SemaphoreSlim Gate { get; } = new(1, 1);
        internal bool IsAbandoned { get; private set; }

        public string SessionID { get; }
        public int Count => values.Count;

        public object? this[string name]
        {
            get => values.GetValueOrDefault(name);
            set => values[name] = value;
        }

        public void Add(string name, object? value) => this[name] = value;
        public void Remove(string name) => values.TryRemove(name, out _);
        public void Clear() => values.Clear();
        public void Abandon() => IsAbandoned = true;
    }
}
