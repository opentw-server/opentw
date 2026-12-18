using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace OpenTW.Server;

internal static class AdminLiveView
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    // This feed is transient. It never serializes full game configuration or
    // records the observer's traffic in the durable administration event log.
    public static async Task StreamGamesAsync(HttpContext context,
        RuntimeGameAdministration games, AdminSessionRegistry sessions,
        Func<AdminIdentity?> resolveIdentity, CancellationToken shutdown)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, shutdown);
        var token = cancel.Token;
        Prepare(context);
        string? previous = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var identity = resolveIdentity();
                if (identity is null)
                {
                    await Send(context, "access-ended", new { message = "Administrator session expired or permissions changed." }, token);
                    return;
                }
                var online = sessions.List().Where(s => s.GameKey is not null).ToArray();
                var snapshot = games.List().Where(game => identity.CanManageGame(game.Key))
                    .Select(game => new
                    {
                        game.Key,
                        game.Name,
                        players = online.Where(s => string.Equals(s.GameKey, game.Key, StringComparison.OrdinalIgnoreCase))
                            .Select(s => new { s.Id, s.TraderName, s.ConnectedAtUtc, s.State }).ToArray(),
                        events = RecentEvents(games, game.Key)
                    }).ToArray();
                var json = JsonSerializer.Serialize(snapshot, JsonOptions);
                if (json != previous)
                {
                    await SendJson(context, "games", json, token);
                    previous = json;
                }
                else await Heartbeat(context, token);
                await Task.Delay(1000, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException) { /* Observer transport closed; gameplay is unaffected. */ }
    }

    private static object RecentEvents(RuntimeGameAdministration games, string key)
    {
        try { return games.GetForExport(key).GetRecentJournalEvents(5); }
        catch (KeyNotFoundException) { return Array.Empty<object>(); }
    }

    public static async Task StreamSessionAsync(HttpContext context, string key, Guid id,
        AdminSessionRegistry sessions, Func<AdminIdentity?> resolveIdentity, CancellationToken shutdown)
    {
        if (!sessions.TryReadOutput(key, id, 0, out _))
            throw new KeyNotFoundException("This player is no longer online in the selected game.");
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, shutdown);
        var token = cancel.Token;
        Prepare(context);
        long after = 0;
        var first = true;
        var heartbeat = DateTimeOffset.UtcNow;
        try
        {
            while (!token.IsCancellationRequested)
            {
                var identity = resolveIdentity();
                if (identity is null || !identity.CanManageGame(key))
                {
                    await Send(context, "access-ended", new { message = "Session viewing access ended." }, token);
                    return;
                }
                if (!sessions.TryReadOutput(key, id, after, out var output))
                {
                    await Send(context, "ended", new { message = "Player disconnected or left this game." }, token);
                    return;
                }
                if (first || output!.Frames.Count > 0 || output.Sequence < after)
                {
                    if (output!.Sequence < after)
                    {
                        await Send(context, "ended", new { message = "Player started a new game session. Reopen the viewer." }, token);
                        return;
                    }
                    await Send(context, first ? "replay" : "output", output, token);
                    after = output.Sequence;
                    first = false;
                    heartbeat = DateTimeOffset.UtcNow;
                }
                else if (DateTimeOffset.UtcNow - heartbeat >= TimeSpan.FromSeconds(1))
                {
                    await Heartbeat(context, token);
                    heartbeat = DateTimeOffset.UtcNow;
                }
                await Task.Delay(50, token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (IOException) { /* Observer transport closed; gameplay is unaffected. */ }
    }

    private static void Prepare(HttpContext context)
    {
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Accel-Buffering"] = "no";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    }

    private static Task Send(HttpContext context, string type, object value, CancellationToken token) =>
        SendJson(context, type, JsonSerializer.Serialize(value, JsonOptions), token);

    private static async Task SendJson(HttpContext context, string type, string json, CancellationToken token)
    {
        await context.Response.WriteAsync($"event: {type}\ndata: {json}\n\n", token);
        await context.Response.Body.FlushAsync(token);
    }

    private static async Task Heartbeat(HttpContext context, CancellationToken token)
    {
        await context.Response.WriteAsync(": heartbeat\n\n", token);
        await context.Response.Body.FlushAsync(token);
    }
}
