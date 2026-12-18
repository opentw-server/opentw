using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTW.Core;

namespace OpenTW.Data;

public sealed record OpenTwEditPackageManifest(
    string Format,
    int FormatVersion,
    string Profile,
    DateTimeOffset CreatedAtUtc,
    string Producer,
    IReadOnlyList<OpenTwEditPackageEntry> Entries);

public sealed record OpenTwEditPackageEntry(
    string Type,
    int Version,
    string Path,
    string MediaType,
    bool Required,
    long UncompressedBytes,
    string Sha256);

public sealed record OpenTwEditConfiguration(
    int SchemaVersion,
    string Key,
    string Name,
    UniverseGenerationSettings GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices,
    string? UndergroundPassword,
    string Description = "");

public sealed record OpenTwEditContents(
    string Key,
    string Name,
    UniverseGenerationSettings GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices,
    string? UndergroundPassword,
    string Description = "");

public sealed record OpenTwEditCatalog<T>(
    int SchemaVersion,
    IReadOnlyList<T> Items);

// Read-only compatibility model for packages exported before the .otw format.
public sealed record OpenTwGamePackage(
    int SchemaVersion,
    DateTimeOffset ExportedAtUtc,
    OpenTwGameSnapshot Game);

public static class OpenTwGamePackageCodec
{
    public const string FileExtension = ".otw";
    public const string MediaType = "application/vnd.opentw.edit+zip";
    public const string FormatIdentifier = "org.opentw.edit";
    public const string Profile = "configuration";
    public const int CurrentFormatVersion = 1;
    public const int CurrentConfigurationSchemaVersion = 1;
    public const int CurrentCatalogSchemaVersion = 1;

    private const int LegacyPackageSchemaVersion = 1;
    private const string ManifestPath = "manifest.json";
    private const string ConfigurationPath = "configuration.json";
    private const string ShipCatalogPath = "catalogs/ships.json";
    private const string PlanetCatalogPath = "catalogs/planets.json";
    private const string AlienCatalogPath = "catalogs/aliens.json";
    private const string ConfigurationType = "org.opentw.configuration";
    private const string ShipCatalogType = "org.opentw.catalog.ships";
    private const string PlanetCatalogType = "org.opentw.catalog.planets";
    private const string AlienCatalogType = "org.opentw.catalog.aliens";
    private const string JsonMediaType = "application/json";
    private const int MaximumEntries = 64;
    public const long MaximumInputBytes = 256L * 1024 * 1024;
    private const long MaximumEntryBytes = 32L * 1024 * 1024;
    private const long MaximumTotalUncompressedBytes = 64L * 1024 * 1024;

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly HashSet<string> KnownTypes =
    [
        ConfigurationType,
        ShipCatalogType,
        PlanetCatalogType,
        AlienCatalogType
    ];

    public static bool HasPackageHeader(ReadOnlySpan<byte> data)
    {
        return data.Length >= 4 &&
            data[0] == (byte)'P' &&
            data[1] == (byte)'K' &&
            data[2] is 3 or 5 or 7 &&
            data[3] is 4 or 6 or 8;
    }

    public static async Task WriteAsync(
        Stream stream,
        OpenTwGame game,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default,
        bool includeSecrets = true)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(game);

