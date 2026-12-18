namespace OpenTW.Core;

public sealed class Sector
{
    private readonly List<string> _planets;
    private readonly List<PlanetInventory> _planetInventories = [];
    private string _armidMineOwner = "yours";
    private string _limpetMineOwner = "yours";

    internal event Action<Sector>? PlanetCollectionChanged;

    public Sector(
        long id,
        string region,
        IReadOnlyList<long> warps,
        PortInfo? port = null,
        IReadOnlyList<string>? planets = null,
        long fighters = 0,
        string fighterOwner = "yours",
        string fighterDisposition = "Defensive",
        string? beacon = null,
        int navigationHazardPercent = 0,
        long armidMines = 0,
        long limpetMines = 0,
        int unmannedShips = 0,
        int mannedShips = 0,
        bool hasCloakedShip = false,
        bool hasDestroyedPortDebris = false,
        bool hasPortRadiation = false,
        string destroyedPortName = "",
        int? destroyedPortClass = null,
        string destroyedPortProductPattern = "")
    {
        ArgumentOutOfRangeException.ThrowIfNegative(navigationHazardPercent);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(navigationHazardPercent, 100);
        ArgumentOutOfRangeException.ThrowIfNegative(armidMines);
        ArgumentOutOfRangeException.ThrowIfNegative(limpetMines);
        ArgumentOutOfRangeException.ThrowIfNegative(unmannedShips);
        ArgumentOutOfRangeException.ThrowIfNegative(mannedShips);

        Id = id;
        Region = region;
        Warps = warps;
        Port = port;
        _planets = planets is null ? [] : [.. planets];
        foreach (var _ in _planets)
        {
            _planetInventories.Add(PlanetInventory.CreateDefault());
        }

        Fighters = fighters;
        FighterOwner = fighterOwner;
        FighterDisposition = fighterDisposition;
        Beacon = beacon;
        NavigationHazardPercent = AllowsNavigationHazards ? navigationHazardPercent : 0;
        ArmidMines = armidMines;
        LimpetMines = limpetMines;
        UnmannedShips = unmannedShips;
        MannedShips = mannedShips;
        HasCloakedShip = hasCloakedShip;
        HasDestroyedPortDebris = hasDestroyedPortDebris;
        HasPortRadiation = hasPortRadiation;
        DestroyedPortName = destroyedPortName;
        DestroyedPortClass = destroyedPortClass;
        DestroyedPortProductPattern = destroyedPortProductPattern;
    }

    public long Id { get; }

    internal Action CaptureExternUndo()
    {
        var before = (Sector)MemberwiseClone();
        var port = Port;
        var portBefore = port is null ? null : port with { };
        var planets = _planets.Zip(_planetInventories).ToArray();
        var inventories = _planetInventories.Select(inventory => inventory.CaptureExternUndo()).ToArray();
        return () =>
        {
            Port = port;
            if (port is not null && portBefore is not null)
            {
                port.ConstructionDaysRemaining = portBefore.ConstructionDaysRemaining;
                port.LastBustedPlayerId = portBefore.LastBustedPlayerId;
                port.LastBustedPlayerName = portBefore.LastBustedPlayerName;
                port.LastBustAtUtc = portBefore.LastBustAtUtc;
            }
            NavigationHazardPercent = before.NavigationHazardPercent;
            HasDestroyedPortDebris = before.HasDestroyedPortDebris;
            HasPortRadiation = before.HasPortRadiation;
            DestroyedPortName = before.DestroyedPortName;
            DestroyedPortClass = before.DestroyedPortClass;
            DestroyedPortProductPattern = before.DestroyedPortProductPattern;
            Fighters = before.Fighters;
            FighterOwner = before.FighterOwner;
            FighterOwnerPlayerId = before.FighterOwnerPlayerId;
            FighterOwnerAlienId = before.FighterOwnerAlienId;
            FighterOwnerCorporationNumber = before.FighterOwnerCorporationNumber;
            FighterOwnerName = before.FighterOwnerName;
            FighterDisposition = before.FighterDisposition;
            FighterTollCredits = before.FighterTollCredits;
            ArmidMines = before.ArmidMines;
            LimpetMines = before.LimpetMines;
            _armidMineOwner = before._armidMineOwner;
            _limpetMineOwner = before._limpetMineOwner;
            ArmidMineOwnerPlayerId = before.ArmidMineOwnerPlayerId;
            ArmidMineOwnerCorporationNumber = before.ArmidMineOwnerCorporationNumber;
            ArmidMineOwnerName = before.ArmidMineOwnerName;
            LimpetMineOwnerPlayerId = before.LimpetMineOwnerPlayerId;
            LimpetMineOwnerCorporationNumber = before.LimpetMineOwnerCorporationNumber;
            LimpetMineOwnerName = before.LimpetMineOwnerName;
            foreach (var restore in inventories) restore();
            ReplacePlanets(planets);
        };
    }

