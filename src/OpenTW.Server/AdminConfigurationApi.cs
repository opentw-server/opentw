using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OpenTW.Core;

namespace OpenTW.Server;

internal sealed record AdminSecretPresence(bool UndergroundPasswordConfigured);

internal sealed record AdminEditableConfiguration(
    string Name,
    UniverseGenerationSettings GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices,
    string Description = "");

internal sealed record AdminEffectiveConfiguration(
    int SectorCount,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices,
    IReadOnlyList<AlienRaceDefinition> AlienRaces,
    IReadOnlyList<ShipClassDefinition> ShipClasses,
    IReadOnlyList<PlanetClassDefinition> PlanetClasses);

internal sealed record AdminConfigurationDocument(
    string Key,
    long Revision,
    AdminEditableConfiguration Configuration,
    AdminEffectiveConfiguration Effective,
    AdminSecretPresence Secrets,
    string PersistenceStatus,
    DateTimeOffset ReadAtUtc);

internal sealed record AdminConfigurationPatch(
    IReadOnlyDictionary<string, JsonElement> Changes);

internal sealed record AdminConfigurationValidationResult(
    bool Valid,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> ChangedPaths,
    AdminEditableConfiguration? Result);

internal sealed record AdminConfigurationField(
    string Path,
    string Type,
    string Category,
    string Impact,
    bool Advanced,
    bool Secret,
    string Description,
    string? Unit = null,
    string? Dependency = null);

internal sealed record AdminConfigurationSchema(
    int SchemaVersion,
    IReadOnlyList<AdminConfigurationField> Fields);

internal sealed class AdminRevisionConflictException : Exception
{
    public AdminRevisionConflictException(
        string key,
        long expectedRevision,
        long currentRevision,
        IReadOnlyList<string> changedPaths)
        : base(
            $"Game '{key}' configuration changed from revision {expectedRevision} " +
            $"to {currentRevision} while this draft was open.")
    {
        Key = key;
        ExpectedRevision = expectedRevision;
        CurrentRevision = currentRevision;
        ChangedPaths = changedPaths;
    }

    public string Key { get; }
    public long ExpectedRevision { get; }
    public long CurrentRevision { get; }
    public IReadOnlyList<string> ChangedPaths { get; }
}

