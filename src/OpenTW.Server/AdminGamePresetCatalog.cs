using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using OpenTW.Core;
using OpenTW.Data;

namespace OpenTW.Server;

internal sealed record AdminGamePresetSource(
    string Kind,
    string Profile,
    int CapturedFieldCount);

internal sealed record AdminGamePreset(
    string Id,
    string Name,
    string Description,
    AdminGamePresetSource Source,
    UniverseGenerationSettings GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices);

internal sealed record AdminGamePresetDocument(
    int SchemaVersion,
    string Id,
    string Name,
    string Description,
    AdminGamePresetSource Source,
    JsonObject? GenerationOverrides,
    JsonObject? GameplayRuleOverrides,
    JsonObject? RefitPriceOverrides,
    string? EditPath);

internal sealed class AdminGamePresetCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IReadOnlyList<AdminGamePreset> _presets;

    private AdminGamePresetCatalog(IReadOnlyList<AdminGamePreset> presets)
    {
        _presets = presets;
    }

    public IReadOnlyList<AdminGamePreset> List() => _presets;

    public static AdminGamePresetCatalog Load(string path)
    {
        if (!File.Exists(path))
        {
            return new AdminGamePresetCatalog([]);
        }

        var documents = JsonSerializer.Deserialize<AdminGamePresetDocument[]>(
                File.ReadAllText(path),
                JsonOptions)
            ?? throw new InvalidDataException("The game preset catalog is empty.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var presets = new List<AdminGamePreset>(documents.Length);
        var catalogDirectory = Path.GetDirectoryName(Path.GetFullPath(path))
            ?? throw new InvalidDataException("The game preset catalog path has no directory.");
        foreach (var document in documents)
        {
            if (document.SchemaVersion is not (1 or 2))
            {
                throw new InvalidDataException(
                    $"Preset '{document.Id}' uses unsupported schema {document.SchemaVersion}.");
            }
            if (string.IsNullOrWhiteSpace(document.Id) || !ids.Add(document.Id))
            {
                throw new InvalidDataException(
                    $"Preset id '{document.Id}' is empty or duplicated.");
            }

            UniverseGenerationSettings generation;
            GameplayRuleSettings rules;
            RefitPriceSettings prices;
            if (document.SchemaVersion == 2)
            {
                var editPath = ResolveEditPath(catalogDirectory, document);
                using var edit = File.OpenRead(editPath);
                var configuration = OpenTwGamePackageCodec.ReadConfigurationAsync(edit)
                    .GetAwaiter()
                    .GetResult();
                generation = configuration.GenerationSettings;
                rules = configuration.GameplayRules.UpgradeToCurrent();
                prices = configuration.RefitPrices;
            }
            else
            {
                generation = Merge(
                    new UniverseGenerationSettings(),
                    document.GenerationOverrides);
                rules = Merge(
                        GameplayRuleSettings.Default,
                        document.GameplayRuleOverrides)
                    .UpgradeToCurrent();
                prices = Merge(
                    RefitPriceSettings.Default,
                    document.RefitPriceOverrides);
            }
            generation.Validate();
            rules.Validate();
            prices.Validate();
            presets.Add(new AdminGamePreset(
                document.Id,
                document.Name,
                document.Description,
                document.Source,
                generation,
                rules,
                prices));
        }

        return new AdminGamePresetCatalog(
            presets.OrderBy(preset => preset.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }

    private static string ResolveEditPath(
        string catalogDirectory,
        AdminGamePresetDocument document)
    {
        if (string.IsNullOrWhiteSpace(document.EditPath) ||
            Path.IsPathRooted(document.EditPath))
        {
            throw new InvalidDataException(
                $"Preset '{document.Id}' has no valid packaged edit path.");
        }

        var fullPath = Path.GetFullPath(
            Path.Combine(
                catalogDirectory,
                document.EditPath.Replace('/', Path.DirectorySeparatorChar)));
        var relativePath = Path.GetRelativePath(catalogDirectory, fullPath);
        if (relativePath.Equals("..", StringComparison.Ordinal) ||
            relativePath.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal) ||
            !Path.GetExtension(fullPath).Equals(
                OpenTwGamePackageCodec.FileExtension,
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Preset '{document.Id}' points outside the packaged edit directory.");
        }

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException(
                $"Packaged edit for preset '{document.Id}' was not found.",
                fullPath);
        }

        return fullPath;
    }

    private static T Merge<T>(T defaults, JsonObject? overrides)
    {
        var root = JsonSerializer.SerializeToNode(defaults, JsonOptions)?.AsObject()
            ?? throw new InvalidOperationException(
                $"Unable to serialize preset defaults for {typeof(T).Name}.");
        if (overrides is not null)
        {
            MergeObjects(root, overrides);
        }

        return root.Deserialize<T>(JsonOptions)
            ?? throw new InvalidDataException(
                $"Unable to deserialize preset configuration for {typeof(T).Name}.");
    }

    private static void MergeObjects(JsonObject target, JsonObject overrides)
    {
        foreach (var entry in overrides)
        {
            if (entry.Value is JsonObject overrideObject &&
                target[entry.Key] is JsonObject targetObject)
            {
                MergeObjects(targetObject, overrideObject);
            }
            else
            {
                target[entry.Key] = entry.Value?.DeepClone();
            }
        }
    }
}
