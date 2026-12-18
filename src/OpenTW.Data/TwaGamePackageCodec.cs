using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using OpenTW.Core;

namespace OpenTW.Data;

public sealed record TwaGameConfiguration(
    UniverseGenerationSettings GenerationSettings,
    GameplayRuleSettings GameplayRules,
    RefitPriceSettings RefitPrices);

public static class TwaGamePackageCodec
{
    private const int ConfigurationSize = 4_096;
    private const int SectorRecordSize = 150;
    private const int PortRecordSize = 126;
    private const int MapRecordSize = 12;
    private const int ShipRecordSize = 382;
    private const int LegacyShipRecordSize = 346;
    private const int PlanetRecordSize = 307;
    private const int LegacyPlanetRecordSize = 275;
    private const int AlienRecordSize = 565;
    private const string ShipCatalogKeys = "ABCDEFGHIJKLMNOPR";
    private const long MaximumInflatedBytes = 512L * 1024 * 1024;

    public static bool HasArchiveHeader(ReadOnlySpan<byte> data)
    {
        return data.Length >= 2 &&
            data[0] == 0x78 &&
            ((data[0] << 8) + data[1]) % 31 == 0;
    }

    public static async Task<TwaGameConfiguration> ReadConfigurationAsync(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var entries = await ReadEntriesAsync(stream, cancellationToken);
        var config = RequireEntry(entries, "TWCFIG.DAT");
        if (config.Length != ConfigurationSize)
        {
            throw new InvalidDataException(
                $"TWCFIG.DAT has {config.Length:N0} bytes; expected {ConfigurationSize:N0} for the legacy TWA format.");
        }

        var sectorCount = ReadUInt16(config, 0x00);
        var maximumUsers = ReadUInt16(config, 0x02);
        var maximumShips = ReadUInt16(config, 0x04);
        var maximumPorts = ReadUInt16(config, 0x06);
        var maximumPlanets = ReadUInt16(config, 0x08);
        if (sectorCount < UniverseGenerationSettings.MinimumSectorCount)
        {
            throw new InvalidDataException(
                $"TWCFIG.DAT contains invalid sector count {sectorCount:N0}.");
        }

        // The map's record shape is stable across the legacy TWA versions in
        // the MicroBlaster collection. It is consulted only to retain the
        // compatibility average-warp setting; no universe state is exported.
        var map = RequireExactTable(
            entries,
            "TWMAP.DAT",
            sectorCount,
            MapRecordSize,
            hasRecordZero: false);
        var warpCount = 0;
        for (var index = 0; index < sectorCount; index++)
        {
            warpCount += ReadWarps(map, index).Count;
        }

        var summary = entries.TryGetValue("GAMESTAT.LST", out var summaryBytes)
            ? ParseIni(summaryBytes)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var generation = CreateGenerationSettings(
            config,
            summary,
            sectorCount,
            maximumUsers,
            maximumShips,
            maximumPlanets,
            maximumPorts,
            warpCount);
        var shipClasses = ReadShipClasses(entries);
        var planetClasses = ReadPlanetClasses(entries);
        generation = generation with
        {
            ShipClasses = shipClasses ?? OpenTwGame.DefaultShipClasses,
            PlanetClasses = planetClasses ?? OpenTwGame.DefaultPlanetClasses,
            AlienRaces = ReadAlienRaces(entries, planetClasses)
        };
        var rules = CreateGameplayRules(config, summary);
        var prices = CreateRefitPrices(config);
        generation.Validate();
        rules.Validate();
        prices.Validate();
        return new TwaGameConfiguration(generation, rules, prices);
    }