        var configuration = game.CaptureConfiguration(includeSecrets);
        var generationSettings = configuration.GenerationSettings
            ?? throw new InvalidOperationException(
                $"Game '{game.Key}' has no generation settings and cannot be exported as an OpenTW edit.");
        await WriteConfigurationAsync(
            stream,
            configuration.Key,
            configuration.Name,
            generationSettings,
            configuration.GameplayRules,
            configuration.RefitPrices,
            configuration.ShipClasses,
            configuration.PlanetClasses,
            configuration.AlienRaces,
            timeProvider,
            cancellationToken,
            configuration.UndergroundPassword,
            configuration.Description);
    }

    public static async Task WriteConfigurationAsync(
        Stream stream,
        string key,
        string name,
        UniverseGenerationSettings generationSettings,
        GameplayRuleSettings gameplayRules,
        RefitPriceSettings refitPrices,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(generationSettings);
        ArgumentNullException.ThrowIfNull(gameplayRules);
        ArgumentNullException.ThrowIfNull(refitPrices);
        generationSettings.Validate();
        gameplayRules.Validate();
        refitPrices.Validate();
        await WriteConfigurationAsync(
            stream,
            key,
            name,
            generationSettings,
            gameplayRules,
            refitPrices,
            generationSettings.ShipClasses ?? OpenTwGame.DefaultShipClasses,
            generationSettings.PlanetClasses ?? OpenTwGame.DefaultPlanetClasses,
            generationSettings.AlienRaces ?? [],
            timeProvider,
            cancellationToken,
            undergroundPassword: null,
            description: string.Empty);
    }

    private static async Task WriteConfigurationAsync(
        Stream stream,
        string key,
        string name,
        UniverseGenerationSettings generationSettings,
        GameplayRuleSettings gameplayRules,
        RefitPriceSettings refitPrices,
        IReadOnlyList<ShipClassDefinition> shipClasses,
        IReadOnlyList<PlanetClassDefinition> planetClasses,
        IReadOnlyList<AlienRaceDefinition> alienRaces,
        TimeProvider? timeProvider,
        CancellationToken cancellationToken,
        string? undergroundPassword,
        string description)
    {
        var configuration = new OpenTwEditConfiguration(
            CurrentConfigurationSchemaVersion,
            key,
            name,
            generationSettings with
            {
                AlienRaces = null,
                ShipClasses = null,
                PlanetClasses = null
            },
            gameplayRules,
            refitPrices,
            undergroundPassword,
            description);

        var components = new[]
        {
            CreateComponent(ConfigurationType, ConfigurationPath, configuration),
            CreateComponent(
                ShipCatalogType,
                ShipCatalogPath,
                new OpenTwEditCatalog<ShipClassDefinition>(
                    CurrentCatalogSchemaVersion,
                    shipClasses.ToArray())),
            CreateComponent(
                PlanetCatalogType,
                PlanetCatalogPath,
                new OpenTwEditCatalog<PlanetClassDefinition>(
                    CurrentCatalogSchemaVersion,
                    planetClasses.ToArray())),
            CreateComponent(
                AlienCatalogType,
                AlienCatalogPath,
                new OpenTwEditCatalog<AlienRaceDefinition>(
                    CurrentCatalogSchemaVersion,
                    alienRaces.ToArray()))
        };
        var manifest = new OpenTwEditPackageManifest(
            FormatIdentifier,
            CurrentFormatVersion,
            Profile,
            (timeProvider ?? TimeProvider.System).GetUtcNow(),
            "OpenTW",
            components.Select(component => component.ManifestEntry).ToArray());

        using var packageStream = new MemoryStream();
        using (var archive = new ZipArchive(packageStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            await WriteEntryAsync(
                archive,
                ManifestPath,
                JsonSerializer.SerializeToUtf8Bytes(manifest, SerializerOptions),
                cancellationToken);
            foreach (var component in components)
            {
                await WriteEntryAsync(
                    archive,
                    component.ManifestEntry.Path,
                    component.Payload,
                    cancellationToken);
            }
        }

        packageStream.Position = 0;
        await packageStream.CopyToAsync(stream, cancellationToken);
    }

    public static async Task<OpenTwGame> ReadAsync(
        Stream stream,
        string? key = null,
        string? name = null,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffered = await BufferAsync(stream, cancellationToken);
        if (!HasPackageHeader(buffered.GetBuffer().AsSpan(0, checked((int)buffered.Length))))
        {
            throw new InvalidDataException(
                "The selected file is not an OpenTW .otw edit package.");
        }

        return await ReadNativeAsync(
            buffered,
            key,
            name,
            timeProvider,
            cancellationToken);
    }

    public static async Task<OpenTwEditContents> ReadConfigurationAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffered = await BufferAsync(stream, cancellationToken);
        if (!HasPackageHeader(buffered.GetBuffer().AsSpan(0, checked((int)buffered.Length))))
        {
            throw new InvalidDataException(
                "The selected file is not an OpenTW .otw edit package.");
        }

        return await ReadNativeConfigurationAsync(buffered, cancellationToken);
    }

    public static async Task<OpenTwGame> ReadImportAsync(
        Stream stream,
        string? key = null,
        string? name = null,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffered = await BufferAsync(stream, cancellationToken);
        var data = buffered.ToArray();
        if (HasPackageHeader(data))
        {
            return await ReadNativeAsync(
                buffered,
                key,
                name,
                timeProvider,
                cancellationToken);
        }

        if (TwaGamePackageCodec.HasArchiveHeader(data))
        {
            buffered.Position = 0;
            return await TwaGamePackageCodec.ReadAsync(
                buffered,
                key,
                name,
                timeProvider,
                cancellationToken);
        }

        if (FirstNonWhitespace(data) == (byte)'{')
        {
            return await ReadLegacyJsonAsync(
                buffered,
                key,
                name,
                timeProvider,
                cancellationToken);
        }

        throw new InvalidDataException(
            "The selected file is not an OpenTW .otw edit package or a supported TWA import.");
    }

    public static async Task ConvertTwaAsync(
        Stream twaStream,
        Stream outputStream,
        string key,
        string? name = null,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(twaStream);
        ArgumentNullException.ThrowIfNull(outputStream);
        var converted = await TwaGamePackageCodec.ReadAsync(
            twaStream,
            key,
            name,
            timeProvider,
            cancellationToken);
        await WriteAsync(
            outputStream,
            converted,
            timeProvider,
            cancellationToken,
            includeSecrets: true);
    }

    private static async Task<OpenTwGame> ReadNativeAsync(
        MemoryStream buffered,
        string? key,
        string? name,
        TimeProvider? timeProvider,
        CancellationToken cancellationToken)
    {
        var configuration = await ReadNativeConfigurationAsync(buffered, cancellationToken);
        var normalizedKey = string.IsNullOrWhiteSpace(key)
            ? configuration.Key
            : key.Trim();
        var normalizedName = string.IsNullOrWhiteSpace(name)
            ? configuration.Name
            : name.Trim();
        var game = OpenTwGame.CreateGenerated(
            normalizedKey,
            normalizedName,
            configuration.GenerationSettings,
            timeProvider,
            refitPrices: configuration.RefitPrices,
            gameplayRules: configuration.GameplayRules);
        game.ConfigureUndergroundPassword(
            configuration.UndergroundPassword ?? OpenTwGame.DefaultUndergroundPassword);
        game.ConfigureDescription(configuration.Description);
        game.EnsureAlienTraders();
        return game;
    }

    private static async Task<OpenTwEditContents> ReadNativeConfigurationAsync(
        MemoryStream buffered,
        CancellationToken cancellationToken)
    {
        buffered.Position = 0;
        using var archive = new ZipArchive(buffered, ZipArchiveMode.Read, leaveOpen: true);
        if (archive.Entries.Count is 0 or > MaximumEntries)
        {
            throw new InvalidDataException(
                $"OpenTW edit packages must contain between 1 and {MaximumEntries} entries.");
        }

        var archiveEntries = new Dictionary<string, ZipArchiveEntry>(StringComparer.Ordinal);
        long totalBytes = 0;
        foreach (var entry in archive.Entries)
        {
            ValidateEntryPath(entry.FullName);
            if (!archiveEntries.TryAdd(entry.FullName, entry))
            {
                throw new InvalidDataException(
                    $"OpenTW edit package contains duplicate entry '{entry.FullName}'.");
            }

            if (entry.Length > MaximumEntryBytes)
            {
                throw new InvalidDataException(
                    $"OpenTW edit package entry '{entry.FullName}' exceeds the {MaximumEntryBytes / (1024 * 1024)} MB limit.");
            }

            totalBytes = checked(totalBytes + entry.Length);
            if (totalBytes > MaximumTotalUncompressedBytes)
            {
                throw new InvalidDataException(
                    $"OpenTW edit package expands beyond the {MaximumTotalUncompressedBytes / (1024 * 1024)} MB limit.");
            }
        }

        if (!archiveEntries.TryGetValue(ManifestPath, out var manifestEntry))
        {
            throw new InvalidDataException(
                $"OpenTW edit package is missing required entry '{ManifestPath}'.");
        }

        var manifest = Deserialize<OpenTwEditPackageManifest>(
            await ReadEntryAsync(manifestEntry, cancellationToken),
            ManifestPath);
        ValidateManifest(manifest, archiveEntries);
        var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var descriptor in manifest.Entries)
        {
            var payload = await ReadEntryAsync(archiveEntries[descriptor.Path], cancellationToken);
            var actualDigest = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
            if (!actualDigest.Equals(descriptor.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"OpenTW edit package entry '{descriptor.Path}' failed SHA-256 verification.");
            }

            payloads.Add(descriptor.Type, payload);
        }

        var configuration = Deserialize<OpenTwEditConfiguration>(
            payloads[ConfigurationType],
            ConfigurationPath);
        if (configuration.SchemaVersion != CurrentConfigurationSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported OpenTW configuration schema {configuration.SchemaVersion}; expected {CurrentConfigurationSchemaVersion}.");
        }

        var ships = ReadCatalog<ShipClassDefinition>(payloads, ShipCatalogType, ShipCatalogPath);
        var planets = ReadCatalog<PlanetClassDefinition>(payloads, PlanetCatalogType, PlanetCatalogPath);
        var aliens = ReadCatalog<AlienRaceDefinition>(payloads, AlienCatalogType, AlienCatalogPath);
        if (configuration.GenerationSettings is null ||
            configuration.GameplayRules is null ||
            configuration.RefitPrices is null)
        {
            throw new InvalidDataException(
                "OpenTW edit configuration is missing required settings.");
        }

        var generationSettings = (configuration.GenerationSettings with
        {
            ShipClasses = ships,
            PlanetClasses = planets,
            AlienRaces = aliens
        }).UpgradeToCurrent();
        generationSettings.Validate();
        var gameplayRules = configuration.GameplayRules.UpgradeToCurrent();
        gameplayRules.Validate();
        configuration.RefitPrices.Validate();

        return new OpenTwEditContents(
            configuration.Key,
            configuration.Name,
            generationSettings,
            gameplayRules,
            configuration.RefitPrices,
            configuration.UndergroundPassword,
            configuration.Description);
    }

    private static async Task<OpenTwGame> ReadLegacyJsonAsync(
        MemoryStream buffered,
        string? key,
        string? name,
        TimeProvider? timeProvider,
        CancellationToken cancellationToken)
    {
        buffered.Position = 0;
        OpenTwGamePackage package;
        try
        {
            package = await JsonSerializer.DeserializeAsync<OpenTwGamePackage>(
                buffered,
                SerializerOptions,
                cancellationToken)
                ?? throw new InvalidDataException("The legacy OpenTW package is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "The selected JSON file is not a supported legacy OpenTW game package.",
                exception);
        }

        if (package.SchemaVersion != LegacyPackageSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported legacy OpenTW package schema {package.SchemaVersion}; expected {LegacyPackageSchemaVersion}.");
        }

        var snapshot = package.Game with
        {
            Key = string.IsNullOrWhiteSpace(key) ? package.Game.Key : key.Trim(),
            Name = string.IsNullOrWhiteSpace(name) ? package.Game.Name : name.Trim(),
            UniverseId = Guid.NewGuid(),
            RosterOperationId = null,
            PendingExternAtUtc = default
        };
        var game = OpenTwGame.RestoreSnapshot(snapshot, timeProvider);
        var validation = UniverseValidator.Validate(game);
        if (!validation.IsValid)
        {
            throw new InvalidDataException(
                "Legacy OpenTW package failed universe validation: " +
                string.Join(
                    "; ",
                    validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}")));
        }

        return game;
    }

    private static IReadOnlyList<T> ReadCatalog<T>(
        IReadOnlyDictionary<string, byte[]> payloads,
        string type,
        string path)
    {
        var catalog = Deserialize<OpenTwEditCatalog<T>>(payloads[type], path);
        if (catalog.SchemaVersion != CurrentCatalogSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported OpenTW catalog schema {catalog.SchemaVersion} in '{path}'; expected {CurrentCatalogSchemaVersion}.");
        }

        return catalog.Items
            ?? throw new InvalidDataException($"OpenTW catalog '{path}' has no items array.");
    }

    private static void ValidateManifest(
        OpenTwEditPackageManifest manifest,
        IReadOnlyDictionary<string, ZipArchiveEntry> archiveEntries)
    {
        if (!string.Equals(manifest.Format, FormatIdentifier, StringComparison.Ordinal) ||
            manifest.FormatVersion != CurrentFormatVersion ||
            !string.Equals(manifest.Profile, Profile, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Unsupported OpenTW edit package format '{manifest.Format}' version {manifest.FormatVersion} profile '{manifest.Profile}'.");
        }

        if (manifest.Entries is null || manifest.Entries.Count is 0 or > MaximumEntries - 1)
        {
            throw new InvalidDataException("OpenTW edit package manifest has an invalid entry list.");
        }

        var paths = new HashSet<string>(StringComparer.Ordinal);
        var types = new HashSet<string>(StringComparer.Ordinal);
        foreach (var descriptor in manifest.Entries)
        {
            if (descriptor is null ||
                string.IsNullOrWhiteSpace(descriptor.Type) ||
                string.IsNullOrWhiteSpace(descriptor.MediaType) ||
                string.IsNullOrWhiteSpace(descriptor.Sha256))
            {
                throw new InvalidDataException(
                    "OpenTW edit package manifest contains an incomplete component descriptor.");
            }

            ValidateEntryPath(descriptor.Path);
            if (!paths.Add(descriptor.Path) || !types.Add(descriptor.Type))
            {
                throw new InvalidDataException(
                    "OpenTW edit package manifest contains a duplicate component path or type.");
            }

            if (!archiveEntries.TryGetValue(descriptor.Path, out var entry))
            {
                throw new InvalidDataException(
                    $"OpenTW edit package is missing manifest entry '{descriptor.Path}'.");
            }

            var knownType = KnownTypes.Contains(descriptor.Type);
            if (descriptor.Version < 1 ||
                (knownType && !descriptor.MediaType.Equals(JsonMediaType, StringComparison.Ordinal)) ||
                descriptor.UncompressedBytes != entry.Length ||
                descriptor.Sha256.Length != 64 ||
                !descriptor.Sha256.All(Uri.IsHexDigit))
            {
                throw new InvalidDataException(
                    $"OpenTW edit package descriptor for '{descriptor.Path}' is invalid.");
            }

            if (!knownType && descriptor.Required)
            {
                throw new InvalidDataException(
                    $"OpenTW edit package requires unsupported component type '{descriptor.Type}'.");
            }
        }

        foreach (var requiredType in KnownTypes)
        {
            var descriptor = manifest.Entries.SingleOrDefault(entry => entry.Type == requiredType);
            if (descriptor is null || !descriptor.Required || descriptor.Version != 1)
            {
                throw new InvalidDataException(
                    $"OpenTW edit package is missing required component type '{requiredType}'.");
            }
        }

        foreach (var archivePath in archiveEntries.Keys)
        {
            if (archivePath != ManifestPath && !paths.Contains(archivePath))
            {
                throw new InvalidDataException(
                    $"OpenTW edit package contains unlisted entry '{archivePath}'.");
            }
        }
    }

    private static PackageComponent CreateComponent<T>(
        string type,
        string path,
        T value)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(value, SerializerOptions);
        return new PackageComponent(
            new OpenTwEditPackageEntry(
                type,
                1,
                path,
                JsonMediaType,
                Required: true,
                payload.LongLength,
                Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant()),
            payload);
    }

    private static async Task WriteEntryAsync(
        ZipArchive archive,
        string path,
        byte[] payload,
        CancellationToken cancellationToken)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using var entryStream = entry.Open();
        await entryStream.WriteAsync(payload, cancellationToken);
    }

    private static async Task<byte[]> ReadEntryAsync(
        ZipArchiveEntry entry,
        CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        using var output = new MemoryStream(checked((int)entry.Length));
        await stream.CopyToAsync(output, cancellationToken);
        if (output.Length != entry.Length)
        {
            throw new InvalidDataException(
                $"OpenTW edit package entry '{entry.FullName}' ended unexpectedly.");
        }

        return output.ToArray();
    }

    private static async Task<MemoryStream> BufferAsync(
        Stream input,
        CancellationToken cancellationToken)
    {
        var output = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await input.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (output.Length + read > MaximumInputBytes)
            {
                output.Dispose();
                throw new InvalidDataException(
                    $"Import exceeds the {MaximumInputBytes / (1024 * 1024)} MB input limit.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        output.Position = 0;
        return output;
    }

    private static T Deserialize<T>(byte[] payload, string path)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload, SerializerOptions)
                ?? throw new InvalidDataException(
                    $"OpenTW edit package entry '{path}' is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"OpenTW edit package entry '{path}' contains invalid JSON.",
                exception);
        }
    }

    private static void ValidateEntryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.StartsWith("/", StringComparison.Ordinal) ||
            path.Contains('\\') ||
            path.Split('/').Any(segment => segment is "" or "." or ".."))
        {
            throw new InvalidDataException(
                $"OpenTW edit package contains unsafe entry path '{path}'.");
        }
    }

    private static byte FirstNonWhitespace(ReadOnlySpan<byte> data)
    {
        foreach (var value in data)
        {
            if (value is not (byte)' ' and not (byte)'\t' and not (byte)'\r' and not (byte)'\n')
            {
                return value;
            }
        }

        return 0;
    }

    private sealed record PackageComponent(
        OpenTwEditPackageEntry ManifestEntry,
        byte[] Payload);
}
