using System.Globalization;
using OpenTW.Core.Output;

namespace OpenTW.Core;

public enum TraderSessionEntryResult
{
    Entered,
    InvalidCredentials,
    GameFull,
    ShipRegistryFull,
    SinglePlayerAccessDenied,
    SingleCorporationAccessDenied,
    GameClosed,
    DeathDelayed,
    FutureDatedGameEntry,
    AlreadyActive
}

public enum GameEntryVisitKind
{
    FirstEntry,
    SameDayReturn,
    PriorDayReturn
}

public sealed record GameEntryPreparation(
    GameEntryVisitKind VisitKind,
    string Text);

public sealed record SingleCorporationAccessOffer(int CorporationNumber, string CorporationName);

public sealed record NewPlayerHomePlanetOffer(long SectorId, int PlanetCategoryNumber);

public sealed record NewPlayerStarterShipOffer(string ShipType, string DisplayType);

public enum NewTraderEntryRestriction
{
    None,
    ClosedGame,
    TournamentEntryClosed
}

public sealed class GameUserCapacityExceededException : InvalidOperationException
{
    public GameUserCapacityExceededException()
        : base("The game has no free user records.")
    {
    }
}

public sealed class GameShipCapacityExceededException : InvalidOperationException
{
    public GameShipCapacityExceededException()
        : base("The game has no free ship records.")
    {
    }
}

public sealed class GameAccessDeniedException(
    TraderSessionEntryResult result) : InvalidOperationException(
        "The current daily access mode does not permit this trader to enter.")
{
    public TraderSessionEntryResult Result { get; } = result;
}

public sealed partial class OpenTwGame
{
    private readonly Dictionary<Guid, Guid> _activeSessionIdsByPlayerId = [];
    private readonly Dictionary<Guid, PlayerSystemNotification> _pendingSessionNotifications = [];
    private readonly Dictionary<Guid, DateTimeOffset> _sessionClaimedAtUtcByPlayerId = [];

    public bool IsTraderRegistered(string name)
    {
        lock (_executionGate)
        {
            return IsTraderRegisteredCore(name);
        }
    }