    public string Region { get; }

    public IReadOnlyList<long> Warps { get; internal set; }

    public PortInfo? Port { get; set; }

    public IReadOnlyList<string> Planets => _planets;

    public long Fighters { get; set; }

    public string? Beacon { get; set; }

    public int NavigationHazardPercent { get; private set; }

    public bool AllowsNavigationHazards =>
        !Region.Contains("The Federation", StringComparison.OrdinalIgnoreCase);

    public long ArmidMines { get; set; }

    public long LimpetMines { get; set; }

    public int UnmannedShips { get; private set; }

    public int MannedShips { get; }

    public bool HasCloakedShip { get; }

    public bool HasDestroyedPortDebris { get; private set; }

    public bool HasPortRadiation { get; private set; }

    public string DestroyedPortName { get; private set; }

    public int? DestroyedPortClass { get; private set; }

    public string DestroyedPortProductPattern { get; private set; }

    public DateTimeOffset? PhotonWaveExpiresAtUtc { get; set; }

    public Guid? PhotonWaveLauncherPlayerId { get; set; }

    public string FighterOwner { get; set; }

    public Guid? FighterOwnerPlayerId { get; set; }

    public Guid? FighterOwnerAlienId { get; set; }

    public int? FighterOwnerCorporationNumber { get; set; }

    public string FighterOwnerName { get; set; } = string.Empty;

    public string FighterDisposition { get; set; }

    public long FighterTollCredits { get; set; }

    public string ArmidMineOwner
    {
        get => _armidMineOwner;
        set => _armidMineOwner = value;
    }

    public Guid? ArmidMineOwnerPlayerId { get; set; }

    public int? ArmidMineOwnerCorporationNumber { get; set; }

    public string ArmidMineOwnerName { get; set; } = string.Empty;

    public string LimpetMineOwner
    {
        get => _limpetMineOwner;
        set => _limpetMineOwner = value;
    }

    public Guid? LimpetMineOwnerPlayerId { get; set; }

    public int? LimpetMineOwnerCorporationNumber { get; set; }

    public string LimpetMineOwnerName { get; set; } = string.Empty;

    public string MineOwner
    {
        get
        {
            if (ArmidMines <= 0 && LimpetMines > 0)
            {
                return _limpetMineOwner;
            }

            return _armidMineOwner;
        }

        set
        {
            _armidMineOwner = value;
            _limpetMineOwner = value;
        }
    }

    public void AddNavigationHazard(int percentagePoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percentagePoints);
        if (!AllowsNavigationHazards)
        {
            NavigationHazardPercent = 0;
            return;
        }