internal sealed class AdminConfigurationApi
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly HashSet<string> NextExternFields = new(StringComparer.Ordinal)
    {
        "externHourLocal", "externMinuteLocal", "portRegenerationRatePercentPerDay",
        "maximumPortRegenerationPercentPerVisit", "portBustClearDays",
        "radiationLifetimeDays", "inactiveTraderDeletionDays", "cloakFailPercent",
        "ferrengiRegenerationPercent", "navigationHazardDispersionPercent"
    };

    private static readonly HashSet<string> NextLoginFields = new(StringComparer.Ordinal)
    {
        "closedGame", "accessSchedule", "timeLimitMinutesPerDay", "minimumLoginMinutes",
        "initialCredits", "initialHolds", "initialFighters", "defaultShipCategoryNumber",
        "newPlayerPlanetsEnabled", "allowAliases"
    };

    private static readonly HashSet<string> LiveCapacityFields = new(StringComparer.Ordinal)
    {
        "maximumUsers", "allowBuyouts", "maximumShips", "maximumPlanets",
        "maximumShipsPerCorporation", "maximumPlanetsPerCorporation",
        "maximumShipsPerUser", "maximumPlanetsPerUser"
    };

    private static readonly HashSet<string> AdvancedFields = new(StringComparer.Ordinal)
    {
        "undergroundPassword", "allowMbbsMegaRobBug", "highScoreUpdateMode",
        "highScoreDisplayType", "rankingsUpdateMode", "rankingsDisplayType",
        "entryLogBlackout", "gameLogBlackout", "triCronInitialChampionName",
        "triCronInitialHighScore", "triCronInitialJackpot", "inputBandwidthBitsPerSecond",
        "outputBandwidthBitsPerSecond", "mixedCorporationPenaltyEnabled",
        "alienGrudgesOverrideFederationProtection",
        "sectorFightersPreventAlienInterdictorHold", "alienRaces", "shipClasses",
        "planetClasses", "startupAnnouncement", "startupAnnouncementIsAnsi"
    };

    private readonly RuntimeGameAdministration _administration;
    private readonly AdminControlStore _controlStore;
    private readonly TimeProvider _timeProvider;

    public AdminConfigurationApi(
        RuntimeGameAdministration administration,
        AdminControlStore controlStore,
        TimeProvider? timeProvider = null)
    {
        _administration = administration;
        _controlStore = controlStore;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public object Capabilities() => new
    {
        apiVersion = 2,
        configurationPatch = true,
        dryRunValidation = true,
        etagConflicts = true,
        durableRevisions = true,
        resumableEvents = true,
        activityAudit = true,
        persistedOperations = true,
        secretRedaction = true,
        operationTiming = Enum.GetNames<AdminOperationTiming>()
    };

    public AdminConfigurationSchema Schema() => new(
        2,
        BuildFields().OrderBy(field => field.Path, StringComparer.Ordinal).ToArray());

    public IReadOnlyList<object> ListGames(Func<string, bool>? canAccess = null) => _administration.List()
        .Where(summary => canAccess is null || canAccess(summary.Key))
        .Select(summary => (object)new
        {
            summary.Key,
            summary.Name,
            summary.Description,
            summary.SectorCount,
            summary.OnlinePlayers,
            summary.Revision,
            variant = summary.GameplayRules.Variant,
            summary.UndergroundPasswordConfigured
        })
        .ToArray();

    public AdminConfigurationDocument Get(string key)
    {
        var (game, captured, revision) = _administration.CaptureVersionedConfiguration(key);
        var generation = captured.GenerationSettings ?? BuildLegacyGenerationSettings(game, captured);
        return new AdminConfigurationDocument(
            captured.Key,
            revision,
            new AdminEditableConfiguration(
                captured.Name,
                generation,
                captured.GameplayRules,
                captured.RefitPrices,
                captured.Description),
            new AdminEffectiveConfiguration(
                game.SectorCount,
                captured.GameplayRules,
                captured.RefitPrices,
                captured.ActiveAlienRaces ?? captured.AlienRaces,
                captured.ShipClasses,
                captured.PlanetClasses),
            new AdminSecretPresence(!string.IsNullOrEmpty(captured.UndergroundPassword)),
            "durable",
            _timeProvider.GetUtcNow());
    }

    private static UniverseGenerationSettings BuildLegacyGenerationSettings(OpenTwGame game,
        OpenTwConfigurationSnapshot captured) =>
        new(
            SectorCount: game.SectorCount,
            AlienRaces: captured.AlienRaces,
            ShipClasses: captured.ShipClasses,
            PlanetClasses: captured.PlanetClasses,
            ClassNinePortCount: game.CaptureSnapshot().Sectors.Count(
                sector => sector.Port?.Class == 9 || sector.DestroyedPortClass == 9),
            ProtectedFedSpaceSectorCount: game.ProtectedFedSpaceSectorCount);

    public AdminConfigurationValidationResult Validate(
        string key,
        AdminConfigurationPatch patch)
    {
        try
        {
            var result = ApplyPatch(key, patch, out _, out var paths, out _);
            return new AdminConfigurationValidationResult(true, [], paths, result);
        }
        catch (Exception exception) when (
            exception is ArgumentException or InvalidDataException or JsonException)
        {
            return new AdminConfigurationValidationResult(
                false,
                [exception.Message],
                NormalizePaths(patch),
                null);
        }
    }

    public Task<AdminConfigurationDocument> OpenAsync(string key, long expectedRevision,
        AdminGameLaunchSettings request, string actor, CancellationToken cancellationToken)
    {
        request.Validate();
        var now = _timeProvider.GetUtcNow();
        if (request.GameOpeningAtUtc is { } scheduled && scheduled <= now)
        {
            throw new ArgumentException("Choose an opening date and time in the future.");
        }
        var rules = request.ApplyTo(_administration.GetForExport(key).GameplayRules,
            now);
        var changes = new Dictionary<string, JsonElement>
        {
            ["/gameplayRules/gameOpeningAtUtc"] = JsonSerializer.SerializeToElement(rules.GameOpeningAtUtc, JsonOptions),
            ["/gameplayRules/truceDurationMinutes"] = JsonSerializer.SerializeToElement(rules.TruceDurationMinutes),
            ["/gameplayRules/allowLimpetMinesDuringTruce"] = JsonSerializer.SerializeToElement(rules.AllowLimpetMinesDuringTruce),
            ["/gameplayRules/closedGame"] = JsonSerializer.SerializeToElement(false),
            ["/gameplayRules/accessSchedule"] = JsonSerializer.SerializeToElement(GameAccessSchedule.Default, JsonOptions)
        };
        return PatchAsync(key, expectedRevision, new(changes), actor, cancellationToken);
    }

    public async Task<AdminConfigurationDocument> PatchAsync(
        string key,
        long expectedRevision,
        AdminConfigurationPatch patch,
        string actor,
        CancellationToken cancellationToken)
    {
        var currentRevision = _controlStore.GetRevision(key);
        if (expectedRevision != currentRevision)
        {
            throw new AdminRevisionConflictException(
                key,
                expectedRevision,
                currentRevision,
                _controlStore.ChangedPathsSince(key, expectedRevision));
        }

        var editable = ApplyPatch(
            key,
            patch,
            out var undergroundPassword,
            out var changedPaths,
            out var persistGenerationSettings);
        var game = _administration.GetForExport(key);
        await _administration.UpdateSettingsAsync(
            key,
            new AdminGameSettingsUpdate(
                editable.Name,
                persistGenerationSettings ? editable.GenerationSettings : null,
                editable.GameplayRules,
                editable.RefitPrices,
                undergroundPassword ?? game.UndergroundPassword,
                editable.Description),
            cancellationToken,
            actor,
            changedPaths,
            expectedRevision);
        return Get(key);
    }

    private AdminEditableConfiguration ApplyPatch(
        string key,
        AdminConfigurationPatch patch,
        out string? undergroundPassword,
        out IReadOnlyList<string> changedPaths,
        out bool persistGenerationSettings)
    {
        ArgumentNullException.ThrowIfNull(patch);
        if (patch.Changes is null || patch.Changes.Count == 0)
        {
            throw new ArgumentException("At least one configuration path must be changed.");
        }

        var game = _administration.GetForExport(key);
        var current = Get(key).Configuration;
        var root = JsonSerializer.SerializeToNode(current, JsonOptions)?.AsObject()
            ?? throw new InvalidOperationException("Unable to materialize game configuration.");
        undergroundPassword = null;
        var normalized = new List<string>();
        foreach (var change in patch.Changes)
        {
            var path = NormalizePath(change.Key);
            if (path == "/undergroundPassword")
            {
                undergroundPassword = change.Value.ValueKind == JsonValueKind.String
                    ? change.Value.GetString()
                    : throw new ArgumentException(
                        "The underground password must be a string.");
                ValidatePassword(undergroundPassword);
                normalized.Add(path);
                continue;
            }

            ApplyNodeChange(root, path, change.Value);
            normalized.Add(path);
        }

        AdminEditableConfiguration result;
        try
        {
            result = root.Deserialize<AdminEditableConfiguration>(JsonOptions)
                ?? throw new InvalidDataException("The patched configuration is invalid.");
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The patched configuration is invalid: " + exception.Message,
                nameof(patch), exception);
        }
        if (string.IsNullOrWhiteSpace(result.Name))
        {
            throw new ArgumentException("Game name cannot be empty.");
        }
        if (result.Description.Length > 65_536)
        {
            throw new ArgumentException("Game description cannot exceed 65,536 characters.");
        }
        persistGenerationSettings = game.GenerationSettings is not null || normalized.Any(
            path => path.Equals("/generationSettings", StringComparison.Ordinal) ||
                    path.StartsWith("/generationSettings/", StringComparison.Ordinal));
        if (persistGenerationSettings)
        {
            result.GenerationSettings.Validate();
        }
        result.GameplayRules.Validate();
        OpenTwGame.ValidateDefaultShip(result.GameplayRules,
            result.GenerationSettings.ShipClasses is { Count: > 0 } ships
                ? ships : OpenTwGame.DefaultShipClasses);
        result.RefitPrices.Validate();
        changedPaths = normalized.Distinct(StringComparer.Ordinal).Order().ToArray();
        return result;
    }

    private static void ApplyNodeChange(JsonObject root, string path, JsonElement value)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(segment => segment.Replace("~1", "/").Replace("~0", "~"))
            .ToArray();
        if (segments.Length == 0 || segments[0] is not (
                "name" or "description" or "generationSettings" or "gameplayRules" or "refitPrices"))
        {
            throw new ArgumentException($"Configuration path '{path}' is not editable.");
        }

        JsonObject parent = root;
        for (var index = 0; index < segments.Length - 1; index++)
        {
            if (parent[segments[index]] is not JsonObject child)
            {
                throw new ArgumentException(
                    $"Configuration path '{path}' does not identify an object property.");
            }
            parent = child;
        }

        var property = segments[^1];
        if (!parent.ContainsKey(property))
        {
            throw new ArgumentException($"Configuration path '{path}' does not exist.");
        }
        parent[property] = JsonNode.Parse(value.GetRawText());
    }

    private static IReadOnlyList<string> NormalizePaths(AdminConfigurationPatch patch) =>
        patch.Changes?.Keys.Select(NormalizePath).Distinct().Order().ToArray() ?? [];

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Configuration paths cannot be empty.");
        }
        if (path.StartsWith('/')) return path;
        return "/" + string.Join('/', path.Split('.', StringSplitOptions.RemoveEmptyEntries));
    }

    private static void ValidatePassword(string? password)
    {
        if (string.IsNullOrWhiteSpace(password) || password.Length > 25 ||
            password.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Underground password must contain 1 to 25 printable characters.");
        }
    }

    private static IEnumerable<AdminConfigurationField> BuildFields()
    {
        yield return Field("/name", typeof(string), "essentials", "live", false,
            "Display name shown in the game selector and login flow.");
        yield return Field("/description", typeof(string), "essentials", "live", false,
            "Optional public game description shown from the server menu.");
        foreach (var field in FieldsFor("/generationSettings", typeof(UniverseGenerationSettings)))
            yield return field;
        foreach (var field in FieldsFor("/gameplayRules", typeof(GameplayRuleSettings)))
            yield return field;
        foreach (var field in FieldsFor("/refitPrices", typeof(RefitPriceSettings)))
            yield return field;
        yield return new AdminConfigurationField(
            "/undergroundPassword",
            "string",
            "advanced",
            "live",
            true,
            true,
            "Write-only Underground password. Existing values are never returned.");
    }

    private static IEnumerable<AdminConfigurationField> FieldsFor(string prefix, Type type)
    {
        foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            var path = prefix + "/" + name;
            var isGeneration = prefix == "/generationSettings";
            var impact = isGeneration &&
                !LiveCapacityFields.Contains(name) &&
                name is not ("alienRaces" or "shipClasses" or "planetClasses")
                ? "rebang"
                : NextExternFields.Contains(name)
                    ? "nextExtern"
                    : NextLoginFields.Contains(name)
                        ? "nextLogin"
                        : "live";
            var category = ResolveCategory(prefix, name);
            var dependency = name switch
            {
                "turnsPerDay" or "turnAccumulationDays" => "/gameplayRules/unlimitedTurns=false",
                "deathsAllowedPerDay" => "/gameplayRules/deathDelayEnabled=true",
                var item when item.StartsWith("tournament", StringComparison.Ordinal) =>
                    "/gameplayRules/tournamentMode=true",
                var item when item.Contains("Bubble", StringComparison.Ordinal) =>
                    "/generationSettings/bubbleCount>0",
                "terraColonistRegenerationRate" =>
                    "/gameplayRules/terraColonistRegenerationMode",
                var item when item.StartsWith("playerPortFixed", StringComparison.Ordinal) =>
                    "/gameplayRules/playerPortMcicMode=Fixed",
                var item when item.StartsWith("playerPortBuyingMcic", StringComparison.Ordinal) ||
                              item.StartsWith("playerPortSellingMcic", StringComparison.Ordinal) =>
                    "/gameplayRules/playerPortMcicMode=Random",
                _ => null
            };
            yield return Field(
                path,
                property.PropertyType,
                category,
                impact,
                AdvancedFields.Contains(name),
                DescriptionFor(name, property.Name),
                UnitFor(name),
                dependency);
        }
    }

    private static string DescriptionFor(string name, string propertyName) => name switch
    {
        var item when item.StartsWith("playerPort", StringComparison.Ordinal) =>
            Humanize(propertyName) + ". Applies to newly player-built ports only; existing and generated ports are unchanged. Random ranges include both endpoints and roll independently per commodity.",
        "gameOpeningAtUtc" => "One-time opening timestamp. Entry stays closed until this time; scheduling is independent of truce.",
        "truceDurationMinutes" => "Truce duration measured from the opening timestamp. Zero opens with normal gameplay and no truce.",
        "allowLimpetMinesDuringTruce" => "Allow limpet deployment during truce. Deployed limpets remain inert until truce ends.",
        "defaultShipCategoryNumber" =>
            "Ship class granted to new traders and traders returning after destruction. " +
            "Applies at creation or re-entry without replacing existing ships. " +
            "Starting assets and destruction penalties still apply, capped by the chosen hull. " +
            "-1 preserves legacy defaults (class 1 for new traders, class 2 after destruction).",
        "maximumUsers" =>
            "Live trader-record capacity. Lowering it preserves existing traders and sessions, " +
            "but blocks new trader registration until usage is below the limit.",
        "allowBuyouts" =>
            "Use traditional shared ship and planet registries. When disabled, " +
            "corporations and individual traders receive separate ownership limits. Changing " +
            "modes preserves existing ships and planets.",
        "maximumShips" =>
            "Live ship-record capacity. Lowering it preserves existing ships, but blocks any " +
            "operation that needs a new ship record until usage is below the limit.",
        "maximumPlanets" =>
            "Live planet-record capacity. Lowering it preserves existing planets, but blocks new " +
            "planet creation until usage is below the limit. Zero derives the limit from the " +
            "current universe size and configured planet density.",
        "maximumShipsPerCorporation" =>
            "Maximum corporate ships collectively owned by all members of one corporation.",
        "maximumPlanetsPerCorporation" =>
            "Maximum corporate planets collectively owned by one corporation.",
        "maximumShipsPerUser" =>
            "Maximum personal ships owned by one trader.",
        "maximumPlanetsPerUser" =>
            "Maximum personal planets owned by one trader.",
        "classNinePortCount" =>
            "Number of full-service Class 9 StarDocks created on rebang. Zero automatically " +
            "creates one per 20,000 sectors, with the second beginning at 40,000 sectors.",
        "specialPortFirepowerPercent" =>
            "Firepower for generated Class 0 and Class 9 ports. Zero makes special ports " +
            "invincible; imported edits preserve this setting.",
        "protectedFedSpaceSectorCount" =>
            "Contiguous protected starting zone created on rebang. Sectors 1 through 10 " +
            "retain their classic topology except for the optional Terra-to-StarDock exit; higher values extend the connected zone " +
            "through the selected sector number.",
        "stardockAdjacentToTerra" =>
            "On creation or rebang, replace Terra's sixth exit (to sector 7) with the primary " +
            "StarDock. Return via StarDock -> 10 -> 2 -> 1. Sector 7 remains reachable from " +
            "2 and 8 and retains every outbound warp. Defaults to off.",
        "hiddenStardock" =>
            "Removes the special S StarDock shortcut from Move to NavPoint. Players must " +
            "discover or assign its sector normally.",
        "startupAnnouncement" =>
            "Optional per-game announcement shown by the conditional A command on the " +
            "selected-game menu. A blank value removes the menu option.",
        "startupAnnouncementIsAnsi" =>
            "Treat the startup announcement as preformatted ANSI instead of semantic text.",
        "sectorFightersPreventAlienInterdictorHold" =>
            "When enabled, one or more deployed sector fighters prevent planetary or shipboard Interdictor Generators from holding alien traders. Human traders remain subject to IG holds regardless of sector fighters.",
        _ => $"OpenTW {Humanize(propertyName)} setting."
    };

    private static AdminConfigurationField Field(
        string path,
        Type type,
        string category,
        string impact,
        bool advanced,
        string description,
        string? unit = null,
        string? dependency = null) => new(
            path,
            TypeName(type),
            category,
            impact,
            advanced,
            false,
            description,
            unit,
            dependency);

    private static string ResolveCategory(string prefix, string name)
    {
        if (name is "gameOpeningAtUtc" or "truceDurationMinutes" or "allowLimpetMinesDuringTruce")
            return "access";
        if (name == "defaultShipCategoryNumber") return "players";
        if (LiveCapacityFields.Contains(name)) return "essentials";
        if (prefix == "/generationSettings") return "universe";
        if (prefix == "/refitPrices") return "economy";
        if (name.Contains("alien", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("ferrengi", StringComparison.OrdinalIgnoreCase)) return "aliens";
        if (name.Contains("photon", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("cannon", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("combat", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("capture", StringComparison.OrdinalIgnoreCase)) return "combat";
        if (name.Contains("port", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("price", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("terra", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("bank", StringComparison.OrdinalIgnoreCase)) return "economy";
        if (name.Contains("latency", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("delay", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("extern", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("bandwidth", StringComparison.OrdinalIgnoreCase)) return "timing";
        if (name.Contains("tournament", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("initial", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("corporation", StringComparison.OrdinalIgnoreCase)) return "players";
        if (name.Contains("access", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("login", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("timeLimit", StringComparison.OrdinalIgnoreCase)) return "access";
        return AdvancedFields.Contains(name) ? "advanced" : "essentials";
    }

    private static string TypeName(Type type)
    {
        var unwrapped = Nullable.GetUnderlyingType(type) ?? type;
        if (unwrapped == typeof(bool)) return "boolean";
        if (unwrapped.IsEnum) return "enum";
        if (unwrapped == typeof(string)) return "string";
        if (unwrapped == typeof(DateTimeOffset)) return "datetime";
        if (unwrapped.IsPrimitive || unwrapped == typeof(decimal)) return "number";
        if (typeof(System.Collections.IEnumerable).IsAssignableFrom(unwrapped)) return "array";
        return "object";
    }

    private static string? UnitFor(string name) =>
        name.EndsWith("Milliseconds", StringComparison.Ordinal) ? "ms" :
        name.EndsWith("Seconds", StringComparison.Ordinal) ? "seconds" :
        name.EndsWith("Minutes", StringComparison.Ordinal) ? "minutes" :
        name.EndsWith("Days", StringComparison.Ordinal) ? "days" :
        name.Contains("Percent", StringComparison.Ordinal) ? "%" : null;

    private static string Humanize(string value) =>
        System.Text.RegularExpressions.Regex.Replace(value, "([a-z0-9])([A-Z])", "$1 $2");
}