    public static async Task<OpenTwGame> ReadAsync(
        Stream stream,
        string? key,
        string? name,
        TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var normalizedKey = key?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedKey))
        {
            throw new InvalidDataException("TWA import requires a new OpenTW game key.");
        }

        var normalizedName = string.IsNullOrWhiteSpace(name)
            ? "Imported TWA"
            : name.Trim();
        var entries = await ReadEntriesAsync(stream, cancellationToken);
        var config = RequireEntry(entries, "TWCFIG.DAT");
        if (config.Length != ConfigurationSize)
        {
            throw new InvalidDataException(
                $"TWCFIG.DAT has {config.Length:N0} bytes; expected {ConfigurationSize:N0} for the legacy TWA format.");
        }

        var sectorCount = ReadUInt16(config, 0x00);
        var maximumUsers = ReadUInt16(config, 0x02);
        var maximumShips = ReadUInt16(config, 0x04);
        var maximumPorts = ReadUInt16(config, 0x06);
        var maximumPlanets = ReadUInt16(config, 0x08);
        if (sectorCount < UniverseGenerationSettings.MinimumSectorCount)
        {
            throw new InvalidDataException($"TWCFIG.DAT contains invalid sector count {sectorCount:N0}.");
        }

        var map = RequireExactTable(entries, "TWMAP.DAT", sectorCount, MapRecordSize, hasRecordZero: false);
        var sectorTable = RequireExactTable(entries, "TWSECT.DAT", sectorCount, SectorRecordSize, hasRecordZero: true);
        var portTable = RequireExactTable(entries, "TWPORT.DAT", maximumPorts, PortRecordSize, hasRecordZero: true);
        var summary = entries.TryGetValue("GAMESTAT.LST", out var summaryBytes)
            ? ParseIni(summaryBytes)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var maximumProduct = Math.Max(1, (int)ReadUInt16(config, 0xBD));

        var sectors = new OpenTwSectorSnapshot[sectorCount];
        var warpCount = 0;
        for (var index = 0; index < sectorCount; index++)
        {
            var sectorId = index + 1L;
            var warps = ReadWarps(map, index);
            warpCount += warps.Count;
            var sectorOffset = (index + 1) * SectorRecordSize;
            var region = NormalizeRegion(ReadShortString(sectorTable, sectorOffset + 2, 40));
            var beaconText = StripMarkup(ReadShortString(sectorTable, sectorOffset + 44, 40));
            var portRecordNumber = ReadUInt16(sectorTable, sectorOffset + 98);
            OpenTwPortSnapshot? port = null;
            if (portRecordNumber > 0)
            {
                if (portRecordNumber > maximumPorts)
                {
                    throw new InvalidDataException(
                        $"Sector {sectorId:N0} refers to port record {portRecordNumber:N0}, beyond configured maximum {maximumPorts:N0}.");
                }

                port = ReadPort(
                    portTable,
                    portRecordNumber * PortRecordSize,
                    maximumProduct,
                    sectorId);
            }

            var planets = sectorId == 1
                ? new[]
                {
                    new OpenTwPlanetSnapshot(
                        "(M) Terra",
                        new PlanetInventory
                        {
                            RegistryNumber = 1,
                            CreatorName = "OpenTW",
                            OwnerName = "OpenTW"
                        })
                }
                : [];
            sectors[index] = CreateSectorSnapshot(
                sectorId,
                region,
                warps,
                port,
                planets,
                string.IsNullOrWhiteSpace(beaconText) ? null : beaconText);
        }

        var generationSettings = CreateGenerationSettings(
            config,
            summary,
            sectorCount,
            maximumUsers,
            maximumShips,
            maximumPlanets,
            maximumPorts,
            warpCount);
        var importedShipClasses = ReadShipClasses(entries);
        if (importedShipClasses is { Count: > 0 })
        {
            generationSettings = generationSettings with { ShipClasses = importedShipClasses };
        }
        var importedPlanetClasses = ReadPlanetClasses(entries);
        if (importedPlanetClasses is { Count: > 0 })
        {
            generationSettings = generationSettings with { PlanetClasses = importedPlanetClasses };
        }
        var importedAlienRaces = ReadAlienRaces(entries, importedPlanetClasses);
        generationSettings = generationSettings with { AlienRaces = importedAlienRaces };
        var gameplayRules = CreateGameplayRules(config, summary);
        var refitPrices = CreateRefitPrices(config);
        var terraColonists = gameplayRules.MaximumTerraColonists;
        var snapshot = new OpenTwGameSnapshot(
            OpenTwGame.CurrentSnapshotSchemaVersion,
            now,
            normalizedKey,
            normalizedName,
            terraColonists,
            now,
            0,
            now,
            now,
            sectors,
            [],
            [],
            [],
            [],
            1,
            2,
            ReadImportedUndergroundPassword(config),
            now,
            refitPrices,
            generationSettings,
            gameplayRules,
            now,
            now,
            LastPortBustClearAtUtc: now,
            LastAlienHomeMaintenanceAtUtc: now);
        var game = OpenTwGame.RestoreSnapshot(snapshot, timeProvider);
        var validation = UniverseValidator.Validate(game);
        if (!validation.IsValid)
        {
            throw new InvalidDataException(
                "Imported TWA failed universe validation: " +
                string.Join("; ", validation.Issues.Select(issue => $"{issue.Code}: {issue.Message}")));
        }

        game.EnsureAlienTraders();
        return game;
    }

    private static async Task<Dictionary<string, byte[]>> ReadEntriesAsync(
        Stream stream,
        CancellationToken cancellationToken)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var encoding = Encoding.GetEncoding(1252);
        using var inflater = new ZLibStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var inflated = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var read = await inflater.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (inflated.Length + read > MaximumInflatedBytes)
            {
                throw new InvalidDataException(
                    $"TWA expands beyond the {MaximumInflatedBytes / (1024 * 1024):N0} MB import limit.");
            }

            await inflated.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        var data = inflated.ToArray();
        var entries = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var offset = 0;
        while (offset < data.Length)
        {
            var headerOffset = offset;
            var nameBlockSize = checked((int)ReadUInt32(data, ref offset, "entry name size"));
            if (nameBlockSize is < 2 or > 260 || offset + nameBlockSize + 4 > data.Length)
            {
                throw new InvalidDataException(
                    $"Invalid TWA entry name block at inflated offset 0x{headerOffset:X}.");
            }

            var nameLength = data[offset];
            if (nameLength != nameBlockSize - 1)
            {
                throw new InvalidDataException(
                    $"Invalid TWA Pascal entry name at inflated offset 0x{headerOffset:X}.");
            }

            var name = encoding.GetString(data, offset + 1, nameLength);
            offset += nameBlockSize;
            var payloadSize = checked((int)ReadUInt32(data, ref offset, $"payload size for {name}"));
            if (payloadSize < 0 || offset + (long)payloadSize > data.Length)
            {
                throw new InvalidDataException($"TWA entry '{name}' extends beyond the archive.");
            }

            var key = NormalizeEntryName(name);
            if (!entries.TryAdd(key, data.AsSpan(offset, payloadSize).ToArray()))
            {
                throw new InvalidDataException($"TWA contains duplicate entry '{key}'.");
            }

            offset += payloadSize;
        }

        return entries;
    }

    private static IReadOnlyList<long> ReadWarps(byte[] map, int sectorIndex)
    {
        var warps = new List<long>(UniverseGenerationSettings.MaximumWarpsPerSector);
        var offset = sectorIndex * MapRecordSize;
        for (var warpIndex = 0; warpIndex < UniverseGenerationSettings.MaximumWarpsPerSector; warpIndex++)
        {
            var destination = ReadUInt16(map, offset + warpIndex * 2);
            if (destination > 0)
            {
                warps.Add(destination);
            }
        }

        return warps;
    }

    private static IReadOnlyList<ShipClassDefinition>? ReadShipClasses(
        IReadOnlyDictionary<string, byte[]> entries)
    {
        if (!entries.TryGetValue("GOLD\\SHIPD.DAT", out var table) &&
            !entries.TryGetValue("SHIPD.DAT", out table))
        {
            return null;
        }

        var recordSize = table.Length % ShipRecordSize == 0
            ? ShipRecordSize
            : table.Length % LegacyShipRecordSize == 0
                ? LegacyShipRecordSize
                : 0;
        if (recordSize == 0)
        {
            throw new InvalidDataException(
                $"SHIPD.DAT has {table.Length:N0} bytes; expected 382-byte TWA ship records.");
        }

        var records = Enumerable.Range(0, table.Length / recordSize)
            .Where(category => HasBit(table[category * recordSize + 0x03], 0))
            .Select(category => ReadShipRecord(table, recordSize, category))
            .ToArray();
        if (records.Length == 0)
        {
            return null;
        }

        var alienRaceNames = ReadAlienShipRaceNames(entries);

        var specificationPositions = records
            // Active records in deployment mode 0 appear in the ship-specification catalog.
            .Where(record => record.DeploymentMode == 0)
            .Select((record, position) => (record.CategoryNumber, position))
            .ToDictionary(entry => entry.CategoryNumber, entry => entry.position);
        var salePositions = records
            // Active mode-0 records are sold unless the Pirate or
            // Used-as-Escape-Pod bits are set. The separate editor
            // Functional and Available markers are not part of this test.
            .Where(record =>
                record.DeploymentMode == 0 &&
                !record.IsPirate &&
                !record.IsEscapePod)
            .Select((record, position) => (record.CategoryNumber, position))
            .ToDictionary(entry => entry.CategoryNumber, entry => entry.position);

        var definitions = records.Select(record =>
        {
            var hasSpecification = specificationPositions.TryGetValue(record.CategoryNumber, out var specificationPosition);
            var defaultDefinition = OpenTwGame.DefaultShipClasses
                .FirstOrDefault(ship => ship.CategoryNumber == record.CategoryNumber);
            return new ShipClassDefinition(
                record.CategoryNumber.ToString(CultureInfo.InvariantCulture),
                record.Name,
                record.Price,
                record.StartHolds,
                record.MaxHolds,
                record.MaxFighters,
                record.MaxShields,
                record.HasTransWarp,
                record.HasPlanetScanner,
                record.LongRangeScanner,
                CanLandOnPlanets: record.CanLandOnPlanets,
                HasPhotonMissiles: record.PhotonMaximum > 0,
                CategoryNumber: record.CategoryNumber,
                CatalogKey: hasSpecification ? ShipCatalogKeys[specificationPosition % ShipCatalogKeys.Length].ToString() : string.Empty,
                CatalogPage: hasSpecification ? specificationPosition / ShipCatalogKeys.Length + 1 : 0,
                IsForSale: salePositions.ContainsKey(record.CategoryNumber),
                TransportRange: record.TransportRange,
                MaxFightersPerAttack: record.MaxFightersPerAttack,
                OffensiveOdds: record.OffensiveOdds,
                DefensiveOdds: record.DefensiveOdds,
                HasInterdictorGenerator: record.HasInterdictorGenerator,
                HasEscapePod: record.HasEscapePod,
                IsEscapePod: record.IsEscapePod,
                RequiresFederalCommission: record.RequiresFederalCommission,
                RequiredExperience: record.RequiredExperience,
                TurnsPerWarp: record.TurnsPerWarp,
                AlienRace: record.DeploymentMode == 1
                    ? alienRaceNames.GetValueOrDefault(record.DeploymentRaceIndex) ??
                        defaultDefinition?.AlienRace ??
                        string.Empty
                    : string.Empty,
                BasicHoldCost: record.BasicHoldCost,
                MainDriveCost: record.MainDriveCost,
                ComputerCost: record.ComputerCost,
                ShipHullCost: record.ShipHullCost,
                MineMaximum: record.MineMaximum,
                BeaconMaximum: record.BeaconMaximum,
                GenesisMaximum: record.GenesisMaximum,
                PhotonMaximum: record.PhotonMaximum,
                EtherProbeMaximum: record.EtherProbeMaximum,
                CloakMaximum: record.CloakMaximum,
                AtomicDetonatorMaximum: record.AtomicDetonatorMaximum,
                CorbomiteMaximum: record.CorbomiteMaximum,
                MineDisruptorMaximum: record.MineDisruptorMaximum,
                RequiresCorporation: record.RequiresCorporation,
                RequiresCeo: record.RequiresCeo,
                IsGuardian: record.IsGuardian,
                IsExchangeable: record.IsExchangeable,
                IsFunctional: record.Functional,
                IsUnique: record.IsUnique,
                IsAvailable: record.Available,
                AlienRoleMask: record.AlienRoleMask,
                DeploymentMode: record.DeploymentMode,
                HasFusionDrive: record.HasFusionDrive,
                HasCombatScanner: record.HasCombatScanner,
                NameMarkup: record.NameMarkup,
                ShipMaker: record.ShipMaker,
                EscapePodCategoryNumber: record.EscapePodCategoryNumber);
        }).ToArray();
        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return definitions.Select(definition =>
        {
            if (seenNames.Add(definition.Name))
            {
                return definition;
            }

            var baseName = $"{definition.Name} (Class {definition.CategoryNumber})";
            var uniqueName = baseName;
            var suffix = 2;
            while (!seenNames.Add(uniqueName))
            {
                uniqueName = $"{baseName} {suffix++}";
            }

            return definition with { Name = uniqueName };
        }).ToArray();
    }

    private static ImportedShipRecord ReadShipRecord(byte[] table, int recordSize, int category)
    {
        var offset = category * recordSize;
        var nameMarkup = ReadShortString(table, offset + 0x0A, 126);
        var scannerFlags = table[offset + 0x143];
        var capabilityFlags = table[offset + 0x145];
        var availabilityFlags = table[offset + 0x146];
        var holdCost = ReadUInt32(table, offset + 0x11A);
        var driveCost = ReadUInt32(table, offset + 0x11E);
        var computerCost = ReadUInt32(table, offset + 0x122);
        var hullCost = ReadUInt32(table, offset + 0x126);

        return new ImportedShipRecord(
            category,
            StripMarkup(nameMarkup),
            nameMarkup,
            StripMarkup(ReadShortString(table, offset + 0x89, 126)),
            Active: HasBit(table[offset + 0x03], 0),
            Available: HasBit(table[offset + 0x159], 0),
            Functional: !HasBit(availabilityFlags, 4),
            Price: checked((long)holdCost + driveCost + computerCost + hullCost),
            StartHolds: table[offset + 0x12B],
            MaxHolds: table[offset + 0x12A],
            MaxFighters: ReadUInt32(table, offset + 0x12D),
            MaxShields: ReadUInt32(table, offset + 0x131),
            HasTransWarp: HasBit(scannerFlags, 2),
            HasPlanetScanner: HasBit(scannerFlags, 3),
            LongRangeScanner: HasBit(scannerFlags, 1) ? "Holo" : HasBit(scannerFlags, 0) ? "Density" : "None",
            CanLandOnPlanets: !HasBit(capabilityFlags, 0),
            TransportRange: table[offset + 0x14C],
            MaxFightersPerAttack: ReadUInt32(table, offset + 0x148),
            OffensiveOdds: table[offset + 0x135] / 10d,
            DefensiveOdds: table[offset + 0x136] / 10d,
            HasInterdictorGenerator: HasBit(scannerFlags, 4),
            HasEscapePod: !HasBit(capabilityFlags, 1),
            IsEscapePod: HasBit(availabilityFlags, 2),
            HasFusionDrive: HasBit(availabilityFlags, 3),
            HasCombatScanner: HasBit(scannerFlags, 5),
            RequiresFederalCommission: HasBit(capabilityFlags, 4),
            RequiredExperience: ReadUInt32(table, offset + 0x14D),
            EscapePodCategoryNumber: table[offset + 0x151],
            TurnsPerWarp: table[offset + 0x12C],
            BasicHoldCost: holdCost,
            MainDriveCost: driveCost,
            ComputerCost: computerCost,
            ShipHullCost: hullCost,
            MineMaximum: table[offset + 0x137],
            BeaconMaximum: ReadUInt16(table, offset + 0x138),
            GenesisMaximum: table[offset + 0x13A],
            PhotonMaximum: table[offset + 0x147],
            EtherProbeMaximum: ReadUInt16(table, offset + 0x13F),
            CloakMaximum: table[offset + 0x13B],
            AtomicDetonatorMaximum: table[offset + 0x13C],
            CorbomiteMaximum: ReadUInt16(table, offset + 0x13D),
            MineDisruptorMaximum: ReadUInt16(table, offset + 0x141),
            RequiresCorporation: HasBit(availabilityFlags, 0),
            RequiresCeo: HasBit(availabilityFlags, 1),
            IsGuardian: HasBit(capabilityFlags, 2),
            IsExchangeable: !HasBit(capabilityFlags, 3),
            IsPirate: HasBit(capabilityFlags, 5),
            IsUnique: HasBit(availabilityFlags, 5),
            AlienRoleMask: ReadUInt16(table, offset + 0x154),
            DeploymentMode: table[offset + 0x156],
            DeploymentRaceIndex: ReadUInt16(table, offset + 0x157));
    }

    private static IReadOnlyDictionary<int, string> ReadAlienShipRaceNames(
        IReadOnlyDictionary<string, byte[]> entries)
    {
        if (!entries.TryGetValue("GOLD\\XNOND.DAT", out var definitions))
        {
            return new Dictionary<int, string>();
        }

        if (definitions.Length % AlienRecordSize != 0)
        {
            throw new InvalidDataException(
                $"XNOND.DAT has {definitions.Length:N0} bytes; expected 565-byte TWA alien records.");
        }

        var names = new Dictionary<int, string>();
        for (var index = 0; index < definitions.Length / AlienRecordSize; index++)
        {
            var offset = index * AlienRecordSize;
            var pluralName = TryReadAlienString(
                definitions,
                offset + 0x3A,
                offset + 0x3B,
                25);
            var singularName = TryReadAlienString(
                definitions,
                offset + 0x20,
                offset + 0x21,
                25);
            var name = string.IsNullOrWhiteSpace(pluralName) ? singularName : pluralName;
            if (!string.IsNullOrWhiteSpace(name))
            {
                names[index] = name;
            }
        }

        return names;
    }

    private static bool HasBit(byte value, int bit) => ((value >> bit) & 1) != 0;

    private sealed record ImportedShipRecord(
        int CategoryNumber,
        string Name,
        string NameMarkup,
        string ShipMaker,
        bool Active,
        bool Available,
        bool Functional,
        long Price,
        int StartHolds,
        int MaxHolds,
        long MaxFighters,
        long MaxShields,
        bool HasTransWarp,
        bool HasPlanetScanner,
        string LongRangeScanner,
        bool CanLandOnPlanets,
        int TransportRange,
        long MaxFightersPerAttack,
        double OffensiveOdds,
        double DefensiveOdds,
        bool HasInterdictorGenerator,
        bool HasEscapePod,
        bool IsEscapePod,
        bool HasFusionDrive,
        bool HasCombatScanner,
        bool RequiresFederalCommission,
        long RequiredExperience,
        int EscapePodCategoryNumber,
        int TurnsPerWarp,
        long BasicHoldCost,
        long MainDriveCost,
        long ComputerCost,
        long ShipHullCost,
        int MineMaximum,
        int BeaconMaximum,
        int GenesisMaximum,
        int PhotonMaximum,
        int EtherProbeMaximum,
        int CloakMaximum,
        int AtomicDetonatorMaximum,
        int CorbomiteMaximum,
        int MineDisruptorMaximum,
        bool RequiresCorporation,
        bool RequiresCeo,
        bool IsGuardian,
        bool IsExchangeable,
        bool IsPirate,
        bool IsUnique,
        int AlienRoleMask,
        int DeploymentMode,
        int DeploymentRaceIndex);

    private static IReadOnlyList<PlanetClassDefinition>? ReadPlanetClasses(
        IReadOnlyDictionary<string, byte[]> entries)
    {
        if (!entries.TryGetValue("GOLD\\PLAND.DAT", out var table) &&
            !entries.TryGetValue("PLAND.DAT", out table))
        {
            return null;
        }

        var recordSize = table.Length % PlanetRecordSize == 0
            ? PlanetRecordSize
            : table.Length % LegacyPlanetRecordSize == 0
                ? LegacyPlanetRecordSize
                : 0;
        if (recordSize == 0)
        {
            throw new InvalidDataException(
                $"PLAND.DAT has {table.Length:N0} bytes; expected 307-byte TWA planet records.");
        }

        var definitions = new List<PlanetClassDefinition>();
        for (var category = 0; category < table.Length / recordSize; category++)
        {
            var offset = category * recordSize;
            var deleted = (table[offset + 0x02] & 0x01) != 0;
            var active = (table[offset + 0x03] & 0x01) != 0;
            if (deleted || !active)
            {
                continue;
            }

            var rawName = ReadShortString(table, offset + 0x04, 126);
            var name = StripMarkup(rawName);
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var classLetter = table[offset + 0x83] == 0
                ? "M"
                : ((char)table[offset + 0x83]).ToString();
            var subclass = ReadShortString(table, offset + 0x84, 25);
            var classCode = string.IsNullOrWhiteSpace(subclass)
                ? classLetter
                : classLetter + "-" + subclass.Trim();
            var citadelColonists = ReadPlanetCitadelValues(table, offset, 8, scale: 1_000);
            var citadelFuelOre = ReadPlanetCitadelValues(table, offset, 0);
            var citadelOrganics = ReadPlanetCitadelValues(table, offset, 2);
            var citadelEquipment = ReadPlanetCitadelValues(table, offset, 4);
            var citadelDays = ReadPlanetCitadelValues(table, offset, 6);

            var catalogPosition = definitions.Count;
            definitions.Add(new PlanetClassDefinition(
                PlanetClassDefinition.CatalogKeys[
                    catalogPosition % PlanetClassDefinition.CatalogKeys.Length].ToString(),
                category,
                ParsePlanetBaseClass(classCode),
                classCode,
                name,
                string.Empty,
                ReadPlanetInt32(table, offset + 0x0B1),
                ReadPlanetInt32(table, offset + 0x0B5),
                ReadPlanetInt32(table, offset + 0x0B9),
                ReadPlanetInt32(table, offset + 0x0A5),
                ReadPlanetInt32(table, offset + 0x0A9),
                ReadPlanetInt32(table, offset + 0x0AD),
                ReadNullableUInt16(table, offset + 0x0C9),
                ReadNullableUInt16(table, offset + 0x0CB),
                ReadNullableUInt16(table, offset + 0x0CD),
                ReadUInt16(table, offset + 0x0CF),
                citadelDays,
                ReadUInt32(table, offset + 0x09D),
                ReadUInt32(table, offset + 0x0A1),
                General: (table[offset + 0x110] & 0x01) != 0,
                Maker: string.Empty,
                CitadelUpgradeColonists: citadelColonists,
                CitadelUpgradeFuelOre: citadelFuelOre,
                CitadelUpgradeOrganics: citadelOrganics,
                CitadelUpgradeEquipment: citadelEquipment,
                NameMarkup: rawName,
                StartingFuelOre: ReadPlanetInt32(table, offset + 0x0BD),
                StartingOrganics: ReadPlanetInt32(table, offset + 0x0C1),
                StartingEquipment: ReadPlanetInt32(table, offset + 0x0C5),
                HazardLevel: table[offset + 0x10E],
                HabitabilityRating: table[offset + 0x10F],
                AnsiAssetName: ReadShortString(table, offset + 0x8B, 8),
                TextAssetName: ReadShortString(table, offset + 0x94, 8),
                RestrictedStartingProducts: (table[offset + 0x112] & 0x01) != 0,
                AtomicDetonatorResistant: (table[offset + 0x8A] & 0x01) != 0,
                CatalogPage: catalogPosition / PlanetClassDefinition.CatalogKeys.Length + 1)
            {
                // TWGS stores signed tenths of a percent with a bias of 100.
                // Its legacy-record upgrade initializes this slot to 2%.
                TreasuryDailyInterestPercent = recordSize == PlanetRecordSize
                    ? (table[offset + 0x111] - 100) / 10m
                    : PlanetClassDefinition.DefaultTreasuryDailyInterestPercent
            });
        }

        return definitions.Count == 0 ? null : definitions;
    }

    private static IReadOnlyList<AlienRaceDefinition> ReadAlienRaces(
        IReadOnlyDictionary<string, byte[]> entries,
        IReadOnlyList<PlanetClassDefinition>? planetClasses)
    {
        var hasDefinitions = entries.TryGetValue("GOLD\\XNOND.DAT", out var definitions);
        var hasSummaries = entries.TryGetValue("GOLD\\XNONS.LST", out var summaries);
        if (!hasDefinitions && !hasSummaries)
        {
            return [];
        }

        if (!hasDefinitions || !hasSummaries)
        {
            throw new InvalidDataException(
                "Gold alien import requires both GOLD\\XNOND.DAT and GOLD\\XNONS.LST.");
        }

        if (definitions!.Length % AlienRecordSize != 0)
        {
            throw new InvalidDataException(
                $"XNOND.DAT has {definitions.Length:N0} bytes; expected 565-byte TWA alien records.");
        }

        var summaryRecords = ReadAlienSummaryRecords(summaries!);
        if (summaryRecords.Count == 0)
        {
            return [];
        }

        var definitionCount = definitions.Length / AlienRecordSize;
        var definitionIndexes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < definitionCount; index++)
        {
            var offset = index * AlienRecordSize;
            var raceId = TryReadAlienString(definitions, offset + 0x06, offset + 0x07, 25);
            if (!string.IsNullOrWhiteSpace(raceId))
            {
                definitionIndexes.TryAdd(raceId, index);
            }
        }

        var races = new List<AlienRaceDefinition>(summaryRecords.Count);
        foreach (var summary in summaryRecords)
        {
            var expectedRaceId = RequiredAlienSummary(summary, "RaceID");
            if (!definitionIndexes.TryGetValue(expectedRaceId, out var index))
            {
                throw new InvalidDataException(
                    $"XNONS.LST race '{expectedRaceId}' has no matching XNOND.DAT record.");
            }

            var offset = index * AlienRecordSize;
            var raceId = ReadAlienString(definitions, offset + 0x06, offset + 0x07, 25);
            var singularName = ReadAlienString(definitions, offset + 0x20, offset + 0x21, 25);
            var pluralName = ReadAlienString(definitions, offset + 0x3A, offset + 0x3B, 25);

            var maintainsHomeSector = ReadAlienBit(definitions, offset + 0x09D, 2);
            var behavior = new AlienBehaviorProfile(
                StartingPopulation: ReadAlienSummaryInt(summary, "StartNumber"),
                MaximumPopulation: ReadAlienSummaryInt(summary, "MaxNumber"),
                StartingPopulationDay: ReadAlienSummaryInt(summary, "StartDay"),
                MaximumPopulationDay: ReadAlienSummaryInt(summary, "MaxDay"),
                MovementChanceDenominator: definitions[offset + 0x097],
                AnomalyChanceDenominator: ReadUInt16(definitions, offset + 0x228),
                ExplorationProbabilityPercent: definitions[offset + 0x22A],
                RetreatFighterThreshold: ReadUInt16(definitions, offset + 0x22B),
                RobProfitPercent: definitions[offset + 0x232],
                FleetSize: definitions[offset + 0x0A0],
                AssaultSize: definitions[offset + 0x1D5],
                Protective: ReadAlienBit(definitions, offset + 0x09C, 3),
                Organized: ReadAlienBit(definitions, offset + 0x09C, 1),
                FormsFleets: ReadAlienBit(definitions, offset + 0x09C, 4),
                Anomalous: ReadAlienBit(definitions, offset + 0x09C, 6),
                Aggressive: ReadAlienBit(definitions, offset + 0x09D, 1),
                Shy: false,
                FederationShy: ReadAlienBit(definitions, offset + 0x09C, 5),
                Trades: ReadAlienBit(definitions, offset + 0x09D, 5),
                Robs: ReadAlienBit(definitions, offset + 0x09D, 4),
                HasHomeSector: maintainsHomeSector,
                StaysHome: false,
                HasHomeworld: ReadAlienBit(definitions, offset + 0x1D2, 0),
                Unforgiving: ReadAlienBit(definitions, offset + 0x09C, 7),
                Regenerates: ReadAlienBit(definitions, offset + 0x09D, 0),
                RecapturesHomeworld: ReadAlienBit(definitions, offset + 0x1D2, 1),
                FortifiesHomeworld: ReadAlienBit(definitions, offset + 0x1D2, 2),
                FortifiesHomeSpace: ReadAlienBit(definitions, offset + 0x1D2, 3),
                MinimumPortPairCapacityPercent: definitions[offset + 0x22E],
                PortDepletionPercent: definitions[offset + 0x22D],
                HoldUpgradeUnits: definitions[offset + 0x22F],
                FighterUpgradeUnits: ReadUInt16(definitions, offset + 0x230),
                Xenophobic: ReadAlienBit(definitions, offset + 0x09C, 2),
                RestrictWeakToHomeSpace: ReadAlienBit(definitions, offset + 0x09D, 3),
                TradesPortPairs: ReadAlienBit(definitions, offset + 0x09D, 6),
                IgnoresOtherAlienRaces: ReadAlienBit(definitions, offset + 0x09D, 7),
                LimitsAggressionByAlignment: ReadAlienBit(definitions, offset + 0x1D6, 0),
                IgnoresRacesByAlignment: ReadAlienBit(definitions, offset + 0x1D6, 1),
                AwardsKillBounty: ReadAlienBit(definitions, offset + 0x1D6, 2));

            var homeworldName = ReadAlienString(definitions, offset + 0x1EC, offset + 0x1ED, 60);
            AlienHomeworldDefinition? homeworld = null;
            if (!string.IsNullOrWhiteSpace(homeworldName))
            {
                var categoryNumber = definitions[offset + 0x1D3];
                var planetClass = planetClasses?
                    .FirstOrDefault(candidate => candidate.CategoryNumber == categoryNumber)?
                    .BaseClass ?? ParseAlienHomeworldClass(categoryNumber);
                homeworld = AlienHomeworldDefinition.FromDefenseLevel(
                    homeworldName,
                    planetClass,
                    definitions[offset + 0x234],
                    Math.Max(1, (int)definitions[offset + 0x233]),
                    categoryNumber);
            }

            var goodRankFile = ReadAlienString(definitions, offset + 0x81, offset + 0x82, 8);
            var evilRankFile = ReadAlienString(definitions, offset + 0x8A, offset + 0x8B, 8);
            AlienRankCatalog.TryResolveBuiltInFile(goodRankFile, evil: false, out var goodRankTitles);
            AlienRankCatalog.TryResolveBuiltInFile(evilRankFile, evil: true, out var evilRankTitles);

            var race = new AlienRaceDefinition(
                raceId,
                singularName,
                pluralName,
                behavior,
                ReadAlienFormula(definitions, offset, "fighter", 0x0A1, 0x0A2, 0x0A4, 0x0A6),
                ReadAlienFormula(definitions, offset, "shield", 0x0C1, 0x0C2, 0x0C4, 0x0C6),
                ReadAlienFormula(definitions, offset, "hold", 0x0E1, 0x0E2, 0x0E4, 0x0E6),
                ReadAlienFormula(definitions, offset, "experience", 0x101, 0x102, 0x104, 0x106),
                ReadAlienFormula(definitions, offset, "corbomite", 0x121, 0x122, 0x124, 0x126, signedMultiplier: true),
                ReadAlienFormula(definitions, offset, "alignment", 0x141, 0x142, 0x144, 0x146, signedMultiplier: true, signedAdds: true),
                ReadAlienFormula(definitions, offset, "credit", 0x161, 0x162, 0x164, 0x166),
                new AlienShipSelectionDefinition(
                    ReadAlienBit(definitions, offset + 0x199, 0),
                    ReadAlienBit(definitions, offset + 0x199, 1),
                    ReadAlienBit(definitions, offset + 0x199, 2),
                    ReadAlienString(definitions, offset + 0x54, offset + 0x55, 8),
                    ReadAlienString(definitions, offset + 0x5D, offset + 0x5E, 8),
                    EligibilityDays: new AlienShipEligibilityDays(
                        ReadUInt16(definitions, offset + 0x181),
                        ReadUInt16(definitions, offset + 0x183),
                        ReadUInt16(definitions, offset + 0x185),
                        ReadUInt16(definitions, offset + 0x187),
                        ReadUInt16(definitions, offset + 0x189),
                        ReadUInt16(definitions, offset + 0x18B),
                        ReadUInt16(definitions, offset + 0x18D),
                        ReadUInt16(definitions, offset + 0x18F),
                        ReadUInt16(definitions, offset + 0x191),
                        ReadUInt16(definitions, offset + 0x193),
                        ReadUInt16(definitions, offset + 0x195),
                        ReadUInt16(definitions, offset + 0x197)),
                    SpecificShipCategoryNumbers: ReadAlienSpecificShipCategoryNumbers(
                        definitions,
                        offset)),
                homeworld,
                ReadAlienBit(definitions, offset + 0x09C, 0),
                MaximumRankDay: ReadUInt16(definitions, offset + 0x09E),
                GoodRankFile: goodRankFile,
                EvilRankFile: evilRankFile,
                GoodRankTitles: goodRankTitles.Count == 0 ? null : goodRankTitles,
                EvilRankTitles: evilRankTitles.Count == 0 ? null : evilRankTitles);
            race.Validate();
            races.Add(race);
        }

        var seenSingularNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return races.Select(race =>
        {
            if (seenSingularNames.Add(race.SingularName))
            {
                return race;
            }

            var baseName = $"{race.SingularName} ({race.RaceId})";
            var uniqueName = baseName;
            var suffix = 2;
            while (!seenSingularNames.Add(uniqueName))
            {
                uniqueName = $"{baseName} {suffix++}";
            }

            return race with { SingularName = uniqueName };
        }).ToArray();
    }

    private static IReadOnlyList<int> ReadAlienSpecificShipCategoryNumbers(
        byte[] definitions,
        int recordOffset)
    {
        var categories = new List<int>(28);
        for (var index = 0; index < 28; index++)
        {
            var category = ReadUInt16(definitions, recordOffset + 0x19A + index * 2);
            if (category == ushort.MaxValue)
            {
                continue;
            }

            categories.Add(category);
        }

        categories.Sort();
        return categories.Distinct().ToArray();
    }

    private static IReadOnlyList<Dictionary<string, string>> ReadAlienSummaryRecords(byte[] data)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = Encoding.GetEncoding(437).GetString(data).TrimEnd('\0');
        var records = new List<Dictionary<string, string>>();
        Dictionary<string, string>? current = null;
        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = rawLine.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = rawLine[..separator].Trim();
            if (key.Equals("RacePlural", StringComparison.OrdinalIgnoreCase))
            {
                if (current is not null)
                {
                    records.Add(current);
                }

                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            current ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            current[key] = rawLine[(separator + 1)..].Trim();
        }

        if (current is not null)
        {
            records.Add(current);
        }

        return records;
    }

    private static AlienFormulaDefinition ReadAlienFormula(
        byte[] data,
        int recordOffset,
        string name,
        int modeOffset,
        int multiplierOffset,
        int firstAddOffset,
        int secondAddOffset,
        bool signedMultiplier = false,
        bool signedAdds = false)
    {
        var mode = (AlienFormulaMode)data[recordOffset + modeOffset];
        var multiplier = signedMultiplier
            ? (int)ReadInt16(data, recordOffset + multiplierOffset)
            : ReadUInt16(data, recordOffset + multiplierOffset);
        var firstAdd = signedAdds
            ? (int)ReadInt16(data, recordOffset + firstAddOffset)
            : ReadUInt16(data, recordOffset + firstAddOffset);
        var secondAdd = signedAdds
            ? (int)ReadInt16(data, recordOffset + secondAddOffset)
            : ReadUInt16(data, recordOffset + secondAddOffset);
        var formula = new AlienFormulaDefinition(mode, multiplier, firstAdd, secondAdd);
        formula.Validate(name);
        return formula;
    }

    private static string ReadAlienString(
        byte[] data,
        int lengthOffset,
        int valueOffset,
        int maximumLength)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var length = Math.Min(data[lengthOffset], maximumLength);
        if (valueOffset + length > data.Length)
        {
            throw new InvalidDataException($"Invalid XNOND Pascal string at offset 0x{lengthOffset:X}.");
        }

        return Encoding.GetEncoding(437).GetString(data, valueOffset, length);
    }

    private static string TryReadAlienString(
        byte[] data,
        int lengthOffset,
        int valueOffset,
        int maximumLength)
    {
        try
        {
            return ReadAlienString(data, lengthOffset, valueOffset, maximumLength);
        }
        catch (InvalidDataException)
        {
            return string.Empty;
        }
    }

    private static string RequiredAlienSummary(
        IReadOnlyDictionary<string, string> summary,
        string key)
    {
        return summary.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new InvalidDataException($"XNONS.LST is missing required field '{key}'.");
    }

    private static int ReadAlienSummaryInt(
        IReadOnlyDictionary<string, string> summary,
        string key)
    {
        var raw = RequiredAlienSummary(summary, key);
        return int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : throw new InvalidDataException($"XNONS.LST field '{key}' is not an integer.");
    }

    private static bool ReadAlienSummaryBool(
        IReadOnlyDictionary<string, string> summary,
        string key)
    {
        return RequiredAlienSummary(summary, key).Equals("T", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ReadAlienBit(byte[] data, int offset, int bit) =>
        (data[offset] & (1 << bit)) != 0;

    private static PlanetClass ParseAlienHomeworldClass(int categoryNumber)
    {
        return Enum.IsDefined(typeof(PlanetClass), categoryNumber)
            ? (PlanetClass)categoryNumber
            : PlanetClass.Earth;
    }

    private static IReadOnlyList<int> ReadPlanetCitadelValues(
        byte[] table,
        int recordOffset,
        int fieldOffset,
        int scale = 1)
    {
        var values = new int[6];
        for (var level = 0; level < values.Length; level++)
        {
            values[level] = checked(
                ReadUInt16(table, recordOffset + 0x0D2 + level * 10 + fieldOffset) * scale);
        }

        return values;
    }

    private static int ReadPlanetInt32(byte[] table, int offset)
    {
        return checked((int)ReadUInt32(table, offset));
    }

    private static int? ReadNullableUInt16(byte[] table, int offset)
    {
        var value = ReadUInt16(table, offset);
        return value == 0 ? null : value;
    }

    private static PlanetClass ParsePlanetBaseClass(string classCode)
    {
        return classCode.Length == 0 ? PlanetClass.Earth : char.ToUpperInvariant(classCode[0]) switch
        {
            'K' => PlanetClass.Desert,
            'O' => PlanetClass.Oceanic,
            'L' => PlanetClass.Mountain,
            'C' => PlanetClass.Glacial,
            'H' => PlanetClass.Volcanic,
            'U' => PlanetClass.VaporousGasGiant,
            _ => PlanetClass.Earth
        };
    }

    private static OpenTwPortSnapshot ReadPort(
        byte[] table,
        int offset,
        int maximumProduct,
        long sectorId)
    {
        var portName = StripMarkup(ReadShortString(table, offset + 2, 60));
        var portClass = table[offset + 0x43];
        if (portClass > 9)
        {
            throw new InvalidDataException(
                $"Port in sector {sectorId:N0} has unsupported class {portClass}.");
        }

        var productPattern = portClass is 0 or 9
            ? "Special"
            : OpenTwFormulas.PortCreationProfiles.TryGetValue(portClass, out var profile)
                ? profile.ProductPattern
                : "SSS";
        var fuelOre = Math.Min(maximumProduct, ReadUInt16(table, offset + 0x44));
        var organics = Math.Min(maximumProduct, ReadUInt16(table, offset + 0x46));
        var equipment = Math.Min(maximumProduct, ReadUInt16(table, offset + 0x48));
        var fuelOreMaximum = ReadPortProductMaximum(
            table,
            offset + 0x4A,
            fuelOre,
            maximumProduct);
        var organicsMaximum = ReadPortProductMaximum(
            table,
            offset + 0x4C,
            organics,
            maximumProduct);
        var equipmentMaximum = ReadPortProductMaximum(
            table,
            offset + 0x4E,
            equipment,
            maximumProduct);
        var fuelOreMaximumChangePercent = unchecked((sbyte)table[offset + 0x50]);
        var organicsMaximumChangePercent = unchecked((sbyte)table[offset + 0x51]);
        var equipmentMaximumChangePercent = unchecked((sbyte)table[offset + 0x52]);
        var storedDefensiveValue = ReadUInt16(table, offset + 0x5C);
        var defensiveValue = portClass is 0 or 9
            ? (int)storedDefensiveValue
            : Math.Max(1, (int)storedDefensiveValue);
        var treasuryCredits = OpenTwFormulas.GetInitialPortTreasuryCredits(portClass);
        return new OpenTwPortSnapshot(
            string.IsNullOrWhiteSpace(portName)
                ? OpenTwNameCatalog.GetPortName(
                    universeSeed: 0,
                    ordinal: (int)((sectorId - 1) % OpenTwNameCatalog.PortNames.Count))
                : portName,
            portClass,
            productPattern,
            fuelOre,
            organics,
            equipment,
            maximumProduct,
            treasuryCredits,
            defensiveValue,
            false,
            fuelOreMaximum,
            organicsMaximum,
            equipmentMaximum,
            0,
            0,
            0,
            FuelOreMaximumChangePercent: fuelOreMaximumChangePercent,
            OrganicsMaximumChangePercent: organicsMaximumChangePercent,
            EquipmentMaximumChangePercent: equipmentMaximumChangePercent);
    }

    private static int ReadPortProductMaximum(
        byte[] table,
        int productivityOffset,
        int currentInventory,
        int gameMaximum)
    {
        var productivity = ReadUInt16(table, productivityOffset);
        var storedCapacity = productivity * OpenTwFormulas.PortCapacityDays;
        return Math.Min(gameMaximum, Math.Max(currentInventory, storedCapacity));
    }

    private static OpenTwSectorSnapshot CreateSectorSnapshot(
        long sectorId,
        string region,
        IReadOnlyList<long> warps,
        OpenTwPortSnapshot? port,
        IReadOnlyList<OpenTwPlanetSnapshot> planets,
        string? beacon)
    {
        return new OpenTwSectorSnapshot(
            sectorId,
            region,
            warps,
            port,
            planets,
            0,
            string.Empty,
            null,
            null,
            string.Empty,
            "Defensive",
            beacon,
            0,
            0,
            0,
            string.Empty,
            string.Empty,
            0,
            0,
            false);
    }

    private static UniverseGenerationSettings CreateGenerationSettings(
        byte[] config,
        IReadOnlyDictionary<string, string> summary,
        int sectorCount,
        int maximumUsers,
        int maximumShips,
        int maximumPlanets,
        int maximumPorts,
        int warpCount)
    {
        var randomFactor = ReadSummaryInt64(summary, "Bigbang Settings", "Random Factor", 1);
        var averageWarpsTimes100 = Math.Clamp(
            (int)Math.Round(warpCount * 100d / sectorCount),
            200,
            600);
        var bubbleCount = ReadUInt16(config, 0xA6);
        var minimumBubbleLinks = Math.Max(1, (int)config[0xA8]);
        var maximumBubbleLinks = Math.Max(minimumBubbleLinks, (int)config[0x107]);
        var minimumBubbleSize = Math.Max(1, (int)ReadUInt16(config, 0xAB));
        var maximumBubbleSize = Math.Max(minimumBubbleSize, (int)ReadUInt16(config, 0xA9));
        var minimumTunnelDepth = config[0x108];
        var maximumTunnelDepth = Math.Max(minimumTunnelDepth, config[0x109]);
        return new UniverseGenerationSettings(
            sectorCount,
            unchecked((int)randomFactor),
            averageWarpsTimes100,
            Math.Clamp((int)Math.Round(maximumPorts * 100d / sectorCount), 0, 100),
            Math.Clamp((int)Math.Round(maximumPlanets * 100d / sectorCount), 0, 100),
            config[0x0E],
            config[0xAE],
            config[0xB1],
            config[0xAF],
            bubbleCount,
            minimumBubbleSize,
            maximumBubbleSize,
            minimumBubbleLinks,
            maximumBubbleLinks,
            minimumTunnelDepth,
            maximumTunnelDepth,
            // This is the generated Ferrengal sector in an existing game, not
            // a portable rebang preference. Native OpenTW configs may choose
            // Yes/No/Maybe; legacy conversion must retain the neutral default.
            "Maybe",
            maximumUsers,
            maximumShips,
            MaximumPlanets: maximumPlanets,
            ClassNinePortCount: 1,
            ProtectedFedSpaceSectorCount: 10,
            AllowBuyouts: false,
            MaximumShipsPerCorporation: UniverseGenerationSettings.DefaultMaximumShipsPerCorporation,
            MaximumPlanetsPerCorporation: UniverseGenerationSettings.DefaultMaximumPlanetsPerCorporation,
            MaximumShipsPerUser: UniverseGenerationSettings.DefaultMaximumShipsPerUser,
            MaximumPlanetsPerUser: UniverseGenerationSettings.DefaultMaximumPlanetsPerUser,
            SpecialPortFirepowerPercent: ReadUInt16(config, 0x2C7));
    }

    private static GameplayRuleSettings CreateGameplayRules(
        byte[] config,
        IReadOnlyDictionary<string, string> _)
    {
        var turns = ReadUInt16(config, 0x0F);
        var gold = (config[0x0A] & (1 << 2)) != 0;
        var internalAliens = (config[0x0A] & (1 << 1)) != 0;
        var internalFerrengi = (config[0x0A] & (1 << 3)) != 0;
        var mbbs = (config[0x0B] & (1 << 2)) != 0;
        var mbbsCombat = (config[0x0B] & (1 << 3)) != 0;
        var allowMbbsMegaRobBug = (config[0x0C] & (1 << 4)) == 0;
        var filterMatureContent = (config[0x0C] & (1 << 5)) != 0;
        var interactiveSubPrompts = (config[0x0C] & 1) != 0;
        var allowAliases = (config[0x0C] & (1 << 1)) != 0;
        var alienSleepWhenNoPlayers = (config[0x0C] & (1 << 2)) != 0;
        var stealFromBuyPorts = (config[0x0A] & (1 << 6)) != 0;
        var deathDelayEnabled = (config[0x0B] & (1 << 5)) == 0;
        var tournamentMode = ReadUInt16(config, 0x67) != 0;
        var tournamentLockoutMode = config[0x2D4] switch
        {
            0 => TournamentLockoutMode.PodsAndDeaths,
            1 => TournamentLockoutMode.DeathsOnly,
            2 => TournamentLockoutMode.None,
            _ => TournamentLockoutMode.PodsAndDeaths
        };
        var tournamentMaximumDestroyed = Math.Min(
            (int)ReadUInt16(config, 0x6B),
            byte.MaxValue);
        if (tournamentLockoutMode != TournamentLockoutMode.None)
        {
            tournamentMaximumDestroyed = Math.Max(1, tournamentMaximumDestroyed);
        }
        var rawFighterLockDecay = ReadUInt16(config, 0x105);
        var fighterLockDecayMinutes = rawFighterLockDecay switch
        {
            ushort.MaxValue => -1,
            <= 1_440 => 1_440 - rawFighterLockDecay,
            _ => GameplayRuleSettings.DefaultFighterLockDecayMinutes
        };
        var rawTerraRegenerationRate = ReadUInt16(config, 0x1B);
        var legacyFixedTerraRegeneration = rawTerraRegenerationRate >
            GameplayRuleSettings.MaximumTerraColonistRegenerationPercentHundredths;
        var rules = GameplayRuleSettings.Default with
        {
            Variant = gold ? OpenTwVariant.Gold : mbbs ? OpenTwVariant.Mbbs : OpenTwVariant.Classic,
            MbbsCompatibilityEnabled = mbbs,
            InternalAliensEnabled = internalAliens,
            InternalFerrengiEnabled = internalFerrengi,
            SectorQCannonDamageMultiplierPercent =
                GameplayRuleSettings.DefaultSectorQCannonDamageMultiplierPercent,
            AtmosphericQCannonDamageMultiplierPercent = mbbsCombat
                ? GameplayRuleSettings.MbbsAtmosphericQCannonDamageMultiplierPercent
                : GameplayRuleSettings.DefaultAtmosphericQCannonDamageMultiplierPercent,
            RobFactorPercent = ConvertFactor(config[0xBC]),
            StealFactorPercent = ConvertFactor(config[0xBB]),
            TurnsPerDay = Math.Max(1, (int)turns),
            // TWCFIG stores one less than the displayed number of accumulated days.
            TurnAccumulationDays = ReadUInt16(config, 0x10B),
            UnlimitedTurns = turns == 0,
            HiddenStardock = (config[0x0A] & (1 << 5)) == 0,
            InitialCredits = ReadImportedInitialCredits(config),
            InitialHolds = config[0x19],
            InitialFighters = ReadUInt16(config, 0x11),
            MaximumPlanetsPerSector = Math.Max(1, (int)config[0x1D]),
            MaximumCorporationMembers = Math.Max(1, (int)config[0x1E]),
            FedSpaceShipLimit = config[0x60],
            FighterLockDecayMinutes = fighterLockDecayMinutes,
            PortBustClearDays = Math.Max(1, (int)config[0x6F]),
            FerrengiRegenerationPercent = Math.Clamp((int)config[0x1A], 0, 100),
            FerrengiMovementChanceDenominator = config[0x21] >= 2
                ? config[0x21]
                : GameplayRuleSettings.DefaultFerrengiMovementChanceDenominator,
            AlienMovementChanceDenominator = config[0x22] >= 2
                ? config[0x22]
                : GameplayRuleSettings.DefaultAlienMovementChanceDenominator,
            InactiveTraderDeletionDays = config[0x10D] == 0
                ? GameplayRuleSettings.DefaultInactiveTraderDeletionDays
                : config[0x10D],
            InactivityTimeoutSeconds = ReadUInt16(config, 0x2C9) is var inactivityTimeout &&
                inactivityTimeout >= GameplayRuleSettings.MinimumInactivityTimeoutSeconds &&
                inactivityTimeout <= GameplayRuleSettings.MaximumInactivityTimeoutSeconds
                    ? inactivityTimeout
                    : GameplayRuleSettings.DefaultInactivityTimeoutSeconds,
            NavigationHazardDispersionPercent = Math.Clamp((int)config[0x65], 0, 100),
            RadiationLifetimeDays = Math.Max(1, (int)config[0xC1]),
            ClosedGame = (config[0x0A] & (1 << 4)) != 0,
            TournamentMode = tournamentMode,
            TournamentDaysToEnter = ReadUInt16(config, 0x69),
            TournamentLockoutMode = tournamentLockoutMode,
            TournamentMaximumDestroyed = tournamentMaximumDestroyed,
            PodlessCaptures = config[0x113] switch
            {
                0 => PodlessCapturePolicy.Always,
                1 => PodlessCapturePolicy.Never,
                2 => PodlessCapturePolicy.Unoccupied,
                _ => PodlessCapturePolicy.Always
            },
            CaptureFailPercent = Math.Clamp((int)config[0x112], 0, 100),
            InvincibleFerrengal = (config[0x0B] & (1 << 1)) != 0,
            MaximumBankCredits = ReadImportedMaximumBankCredits(config),
            // OpenTW deliberately does not carry the legacy TWGS transport
            // floor or global movement-delay preset into a converted edit.
            // Per-action timing below retains the legacy intent numerically.
            LatencyMilliseconds = GameplayRuleSettings.DefaultLatencyMilliseconds,
            MoveDelayMilliseconds = GameplayRuleSettings.DefaultMoveDelayMilliseconds,
            ActionDelays = CreateActionDelaySettings(config),
            TimeLimitMinutesPerDay = Math.Min(
                (int)ReadUInt16(config, 0x1F),
                GameplayRuleSettings.MaximumTimeLimitMinutesPerDay),
            MinimumLoginMinutes = Math.Min(
                (int)config[0x10A],
                GameplayRuleSettings.MaximumMinimumLoginMinutes),
            InputBandwidthBitsPerSecond = ConvertBandwidthBitsPerSecond(
                ReadUInt32(config, 0x25D)),
            OutputBandwidthBitsPerSecond = ConvertBandwidthBitsPerSecond(
                ReadUInt32(config, 0x261)),
            AllowMbbsMegaRobBug = allowMbbsMegaRobBug,
            StealFromBuyPorts = stealFromBuyPorts,
            DeathDelayEnabled = deathDelayEnabled,
            DeathsAllowedPerDay = config[0x2CB],
            StartupAssetDropoffDeaths = Math.Clamp((int)config[0x2CC], 0, 100),
            ShowWhosOnline = (config[0x0B] & (1 << 6)) == 0,
            AlienShipDepreciationPercent = Math.Clamp((int)config[0x2D5], 0, 200),
            FilterMatureContent = filterMatureContent,
            MbbsCombatPenaltiesEnabled = mbbsCombat,
            InteractiveSubPromptsEnabled = interactiveSubPrompts,
            AllowAliases = allowAliases,
            AlienSleepWhenNoPlayers = alienSleepWhenNoPlayers,
            HighScoreUpdateMode = config[0x269] <= 3
                ? (ReportUpdateMode)config[0x269]
                : ReportUpdateMode.OnDemand,
            HighScoreDisplayType = config[0x2D0] <= 1
                ? (HighScoreDisplayType)config[0x2D0]
                : HighScoreDisplayType.Values,
            RankingsUpdateMode = config[0x2CF] <= 3
                ? (ReportUpdateMode)config[0x2CF]
                : ReportUpdateMode.OnDemand,
            RankingsDisplayType = config[0x2D1] <= 1
                ? (RankingsDisplayType)config[0x2D1]
                : RankingsDisplayType.ValuesAndTitles,
            EntryLogBlackout = config[0x26A] <= 3
                ? (LogBlackoutMode)config[0x26A]
                : LogBlackoutMode.None,
            GameLogBlackout = config[0x2D2] <= 3
                ? (LogBlackoutMode)config[0x2D2]
                : LogBlackoutMode.None,
            TriCronInitialChampionName = GameplayRuleSettings.DefaultTriCronInitialChampionName,
            TriCronInitialHighScore = ReadImportedTriCronHighScore(config),
            TriCronInitialJackpot = ReadImportedTriCronJackpot(config),
            PhotonWaveDurationSeconds = config[0x61],
            FedSpacePhotonsEnabled = (config[0x0B] & (1 << 7)) != 0,
            PhotonsDisablePlayers = (config[0x0C] & (1 << 3)) == 0,
            MultiplePhotonsEnabled = (config[0x0A] & (1 << 7)) != 0,
            CloakFailPercent = config[0x63],
            PlanetaryTradePercent = config[0x6D],
            PortRegenerationRatePercentPerDay = config[0x6E],
            MaximumPortRegenerationPercentPerVisit = config[0x104],
            PortProductionMaximum = Math.Clamp(
                (int)ReadUInt16(config, 0xBD),
                GameplayRuleSettings.MinimumPortProductionMaximum,
                GameplayRuleSettings.MaximumPortProductionMaximum),
            PortReportDelayMinutes = Math.Clamp(
                (int)ReadUInt16(config, 0x2CD),
                0,
                GameplayRuleSettings.MaximumPortReportDelayMinutes),
            MaximumTerraColonists = Math.Clamp(
                (long)ReadUInt32(config, 0x100),
                GameplayRuleSettings.MinimumMaximumTerraColonists,
                GameplayRuleSettings.MaximumMaximumTerraColonists),
            TerraColonistRegenerationMode = legacyFixedTerraRegeneration
                ? TerraColonistRegenerationMode.FixedColonistsPerDay
                : TerraColonistRegenerationMode.PercentOfMaximum,
            TerraColonistRegenerationRate = rawTerraRegenerationRate,
            NewPlayerPlanetsEnabled = (config[0x0B] & 1) != 0
        };
        rules.Validate();
        return rules;
    }

    private static GameplayActionDelaySettings CreateActionDelaySettings(
        ReadOnlySpan<byte> config) => new(
        ShipMovement: ReadActionDelay(config, 0x19D, 0x19E),
        PlanetMovement: ReadActionDelay(config, 0x1A0, 0x1A1),
        OtherAttack: ReadActionDelay(config, 0x1C7, 0x1C8),
        Crime: ReadActionDelay(config, 0x1A6, 0x1A7),
        PhotonLaunch: ReadActionDelay(config, 0x1A9, 0x1AA),
        PhotonWave: ReadActionDelay(config, 0x1AC, 0x1AD),
        ShipInterdictorPowerUp: ReadActionDelay(config, 0x1B2, 0x1B3),
        PlanetInterdictorPowerUp: ReadActionDelay(config, 0x1B5, 0x1B6),
        PortDockDepart: ReadActionDelay(config, 0x1C4, 0x1C5),
        PlanetLandTakeoff: ReadActionDelay(config, 0x1B8, 0x1B9),
        MineTransfer: ReadActionDelay(config, 0x1C1, 0x1C2),
        FighterTransfer: ReadActionDelay(config, 0x1BE, 0x1BF),
        PlanetTransporter: ReadActionDelay(config, 0x1CA, 0x1CB),
        ShipTransporter: ReadActionDelay(config, 0x1BB, 0x1BC),
        EtherProbe: ReadActionDelay(config, 0x1A3, 0x1A4),
        GenesisTorpedo: ReadActionDelay(config, 0x1AF, 0x1B0));

    private static ActionDelayRule ReadActionDelay(
        ReadOnlySpan<byte> config,
        int modeOffset,
        int valueOffset)
    {
        var milliseconds = Math.Clamp(config[modeOffset] switch
        {
            1 => 1_000,
            2 => 250,
            3 => 333,
            4 => 500,
            5 => 2_000,
            6 or 7 => Math.Clamp(
                (int)ReadUInt16(config, valueOffset),
                0,
                GameplayRuleSettings.MaximumTimingDelayMilliseconds),
            _ => 0
        }, 0, GameplayRuleSettings.MaximumTimingDelayMilliseconds);
        return milliseconds <= 0
            ? new ActionDelayRule(ActionDelayMode.None, 0)
            : new ActionDelayRule(ActionDelayMode.Constant, milliseconds);
    }

    private static int ConvertBandwidthBitsPerSecond(uint rawValue)
    {
        var converted = rawValue switch
        {
            0 => GameplayRuleSettings.DefaultInputBandwidthBitsPerSecond,
            1 => 1_200,
            2 => 2_400,
            3 => 4_800,
            4 => 9_600,
            5 => 14_400,
            6 => 28_800,
            7 => 33_600,
            8 => 57_344,
            9 => 65_536,
            10 => 131_072,
            11 => 147_456,
            12 => 262_144,
            13 => 524_288,
            14 => 786_432,
            15 => 1_048_576,
            _ => (int)Math.Min(rawValue, int.MaxValue)
        };
        return Math.Clamp(
            converted,
            300,
            GameplayRuleSettings.MaximumBandwidthBitsPerSecond);
    }

    private static RefitPriceSettings CreateRefitPrices(byte[] config)
    {
        var defaults = RefitPriceSettings.Default;
        var prices = defaults with
        {
            PlanetTransportUpgradePrice = ReadUInt32(config, 0xC2),
            PlanetTransportUnitPrice = ReadUInt32(config, 0xC6),
            TavernAnnouncementPrice = ReadUInt16(config, 0xCA),
            LimpetRemovalPrice = ReadUInt16(config, 0xCC),
            ShipReregistrationPrice = ReadUInt16(config, 0xCE),
            ArmidMineUnitPrice = ReadUInt16(config, 0xD4),
            GenesisTorpedoUnitPrice = checked((int)ReadUInt32(config, 0xD0)),
            LimpetMineUnitPrice = ReadUInt16(config, 0xD6),
            BeaconUnitPrice = ReadUInt16(config, 0xD8),
            Type1TransWarpDrivePrice = checked((int)ReadUInt32(config, 0xDA)),
            Type2TransWarpDrivePrice = checked((int)ReadUInt32(config, 0xDE)),
            TransWarpUpgradePrice = ReadUInt16(config, 0xE2),
            PsychicProbePrice = ReadUInt16(config, 0xE4),
            PlanetScannerPrice = checked((int)ReadUInt32(config, 0xE6)),
            AtomicDetonatorUnitPrice = ReadUInt16(config, 0xEA),
            CorbomiteUnitPrice = ReadUInt16(config, 0xEC),
            EtherProbeUnitPrice = ReadUInt16(config, 0xEE),
            PhotonMissileUnitPrice = checked((int)ReadUInt32(config, 0xF0)),
            CloakingDeviceUnitPrice = ReadUInt16(config, 0xF4),
            MineDisruptorUnitPrice = checked((int)ReadUInt32(config, 0xF6)),
            HolographicScannerPrice = checked((int)ReadUInt32(config, 0xFA)),
            DensityScannerPrice = ReadUInt16(config, 0xFE)
        };
        prices.Validate();
        return prices;
    }

    private static Dictionary<string, string> ParseIni(byte[] data)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var text = Encoding.GetEncoding(1252).GetString(data).TrimEnd('\0');
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var section = string.Empty;
        foreach (var rawLine in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = rawLine.Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1].Trim();
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator > 0)
            {
                values[$"{section}\n{line[..separator].Trim()}"] = line[(separator + 1)..].Trim();
            }
        }

        return values;
    }

    private static int ReadSummaryInt32(
        IReadOnlyDictionary<string, string> values,
        string section,
        string key,
        int fallback)
    {
        var value = ReadSummaryInt64(values, section, key, fallback);
        return value is >= int.MinValue and <= int.MaxValue ? (int)value : fallback;
    }

    private static long ReadSummaryInt64(
        IReadOnlyDictionary<string, string> values,
        string section,
        string key,
        long fallback)
    {
        if (!values.TryGetValue($"{section}\n{key}", out var raw))
        {
            return fallback;
        }

        var digits = new string(raw
            .TakeWhile(character => char.IsDigit(character) || character is ',' or '-' or '+')
            .Where(character => character != ',')
            .ToArray());
        return long.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private static bool ReadSummaryBoolean(
        IReadOnlyDictionary<string, string> values,
        string section,
        string key,
        bool fallback)
    {
        return values.TryGetValue($"{section}\n{key}", out var raw) && bool.TryParse(raw, out var value)
            ? value
            : fallback;
    }

    private static byte[] RequireEntry(IReadOnlyDictionary<string, byte[]> entries, string name)
    {
        return entries.TryGetValue(name, out var data)
            ? data
            : throw new InvalidDataException($"TWA is missing required entry '{name}'.");
    }

    private static byte[] RequireExactTable(
        IReadOnlyDictionary<string, byte[]> entries,
        string name,
        int capacity,
        int recordSize,
        bool hasRecordZero)
    {
        var data = RequireEntry(entries, name);
        var expected = checked((capacity + (hasRecordZero ? 1 : 0)) * recordSize);
        if (data.Length != expected)
        {
            throw new InvalidDataException(
                $"{name} has {data.Length:N0} bytes; expected {expected:N0} for the legacy TWA format. " +
                "Legacy TWA state tables are not yet importable.");
        }

        return data;
    }

    private static string ReadShortString(byte[] data, int offset, int maximumLength)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var length = data[offset];
        if (length > maximumLength || offset + 1 + length > data.Length)
        {
            throw new InvalidDataException($"Invalid Pascal string at record offset 0x{offset:X}.");
        }

        return Encoding.GetEncoding(1252).GetString(data, offset + 1, length);
    }

    private static string ReadImportedUndergroundPassword(byte[] config)
    {
        var password = ReadShortString(config, 0x72, 25);
        return string.IsNullOrWhiteSpace(password)
            ? OpenTwGame.DefaultUndergroundPassword
            : password;
    }

    private static long ReadImportedInitialCredits(ReadOnlySpan<byte> config)
    {
        var value = ReadDelphiReal48(config, 0x13);
        if (!double.IsFinite(value))
        {
            return GameplayRuleSettings.DefaultInitialCredits;
        }

        return (long)Math.Clamp(
            Math.Round(value, MidpointRounding.AwayFromZero),
            0d,
            GameplayRuleSettings.MaximumInitialCredits);
    }

    private static long ReadImportedMaximumBankCredits(ReadOnlySpan<byte> config)
    {
        var bits = BinaryPrimitives.ReadInt64LittleEndian(config[0x114..]);
        var value = BitConverter.Int64BitsToDouble(bits);
        if (!double.IsFinite(value) || value < 1d)
        {
            return GameplayRuleSettings.DefaultMaximumBankCredits;
        }

        return (long)Math.Clamp(
            Math.Round(value, MidpointRounding.AwayFromZero),
            1d,
            GameplayRuleSettings.MaximumInitialCredits);
    }

    private static int ReadImportedTriCronHighScore(ReadOnlySpan<byte> config)
    {
        var value = (int)ReadUInt16(config, 0x94);
        return value == 0
            ? GameplayRuleSettings.DefaultTriCronInitialHighScore
            : Math.Clamp(value, 1, GameplayRuleSettings.MaximumTriCronHighScore);
    }

    private static long ReadImportedTriCronJackpot(ReadOnlySpan<byte> config)
    {
        var value = ReadDelphiReal48(config, 0x8E);
        if (!double.IsFinite(value) || value < 0d)
        {
            return GameplayRuleSettings.DefaultTriCronInitialJackpot;
        }

        return (long)Math.Clamp(
            Math.Round(value, MidpointRounding.AwayFromZero),
            0d,
            GameplayRuleSettings.MaximumInitialCredits);
    }

    private static double ReadDelphiReal48(ReadOnlySpan<byte> data, int offset)
    {
        var exponent = data[offset];
        if (exponent == 0)
        {
            return 0d;
        }

        ulong significand = 0;
        for (var index = 0; index < 5; index++)
        {
            significand |= (ulong)data[offset + 1 + index] << (index * 8);
        }

        const ulong signMask = 1UL << 39;
        const ulong mantissaMask = signMask - 1;
        var sign = (significand & signMask) == 0 ? 1d : -1d;
        var fraction = (significand & mantissaMask) / (double)(1UL << 39);
        return sign * Math.ScaleB(1d + fraction, exponent - 129);
    }

    private static string NormalizeRegion(string value)
    {
        var region = StripMarkup(value).Trim().TrimEnd('.');
        if (string.IsNullOrWhiteSpace(region))
        {
            return "in uncharted space";
        }

        return region.StartsWith("in ", StringComparison.OrdinalIgnoreCase)
            ? region
            : $"in {region}";
    }

    private static string StripMarkup(string value)
    {
        var output = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '{')
            {
                var end = value.IndexOf('}', index + 1);
                if (end >= 0 && end - index <= 8)
                {
                    index = end;
                    continue;
                }
            }

            output.Append(value[index]);
        }

        return output.ToString().Trim();
    }

    private static string NormalizeEntryName(string name)
    {
        const string marker = "[GAMEDIR]\\";
        var normalized = name.StartsWith(marker, StringComparison.OrdinalIgnoreCase)
            ? name[marker.Length..]
            : name;
        if (Path.IsPathRooted(normalized) ||
            normalized.Split(['\\', '/']).Any(part => part is "" or "." or ".."))
        {
            throw new InvalidDataException($"TWA contains unsafe entry name '{name}'.");
        }

        return normalized.Replace('/', '\\').ToUpperInvariant();
    }

    private static int ConvertFactor(byte raw)
    {
        return Math.Clamp((int)Math.Round(raw * 100d / 30d), 10, 300);
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt16LittleEndian(data[offset..]);
    }

    private static short ReadInt16(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadInt16LittleEndian(data[offset..]);
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> data, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);
    }

    private static uint ReadUInt32(byte[] data, ref int offset, string field)
    {
        if (offset + 4 > data.Length)
        {
            throw new InvalidDataException($"TWA is truncated while reading {field}.");
        }

        var value = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4));
        offset += 4;
        return value;
    }
}
