using System.Security.Cryptography;
using System.Web.SessionState;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;

namespace AspxCompat;

internal sealed class SessionStore(AspxCompatibilityOptions options) : IDisposable
{
    internal const string CookieName = ".AspxCompat.Session";
    private readonly MemoryCache sessions = new(new MemoryCacheOptions());

    /// <summary>
    /// Returns the request's session with its lock held, so that requests in one session
    /// run one at a time as they do with Web Forms InProc state.
    /// </summary>
    public async Task<HttpSessionState> AcquireAsync(HttpContext context, System.Web.HttpContext current)
    {
        if (context.Request.Cookies.TryGetValue(CookieName, out var id) &&
            sessions.TryGetValue(id, out HttpSessionState? existing))
        {
            await existing!.Gate.WaitAsync(context.RequestAborted);
            if (!existing.IsAbandoned)
            {
                current.Session = existing;
                return existing;
            }
            existing.Gate.Release();
        }

        var session = new HttpSessionState(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
        await session.Gate.WaitAsync(context.RequestAborted);
        current.Session = session;
        options.SessionStart?.Invoke(session);
        sessions.Set(session.SessionID, session, new MemoryCacheEntryOptions { SlidingExpiration = options.SessionTimeout });
        context.Response.Cookies.Append(CookieName, session.SessionID, new CookieOptions
        {
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax,
            Secure = context.Request.IsHttps,
            Path = context.Request.PathBase.HasValue ? context.Request.PathBase.ToUriComponent() : "/"
        });
        return session;
    }

    public void Release(HttpSessionState session)
    {
        if (session.IsAbandoned) sessions.Remove(session.SessionID);
        session.Gate.Release();
    }

    public void Dispose() => sessions.Dispose();
}