        NavigationHazardPercent = Math.Min(100, checked(NavigationHazardPercent + percentagePoints));
    }

    public void RemoveNavigationHazard(int percentagePoints)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(percentagePoints);
        NavigationHazardPercent = Math.Max(0, NavigationHazardPercent - percentagePoints);
    }

    public void MarkPortDestroyed()
    {
        if (Port is null)
        {
            return;
        }

        DestroyedPortName = Port.Name;
        DestroyedPortClass = Port.Class;
        DestroyedPortProductPattern = Port.ProductPattern;
        Port = null;
        HasDestroyedPortDebris = true;
        HasPortRadiation = true;
        AddNavigationHazard(25);
    }

    public void ClearPortRadiation(bool restoreSpecialPort)
    {
        HasPortRadiation = false;
        HasDestroyedPortDebris = false;
        if (restoreSpecialPort && DestroyedPortClass is 0 or 9)
        {
            Port = new PortInfo(
                string.IsNullOrWhiteSpace(DestroyedPortName)
                    ? DestroyedPortClass == 9 ? "Stargate Alpha I" : "Sol"
                    : DestroyedPortName,
                DestroyedPortClass.Value,
                string.IsNullOrWhiteSpace(DestroyedPortProductPattern)
                    ? "Special"
                    : DestroyedPortProductPattern);
        }

        DestroyedPortName = string.Empty;
        DestroyedPortClass = null;
        DestroyedPortProductPattern = string.Empty;
    }

    public void AddPlanet(string planet)
    {
        if (string.IsNullOrWhiteSpace(planet))
        {
            throw new ArgumentException("Planet name cannot be empty.", nameof(planet));
        }

        _planets.Add(planet);
        _planetInventories.Add(PlanetInventory.CreateDefault());
        PlanetCollectionChanged?.Invoke(this);
    }

    public void AddUnmannedShip()
    {
        UnmannedShips = checked(UnmannedShips + 1);
    }

    internal void ReplacePlanets(IEnumerable<(string Name, PlanetInventory Inventory)> planets)
    {
        _planets.Clear();
        _planetInventories.Clear();
        foreach (var (name, inventory) in planets)
        {
            _planets.Add(name);
            _planetInventories.Add(inventory);
        }
        PlanetCollectionChanged?.Invoke(this);
    }

    public void AddPlanet(string planet, PlanetInventory inventory)
    {
        if (string.IsNullOrWhiteSpace(planet))
        {
            throw new ArgumentException("Planet name cannot be empty.", nameof(planet));
        }

        _planets.Add(planet);
        _planetInventories.Add(inventory);
        PlanetCollectionChanged?.Invoke(this);
    }

    public bool TryClaimPlanet(string planet, string ownershipPrefix, string ownerDisplayName)
    {
        var key = NormalizePlanetKey(planet);
        for (var i = 0; i < _planets.Count; i++)
        {
            if (!NormalizePlanetKey(_planets[i]).Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            _planets[i] = $"{ownershipPrefix} {NormalizePlanetKey(_planets[i])}";
            _planetInventories[i].OwnerName = ownerDisplayName;
            return true;
        }

        return false;
    }

    public bool TryClaimPlanet(long registryNumber, string ownershipPrefix, string ownerDisplayName)
    {
        for (var i = 0; i < _planets.Count; i++)
        {
            var inventory = _planetInventories[i];
            if (inventory.RegistryNumber != registryNumber)
            {
                continue;
            }

            _planets[i] = $"{ownershipPrefix} {NormalizePlanetKey(_planets[i])}";
            inventory.OwnerName = ownerDisplayName;
            return true;
        }

        return false;
    }

    public bool TryRemovePlanet(string planet, out string storedPlanetName, out PlanetInventory inventory)
    {
        var key = NormalizePlanetKey(planet);
        for (var i = 0; i < _planets.Count; i++)
        {
            if (!NormalizePlanetKey(_planets[i]).Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            storedPlanetName = _planets[i];
            _planets.RemoveAt(i);
            inventory = _planetInventories[i];
            _planetInventories.RemoveAt(i);
            PlanetCollectionChanged?.Invoke(this);

            return true;
        }

        storedPlanetName = string.Empty;
        inventory = PlanetInventory.CreateDefault();
        return false;
    }

    public bool TryRemovePlanet(long registryNumber, out string storedPlanetName, out PlanetInventory inventory)
    {
        for (var i = 0; i < _planets.Count; i++)
        {
            var candidate = _planetInventories[i];
            if (candidate.RegistryNumber != registryNumber)
            {
                continue;
            }

            storedPlanetName = _planets[i];
            _planets.RemoveAt(i);
            _planetInventories.RemoveAt(i);
            inventory = candidate;
            PlanetCollectionChanged?.Invoke(this);
            return true;
        }

        storedPlanetName = string.Empty;
        inventory = PlanetInventory.CreateDefault();
        return false;
    }

    internal (string Name, PlanetInventory Inventory) RemovePlanetAt(int index)
    {
        var name = _planets[index];
        var inventory = _planetInventories[index];
        _planets.RemoveAt(index);
        _planetInventories.RemoveAt(index);
        PlanetCollectionChanged?.Invoke(this);
        return (name, inventory);
    }

    public bool TryGetPlanet(
        long registryNumber,
        out string storedPlanetName,
        out PlanetInventory inventory)
    {
        for (var i = 0; i < _planets.Count; i++)
        {
            var candidate = _planetInventories[i];
            if (candidate.RegistryNumber != registryNumber)
            {
                continue;
            }

            storedPlanetName = _planets[i];
            inventory = candidate;
            return true;
        }

        storedPlanetName = string.Empty;
        inventory = PlanetInventory.CreateDefault();
        return false;
    }

    internal void RenamePlanet(long registryNumber, string name)
    {
        var index = _planetInventories.FindIndex(planet => planet.RegistryNumber == registryNumber);
        if (index < 0) throw new KeyNotFoundException("Planet no longer exists.");
        var old = _planets[index];
        var end = old.StartsWith('(') ? old.IndexOf(')') : -1;
        _planets[index] = (end >= 0 ? old[..(end + 1)] + " " : "") + name;
    }

    public PlanetInventory GetPlanetInventory(string planet)
    {
        var key = NormalizePlanetKey(planet);
        for (var i = 0; i < _planets.Count; i++)
        {
            if (NormalizePlanetKey(_planets[i]).Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return _planetInventories[i];
            }
        }

        var inventory = PlanetInventory.CreateDefault();
        _planets.Add(planet);
        _planetInventories.Add(inventory);
        return inventory;
    }

    public PlanetInventory GetPlanetInventoryAt(int index)
    {
        return _planetInventories[index];
    }

    private static string NormalizePlanetKey(string planet)
    {
        return planet
            .Replace("(M)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(C)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(G)", "", StringComparison.OrdinalIgnoreCase)
            .Trim();
    }
}

public sealed record PortInfo(string Name, int Class, string ProductPattern)
{
    private int _maximumProduct = 1_000;

    public int FuelOre { get; set; } = 1_000;

    public int Organics { get; set; } = 1_000;

    public int Equipment { get; set; } = 1_000;

    public int MaximumProduct
    {
        get => _maximumProduct;
        set
        {
            _maximumProduct = Math.Max(0, value);
            FuelOreMaximum = _maximumProduct;
            OrganicsMaximum = _maximumProduct;
            EquipmentMaximum = _maximumProduct;
        }
    }

    public int FuelOreMaximum { get; set; } = 1_000;

    public int OrganicsMaximum { get; set; } = 1_000;

    public int EquipmentMaximum { get; set; } = 1_000;

    public int FuelOreMaximumChangePercent { get; set; }

    public int OrganicsMaximumChangePercent { get; set; }

    public int EquipmentMaximumChangePercent { get; set; }

    public long FuelOreRegenerationRemainder { get; set; }

    public long OrganicsRegenerationRemainder { get; set; }

    public long EquipmentRegenerationRemainder { get; set; }

    public DateTimeOffset LastRegenerationAtUtc { get; set; }

    public int ReportFuelOre { get; set; } = 1_000;

    public int ReportOrganics { get; set; } = 1_000;

    public int ReportEquipment { get; set; } = 1_000;

    public DateTimeOffset LastReportAtUtc { get; set; }

    public long TreasuryCredits { get; set; } = OpenTwFormulas.GetInitialPortTreasuryCredits(Class);

    public long DefensiveValue { get; set; } = 100;

    public bool HasBeenDocked { get; set; }

    public Guid? LastDockedTraderId { get; set; }

    public string LastDockedTraderName { get; set; } = string.Empty;

    public DateTimeOffset LastDockedAtUtc { get; set; }

    public Guid? LastBustedPlayerId { get; set; }

    public string LastBustedPlayerName { get; set; } = string.Empty;

    public DateTimeOffset LastBustAtUtc { get; set; }

    public int ConstructionDaysRemaining { get; set; }

    public bool IsUnderConstruction => ConstructionDaysRemaining > 0;
}

public sealed class PlanetInventory : System.Text.Json.Serialization.IJsonOnDeserializing,
    System.Text.Json.Serialization.IJsonOnDeserialized
{
    internal Action CaptureExternUndo()
    {
        var before = (PlanetInventory)MemberwiseClone();
        return () =>
        {
            OwnerName = before.OwnerName;
            Ownership = before.Ownership;
            FuelOre = before.FuelOre;
            Organics = before.Organics;
            Equipment = before.Equipment;
            Fighters = before.Fighters;
            MaximumFighters = before.MaximumFighters;
            CitadelLevel = before.CitadelLevel;
            CitadelUpgradeTargetLevel = before.CitadelUpgradeTargetLevel;
            CitadelUpgradeDaysRemaining = before.CitadelUpgradeDaysRemaining;
            AtmosphericQCannonLevelPercent = before.AtmosphericQCannonLevelPercent;
            SectorQCannonLevelPercent = before.SectorQCannonLevelPercent;
            QCannonPowerPercent = before.QCannonPowerPercent;
            HasInterdictorGenerator = before.HasInterdictorGenerator;
            InterdictorActive = before.InterdictorActive;
        };
    }

    private string _ownerName = "OpenTW";
    private bool _readingJson;

    public long RegistryNumber { get; set; }

    // Allocated only when this planet is inspected in the live editor. Retained
    // in snapshots so durable pending edits can be recovered after a restart.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlanetLiveEditInventoryState? LiveEditInventoryState { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? AlienHomeworldRaceId { get; set; }

    public string CreatorName { get; set; } = "OpenTW";

    public string OwnerName
    {
        get => _ownerName;
        set
        {
            _ownerName = value;
            if (!_readingJson) Ownership = null;
        }
    }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public PlanetOwnership? Ownership { get; set; }

    void System.Text.Json.Serialization.IJsonOnDeserializing.OnDeserializing() => _readingJson = true;
    void System.Text.Json.Serialization.IJsonOnDeserialized.OnDeserialized() => _readingJson = false;

    public int FuelOreColonists { get; set; } = 1;

    public int OrganicsColonists { get; set; } = 1;

    public int EquipmentColonists { get; set; } = 1;

    public int FuelOreProductionLevelPercent { get; set; } = 100;

    public int OrganicsProductionLevelPercent { get; set; } = 100;

    public int EquipmentProductionLevelPercent { get; set; } = 100;

    public int MaximumColonistsPerProduct { get; set; } = 10_000;

    public int FuelOre { get; set; } = 1_000;

    public int Organics { get; set; } = 1_000;

    public int Equipment { get; set; } = 1_000;

    public long Fighters { get; set; } = 1_000;

    public int MaximumProduct { get; set; } = 5_000;

    public long MaximumFighters { get; set; } = 5_000;

    public int TransportRange { get; set; } = 5;

    public long TreasuryCredits { get; set; } = 1_000;

    public DateTimeOffset TreasuryInterestUpdatedAtUtc { get; set; }

    public DateTimeOffset ProductionUpdatedAtUtc { get; set; }

    public long FuelOreProductionRemainder { get; set; }

    public long OrganicsProductionRemainder { get; set; }

    public long EquipmentProductionRemainder { get; set; }

    public long FighterProductionRemainder { get; set; }

    public long ColonistGrowthRemainderTicks { get; set; }

    public int CitadelLevel { get; set; } = 1;

    public int CitadelUpgradeTargetLevel { get; set; }

    public int CitadelUpgradeDaysRemaining { get; set; }

    public PlanetClass PlanetClass { get; set; } = PlanetClass.Earth;

    public int? PlanetCategoryNumber { get; set; }

    public int MaximumFuelOre { get; set; }

    public int MaximumOrganics { get; set; }

    public int MaximumEquipment { get; set; }

    public int MaximumFuelOreColonists { get; set; }

    public int MaximumOrganicsColonists { get; set; }

    public int MaximumEquipmentColonists { get; set; }

    public long MaximumPlanetaryShields { get; set; }

    public bool HasInterdictorGenerator { get; set; }

    public bool InterdictorActive { get; set; }

    public DateTimeOffset? InterdictorReadyAtUtc { get; set; }

    public bool InterdictorActivationPending { get; set; }

    public bool HasPlanetaryShieldingSystem { get; set; }

    public long PlanetaryShieldingPowerLevel { get; set; }

    public int PlanetaryShieldingBuildDaysRemaining { get; set; }

    public int MilitaryReactionPercent { get; set; }

    public int QCannonPowerPercent { get; set; }

    public int AtmosphericQCannonLevelPercent { get; set; }

    public int SectorQCannonLevelPercent { get; set; }

    public void ApplyClassDefinition(PlanetClassDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();
        PlanetClass = definition.BaseClass;
        PlanetCategoryNumber = definition.CategoryNumber;
        MaximumFuelOre = definition.MaximumFuelOre;
        MaximumOrganics = definition.MaximumOrganics;
        MaximumEquipment = definition.MaximumEquipment;
        MaximumFuelOreColonists = definition.MaximumFuelOreColonists;
        MaximumOrganicsColonists = definition.MaximumOrganicsColonists;
        MaximumEquipmentColonists = definition.MaximumEquipmentColonists;
        MaximumProduct = Math.Max(
            definition.MaximumFuelOre,
            Math.Max(definition.MaximumOrganics, definition.MaximumEquipment));
        MaximumColonistsPerProduct = Math.Max(
            definition.MaximumFuelOreColonists,
            Math.Max(definition.MaximumOrganicsColonists, definition.MaximumEquipmentColonists));
        MaximumFighters = definition.MaximumFighters;
        MaximumPlanetaryShields = definition.MaximumShields;
    }

    public void ApplyGenesisStartingInventory(PlanetClassDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition.Validate();
        FuelOre = definition.StartingFuelOre;
        Organics = definition.StartingOrganics;
        Equipment = definition.StartingEquipment;
    }

    public static PlanetInventory CreateDefault()
    {
        return new PlanetInventory();
    }

    public static PlanetInventory CreateGenesis()
    {
        return new PlanetInventory
        {
            FuelOreColonists = 0,
            OrganicsColonists = 0,
            EquipmentColonists = 0,
            FuelOre = 0,
            Organics = 0,
            Equipment = 0,
            Fighters = 0,
            TransportRange = 0,
            TreasuryCredits = 0,
            CitadelLevel = 0
        };
    }
}
