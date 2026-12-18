using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace OpenTW.Core;

public sealed record OpenTwLiveOption(string Value, string Label);
public sealed record OpenTwLiveField(string Key, string Label, string Group, string Type,
    bool ReadOnly = false, bool Advanced = false, double? Minimum = null, double? Maximum = null,
    IReadOnlyList<OpenTwLiveOption>? Options = null, string? Help = null);
public sealed record OpenTwLiveRow(string Id, string Name, string Detail, long SectorId, bool IsOnline = false);
public sealed record OpenTwLivePage(string Kind, int Total, int Offset, IReadOnlyList<OpenTwLiveRow> Items);
public sealed record OpenTwLiveRecord(string Kind, string Id, string Title, string Version,
    DateTimeOffset CapturedAtUtc, IReadOnlyList<OpenTwLiveField> Fields, IReadOnlyDictionary<string, object?> Values);
public sealed class OpenTwLiveConflictException(string currentVersion)
    : InvalidOperationException("This live record changed while you were editing. Reload it and review your changes before saving.")
{
    public string CurrentVersion { get; } = currentVersion;
}

public sealed partial class OpenTwGame
{
    private static readonly JsonSerializerOptions LiveJson = new(JsonSerializerDefaults.Web);
    private const long LiveMaximumInteger = 9_007_199_254_740_991; // exact browser integer range
    // Automatic production updates a tracked inventory baseline; other inventory
    // changes advance its token and continue to reject stale edits.
    private static readonly HashSet<string> LivePlanetInventoryFields =
        ["FuelOre", "Organics", "Equipment", "Fighters", "TreasuryCredits", "FuelOreColonists", "OrganicsColonists", "EquipmentColonists"];