    private bool IsTraderRegisteredCore(string name)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_playerRegistrationLock)
        {
            return TryGetRegisteredPlayerLocked(normalizedName, out _);
        }
    }

    public bool CanRegisterNewTrader(string name)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_executionGate)
        {
            lock (_playerRegistrationLock)
            {
                RemoveStaleRegistrationLocked(normalizedName);
                return HasFreeUserRecordLocked();
            }
        }
    }

    public NewTraderEntryRestriction GetNewTraderEntryRestriction(string name)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_executionGate)
        {
            lock (_playerRegistrationLock)
            {
                if (TryGetRegisteredPlayerLocked(normalizedName, out _))
                {
                    return NewTraderEntryRestriction.None;
                }

                if (_gameplayRules.ClosedGame)
                {
                    return NewTraderEntryRestriction.ClosedGame;
                }

                if (!_gameplayRules.TournamentMode ||
                    _gameplayRules.TournamentDaysToEnter == 0)
                {
                    return NewTraderEntryRestriction.None;
                }

                var gameAgeDays = Math.Max(
                    0,
                    (int)Math.Floor((_timeProvider.GetUtcNow() - _createdAtUtc).TotalDays));
                return gameAgeDays >= _gameplayRules.TournamentDaysToEnter
                    ? NewTraderEntryRestriction.TournamentEntryClosed
                    : NewTraderEntryRestriction.None;
            }
        }
    }

    public bool IsTraderTournamentLockedOut(string name)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_executionGate)
        {
            lock (_playerRegistrationLock)
            {
                if (!_gameplayRules.TournamentMode ||
                    _gameplayRules.TournamentLockoutMode == TournamentLockoutMode.None)
                {
                    return false;
                }

                var player = _players.Values.FirstOrDefault(candidate =>
                    !candidate.IsAlien &&
                    (candidate.AccountName.Equals(normalizedName, StringComparison.OrdinalIgnoreCase) ||
                     candidate.Name.Equals(normalizedName, StringComparison.OrdinalIgnoreCase)));
                return player is not null &&
                    player.TournamentDestructionCount >=
                    _gameplayRules.TournamentMaximumDestroyed;
            }
        }
    }

    public bool TraderHasAccountPassword(string name)
    {
        lock (_executionGate)
        {
            return TraderHasAccountPasswordCore(name);
        }
    }

    private bool TraderHasAccountPasswordCore(string name)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_playerRegistrationLock)
        {
            return TryGetRegisteredPlayerLocked(normalizedName, out var player) &&
                !string.IsNullOrEmpty(player.AccountPasswordHash);
        }
    }

    public PlayerState RegisterTrader(string name, string password)
    {
        lock (_executionGate)
        {
            return RegisterTraderCore(name, password);
        }
    }

    private PlayerState RegisterTraderCore(string name, string password)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_playerRegistrationLock)
        {
            if (TryGetRegisteredPlayerLocked(normalizedName, out _))
            {
                throw new InvalidOperationException($"Trader '{normalizedName}' is already registered.");
            }

            RemoveStaleRegistrationLocked(normalizedName);
            return CreatePlayerLocked(normalizedName, PlayerAccountPassword.Hash(password));
        }
    }

    public bool TryAuthenticateTrader(
        string name,
        string password,
        out PlayerState? player)
    {
        lock (_executionGate)
        {
            return TryAuthenticateTraderCore(name, password, out player);
        }
    }

    public TraderSessionEntryResult TryAuthenticateTraderForSession(
        string name,
        string password,
        Guid sessionId,
        out PlayerState? player,
        bool acceptSingleCorporationAccessOffer = false)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_executionGate)
        {
            lock (_playerRegistrationLock)
            {
                if (!TryGetRegisteredPlayerLocked(normalizedName, out var registered) ||
                    !PlayerAccountPassword.Verify(password, registered.AccountPasswordHash))
                {
                    player = null;
                    return TraderSessionEntryResult.InvalidCredentials;
                }

                if (IsClaimedByAnotherSession(registered.Id, sessionId))
                {
                    player = null;
                    return TraderSessionEntryResult.AlreadyActive;
                }

                if (acceptSingleCorporationAccessOffer)
                {
                    TryJoinSingleCorporationAccessLocked(registered);
                }

                var accessResult = GetSessionAccessResultLocked(registered);
                if (accessResult != TraderSessionEntryResult.Entered)
                {
                    player = null;
                    return accessResult;
                }

                var wasOffline = !registered.IsOnline;
                player = ActivatePlayerLocked(registered);
                ClaimTraderSessionLocked(registered, sessionId);
                if (wasOffline)
                {
                    QueueGameEventForObservers(player, player.Name + " enters the game.");
                }

                return TraderSessionEntryResult.Entered;
            }
        }
    }

    public TraderSessionEntryResult TryJoinTraderForSession(
        string name,
        Guid sessionId,
        out PlayerState? player,
        bool acceptSingleCorporationAccessOffer = false)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_executionGate)
        {
            lock (_playerRegistrationLock)
            {
                if (TryGetRegisteredPlayerLocked(normalizedName, out var registered))
                {
                    if (IsClaimedByAnotherSession(registered.Id, sessionId))
                    {
                        player = null;
                        return TraderSessionEntryResult.AlreadyActive;
                    }

                    if (acceptSingleCorporationAccessOffer)
                    {
                        TryJoinSingleCorporationAccessLocked(registered);
                    }

                    var accessResult = GetSessionAccessResultLocked(registered);
                    if (accessResult != TraderSessionEntryResult.Entered)
                    {
                        player = null;
                        return accessResult;
                    }

                    var wasOffline = !registered.IsOnline;
                    player = ActivatePlayerLocked(registered);
                    ClaimTraderSessionLocked(player, sessionId);
                    if (wasOffline)
                    {
                        QueueGameEventForObservers(player, player.Name + " enters the game.");
                    }
                }
                else
                {
                    var accessResult = GetSessionAccessResultLocked(candidate: null);
                    if (accessResult != TraderSessionEntryResult.Entered)
                    {
                        player = null;
                        return accessResult;
                    }

                    RemoveStaleRegistrationLocked(normalizedName);
                    if (!HasFreeUserRecordLocked())
                    {
                        player = null;
                        return TraderSessionEntryResult.GameFull;
                    }

                    if (!HasFreeShipRecord())
                    {
                        player = null;
                        return TraderSessionEntryResult.ShipRegistryFull;
                    }

                    player = CreatePlayerLocked(normalizedName, accountPasswordHash: string.Empty);
                    ClaimTraderSessionLocked(player, sessionId);
                    QueueGameEventForObservers(player, player.Name + " enters the game.");
                }

                return TraderSessionEntryResult.Entered;
            }
        }
    }

    public PlayerState RegisterTraderForSession(string name, string password, Guid sessionId)
    {
        return RegisterTraderForSession(name, name, password, "Voyager", sessionId);
    }

    public PlayerState RegisterTraderForSession(
        string accountName,
        string traderName,
        string password,
        string shipName,
        Guid sessionId)
    {
        return RegisterTraderForSession(
            accountName,
            traderName,
            password,
            shipName,
            starterShipOffer: null,
            sessionId);
    }

    public PlayerState RegisterTraderForSession(
        string accountName,
        string traderName,
        string password,
        string shipName,
        NewPlayerStarterShipOffer? starterShipOffer,
        Guid sessionId)
    {
        lock (_executionGate)
        {
            var accessResult = GetSessionAccessResultLocked(candidate: null);
            if (accessResult != TraderSessionEntryResult.Entered)
            {
                throw new GameAccessDeniedException(accessResult);
            }

            var normalizedAccountName = NormalizeTraderName(accountName);
            var normalizedTraderName = NormalizeTraderName(traderName);
            lock (_playerRegistrationLock)
            {
                if (TryGetRegisteredPlayerLocked(normalizedAccountName, out _) ||
                    (!normalizedTraderName.Equals(
                            normalizedAccountName,
                            StringComparison.OrdinalIgnoreCase) &&
                     TryGetRegisteredPlayerLocked(normalizedTraderName, out _)))
                {
                    throw new InvalidOperationException(
                        $"Trader '{normalizedTraderName}' is already registered.");
                }

                RemoveStaleRegistrationLocked(normalizedAccountName);
                var normalizedShipName = string.IsNullOrWhiteSpace(shipName)
                    ? "Voyager"
                    : shipName.Trim();
                var player = CreatePlayerLocked(
                    normalizedAccountName,
                    normalizedTraderName,
                    PlayerAccountPassword.Hash(password),
                    normalizedShipName,
                    starterShipOffer);
                ClaimTraderSessionLocked(player, sessionId);
                QueueGameEventForObservers(player, player.Name + " enters the game.");
                return player;
            }
        }
    }

    public NewPlayerHomePlanetOffer? PrepareNewPlayerHomePlanet()
    {
        lock (_executionGate)
        {
            if (!_gameplayRules.NewPlayerPlanetsEnabled || !HasFreePlanetRecordLocked())
            {
                return null;
            }

            for (var attempt = 0; attempt < 100; attempt++)
            {
                var sectorId = _randomNext(1, _sectors.Count + 1);
                if (_sectors.TryGetValue(sectorId, out var sector) &&
                    IsEligibleNewPlayerHomeSectorLocked(sector))
                {
                    var planetClass = SelectGenesisPlanetClass(sectorId);
                    return new NewPlayerHomePlanetOffer(sectorId, planetClass.CategoryNumber);
                }
            }

            var fallback = _sectors.Values
                .OrderBy(sector => sector.Id)
                .FirstOrDefault(sector =>
                    IsEligibleNewPlayerHomeSectorLocked(sector));
            if (fallback is null)
            {
                return null;
            }

            var fallbackClass = SelectGenesisPlanetClass(fallback.Id);
            return new NewPlayerHomePlanetOffer(fallback.Id, fallbackClass.CategoryNumber);
        }
    }

    public TerminalOutput RenderNewPlayerHomePlanetOffer(NewPlayerHomePlanetOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        lock (_executionGate)
        {
            return new TerminalOutputBuilder()
                .AppendAnsiSequence("\u001b[0;35m")
                .AppendPreformattedText("\r\nOne moment please\r\n")
                .AppendAnsiSequence("\u001b[0;32m")
                .AppendPreformattedText(
                    "You will be started with your very own home planet.  Its your option\r\n" +
                    "to abandon it or to keep it and try to build it into a powerful base\r\n" +
                    "of your own.\r\n\r\n")
                .AppendOutput(RenderNewPlayerHomePlanetNamePromptLocked(offer))
                .ToOutput();
        }
    }

    public TerminalOutput RenderNewPlayerHomePlanetNamePrompt(NewPlayerHomePlanetOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        lock (_executionGate)
        {
            return RenderNewPlayerHomePlanetNamePromptLocked(offer);
        }
    }

    private TerminalOutput RenderNewPlayerHomePlanetNamePromptLocked(
        NewPlayerHomePlanetOffer offer)
    {
        var planetClass = _planetCatalog.FirstOrDefault(candidate =>
            candidate.CategoryNumber == offer.PlanetCategoryNumber) ?? _planetCatalog.First();
        var classCode = string.IsNullOrWhiteSpace(planetClass.ClassCode)
            ? "M"
            : planetClass.ClassCode;
        var output = new TerminalOutputBuilder()
            .AppendAnsiSequence("\u001b[0;35m")
            .AppendPreformattedText("What do you want to name your home planet? (Class ")
                .AppendAnsiSequence("\u001b[0;37;44m")
                .AppendPreformattedText(classCode[..1])
                .AppendAnsiSequence("\u001b[0;37m")
                .AppendPreformattedText(classCode[1..])
                .AppendAnsiSequence("\u001b[0;35m")
                .AppendPreformattedText(", ");
        AppendTwNameMarkup(output, planetClass.NameMarkup, planetClass.Name);
        return output
            .AppendAnsiSequence("\u001b[0;35m")
            .AppendPreformattedText(")\r\n")
            .AppendAnsiSequence("\u001b[0;32m")
            .AppendPreformattedText("[---------------------------------------]\r\n")
            .ToOutput();
    }

    public PlayerState RegisterTraderWithHomePlanetForSession(
        string accountName,
        string traderName,
        string password,
        string shipName,
        NewPlayerHomePlanetOffer offer,
        string planetName,
        Guid sessionId,
        out bool planetCreated)
    {
        return RegisterTraderWithHomePlanetForSession(
            accountName,
            traderName,
            password,
            shipName,
            starterShipOffer: null,
            offer,
            planetName,
            sessionId,
            out planetCreated);
    }

    public PlayerState RegisterTraderWithHomePlanetForSession(
        string accountName,
        string traderName,
        string password,
        string shipName,
        NewPlayerStarterShipOffer? starterShipOffer,
        NewPlayerHomePlanetOffer offer,
        string planetName,
        Guid sessionId,
        out bool planetCreated)
    {
        ArgumentNullException.ThrowIfNull(offer);
        lock (_executionGate)
        {
            var accessResult = GetSessionAccessResultLocked(candidate: null);
            if (accessResult != TraderSessionEntryResult.Entered)
            {
                throw new GameAccessDeniedException(accessResult);
            }

            var normalizedAccountName = NormalizeTraderName(accountName);
            var normalizedTraderName = NormalizeTraderName(traderName);
            lock (_playerRegistrationLock)
            {
                if (TryGetRegisteredPlayerLocked(normalizedAccountName, out _) ||
                    (!normalizedTraderName.Equals(
                            normalizedAccountName,
                            StringComparison.OrdinalIgnoreCase) &&
                     TryGetRegisteredPlayerLocked(normalizedTraderName, out _)))
                {
                    throw new InvalidOperationException(
                        $"Trader '{normalizedTraderName}' is already registered.");
                }

                RemoveStaleRegistrationLocked(normalizedAccountName);
                var normalizedShipName = string.IsNullOrWhiteSpace(shipName)
                    ? "Voyager"
                    : shipName.Trim();
                var player = CreatePlayerLocked(
                    normalizedAccountName,
                    normalizedTraderName,
                    PlayerAccountPassword.Hash(password),
                    normalizedShipName,
                    starterShipOffer);
                planetCreated = TryCreateNewPlayerHomePlanetLocked(player, offer, planetName);
                ClaimTraderSessionLocked(player, sessionId);
                QueueGameEventForObservers(player, player.Name + " enters the game.");
                return player;
            }
        }
    }

    private bool TryCreateNewPlayerHomePlanetLocked(
        PlayerState player,
        NewPlayerHomePlanetOffer offer,
        string planetName)
    {
        if (!HasFreePlanetRecordLocked(player, corporate: false) ||
            !_sectors.TryGetValue(offer.SectorId, out var sector) ||
            !IsEligibleNewPlayerHomeSectorLocked(sector))
        {
            return false;
        }

        var planetClass = _planetCatalog.FirstOrDefault(candidate =>
            candidate.CategoryNumber == offer.PlanetCategoryNumber);
        if (planetClass is null)
        {
            return false;
        }

        var inventory = PlanetInventory.CreateGenesis();
        inventory.ApplyClassDefinition(planetClass);
        inventory.CreatorName = player.Name;
        inventory.OwnerName = player.Name;
        inventory.Ownership = PlanetOwnershipFor(player, corporate: false);
        inventory.FuelOreProductionLevelPercent = _randomNext(10, 101);
        inventory.OrganicsProductionLevelPercent = _randomNext(10, 101);
        inventory.EquipmentProductionLevelPercent = _randomNext(10, 101);
        inventory.FuelOre = RandomInitialPlanetProduct(planetClass.MaximumFuelOre);
        inventory.Organics = RandomInitialPlanetProduct(planetClass.MaximumOrganics);
        inventory.Equipment = RandomInitialPlanetProduct(planetClass.MaximumEquipment);
        var now = _timeProvider.GetUtcNow();
        inventory.TreasuryInterestUpdatedAtUtc = now;
        inventory.ProductionUpdatedAtUtc = now;

        var normalizedPlanetName = planetName.Trim();
        AddPlanetWithLowestAvailableRegistry(
            sector,
            "(M) " + normalizedPlanetName,
            inventory);
        player.CurrentSectorId = sector.Id;
        player.CurrentPlanetName = normalizedPlanetName;
        player.CurrentPlanetRegistryNumber = inventory.RegistryNumber;
        player.PromptMode = PromptMode.Planet;
        player.KnownSectorIds.Clear();
        player.ExploredSectorIds.Clear();
        player.KnownSectorIds.Add(sector.Id);
        player.ExploredSectorIds.Add(sector.Id);
        foreach (var warp in sector.Warps)
        {
            player.KnownSectorIds.Add(warp);
        }
        SyncCurrentShip(player);
        return true;
    }

    private int RandomInitialPlanetProduct(int maximum)
    {
        if (maximum <= 0)
        {
            return 0;
        }

        return maximum == int.MaxValue
            ? _randomNext(0, int.MaxValue)
            : _randomNext(0, maximum + 1);
    }

    private bool HasFreePlanetRecordLocked(
        PlayerState? owner = null,
        bool corporate = false,
        PlanetInventory? excludedPlanet = null)
    {
        if (GenerationSettings is null)
        {
            return owner is not null;
        }

        var settings = GenerationSettings.UpgradeToCurrent();
        if (settings.AllowBuyouts)
        {
            var activePlanets = _sectors.Values.Sum(sector => sector.Planets.Count);
            if (excludedPlanet is not null)
            {
                activePlanets--;
            }

            return activePlanets < settings.ResolveMaximumPlanetCount(_sectors.Count);
        }

        if (owner is null)
        {
            return true;
        }

        corporate = corporate && owner.CorporationNumber > 0;
        var activeForOwner = _sectors.Values
            .SelectMany(sector => Enumerable
                .Range(0, sector.Planets.Count)
                .Select(sector.GetPlanetInventoryAt))
            .Count(inventory =>
                !ReferenceEquals(inventory, excludedPlanet) &&
                PlanetMatchesScanOwner(owner, inventory, corporate));
        var maximum = corporate
            ? settings.MaximumPlanetsPerCorporation
            : settings.MaximumPlanetsPerUser;
        return activeForOwner < maximum;
    }

    private bool IsEligibleNewPlayerHomeSectorLocked(Sector sector)
    {
        if (sector.Id is >= 1 and <= 10 || IsStardockSector(sector.Id))
        {
            return false;
        }

        return sector.Port is null &&
            sector.Planets.Count == 0 &&
            sector.Fighters == 0 &&
            sector.ArmidMines == 0 &&
            sector.LimpetMines == 0 &&
            string.IsNullOrWhiteSpace(sector.Beacon) &&
            sector.UnmannedShips == 0 &&
            sector.MannedShips == 0 &&
            !sector.HasCloakedShip &&
            !sector.HasDestroyedPortDebris &&
            !sector.HasPortRadiation &&
            !_players.Values.Any(candidate =>
                !candidate.IsEliminated && candidate.CurrentSectorId == sector.Id);
    }

    public PlayerState EstablishTraderPasswordForSession(
        string name,
        string password,
        Guid sessionId,
        bool acceptSingleCorporationAccessOffer = false)
    {
        lock (_executionGate)
        {
            var normalizedName = NormalizeTraderName(name);
            bool wasOffline;
            lock (_playerRegistrationLock)
            {
                if (!TryGetRegisteredPlayerLocked(normalizedName, out var registered))
                {
                    throw new InvalidOperationException(
                        $"Trader '{normalizedName}' is not registered in this game.");
                }

                if (IsClaimedByAnotherSession(registered.Id, sessionId))
                {
                    throw new GameAccessDeniedException(TraderSessionEntryResult.AlreadyActive);
                }

                if (acceptSingleCorporationAccessOffer)
                {
                    TryJoinSingleCorporationAccessLocked(registered);
                }

                var accessResult = GetSessionAccessResultLocked(registered);
                if (accessResult != TraderSessionEntryResult.Entered)
                {
                    throw new GameAccessDeniedException(accessResult);
                }

                wasOffline = !registered.IsOnline;
            }

            var player = EstablishTraderPasswordCore(name, password);
            ClaimTraderSessionLocked(player, sessionId);
            if (wasOffline)
            {
                QueueGameEventForObservers(player, player.Name + " enters the game.");
            }

            return player;
        }
    }

    public bool Leave(PlayerState player, Guid sessionId)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_executionGate)
        {
            if (!_activeSessionIdsByPlayerId.TryGetValue(player.Id, out var ownerSessionId) ||
                ownerSessionId != sessionId)
            {
                _pendingSessionNotifications.Remove(sessionId);
                return false;
            }

            _activeSessionIdsByPlayerId.Remove(player.Id);
            _sessionClaimedAtUtcByPlayerId.Remove(player.Id);
            _pendingSessionNotifications.Remove(sessionId);
            var wasOnline = player.IsOnline;
            player.LastActiveAtUtc = _timeProvider.GetUtcNow();
            LeaveCore(player);
            if (player.IsObserver)
            {
                _players.TryRemove(player.Id, out _);
                _playerIdsByName.TryRemove(player.AccountName, out _);
            }
            if (wasOnline)
            {
                QueueGameEventForObservers(player, player.Name + " exits the game.");
            }

            return true;
        }
    }

    private void ClaimTraderSessionLocked(PlayerState player, Guid sessionId)
    {
        _activeSessionIdsByPlayerId[player.Id] = sessionId;
        _sessionClaimedAtUtcByPlayerId.TryAdd(player.Id, _timeProvider.GetUtcNow());
        _pendingSessionNotifications.Remove(sessionId);
    }

    public bool TryDequeueSessionNotification(
        PlayerState player,
        Guid sessionId,
        out TerminalOutput output,
        out bool exitToGameMenu,
        bool gameplayReady = true)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_executionGate)
        {
            if (_pendingSessionNotifications.Remove(sessionId, out var notification))
            {
                exitToGameMenu = notification.ExitToGameMenu;
                output = TerminalOutput.FromText(
                    "\r\n" + notification.Text + "\r\n\r\n");
                return true;
            }

            if (!gameplayReady)
            {
                // Ordinary events redraw a gameplay prompt. Keep them queued
                // while login or display paging still owns the input stream.
                if (player.PendingSystemNotifications.Any(item => item.ExitToGameMenu))
                {
                    while (player.PendingSystemNotifications.TryDequeue(out var pending))
                    {
                        if (!pending.ExitToGameMenu) continue;
                        exitToGameMenu = true;
                        output = TerminalOutput.FromText("\r\n" + pending.Text + "\r\n\r\n");
                        return true;
                    }
                }
                output = TerminalOutput.Empty;
                exitToGameMenu = false;
                return false;
            }
            return TryDequeueSystemNotificationCore(player, out output, out exitToGameMenu);
        }
    }

    private bool TryAuthenticateTraderCore(
        string name,
        string password,
        out PlayerState? player)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_playerRegistrationLock)
        {
            if (!TryGetRegisteredPlayerLocked(normalizedName, out var registered) ||
                !PlayerAccountPassword.Verify(password, registered.AccountPasswordHash))
            {
                player = null;
                return false;
            }

            player = ActivatePlayerLocked(registered);
            return true;
        }
    }

    public PlayerState EstablishTraderPassword(string name, string password)
    {
        lock (_executionGate)
        {
            return EstablishTraderPasswordCore(name, password);
        }
    }

    private PlayerState EstablishTraderPasswordCore(string name, string password)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_playerRegistrationLock)
        {
            if (!TryGetRegisteredPlayerLocked(normalizedName, out var player))
            {
                throw new InvalidOperationException($"Trader '{normalizedName}' is not registered.");
            }

            if (!string.IsNullOrEmpty(player.AccountPasswordHash))
            {
                throw new InvalidOperationException($"Trader '{normalizedName}' already has an account password.");
            }

            player.AccountPasswordHash = PlayerAccountPassword.Hash(password);
            return ActivatePlayerLocked(player);
        }
    }

    public bool VerifyAccountPassword(PlayerState player, string password)
    {
        lock (_executionGate)
        {
            ArgumentNullException.ThrowIfNull(player);
            return PlayerAccountPassword.Verify(password, player.AccountPasswordHash);
        }
    }

    public void ChangeAccountPassword(PlayerState player, string password)
    {
        lock (_executionGate)
        {
            ChangeAccountPasswordCore(player, password);
        }
    }

    private void ChangeAccountPasswordCore(PlayerState player, string password)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_playerRegistrationLock)
        {
            if (!_players.TryGetValue(player.Id, out var registered) ||
                !ReferenceEquals(player, registered))
            {
                throw new InvalidOperationException("Trader is not registered in this game.");
            }

            player.AccountPasswordHash = string.IsNullOrEmpty(password)
                ? string.Empty
                : PlayerAccountPassword.Hash(password);
        }
    }

    private static string NormalizeTraderName(string name)
    {
        return string.IsNullOrWhiteSpace(name) ? "Trader" : name.Trim();
    }

    private bool IsClaimedByAnotherSession(Guid playerId, Guid sessionId)
    {
        return _activeSessionIdsByPlayerId.TryGetValue(playerId, out var ownerSessionId) &&
            ownerSessionId != sessionId;
    }

    private bool TryGetRegisteredPlayerLocked(string normalizedName, out PlayerState player)
    {
        if (_playerIdsByName.TryGetValue(normalizedName, out var playerId) &&
            _players.TryGetValue(playerId, out var registered) &&
            !registered.IsAlien)
        {
            player = registered;
            return true;
        }

        var aliasMatch = _players.Values.FirstOrDefault(candidate =>
            !candidate.IsAlien &&
            candidate.Name.Equals(normalizedName, StringComparison.OrdinalIgnoreCase));
        if (aliasMatch is not null)
        {
            player = aliasMatch;
            return true;
        }

        player = null!;
        return false;
    }

    private void RemoveStaleRegistrationLocked(string normalizedName)
    {
        if (_playerIdsByName.TryGetValue(normalizedName, out var playerId))
        {
            _players.TryRemove(playerId, out _);
            _playerIdsByName.TryRemove(normalizedName, out _);
        }
    }

    private PlayerState CreatePlayerLocked(string normalizedName, string accountPasswordHash)
    {
        return CreatePlayerLocked(
            normalizedName,
            normalizedName,
            accountPasswordHash,
            "Voyager");
    }

    private PlayerState CreatePlayerLocked(
        string normalizedAccountName,
        string normalizedTraderName,
        string accountPasswordHash,
        string shipName,
        NewPlayerStarterShipOffer? starterShipOffer = null)
    {
        if (!HasFreeUserRecordLocked())
        {
            throw new GameUserCapacityExceededException();
        }

        if (!HasFreeShipRecord())
        {
            throw new GameShipCapacityExceededException();
        }

        var player = new PlayerState(
            Guid.NewGuid(),
            normalizedTraderName,
            currentSectorId: 1,
            normalizedAccountName)
        {
            TraderNumber = AllocateTraderNumberLocked(),
            AccountPasswordHash = accountPasswordHash,
            IsOnline = true,
            ShipName = shipName,
            // The legacy starter path also needs a bare hull; PlayerState's
            // compatibility defaults must not grant optional scanner hardware.
            PlanetScanner = false,
            LongRangeScanner = "None",
            Credits = _gameplayRules.InitialCredits,
            Holds = _gameplayRules.InitialHolds,
            Fighters = _gameplayRules.InitialFighters,
            Turns = _gameplayRules.UnlimitedTurns ? -1 : _gameplayRules.TurnsPerDay,
            LastTurnAccrualAtUtc = _timeProvider.GetUtcNow(),
            LastActiveAtUtc = _timeProvider.GetUtcNow()
        };
        player.KnownSectorIds.Add(player.CurrentSectorId);
        player.ExploredSectorIds.Add(player.CurrentSectorId);
        foreach (var warp in _sectors[player.CurrentSectorId].Warps)
        {
            player.KnownSectorIds.Add(warp);
        }
        if (starterShipOffer is not null || _gameplayRules.DefaultShipCategoryNumber >= 0)
        {
            var starterClass = starterShipOffer is null
                ? SelectStarterShipClass(categoryNumber: 1)
                : ResolveStarterShipClass(starterShipOffer);
            var starterShip = CreatePurchasedShip(
                player.ShipId,
                shipName,
                starterClass,
                sectorId: 1,
                isCorporate: false,
                password: string.Empty);
            starterShip.Holds = Math.Min(_gameplayRules.InitialHolds, starterClass.MaxHolds);
            starterShip.Fighters = Math.Min(
                _gameplayRules.InitialFighters,
                starterClass.MaxFighters);
            player.Ships[player.ShipId] = starterShip;
            ApplyShip(player, starterShip);
        }
        else
        {
            SyncCurrentShip(player);
        }

        player.Ships[player.ShipId].BuiltAtUtc = _timeProvider.GetUtcNow();
        _players[player.Id] = player;
        _playerIdsByName[normalizedAccountName] = player.Id;
        return player;
    }

    private int AllocateTraderNumberLocked()
    {
        var used = _players.Values
            .Where(player => !player.IsAlien && player.TraderNumber > 0)
            .Select(player => player.TraderNumber)
            .ToHashSet();
        var candidate = 1;
        while (used.Contains(candidate))
        {
            candidate++;
        }

        return candidate;
    }

    private void NormalizeTraderNumbersLocked()
    {
        var used = new HashSet<int>();
        foreach (var player in _players.Values
                     .Where(player => !player.IsAlien && !player.IsObserver)
                     .OrderBy(player => player.TraderNumber <= 0 ? 1 : 0)
                     .ThenBy(player => player.TraderNumber)
                     .ThenBy(player => player.AccountName, StringComparer.OrdinalIgnoreCase)
                     .ThenBy(player => player.Id))
        {
            if (player.TraderNumber > 0 && used.Add(player.TraderNumber))
            {
                continue;
            }

            var candidate = 1;
            while (used.Contains(candidate))
            {
                candidate++;
            }

            player.TraderNumber = candidate;
            used.Add(candidate);
        }
    }

    private bool HasFreeUserRecordLocked()
    {
        var maximumUsers = GenerationSettings?.MaximumUsers ?? 200;
        var allocatedUsers = _players.Values.Count(player => !player.IsAlien && !player.IsObserver);
        return allocatedUsers < maximumUsers;
    }

    private PlayerState ActivatePlayerLocked(PlayerState player)
    {
        if (player.IsEliminated)
        {
            ReinitializeEliminatedPlayerLocked(player);
        }

        AdvancePlayerTurns(player);
        var wasOffline = !player.IsOnline;
        var wasCloaked = player.IsCloaked;
        if (wasOffline)
        {
            ReleaseOutgoingTow(player, notifyTarget: true);
        }
        player.PromptMode = GetReconnectPromptMode(player);
        player.ClassicFerrengiDisposition = 1;
        player.ClassicFerrengiThreatCounter = 0;
        player.PendingClassicFerrengiSlot = null;
        player.PendingClassicFerrengiReturnToContact = false;
        player.PendingClassicFerrengiFleeAfterCombat = false;
        player.CorporatePasswordFailures = 0;
        player.MovePromptDefaultSectorId = player.CurrentSectorId;
        player.IsCloaked = false;
        player.IsOnline = true;
        player.LastActiveAtUtc = _timeProvider.GetUtcNow();
        player.IsRetiredInCitadel = false;
        player.AllowTeamShipTradeWhileOffline = false;
        if (wasCloaked)
        {
            player.PendingGameEntryNotice += "Cloaking Device disengaging.\r\n";
        }

        return player;
    }

    public string RenderFutureDatedGameEntryDenial(string name)
    {
        var normalizedName = NormalizeTraderName(name);
        lock (_executionGate)
        {
            lock (_playerRegistrationLock)
            {
                if (!TryGetRegisteredPlayerLocked(normalizedName, out var player) ||
                    !TryGetFutureDatedGameEntryDelayDays(player, out var delayDays))
                {
                    return string.Empty;
                }

                return RenderFutureDatedDestructionNotice(player) +
                    "You must wait for " +
                    delayDays.ToString(CultureInfo.InvariantCulture) +
                    " day(s) to get back in.\r\n";
            }
        }
    }

    private bool TryGetFutureDatedGameEntryDelayDays(PlayerState player, out int delayDays)
    {
        var today = GetDailyLogLocalDate(_timeProvider.GetUtcNow());
        if (player.HasCompletedGameEntry &&
            DateOnly.TryParseExact(
                player.LastGameEntryLocalDate,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var previousDate) &&
            previousDate > today)
        {
            delayDays = previousDate.DayNumber - today.DayNumber;
            return true;
        }

        delayDays = 0;
        return false;
    }

    private static string RenderFutureDatedDestructionNotice(PlayerState player)
    {
        return player.LastDestructionCause switch
        {
            PlayerDestructionCause.Unknown => string.Empty,
            PlayerDestructionCause.SelfDestructed =>
                "You destroyed your own ship!\r\n",
            PlayerDestructionCause.Ferrengi =>
                "The Ferrengi destroyed your ship!\r\n",
            PlayerDestructionCause.Accident =>
                "Your ship was destroyed by accident!\r\n",
            PlayerDestructionCause.DeletedPlayer =>
                "Your ship was destroyed by someone who has been deleted.\r\n",
            PlayerDestructionCause.Player when !string.IsNullOrWhiteSpace(player.LastDestructionActorName) =>
                player.LastDestructionActorName + " destroyed your ship today...\r\n",
            _ => "Your ship was destroyed!\r\n"
        };
    }

    private void ReinitializeEliminatedPlayerLocked(PlayerState player)
    {
        var startupScale = GetStartupAssetScale(player.TotalDestructionCount);
        var initialHolds = Math.Min(
            10,
            checked((int)Math.Round(
                _gameplayRules.InitialHolds * startupScale,
                MidpointRounding.ToEven)));
        var initialFighters = Math.Min(
            250L,
            checked((long)Math.Round(
                _gameplayRules.InitialFighters * startupScale,
                MidpointRounding.ToEven)));
        var initialCredits = checked((long)Math.Round(
            _gameplayRules.InitialCredits * startupScale,
            MidpointRounding.ToEven));
        var starterClass = SelectStarterShipClass(categoryNumber: 2);
        var starterDisplayType = GetStarterShipDisplayType(starterClass);
        var starterShip = CreatePurchasedShip(
            NextOwnedShipId(player),
            string.Empty,
            starterClass,
            sectorId: 1,
            isCorporate: false,
            password: string.Empty);
        starterShip.Holds = Math.Min(initialHolds, starterClass.MaxHolds);
        starterShip.Fighters = Math.Min(initialFighters, starterClass.MaxFighters);

        player.IsEliminated = false;
        player.IsCloaked = false;
        player.CurrentSectorId = 1;
        player.PreviousSectorId = null;
        player.MovePromptDefaultSectorId = 1;
        player.CurrentPlanetName = null;
        player.CurrentPlanetRegistryNumber = null;
        player.IsInCitadel = false;
        player.IsRetiredInCitadel = false;
        player.Credits = initialCredits;
        player.BankCredits = 0;
        player.Experience = 0;
        player.IsFederallyCommissioned = false;
        player.ReplacementShipNeedsNaming = true;
        player.ReplacementShipDisplayType = starterDisplayType;
        player.Turns = _gameplayRules.UnlimitedTurns ? -1 : _gameplayRules.TurnsPerDay;
        player.LastTurnAccrualAtUtc = _timeProvider.GetUtcNow();
        player.Ships[starterShip.Id] = starterShip;
        ApplyShip(player, starterShip);
        player.KnownSectorIds.Clear();
        player.ExploredSectorIds.Clear();
        player.KnownSectorIds.Add(1);
        player.ExploredSectorIds.Add(1);
        foreach (var warp in _sectors[1].Warps)
        {
            player.KnownSectorIds.Add(warp);
        }

        player.PendingGameEntryNotice =
            RenderPreviousDestructionNotice(player) + "\r\n" +
            "Your ship is being initialized.\r\n\r\n" +
            "You must now christen your new " + starterDisplayType + "\r\n" +
            "Choose a name carefully as you will have it for a while!\r\n\r\n" +
            "What do you want to name your ship? (30 letters)\r\n";
        SyncCurrentShip(player);
    }

    public NewPlayerStarterShipOffer PrepareNewPlayerStarterShip()
    {
        lock (_executionGate)
        {
            var starterClass = SelectStarterShipClass(categoryNumber: 1);
            return new NewPlayerStarterShipOffer(
                starterClass.Name,
                GetStarterShipDisplayType(starterClass));
        }
    }

    private ShipClassDefinition SelectStarterShipClass(int categoryNumber)
    {
        if (_gameplayRules.DefaultShipCategoryNumber >= 0)
        {
            return _shipCatalog.Single(ship =>
                ship.CategoryNumber == _gameplayRules.DefaultShipCategoryNumber &&
                IsEligibleDefaultShip(ship));
        }

        var starterClasses = _shipCatalog
            .Where(ship =>
                ship.CategoryNumber == categoryNumber &&
                ship.IsAvailable &&
                ship.IsFunctional)
            .ToArray();
        return starterClasses.Length > 0
            ? starterClasses[_randomNext(0, starterClasses.Length)]
            : _shipCatalog.FirstOrDefault(ship =>
                ship.Name.Equals("Standard Issue", StringComparison.OrdinalIgnoreCase) &&
                IsEligibleDefaultShip(ship))
                ?? _shipCatalog.First(IsEligibleDefaultShip);
    }

    private ShipClassDefinition ResolveStarterShipClass(NewPlayerStarterShipOffer offer)
    {
        // Settings can change while a new player is naming their ship.
        if (_gameplayRules.DefaultShipCategoryNumber >= 0)
        {
            return SelectStarterShipClass(categoryNumber: 1);
        }

        return _shipCatalog.FirstOrDefault(ship =>
                ship.Name.Equals(offer.ShipType, StringComparison.OrdinalIgnoreCase) &&
                ship.IsAvailable &&
                ship.IsFunctional)
            ?? SelectStarterShipClass(categoryNumber: 1);
    }

    private static bool IsEligibleDefaultShip(ShipClassDefinition ship) =>
        ship.IsAvailable && ship.IsFunctional && !ship.IsEscapePod;

    public static void ValidateDefaultShip(
        GameplayRuleSettings rules,
        IReadOnlyList<ShipClassDefinition> catalog)
    {
        if (rules.DefaultShipCategoryNumber < 0) return;
        var matches = catalog.Where(ship =>
            ship.CategoryNumber == rules.DefaultShipCategoryNumber).ToArray();
        if (matches.Length != 1 || !IsEligibleDefaultShip(matches[0]))
        {
            throw new ArgumentException(
                "Default ship must identify one available, functional, non-escape-pod class " +
                "in this game's ship catalog. Choose another default before removing or disabling it.",
                nameof(rules.DefaultShipCategoryNumber));
        }
    }

    private static string GetStarterShipDisplayType(ShipClassDefinition shipClass)
    {
        return string.IsNullOrWhiteSpace(shipClass.ShipMaker)
            ? shipClass.Name
            : shipClass.ShipMaker.Trim() + " " + shipClass.Name;
    }

    private static string RenderPreviousDestructionNotice(PlayerState player)
    {
        return player.LastDestructionCause switch
        {
            PlayerDestructionCause.SelfDestructed =>
                "You managed to destroy your ship your last time on.\r\n",
            PlayerDestructionCause.Ferrengi =>
                "You have been ambushed by the Ferrengi!\r\n",
            PlayerDestructionCause.Accident =>
                "Your ship was destroyed by accident!\r\n",
            PlayerDestructionCause.DeletedPlayer =>
                "Your ship was destroyed by a person who has been...removed from the game.\r\n",
            PlayerDestructionCause.Editor =>
                "Your ship was deleted in the editor!\r\n",
            PlayerDestructionCause.Botlink =>
                "Your ship was deleted by a Botlink controller!\r\n",
            PlayerDestructionCause.Player when !string.IsNullOrWhiteSpace(player.LastDestructionActorName) =>
                player.LastDestructionActorName + " destroyed your ship your last time on.\r\n",
            _ => "Your ship was destroyed!\r\n"
        };
    }

    private double GetStartupAssetScale(int destructionCount)
    {
        var dropoffDeaths = _gameplayRules.StartupAssetDropoffDeaths;
        if (dropoffDeaths <= 0)
        {
            return 1d;
        }

        return 1d - Math.Min(destructionCount, dropoffDeaths) / (double)dropoffDeaths;
    }

    public string ConsumeGameEntryNotice(PlayerState player)
    {
        lock (_executionGate)
        {
            var notice = player.PendingGameEntryNotice;
            player.PendingGameEntryNotice = string.Empty;
            return notice;
        }
    }

    public string PrepareGameEntry(PlayerState player)
    {
        return PrepareGameEntryState(player).Text;
    }

    public bool TryClearGameEntryMailbox(PlayerState player, Guid sessionId)
    {
        lock (_executionGate)
        {
            if (!OwnsGameEntryLocked(player, sessionId))
                return false;

            player.Mailbox.Clear();
            return true;
        }
    }

    public bool TryClearGameEntryAvoids(PlayerState player, Guid sessionId, long? sectorId = null)
    {
        lock (_executionGate)
        {
            if (!OwnsGameEntryLocked(player, sessionId))
                return false;

            if (sectorId is { } sector)
                player.AvoidedSectorIds.Remove(sector);
            else
                player.AvoidedSectorIds.Clear();
            return true;
        }
    }

    private bool OwnsGameEntryLocked(PlayerState player, Guid sessionId) =>
        player.IsOnline && !player.IsEliminated &&
        _activeSessionIdsByPlayerId.TryGetValue(player.Id, out var owner) && owner == sessionId &&
        _players.TryGetValue(player.Id, out var current) && ReferenceEquals(current, player);

    public GameEntryPreparation PrepareGameEntryState(PlayerState player)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_executionGate)
        {
            var today = GetDailyLogLocalDate(_timeProvider.GetUtcNow());
            if (!player.HasCompletedGameEntry)
            {
                player.HasCompletedGameEntry = true;
                player.LastGameEntryLocalDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                return new GameEntryPreparation(GameEntryVisitKind.FirstEntry, string.Empty);
            }

            if (!DateOnly.TryParseExact(
                    player.LastGameEntryLocalDate,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var previousDate))
            {
                previousDate = GetDailyLogLocalDate(player.LastActiveAtUtc);
            }

            player.LastGameEntryLocalDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var elapsedDays = today.DayNumber - previousDate.DayNumber;
            if (elapsedDays <= 0)
            {
                return new GameEntryPreparation(
                    GameEntryVisitKind.SameDayReturn,
                    "You have been on today.\r\n\r\n");
            }

            ApplyTraderProgress(player, experienceDelta: 1, alignmentDelta: 1);
            var dayText = elapsedDays == 1
                ? "You were in the game yesterday.\r\n"
                : "You were on " + elapsedDays.ToString(CultureInfo.InvariantCulture) +
                  " days ago.\r\n";
            return new GameEntryPreparation(
                GameEntryVisitKind.PriorDayReturn,
                dayText +
                    "For playing your turns today, you receive 1 experience point(s).\r\n" +
                    "and your alignment went up by 1 point(s).\r\n\r\n");
        }
    }

    public bool NameReplacementShip(PlayerState player, string shipName)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_executionGate)
        {
            if (!player.ReplacementShipNeedsNaming ||
                string.IsNullOrWhiteSpace(shipName) ||
                !player.Ships.TryGetValue(player.ShipId, out var ship))
            {
                return false;
            }

            var normalizedName = shipName.Trim();
            if (normalizedName.Length > 30)
            {
                normalizedName = normalizedName[..30];
            }

            ship.Name = normalizedName;
            player.ShipName = normalizedName;
            player.ReplacementShipNeedsNaming = false;
            player.ReplacementShipDisplayType = string.Empty;
            player.LastDestructionCause = PlayerDestructionCause.Unknown;
            player.LastDestructionActorName = string.Empty;
            SyncCurrentShip(player);
            return true;
        }
    }
}
