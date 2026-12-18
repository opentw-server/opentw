#if OPENTW_WINDOWS_SERVICE
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace OpenTW.Server;

internal static class WindowsServiceHost
{
    public static async Task RunAsync(Func<string[], CancellationToken, Task> runServer)
    {
        var root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "OpenTW");
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = AppContext.BaseDirectory
        });
        builder.Logging.ClearProviders();
        builder.Services.AddWindowsService(options => options.ServiceName = "OpenTW");
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromMinutes(2));

        using var host = builder.Build();
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        await host.StartAsync();
        try
        {
            // The MSI creates this directory with a protected ACL before starting the service.
            using var logFile = new StreamWriter(Path.Combine(root, "server.log"), append: true) { AutoFlush = true };
            var log = TextWriter.Synchronized(logFile);
            var previousOut = Console.Out;
            var previousError = Console.Error;
            Console.SetOut(log);
            Console.SetError(log);
            try
            {
                var passwordPath = Path.Combine(root, "initial-admin-password.txt");
                if (!File.Exists(passwordPath))
                {
                    File.WriteAllText(passwordPath + ".new", Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
                    File.Move(passwordPath + ".new", passwordPath);
                }
                var password = File.ReadAllText(passwordPath).Trim();
                if (password.Length == 0)
                    throw new InvalidOperationException("OpenTW's initial admin password file is empty.");

                Environment.SetEnvironmentVariable("OPENTW_ADMIN_PASSWORD", password);
                await runServer([
                    "--state-file", Path.Combine(root, "games.json"),
                    "--port", "2002",
                    "--health-port", "2003",
                    "--admin-port", "2004",
                    "--admin-bind-address", "127.0.0.1"
                ], stopping);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                // The service was stopped while the server was still starting.
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception);
                throw;
            }
            finally
            {
                Console.SetOut(previousOut);
                Console.SetError(previousError);
            }
        }
        finally
        {
            await host.StopAsync();
        }
    }
}
#endif
