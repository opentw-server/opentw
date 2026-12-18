using System.Net;
using System.Net.Sockets;
using System.Text;
using OpenTW.Core;
using OpenTW.Server;

internal static class HealthEndpointBoundsTests
{
    public static async Task RunAsync()
    {
        var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        using var stop = new CancellationTokenSource();
        var metrics = new ServerRuntimeMetrics();
        var server = OperationalHealthServer.Start(port,
            () => metrics.Capture(0, 100, new Dictionary<string, OpenTwGame>()), stop.Token);
        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(2) };
            Check((await client.GetAsync($"http://127.0.0.1:{port}/healthz")).IsSuccessStatusCode,
                "bounded health endpoint preserves ordinary health requests");
            using (var fragmented = new TcpClient())
            {
                await fragmented.ConnectAsync(IPAddress.Loopback, port);
                await fragmented.GetStream().WriteAsync("GET /healthz HTTP/1.1\r\nHost: localhost\r"u8.ToArray());
                await Task.Delay(25);
                await fragmented.GetStream().WriteAsync("\n\r\n"u8.ToArray());
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var bytes = new byte[512];
                var count = await fragmented.GetStream().ReadAsync(bytes, deadline.Token);
                Check(Encoding.ASCII.GetString(bytes, 0, count).StartsWith("HTTP/1.1 200", StringComparison.Ordinal),
                    "bounded health parser recognizes a header terminator split across network reads");
            }
            using (var tooMany = new TcpClient())
            {
                await tooMany.ConnectAsync(IPAddress.Loopback, port);
                await tooMany.GetStream().WriteAsync(Encoding.ASCII.GetBytes("GET /healthz HTTP/1.1\r\n" +
                    string.Concat(Enumerable.Repeat("X: y\r\n", 65)) + "\r\n"));
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var bytes = new byte[512];
                var count = await tooMany.GetStream().ReadAsync(bytes, deadline.Token);
                Check(Encoding.ASCII.GetString(bytes, 0, count).StartsWith("HTTP/1.1 431", StringComparison.Ordinal),
                    "health endpoint rejects excessive small header fields below the byte cap");
            }
            using (var oversized = new TcpClient())
            {
                await oversized.ConnectAsync(IPAddress.Loopback, port);
                const string prefix = "GET /healthz HTTP/1.1\r\nX: ";
                await oversized.GetStream().WriteAsync(Encoding.ASCII.GetBytes(prefix + new string('x', 8192 - prefix.Length)));
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                var bytes = new byte[512];
                var count = await oversized.GetStream().ReadAsync(bytes, deadline.Token);
                Check(Encoding.ASCII.GetString(bytes, 0, count).StartsWith("HTTP/1.1 431", StringComparison.Ordinal),
                    "health endpoint rejects a header that reaches the byte limit without a terminator");
            }
            using (var idle = new TcpClient())
            {
                await idle.ConnectAsync(IPAddress.Loopback, port);
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(7));
                Check(await idle.GetStream().ReadAsync(new byte[1], deadline.Token) == 0,
                    "health endpoint releases an idle connection at its request deadline");
            }
            var held = new List<TcpClient>();
            try
            {
                for (var index = 0; index < 32; index++)
                {
                    var socket = new TcpClient();
                    held.Add(socket);
                    await socket.ConnectAsync(IPAddress.Loopback, port);
                }
                await Task.Delay(100);
                using var overflow = new TcpClient();
                await overflow.ConnectAsync(IPAddress.Loopback, port);
                using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                Check(await overflow.GetStream().ReadAsync(new byte[1], deadline.Token) == 0,
                    "health endpoint rejects connections beyond its concurrent request cap");
            }
            finally { foreach (var socket in held) socket.Dispose(); }
            await Task.Delay(100);
            Check((await client.GetAsync($"http://127.0.0.1:{port}/healthz")).IsSuccessStatusCode,
                "health endpoint remains available after abusive and stalled clients leave");
        }
        finally { stop.Cancel(); await server; }
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
}
