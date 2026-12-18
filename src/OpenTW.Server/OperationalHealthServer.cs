using System.Globalization;
using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace OpenTW.Server;

internal static class OperationalHealthServer
{
    private const int MaximumConcurrentRequests = 32;
    private const int MaximumHeaderBytes = 8 * 1024;
    private const int MaximumHeaderFields = 64;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static Task Start(
        int port,
        Func<ServerHealthSnapshot> captureSnapshot,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(captureSnapshot);
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        Console.WriteLine($"OpenTW health endpoint listening on http://127.0.0.1:{port}");
        return RunAsync(listener, captureSnapshot, cancellationToken);
    }

    private static async Task RunAsync(
        TcpListener listener,
        Func<ServerHealthSnapshot> captureSnapshot,
        CancellationToken cancellationToken)
    {
        var requests = new ActiveClientRegistry(
            exception => Console.Error.WriteLine($"OpenTW health request failed: {exception.Message}"));
        using var slots = new SemaphoreSlim(MaximumConcurrentRequests, MaximumConcurrentRequests);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(cancellationToken);
                if (!slots.Wait(0))
                {
                    client.Dispose();
                    continue;
                }
                requests.Start(async () =>
                {
                    try { await HandleRequestAsync(client, captureSnapshot, cancellationToken); }
                    finally { slots.Release(); }
                });
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown path.
        }
        finally
        {
            listener.Stop();
            await requests.DrainAsync();
        }
    }

    private static async Task HandleRequestAsync(
        TcpClient client,
        Func<ServerHealthSnapshot> captureSnapshot,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try { await HandleRequestCoreAsync(client, captureSnapshot, deadline.Token); }
        catch (Exception error) when (error is IOException or SocketException or OperationCanceledException)
        {
            // Malformed, stalled, and disconnected probes are not server faults.
        }
    }

    private static async Task HandleRequestCoreAsync(
        TcpClient client,
        Func<ServerHealthSnapshot> captureSnapshot,
        CancellationToken cancellationToken)
    {
        using (client)
        {
            client.NoDelay = true;
            var stream = client.GetStream();
            var (requestLine, tooLarge) = await ReadHeadersAsync(stream, cancellationToken);
            if (tooLarge)
            {
                await WriteResponseAsync(stream, HttpStatusCode.RequestHeaderFieldsTooLarge,
                    "text/plain; charset=utf-8", "Request headers are too large.\n", cancellationToken);
                return;
            }
            if (requestLine is null)
            {
                return;
            }

            var parts = requestLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !parts[0].Equals("GET", StringComparison.Ordinal))
            {
                await WriteResponseAsync(
                    stream,
                    HttpStatusCode.MethodNotAllowed,
                    "text/plain; charset=utf-8",
                    "Only GET is supported.\n",
                    cancellationToken);
                return;
            }

            var snapshot = captureSnapshot();
            switch (parts[1])
            {
                case "/healthz":
                    await WriteResponseAsync(
                        stream,
                        snapshot.Status == "ok"
                            ? HttpStatusCode.OK
                            : HttpStatusCode.ServiceUnavailable,
                        "application/json; charset=utf-8",
                        JsonSerializer.Serialize(snapshot, JsonOptions) + "\n",
                        cancellationToken);
                    break;

                case "/metrics":
                    await WriteResponseAsync(
                        stream,
                        HttpStatusCode.OK,
                        "text/plain; version=0.0.4; charset=utf-8",
                        RenderMetrics(snapshot),
                        cancellationToken);
                    break;

                default:
                    await WriteResponseAsync(
                        stream,
                        HttpStatusCode.NotFound,
                        "text/plain; charset=utf-8",
                        "Not found.\n",
                        cancellationToken);
                    break;
            }
        }
    }

    private static async Task<(string? RequestLine, bool TooLarge)> ReadHeadersAsync(
        NetworkStream stream, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaximumHeaderBytes);
        try
        {
            var used = 0;
            while (used < MaximumHeaderBytes)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(used, MaximumHeaderBytes - used), cancellationToken);
                if (read == 0) return (null, false);
                used += read;
                var searchStart = Math.Max(0, used - read - 3);
                var end = buffer.AsSpan(searchStart, used - searchStart).IndexOf("\r\n\r\n"u8);
                if (end >= 0) end += searchStart;
                var markerLength = 4;
                if (end < 0)
                {
                    searchStart = Math.Max(0, used - read - 1);
                    end = buffer.AsSpan(searchStart, used - searchStart).IndexOf("\n\n"u8);
                    if (end >= 0) end += searchStart;
                    markerLength = 2;
                }
                if (end < 0) continue;
                var lineCount = 0;
                for (var index = 0; index < end + markerLength; index++)
                    if (buffer[index] == (byte)'\n') lineCount++;
                if (lineCount > MaximumHeaderFields + 2) return (null, true);
                var firstLineEnd = Array.IndexOf(buffer, (byte)'\n', 0, end + markerLength);
                return (Encoding.ASCII.GetString(buffer, 0, firstLineEnd).TrimEnd('\r'), false);
            }
            return (null, true);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer, clearArray: true); }
    }

    private static async Task WriteResponseAsync(
        NetworkStream stream,
        HttpStatusCode statusCode,
        string contentType,
        string body,
        CancellationToken cancellationToken)
    {
        var bodyBytes = Encoding.UTF8.GetBytes(body);
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {((int)statusCode).ToString(CultureInfo.InvariantCulture)} {GetReasonPhrase(statusCode)}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {bodyBytes.Length.ToString(CultureInfo.InvariantCulture)}\r\n" +
            "Connection: close\r\n" +
            "Cache-Control: no-store\r\n\r\n");
        await stream.WriteAsync(headers, cancellationToken);
        await stream.WriteAsync(bodyBytes, cancellationToken);
    }

    private static string RenderMetrics(ServerHealthSnapshot snapshot)
    {
        var builder = new StringBuilder();
        AppendMetric(builder, "opentw_up", snapshot.Status == "ok" ? 1 : 0);
        AppendMetric(builder, "opentw_uptime_seconds", snapshot.UptimeSeconds);
        AppendMetric(builder, "opentw_active_sessions", snapshot.ActiveSessions);
        AppendMetric(builder, "opentw_maximum_sessions", snapshot.MaximumSessions);
        AppendMetric(builder, "opentw_accepted_sessions_total", snapshot.AcceptedSessions);
        AppendMetric(builder, "opentw_rejected_sessions_total", snapshot.RejectedSessions);
        AppendMetric(builder, "opentw_commands_processed_total", snapshot.CommandsProcessed);
        AppendMetric(builder, "opentw_client_faults_total", snapshot.ClientFaults);
        AppendMetric(builder, "opentw_actor_faults_total", snapshot.ActorFaults);
        AppendMetric(builder, "opentw_save_failures_total", snapshot.SaveFailures);
        AppendMetric(builder, "opentw_saves_completed_total", snapshot.SavesCompleted);
        AppendMetric(
            builder,
            "opentw_save_duration_seconds_total",
            snapshot.SaveDurationSeconds);
        AppendMetric(
            builder,
            "opentw_save_duration_seconds_last",
            snapshot.LastSaveDurationSeconds);
        AppendMetric(
            builder,
            "opentw_save_duration_seconds_max",
            snapshot.MaximumSaveDurationSeconds);
        AppendMetric(builder, "opentw_games", snapshot.Games);
        AppendMetric(builder, "opentw_online_players", snapshot.OnlinePlayers);
        AppendMetric(builder, "opentw_managed_memory_bytes", snapshot.ManagedMemoryBytes);
        AppendMetric(builder, "opentw_working_set_bytes", snapshot.WorkingSetBytes);
        foreach (var gate in snapshot.ExecutionGates)
        {
            var labels =
                $"{{game=\"{EscapeLabel(gate.Key)}\",name=\"{EscapeLabel(gate.Name)}\"}}";
            AppendMetric(
                builder,
                "opentw_game_execution_gate_commands_total" + labels,
                gate.CommandEntries);
            AppendMetric(
                builder,
                "opentw_game_execution_gate_wait_seconds_total" + labels,
                gate.CommandWaitSeconds);
            AppendMetric(
                builder,
                "opentw_game_execution_gate_wait_seconds_max" + labels,
                gate.MaximumCommandWaitSeconds);
        }
        return builder.ToString();
    }

    private static void AppendMetric(StringBuilder builder, string name, long value)
    {
        builder
            .Append(name)
            .Append(' ')
            .Append(value.ToString(CultureInfo.InvariantCulture))
            .Append('\n');
    }

    private static void AppendMetric(
        StringBuilder builder,
        string name,
        double value)
    {
        builder
            .Append(name)
            .Append(' ')
            .Append(value.ToString("R", CultureInfo.InvariantCulture))
            .Append('\n');
    }

    private static string EscapeLabel(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }

    private static string GetReasonPhrase(HttpStatusCode statusCode)
    {
        return statusCode switch
        {
            HttpStatusCode.OK => "OK",
            HttpStatusCode.NotFound => "Not Found",
            HttpStatusCode.MethodNotAllowed => "Method Not Allowed",
            HttpStatusCode.RequestHeaderFieldsTooLarge => "Request Header Fields Too Large",
            HttpStatusCode.ServiceUnavailable => "Service Unavailable",
            _ => "Error"
        };
    }
}
