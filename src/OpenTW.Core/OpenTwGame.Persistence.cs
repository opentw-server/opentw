using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTW.Core;

public sealed record OpenTwGameSnapshot(
    int SchemaVersion,
    DateTimeOffset CapturedAtUtc,
    string Key,
    string Name,
    long TerraColonists,
    DateTimeOffset TerraColonistsUpdatedAtUtc,
    long TerraColonistRegenerationRemainder,
    DateTimeOffset PlanetaryEconomyUpdatedAtUtc,
    DateTimeOffset PortEconomyUpdatedAtUtc,
    IReadOnlyList<OpenTwSectorSnapshot> Sectors,
    IReadOnlyList<PlayerState> Players,
    IReadOnlyList<OpenTwCorporationSnapshot> Corporations,
    IReadOnlyList<OpenTwGlobalMessageSnapshot> GlobalMessages,
    IReadOnlyList<OpenTwDailyLogEntrySnapshot> DailyLogEntries,
    int NextCorporationNumber,
    long NextPlanetRegistryNumber,
    string UndergroundPassword,
    DateTimeOffset LastFederationExternAtUtc = default,
    RefitPriceSettings? RefitPrices = null,
    UniverseGenerationSettings? GenerationSettings = null,
    GameplayRuleSettings? GameplayRules = null,
    DateTimeOffset CreatedAtUtc = default,
    DateTimeOffset LastAlienPopulationUpdateAtUtc = default,
    IReadOnlyList<AlienRaceDefinition>? ActiveAlienRaces = null,
    IReadOnlyList<ShipClassDefinition>? ActiveShipClasses = null,
    IReadOnlyList<FederationPatrolState>? FederationPatrols = null,
    DateTimeOffset LastPortBustClearAtUtc = default,
    DateTimeOffset LastAlienHomeMaintenanceAtUtc = default,
    IReadOnlyList<PlanetClassDefinition>? ActivePlanetClasses = null,
    IReadOnlyList<OpenTwPendingPhotonStrikeSnapshot>? PendingPhotonStrikes = null,
    string? CachedHighScoreReport = null,
    DateTimeOffset CachedHighScoreAtUtc = default,
    string? CachedRankingsReport = null,
    DateTimeOffset CachedRankingsAtUtc = default,
    bool CachedRankingsShowValues = false,
    OpenTwTavernAnnouncementSnapshot? TavernAnnouncement = null,
    IReadOnlyList<OpenTwTavernPostSnapshot>? TavernConversation = null,
    IReadOnlyList<OpenTwTavernPostSnapshot>? TavernWall = null,
    OpenTwTriCronSnapshot? TriCron = null,
    IReadOnlyList<ClassicFerrengiState>? ClassicFerrengiRoster = null,
    IReadOnlyList<ClassicAlienState>? ClassicAlienRoster = null,
    string Description = "",
    Guid UniverseId = default,
    IReadOnlyList<string>? ObserverEligibleAccountNames = null,
    int SpecialPortDefenseLevel = 1,
    AdministrativeGameActionReceipt? LastAdministrativeActionReceipt = null,
    string? RosterOperationId = null,
    DateTimeOffset PendingExternAtUtc = default);

public sealed record OpenTwTavernAnnouncementSnapshot(
    string AuthorName,
    IReadOnlyList<string> Lines);

public sealed record OpenTwTavernPostSnapshot(
    string AuthorName,
    IReadOnlyList<string> Lines);

public sealed record OpenTwTriCronSnapshot(
    string ChampionName,
    int HighScore,
    long Jackpot);

public sealed record OpenTwPendingPhotonStrikeSnapshot(
    Guid LauncherPlayerId,
    string LauncherName,
    long SourceSectorId,
    long TargetSectorId,
    DateTimeOffset LaunchAtUtc,
    DateTimeOffset DetonateAtUtc,
    bool LaunchAnnounced);

public sealed record OpenTwSectorSnapshot(
    long Id,
    string Region,
    IReadOnlyList<long> Warps,
    OpenTwPortSnapshot? Port,
    IReadOnlyList<OpenTwPlanetSnapshot> Planets,
    long Fighters,
    string FighterOwner,
    Guid? FighterOwnerPlayerId,
    int? FighterOwnerCorporationNumber,
    string FighterOwnerName,
    string FighterDisposition,
    string? Beacon,
    int NavigationHazardPercent,
    long ArmidMines,
    long LimpetMines,
    string ArmidMineOwner,
    string LimpetMineOwner,
    int UnmannedShips,
    int MannedShips,
    bool HasCloakedShip,
    bool HasDestroyedPortDebris = false,
    Guid? ArmidMineOwnerPlayerId = null,
    int? ArmidMineOwnerCorporationNumber = null,
    string ArmidMineOwnerName = "",
    Guid? LimpetMineOwnerPlayerId = null,
    int? LimpetMineOwnerCorporationNumber = null,
    string LimpetMineOwnerName = "",
    long FighterTollCredits = 0,
    DateTimeOffset? PhotonWaveExpiresAtUtc = null,
    Guid? PhotonWaveLauncherPlayerId = null,
    Guid? FighterOwnerAlienId = null,
    bool HasPortRadiation = false,
    string DestroyedPortName = "",
    int? DestroyedPortClass = null,
    string DestroyedPortProductPattern = "");

public sealed record OpenTwPortSnapshot(
    string Name,
    int Class,
    string ProductPattern,
    int FuelOre,
    int Organics,
    int Equipment,
    int MaximumProduct,
    long TreasuryCredits,
    long DefensiveValue,
    bool HasBeenDocked,
    int FuelOreMaximum,
    int OrganicsMaximum,
    int EquipmentMaximum,
    long FuelOreRegenerationRemainder,
    long OrganicsRegenerationRemainder,
    long EquipmentRegenerationRemainder,
    Guid? LastBustedPlayerId = null,
    string LastBustedPlayerName = "",
    DateTimeOffset LastBustAtUtc = default,
    Guid? LastDockedTraderId = null,
    string LastDockedTraderName = "",
    DateTimeOffset LastDockedAtUtc = default,
    int ConstructionDaysRemaining = 0,
    int FuelOreMaximumChangePercent = 0,
    int OrganicsMaximumChangePercent = 0,
    int EquipmentMaximumChangePercent = 0,
    DateTimeOffset LastRegenerationAtUtc = default,
    int ReportFuelOre = 0,
    int ReportOrganics = 0,
    int ReportEquipment = 0,
    DateTimeOffset LastReportAtUtc = default);

public sealed record OpenTwPlanetSnapshot(string Name, PlanetInventory Inventory);

public sealed record OpenTwCorporationSnapshot(
    int Number,
    string Name,
    string CeoName,
    Guid CeoPlayerId,
    string Password,
    IReadOnlyList<Guid> MemberIds,
    DateTimeOffset CreatedAtUtc = default);

public sealed record OpenTwGlobalMessageSnapshot(string Scope, string SenderName, string Text);

public sealed record OpenTwDailyLogEntrySnapshot(DateTimeOffset OccurredAtUtc, string Text);

public sealed partial class OpenTwGame
{
    public const int CurrentSnapshotSchemaVersion = 79;

    public string? RosterOperationId { get; private set; }

    public void SetRosterOperationId(string? operationId)
    {
        lock (_executionGate)
            RosterOperationId = operationId;
    }

    private static readonly IReadOnlyDictionary<int, string> SubzeroCombatScannerHulls =
        new Dictionary<int, string>
        {
            [3] = "Missile Barrage",
            [4] = "BattleStar",
            [5] = "Corporate BattleStation",
            [9] = "Imperial StarTrader",
            [16] = "Interdictor Menace",
            [19] = "Dreadnought",
            [20] = "Scorpion",
            [26] = "Imperial StarTrader Elite",
            [30] = "Last-Request",
            [31] = "RedRum",
            [32] = "Subterfuge Mantis",
            [33] = "Ascian Boat of Humility",
            [36] = "Subterfuge Enterra",
            [37] = "Ascian Troller",
            [38] = "Ferrengi Black Scorpion"
        };

