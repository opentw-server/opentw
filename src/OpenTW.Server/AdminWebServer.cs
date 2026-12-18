using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTW.Core;
using OpenTW.Data;

namespace OpenTW.Server;

internal sealed record AdminConfirmationRequest(string Confirmation);

internal sealed record AdminObserverEligibilityRequest(bool Enabled);

internal sealed record AdminLoginRequest(string UserName, string Password);
internal sealed record AdminShutdownRequest(int DelaySeconds, string? Message, string Confirmation);

internal sealed record AdminRebangRequest(
    AdminGameConfiguration Configuration,
    string Confirmation);

internal static class AdminWebServer
{
    public static async Task Start(
        int port,
        RuntimeGameAdministration administration,
        AdminControlStore controlStore,
        AdminSessionRegistry sessions,
        AdminOperationService operations,
        string? accessToken,
        string adminUser,
        string adminPassword,
        string? certificatePath,
        string? certificatePassword,
        string? privateKeyPath,
        CancellationToken cancellationToken,
        AdminIdentityStore? identityStore = null,
        ServerShutdownCoordinator? shutdown = null,
        IPAddress? bindAddress = null)
    {
        ArgumentNullException.ThrowIfNull(administration);
        ArgumentNullException.ThrowIfNull(controlStore);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(operations);
        var webRoot = Path.Combine(AppContext.BaseDirectory, "AdminWeb");
        if (!Directory.Exists(webRoot))
        {
            throw new DirectoryNotFoundException(
                $"OpenTW admin web assets were not found at '{webRoot}'.");
        }

        var tls = ResolveTlsConfiguration(
            certificatePath,
            certificatePassword,
            privateKeyPath);
        var listenerAddress = bindAddress ?? IPAddress.Loopback;

        var builder = WebApplication.CreateSlimBuilder(
            new WebApplicationOptions
            {
                Args = [],
                ContentRootPath = AppContext.BaseDirectory,
                WebRootPath = webRoot
            });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = OpenTwGamePackageCodec.MaximumInputBytes;
            options.Listen(listenerAddress, port, listenOptions =>
            {
                if (tls is null)
                {
                    return;
                }

                listenOptions.UseHttps(httpsOptions =>
                {
                    httpsOptions.ServerCertificate = tls.Certificate;
                    httpsOptions.ServerCertificateChain = tls.CertificateChain;
                });
            });
        });
        builder.Services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

        await using var app = builder.Build();
        using var loginLimiter = new AdminLoginLimiter();
        var configurationApi = new AdminConfigurationApi(administration, controlStore);
        var identities = identityStore ?? AdminIdentityStore.Load(controlStore.GameplayStatePath, adminUser, adminPassword);
        var browserSessions = new AdminWebSessionStore(identities);
        var presetCatalog = AdminGamePresetCatalog.Load(
            Path.Combine(webRoot, "presets", "presets.json"));
        app.UseDefaultFiles();
        app.UseStaticFiles(
            new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(webRoot)
            });
        app.UseRouting();
        app.Use(async (context, next) =>
        {
            if (!HttpMethods.IsPost(context.Request.Method) || context.Request.Path != "/admin/auth/login")
            {
                await next();
                return;
            }
            if (!loginLimiter.TryEnter(out var lease, out var retrySeconds))
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                context.Response.Headers.RetryAfter = retrySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
                context.Response.Headers.CacheControl = "no-store";
                await context.Response.WriteAsJsonAsync(new { error = "Too many login attempts. Please try again shortly." }, context.RequestAborted);
                return;
            }
            using (lease)
            {
                var bodyLimit = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
                if (bodyLimit is { IsReadOnly: false }) bodyLimit.MaxRequestBodySize = 8192;
                await next();
            }
        });
        app.Use(async (context, next) =>
        {
            if (!context.Request.Path.StartsWithSegments("/admin/api"))
            {
                await next();
                return;
            }

            var identity = ResolveIdentity(context.Request, accessToken, browserSessions);
            if (identity is null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(
                    new { error = "Sign in with a valid OpenTW administrator account." },
                    context.RequestAborted);
                return;
            }
            context.Items["AdminIdentity"] = identity;
            context.Response.Headers.CacheControl = "no-store";

            if (!HttpMethods.IsGet(context.Request.Method) &&
                (!context.Request.Headers.TryGetValue("X-OpenTW-Admin", out var marker) ||
                    marker != "1"))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(
                    new { error = "Mutation requests require the OpenTW admin marker." },
                    context.RequestAborted);
                return;
            }

            try
            {
                AuthorizeRequest(context, identity, controlStore, administration);
                await next();
            }
            catch (UnauthorizedAccessException exception)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { error = exception.Message }, context.RequestAborted);
            }
            catch (OpenTwLiveConflictException conflict)
            {
                context.Response.StatusCode = StatusCodes.Status412PreconditionFailed;
                await context.Response.WriteAsJsonAsync(new { error = conflict.Message, conflict.CurrentVersion }, context.RequestAborted);
            }
            catch (AdminRevisionConflictException conflict)
            {
                context.Response.StatusCode = StatusCodes.Status412PreconditionFailed;
                await context.Response.WriteAsJsonAsync(
                    new
                    {
                        error = conflict.Message,
                        conflict.Key,
                        conflict.ExpectedRevision,
                        conflict.CurrentRevision,
                        conflict.ChangedPaths
                    },
                    context.RequestAborted);
            }
            catch (Exception exception) when (
                exception is ArgumentException or InvalidDataException or
                    InvalidOperationException or KeyNotFoundException)
            {
                context.Response.StatusCode = exception switch
                {
                    KeyNotFoundException => StatusCodes.Status404NotFound,
                    InvalidOperationException => StatusCodes.Status409Conflict,
                    _ => StatusCodes.Status400BadRequest
                };
                await context.Response.WriteAsJsonAsync(
                    new { error = exception.Message },
                    context.RequestAborted);
            }
        });

        app.MapGet(
            "/admin/auth/session",
            (HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                var identity = ResolveIdentity(
                    context.Request,
                    accessToken,
                    browserSessions);
                return Results.Ok(new
                {
                    authenticated = identity is not null,
                    userName = identity?.UserName,
                    identity
                });
            });
        app.MapPost(
            "/admin/auth/login",
            (HttpContext context, AdminLoginRequest request) =>
            {
                context.Response.Headers.CacheControl = "no-store";
                var identity = identities.Authenticate(request.UserName, request.Password);
                if (identity is null)
                {
                    return Results.Json(
                        new { error = "The login or password is incorrect." },
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                browserSessions.Revoke(context.Request);
                var sessionToken = browserSessions.CreateSession(identity);
                context.Response.Cookies.Append(
                    AdminWebSessionStore.CookieName,
                    sessionToken,
                    AdminWebSessionStore.CreateCookieOptions(context.Request));
                return Results.Ok(new
                {
                    authenticated = true,
                    userName = identity.UserName,
                    identity
                });
            });
        app.MapPost(
            "/admin/auth/logout",
            (HttpContext context) =>
            {
                browserSessions.Revoke(context.Request);
                context.Response.Cookies.Delete(
                    AdminWebSessionStore.CookieName,
                    AdminWebSessionStore.CreateCookieOptions(context.Request));
                return Results.Ok(new { authenticated = false });
            });

        app.MapGet("/admin/api/system/summary", () => Results.Ok(identities.Settings));
        app.MapGet("/admin/api/system/shutdown", () => shutdown is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Ok(shutdown.Status));
        app.MapPost("/admin/api/system/shutdown", (AdminShutdownRequest request) =>
        {
            if (request.Confirmation != "SHUTDOWN")
                return Results.BadRequest(new { error = "Confirmation must be SHUTDOWN." });
            return shutdown is null ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
                : Results.Ok(shutdown.Schedule(request.DelaySeconds, request.Message));
        });
        app.MapPost("/admin/api/system/shutdown/abort", () => shutdown is null
            ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
            : Results.Ok(shutdown.Abort()));
        app.MapPost("/admin/api/system/shutdown/now", (AdminConfirmationRequest request) =>
        {
            if (request.Confirmation != "SHUTDOWN")
                return Results.BadRequest(new { error = "Confirmation must be SHUTDOWN." });
            return shutdown is null ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
                : Results.Ok(shutdown.Now());
        });
        app.MapGet("/admin/api/system/settings", () => Results.Ok(new
        {
            settings = identities.Settings,
            runtime = new
            {
                adminPort = port,
                binding = "0.0.0.0",
                scheme = tls is null ? "http" : "https",
                timeZone = TimeZoneInfo.Local.Id,
                sessionHours = 12,
                authentication = "Local web accounts and optional API token"
            }
        }));
        app.MapPut("/admin/api/system/settings", (AdminServerSettings update) => Results.Ok(identities.UpdateSettings(update)));
        app.MapGet("/admin/api/system/accounts", () => Results.Ok(identities.Accounts));
        app.MapPost("/admin/api/system/accounts", (AdminAccountUpdate update) =>
            Results.Ok(identities.SaveAccount(null, update, administration.List().Select(g => g.Key))));
        app.MapPut("/admin/api/system/accounts/{accountId}", (string accountId, AdminAccountUpdate update) =>
            Results.Ok(identities.SaveAccount(accountId, update, administration.List().Select(g => g.Key))));

        app.MapGet(
            "/admin/api/games",
            (HttpContext context) => Results.Ok(administration.List().Where(g => CurrentIdentity(context).CanManageGame(g.Key))));
        app.MapGet(
            "/admin/api/presets",
            () => Results.Ok(presetCatalog.List()));
        app.MapGet(
            "/admin/api/catalog-defaults",
            () => Results.Ok(new
            {
                shipClasses = OpenTwGame.DefaultShipClasses,
                planetClasses = OpenTwGame.DefaultPlanetClasses
            }));
        app.MapGet(
            "/admin/api/events",
            (HttpContext context) => StreamEventsAsync(
                context,
                administration,
                () => ResolveIdentity(context.Request, accessToken, browserSessions),
                cancellationToken));

        app.MapGet("/admin/api/v2/capabilities", () => Results.Ok(configurationApi.Capabilities()));
        app.MapGet("/admin/api/v2/configuration-schema", () => Results.Ok(configurationApi.Schema()));
        app.MapGet("/admin/api/v2/games", (HttpContext context) =>
            Results.Ok(configurationApi.ListGames(CurrentIdentity(context).CanManageGame)));
        app.MapGet("/admin/api/v2/games/{key}/rankings", (string key) => Results.Ok(administration.GetRankings(key)));
        app.MapGet("/admin/api/v2/games/{key}/live/{kind}", (HttpContext context, string key, string kind) =>
        {
            var search = context.Request.Query["search"].FirstOrDefault();
            var offset = int.TryParse(context.Request.Query["offset"], out var parsedOffset) ? parsedOffset : 0;
            var limit = int.TryParse(context.Request.Query["limit"], out var parsedLimit) ? parsedLimit : 50;
            return Results.Ok(administration.ListLiveRecords(key, kind, search, offset, limit));
        });
        app.MapGet("/admin/api/v2/games/{key}/live/{kind}/{id}", (HttpContext context, string key, string kind, string id) =>
        {
            var record = administration.ReadLiveRecord(key, kind, id);
            context.Response.Headers.ETag = "\"" + record.Version + "\"";
            return Results.Ok(record);
        });
        app.MapPatch("/admin/api/v2/games/{key}/live/{kind}/{id}", async (HttpContext context, string key, string kind, string id, AdminLiveEditRequest request) =>
        {
            var version = context.Request.Headers.IfMatch.ToString().Trim('"');
            if (string.IsNullOrWhiteSpace(version)) return Results.Json(new { error = "Reload the live record before saving; If-Match is required." }, statusCode: 428);
            var record = await administration.EditLiveRecordAsync(key, kind, id, version, request, ResolveActor(context), context.RequestAborted);
            context.Response.Headers.ETag = "\"" + record.Version + "\"";
            return Results.Ok(record);
        });
        app.MapGet("/admin/api/v2/rankings", (HttpContext context) =>
            Results.Ok(administration.ListRankings(CurrentIdentity(context).CanManageGame)));
        app.MapPost("/admin/api/v2/games/{key}/open",
            async (HttpContext context, string key, AdminGameLaunchSettings request) =>
            {
                var document = await configurationApi.OpenAsync(key, ParseRequiredEtag(context.Request),
                    request, ResolveActor(context), context.RequestAborted);
                context.Response.Headers.ETag = QuoteEtag(document.Revision);
                return Results.Ok(document);
            });
        app.MapGet(
            "/admin/api/v2/games/{key}",
            (HttpContext context, string key) =>
            {
                var document = configurationApi.Get(key);
                context.Response.Headers.ETag = QuoteEtag(document.Revision);
                return Results.Ok(document);
            });
        app.MapPatch(
            "/admin/api/v2/games/{key}/configuration",
            async (HttpContext context, string key) =>
            {
                var expectedRevision = ParseRequiredEtag(context.Request);
                var patch = await context.Request.ReadFromJsonAsync<AdminConfigurationPatch>(
                    cancellationToken: context.RequestAborted)
                    ?? throw new ArgumentException("A configuration patch body is required.");
                var document = await configurationApi.PatchAsync(
                    key,
                    expectedRevision,
                    patch,
                    ResolveActor(context),
                    context.RequestAborted);
                context.Response.Headers.ETag = QuoteEtag(document.Revision);
                return Results.Ok(document);
            });
        app.MapPost(
            "/admin/api/v2/games/{key}/configuration:validate",
            async (HttpContext context, string key) =>
            {
                var patch = await context.Request.ReadFromJsonAsync<AdminConfigurationPatch>(
                    cancellationToken: context.RequestAborted)
                    ?? throw new ArgumentException("A configuration patch body is required.");
                return Results.Ok(configurationApi.Validate(key, patch));
            });
        app.MapGet(
            "/admin/api/v2/games/{key}/activity",
            (string key, int? limit) => Results.Ok(
                controlStore.GetActivity(key, limit ?? 200)));
        app.MapGet(
            "/admin/api/v2/games/{key}/sessions",
            (string key) => Results.Ok(sessions.List(key)));
        app.MapPost(
            "/admin/api/v2/games/{key}/tavern-wall:clear",
            async (
                HttpContext context,
                string key,
                AdminConfirmationRequest request,
                CancellationToken token) =>
                Results.Ok(await administration.ClearTavernBathroomWallAsync(
                    key,
                    request.Confirmation,
                    token,
                    ResolveActor(context))));
        app.MapGet(
            "/admin/api/v2/games/{key}/observer-eligibility",
            (string key) => Results.Ok(administration.GetObserverEligibility(key)));
        app.MapPut(
            "/admin/api/v2/games/{key}/observer-eligibility/{accountName}",
            async (
                HttpContext context,
                string key,
                string accountName,
                AdminObserverEligibilityRequest request,
                CancellationToken token) =>
                Results.Ok(await administration.SetObserverEligibilityAsync(
                    key,
                    accountName,
                    request.Enabled,
                    token,
                    ResolveActor(context))));
        app.MapPost(
            "/admin/api/v2/operations/create",
            async (HttpContext context, AdminCreateOperationRequest request) =>
            {
                var operation = await operations.EnqueueCreateAsync(
                    request,
                    ResolveActor(context),
                    context.RequestAborted);
                return Results.Accepted(
                    $"/admin/api/v2/operations/{operation.Id}",
                    AdminOperationPresentation.ForClient(operation));
            });
        app.MapPost(
            "/admin/api/v2/games/{key}/operations/rebang",
            async (HttpContext context, string key, AdminRebangOperationRequest request) =>
            {
                var operation = await operations.EnqueueRebangAsync(
                    key,
                    request,
                    ResolveActor(context),
                    context.RequestAborted);
                return Results.Accepted(
                    $"/admin/api/v2/operations/{operation.Id}",
                    AdminOperationPresentation.ForClient(operation));
            });
        app.MapGet(
            "/admin/api/v2/games/{key}/operations:preflight",
            (string key) => Results.Ok(operations.Preflight(key)));
        app.MapPost(
            "/admin/api/v2/games/{key}/operations/start-over",
            async (HttpContext context, string key, AdminStartOverOperationRequest request) =>
            {
                var operation = await operations.EnqueueStartOverAsync(
                    key,
                    request,
                    ResolveActor(context),
                    context.RequestAborted);
                return Results.Accepted(
                    $"/admin/api/v2/operations/{operation.Id}",
                    AdminOperationPresentation.ForClient(operation));
            });
        app.MapPost(
            "/admin/api/v2/games/{key}/operations/remove",
            async (HttpContext context, string key, AdminRemoveGameOperationRequest request) =>
            {
                var operation = await operations.EnqueueRemoveAsync(
                    key,
                    request,
                    ResolveActor(context),
                    context.RequestAborted);
                return Results.Accepted(
                    $"/admin/api/v2/operations/{operation.Id}",
                    AdminOperationPresentation.ForClient(operation));
            });
        app.MapPost(
            "/admin/api/v2/operations/import",
            async (HttpContext context) =>
            {
                var key = context.Request.Query["key"].FirstOrDefault();
                if (string.IsNullOrWhiteSpace(key))
                {
                    throw new ArgumentException(
                        "Asynchronous imports require an explicit target game key.");
                }
                var timing = AdminOperationTiming.Now;
                var timingValue = context.Request.Query["timing"].FirstOrDefault();
                if (timingValue is not null &&
                    (!Enum.TryParse(timingValue, true, out timing) || !Enum.IsDefined(timing)))
                    throw new ArgumentException("Unknown administration operation timing.");
                DateTimeOffset? notBefore = null;
                var notBeforeValue = context.Request.Query["notBeforeUtc"].FirstOrDefault();
                if (notBeforeValue is not null)
                {
                    if (!DateTimeOffset.TryParse(notBeforeValue, out var parsedNotBefore))
                        throw new ArgumentException("notBeforeUtc must be a valid date and time.");
                    notBefore = parsedNotBefore;
                }
                var disconnect = bool.TryParse(
                    context.Request.Query["disconnect"].FirstOrDefault(),
                    out var parsedDisconnect) && parsedDisconnect;
                var replace = bool.TryParse(
                    context.Request.Query["replace"].FirstOrDefault(),
                    out var parsedReplace) && parsedReplace;
                var operation = await operations.EnqueueImportAsync(
                    context.Request.Body,
                    key,
                    context.Request.Query["name"].FirstOrDefault(),
                    replace,
                    context.Request.Query["confirmation"].FirstOrDefault(),
                    context.Request.Query["confirmName"].FirstOrDefault(),
                    new AdminOperationOptions(timing, notBefore, disconnect),
                    ResolveActor(context),
                    context.RequestAborted);
                return Results.Accepted(
                    $"/admin/api/v2/operations/{operation.Id}",
                    AdminOperationPresentation.ForClient(operation));
            });
        app.MapGet(
            "/admin/api/v2/operations",
            (HttpContext context, int? limit) => Results.Ok(operations.List(limit ?? 200)
                .Where(operation => CurrentIdentity(context).CanManageGame(operation.GameKey ?? operation.ResultGameKey))
                .Select(AdminOperationPresentation.ForClient)));
        app.MapGet(
            "/admin/api/v2/operations/{operationId}",
            (string operationId) => Results.Ok(AdminOperationPresentation.ForClient(operations.Get(operationId))));
        app.MapPost(
            "/admin/api/v2/operations/{operationId}:cancel",
            async (HttpContext context, string operationId) => Results.Ok(
                AdminOperationPresentation.ForClient(await operations.CancelAsync(
                    operationId,
                    ResolveActor(context),
                    context.RequestAborted))));
        app.MapPut(
            "/admin/api/v2/operations/{operationId}/schedule",
            async (
                HttpContext context,
                string operationId,
                AdminOperationScheduleUpdate request) => Results.Ok(
                AdminOperationPresentation.ForClient(await operations.RescheduleRebangAsync(
                    operationId,
                    request,
                    context.RequestAborted))));
        app.MapGet(
            "/admin/api/v2/events",
            (HttpContext context) => StreamEventsAsync(
                context,
                administration,
                () => ResolveIdentity(context.Request, accessToken, browserSessions),
                cancellationToken));
        app.MapGet("/admin/api/v2/live", (HttpContext context) =>
            AdminLiveView.StreamGamesAsync(context, administration, sessions,
                () => ResolveIdentity(context.Request, accessToken, browserSessions), cancellationToken));
        app.MapGet("/admin/api/v2/games/{key}/sessions/{sessionId:guid}/output",
            (HttpContext context, string key, Guid sessionId) =>
                AdminLiveView.StreamSessionAsync(context, key, sessionId, sessions,
                    () => ResolveIdentity(context.Request, accessToken, browserSessions), cancellationToken));
        app.MapPost(
            "/admin/api/games",
            async (HttpContext context, AdminGameConfiguration configuration, CancellationToken token) =>
                Results.Created(
                    $"/admin/api/games/{Uri.EscapeDataString(configuration.Key)}",
                    await administration.CreateAsync(configuration, token, ResolveActor(context))));
        app.MapPut(
            "/admin/api/games/{key}/settings",
            async (
                HttpContext context,
                string key,
                AdminGameSettingsUpdate update,
                CancellationToken token) =>
                Results.Ok(await administration.UpdateSettingsAsync(key, update, token, ResolveActor(context))));
        app.MapPost(
            "/admin/api/games/{key}/rebang",
            async (
                HttpContext context,
                string key,
                AdminRebangRequest request,
                CancellationToken token) =>
                Results.Ok(
                    await administration.RebangAsync(
                        key,
                        request.Configuration,
                        request.Confirmation,
                        token,
                        ResolveActor(context))));
        app.MapPost(
            "/admin/api/games/{key}/reset",
            async (
                HttpContext context,
                string key,
                AdminConfirmationRequest request,
                CancellationToken token) =>
                Results.Ok(
                    await administration.ResetAsync(
                        key,
                        request.Confirmation,
                        token,
                        ResolveActor(context))));
        app.MapGet(
            "/admin/api/games/{key}/export",
            async (HttpContext context, string key) =>
            {
                var game = administration.GetForExport(key);
                var safeKey = string.Concat(
                    game.Key.Where(character => char.IsLetterOrDigit(character) || character is '-' or '_'));
                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = OpenTwGamePackageCodec.MediaType;
                context.Response.Headers.ContentDisposition =
                    $"attachment; filename=\"opentw-{safeKey}-edit{OpenTwGamePackageCodec.FileExtension}\"";
                await OpenTwGamePackageCodec.WriteAsync(
                    context.Response.Body,
                    game,
                    includeSecrets: false,
                    cancellationToken: context.RequestAborted);
            });
        app.MapPost(
            "/admin/api/convert/twa",
            async (HttpContext context) =>
            {
                var key = context.Request.Query["key"].FirstOrDefault();
                if (string.IsNullOrWhiteSpace(key))
                {
                    throw new ArgumentException("TWA conversion requires a game key.");
                }

                var safeKey = string.Concat(
                    key.Where(character => char.IsLetterOrDigit(character) || character is '-' or '_'));
                if (safeKey.Length == 0)
                {
                    throw new ArgumentException("TWA conversion requires a valid game key.");
                }

                context.Response.StatusCode = StatusCodes.Status200OK;
                context.Response.ContentType = OpenTwGamePackageCodec.MediaType;
                context.Response.Headers.ContentDisposition =
                    $"attachment; filename=\"opentw-{safeKey}-edit{OpenTwGamePackageCodec.FileExtension}\"";
                await OpenTwGamePackageCodec.ConvertTwaAsync(
                    context.Request.Body,
                    context.Response.Body,
                    key,
                    context.Request.Query["name"].FirstOrDefault(),
                    cancellationToken: context.RequestAborted);
            });
        app.MapPost(
            "/admin/api/import",
            async (HttpContext context) =>
            {
                var imported = await OpenTwGamePackageCodec.ReadImportAsync(
                    context.Request.Body,
                    context.Request.Query["key"].FirstOrDefault(),
                    context.Request.Query["name"].FirstOrDefault(),
                    cancellationToken: context.RequestAborted);
                if (!CurrentIdentity(context).CanManageGame(imported.Key))
                    throw new UnauthorizedAccessException("You are not assigned to this game.");
                var replace = bool.TryParse(
                    context.Request.Query["replace"].FirstOrDefault(),
                    out var parsedReplace) && parsedReplace;
                var summary = await administration.ImportAsync(
                    imported,
                    replace,
                    context.Request.Query["confirmation"].FirstOrDefault(),
                    context.RequestAborted,
                    ResolveActor(context));
                return Results.Ok(summary);
            });
        app.MapMethods(
            "/admin/api/{**path}",
            ["GET", "POST", "PUT", "PATCH", "DELETE"],
            (HttpContext context) => Results.Json(
                new
                {
                    error = $"The OpenTW administration endpoint '{context.Request.Path}' was not found."
                },
                statusCode: StatusCodes.Status404NotFound));
        app.MapFallbackToFile("index.html");

        await app.StartAsync(cancellationToken);
        var scheme = tls is null ? "http" : "https";
        var authority = new UriBuilder(scheme, listenerAddress.ToString(), port).Uri.GetLeftPart(UriPartial.Authority);
        Console.WriteLine($"OpenTW admin UI listening on {authority}");
        await app.WaitForShutdownAsync(cancellationToken);
    }

    private sealed record AdminTlsConfiguration(
        X509Certificate2 Certificate,
        X509Certificate2Collection CertificateChain);

    private static AdminTlsConfiguration? ResolveTlsConfiguration(
        string? certificatePath,
        string? certificatePassword,
        string? privateKeyPath)
    {
        if (certificatePath is null)
        {
            if (certificatePassword is not null || privateKeyPath is not null)
            {
                throw new ArgumentException(
                    "An admin certificate path is required when a certificate password or private key is configured.");
            }

            return null;
        }

        var resolvedCertificatePath = Path.GetFullPath(certificatePath);
        if (!File.Exists(resolvedCertificatePath))
        {
            throw new FileNotFoundException(
                "The configured admin TLS certificate was not found.",
                resolvedCertificatePath);
        }

        if (privateKeyPath is not null && certificatePassword is not null)
        {
            throw new ArgumentException(
                "Configure either a PEM private key or a PKCS#12 password, not both.");
        }

        X509Certificate2 certificate;
        var certificateChain = new X509Certificate2Collection();
        if (privateKeyPath is not null)
        {
            var resolvedPrivateKeyPath = Path.GetFullPath(privateKeyPath);
            if (!File.Exists(resolvedPrivateKeyPath))
            {
                throw new FileNotFoundException(
                    "The configured admin TLS private key was not found.",
                    resolvedPrivateKeyPath);
            }

            certificate = X509Certificate2.CreateFromPemFile(
                resolvedCertificatePath,
                resolvedPrivateKeyPath);
            if (!certificate.HasPrivateKey)
            {
                certificate.Dispose();
                throw new InvalidDataException(
                    "The configured PEM certificate does not contain the supplied private key.");
            }

            var pemCertificates = new X509Certificate2Collection();
            pemCertificates.ImportFromPemFile(resolvedCertificatePath);
            foreach (var candidate in pemCertificates)
            {
                if (!candidate.RawDataMemory.Span.SequenceEqual(certificate.RawDataMemory.Span))
                {
                    certificateChain.Add(candidate);
                }
            }
        }
        else
        {
            var certificates = X509CertificateLoader.LoadPkcs12CollectionFromFile(
                resolvedCertificatePath,
                certificatePassword,
                X509KeyStorageFlags.EphemeralKeySet);
            certificate = certificates
                .Cast<X509Certificate2>()
                .FirstOrDefault(candidate => candidate.HasPrivateKey)
                ?? throw new InvalidDataException(
                    "The configured PKCS#12 certificate does not contain a private key.");
            foreach (var candidate in certificates)
            {
                if (!candidate.RawDataMemory.Span.SequenceEqual(certificate.RawDataMemory.Span))
                {
                    certificateChain.Add(candidate);
                }
            }
        }

        return new AdminTlsConfiguration(certificate, certificateChain);
    }

    private static AdminIdentity? ResolveIdentity(
        HttpRequest request,
        string? configuredToken,
        AdminWebSessionStore browserSessions)
    {
        var identity = browserSessions.Resolve(request);
        if (identity is not null)
        {
            return identity;
        }

        if (string.IsNullOrEmpty(configuredToken))
        {
            return null;
        }

        var authorization = request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var suppliedBytes = Encoding.UTF8.GetBytes(authorization[prefix.Length..]);
        var expectedBytes = Encoding.UTF8.GetBytes(configuredToken);
        return suppliedBytes.Length == expectedBytes.Length &&
            CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes)
            ? new AdminIdentity("api-token", "api-token", "API token", AdminRole.SystemAdmin, [], true, 1)
            : null;
    }

    private static AdminIdentity CurrentIdentity(HttpContext context) =>
        (AdminIdentity)context.Items["AdminIdentity"]!;

    private static void AuthorizeRequest(HttpContext context, AdminIdentity identity,
        AdminControlStore controlStore, RuntimeGameAdministration administration)
    {
        var path = context.Request.Path.Value!.TrimEnd('/').ToLowerInvariant();
        if (path.StartsWith("/admin/api/system/", StringComparison.Ordinal))
        {
            if (path != "/admin/api/system/summary" && !identity.CanManageSystem)
                throw new UnauthorizedAccessException("Only System admins can manage server settings and web accounts.");
            return;
        }
        if (path.EndsWith("/operations/remove", StringComparison.Ordinal) &&
            !identity.CanCreateGames)
        {
            throw new UnauthorizedAccessException(
                "Removing game slots requires a Server or System admin.");
        }
        if (identity.Role != AdminRole.GameAdmin) return;
        if (context.Request.RouteValues.TryGetValue("key", out var key))
        {
            if (!identity.CanManageGame(key?.ToString()))
                throw new UnauthorizedAccessException("You are not assigned to this game.");
            return;
        }
        if (context.Request.RouteValues.TryGetValue("operationId", out var operationId))
        {
            var operation = controlStore.GetOperation(operationId!.ToString()!);
            if (!identity.CanManageGame(operation.GameKey ?? operation.ResultGameKey))
                throw new UnauthorizedAccessException("You are not assigned to this operation's game.");
            return;
        }
        if (HttpMethods.IsGet(context.Request.Method) && path is
            "/admin/api/games" or "/admin/api/v2/games" or "/admin/api/presets" or
            "/admin/api/catalog-defaults" or
            "/admin/api/events" or "/admin/api/v2/events" or "/admin/api/v2/operations" or
            "/admin/api/v2/live" or "/admin/api/v2/rankings" or
            "/admin/api/v2/configuration-schema" or "/admin/api/v2/capabilities") return;
        if (HttpMethods.IsPost(context.Request.Method) && path is
            "/admin/api/import" or "/admin/api/v2/operations/import" or "/admin/api/convert/twa")
        {
            var target = context.Request.Query["key"].FirstOrDefault();
            var isConversion = path == "/admin/api/convert/twa";
            if (identity.CanManageGame(target) && administration.List().Any(g =>
                string.Equals(g.Key, target, StringComparison.OrdinalIgnoreCase)) &&
                (isConversion || string.Equals(context.Request.Query["replace"], "true", StringComparison.OrdinalIgnoreCase))) return;
        }
        throw new UnauthorizedAccessException("Game admins can manage assigned games only. New game slots require a Server or System admin.");
    }

    private static async Task StreamEventsAsync(
        HttpContext context,
        RuntimeGameAdministration administration,
        Func<AdminIdentity?> resolveIdentity,
        CancellationToken serverCancellationToken)
    {
        using var streamCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted,
            serverCancellationToken);
        var cancellationToken = streamCancellation.Token;
        var rawAfter = context.Request.Headers["Last-Event-ID"].FirstOrDefault()
            ?? context.Request.Query["after"].FirstOrDefault();
        var afterSequence = long.TryParse(rawAfter, out var parsedSequence)
            ? Math.Max(0, parsedSequence)
            : 0;
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";
        context.Response.Headers.Append("X-Accel-Buffering", "no");
        await context.Response.WriteAsync(
            $"event: ready\ndata: {{\"afterSequence\":{afterSequence}}}\n\n",
            cancellationToken);
        await context.Response.Body.FlushAsync(cancellationToken);
        await foreach (var item in administration.Subscribe(
            afterSequence,
            cancellationToken))
        {
            var identity = resolveIdentity();
            if (identity is null) break;
            if (item.Type != "stream.gap" && !identity.CanManageGame(item.GameKey)) continue;
            await context.Response.WriteAsync(
                $"id: {item.Id}\nevent: {item.Type}\ndata: " +
                (item.Type == "stream.gap"
                    ? JsonSerializer.Serialize(item.Payload)
                    : JsonSerializer.Serialize(AdminOperationPresentation.ForClient(item), new JsonSerializerOptions(JsonSerializerDefaults.Web))) +
                "\n\n",
                cancellationToken);
            await context.Response.Body.FlushAsync(cancellationToken);
        }
    }

    private static long ParseRequiredEtag(HttpRequest request)
    {
        var value = request.Headers.IfMatch.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException(
                "Configuration PATCH requests require an If-Match revision ETag.");
        }
        value = value.Trim();
        if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) value = value[2..];
        value = value.Trim('"');
        if (!long.TryParse(value, out var revision) || revision < 1)
        {
            throw new ArgumentException($"If-Match ETag '{value}' is not a valid revision.");
        }
        return revision;
    }

    private static string QuoteEtag(long revision) => $"\"{revision}\"";

    private static string ResolveActor(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "local";
        return CurrentIdentity(context).UserName + "@" + address;
    }
}