    public OpenTwLivePage ListLiveRecords(string kind, string? search = null, int offset = 0, int limit = 50)
    {
        if (offset < 0 || limit is < 1 or > 100 || search?.Length > 100)
            throw new ArgumentException("Use a nonnegative offset, 1–100 records, and a search of up to 100 characters.");
        lock (_executionGate)
        {
            // The common sector browser must not format/sort a million records just to show page one.
            if (kind == "sectors" && string.IsNullOrWhiteSpace(search))
            {
                var items = Enumerable.Range(0, Math.Min(limit, Math.Max(0, _sectors.Count - offset)))
                    .Select(index => _sectors[(long)offset + index + 1])
                    .Select(s => new OpenTwLiveRow(s.Id.ToString(), $"Sector {s.Id}",
                        $"{s.Region} · {s.Planets.Count} planets · {s.Fighters:N0} fighters", s.Id)).ToArray();
                return new(kind, _sectors.Count, offset, items);
            }
            if (kind == "sectors" && long.TryParse(search, out var requestedSector))
            {
                var items = _sectors.TryGetValue(requestedSector, out var match)
                    ? new[] { new OpenTwLiveRow(match.Id.ToString(), $"Sector {match.Id}", $"{match.Region} · {match.Planets.Count} planets · {match.Fighters:N0} fighters", match.Id) }
                    : [];
                return new(kind, items.Length, offset, items.Skip(offset).Take(limit).ToArray());
            }
            if (kind == "ports" && string.IsNullOrWhiteSpace(search))
            {
                var total = _sectors.Values.Count(sector => sector.Port is not null);
                if (offset >= total) return new(kind, total, offset, []);
                var items = new List<OpenTwLiveRow>(Math.Min(limit, total - offset));
                var skipped = 0;
                // Sector identifiers are contiguous, as in the sector browser above.
                // Count raw records and format only the requested ascending page.
                for (long id = 1; id <= _sectors.Count && items.Count < limit; id++)
                {
                    var sector = _sectors[id];
                    if (sector.Port is not { } port || skipped++ < offset) continue;
                    items.Add(new(sector.Id.ToString(), port.Name,
                        $"Sector {sector.Id} · Class {port.Class} · {port.ProductPattern}", sector.Id));
                }
                return new(kind, total, offset, items.ToArray());
            }
            IEnumerable<OpenTwLiveRow> rows = kind switch
            {
                "sectors" => _sectors.Values.OrderBy(s => s.Id).Select(s => new OpenTwLiveRow(
                    s.Id.ToString(), $"Sector {s.Id}", $"{s.Region} · {s.Planets.Count} planets · {s.Fighters:N0} fighters", s.Id)),
                "ports" => _sectors.Values.Where(s => s.Port is not null).OrderBy(s => s.Id).Select(s => new OpenTwLiveRow(
                    s.Id.ToString(), s.Port!.Name, $"Sector {s.Id} · Class {s.Port.Class} · {s.Port.ProductPattern}", s.Id)),
                "planets" => _sectors.Values.SelectMany(s => Enumerable.Range(0, s.Planets.Count).Select(i =>
                    new OpenTwLiveRow(s.GetPlanetInventoryAt(i).RegistryNumber.ToString(), NormalizePlanetName(s.Planets[i]),
                        $"#{s.GetPlanetInventoryAt(i).RegistryNumber} · {s.GetPlanetInventoryAt(i).OwnerName} · Citadel {s.GetPlanetInventoryAt(i).CitadelLevel}", s.Id)))
                    .OrderBy(row => long.Parse(row.Id, CultureInfo.InvariantCulture)),
                "players" => _players.Values.Where(p => !p.IsObserver).OrderBy(p => p.TraderNumber).ThenBy(p => p.Name)
                    .Select(p => new OpenTwLiveRow(p.Id.ToString(), p.Name,
                        $"#{p.TraderNumber} · {(p.IsAlien ? "Alien" : p.CorporationNumber > 0 ? $"Corp {p.CorporationNumber}" : "Independent")} · {p.Experience:N0} experience", p.CurrentSectorId, p.IsOnline)),
                "ships" => _players.Values.Where(p => !p.IsObserver && !p.IsEliminated).SelectMany(p =>
                {
                    SyncCurrentShip(p);
                    return p.Ships.Values.OrderBy(s => s.Id).Select(s => new OpenTwLiveRow($"{p.Id}:{s.Id}", s.Name,
                        $"#{s.Id} · {s.Type} · {p.Name}{(s.IsCorporate ? " · Corporate" : "")}", s.SectorId, p.IsOnline && p.ShipId == s.Id));
                }),
                _ => throw new ArgumentException("Choose sectors, planets, ports, players, or ships.")
            };
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim();
                rows = rows.Where(row => row.Id.Equals(term, StringComparison.OrdinalIgnoreCase) ||
                    row.Name.Contains(term, StringComparison.OrdinalIgnoreCase) || row.Detail.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    row.SectorId.ToString(CultureInfo.InvariantCulture) == term);
            }
            // Materialize only the requested page. No universe snapshots or credential-bearing player objects leave the engine.
            return new(kind, rows.Count(), offset, rows.Skip(offset).Take(limit).ToArray());
        }
    }

    public OpenTwLiveRecord ReadLiveRecord(string kind, string id)
    {
        lock (_executionGate) return BuildLiveRecord(kind, id).Document(this);
    }

    public OpenTwLiveRecord EditLiveRecord(string kind, string id, string expectedVersion,
        IReadOnlyDictionary<string, JsonElement> changes)
    {
        lock (_executionGate)
        {
            var record = BuildLiveRecord(kind, id);
            var next = ValidateLiveRecordEdit(record, expectedVersion, changes);
            foreach (var (key, _) in changes) record.Setters[key](next[key]);
            record.AfterEdit(changes.Keys.ToArray());
            _cachedHighScoreReport = null;
            _cachedRankingsReport = null;
            return BuildLiveRecord(kind, record.UpdatedId?.Invoke() ?? id).Document(this);
        }
    }

    public void ValidateLiveRecordEdit(string kind, string id, string expectedVersion,
        IReadOnlyDictionary<string, JsonElement> changes)
    {
        lock (_executionGate) _ = ValidateLiveRecordEdit(BuildLiveRecord(kind, id), expectedVersion, changes);
    }

    private Dictionary<string, object?> ValidateLiveRecordEdit(LiveRecordBuilder record, string expectedVersion,
        IReadOnlyDictionary<string, JsonElement> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var current = record.Document(this);
        if (!string.Equals(expectedVersion, current.Version, StringComparison.Ordinal))
            throw new OpenTwLiveConflictException(current.Version);
        if (changes.Count is < 1 or > 100) throw new ArgumentException("Supply 1–100 changed fields.");
        var next = new Dictionary<string, object?>(record.Values);
        foreach (var (key, json) in changes)
        {
            var field = record.Fields.SingleOrDefault(field => field.Key == key);
            if (field is null || field.ReadOnly || !record.Setters.ContainsKey(key))
                throw new ArgumentException($"'{key}' is not an editable field on this record.");
            object? value;
            try
            {
                value = field.Type switch
                {
                    "boolean" => json.GetBoolean(),
                    "integer" => json.GetInt64(),
                    "number" => json.GetDouble(),
                    _ => json.GetString() ?? ""
                };
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException)
            { throw new ArgumentException($"Invalid value for {field.Label}.", e); }
            if (value is long or double)
            {
                var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                if (!double.IsFinite(number) || number < (field.Minimum ?? 0) || number > (field.Maximum ?? LiveMaximumInteger))
                    throw new ArgumentException($"{field.Label} is outside its allowed range.");
            }
            if (value is string text && (text.Length > 160 || text.Any(char.IsControl)))
                throw new ArgumentException($"{field.Label} must be at most 160 characters without control codes.");
            if (field.Options is not null && !field.Options.Any(option => option.Value == Convert.ToString(value, CultureInfo.InvariantCulture)))
                throw new ArgumentException($"Choose an available value for {field.Label}.");
            next[key] = value;
        }
        // Validate the complete proposed record before applying any field.
        record.Validate(next);
        return next;
    }

    private sealed class LiveRecordBuilder(string kind, string id, string title)
    {
        public readonly List<OpenTwLiveField> Fields = [];
        public readonly Dictionary<string, object?> Values = [];
        public readonly Dictionary<string, Action<object?>> Setters = [];
        public Action<IReadOnlyDictionary<string, object?>> Validate = _ => { };
        public Action<IReadOnlyList<string>> AfterEdit = _ => { };
        public Func<string>? UpdatedId;
        public string VersionExtra = "";
        public IReadOnlySet<string>? VersionIgnoredFields;

        public void Field(string key, string label, object? value, string group = "Overview", Action<object?>? set = null,
            bool advanced = false, double? min = null, double? max = null, IReadOnlyList<OpenTwLiveOption>? options = null, string? help = null, string? format = null)
        {
            var type = value is bool ? "boolean" : value is double ? "number" : value is int or long ? "integer" : "text";
            Fields.Add(new(key, label, group, format ?? type, set is null, advanced, min, max, options, help));
            Values[key] = value;
            if (set is not null) Setters[key] = set;
        }

        public void Property(object target, string key, string label, string group, bool advanced = false,
            double? min = null, double? max = null, IReadOnlyList<OpenTwLiveOption>? options = null)
        {
            var property = target.GetType().GetProperty(key)!;
            Field(key, label, property.GetValue(target), group, value => property.SetValue(target,
                Convert.ChangeType(value, property.PropertyType, CultureInfo.InvariantCulture)), advanced, min, max, options);
        }

        public OpenTwLiveRecord Document(OpenTwGame game)
        {
            var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                game.UniverseId + ":" + kind + ":" + id + ":" + VersionExtra + ":" + JsonSerializer.Serialize(
                    Values.Where(pair => pair.Key is not ("LastActiveAtUtc" or "DailyPlayTimeMilliseconds") &&
                        VersionIgnoredFields?.Contains(pair.Key) != true)
                        .ToDictionary(pair => pair.Key, pair => pair.Value), LiveJson))));
            return new(kind, id, title, version, game._timeProvider.GetUtcNow(), Fields, Values);
        }
    }

    private LiveRecordBuilder BuildLiveRecord(string kind, string id)
    {
        return kind switch
        {
            "sectors" => BuildLiveSector(FindLiveSector(id)),
            "ports" => BuildLivePort(FindLiveSector(id)),
            "players" => BuildLivePlayer(FindLivePlayer(id)),
            "ships" => BuildLiveShip(id),
            "planets" => BuildLivePlanet(id),
            _ => throw new ArgumentException("Choose sectors, planets, ports, players, or ships.")
        };
    }

    private Sector FindLiveSector(string id) => long.TryParse(id, out var number) && _sectors.TryGetValue(number, out var sector)
        ? sector : throw new KeyNotFoundException("Sector not found.");
    private PlayerState FindLivePlayer(string id) => Guid.TryParse(id, out var guid) && _players.TryGetValue(guid, out var player) && !player.IsObserver
        ? player : throw new KeyNotFoundException("Player not found.");
    private static long LiveLong(IReadOnlyDictionary<string, object?> values, string key) => Convert.ToInt64(values[key], CultureInfo.InvariantCulture);
    private static void LiveCapacity(IReadOnlyDictionary<string, object?> values, string current, string maximum)
    {
        if (LiveLong(values, current) > LiveLong(values, maximum))
            throw new ArgumentException($"{current} cannot exceed {maximum}. Adjust the capacity first or in the same edit.");
    }
    private IReadOnlyList<OpenTwLiveOption> LiveOwners() => new[] { new OpenTwLiveOption("none", "Unclaimed / none") }
        .Concat(_players.Values.Where(p => !p.IsObserver && !p.IsEliminated).OrderBy(p => p.Name)
            .Select(p => new OpenTwLiveOption($"player:{p.Id}", p.Name + (p.IsAlien ? " (alien)" : ""))))
        .Concat(_corporations.Values.OrderBy(c => c.Number).Select(c => new OpenTwLiveOption($"corp:{c.Number}", $"Corp {c.Number} · {c.Name}"))).ToArray();
    private string LiveOwner(Guid? player, int? corp, string name = "") => corp is > 0 ? $"corp:{corp}" : player is { } p ? $"player:{p}" :
        _players.Values.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } owner ? $"player:{owner.Id}" : "none";
    private (Guid? Player, int? Corp, string Name) ResolveLiveOwner(string token)
    {
        if (token == "none") return (null, null, "Unclaimed");
        if (token.StartsWith("player:") && _players.TryGetValue(Guid.Parse(token[7..]), out var player)) return (player.Id, null, player.Name);
        if (token.StartsWith("corp:") && _corporations.TryGetValue(int.Parse(token[5..]), out var corp)) return (null, corp.Number, $" [{corp.Number}]");
        throw new ArgumentException("Owner no longer exists. Reload the record.");
    }

    private string LivePlanetOwner(PlanetInventory planet)
    {
        var owner = planet.Ownership ?? InferLegacyPlanetOwnership(planet.OwnerName);
        return owner.Kind switch
        {
            PlanetOwnerKind.Trader => $"player:{owner.PlayerId}",
            PlanetOwnerKind.Corporation => $"corp:{owner.CorporationNumber}",
            PlanetOwnerKind.AlienRace => "race:" + owner.AlienRaceId,
            PlanetOwnerKind.Rogue => "rogue",
            PlanetOwnerKind.Unclaimed => "none",
            _ => "unresolved"
        };
    }

    private IReadOnlyList<OpenTwLiveOption> LivePlanetOwners(string current, string displayName)
    {
        var owners = LiveOwners().Concat(_alienRaceDefinitions.Select(race =>
            new OpenTwLiveOption("race:" + race.RaceId, race.SingularName + " (alien race)")))
            .Append(new OpenTwLiveOption("rogue", "Rogue")).ToList();
        if (!owners.Any(option => option.Value == current))
            owners.Add(new OpenTwLiveOption(current, displayName + " (current owner)"));
        return owners;
    }

    private void SetLivePlanetOwner(Sector sector, PlanetInventory planet, string token)
    {
        if (token == "unresolved") return;
        PlanetOwnership ownership;
        string name;
        if (token.StartsWith("race:", StringComparison.Ordinal))
        {
            var race = _alienRaceDefinitions.FirstOrDefault(race => race.RaceId == token[5..]) ??
                throw new ArgumentException("Alien race no longer exists. Reload the record.");
            name = race.SingularName;
            ownership = new(PlanetOwnerKind.AlienRace, AlienRaceId: race.RaceId);
        }
        else if (token == "rogue")
        {
            name = "Rogue";
            ownership = new(PlanetOwnerKind.Rogue);
        }
        else
        {
            var selected = ResolveLiveOwner(token);
            name = selected.Name;
            ownership = selected.Corp is > 0
                ? new(PlanetOwnerKind.Corporation, CorporationNumber: selected.Corp.Value)
                : selected.Player is { } playerId
                    ? new(PlanetOwnerKind.Trader, PlayerId: playerId)
                    : new(PlanetOwnerKind.Unclaimed);
        }
        sector.TryClaimPlanet(planet.RegistryNumber, ownership.Kind == PlanetOwnerKind.Corporation ? "(C)" : "(M)", name);
        planet.Ownership = ownership;
    }

    private LiveRecordBuilder BuildLiveSector(Sector sector)
    {
        var r = new LiveRecordBuilder("sectors", sector.Id.ToString(), $"Sector {sector.Id}");
        r.Field("Id", "Sector", sector.Id);
        r.Field("Region", "Region", sector.Region);
        r.Field("Warps", "Current outbound warps", string.Join(", ", sector.Warps));
        var newWarps = Enumerable.Range(0, 6).Select(index => index < sector.Warps.Count ? sector.Warps[index] : 0L).ToArray();
        for (var index = 0; index < 6; index++)
        {
            var slot = index;
            r.Field($"Warp{slot + 1}", $"Outbound warp {slot + 1} (0 = empty)", newWarps[slot], "Sector links", value => newWarps[slot] = Convert.ToInt64(value), true,
                max: SectorCount, help: "Directed link: the destination's return link is not changed automatically.");
        }
        r.Field("Planets", "Planets", string.Join(", ", sector.Planets));
        r.Field("Port", "Port", sector.Port?.Name ?? "None");
        r.Field("Beacon", "Beacon", sector.Beacon ?? "", "Environment", v => sector.Beacon = (string)v!);
        r.Field("NavigationHazardPercent", "Navigation hazard (%)", sector.NavigationHazardPercent, "Environment",
            sector.AllowsNavigationHazards ? v => { sector.RemoveNavigationHazard(100); sector.AddNavigationHazard(Convert.ToInt32(v)); }
        : null, max: 100,
            help: sector.AllowsNavigationHazards ? null : "Federation sectors do not permit navigation hazards.");
        r.Property(sector, "Fighters", "Deployed fighters", "Fighters");
        r.Property(sector, "FighterDisposition", "Fighter mode", "Fighters", options: [new("Defensive", "Defensive"), new("Offensive", "Offensive"), new("Toll", "Toll")]);
        r.Property(sector, "FighterTollCredits", "Toll (credits)", "Fighters", true);
        r.Property(sector, "ArmidMines", "Armid mines", "Mines");
        r.Property(sector, "LimpetMines", "Limpet mines", "Mines");
        var owners = LiveOwners();
        foreach (var type in new[] { "Fighter", "Armid", "Limpet" })
        {
            var token = type == "Fighter" ? LiveOwner(sector.FighterOwnerPlayerId ?? sector.FighterOwnerAlienId, sector.FighterOwnerCorporationNumber, sector.FighterOwnerName)
                : type == "Armid" ? LiveOwner(sector.ArmidMineOwnerPlayerId, sector.ArmidMineOwnerCorporationNumber, sector.ArmidMineOwnerName)
                : LiveOwner(sector.LimpetMineOwnerPlayerId, sector.LimpetMineOwnerCorporationNumber, sector.LimpetMineOwnerName);
            r.Field(type + "Owner", type + " owner", token, type == "Fighter" ? "Fighters" : "Mines", v =>
            {
                var owner = ResolveLiveOwner((string)v!);
                var display = owner.Corp is > 0 ? $"belong to Corp #{owner.Corp}" : "belong to " + owner.Name;
                if (type == "Fighter")
                {
                    sector.FighterOwnerPlayerId = owner.Player; sector.FighterOwnerAlienId = null;
                    if (owner.Player is { } ownerId && _players[ownerId].IsAlien) { sector.FighterOwnerPlayerId = null; sector.FighterOwnerAlienId = ownerId; }
                    sector.FighterOwnerCorporationNumber = owner.Corp; sector.FighterOwnerName = owner.Name; sector.FighterOwner = display;
                }
                else if (type == "Armid")
                { sector.ArmidMineOwnerPlayerId = owner.Player; sector.ArmidMineOwnerCorporationNumber = owner.Corp; sector.ArmidMineOwnerName = owner.Name; sector.ArmidMineOwner = display; }
                else
                { sector.LimpetMineOwnerPlayerId = owner.Player; sector.LimpetMineOwnerCorporationNumber = owner.Corp; sector.LimpetMineOwnerName = owner.Name; sector.LimpetMineOwner = display; }
            }, options: owners);
        }
        r.Validate = values =>
        {
            var links = Enumerable.Range(1, 6).Select(i => LiveLong(values, "Warp" + i)).Where(value => value > 0).ToArray();
            if (links.Length == 0 || links.Distinct().Count() != links.Length || links.Any(value => value == sector.Id || !_sectors.ContainsKey(value)))
                throw new ArgumentException("Use 1–6 distinct, existing destination sectors, excluding this sector.");
            if (!sector.AllowsNavigationHazards && LiveLong(values, "NavigationHazardPercent") != 0) throw new ArgumentException("Federation sectors cannot contain navigation hazards.");
            foreach (var type in new[] { "Fighter", "Armid", "Limpet" })
                if (LiveLong(values, type == "Fighter" ? "Fighters" : type + "Mines") > 0 && (string)values[type + "Owner"]! == "none")
                    throw new ArgumentException($"Choose an owner for the {type.ToLowerInvariant()} deployment.");
        };
        r.AfterEdit = changed =>
        {
            if (changed.Any(key => key.StartsWith("Warp", StringComparison.Ordinal)))
            {
                sector.Warps = newWarps.Where(value => value > 0).ToArray();
                (_inboundWarpOffsets, _inboundWarpSectorIds) = BuildInboundWarpIndex(_sectors);
                Interlocked.Increment(ref _topologyRevision);
                foreach (var player in _players.Values.Where(p => p.IsOnline && !p.IsAlien))
                    player.PendingSystemNotifications.Enqueue(new PlayerSystemNotification("The administrator updated sector links. Refresh your universe map."));
            }
        };
        return r;
    }

    private LiveRecordBuilder BuildLivePort(Sector sector)
    {
        var port = sector.Port ?? throw new KeyNotFoundException("This sector has no port.");
        var r = new LiveRecordBuilder("ports", sector.Id.ToString(), port.Name);
        r.Field("SectorId", "Sector", sector.Id);
        var newName = port.Name; var newClass = port.Class;
        var special = port.Class is 0 or 9;
        r.Field("Name", "Port name", port.Name, set: special ? null : value => newName = ((string)value!).Trim(),
            help: special ? "Reserved Class 0 and StarDock identities are protected." : null);
        r.Field("Class", "Port class", port.Class, set: special ? null : value => newClass = Convert.ToInt32(value),
            options: special ? null : Enumerable.Range(1, 8).Select(number => new OpenTwLiveOption(number.ToString(), $"Class {number} · {LivePortPattern(number)}")).ToArray());
        r.Field("ProductPattern", "Trading pattern (B buys, S sells)", port.ProductPattern);
        r.Property(port, "TreasuryCredits", "Treasury credits", "Economy");
        r.Property(port, "DefensiveValue", "Defensive strength", "Defense");
        foreach (var product in new[] { "FuelOre", "Organics", "Equipment" })
        {
            r.Property(port, product, product == "FuelOre" ? "Fuel ore" : product, "Inventory", max: int.MaxValue);
            r.Property(port, product + "Maximum", (product == "FuelOre" ? "Fuel ore" : product) + " capacity", "Capacity", true, max: int.MaxValue);
        }
        r.Property(port, "ConstructionDaysRemaining", "Construction days remaining", "Construction", true, max: int.MaxValue);
        r.Field("LastDockedTraderName", "Last docked trader", port.LastDockedTraderName, "Activity");
        r.Field("LastBustedPlayerName", "Last busted trader", port.LastBustedPlayerName, "Activity");
        r.Validate = values =>
        {
            if (string.IsNullOrWhiteSpace((string)values["Name"]!)) throw new ArgumentException("A port needs a name.");
            foreach (var product in new[] { "FuelOre", "Organics", "Equipment" }) LiveCapacity(values, product, product + "Maximum");
            if (((string)values["Name"]! != port.Name || LiveLong(values, "Class") != port.Class) &&
                _players.Values.Any(p => p.CurrentSectorId == sector.Id && (p.PendingPortTrade is not null || p.PendingPortAttack is not null || p.PendingPlanetaryPortTrade is not null || p.PendingPortTheft is not null)))
                throw new InvalidOperationException("Wait for port trading, theft, or combat to finish before changing the port identity or class.");
        };
        r.AfterEdit = _ =>
        {
            port.ReportFuelOre = port.FuelOre; port.ReportOrganics = port.Organics; port.ReportEquipment = port.Equipment;
            port.LastReportAtUtc = _timeProvider.GetUtcNow(); port.LastRegenerationAtUtc = _timeProvider.GetUtcNow();
            port.FuelOreRegenerationRemainder = port.OrganicsRegenerationRemainder = port.EquipmentRegenerationRemainder = 0;
            if (!special && (newName != port.Name || newClass != port.Class))
                sector.Port = port with { Name = newName, Class = newClass, ProductPattern = LivePortPattern(newClass) };
        };
        return r;
    }

    private static string LivePortPattern(int number) => number switch
    { 1 => "BBS", 2 => "BSB", 3 => "SBB", 4 => "SSB", 5 => "SBS", 6 => "BSS", 7 => "SSS", 8 => "BBB", _ => throw new ArgumentException("Invalid ordinary port class.") };

    private LiveRecordBuilder BuildLivePlayer(PlayerState player)
    {
        var r = new LiveRecordBuilder("players", player.Id.ToString(), player.Name);
        r.Field("TraderNumber", "Trader number", player.TraderNumber);
        r.Field("Name", "Player name / alias", player.Name, set: v => TryApplyTraderAliasRename(player, ((string)v!).Trim(), out _), help: "The login account is retained; asset ownership and corporation references follow the new name.");
        r.Field("AccountName", "Login account", player.AccountName);
        var previousCorp = player.CorporationNumber;
        r.Property(player, "CorporationNumber", "Corporation", "Membership", options: new[] { new OpenTwLiveOption("0", "Independent") }.Concat(_corporations.Values.OrderBy(c => c.Number).Select(c => new OpenTwLiveOption(c.Number.ToString(), $"#{c.Number} · {c.Name}"))).ToArray());
        r.Field("IsOnline", "Online now", player.IsOnline);
        r.Field("IsAlien", "Alien", player.IsAlien);
        r.Field("PromptMode", "Current activity", player.PromptMode.ToString());
        r.Field("Ship", "Current ship", $"#{player.ShipId} · {player.ShipName} · {player.ShipType}");
        r.Property(player, "ShipName", "Current ship name", "Identity");
        r.Field("CurrentPlanetRegistryNumber", "On planet number", player.CurrentPlanetRegistryNumber ?? 0);
        r.Field("ObserverEligible", "Observer access", IsObserverEligibleAccount(player.AccountName), "Access", value => SetObserverEligibility(player.AccountName, (bool)value!), true,
            help: "Allows this account to enter as an Observer; does not convert or discard its trader record.");
        r.Field("IsEliminated", "Ship destroyed", player.IsEliminated,
            help: "Temporary ship-loss state. The player remains registered and can return after the daily death delay expires at server-local midnight.");
        r.Property(player, "Credits", "Credits carried", "Economy");
        r.Property(player, "BankCredits", "Bank credits", "Economy");
        r.Property(player, "Experience", "Experience", "Standing");
        r.Property(player, "Alignment", "Alignment", "Standing", min: -LiveMaximumInteger);
        r.Property(player, "Turns", "Turns remaining (−1 = unlimited)", "Access", min: -1, max: int.MaxValue);
        r.Property(player, "FederalBountyCredits", "Federal bounty", "Standing", true);
        r.Property(player, "UndergroundBountyCredits", "Underground bounty", "Standing", true);
        r.Property(player, "IsFederallyCommissioned", "Imperial commission", "Standing", true);
        foreach (var field in new[] { "TotalDestructionCount", "TournamentDestructionCount", "FederalBountyCount", "UndergroundBountyCount" })
            r.Property(player, field, SplitLiveLabel(field), "History & bounties", true, max: int.MaxValue);
        r.Property(player, "LastDestructionActorName", "Killed by", "History & bounties", true);
        r.Field("LastDestructionCause", "Destruction cause", player.LastDestructionCause.ToString(), "History & bounties", v => player.LastDestructionCause = Enum.Parse<PlayerDestructionCause>((string)v!), true,
            options: Enum.GetNames<PlayerDestructionCause>().Select(n => new OpenTwLiveOption(n, n)).ToArray());
        r.Property(player, "DailyPlayTimeMilliseconds", "Time used today (milliseconds)", "Access", true);
        r.Field("PreviousSectorId", "Last sector", player.PreviousSectorId ?? 0, "Location", v => player.PreviousSectorId = Convert.ToInt64(v) == 0 ? null : Convert.ToInt64(v));
        r.Field("LastActiveAtUtc", "Last active", player.LastActiveAtUtc.ToString("O"), "History & bounties", v => player.LastActiveAtUtc = DateTimeOffset.Parse((string)v!, CultureInfo.InvariantCulture), true, format: "datetime");
        r.VersionExtra = player.AccountPasswordHash;
        r.Field("PasswordConfigured", "Account password is configured", player.AccountPasswordHash.Length > 0, "Password");
        r.Field("Password", "Replace account password", "", "Password", v => { if (((string)v!).Length > 0) player.AccountPasswordHash = PlayerAccountPassword.Hash((string)v!); }, true,
            help: "Blank keeps the existing password. Passwords are reset here, never returned or recorded in the audit trail.", format: "password");
        r.Field("ClearPassword", "Clear account password", false, "Password", v => { if ((bool)v!) player.AccountPasswordHash = ""; }, true);
        r.Property(player, "AnsiGraphicsEnabled", "ANSI graphics", "Preferences", true);
        r.Property(player, "SubspaceRadioChannel", "Subspace channel", "Preferences", true, max: 60000);
        r.Field("CurrentSectorId", "Current sector", player.CurrentSectorId, "Location", v => MovePlayerToSector(player, Convert.ToInt64(v)), min: 1, max: long.MaxValue,
            help: "Moving a player is allowed only at an idle Command prompt, without a tow. It does not trigger arrival combat.");
        r.Validate = values =>
        {
            var alias = ((string)values["Name"]!).Trim();
            if (alias.Length is < 1 or > 40 || _players.Values.Any(p => p.Id != player.Id && (p.Name.Equals(alias, StringComparison.OrdinalIgnoreCase) || p.AccountName.Equals(alias, StringComparison.OrdinalIgnoreCase))))
                throw new ArgumentException("Use a unique player name of 1–40 characters.");
            if (alias != player.Name && _playerIdsByName.TryGetValue(alias, out var duplicateId) && duplicateId != player.Id) throw new ArgumentException("That account name is already in use.");
            var newCorp = (int)LiveLong(values, "CorporationNumber");
            if (newCorp != previousCorp && previousCorp > 0 && _corporations.TryGetValue(previousCorp, out var oldCorp) && oldCorp.CeoPlayerId == player.Id)
                throw new InvalidOperationException("Transfer corporation CEO responsibility before changing this player's corporation.");
            if (newCorp != previousCorp && player.Ships.Values.Any(s => s.IsCorporate)) throw new InvalidOperationException("Transfer corporate ships before changing this player's corporation.");
            var lastSector = LiveLong(values, "PreviousSectorId");
            if (lastSector != 0 && !_sectors.ContainsKey(lastSector)) throw new ArgumentException("Last sector does not exist.");
            if (!DateTimeOffset.TryParse((string)values["LastActiveAtUtc"]!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)) throw new ArgumentException("Invalid last-active date.");
            if (LiveLong(values, "Turns") < 0 && !_gameplayRules.UnlimitedTurns) throw new ArgumentException("Only unlimited-turn games permit −1 turns.");
            ValidateLiveRelocation(player, LiveLong(values, "CurrentSectorId"));
        };
        r.AfterEdit = changed =>
        {
            if (player.CorporationNumber != previousCorp)
            {
                if (_corporations.TryGetValue(previousCorp, out var oldCorp)) oldCorp.MemberIds.Remove(player.Id);
                if (_corporations.TryGetValue(player.CorporationNumber, out var newCorp)) newCorp.MemberIds.Add(player.Id);
            }
            SyncCurrentShip(player);
            player.PendingSystemNotifications.Enqueue(new PlayerSystemNotification("The administrator updated your live player record."));
        };
        return r;
    }

    private void ValidateLiveRelocation(PlayerState player, long destination)
    {
        if (!_sectors.ContainsKey(destination)) throw new ArgumentException("Destination sector does not exist.");
        if (destination == player.CurrentSectorId) return;
        if (player.PromptMode != PromptMode.Command || player.CurrentPlanetRegistryNumber is not null || HasActiveTow(player) || IsPlayerBeingTowed(player.Id))
            throw new InvalidOperationException("Relocation requires an idle Command prompt with no landing, combat, trade, or tow in progress.");
    }

    private LiveRecordBuilder BuildLiveShip(string id)
    {
        var parts = id.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var number)) throw new KeyNotFoundException("Ship not found.");
        var owner = FindLivePlayer(parts[0]);
        SyncCurrentShip(owner);
        if (!owner.Ships.TryGetValue(number, out var ship)) throw new KeyNotFoundException("Ship not found.");
        var current = owner.ShipId == ship.Id;
        var newOwner = owner;
        var selectedClass = FindShipClass(ship.Type);
        var classKey = selectedClass?.CategoryNumber.ToString() ?? "current";
        var newClassKey = classKey;
        var r = new LiveRecordBuilder("ships", id, ship.Name);
        r.Field("Id", "Ship number", ship.Id);
        r.Field("Owner", "Registered owner", $"player:{owner.Id}", "Ownership", v =>
        {
            var picked = ResolveLiveOwner((string)v!);
            newOwner = picked.Player is { } playerId ? _players[playerId] : _players[_corporations[picked.Corp!.Value].CeoPlayerId];
            if (picked.Corp is > 0) ship.IsCorporate = true;
            else if (newOwner.Id != owner.Id) ship.IsCorporate = false;
        }, options: LiveOwners().Where(option => option.Value != "none").ToArray(),
            help: "Transfer requires an unoccupied ship. A corporation's CEO becomes its registered player.");
        r.Field("Type", "Ship class", ship.Type);
        r.Field("ShipClass", "Ship make & class", classKey, "Hull", v => newClassKey = (string)v!,
            options: (selectedClass is null ? new[] { new OpenTwLiveOption("current", ship.Type) } : []).Concat(_shipCatalog.Select(c => new OpenTwLiveOption(c.CategoryNumber.ToString(), $"#{c.CategoryNumber} · {c.Name}"))).ToArray(),
            help: "Changing hull updates class capacities and systems. Cargo and defenses must fit the new hull; they are not silently discarded.");
        r.Field("IsCurrentShip", "Player's current ship", current);
        r.Field("IsOnline", "Online pilot", current && owner.IsOnline);
        r.Property(ship, "Name", "Ship name", "Identity");
        r.Field("BuiltAtUtc", "Date built", ship.BuiltAtUtc.ToString("O"), "History", v => ship.BuiltAtUtc = DateTimeOffset.Parse((string)v!, CultureInfo.InvariantCulture), true, format: "datetime");
        r.Property(ship, "PortedCount", "Ports visited", "History", true, max: int.MaxValue);
        r.Property(ship, "KillCount", "Kills", "History", true, max: int.MaxValue);
        r.VersionExtra = ship.Password;
        r.Field("PasswordConfigured", "Ship password is configured", ship.Password.Length > 0, "Password");
        r.Field("Password", "Replace ship password", "", "Password", v => { if (((string)v!).Length > 0) ship.Password = (string)v!; }, true, format: "password", help: "Blank keeps the existing password.");
        r.Field("ClearPassword", "Clear ship password", false, "Password", v => { if ((bool)v!) ship.Password = ""; }, true);
        r.Property(ship, "IsCorporate", "Corporate ship", "Identity", true);
        r.Property(ship, "SectorId", "Current sector", "Location", min: 1, max: long.MaxValue);
        foreach (var key in new[] { "Holds", "FuelOre", "Organics", "Equipment", "Colonists", "Fighters", "Shields" })
            r.Property(ship, key, key == "FuelOre" ? "Fuel ore" : key, "Cargo & defenses", max: key is "Fighters" or "Shields" ? LiveMaximumInteger : int.MaxValue);
        foreach (var key in new[] { "PhotonMissiles", "ArmidMines", "LimpetMines", "GenesisTorpedoes", "AtomicDetonators", "MarkerBeacons", "CorbomiteDevices", "CloakingDevices", "EtherProbes", "MineDisruptors" })
            r.Property(ship, key, SplitLiveLabel(key), "Equipment", true, max: int.MaxValue);
        foreach (var key in new[] { "PlanetScanner", "PsychicProbe", "CanLandOnPlanets", "HasEscapePod", "HasInterdictorGenerator" })
            r.Property(ship, key, SplitLiveLabel(key), "Systems", true);
        r.Property(ship, "InterdictorActive", "Interdicting", "Systems", true);
        r.Property(ship, "IsEscapePod", "Escape pod", "Systems", true);
        r.Field("LimpetsAttached", "Attached limpets", ship.LimpetsAttached, "Equipment", v =>
        {
            var count = Convert.ToInt32(v); ship.LimpetsAttached = count;
            if (ship.LimpetAttachments.Count > count) ship.LimpetAttachments.RemoveRange(count, ship.LimpetAttachments.Count - count);
            while (ship.LimpetAttachments.Count < count) ship.LimpetAttachments.Add(new(null, null, "Editor"));
        }, true, max: 1000);
        r.Property(ship, "TransWarpDrive", "TransWarp drive", "Systems", true, max: 2, options: [new("0", "None"), new("1", "Type 1"), new("2", "Type 2")]);
        r.Property(ship, "LongRangeScanner", "Long-range scanner", "Systems", true, options: [new("None", "None"), new("Density", "Density"), new("Holo", "Holographic")]);
        foreach (var key in new[] { "MaxHolds", "MaxFighters", "MaxShields", "MaxFightersPerAttack", "TransportRange", "TurnsPerWarp" })
            r.Property(ship, key, SplitLiveLabel(key), "Capacity overrides", true, min: key == "TurnsPerWarp" ? 1 : 0, max: key is "MaxFighters" or "MaxShields" or "MaxFightersPerAttack" ? LiveMaximumInteger : int.MaxValue);
        r.Property(ship, "OffensiveOdds", "Offensive odds", "Capacity overrides", true, min: 0.01, max: 1000);
        r.Property(ship, "DefensiveOdds", "Defensive odds", "Capacity overrides", true, min: 0.01, max: 1000);
        r.Validate = values =>
        {
            if (!DateTimeOffset.TryParse((string)values["BuiltAtUtc"]!, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _)) throw new ArgumentException("Invalid build date.");
            if (string.IsNullOrWhiteSpace((string)values["Name"]!)) throw new ArgumentException("A ship needs a name.");
            LiveCapacity(values, "Holds", "MaxHolds"); LiveCapacity(values, "Fighters", "MaxFighters"); LiveCapacity(values, "Shields", "MaxShields");
            if (new[] { "FuelOre", "Organics", "Equipment", "Colonists" }.Sum(key => LiveLong(values, key)) > LiveLong(values, "Holds"))
                throw new ArgumentException("Cargo exceeds installed holds.");
            if ((bool)values["InterdictorActive"]! && !(bool)values["HasInterdictorGenerator"]!) throw new ArgumentException("Interdicting requires an installed generator.");
            var ownership = (string)values["Owner"]!;
            var futureOwner = ResolveLiveOwner(ownership);
            var futurePlayer = futureOwner.Player is { } futureId ? _players[futureId] : _players[_corporations[futureOwner.Corp!.Value].CeoPlayerId];
            if ((bool)values["IsCorporate"]! && futurePlayer.CorporationNumber == 0) throw new ArgumentException("Corporate ships require a corporation member as registered player.");
            if (ownership != $"player:{owner.Id}")
            {
                if (current || _players.Values.Any(p => p.TowedShipId == ship.Id)) throw new InvalidOperationException("A piloted or towed ship cannot be transferred. Move the pilot to another ship first.");
                var selected = ResolveLiveOwner(ownership);
                var target = selected.Player is { } playerId ? _players[playerId] : _players[_corporations[selected.Corp!.Value].CeoPlayerId];
                if (target.Id != owner.Id && target.Ships.ContainsKey(ship.Id)) throw new ArgumentException("The destination owner already has this ship number.");
            }
            if ((string)values["ShipClass"]! != classKey)
            {
                var definition = _shipCatalog.Single(c => c.CategoryNumber.ToString() == (string)values["ShipClass"]!);
                if (LiveLong(values, "Holds") > definition.MaxHolds || LiveLong(values, "Fighters") > definition.MaxFighters || LiveLong(values, "Shields") > definition.MaxShields)
                    throw new ArgumentException("Reduce holds, fighters and shields to fit the chosen class in this edit first.");
                if (current && owner.PromptMode != PromptMode.Command) throw new InvalidOperationException("Changing a piloted hull requires an idle Command prompt.");
                foreach (var key in new[] { "MaxHolds", "MaxFighters", "MaxShields", "MaxFightersPerAttack", "OffensiveOdds", "DefensiveOdds" })
                    if (!Equals(values[key], r.Values[key]) && Convert.ToDouble(values[key]) != Convert.ToDouble(r.Values[key]))
                        throw new ArgumentException("Change the hull first, then apply individual capacity overrides in a separate edit.");
            }
            var destination = LiveLong(values, "SectorId");
            if (!_sectors.ContainsKey(destination)) throw new ArgumentException("Destination sector does not exist.");
            if (current) ValidateLiveRelocation(owner, destination);
            else if (destination != ship.SectorId && _players.Values.Any(p => p.TowedShipId == ship.Id && p.Id == owner.Id))
                throw new InvalidOperationException("Release the ship from tow before relocating it.");
        };
        r.AfterEdit = changed =>
        {
            if (newClassKey != classKey)
            {
                var definition = _shipCatalog.Single(c => c.CategoryNumber.ToString() == newClassKey);
                var template = CreatePurchasedShip(ship.Id, ship.Name, definition, ship.SectorId, ship.IsCorporate, ship.Password);
                ship.Type = definition.Name;
                // Changing a live hull's class is not a new purchase. Keep its
                // installed scanners (including explicit edits in this request).
                foreach (var key in new[] { "MaxHolds", "MaxFighters", "MaxShields", "MaxFightersPerAttack", "OffensiveOdds", "DefensiveOdds", "TurnsPerWarp", "CanLandOnPlanets", "HasEscapePod", "IsEscapePod", "HasInterdictorGenerator", "TransportRange" })
                { var p = typeof(PlayerShipState).GetProperty(key)!; p.SetValue(ship, p.GetValue(template)); }
                if (!ship.HasInterdictorGenerator) ship.InterdictorActive = false;
            }
            if (current)
            {
                var destination = ship.SectorId;
                ApplyShip(owner, ship);
                MovePlayerToSector(owner, destination);
                SyncCurrentShip(owner);
                owner.PendingSystemNotifications.Enqueue(new PlayerSystemNotification("The administrator updated your live ship record."));
            }
            if (newOwner.Id != owner.Id) { owner.Ships.Remove(ship.Id); newOwner.Ships[ship.Id] = ship; }
        };
        r.UpdatedId = () => $"{newOwner.Id}:{ship.Id}";
        return r;
    }

    private LiveRecordBuilder BuildLivePlanet(string id)
    {
        if (!long.TryParse(id, out var registry)) throw new KeyNotFoundException("Planet not found.");
        var location = _planetSectorIds.Select(sectorId => _sectors[sectorId]).SelectMany(s => Enumerable.Range(0, s.Planets.Count).Select(i => (Sector: s, Index: i)))
            .FirstOrDefault(p => p.Sector.GetPlanetInventoryAt(p.Index).RegistryNumber == registry);
        if (location.Sector is null) throw new KeyNotFoundException("Planet not found.");
        var sector = location.Sector; var planet = sector.GetPlanetInventoryAt(location.Index);
        var currentClass = planet.PlanetCategoryNumber is { } category
            ? _planetCatalog.FirstOrDefault(c => c.CategoryNumber == category)
            : _planetCatalog.FirstOrDefault(c => c.BaseClass == planet.PlanetClass);
        var classKey = currentClass?.CategoryNumber.ToString() ?? "current";
        var newClassKey = classKey;
        var r = new LiveRecordBuilder("planets", id, NormalizePlanetName(sector.Planets[location.Index]));
        var inventoryVersion = (planet.LiveEditInventoryState ?? PlanetLiveEditInventoryState.Capture(planet, Guid.NewGuid())).Observe(planet);
        planet.LiveEditInventoryState = inventoryVersion;
        r.VersionExtra = inventoryVersion.Token.ToString();
        r.VersionIgnoredFields = LivePlanetInventoryFields;
        r.Field("RegistryNumber", "Planet registry", registry);
        var destination = sector.Id; var newName = NormalizePlanetName(sector.Planets[location.Index]);
        r.Field("SectorId", "Sector", sector.Id, "Location", value => destination = Convert.ToInt64(value), min: 1,
            help: "Moving an occupied planet is blocked. The same registry and live inventory are retained.");
        r.Field("Name", "Planet name", newName, "Identity", value => newName = ((string)value!).Trim());
        r.Field("PlanetClass", "Planet class", planet.PlanetClass.ToString());
        r.Field("PlanetClassId", "Planet class / category", classKey, "Class", value => newClassKey = (string)value!,
            options: (currentClass is null ? new[] { new OpenTwLiveOption("current", planet.PlanetClass.ToString()) } : []).Concat(_planetCatalog.Select(c => new OpenTwLiveOption(c.CategoryNumber.ToString(), $"#{c.CategoryNumber} · {c.Name}"))).ToArray(),
            help: "Changing class updates class capacities; existing stock and colonists must fit the new class. Inventory is retained.");
        r.Property(planet, "CreatorName", "Created by", "Identity", true);
        var owner = LivePlanetOwner(planet);
        r.Field("Owner", "Planet owner", owner, "Ownership", value =>
        {
            SetLivePlanetOwner(sector, planet, (string)value!);
        }, options: LivePlanetOwners(owner, planet.OwnerName));
        foreach (var key in new[] { "FuelOre", "Organics", "Equipment", "Fighters", "TreasuryCredits", "FuelOreColonists", "OrganicsColonists", "EquipmentColonists" })
            r.Property(planet, key, SplitLiveLabel(key), key.Contains("Colonists") ? "Colonists" : "Inventory", max: key is "Fighters" or "TreasuryCredits" ? LiveMaximumInteger : int.MaxValue);
        r.Property(planet, "CitadelLevel", "Citadel level", "Citadel", max: 6);
        r.Property(planet, "CitadelUpgradeTargetLevel", "Upgrade target (0 = none)", "Citadel", true, max: 6);
        r.Property(planet, "CitadelUpgradeDaysRemaining", "Upgrade days remaining", "Citadel", true, max: int.MaxValue);
        r.Property(planet, "TransportRange", "Transporter range", "Citadel", true, max: int.MaxValue);
        foreach (var key in new[] { "MilitaryReactionPercent", "QCannonPowerPercent", "AtmosphericQCannonLevelPercent", "SectorQCannonLevelPercent" })
            r.Property(planet, key, SplitLiveLabel(key) + " (%)", "Defense", max: 100);
        r.Property(planet, "PlanetaryShieldingPowerLevel", "Planetary shields", "Defense");
        r.Property(planet, "HasPlanetaryShieldingSystem", "Planetary shielding system", "Defense", true);
        r.Property(planet, "HasInterdictorGenerator", "Interdictor generator installed", "Defense", true);
        r.Property(planet, "InterdictorActive", "Interdicting", "Defense", true);
        r.Property(planet, "PlanetaryShieldingBuildDaysRemaining", "Shield construction days remaining", "Citadel", true, max: int.MaxValue);
        foreach (var key in new[] { "MaximumFuelOre", "MaximumOrganics", "MaximumEquipment", "MaximumFighters", "MaximumFuelOreColonists", "MaximumOrganicsColonists", "MaximumEquipmentColonists", "MaximumPlanetaryShields" })
            r.Property(planet, key, SplitLiveLabel(key), "Capacity overrides", true, max: key is "MaximumFighters" or "MaximumPlanetaryShields" ? LiveMaximumInteger : int.MaxValue);
        foreach (var key in new[] { "FuelOreProductionLevelPercent", "OrganicsProductionLevelPercent", "EquipmentProductionLevelPercent" })
            r.Property(planet, key, SplitLiveLabel(key), "Production", true, max: 100);
        r.Validate = values =>
        {
            if (string.IsNullOrWhiteSpace((string)values["Name"]!)) throw new ArgumentException("A planet needs a name.");
            var targetId = LiveLong(values, "SectorId");
            var selectedClass = (string)values["PlanetClassId"]! != classKey
                ? _planetCatalog.Single(c => c.CategoryNumber.ToString() == (string)values["PlanetClassId"]!) : null;
            if (selectedClass is not null)
                foreach (var key in r.Values.Keys.Where(key => key.StartsWith("Maximum", StringComparison.Ordinal)))
                    if (Convert.ToInt64(values[key]) != Convert.ToInt64(r.Values[key]))
                        throw new ArgumentException("Change planet class first, then apply individual capacity overrides in a separate edit.");
            if (!_sectors.TryGetValue(targetId, out var target)) throw new ArgumentException("Destination sector does not exist.");
            if (targetId != sector.Id)
            {
                if (sector.Id == 1) throw new ArgumentException("Planets at Terra cannot be relocated with the live editor.");
                if (target.Planets.Count >= _gameplayRules.MaximumPlanetsPerSector) throw new ArgumentException("The destination is at its planet capacity.");
                if (_players.Values.Any(p => p.CurrentPlanetRegistryNumber == registry || p.CurrentSectorId == sector.Id && p.CurrentPlanetName == sector.Planets[location.Index]))
                    throw new InvalidOperationException("All players must leave this planet before it can be relocated.");
            }
            if (LiveLong(values, "MilitaryReactionPercent") > 0 && LiveLong(values, "CitadelLevel") < 2) throw new ArgumentException("Military response requires citadel level 2.");
            if ((LiveLong(values, "AtmosphericQCannonLevelPercent") > 0 || LiveLong(values, "SectorQCannonLevelPercent") > 0) && LiveLong(values, "CitadelLevel") < 3)
                throw new ArgumentException("Q-cannons require citadel level 3.");
            foreach (var product in new[] { "FuelOre", "Organics", "Equipment", "Fighters", "FuelOreColonists", "OrganicsColonists", "EquipmentColonists" })
            {
                var max = selectedClass is not null ? Convert.ToInt64(typeof(PlanetClassDefinition).GetProperty("Maximum" + product)!.GetValue(selectedClass)) : LiveLong(values, "Maximum" + product);
                if (max == 0 && selectedClass is null && product != "Fighters") max = product.EndsWith("Colonists") ? planet.MaximumColonistsPerProduct : planet.MaximumProduct;
                if (LiveLong(values, product) > max) throw new ArgumentException($"{SplitLiveLabel(product)} exceeds its capacity.");
            }
            var shieldMax = LiveLong(values, "MaximumPlanetaryShields");
            if (selectedClass is not null) shieldMax = selectedClass.MaximumShields;
            if (shieldMax > 0 && LiveLong(values, "PlanetaryShieldingPowerLevel") > shieldMax) throw new ArgumentException("Planetary shields exceed capacity.");
            if (LiveLong(values, "PlanetaryShieldingPowerLevel") > 0 && (!(bool)values["HasPlanetaryShieldingSystem"]! || LiveLong(values, "CitadelLevel") < 5))
                throw new ArgumentException("Planetary shields require a level 5 citadel and shielding system.");
            if ((bool)values["InterdictorActive"]! && (!(bool)values["HasInterdictorGenerator"]! || LiveLong(values, "CitadelLevel") < 6))
                throw new ArgumentException("Planetary interdicting requires a level 6 citadel and generator.");
        };
        r.AfterEdit = changed =>
        {
            if (newClassKey != classKey) planet.ApplyClassDefinition(_planetCatalog.Single(c => c.CategoryNumber.ToString() == newClassKey));
            if (changed.Contains("Name"))
            {
                sector.RenamePlanet(registry, newName);
                foreach (var player in _players.Values.Where(p => p.CurrentPlanetRegistryNumber == registry))
                    player.CurrentPlanetName = sector.Planets[location.Index];
            }
            if (destination != sector.Id)
            {
                sector.TryRemovePlanet(registry, out var stored, out var sameInventory);
                _sectors[destination].AddPlanet(stored, sameInventory);
            }
            planet.ProductionUpdatedAtUtc = _timeProvider.GetUtcNow(); planet.TreasuryInterestUpdatedAtUtc = _timeProvider.GetUtcNow();
            if (!planet.HasInterdictorGenerator) { planet.InterdictorActive = false; planet.InterdictorActivationPending = false; planet.InterdictorReadyAtUtc = null; }
        };
        return r;
    }

    private static string SplitLiveLabel(string name) => System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z])(?=[A-Z])", " ");
}