    private static readonly int[] SubzeroAlienRoleMasks =
    [
        0x1112, 0x1442, 0x2121, 0x1124, 0x2244, 0x2484, 0x2882, 0x1441,
        0x1241, 0x2888, 0x2224, 0x1242, 0x1222, 0x1121, 0x1124, 0x2881,
        0x2128, 0x1124, 0x1224, 0x2884, 0x2888, 0x1111, 0x1111, 0x1111,
        0x1111, 0x1111, 0x2884, 0x2884, 0x4444, 0x2444, 0x4888, 0x4888,
        0x4888, 0x2888, 0x1124, 0x1148, 0x4488, 0x2888, 0x2888
    ];

    private static readonly JsonSerializerOptions SnapshotCloneOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
        Converters = { new JsonStringEnumConverter() }
    };

    public OpenTwGameSnapshot CaptureSnapshot()
    {
        lock (_executionGate)
        {
            return CaptureSnapshotCore();
        }
    }

    private OpenTwGameSnapshot CaptureSnapshotCore(bool advanceEconomy = true)
    {
        PlayerState[] players;
        lock (_playerRegistrationLock)
        {
            players = _players.Values
                .Where(player => !player.IsObserver)
                .OrderBy(player => player.Name, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (advanceEconomy)
            {
                foreach (var player in players)
                {
                    RefreshFederalCommission(player);
                    SyncCurrentShip(player);
                }
            }

            var serializedPlayers = JsonSerializer.SerializeToUtf8Bytes(players, SnapshotCloneOptions);
            players = JsonSerializer.Deserialize<PlayerState[]>(serializedPlayers, SnapshotCloneOptions)
                ?? throw new InvalidOperationException("Unable to clone player state for persistence.");
        }

        OpenTwCorporationSnapshot[] corporations;
        lock (_corporations)
        {
            corporations = _corporations.Values
                .OrderBy(corporation => corporation.Number)
                .Select(corporation => new OpenTwCorporationSnapshot(
                    corporation.Number,
                    corporation.Name,
                    corporation.CeoName,
                    corporation.CeoPlayerId,
                    corporation.Password,
                    corporation.MemberIds.Order().ToArray(),
                    corporation.CreatedAtUtc))
                .ToArray();
        }

        OpenTwGlobalMessageSnapshot[] globalMessages;
        lock (_globalMessagesLock)
        {
            globalMessages = _globalMessages
                .Select(message => new OpenTwGlobalMessageSnapshot(
                    message.Scope,
                    message.SenderName,
                    message.Text))
                .ToArray();
        }

        OpenTwDailyLogEntrySnapshot[] dailyLogEntries;
        lock (_dailyLogLock)
        {
            dailyLogEntries = _dailyLogEntries
                .Select(entry => new OpenTwDailyLogEntrySnapshot(entry.OccurredAtUtc, entry.Text))
                .ToArray();
        }

        var planetaryEconomyUpdatedAtUtc = advanceEconomy ? CapturePlanetaryEconomyState() : _planetaryEconomyUpdatedAtUtc;
        var portEconomyUpdatedAtUtc = advanceEconomy ? CapturePortEconomyState() : _portEconomyUpdatedAtUtc;
        var sectors = _sectors.Values
            .OrderBy(sector => sector.Id)
            .Select(CaptureSector)
            .ToArray();
        var terraEconomy = advanceEconomy ? CaptureTerraEconomyState() :
            new TerraEconomyState(_terraColonists, _terraColonistsUpdatedAtUtc, _terraColonistRegenerationRemainder);

        return new OpenTwGameSnapshot(
            CurrentSnapshotSchemaVersion,
            _timeProvider.GetUtcNow(),
            Key,
            Name,
            terraEconomy.Colonists,
            terraEconomy.UpdatedAtUtc,
            terraEconomy.RegenerationRemainder,
            planetaryEconomyUpdatedAtUtc,
            portEconomyUpdatedAtUtc,
            sectors,
            players,
            corporations,
            globalMessages,
            dailyLogEntries,
            _nextCorporationNumber,
            _nextPlanetRegistryNumber,
            _undergroundPassword,
            _lastFederationExternAtUtc,
            _refitPrices,
            GenerationSettings is null ? null : GenerationSettings with
            {
                AlienRaces = GenerationSettings.AlienRaces?.Select(CloneAlienDefinitionForSnapshot).ToArray(),
                ShipClasses = GenerationSettings.ShipClasses?.ToArray(),
                PlanetClasses = GenerationSettings.PlanetClasses?.Select(ClonePlanetDefinitionForSnapshot).ToArray()
            },
            _gameplayRules with { AccessSchedule = _gameplayRules.AccessSchedule?.ToArray() },
            _createdAtUtc,
            _lastAlienPopulationUpdateAtUtc,
            _alienRaceDefinitions.Select(CloneAlienDefinitionForSnapshot).ToArray(),
            _shipCatalog.ToArray(),
            _federationPatrols.Select(CloneFederationPatrol).ToArray(),
            _lastPortBustClearAtUtc,
            _lastAlienHomeMaintenanceAtUtc,
            _planetCatalog.Select(ClonePlanetDefinitionForSnapshot).ToArray(),
            _pendingPhotonStrikes
                .OrderBy(strike => strike.LaunchAtUtc)
                .ThenBy(strike => strike.DetonateAtUtc)
                .ThenBy(strike => strike.LauncherPlayerId)
                .Select(strike => new OpenTwPendingPhotonStrikeSnapshot(
                    strike.LauncherPlayerId,
                    strike.LauncherName,
                    strike.SourceSectorId,
                    strike.TargetSectorId,
                    strike.LaunchAtUtc,
                    strike.DetonateAtUtc,
                    strike.LaunchAnnounced))
                .ToArray(),
            _cachedHighScoreReport,
            _cachedHighScoreAtUtc,
            _cachedRankingsReport,
            _cachedRankingsAtUtc,
            _cachedRankingsShowValues,
            _tavernAnnouncement is null
                ? null
                : new OpenTwTavernAnnouncementSnapshot(
                    _tavernAnnouncement.AuthorName,
                    _tavernAnnouncement.Lines.ToArray()),
            _tavernConversation
                .Select(post => new OpenTwTavernPostSnapshot(post.AuthorName, post.Lines.ToArray()))
                .ToArray(),
            _tavernWall
                .Select(post => new OpenTwTavernPostSnapshot(post.AuthorName, post.Lines.ToArray()))
                .ToArray(),
            new OpenTwTriCronSnapshot(
                _triCronChampionName,
                _triCronHighScore,
                _triCronJackpot),
            _classicFerrengiRoster
                .OrderBy(ferrengi => ferrengi.Slot)
                .ToArray(),
            _classicAlienRoster
                .OrderBy(alien => alien.Slot)
                .ToArray(),
            Description,
            UniverseId,
            _observerEligibleAccountNames
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray(),
            _specialPortDefenseLevel,
            _lastAdministrativeActionReceipt,
            RosterOperationId,
            _pendingExternAtUtc);
    }

    private static PlanetClassDefinition ClonePlanetDefinitionForSnapshot(PlanetClassDefinition definition) => definition with
    {
        CitadelUpgradeDays = definition.CitadelUpgradeDays.ToArray(),
        CitadelUpgradeColonists = definition.CitadelUpgradeColonists?.ToArray(),
        CitadelUpgradeFuelOre = definition.CitadelUpgradeFuelOre?.ToArray(),
        CitadelUpgradeOrganics = definition.CitadelUpgradeOrganics?.ToArray(),
        CitadelUpgradeEquipment = definition.CitadelUpgradeEquipment?.ToArray()
    };

    private static AlienRaceDefinition CloneAlienDefinitionForSnapshot(AlienRaceDefinition definition) => definition with
    {
        ShipSelection = definition.ShipSelection with
        {
            SpecificShipCategoryNumbers = definition.ShipSelection.SpecificShipCategoryNumbers?.ToArray()
        },
        NameGenerator = CloneNameGeneratorForSnapshot(definition.NameGenerator),
        ShipNameGenerator = CloneNameGeneratorForSnapshot(definition.ShipNameGenerator),
        GoodRankTitles = definition.GoodRankTitles?.ToArray(),
        EvilRankTitles = definition.EvilRankTitles?.ToArray()
    };

    private static AlienNameGeneratorDefinition? CloneNameGeneratorForSnapshot(AlienNameGeneratorDefinition? generator) => generator is null ? null : generator with
    {
        Start = generator.Start?.ToArray(),
        Middle = generator.Middle?.ToArray(),
        End = generator.End?.ToArray(),
        First = generator.First?.ToArray(),
        Last = generator.Last?.ToArray()
    };

    private static void RestoreTavernPosts(
        List<OpenTwTavernPostSnapshot> destination,
        IReadOnlyList<OpenTwTavernPostSnapshot>? source,
        int maximumLines,
        int maximumLineLength)
    {
        foreach (var post in (source ?? []).TakeLast(10))
        {
            if (string.IsNullOrWhiteSpace(post.AuthorName))
            {
                continue;
            }

            destination.Add(new OpenTwTavernPostSnapshot(
                post.AuthorName[..Math.Min(45, post.AuthorName.Length)],
                (post.Lines ?? [])
                    .Take(maximumLines)
                    .Select(line => (line ?? string.Empty)[..Math.Min(maximumLineLength, (line ?? string.Empty).Length)])
                    .ToArray()));
        }
    }

    public static OpenTwGame RestoreSnapshot(
        OpenTwGameSnapshot snapshot,
        TimeProvider? timeProvider = null,
        Func<int, int, int>? randomNext = null,
        int dailyLogLineLimit = DefaultDailyLogLineLimit)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.SchemaVersion < 1 ||
            snapshot.SchemaVersion > CurrentSnapshotSchemaVersion)
        {
            throw new InvalidDataException(
                $"Unsupported OpenTW snapshot schema {snapshot.SchemaVersion}; " +
                $"expected 1 through {CurrentSnapshotSchemaVersion}.");
        }

        if (string.IsNullOrWhiteSpace(snapshot.Key) ||
            string.IsNullOrWhiteSpace(snapshot.Name) ||
            snapshot.Sectors.Count == 0)
        {
            throw new InvalidDataException("OpenTW snapshot is missing required game metadata or sectors.");
        }

        var sectors = snapshot.Sectors
            .Select(sector => RestoreSector(sector, snapshot.SchemaVersion))
            .ToDictionary(sector => sector.Id);
        var refitPrices = snapshot.SchemaVersion >= 24
            ? snapshot.RefitPrices
            : RefitPriceSettings.Default;
        if (refitPrices is null)
        {
            throw new InvalidDataException("OpenTW snapshot is missing refit price settings.");
        }

        var gameplayRules = snapshot.SchemaVersion >= 26
            ? snapshot.GameplayRules
            : GameplayRuleSettings.Default;
        if (gameplayRules is null)
        {
            throw new InvalidDataException("OpenTW snapshot is missing gameplay rule settings.");
        }

        try
        {
            refitPrices.Validate();
            gameplayRules = gameplayRules.UpgradeToCurrent();
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw new InvalidDataException(
                "OpenTW snapshot contains invalid game settings.",
                exception);
        }

        var generationSettings = snapshot.SchemaVersion >= 25
            ? snapshot.GenerationSettings?.UpgradeToCurrent()
            : null;
        if (generationSettings is not null)
        {
            generationSettings = generationSettings with
            {
                AlienRaces = RestoreLegacyAlienHomeworldDefenseLevels(
                    generationSettings.AlienRaces)
            };
        }

        var activeShipClasses = snapshot.SchemaVersion >= 37
            ? snapshot.ActiveShipClasses
            : generationSettings?.ShipClasses;
        if (snapshot.SchemaVersion < 38)
        {
            activeShipClasses = RestoreLegacyAlienRoleMasks(activeShipClasses);
        }

        if (snapshot.SchemaVersion < 58)
        {
            activeShipClasses = RestoreLegacySubzeroCombatScanners(activeShipClasses);
        }

        activeShipClasses = RestoreLegacySubzeroLibramShips(activeShipClasses);
        activeShipClasses = activeShipClasses?.Select(ApplyDefaultShipNameMarkup).ToArray();

        var activeAlienRaces = snapshot.SchemaVersion >= 36
            ? snapshot.ActiveAlienRaces
            : generationSettings?.AlienRaces;
        if (snapshot.SchemaVersion < 51)
        {
            activeAlienRaces = RestoreLegacyAlienBehaviorFlags(
                activeAlienRaces,
                generationSettings);
        }
        activeAlienRaces = RestoreLegacyAlienHomeworldDefenseLevels(activeAlienRaces);

        var game = new OpenTwGame(
            snapshot.Key,
            snapshot.Name,
            sectors,
            timeProvider,
            randomNext,
            refitPrices,
            generationSettings,
            gameplayRules,
            createdAtUtc: snapshot.SchemaVersion >= 32 && snapshot.CreatedAtUtc != default
                ? snapshot.CreatedAtUtc
                : snapshot.CapturedAtUtc,
            activeAlienRaces: activeAlienRaces,
            activeShipClasses: activeShipClasses,
            activePlanetClasses: snapshot.SchemaVersion >= 47
                ? snapshot.ActivePlanetClasses
                : generationSettings?.PlanetClasses,
            description: snapshot.SchemaVersion >= 70 ? snapshot.Description : string.Empty,
            universeId: snapshot.SchemaVersion >= 71 && snapshot.UniverseId != Guid.Empty
                ? snapshot.UniverseId
                : Guid.NewGuid());
        game.ConfigureDailyLogLineLimit(dailyLogLineLimit);
        if (snapshot.SpecialPortDefenseLevel is < 1 or > 65_000)
        {
            throw new InvalidDataException("OpenTW snapshot contains invalid special port defense level.");
        }
        game._specialPortDefenseLevel = snapshot.SpecialPortDefenseLevel;
        if (snapshot.SchemaVersion >= 73 && snapshot.ObserverEligibleAccountNames is not null)
        {
            foreach (var accountName in snapshot.ObserverEligibleAccountNames)
            {
                if (!string.IsNullOrWhiteSpace(accountName))
                {
                    game._observerEligibleAccountNames.Add(NormalizeTraderName(accountName));
                }
            }
        }
        game._lastAlienPopulationUpdateAtUtc =
            snapshot.SchemaVersion >= 32 &&
            snapshot.LastAlienPopulationUpdateAtUtc != default
                ? snapshot.LastAlienPopulationUpdateAtUtc
                : game._createdAtUtc;
        game._lastAlienHomeMaintenanceAtUtc =
            snapshot.SchemaVersion >= 44
                ? snapshot.LastAlienHomeMaintenanceAtUtc
                : default;
        game._lastFederationExternAtUtc =
            snapshot.SchemaVersion >= 19 &&
            snapshot.LastFederationExternAtUtc != default
                ? snapshot.LastFederationExternAtUtc
                : snapshot.CapturedAtUtc;
        game._lastPortBustClearAtUtc =
            snapshot.SchemaVersion >= 41 && snapshot.LastPortBustClearAtUtc != default
                ? snapshot.LastPortBustClearAtUtc
                : snapshot.CapturedAtUtc;
        if (snapshot.SchemaVersion >= 60 &&
            snapshot.TavernAnnouncement is { } announcement &&
            !string.IsNullOrWhiteSpace(announcement.AuthorName))
        {
            game._tavernAnnouncement = new OpenTwTavernAnnouncementSnapshot(
                announcement.AuthorName[..Math.Min(45, announcement.AuthorName.Length)],
                (announcement.Lines ?? [])
                    .Take(7)
                    .Select(line => (line ?? string.Empty)[..Math.Min(79, (line ?? string.Empty).Length)])
                    .ToArray());
        }

        if (snapshot.SchemaVersion >= 61)
        {
            RestoreTavernPosts(game._tavernConversation, snapshot.TavernConversation, 21, 79);
            RestoreTavernPosts(game._tavernWall, snapshot.TavernWall, 100, 79);
        }

        if (snapshot.SchemaVersion >= 62 && snapshot.TriCron is { } triCron)
        {
            if (string.IsNullOrWhiteSpace(triCron.ChampionName) ||
                triCron.ChampionName.Length > 45 ||
                triCron.ChampionName.Any(char.IsControl) ||
                triCron.HighScore is < 1 or > GameplayRuleSettings.MaximumTriCronHighScore ||
                triCron.Jackpot is < 0 or > GameplayRuleSettings.MaximumInitialCredits)
            {
                throw new InvalidDataException("OpenTW snapshot contains invalid Tri-Cron state.");
            }

            game._triCronChampionName = triCron.ChampionName;
            game._triCronHighScore = triCron.HighScore;
            game._triCronJackpot = triCron.Jackpot;
        }

        if (snapshot.SchemaVersion >= 65 && snapshot.ClassicFerrengiRoster is { Count: > 0 })
        {
            game._classicFerrengiRoster.AddRange(game.ValidateClassicFerrengiRoster(
                snapshot.SchemaVersion >= 66
                    ? snapshot.ClassicFerrengiRoster
                    : snapshot.ClassicFerrengiRoster.Select(ferrengi => ferrengi with { Generation = 0 }),
                sectors));
        }

        if (snapshot.SchemaVersion >= 67 && snapshot.ClassicAlienRoster is { Count: > 0 })
        {
            game._classicAlienRoster.AddRange(ValidateClassicAlienRoster(
                snapshot.ClassicAlienRoster,
                sectors));
        }

        if (snapshot.SchemaVersion >= 56 &&
            snapshot.CachedHighScoreAtUtc != default &&
            !string.IsNullOrEmpty(snapshot.CachedHighScoreReport))
        {
            game._cachedHighScoreReport = snapshot.CachedHighScoreReport;
            game._cachedHighScoreAtUtc = snapshot.CachedHighScoreAtUtc;
        }
        if (snapshot.SchemaVersion >= 56 &&
            snapshot.CachedRankingsAtUtc != default &&
            !string.IsNullOrEmpty(snapshot.CachedRankingsReport))
        {
            game._cachedRankingsReport = snapshot.CachedRankingsReport;
            game._cachedRankingsAtUtc = snapshot.CachedRankingsAtUtc;
            game._cachedRankingsShowValues = snapshot.CachedRankingsShowValues;
        }
        if (snapshot.SchemaVersion >= 39 && snapshot.FederationPatrols is { Count: > 0 })
        {
            game._federationPatrols.Clear();
            foreach (var patrol in snapshot.FederationPatrols)
            {
                if (string.IsNullOrWhiteSpace(patrol.Id) ||
                    string.IsNullOrWhiteSpace(patrol.CaptainName) ||
                    string.IsNullOrWhiteSpace(patrol.ShipName) ||
                    !sectors.ContainsKey(patrol.CurrentSectorId) ||
                    patrol.Fighters < 0 ||
                    patrol.Density < 0 ||
                    patrol.MovePercent is < 0 or > 100)
                {
                    throw new InvalidDataException("OpenTW snapshot contains invalid Federation patrol state.");
                }

                game._federationPatrols.Add(CloneFederationPatrol(patrol));
            }
        }
        game._undergroundPassword = snapshot.SchemaVersion >= 12 &&
            !string.IsNullOrWhiteSpace(snapshot.UndergroundPassword)
                ? NormalizeClassicStringInput(snapshot.UndergroundPassword, 25, uppercase: true)
                : DefaultUndergroundPassword;
        if (snapshot.SchemaVersion < 75) game.RestoreLegacyAlienHomeworldIdentities();
        game.RestorePlanetRegistryState(snapshot.SchemaVersion, snapshot.NextPlanetRegistryNumber);
        game.RestoreTerraEconomyState(
            snapshot.SchemaVersion,
            snapshot.TerraColonists,
            snapshot.TerraColonistsUpdatedAtUtc,
            snapshot.TerraColonistRegenerationRemainder);
        game.RestorePlanetaryEconomyState(
            snapshot.SchemaVersion,
            snapshot.PlanetaryEconomyUpdatedAtUtc);
        game.RestorePortEconomyState(
            snapshot.SchemaVersion,
            snapshot.PortEconomyUpdatedAtUtc);
        if (snapshot.SchemaVersion >= 54 && snapshot.PendingPhotonStrikes is { Count: > 0 })
        {
            foreach (var strike in snapshot.PendingPhotonStrikes)
            {
                if (strike.LauncherPlayerId == Guid.Empty ||
                    string.IsNullOrWhiteSpace(strike.LauncherName) ||
                    !sectors.ContainsKey(strike.SourceSectorId) ||
                    !sectors.ContainsKey(strike.TargetSectorId) ||
                    strike.LaunchAtUtc == default ||
                    strike.DetonateAtUtc < strike.LaunchAtUtc)
                {
                    throw new InvalidDataException(
                        "OpenTW snapshot contains an invalid pending photon strike.");
                }

                game._pendingPhotonStrikes.Add(new PendingPhotonStrike(
                    strike.LauncherPlayerId,
                    strike.LauncherName,
                    strike.SourceSectorId,
                    strike.TargetSectorId,
                    strike.LaunchAtUtc,
                    strike.DetonateAtUtc,
                    strike.LaunchAnnounced));
            }
        }

        lock (game._playerRegistrationLock)
        {
            foreach (var player in snapshot.Players)
            {
                if (player.IsObserver)
                {
                    continue;
                }
                if (player.Id == Guid.Empty || string.IsNullOrWhiteSpace(player.Name))
                {
                    throw new InvalidDataException("OpenTW snapshot contains an invalid trader identity.");
                }

                if (!sectors.ContainsKey(player.CurrentSectorId))
                {
                    player.CurrentSectorId = sectors.Keys.Min();
                    player.CurrentPlanetName = null;
                    player.CurrentPlanetRegistryNumber = null;
                    player.IsInCitadel = false;
                    player.IsRetiredInCitadel = false;
                }
                else
                {
                    game.RestorePlayerPlanetContext(player);
                }

                if (snapshot.SchemaVersion < 15)
                {
                    game.RestoreLegacyShipTurnsPerWarp(player);
                }

                if (snapshot.SchemaVersion < 29)
                {
                    player.LastColonistJettisonPenaltyExternAtUtc = default;
                }

                if (snapshot.SchemaVersion < 30)
                {
                    RepairLegacyCargoHoldState(player);
                }

                if (snapshot.SchemaVersion < 35)
                {
                    player.AlienHomeSpaceSectorIds = [];
                    player.AlienRaceGrudgePlayerIds = [];
                    player.AlienSatisfiedGrudgePlayerIds = [];
                }

                if (snapshot.SchemaVersion < 42 || player.LastActiveAtUtc == default)
                {
                    player.LastActiveAtUtc = snapshot.CapturedAtUtc;
                }

                if (snapshot.SchemaVersion < 45)
                {
                    player.TournamentDestructionCount = 0;
                }

                if (snapshot.SchemaVersion < 46)
                {
                    player.KnownSectorIds =
                    [player.CurrentSectorId, .. sectors[player.CurrentSectorId].Warps];
                    player.ExploredSectorIds = [player.CurrentSectorId];
                }
                else
                {
                    player.KnownSectorIds.RemoveWhere(sectorId => !sectors.ContainsKey(sectorId));
                    player.ExploredSectorIds.RemoveWhere(sectorId => !sectors.ContainsKey(sectorId));
                    player.KnownSectorIds.Add(player.CurrentSectorId);
                    player.ExploredSectorIds.Add(player.CurrentSectorId);
                }

                if (snapshot.SchemaVersion < 69 && !player.IsAlien)
                {
                    RemoveLegacySeededMailboxMessages(player);
                }

                ResetTransientPlayerState(player);
                SyncCurrentShip(player);
                game._players[player.Id] = player;
                if (player.IsAlien)
                {
                    game.RepairRestoredAlienHomeBehavior(player);
                    player.IsOnline = !player.IsEliminated;
                }
                else
                {
                    game._playerIdsByName[player.AccountName] = player.Id;
                }
            }
        }
        game.NormalizeTraderNumbersLocked();
        game.NormalizeAlienSectorFighterOwnership();

        lock (game._corporations)
        {
            foreach (var corporationSnapshot in snapshot.Corporations)
            {
                var corporation = new CorporationState(
                    corporationSnapshot.Number,
                    corporationSnapshot.Name,
                    corporationSnapshot.CeoName,
                    corporationSnapshot.CeoPlayerId,
                    corporationSnapshot.Password,
                    snapshot.SchemaVersion >= 48 && corporationSnapshot.CreatedAtUtc != default
                        ? corporationSnapshot.CreatedAtUtc
                        : game._createdAtUtc);
                foreach (var memberId in corporationSnapshot.MemberIds)
                {
                    corporation.MemberIds.Add(memberId);
                }

                game._corporations[corporation.Number] = corporation;
            }

            var nextFromData = game._corporations.Count == 0
                ? 1
                : game._corporations.Keys.Max() + 1;
            game._nextCorporationNumber = Math.Max(snapshot.NextCorporationNumber, nextFromData);
        }

        lock (game._globalMessagesLock)
        {
            game._globalMessages.AddRange((snapshot.GlobalMessages ?? [])
                .TakeLast(game._dailyLogLineLimit)
                .Select(message => new GlobalMessage(message.Scope, message.SenderName, message.Text)));
        }

        if (snapshot.SchemaVersion >= 6)
        {
            lock (game._dailyLogLock)
            {
                game._dailyLogEntries.AddRange((snapshot.DailyLogEntries ?? [])
                    .Where(entry =>
                        entry.OccurredAtUtc != default &&
                        !string.IsNullOrWhiteSpace(entry.Text))
                    .TakeLast(game._dailyLogLineLimit)
                    .Select(entry => new DailyLogEntry(entry.OccurredAtUtc, entry.Text.TrimEnd())));
            }
        }

        game.RestoreLegacyPlanetOwnership();
        if (snapshot.SchemaVersion >= 77)
            game.RestoreAdministrativeActionReceipt(snapshot.LastAdministrativeActionReceipt);
        game.RosterOperationId = snapshot.RosterOperationId;
        game._pendingExternAtUtc = snapshot.PendingExternAtUtc;
        return game;
    }

    private static void RemoveLegacySeededMailboxMessages(PlayerState player)
    {
        player.Mailbox.RemoveAll(message =>
            message.Sender.Equals("Deployed Fighters", StringComparison.Ordinal) &&
            message.Lines.SequenceEqual(
            [
                "Report Sector 4: Ferrengi Sereb's Dreadnought entered sector.",
                "Ferrengi Sereb destroyed 1 of your fighters in sector 4"
            ]) ||
            message.Sender.Equals("Mines", StringComparison.Ordinal) &&
            message.Lines.SequenceEqual(
            [
                "Your mines in 8 did 10 damage to Ferrengi Sereb"
            ]));
    }

    private static IReadOnlyList<ShipClassDefinition>? RestoreLegacyAlienRoleMasks(
        IReadOnlyList<ShipClassDefinition>? shipClasses)
    {
        if (shipClasses is null ||
            !shipClasses.Any(ship =>
                ship.CategoryNumber == 32 &&
                ship.Name.Equals("Subterfuge Mantis", StringComparison.OrdinalIgnoreCase)) ||
            !shipClasses.Any(ship =>
                ship.CategoryNumber == 33 &&
                ship.Name.Equals("Ascian Boat of Humility", StringComparison.OrdinalIgnoreCase)))
        {
            return shipClasses;
        }

        return shipClasses
            .Select(ship => ship.CategoryNumber >= 0 && ship.CategoryNumber < SubzeroAlienRoleMasks.Length
                ? ship with { AlienRoleMask = SubzeroAlienRoleMasks[ship.CategoryNumber] }
                : ship)
            .ToArray();
    }

    private static IReadOnlyList<AlienRaceDefinition>? RestoreLegacyAlienHomeworldDefenseLevels(
        IReadOnlyList<AlienRaceDefinition>? definitions)
    {
        return definitions?.Select(definition =>
        {
            var homeworld = definition.Homeworld;
            if (homeworld is null || homeworld.StartingCitadelLevel <= 6)
            {
                return definition;
            }

            return definition with
            {
                Homeworld = AlienHomeworldDefinition.FromDefenseLevel(
                    homeworld.Name,
                    homeworld.PlanetClass,
                    homeworld.StartingCitadelLevel,
                    homeworld.MinimumOuterSector,
                    homeworld.PlanetCategoryNumber)
            };
        }).ToArray();
    }

    private static IReadOnlyList<AlienRaceDefinition>? RestoreLegacyAlienBehaviorFlags(
        IReadOnlyList<AlienRaceDefinition>? activeAlienRaces,
        UniverseGenerationSettings? generationSettings)
    {
        if (activeAlienRaces is null || activeAlienRaces.Count == 0)
        {
            return activeAlienRaces;
        }

        var builtIns = BuiltInAlienRaceDefinitions.Value;
        if (generationSettings?.AlienRaces is null &&
            activeAlienRaces.Count == builtIns.Count &&
            builtIns.All(expected => activeAlienRaces.Any(existing =>
                existing.RaceId.Equals(expected.RaceId, StringComparison.OrdinalIgnoreCase) &&
                existing.SingularName.Equals(expected.SingularName, StringComparison.OrdinalIgnoreCase))))
        {
            return builtIns;
        }

        return activeAlienRaces
            .Select(definition => definition with
            {
                Behavior = definition.Behavior with
                {
                    RestrictWeakToHomeSpace =
                        definition.Behavior.RestrictWeakToHomeSpace || definition.Behavior.StaysHome,
                    TradesPortPairs =
                        definition.Behavior.TradesPortPairs || definition.Behavior.Trades
                }
            })
            .ToArray();
    }

    private static IReadOnlyList<ShipClassDefinition>? RestoreLegacySubzeroLibramShips(
        IReadOnlyList<ShipClassDefinition>? shipClasses)
    {
        if (shipClasses is null)
        {
            return null;
        }

        var legacyCatalog = DefaultShipClasses
            .Where(ship => ship.DeploymentMode != 2)
            .ToArray();
        if (shipClasses.Count != legacyCatalog.Length ||
            !legacyCatalog.All(expected => shipClasses.Any(existing =>
                MatchesLegacySubzeroShip(existing, expected))))
        {
            return shipClasses;
        }

        return DefaultShipClasses;
    }

    private static IReadOnlyList<ShipClassDefinition>? RestoreLegacySubzeroCombatScanners(
        IReadOnlyList<ShipClassDefinition>? shipClasses)
    {
        if (shipClasses is null)
        {
            return null;
        }

        return shipClasses
            .Select(existing =>
                SubzeroCombatScannerHulls.TryGetValue(existing.CategoryNumber, out var expectedName) &&
                existing.Name.Equals(expectedName, StringComparison.Ordinal)
                    ? existing with { HasCombatScanner = true }
                    : existing)
            .ToArray();
    }

    private static bool MatchesLegacySubzeroShip(
        ShipClassDefinition existing,
        ShipClassDefinition expected)
    {
        var normalized = existing with
        {
            DeploymentMode = expected.DeploymentMode,
            LibramDescription = expected.LibramDescription,
            NameMarkup = expected.NameMarkup
        };
        if (normalized == expected)
        {
            return true;
        }

        return expected.CategoryNumber is >= 102 and <= 116 &&
            normalized == expected with { AlienRoleMask = 0x1111 };
    }

    private void RestoreLegacyShipTurnsPerWarp(PlayerState player)
    {
        player.TurnsPerWarp = FindShipClass(player.ShipType)?.TurnsPerWarp ?? 1;
        foreach (var ship in player.Ships.Values)
        {
            ship.TurnsPerWarp = FindShipClass(ship.Type)?.TurnsPerWarp ?? 1;
        }
    }

    private static OpenTwSectorSnapshot CaptureSector(Sector sector)
    {
        return new OpenTwSectorSnapshot(
            sector.Id,
            sector.Region,
            sector.Warps.ToArray(),
            sector.Port is null ? null : CapturePort(sector.Port),
            sector.Planets
                .Select((planet, index) => new OpenTwPlanetSnapshot(
                    planet,
                    ClonePlanetInventory(sector.GetPlanetInventoryAt(index))))
                .ToArray(),
            sector.Fighters,
            sector.FighterOwner,
            sector.FighterOwnerPlayerId,
            sector.FighterOwnerCorporationNumber,
            sector.FighterOwnerName,
            sector.FighterDisposition,
            sector.Beacon,
            sector.NavigationHazardPercent,
            sector.ArmidMines,
            sector.LimpetMines,
            sector.ArmidMineOwner,
            sector.LimpetMineOwner,
            sector.UnmannedShips,
            sector.MannedShips,
            sector.HasCloakedShip,
            sector.HasDestroyedPortDebris,
            sector.ArmidMineOwnerPlayerId,
            sector.ArmidMineOwnerCorporationNumber,
            sector.ArmidMineOwnerName,
            sector.LimpetMineOwnerPlayerId,
            sector.LimpetMineOwnerCorporationNumber,
            sector.LimpetMineOwnerName,
            sector.FighterTollCredits,
            sector.PhotonWaveExpiresAtUtc,
            sector.PhotonWaveLauncherPlayerId,
            sector.FighterOwnerAlienId,
            sector.HasPortRadiation,
            sector.DestroyedPortName,
            sector.DestroyedPortClass,
            sector.DestroyedPortProductPattern);
    }

    private static Sector RestoreSector(OpenTwSectorSnapshot snapshot, int gameSchemaVersion)
    {
        var sector = new Sector(
            snapshot.Id,
            snapshot.Region,
            snapshot.Warps.ToArray(),
            snapshot.Port is null ? null : RestorePort(snapshot.Port, gameSchemaVersion, snapshot.Id),
            snapshot.Planets.Select(planet => planet.Name).ToArray(),
            snapshot.Fighters,
            snapshot.FighterOwner,
            snapshot.FighterDisposition,
            snapshot.Beacon,
            snapshot.NavigationHazardPercent,
            snapshot.ArmidMines,
            snapshot.LimpetMines,
            snapshot.UnmannedShips,
            snapshot.MannedShips,
            snapshot.HasCloakedShip,
            hasDestroyedPortDebris: gameSchemaVersion >= 7 && snapshot.HasDestroyedPortDebris,
            hasPortRadiation: gameSchemaVersion >= 43
                ? snapshot.HasPortRadiation
                : snapshot.HasDestroyedPortDebris,
            destroyedPortName: gameSchemaVersion >= 43 ? snapshot.DestroyedPortName : string.Empty,
            destroyedPortClass: gameSchemaVersion >= 43 ? snapshot.DestroyedPortClass : null,
            destroyedPortProductPattern: gameSchemaVersion >= 43
                ? snapshot.DestroyedPortProductPattern
                : string.Empty)
        {
            FighterOwnerPlayerId = snapshot.FighterOwnerPlayerId,
            FighterOwnerCorporationNumber = snapshot.FighterOwnerCorporationNumber,
            FighterOwnerAlienId = gameSchemaVersion >= 31 ? snapshot.FighterOwnerAlienId : null,
            FighterOwnerName = snapshot.FighterOwnerName,
            FighterTollCredits = gameSchemaVersion >= 20 ? snapshot.FighterTollCredits : 0,
            ArmidMineOwner = snapshot.ArmidMineOwner,
            ArmidMineOwnerPlayerId = gameSchemaVersion >= 18 ? snapshot.ArmidMineOwnerPlayerId : null,
            ArmidMineOwnerCorporationNumber = gameSchemaVersion >= 18 ? snapshot.ArmidMineOwnerCorporationNumber : null,
            ArmidMineOwnerName = gameSchemaVersion >= 18 ? snapshot.ArmidMineOwnerName : string.Empty,
            LimpetMineOwner = snapshot.LimpetMineOwner,
            LimpetMineOwnerPlayerId = gameSchemaVersion >= 18 ? snapshot.LimpetMineOwnerPlayerId : null,
            LimpetMineOwnerCorporationNumber = gameSchemaVersion >= 18 ? snapshot.LimpetMineOwnerCorporationNumber : null,
            LimpetMineOwnerName = gameSchemaVersion >= 18 ? snapshot.LimpetMineOwnerName : string.Empty,
            PhotonWaveExpiresAtUtc = gameSchemaVersion >= 23 ? snapshot.PhotonWaveExpiresAtUtc : null,
            PhotonWaveLauncherPlayerId = gameSchemaVersion >= 23 ? snapshot.PhotonWaveLauncherPlayerId : null
        };
        sector.ReplacePlanets(snapshot.Planets.Select(planet =>
        {
            var inventory = ClonePlanetInventory(planet.Inventory);
            AbortRestoredInterdictorActivation(inventory);
            return (planet.Name, inventory);
        }));
        return sector;
    }

    private static OpenTwPortSnapshot CapturePort(PortInfo port)
    {
        return new OpenTwPortSnapshot(
            port.Name,
            port.Class,
            port.ProductPattern,
            port.FuelOre,
            port.Organics,
            port.Equipment,
            port.MaximumProduct,
            port.TreasuryCredits,
            port.DefensiveValue,
            port.HasBeenDocked,
            port.FuelOreMaximum,
            port.OrganicsMaximum,
            port.EquipmentMaximum,
            port.FuelOreRegenerationRemainder,
            port.OrganicsRegenerationRemainder,
            port.EquipmentRegenerationRemainder,
            port.LastBustedPlayerId,
            port.LastBustedPlayerName,
            port.LastBustAtUtc,
            port.LastDockedTraderId,
            port.LastDockedTraderName,
            port.LastDockedAtUtc,
            port.ConstructionDaysRemaining,
            port.FuelOreMaximumChangePercent,
            port.OrganicsMaximumChangePercent,
            port.EquipmentMaximumChangePercent,
            port.LastRegenerationAtUtc,
            port.ReportFuelOre,
            port.ReportOrganics,
            port.ReportEquipment,
            port.LastReportAtUtc);
    }

    private static PortInfo RestorePort(OpenTwPortSnapshot port, int gameSchemaVersion, long sectorId)
    {
        var portName = port.Class == 9 && port.Name.Equals(
            "Federation StarDock",
            StringComparison.OrdinalIgnoreCase)
                ? "Stargate Alpha I"
                : port.Name;
        var restored = new PortInfo(portName, port.Class, port.ProductPattern)
        {
            FuelOre = port.FuelOre,
            Organics = port.Organics,
            Equipment = port.Equipment,
            MaximumProduct = port.MaximumProduct,
            FuelOreMaximum = gameSchemaVersion >= 5 && port.FuelOreMaximum > 0
                ? port.FuelOreMaximum
                : port.MaximumProduct,
            OrganicsMaximum = gameSchemaVersion >= 5 && port.OrganicsMaximum > 0
                ? port.OrganicsMaximum
                : port.MaximumProduct,
            EquipmentMaximum = gameSchemaVersion >= 5 && port.EquipmentMaximum > 0
                ? port.EquipmentMaximum
                : port.MaximumProduct,
            FuelOreRegenerationRemainder = gameSchemaVersion >= 5
                ? port.FuelOreRegenerationRemainder
                : 0,
            OrganicsRegenerationRemainder = gameSchemaVersion >= 5
                ? port.OrganicsRegenerationRemainder
                : 0,
            EquipmentRegenerationRemainder = gameSchemaVersion >= 5
                ? port.EquipmentRegenerationRemainder
                : 0,
            TreasuryCredits = gameSchemaVersion < 49 &&
                port.Class is >= 1 and <= 8 &&
                port.TreasuryCredits <= 50_000
                    ? OpenTwFormulas.GetInitialPortTreasuryCredits(port.Class)
                    : port.TreasuryCredits,
            DefensiveValue = port.DefensiveValue,
            HasBeenDocked = port.HasBeenDocked,
            LastBustedPlayerId = gameSchemaVersion >= 21 ? port.LastBustedPlayerId : null,
            LastBustedPlayerName = gameSchemaVersion >= 21 ? port.LastBustedPlayerName : string.Empty,
            LastBustAtUtc = gameSchemaVersion >= 21 ? port.LastBustAtUtc : default,
            LastDockedTraderId = gameSchemaVersion >= 22 ? port.LastDockedTraderId : null,
            LastDockedTraderName = gameSchemaVersion >= 22 ? port.LastDockedTraderName : string.Empty,
            LastDockedAtUtc = gameSchemaVersion >= 22 ? port.LastDockedAtUtc : default,
            ConstructionDaysRemaining = gameSchemaVersion >= 40
                ? port.ConstructionDaysRemaining
                : 0,
            FuelOreMaximumChangePercent = gameSchemaVersion >= 50
                ? port.FuelOreMaximumChangePercent
                : GetMigratedPortMaximumChange(port, sectorId, PortProduct.FuelOre),
            OrganicsMaximumChangePercent = gameSchemaVersion >= 50
                ? port.OrganicsMaximumChangePercent
                : GetMigratedPortMaximumChange(port, sectorId, PortProduct.Organics),
            EquipmentMaximumChangePercent = gameSchemaVersion >= 50
                ? port.EquipmentMaximumChangePercent
                : GetMigratedPortMaximumChange(port, sectorId, PortProduct.Equipment),
            LastRegenerationAtUtc = gameSchemaVersion >= 53
                ? port.LastRegenerationAtUtc
                : default,
            ReportFuelOre = gameSchemaVersion >= 55
                ? port.ReportFuelOre
                : port.FuelOre,
            ReportOrganics = gameSchemaVersion >= 55
                ? port.ReportOrganics
                : port.Organics,
            ReportEquipment = gameSchemaVersion >= 55
                ? port.ReportEquipment
                : port.Equipment,
            LastReportAtUtc = gameSchemaVersion >= 55
                ? port.LastReportAtUtc
                : default
        };

        ValidateRestoredPort(restored);
        return restored;
    }

    private static int GetMigratedPortMaximumChange(
        OpenTwPortSnapshot port,
        long sectorId,
        PortProduct product)
    {
        if (port.Class is < 1 or > 8)
        {
            return 0;
        }

        var productIndex = (int)product;
        var portIsSelling = productIndex < port.ProductPattern.Length &&
            char.ToUpperInvariant(port.ProductPattern[productIndex]) == 'S';
        var mixed = unchecked((uint)sectorId * 2_654_435_761u +
            ((uint)productIndex + 1u) * 2_246_822_519u);
        mixed ^= mixed >> 16;
        return OpenTwFormulas.GetPortMaximumChangePercent(
            product,
            portIsSelling,
            (int)(mixed % (uint)OpenTwFormulas.GetPortMaximumChangeRange(product)));
    }

    private static void ValidateRestoredPort(PortInfo port)
    {
        const long regenerationDenominator = 100L * TimeSpan.TicksPerDay;
        if (port.FuelOreMaximum < 0 ||
            port.OrganicsMaximum < 0 ||
            port.EquipmentMaximum < 0 ||
            port.FuelOreRegenerationRemainder < 0 ||
            port.FuelOreRegenerationRemainder >= regenerationDenominator ||
            port.OrganicsRegenerationRemainder < 0 ||
            port.OrganicsRegenerationRemainder >= regenerationDenominator ||
            port.EquipmentRegenerationRemainder < 0 ||
            port.EquipmentRegenerationRemainder >= regenerationDenominator ||
            port.ConstructionDaysRemaining < 0)
        {
            throw new InvalidDataException("OpenTW snapshot contains invalid StarPort production state.");
        }
    }

    private static PlanetInventory ClonePlanetInventory(PlanetInventory inventory)
    {
        inventory.LiveEditInventoryState = inventory.LiveEditInventoryState?.Observe(inventory);
        var clone = new PlanetInventory
        {
            RegistryNumber = inventory.RegistryNumber,
            LiveEditInventoryState = inventory.LiveEditInventoryState,
            AlienHomeworldRaceId = inventory.AlienHomeworldRaceId,
            CreatorName = inventory.CreatorName,
            OwnerName = inventory.OwnerName,
            Ownership = inventory.Ownership,
            FuelOreColonists = inventory.FuelOreColonists,
            OrganicsColonists = inventory.OrganicsColonists,
            EquipmentColonists = inventory.EquipmentColonists,
            FuelOreProductionLevelPercent = inventory.FuelOreProductionLevelPercent,
            OrganicsProductionLevelPercent = inventory.OrganicsProductionLevelPercent,
            EquipmentProductionLevelPercent = inventory.EquipmentProductionLevelPercent,
            MaximumColonistsPerProduct = inventory.MaximumColonistsPerProduct,
            FuelOre = inventory.FuelOre,
            Organics = inventory.Organics,
            Equipment = inventory.Equipment,
            Fighters = inventory.Fighters,
            MaximumProduct = inventory.MaximumProduct,
            MaximumFighters = inventory.MaximumFighters,
            TransportRange = inventory.TransportRange,
            TreasuryCredits = inventory.TreasuryCredits,
            TreasuryInterestUpdatedAtUtc = inventory.TreasuryInterestUpdatedAtUtc,
            ProductionUpdatedAtUtc = inventory.ProductionUpdatedAtUtc,
            FuelOreProductionRemainder = inventory.FuelOreProductionRemainder,
            OrganicsProductionRemainder = inventory.OrganicsProductionRemainder,
            EquipmentProductionRemainder = inventory.EquipmentProductionRemainder,
            FighterProductionRemainder = inventory.FighterProductionRemainder,
            ColonistGrowthRemainderTicks = inventory.ColonistGrowthRemainderTicks,
            CitadelLevel = inventory.CitadelLevel,
            CitadelUpgradeTargetLevel = inventory.CitadelUpgradeTargetLevel,
            CitadelUpgradeDaysRemaining = inventory.CitadelUpgradeDaysRemaining,
            PlanetClass = inventory.PlanetClass,
            PlanetCategoryNumber = inventory.PlanetCategoryNumber,
            MaximumFuelOre = inventory.MaximumFuelOre,
            MaximumOrganics = inventory.MaximumOrganics,
            MaximumEquipment = inventory.MaximumEquipment,
            MaximumFuelOreColonists = inventory.MaximumFuelOreColonists,
            MaximumOrganicsColonists = inventory.MaximumOrganicsColonists,
            MaximumEquipmentColonists = inventory.MaximumEquipmentColonists,
            MaximumPlanetaryShields = inventory.MaximumPlanetaryShields,
            HasInterdictorGenerator = inventory.HasInterdictorGenerator,
            InterdictorActive = inventory.InterdictorActive,
            InterdictorReadyAtUtc = inventory.InterdictorReadyAtUtc,
            InterdictorActivationPending = inventory.InterdictorActivationPending,
            HasPlanetaryShieldingSystem = inventory.HasPlanetaryShieldingSystem,
            PlanetaryShieldingPowerLevel = inventory.PlanetaryShieldingPowerLevel,
            PlanetaryShieldingBuildDaysRemaining = inventory.PlanetaryShieldingBuildDaysRemaining,
            MilitaryReactionPercent = inventory.MilitaryReactionPercent,
            QCannonPowerPercent = inventory.QCannonPowerPercent,
            AtmosphericQCannonLevelPercent = inventory.AtmosphericQCannonLevelPercent,
            SectorQCannonLevelPercent = inventory.SectorQCannonLevelPercent
        };

        // Imported defense level 7 means a level-6 citadel with shields and an
        // interdictor. Earlier OpenTW snapshots persisted the package code as
        // an impossible literal citadel level.
        if (clone.CitadelLevel > 6)
        {
            clone.CitadelLevel = 6;
            clone.HasPlanetaryShieldingSystem = true;
            clone.PlanetaryShieldingPowerLevel = clone.MaximumPlanetaryShields;
            clone.HasInterdictorGenerator = true;
            clone.InterdictorActive = true;
        }

        return clone;
    }

    private static void AbortRestoredInterdictorActivation(PlanetInventory inventory)
    {
        if (!inventory.InterdictorActivationPending)
        {
            return;
        }

        inventory.InterdictorActive = false;
        inventory.InterdictorReadyAtUtc = null;
        inventory.InterdictorActivationPending = false;
    }

    private static void AbortRestoredInterdictorActivation(PlayerState player)
    {
        if (!player.InterdictorActivationPending)
        {
            return;
        }

        player.InterdictorActive = false;
        player.InterdictorReadyAtUtc = null;
        player.InterdictorActivationPending = false;
    }

    private static void AbortRestoredInterdictorActivation(PlayerShipState ship)
    {
        if (!ship.InterdictorActivationPending)
        {
            return;
        }

        ship.InterdictorActive = false;
        ship.InterdictorReadyAtUtc = null;
        ship.InterdictorActivationPending = false;
    }

    private static void ResetTransientPlayerState(PlayerState player)
    {
        AbortRestoredInterdictorActivation(player);
        foreach (var ship in player.Ships.Values)
        {
            AbortRestoredInterdictorActivation(ship);
        }

        player.IsOnline = false;
        player.PromptMode = GetReconnectPromptMode(player);
        player.PendingAccountPassword = string.Empty;
        player.PendingAutopilotPath = [];
        player.PendingAutopilotTravelMode = AutopilotTravelMode.Normal;
        player.ScanReturnPromptMode = PromptMode.Command;
        player.CorporateReturnPromptMode = PromptMode.Command;
        player.PendingTransWarpDestinationId = null;
        player.PendingTransWarpPath = [];
        player.PendingAvoidedMoveDestinationId = null;
        player.PendingMinedSectorAvoidOffer = false;
        player.PendingHailingFrequencyTargetId = null;
        player.PendingHailingFrequencyTargetName = string.Empty;
        player.PendingHailingFrequencyQuery = string.Empty;
        player.PendingHailingFrequencyOneShotMessage = null;
        player.PendingHailingFrequencyReturns.Clear();
        player.SubspaceReturnPromptMode = PromptMode.Command;
        player.PendingSubspaceSingleLineMessage = false;
        player.FederationCommReturnPromptMode = PromptMode.Command;
        player.PendingFederationSingleLineMessage = false;
        player.TavernChatReturnPromptMode = PromptMode.Command;
        player.MailboxCleanupReturnPromptMode = PromptMode.Command;
        player.HailingFrequencyReturnPromptMode = PromptMode.Command;
        player.PendingComputerAnnouncement = string.Empty;
        player.PendingComputerMailTargetId = null;
        player.PendingComputerMailTargetName = string.Empty;
        player.PendingComputerMailCandidateIds.Clear();
        player.PendingComputerMailCandidateIndex = 0;
        player.PendingComputerMailLines.Clear();
        player.PendingCourseStartSectorId = null;
        player.PendingSectorQuestionDefault = null;
        player.PendingSubspaceChannelDefault = null;
        player.PendingInterrogationStartSectorId = null;
        player.PendingInterrogationDestinationSectorId = null;
        player.PendingDailyLogSearch = string.Empty;
        player.PendingNavPointSlot = null;
        ClearPendingTransporterSelection(player);
        ClearPendingTowSelection(player);
        player.TowedPlayerId = null;
        player.PendingTowPlayerId = null;
        player.PendingTowPlayerName = string.Empty;
        player.PendingPortTrade = null;
        player.PendingPlanetaryPortTrade = null;
        player.PendingPortTheft = null;
        player.PendingPortAttack = null;
        player.PendingHardwarePurchase = null;
        player.PendingBankOperation = string.Empty;
        player.PendingBankAmountMaximum = 0;
        player.PendingBankTransferTargetId = null;
        player.PendingTavernPurchaseCost = null;
        player.PendingTraderNameSelection = null;
        ClearPendingTerraQuantity(player);
        ClearPendingFederalBounty(player);
        player.PendingUndergroundContractTargetId = null;
        player.PendingUndergroundContractMaximumCredits = 0;
        ClearPendingUndergroundAlias(player);
        player.PendingRussianRouletteOfferCredits = 0;
        player.PendingTriCronGame = null;
        player.PendingGrimyTraderTopic = string.Empty;
        player.PendingGrimyTraderTipRecord = -1;
        player.PendingGrimyTraderPrice = 0;
        player.PendingGrimyTraderTargetId = null;
        player.GrimyTraderBribe = 0;
        player.GrimyTraderDeepTrace = false;
        player.GrimyTraderInsulted = false;
        player.PendingShipPurchase = null;
        player.PendingShipyardTradeIn = false;
        player.PendingShipyardCorporate = false;
        player.PendingShipyardSaleShipId = null;
        player.PendingShipyardSellPasswordQuestion = string.Empty;
        player.ShipCatalogPage = 0;
        player.PendingShipyardName = string.Empty;
        player.PendingShipyardCargoHolds = 0;
        player.PendingShipyardCargoHoldsCost = 0;
        player.PendingRefitPurchase = null;
        player.PendingFighterTransfer = null;
        player.PendingFighterToll = null;
        player.PendingAttackTargetId = null;
        player.PendingAttackTargetName = string.Empty;
        player.PendingAttackConfirmationQuestion = string.Empty;
        player.PendingAttackConfirmationOutput = null;
        player.PendingShipAttackMaximumFighters = null;
        player.PendingDefenseAttackMaximumFighters = null;
        player.PendingAttackShipOwnerId = null;
        player.PendingAttackShipId = null;
        player.PendingClassicAlienSlot = null;
        player.PendingClassicFerrengiSlot = null;
        player.PendingClassicFerrengiReturnToContact = false;
        player.PendingClassicFerrengiFleeAfterCombat = false;
        player.ClassicFerrengiDisposition = 1;
        player.ClassicFerrengiThreatCounter = 0;
        player.PendingMineTransfer = null;
        player.PendingStarportConstruction = null;
        player.PendingGenesisPlanetName = null;
        player.PendingGenesisPlanetClass = null;
        player.PendingGenesisPlanetCategoryNumber = null;
        player.PendingBeaconText = null;
        player.PendingPlanetProductTransfer = null;
        player.PendingPlanetFighterTransfer = null;
        player.PendingPlanetColonistTransfer = null;
        player.PendingPlanetPopulationTarget = null;
        player.PendingPlanetPopulationQuantity = 0;
        player.PendingPlanetShortcutPrefix = false;
        player.PendingPlanetAssaultRegistryNumber = null;
        player.PendingPlanetAssaultMaximumFighters = null;
        player.PendingColonistAttackMaximumFighters = null;
        player.PendingCitadelTreasuryTransfer = null;
        player.PendingQCannonLevelTarget = null;
        player.PendingCitadelUpgrade = null;
        ClearPendingCitadelShipExchange(player);
        ClearPendingInterdictorControl(player);
        player.PendingPlanetaryTransWarpDestinationId = null;
        player.PendingPlanetaryTransWarpPath = [];
        player.PendingPlanetaryTransWarpPreconfirmed = false;
        player.PendingPlanetaryTransporterDestinationId = null;
        player.PendingPlanetaryTransporterPath = [];
        player.PendingCorporationName = string.Empty;
        player.PendingCorporationNumber = null;
        player.PendingCorporateCreditTargetId = null;
        player.PendingCorporateTransferQuestion = string.Empty;
        player.PendingCorporateCreditCandidateIds.Clear();
        player.PendingCorporateCreditTransfer = null;
        player.PendingCorporateAssetType = null;
        player.PendingCorporateAssetTargetId = null;
        player.PendingCorporateAssetCandidateIds.Clear();
        player.PendingCorporateAssetTransfer = null;
        ClearPendingCorporateAdministration(player);
        player.PendingCorporateMemoLines.Clear();
    }

    private static void RepairLegacyCargoHoldState(PlayerState player)
    {
        foreach (var ship in player.Ships.Values)
        {
            ship.Holds = InferInstalledCargoHolds(
                ship.Holds,
                ship.MaxHolds,
                ship.FuelOre,
                ship.Organics,
                ship.Equipment,
                ship.Colonists);
        }

        player.Holds = InferInstalledCargoHolds(
            player.Holds,
            player.MaxHolds,
            player.FuelOre,
            player.Organics,
            player.Equipment,
            player.Colonists);
    }

    private static int InferInstalledCargoHolds(
        int legacyHolds,
        int maximumHolds,
        int fuelOre,
        int organics,
        int equipment,
        int colonists)
    {
        var cargo = (long)Math.Max(0, fuelOre) +
            Math.Max(0, organics) +
            Math.Max(0, equipment) +
            Math.Max(0, colonists);
        var inferred = Math.Max(1L, Math.Max(cargo, Math.Max(0, legacyHolds) + cargo));
        return (int)Math.Min(Math.Max(1, maximumHolds), inferred);
    }
}
