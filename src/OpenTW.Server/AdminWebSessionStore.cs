using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace OpenTW.Server;

internal sealed class AdminWebSessionStore
{
    public const string CookieName = "opentw_admin_session";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(12);

    private readonly AdminIdentityStore identities;
    private readonly TimeProvider clock;
    private readonly int maximumSessions;
    private readonly int maximumAccountSessions;
    private readonly object gate = new();
    private sealed record Session(string AccountId, int Version, DateTimeOffset ExpiresAt);
    private readonly Dictionary<string, Session> sessions =
        new(StringComparer.Ordinal);

    public AdminWebSessionStore(AdminIdentityStore identities, TimeProvider? clock = null,
        int maximumSessions = 4096, int maximumAccountSessions = 32)
    {
        if (maximumSessions < 1 || maximumAccountSessions < 1) throw new ArgumentOutOfRangeException(nameof(maximumSessions));
        this.identities = identities;
        this.clock = clock ?? TimeProvider.System;
        this.maximumSessions = maximumSessions;
        this.maximumAccountSessions = maximumAccountSessions;
    }

    public string CreateSession(AdminIdentity identity)
    {
        lock (gate)
        {
            PruneExpiredSessions();
            var accountSessions = sessions.Where(item => item.Value.AccountId == identity.Id).ToArray();
            if (accountSessions.Length >= maximumAccountSessions)
                sessions.Remove(accountSessions.MinBy(item => item.Value.ExpiresAt).Key);
            if (sessions.Count >= maximumSessions)
                sessions.Remove(sessions.MinBy(item => item.Value.ExpiresAt).Key);
            var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
                .TrimEnd('=')
                .Replace('+', '-')
                .Replace('/', '_');
            sessions[token] = new Session(identity.Id, identity.Version, clock.GetUtcNow().Add(SessionLifetime));
            return token;
        }
    }

    public AdminIdentity? Resolve(HttpRequest request)
    {
        lock (gate)
        {
            if (!request.Cookies.TryGetValue(CookieName, out var token) ||
                string.IsNullOrWhiteSpace(token) ||
                !sessions.TryGetValue(token, out var session))
            {
                return null;
            }

            var identity = identities.Find(session.AccountId);
            if (session.ExpiresAt <= clock.GetUtcNow() || identity is null ||
                !identity.Enabled || identity.Version != session.Version)
            {
                sessions.Remove(token);
                return null;
            }

            return identity;
        }
    }

    public void Revoke(HttpRequest request)
    {
        if (request.Cookies.TryGetValue(CookieName, out var token))
        {
            lock (gate) sessions.Remove(token);
        }
    }

    public static CookieOptions CreateCookieOptions(HttpRequest request) => new()
    {
        HttpOnly = true,
        IsEssential = true,
        MaxAge = SessionLifetime,
        Path = "/",
        SameSite = SameSiteMode.Strict,
        Secure = request.IsHttps
    };

    private void PruneExpiredSessions()
    {
        var now = clock.GetUtcNow();
        foreach (var session in sessions.ToArray())
        {
            if (session.Value.ExpiresAt <= now)
            {
                sessions.Remove(session.Key);
            }
        }
    }
}
