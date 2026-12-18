using System.Text.Json.Serialization;

namespace OpenTW.Core;

public enum TournamentLockoutMode
{
    PodsAndDeaths,
    DeathsOnly,
    None
}

public enum PodlessCapturePolicy
{
    Always,
    Never,
    Unoccupied
}

public enum TerraColonistRegenerationMode
{
    PercentOfMaximum,
    FixedColonistsPerDay
}

public enum PlayerPortMcicMode
{
    Fixed,
    Random
}

public enum ReportUpdateMode
{
    OnDemand,
    AtExtern,
    Hourly,
    HalfDaily
}

public enum HighScoreDisplayType
{
    Values,
    Titles
}

public enum RankingsDisplayType
{
    ValuesAndTitles,
    Titles
}

public enum LogBlackoutMode
{
    None,
    OneMinute,
    OneHour,
    NoLog
}

public enum ActionDelayMode
{
    None,
    Normal,
    Quarter,
    Third,
    Half,
    Double,
    Constant,
    Linear
}

public enum GameActionDelayKind
{
    None,
    ShipMovement,
    PlanetMovement,
    OtherAttack,
    Crime,
    PhotonLaunch,
    PhotonWave,
    ShipInterdictorPowerUp,
    PlanetInterdictorPowerUp,
    PortDockDepart,
    PlanetLandTakeoff,
    MineTransfer,
    FighterTransfer,
    PlanetTransporter,
    ShipTransporter,
    EtherProbe,
    GenesisTorpedo
}

public sealed record ActionDelayRule(
    ActionDelayMode Mode = ActionDelayMode.None,
    int Milliseconds = 0)
{
    public int ResolveMilliseconds(int normalUnits = 1, int distance = 1)
    {
        var units = Math.Max(0, normalUnits);
        var hops = Math.Max(0, distance);
        long resolved = Mode switch
        {
            ActionDelayMode.None => 0,
            ActionDelayMode.Normal => units * 1_000L,
            ActionDelayMode.Quarter => units * 250L,
            ActionDelayMode.Third => decimal.ToInt64(decimal.Round(
                units * 1_000m / 3m,
                0,
                MidpointRounding.AwayFromZero)),
            ActionDelayMode.Half => units * 500L,
            ActionDelayMode.Double => units * 2_000L,
            ActionDelayMode.Constant => Milliseconds,
            ActionDelayMode.Linear => (long)Milliseconds * hops,
            _ => throw new ArgumentOutOfRangeException(nameof(Mode))
        };
        return (int)Math.Clamp(
            resolved,
            0,
            GameplayRuleSettings.MaximumTimingDelayMilliseconds);
    }

    public void Validate(string name)
    {
        if (!Enum.IsDefined(Mode))
        {
            throw new ArgumentOutOfRangeException(name, Mode, "Action delay mode is not supported.");
        }

        if (Milliseconds is < 0 or > GameplayRuleSettings.MaximumTimingDelayMilliseconds)
        {
            throw new ArgumentOutOfRangeException(
                name,
                Milliseconds,
                $"Action delay must be between 0 and {GameplayRuleSettings.MaximumTimingDelayMilliseconds:N0} milliseconds.");
        }
    }
}

public sealed record GameplayActionDelaySettings(
    ActionDelayRule? ShipMovement = null,
    ActionDelayRule? PlanetMovement = null,
    ActionDelayRule? OtherAttack = null,
    ActionDelayRule? Crime = null,
    ActionDelayRule? PhotonLaunch = null,
    ActionDelayRule? PhotonWave = null,
    ActionDelayRule? ShipInterdictorPowerUp = null,
    ActionDelayRule? PlanetInterdictorPowerUp = null,
    ActionDelayRule? PortDockDepart = null,
    ActionDelayRule? PlanetLandTakeoff = null,
    ActionDelayRule? MineTransfer = null,
    ActionDelayRule? FighterTransfer = null,
    ActionDelayRule? PlanetTransporter = null,
    ActionDelayRule? ShipTransporter = null,
    ActionDelayRule? EtherProbe = null,
    ActionDelayRule? GenesisTorpedo = null)
{
    public static GameplayActionDelaySettings None { get; } = new();

    public ActionDelayRule ResolveRule(GameActionDelayKind kind) => kind switch
    {
        GameActionDelayKind.ShipMovement => ShipMovement ?? new(),
        GameActionDelayKind.PlanetMovement => PlanetMovement ?? new(),
        GameActionDelayKind.OtherAttack => OtherAttack ?? new(),
        GameActionDelayKind.Crime => Crime ?? new(),
        GameActionDelayKind.PhotonLaunch => PhotonLaunch ?? new(),
        GameActionDelayKind.PhotonWave => PhotonWave ?? new(),
        GameActionDelayKind.ShipInterdictorPowerUp => ShipInterdictorPowerUp ?? new(),
        GameActionDelayKind.PlanetInterdictorPowerUp => PlanetInterdictorPowerUp ?? new(),
        GameActionDelayKind.PortDockDepart => PortDockDepart ?? new(),
        GameActionDelayKind.PlanetLandTakeoff => PlanetLandTakeoff ?? new(),
        GameActionDelayKind.MineTransfer => MineTransfer ?? new(),
        GameActionDelayKind.FighterTransfer => FighterTransfer ?? new(),
        GameActionDelayKind.PlanetTransporter => PlanetTransporter ?? new(),
        GameActionDelayKind.ShipTransporter => ShipTransporter ?? new(),
        GameActionDelayKind.EtherProbe => EtherProbe ?? new(),
        GameActionDelayKind.GenesisTorpedo => GenesisTorpedo ?? new(),
        _ => new()
    };

    public int ResolveMilliseconds(
        GameActionDelayKind kind,
        int normalUnits = 1,
        int distance = 1) =>
        ResolveRule(kind).ResolveMilliseconds(normalUnits, distance);

    public GameplayActionDelaySettings NormalizeToSliderRange() => this with
    {
        ShipMovement = NormalizeRule(ShipMovement),
        PlanetMovement = NormalizeRule(PlanetMovement),
        OtherAttack = NormalizeRule(OtherAttack),
        Crime = NormalizeRule(Crime),
        PhotonLaunch = NormalizeRule(PhotonLaunch),
        PhotonWave = NormalizeRule(PhotonWave),
        ShipInterdictorPowerUp = NormalizeRule(ShipInterdictorPowerUp),
        PlanetInterdictorPowerUp = NormalizeRule(PlanetInterdictorPowerUp),
        PortDockDepart = NormalizeRule(PortDockDepart),
        PlanetLandTakeoff = NormalizeRule(PlanetLandTakeoff),
        MineTransfer = NormalizeRule(MineTransfer),
        FighterTransfer = NormalizeRule(FighterTransfer),
        PlanetTransporter = NormalizeRule(PlanetTransporter),
        ShipTransporter = NormalizeRule(ShipTransporter),
        EtherProbe = NormalizeRule(EtherProbe),
        GenesisTorpedo = NormalizeRule(GenesisTorpedo)
    };

    private static ActionDelayRule? NormalizeRule(ActionDelayRule? rule)
    {
        if (rule is null)
        {
            return null;
        }

        var milliseconds = rule.ResolveMilliseconds();
        return milliseconds == 0
            ? new ActionDelayRule(ActionDelayMode.None, 0)
            : new ActionDelayRule(ActionDelayMode.Constant, milliseconds);
    }

    public void Validate()
    {
        foreach (var entry in new (string Name, ActionDelayRule? Rule)[]
                 {
                     (nameof(ShipMovement), ShipMovement),
                     (nameof(PlanetMovement), PlanetMovement),
                     (nameof(OtherAttack), OtherAttack),
                     (nameof(Crime), Crime),
                     (nameof(PhotonLaunch), PhotonLaunch),
                     (nameof(PhotonWave), PhotonWave),
                     (nameof(ShipInterdictorPowerUp), ShipInterdictorPowerUp),
                     (nameof(PlanetInterdictorPowerUp), PlanetInterdictorPowerUp),
                     (nameof(PortDockDepart), PortDockDepart),
                     (nameof(PlanetLandTakeoff), PlanetLandTakeoff),
                     (nameof(MineTransfer), MineTransfer),
                     (nameof(FighterTransfer), FighterTransfer),
                     (nameof(PlanetTransporter), PlanetTransporter),
                     (nameof(ShipTransporter), ShipTransporter),
                     (nameof(EtherProbe), EtherProbe),
                     (nameof(GenesisTorpedo), GenesisTorpedo)
                 })
        {
            entry.Rule?.Validate(entry.Name);
        }
    }
}

public sealed record GameplayRuleSettings(
    int SchemaVersion,
    OpenTwVariant Variant,
    int RobFactorPercent,
    int StealFactorPercent,
    int TurnsPerDay = 250,
    int TurnAccumulationDays = 0,
    bool UnlimitedTurns = false,
    int TraderFleeThresholdPercent = 125,
    int NavigationHazardDamagePerPercent = 10,
    int PlanetShieldDefensiveOddsTimes100 = 2_000,
    int PlanetOffensiveFighterOddsTimes100 = 200,
    int PlanetDefensiveFighterOddsTimes100 = 300,
    long InitialCredits = 1_000_000,
    int InitialHolds = 20,
    long InitialFighters = 100,
    int MaximumPlanetsPerSector = 5,
    int FerrengiMovementChanceDenominator = 20,
    int AlienMovementChanceDenominator = 20,
    int FighterLockDecayMinutes = 1_440,
    int FedSpaceShipLimit = 5,
    int PortBustClearDays = 14,
    int FerrengiRegenerationPercent = 20,
    int InactiveTraderDeletionDays = 30,
    int NavigationHazardDispersionPercent = 3,
    int RadiationLifetimeDays = 14,
    bool ClosedGame = false,
    bool TournamentMode = false,
    int TournamentDaysToEnter = 0,
    TournamentLockoutMode TournamentLockoutMode = TournamentLockoutMode.None,
    int TournamentMaximumDestroyed = 1,
    DailyAccessScheduleEntry[]? AccessSchedule = null,
    PodlessCapturePolicy PodlessCaptures = PodlessCapturePolicy.Always,
    int CaptureFailPercent = 0,
    bool InvincibleFerrengal = true,
    long MaximumBankCredits = 500_000,
    int MaximumCorporationMembers = 5,
    int ExternHourLocal = 0,
    int ExternMinuteLocal = 0,
    bool MixedCorporationPenaltyEnabled = true,
    bool DeathDelayEnabled = false,
    int DeathsAllowedPerDay = 0,
    int LatencyMilliseconds = 50,
    int MoveDelayMilliseconds = 0,
    bool AlienGrudgesOverrideFederationProtection = true,
    int SectorQCannonDamageMultiplierPercent = 100,
    int AtmosphericQCannonDamageMultiplierPercent = 50,
    bool AllowMbbsMegaRobBug = false,
    int PhotonWaveDurationSeconds = 30,
    bool FedSpacePhotonsEnabled = false,
    bool PhotonsDisablePlayers = true,
    bool MultiplePhotonsEnabled = false,
    int CloakFailPercent = 3,
    int PlanetaryTradePercent = 100,
    int PortRegenerationRatePercentPerDay = 5,
    int MaximumPortRegenerationPercentPerVisit = 100,
    int PortProductionMaximum = 65_530,
    long MaximumTerraColonists = 100_000,
    TerraColonistRegenerationMode TerraColonistRegenerationMode =
        TerraColonistRegenerationMode.PercentOfMaximum,
    int TerraColonistRegenerationRate = 75,
    bool NewPlayerPlanetsEnabled = true,
    GameplayActionDelaySettings? ActionDelays = null,
    int TimeLimitMinutesPerDay = 0,
    int MinimumLoginMinutes = 0,
    int InputBandwidthBitsPerSecond = 1_048_576,
    int OutputBandwidthBitsPerSecond = 1_048_576,
    int PortReportDelayMinutes = 0,
    bool StealFromBuyPorts = true,
    int StartupAssetDropoffDeaths = 0,
    bool ShowWhosOnline = true,
    int AlienShipDepreciationPercent = 100,
    bool FilterMatureContent = false,
    bool MbbsCombatPenaltiesEnabled = false,
    int InactivityTimeoutSeconds = 300,
    bool InteractiveSubPromptsEnabled = false,
    bool AllowAliases = true,
    bool AlienSleepWhenNoPlayers = false,
    ReportUpdateMode HighScoreUpdateMode = ReportUpdateMode.OnDemand,
    HighScoreDisplayType HighScoreDisplayType = HighScoreDisplayType.Values,
    ReportUpdateMode RankingsUpdateMode = ReportUpdateMode.OnDemand,
    RankingsDisplayType RankingsDisplayType = RankingsDisplayType.ValuesAndTitles,
    LogBlackoutMode EntryLogBlackout = LogBlackoutMode.None,
    LogBlackoutMode GameLogBlackout = LogBlackoutMode.None,
    bool InternalAliensEnabled = false,
    bool InternalFerrengiEnabled = false,
    string TriCronInitialChampionName = "Kal Durak",
    int TriCronInitialHighScore = 5_000,
    long TriCronInitialJackpot = 5_000,
    bool HiddenStardock = false,
    int DefaultShipCategoryNumber = -1,
    bool? MbbsCompatibilityEnabled = null,
    string StartupAnnouncement = "",
    bool StartupAnnouncementIsAnsi = false,
    bool SectorFightersPreventAlienInterdictorHold = true,
    DateTimeOffset? GameOpeningAtUtc = null,
    int TruceDurationMinutes = 0,
    bool AllowLimpetMinesDuringTruce = true,
    PlayerPortMcicMode PlayerPortMcicMode = PlayerPortMcicMode.Fixed,
    int PlayerPortFixedBuyingMcic = -60,
    int PlayerPortFixedSellingMcic = 50,
    int PlayerPortBuyingMcicMinimum = -60,
    int PlayerPortBuyingMcicMaximum = -20,
    int PlayerPortSellingMcicMinimum = 20,
    int PlayerPortSellingMcicMaximum = 60)
{
    public const int CurrentSchemaVersion = 51;
    public const int MaximumTruceDurationMinutes = 5_256_000;
    public const int DefaultTurnsPerDay = 250;
    public const int DefaultTurnAccumulationDays = 0;
    public const int DefaultTraderFleeThresholdPercent = 125;
    public const int DefaultNavigationHazardDamagePerPercent = 10;
    public const int DefaultPlanetShieldDefensiveOddsTimes100 = 2_000;
    public const int DefaultPlanetOffensiveFighterOddsTimes100 = 200;
    public const int DefaultPlanetDefensiveFighterOddsTimes100 = 300;
    public const long DefaultInitialCredits = 1_000_000;
    public const int DefaultInitialHolds = 20;
    public const long DefaultInitialFighters = 100;
    public const int DefaultMaximumPlanetsPerSector = 5;
    public const int DefaultFerrengiMovementChanceDenominator = 20;
    public const int DefaultAlienMovementChanceDenominator = 20;
    public const int DefaultFighterLockDecayMinutes = 1_440;
    public const int DefaultFedSpaceShipLimit = 5;
    public const int DefaultPortBustClearDays = 14;
    public const int DefaultFerrengiRegenerationPercent = 20;
    public const int DefaultInactiveTraderDeletionDays = 30;
    public const int DefaultNavigationHazardDispersionPercent = 3;
    public const int DefaultRadiationLifetimeDays = 14;
    public const int DefaultTournamentDaysToEnter = 0;
    public const int DefaultTournamentMaximumDestroyed = 1;
    public const int DefaultCaptureFailPercent = 0;
    public const long DefaultMaximumBankCredits = 500_000;
    public const int DefaultMaximumCorporationMembers = 5;
    public const int DefaultExternHourLocal = 0;
    public const int DefaultExternMinuteLocal = 0;
    public const int DefaultLatencyMilliseconds = 50;
    public const int DefaultMoveDelayMilliseconds = 0;
    public const int DefaultSectorQCannonDamageMultiplierPercent = 100;
    public const int DefaultAtmosphericQCannonDamageMultiplierPercent = 50;
    public const int MbbsAtmosphericQCannonDamageMultiplierPercent = 200;
    public const int MaximumQCannonDamageMultiplierPercent = 10_000;
    public const int MaximumTimingDelayMilliseconds = 250;
    public const int MaximumTurnsPerDay = 1_000_000;
    public const long MaximumInitialCredits = 999_999_999_999_999;
    public const int MaximumPortCrimeFactorPercent = byte.MaxValue;
    public const int MaximumInitialHolds = byte.MaxValue;
    public const long MaximumInitialFighters = ushort.MaxValue;
    public const int MaximumMaximumPlanetsPerSector = 100;
    public const int DefaultPhotonWaveDurationSeconds = 30;
    public const int MaximumPhotonWaveDurationSeconds = 60;
    public const int DefaultCloakFailPercent = 3;
    public const int DefaultPlanetaryTradePercent = 100;
    public const int DefaultPortRegenerationRatePercentPerDay = 5;
    public const int DefaultMaximumPortRegenerationPercentPerVisit = 100;
    public const int DefaultPortProductionMaximum = 65_530;
    public const int MinimumPortProductionMaximum = 2_000;
    public const int MaximumPortProductionMaximum = 512_000;
    public const long DefaultMaximumTerraColonists = 100_000;
    public const long MinimumMaximumTerraColonists = 10_000;
    public const long MaximumMaximumTerraColonists = 100_000_000;
    public const int DefaultTerraColonistRegenerationRate = 75;
    public const int MaximumTerraColonistRegenerationPercentHundredths = 50_000;
    public const int MaximumTerraColonistRegenerationPerDay = 500_000_000;
    public const int DefaultTimeLimitMinutesPerDay = 0;
    public const int MaximumTimeLimitMinutesPerDay = 1_440;
    public const int DefaultMinimumLoginMinutes = 0;
    public const int MaximumMinimumLoginMinutes = 20;
    public const int DefaultDeathsAllowedPerDay = 0;
    public const int DefaultInputBandwidthBitsPerSecond = 1_048_576;
    public const int DefaultOutputBandwidthBitsPerSecond = 1_048_576;
    public const int MaximumBandwidthBitsPerSecond = 1_048_576;
    public const int DefaultPortReportDelayMinutes = 0;
    public const int MaximumPortReportDelayMinutes = 1_440;
    public const bool DefaultStealFromBuyPorts = true;
    public const int DefaultStartupAssetDropoffDeaths = 0;
    public const bool DefaultShowWhosOnline = true;
    public const int DefaultAlienShipDepreciationPercent = 100;
    public const bool DefaultFilterMatureContent = false;
    public const bool DefaultMbbsCombatPenaltiesEnabled = false;
    public const int DefaultInactivityTimeoutSeconds = 300;
    public const int MinimumInactivityTimeoutSeconds = 120;
    public const int MaximumInactivityTimeoutSeconds = 14_400;
    public const bool DefaultInteractiveSubPromptsEnabled = false;
    public const bool DefaultAllowAliases = true;
    public const bool DefaultAlienSleepWhenNoPlayers = false;
    public const bool DefaultInternalAliensEnabled = false;
    public const bool DefaultInternalFerrengiEnabled = false;
    public const bool DefaultSectorFightersPreventAlienInterdictorHold = true;
    public const bool DefaultHiddenStardock = false;
    public const string DefaultTriCronInitialChampionName = "Kal Durak";
    public const int DefaultTriCronInitialHighScore = 5_000;
    public const long DefaultTriCronInitialJackpot = 5_000;
    public const int MaximumTriCronHighScore = 9_990;
    public const int MaximumStartupAnnouncementLength = 262_144;

    [JsonIgnore]
    public GameplayActionDelaySettings EffectiveActionDelays
    {
        get
        {
            var configured = ActionDelays ?? GameplayActionDelaySettings.None;
            if (configured.ShipMovement is { Mode: not ActionDelayMode.None } ||
                MoveDelayMilliseconds <= 0)
            {
                return configured;
            }

            return configured with
            {
                ShipMovement = new ActionDelayRule(
                    ActionDelayMode.Constant,
                    MoveDelayMilliseconds)
            };
        }
    }

    public static GameplayRuleSettings Default { get; } = new(
        CurrentSchemaVersion,
        OpenTwVariant.Gold,
        RobFactorPercent: 50,
        StealFactorPercent: 70,
        DefaultTurnsPerDay,
        DefaultTurnAccumulationDays,
        UnlimitedTurns: false,
        DefaultTraderFleeThresholdPercent,
        DefaultNavigationHazardDamagePerPercent,
        DefaultPlanetShieldDefensiveOddsTimes100,
        DefaultPlanetOffensiveFighterOddsTimes100,
        DefaultPlanetDefensiveFighterOddsTimes100,
        DefaultInitialCredits,
        DefaultInitialHolds,
        DefaultInitialFighters,
        DefaultMaximumPlanetsPerSector,
        DefaultFerrengiMovementChanceDenominator,
        DefaultAlienMovementChanceDenominator,
        DefaultFighterLockDecayMinutes,
        DefaultFedSpaceShipLimit,
        DefaultPortBustClearDays,
        DefaultFerrengiRegenerationPercent,
        DefaultInactiveTraderDeletionDays,
        DefaultNavigationHazardDispersionPercent,
        DefaultRadiationLifetimeDays,
        ClosedGame: false,
        TournamentMode: false,
        TournamentDaysToEnter: DefaultTournamentDaysToEnter,
        TournamentLockoutMode: TournamentLockoutMode.None,
        TournamentMaximumDestroyed: DefaultTournamentMaximumDestroyed,
        AccessSchedule: GameAccessSchedule.Default,
        PodlessCaptures: PodlessCapturePolicy.Always,
        CaptureFailPercent: DefaultCaptureFailPercent,
        MaximumBankCredits: DefaultMaximumBankCredits,
        MaximumCorporationMembers: DefaultMaximumCorporationMembers,
        ExternHourLocal: DefaultExternHourLocal,
        ExternMinuteLocal: DefaultExternMinuteLocal,
        MixedCorporationPenaltyEnabled: true,
        DeathDelayEnabled: false,
        DeathsAllowedPerDay: DefaultDeathsAllowedPerDay,
        LatencyMilliseconds: DefaultLatencyMilliseconds,
        MoveDelayMilliseconds: DefaultMoveDelayMilliseconds,
        AlienGrudgesOverrideFederationProtection: true,
        SectorQCannonDamageMultiplierPercent:
            DefaultSectorQCannonDamageMultiplierPercent,
        AtmosphericQCannonDamageMultiplierPercent:
            DefaultAtmosphericQCannonDamageMultiplierPercent);

    [JsonIgnore]
    public double RobFactor => RobFactorPercent / 100d;

    [JsonIgnore]
    public double StealFactor => StealFactorPercent / 100d;

    [JsonIgnore]
    public int MaximumBankedTurns => checked(TurnsPerDay * (TurnAccumulationDays + 1));

    [JsonIgnore]
    public double PlanetShieldDefensiveOdds => PlanetShieldDefensiveOddsTimes100 / 100d;

    [JsonIgnore]
    public double PlanetOffensiveFighterOdds => PlanetOffensiveFighterOddsTimes100 / 100d;

    [JsonIgnore]
    public double PlanetDefensiveFighterOdds => PlanetDefensiveFighterOddsTimes100 / 100d;

    [JsonIgnore]
    public long TerraColonistRegenerationPerDay => TerraColonistRegenerationMode switch
    {
        TerraColonistRegenerationMode.PercentOfMaximum => decimal.ToInt64(decimal.Round(
            MaximumTerraColonists * (decimal)TerraColonistRegenerationRate / 10_000m,
            0,
            MidpointRounding.AwayFromZero)),
        TerraColonistRegenerationMode.FixedColonistsPerDay =>
            TerraColonistRegenerationRate,
        _ => throw new ArgumentOutOfRangeException(nameof(TerraColonistRegenerationMode))
    };

    public GameplayRuleSettings UpgradeToCurrent()
    {
        var upgraded = SchemaVersion switch
        {
            1 => this with
            {
                SchemaVersion = 2,
                TurnsPerDay = DefaultTurnsPerDay,
                TurnAccumulationDays = DefaultTurnAccumulationDays,
                UnlimitedTurns = false
            },
            2 => this with
            {
                SchemaVersion = 3,
                TraderFleeThresholdPercent = DefaultTraderFleeThresholdPercent,
                NavigationHazardDamagePerPercent =
                    DefaultNavigationHazardDamagePerPercent,
                PlanetShieldDefensiveOddsTimes100 =
                    DefaultPlanetShieldDefensiveOddsTimes100,
                PlanetOffensiveFighterOddsTimes100 =
                    DefaultPlanetOffensiveFighterOddsTimes100,
                PlanetDefensiveFighterOddsTimes100 =
                    DefaultPlanetDefensiveFighterOddsTimes100
            },
            3 => this with
            {
                SchemaVersion = 4,
                InitialCredits = DefaultInitialCredits,
                InitialHolds = DefaultInitialHolds,
                InitialFighters = DefaultInitialFighters
            },
            4 => this with
            {
                SchemaVersion = 5,
                MaximumPlanetsPerSector = DefaultMaximumPlanetsPerSector
            },
            5 => this with
            {
                SchemaVersion = 6,
                FerrengiMovementChanceDenominator =
                    DefaultFerrengiMovementChanceDenominator,
                AlienMovementChanceDenominator =
                    DefaultAlienMovementChanceDenominator
            },
            6 => this with
            {
                SchemaVersion = 7,
                FighterLockDecayMinutes = DefaultFighterLockDecayMinutes
            },
            7 => this with
            {
                SchemaVersion = 8,
                FedSpaceShipLimit = DefaultFedSpaceShipLimit
            },
            8 => this with
            {
                SchemaVersion = 9,
                PortBustClearDays = DefaultPortBustClearDays
            },
            9 => this with
            {
                SchemaVersion = 10,
                FerrengiRegenerationPercent = DefaultFerrengiRegenerationPercent
            },
            10 => this with
            {
                SchemaVersion = 11,
                InactiveTraderDeletionDays = DefaultInactiveTraderDeletionDays
            },
            11 => this with
            {
                SchemaVersion = 12,
                NavigationHazardDispersionPercent =
                    DefaultNavigationHazardDispersionPercent,
                RadiationLifetimeDays = DefaultRadiationLifetimeDays
            },
            12 => this with
            {
                SchemaVersion = 13,
                ClosedGame = false,
                TournamentMode = false,
                TournamentDaysToEnter = DefaultTournamentDaysToEnter
            },
            13 => this with
            {
                SchemaVersion = 14,
                TournamentLockoutMode = TournamentLockoutMode.None,
                TournamentMaximumDestroyed = DefaultTournamentMaximumDestroyed
            },
            14 => this with
            {
                SchemaVersion = 15,
                AccessSchedule = GameAccessSchedule.Default
            },
            15 => this with
            {
                SchemaVersion = 16,
                PodlessCaptures = PodlessCapturePolicy.Always,
                CaptureFailPercent = DefaultCaptureFailPercent
            },
            16 => this with
            {
                SchemaVersion = 17,
                InvincibleFerrengal = true
            },
            17 => this with
            {
                SchemaVersion = 18,
                MaximumCorporationMembers = DefaultMaximumCorporationMembers
            },
            18 => this with
            {
                SchemaVersion = 19,
                ExternHourLocal = DefaultExternHourLocal,
                ExternMinuteLocal = DefaultExternMinuteLocal,
                MixedCorporationPenaltyEnabled = true
            },
            19 => this with
            {
                SchemaVersion = 20,
                DeathDelayEnabled = false,
                DeathsAllowedPerDay = DefaultDeathsAllowedPerDay
            },
            20 => this with
            {
                SchemaVersion = 21,
                LatencyMilliseconds = DefaultLatencyMilliseconds,
                MoveDelayMilliseconds = DefaultMoveDelayMilliseconds
            },
            21 => this with
            {
                SchemaVersion = 22,
                AlienGrudgesOverrideFederationProtection = true
            },
            22 => this with
            {
                SchemaVersion = 23,
                SectorQCannonDamageMultiplierPercent =
                    DefaultSectorQCannonDamageMultiplierPercent,
                AtmosphericQCannonDamageMultiplierPercent = Variant == OpenTwVariant.Mbbs
                    ? MbbsAtmosphericQCannonDamageMultiplierPercent
                    : DefaultAtmosphericQCannonDamageMultiplierPercent
            },
            23 => this with
            {
                SchemaVersion = 24,
                AllowMbbsMegaRobBug = false
            },
            24 => this with
            {
                SchemaVersion = 25,
                PhotonWaveDurationSeconds = DefaultPhotonWaveDurationSeconds,
                FedSpacePhotonsEnabled = false,
                PhotonsDisablePlayers = true,
                MultiplePhotonsEnabled = false
            },
            25 => this with
            {
                SchemaVersion = 26,
                CloakFailPercent = DefaultCloakFailPercent
            },
            26 => this with
            {
                SchemaVersion = 27,
                PlanetaryTradePercent = DefaultPlanetaryTradePercent
            },
            27 => this with
            {
                SchemaVersion = 28,
                PortRegenerationRatePercentPerDay =
                    DefaultPortRegenerationRatePercentPerDay,
                MaximumPortRegenerationPercentPerVisit =
                    DefaultMaximumPortRegenerationPercentPerVisit
            },
            28 => this with
            {
                SchemaVersion = 29,
                PortProductionMaximum = DefaultPortProductionMaximum
            },
            29 => this with
            {
                SchemaVersion = 30,
                MaximumTerraColonists = DefaultMaximumTerraColonists,
                TerraColonistRegenerationMode =
                    TerraColonistRegenerationMode.PercentOfMaximum,
                TerraColonistRegenerationRate = DefaultTerraColonistRegenerationRate,
                NewPlayerPlanetsEnabled = true
            },
            30 => this with
            {
                SchemaVersion = 31,
                ActionDelays = MoveDelayMilliseconds > 0
                    ? GameplayActionDelaySettings.None with
                    {
                        ShipMovement = new ActionDelayRule(
                            ActionDelayMode.Constant,
                            MoveDelayMilliseconds)
                    }
                    : GameplayActionDelaySettings.None,
                TimeLimitMinutesPerDay = DefaultTimeLimitMinutesPerDay,
                InputBandwidthBitsPerSecond = DefaultInputBandwidthBitsPerSecond,
                OutputBandwidthBitsPerSecond = DefaultOutputBandwidthBitsPerSecond
            },
            31 => this with
            {
                SchemaVersion = 32,
                MinimumLoginMinutes = DefaultMinimumLoginMinutes
            },
            32 => this with
            {
                SchemaVersion = 33,
                PortReportDelayMinutes = DefaultPortReportDelayMinutes
            },
            33 => this with
            {
                SchemaVersion = 34,
                StealFromBuyPorts = DefaultStealFromBuyPorts
            },
            34 => this with
            {
                SchemaVersion = 35,
                StartupAssetDropoffDeaths = DefaultStartupAssetDropoffDeaths
            },
            35 => this with
            {
                SchemaVersion = 36,
                ShowWhosOnline = DefaultShowWhosOnline
            },
            36 => this with
            {
                SchemaVersion = 37,
                AlienShipDepreciationPercent = DefaultAlienShipDepreciationPercent
            },
            37 => this with
            {
                SchemaVersion = 38,
                FilterMatureContent = DefaultFilterMatureContent
            },
            38 => this with
            {
                SchemaVersion = 39,
                MbbsCombatPenaltiesEnabled = DefaultMbbsCombatPenaltiesEnabled
            },
            39 => this with
            {
                SchemaVersion = 40,
                InactivityTimeoutSeconds = DefaultInactivityTimeoutSeconds,
                InteractiveSubPromptsEnabled = DefaultInteractiveSubPromptsEnabled,
                AllowAliases = DefaultAllowAliases,
                AlienSleepWhenNoPlayers = DefaultAlienSleepWhenNoPlayers,
                HighScoreUpdateMode = ReportUpdateMode.OnDemand,
                HighScoreDisplayType = HighScoreDisplayType.Values,
                RankingsUpdateMode = ReportUpdateMode.OnDemand,
                RankingsDisplayType = RankingsDisplayType.ValuesAndTitles,
                EntryLogBlackout = LogBlackoutMode.None,
                GameLogBlackout = LogBlackoutMode.None
            },
            40 => this with
            {
                SchemaVersion = 41,
                TriCronInitialChampionName = DefaultTriCronInitialChampionName,
                TriCronInitialHighScore = DefaultTriCronInitialHighScore,
                TriCronInitialJackpot = DefaultTriCronInitialJackpot
            },
            41 => this with
            {
                SchemaVersion = 42,
                InternalFerrengiEnabled = DefaultInternalFerrengiEnabled
            },
            42 => this with
            {
                SchemaVersion = 43,
                InternalAliensEnabled = DefaultInternalAliensEnabled
            },
            43 => this with
            {
                SchemaVersion = 44,
                HiddenStardock = DefaultHiddenStardock
            },
            44 => this with { SchemaVersion = 45 },
            45 => this with
            {
                SchemaVersion = 46,
                StartupAnnouncement = string.Empty,
                StartupAnnouncementIsAnsi = false
            },
            46 => this with
            {
                SchemaVersion = 47,
                SectorFightersPreventAlienInterdictorHold =
                    DefaultSectorFightersPreventAlienInterdictorHold
            },
            47 => this with
            {
                SchemaVersion = 48,
                LatencyMilliseconds = Math.Clamp(
                    LatencyMilliseconds,
                    0,
                    MaximumTimingDelayMilliseconds),
                MoveDelayMilliseconds = Math.Clamp(
                    MoveDelayMilliseconds,
                    0,
                    MaximumTimingDelayMilliseconds),
                ActionDelays = (ActionDelays ?? GameplayActionDelaySettings.None)
                    .NormalizeToSliderRange()
            },
            48 => this with
            {
                SchemaVersion = 49,
                PortProductionMaximum = Math.Clamp(
                    PortProductionMaximum,
                    MinimumPortProductionMaximum,
                    MaximumPortProductionMaximum)
            },
            49 => this with { SchemaVersion = 50 },
            50 => this with { SchemaVersion = 51 },
            CurrentSchemaVersion => this,
            _ => throw new ArgumentOutOfRangeException(
                nameof(SchemaVersion),
                SchemaVersion,
                $"Gameplay rules schema must be 1 through {CurrentSchemaVersion}.")
        };
        return upgraded.SchemaVersion == CurrentSchemaVersion
            ? ValidateAndReturn(upgraded)
            : upgraded.UpgradeToCurrent();
    }

    public void Validate()
    {
        if (!Enum.IsDefined(PlayerPortMcicMode))
            throw new ArgumentOutOfRangeException(nameof(PlayerPortMcicMode));
        ValidateRange(PlayerPortFixedBuyingMcic, -128, -1, nameof(PlayerPortFixedBuyingMcic), "Player-built buying MCIC must be between -128 and -1.");
        ValidateRange(PlayerPortFixedSellingMcic, 1, 127, nameof(PlayerPortFixedSellingMcic), "Player-built selling MCIC must be between 1 and 127.");
        ValidateRange(PlayerPortBuyingMcicMinimum, -128, -1, nameof(PlayerPortBuyingMcicMinimum), "Player-built buying MCIC minimum must be between -128 and -1.");
        ValidateRange(PlayerPortBuyingMcicMaximum, -128, -1, nameof(PlayerPortBuyingMcicMaximum), "Player-built buying MCIC maximum must be between -128 and -1.");
        ValidateRange(PlayerPortSellingMcicMinimum, 1, 127, nameof(PlayerPortSellingMcicMinimum), "Player-built selling MCIC minimum must be between 1 and 127.");
        ValidateRange(PlayerPortSellingMcicMaximum, 1, 127, nameof(PlayerPortSellingMcicMaximum), "Player-built selling MCIC maximum must be between 1 and 127.");
        if (PlayerPortBuyingMcicMinimum > PlayerPortBuyingMcicMaximum)
            throw new ArgumentException("Player-built buying MCIC minimum must not exceed its maximum.", nameof(PlayerPortBuyingMcicMinimum));
        if (PlayerPortSellingMcicMinimum > PlayerPortSellingMcicMaximum)
            throw new ArgumentException("Player-built selling MCIC minimum must not exceed its maximum.", nameof(PlayerPortSellingMcicMinimum));
        ValidateRange(TruceDurationMinutes, 0, MaximumTruceDurationMinutes,
            nameof(TruceDurationMinutes), "Truce duration must be between 0 and 3,650 days.");
        if (TruceDurationMinutes > 0 && GameOpeningAtUtc is null)
            throw new ArgumentException("A truce game requires an opening date and time.");
        if (GameOpeningAtUtc is { } opening &&
            opening > DateTimeOffset.MaxValue.AddMinutes(-TruceDurationMinutes))
            throw new ArgumentException("The truce end date is outside the supported date range.");
        if (StartupAnnouncement is null)
        {
            throw new ArgumentNullException(nameof(StartupAnnouncement));
        }

        if (StartupAnnouncement.Length > MaximumStartupAnnouncementLength)
        {
            throw new ArgumentOutOfRangeException(
                nameof(StartupAnnouncement),
                $"Startup announcement cannot exceed {MaximumStartupAnnouncementLength:N0} characters.");
        }

        if (DefaultShipCategoryNumber < -1)
        {
            throw new ArgumentOutOfRangeException(nameof(DefaultShipCategoryNumber),
                "Default ship class must be a catalog category number, or -1 for legacy defaults.");
        }

        if (SchemaVersion != CurrentSchemaVersion)
        {
            throw new ArgumentOutOfRangeException(
                nameof(SchemaVersion),
                SchemaVersion,
                $"Gameplay rules schema must be {CurrentSchemaVersion}.");
        }

        if (!Enum.IsDefined(Variant))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Variant),
                Variant,
                "Gameplay variant is not supported.");
        }

        ValidateFactor(RobFactorPercent, nameof(RobFactorPercent));
        ValidateFactor(StealFactorPercent, nameof(StealFactorPercent));
        ValidateRange(
            SectorQCannonDamageMultiplierPercent,
            0,
            MaximumQCannonDamageMultiplierPercent,
            nameof(SectorQCannonDamageMultiplierPercent),
            $"Sector Q-cannon damage multiplier must be between 0 and {MaximumQCannonDamageMultiplierPercent:N0} percent.");
        ValidateRange(
            AtmosphericQCannonDamageMultiplierPercent,
            0,
            MaximumQCannonDamageMultiplierPercent,
            nameof(AtmosphericQCannonDamageMultiplierPercent),
            $"Atmospheric Q-cannon damage multiplier must be between 0 and {MaximumQCannonDamageMultiplierPercent:N0} percent.");
        ValidateRange(
            PhotonWaveDurationSeconds,
            0,
            MaximumPhotonWaveDurationSeconds,
            nameof(PhotonWaveDurationSeconds),
            $"Photon wave duration must be between 0 and {MaximumPhotonWaveDurationSeconds} seconds.");
        ValidateRange(
            CloakFailPercent,
            0,
            100,
            nameof(CloakFailPercent),
            "Cloaking-device failure percentage must be between 0 and 100.");
        ValidateRange(
            PlanetaryTradePercent,
            0,
            100,
            nameof(PlanetaryTradePercent),
            "Planetary trade percentage must be between 0 and 100.");
        ValidateRange(
            PortRegenerationRatePercentPerDay,
            0,
            int.MaxValue,
            nameof(PortRegenerationRatePercentPerDay),
            "Port regeneration rate must be zero or greater.");
        ValidateRange(
            MaximumPortRegenerationPercentPerVisit,
            0,
            int.MaxValue,
            nameof(MaximumPortRegenerationPercentPerVisit),
            "Maximum port regeneration per visit must be zero or greater.");
        ValidateRange(
            PortProductionMaximum,
            MinimumPortProductionMaximum,
            MaximumPortProductionMaximum,
            nameof(PortProductionMaximum),
            $"Port production maximum must be between {MinimumPortProductionMaximum:N0} and {MaximumPortProductionMaximum:N0}.");
        ValidateRange(
            MaximumTerraColonists,
            MinimumMaximumTerraColonists,
            MaximumMaximumTerraColonists,
            nameof(MaximumTerraColonists),
            $"Maximum Terra colonists must be between {MinimumMaximumTerraColonists:N0} and {MaximumMaximumTerraColonists:N0}.");
        if (!Enum.IsDefined(TerraColonistRegenerationMode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(TerraColonistRegenerationMode),
                TerraColonistRegenerationMode,
                "Terra colonist regeneration mode is not supported.");
        }

        var maximumTerraRegenerationRate = TerraColonistRegenerationMode ==
            TerraColonistRegenerationMode.PercentOfMaximum
                ? MaximumTerraColonistRegenerationPercentHundredths
                : MaximumTerraColonistRegenerationPerDay;
        ValidateRange(
            TerraColonistRegenerationRate,
            0,
            maximumTerraRegenerationRate,
            nameof(TerraColonistRegenerationRate),
            $"Terra colonist regeneration rate must be between 0 and {maximumTerraRegenerationRate:N0} for {TerraColonistRegenerationMode} mode.");

        if (TurnsPerDay is < 1 or > MaximumTurnsPerDay)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TurnsPerDay),
                TurnsPerDay,
                $"Turns per day must be between 1 and {MaximumTurnsPerDay:N0}.");
        }

        if (TurnAccumulationDays is < 0 or > 30)
        {
            throw new ArgumentOutOfRangeException(
                nameof(TurnAccumulationDays),
                TurnAccumulationDays,
                "Turn accumulation days must be between 0 and 30.");
        }

        _ = MaximumBankedTurns;

        ValidateRange(
            TraderFleeThresholdPercent,
            1,
            1_000,
            nameof(TraderFleeThresholdPercent),
            "Trader flee threshold must be between 1 and 1,000 percent.");
        ValidateRange(
            NavigationHazardDamagePerPercent,
            0,
            1_000,
            nameof(NavigationHazardDamagePerPercent),
            "Navigation hazard damage must be between 0 and 1,000 per percent.");
        ValidateRange(
            PlanetShieldDefensiveOddsTimes100,
            1,
            100_000,
            nameof(PlanetShieldDefensiveOddsTimes100),
            "Planet shield defensive odds must be between 0.01 and 1,000.");
        ValidateRange(
            PlanetOffensiveFighterOddsTimes100,
            1,
            100_000,
            nameof(PlanetOffensiveFighterOddsTimes100),
            "Planet offensive fighter odds must be between 0.01 and 1,000.");
        ValidateRange(
            PlanetDefensiveFighterOddsTimes100,
            1,
            100_000,
            nameof(PlanetDefensiveFighterOddsTimes100),
            "Planet defensive fighter odds must be between 0.01 and 1,000.");
        ValidateRange(
            InitialCredits,
            0,
            MaximumInitialCredits,
            nameof(InitialCredits),
            $"Initial credits must be between 0 and {MaximumInitialCredits:N0}.");
        ValidateRange(
            InitialHolds,
            1,
            MaximumInitialHolds,
            nameof(InitialHolds),
            $"Initial holds must be between 1 and {MaximumInitialHolds:N0}.");
        ValidateRange(
            InitialFighters,
            0,
            MaximumInitialFighters,
            nameof(InitialFighters),
            $"Initial fighters must be between 0 and {MaximumInitialFighters:N0}.");
        ValidateRange(
            MaximumPlanetsPerSector,
            1,
            MaximumMaximumPlanetsPerSector,
            nameof(MaximumPlanetsPerSector),
            $"Maximum planets per sector must be between 1 and {MaximumMaximumPlanetsPerSector:N0}.");
        ValidateRange(
            FerrengiMovementChanceDenominator,
            2,
            byte.MaxValue,
            nameof(FerrengiMovementChanceDenominator),
            "Ferrengi movement chance must be a 1-in-N denominator between 2 and 255.");
        ValidateRange(
            AlienMovementChanceDenominator,
            2,
            byte.MaxValue,
            nameof(AlienMovementChanceDenominator),
            "Alien movement chance must be a 1-in-N denominator between 2 and 255.");
        ValidateRange(
            FighterLockDecayMinutes,
            -1,
            1_440,
            nameof(FighterLockDecayMinutes),
            "Fighter lock decay must be disabled (-1) or between 0 and 1,440 minutes.");
        ValidateRange(
            FedSpaceShipLimit,
            0,
            byte.MaxValue,
            nameof(FedSpaceShipLimit),
            "FedSpace ship limit must be between 0 and 255.");
        ValidateRange(
            ExternHourLocal,
            0,
            23,
            nameof(ExternHourLocal),
            "Extern hour must be between 0 and 23.");
        ValidateRange(
            ExternMinuteLocal,
            0,
            59,
            nameof(ExternMinuteLocal),
            "Extern minute must be between 0 and 59.");
        ValidateRange(
            DeathsAllowedPerDay,
            0,
            byte.MaxValue,
            nameof(DeathsAllowedPerDay),
            "Deaths allowed per day must be between 0 and 255.");
        ValidateRange(
            StartupAssetDropoffDeaths,
            0,
            100,
            nameof(StartupAssetDropoffDeaths),
            "Startup asset dropoff deaths must be disabled (0) or between 1 and 100.");
        ValidateRange(
            AlienShipDepreciationPercent,
            0,
            200,
            nameof(AlienShipDepreciationPercent),
            "Alien ship depreciation percentage must be between 0 and 200.");
        ValidateRange(
            LatencyMilliseconds,
            0,
            MaximumTimingDelayMilliseconds,
            nameof(LatencyMilliseconds),
            $"Latency must be between 0 and {MaximumTimingDelayMilliseconds:N0} milliseconds.");
        ValidateRange(
            MoveDelayMilliseconds,
            0,
            MaximumTimingDelayMilliseconds,
            nameof(MoveDelayMilliseconds),
            $"Move delay must be between 0 and {MaximumTimingDelayMilliseconds:N0} milliseconds.");
        (ActionDelays ?? GameplayActionDelaySettings.None).Validate();
        ValidateRange(
            TimeLimitMinutesPerDay,
            0,
            MaximumTimeLimitMinutesPerDay,
            nameof(TimeLimitMinutesPerDay),
            $"Daily time limit must be unlimited (0) or between 1 and {MaximumTimeLimitMinutesPerDay:N0} minutes.");
        ValidateRange(
            MinimumLoginMinutes,
            0,
            MaximumMinimumLoginMinutes,
            nameof(MinimumLoginMinutes),
            $"Minimum login time must be disabled (0) or between 1 and {MaximumMinimumLoginMinutes} minutes.");
        ValidateRange(
            InputBandwidthBitsPerSecond,
            300,
            MaximumBandwidthBitsPerSecond,
            nameof(InputBandwidthBitsPerSecond),
            $"Input bandwidth must be between 300 and {MaximumBandwidthBitsPerSecond:N0} bits per second.");
        ValidateRange(
            OutputBandwidthBitsPerSecond,
            300,
            MaximumBandwidthBitsPerSecond,
            nameof(OutputBandwidthBitsPerSecond),
            $"Output bandwidth must be between 300 and {MaximumBandwidthBitsPerSecond:N0} bits per second.");
        ValidateRange(
            PortReportDelayMinutes,
            0,
            MaximumPortReportDelayMinutes,
            nameof(PortReportDelayMinutes),
            $"Port report delay must be between 0 and {MaximumPortReportDelayMinutes:N0} minutes.");
        ValidateRange(
            PortBustClearDays,
            1,
            byte.MaxValue,
            nameof(PortBustClearDays),
            "Port bust clear days must be between 1 and 255.");
        ValidateRange(
            FerrengiRegenerationPercent,
            0,
            100,
            nameof(FerrengiRegenerationPercent),
            "Ferrengi regeneration percentage must be between 0 and 100.");
        ValidateRange(
            InactiveTraderDeletionDays,
            1,
            byte.MaxValue,
            nameof(InactiveTraderDeletionDays),
            "Inactive trader deletion days must be between 1 and 255.");
        ValidateRange(
            InactivityTimeoutSeconds,
            MinimumInactivityTimeoutSeconds,
            MaximumInactivityTimeoutSeconds,
            nameof(InactivityTimeoutSeconds),
            $"Inactivity timeout must be between {MinimumInactivityTimeoutSeconds:N0} and {MaximumInactivityTimeoutSeconds:N0} seconds.");
        ValidateRange(
            NavigationHazardDispersionPercent,
            0,
            100,
            nameof(NavigationHazardDispersionPercent),
            "Navigation hazard dispersion percentage must be between 0 and 100.");
        ValidateRange(
            RadiationLifetimeDays,
            1,
            byte.MaxValue,
            nameof(RadiationLifetimeDays),
            "Radiation lifetime must be between 1 and 255 days.");
        ValidateRange(
            TournamentDaysToEnter,
            0,
            ushort.MaxValue,
            nameof(TournamentDaysToEnter),
            "Tournament entry days must be between 0 and 65,535.");

        if (!Enum.IsDefined(TournamentLockoutMode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(TournamentLockoutMode),
                TournamentLockoutMode,
                "Tournament lockout mode is not supported.");
        }

        if (!Enum.IsDefined(PodlessCaptures))
        {
            throw new ArgumentOutOfRangeException(
                nameof(PodlessCaptures),
                PodlessCaptures,
                "Podless capture policy is not supported.");
        }

        if (!Enum.IsDefined(HighScoreUpdateMode))
        {
            throw new ArgumentOutOfRangeException(nameof(HighScoreUpdateMode));
        }

        if (!Enum.IsDefined(HighScoreDisplayType))
        {
            throw new ArgumentOutOfRangeException(nameof(HighScoreDisplayType));
        }

        if (!Enum.IsDefined(RankingsUpdateMode))
        {
            throw new ArgumentOutOfRangeException(nameof(RankingsUpdateMode));
        }

        if (!Enum.IsDefined(RankingsDisplayType))
        {
            throw new ArgumentOutOfRangeException(nameof(RankingsDisplayType));
        }

        if (!Enum.IsDefined(EntryLogBlackout))
        {
            throw new ArgumentOutOfRangeException(nameof(EntryLogBlackout));
        }

        if (!Enum.IsDefined(GameLogBlackout))
        {
            throw new ArgumentOutOfRangeException(nameof(GameLogBlackout));
        }

        ValidateRange(
            CaptureFailPercent,
            0,
            100,
            nameof(CaptureFailPercent),
            "Capture failure percentage must be between 0 and 100.");
        ValidateRange(
            MaximumBankCredits,
            0,
            MaximumInitialCredits,
            nameof(MaximumBankCredits),
            $"Maximum bank credits must be between 0 and {MaximumInitialCredits:N0}.");
        ValidateRange(
            MaximumCorporationMembers,
            0,
            byte.MaxValue,
            nameof(MaximumCorporationMembers),
            "Maximum corporation members must be between 0 and 255.");

        if (TournamentLockoutMode == TournamentLockoutMode.None)
        {
            ValidateRange(
                TournamentMaximumDestroyed,
                0,
                byte.MaxValue,
                nameof(TournamentMaximumDestroyed),
                "Tournament maximum destructions must be between 0 and 255 when lockout is disabled.");
        }
        else
        {
            ValidateRange(
                TournamentMaximumDestroyed,
                1,
                byte.MaxValue,
                nameof(TournamentMaximumDestroyed),
                "Tournament maximum destructions must be between 1 and 255 when lockout is enabled.");
        }

        GameAccessSchedule.Validate(AccessSchedule ?? GameAccessSchedule.Default);

        if (string.IsNullOrWhiteSpace(TriCronInitialChampionName) ||
            TriCronInitialChampionName.Length > 45 ||
            TriCronInitialChampionName.Any(char.IsControl))
        {
            throw new ArgumentException(
                "Tri-Cron champion name must contain 1 to 45 printable characters.",
                nameof(TriCronInitialChampionName));
        }
        ValidateRange(
            TriCronInitialHighScore,
            1,
            MaximumTriCronHighScore,
            nameof(TriCronInitialHighScore),
            $"Tri-Cron high score must be between 1 and {MaximumTriCronHighScore:N0}.");
        ValidateRange(
            TriCronInitialJackpot,
            0,
            MaximumInitialCredits,
            nameof(TriCronInitialJackpot),
            $"Tri-Cron jackpot must be between 0 and {MaximumInitialCredits:N0} credits.");
    }

    private static void ValidateFactor(int value, string parameterName)
    {
        if (value is < 1 or > MaximumPortCrimeFactorPercent)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                value,
                $"Port crime factors must be between 1 and {MaximumPortCrimeFactorPercent} percent.");
        }
    }

    private static GameplayRuleSettings ValidateAndReturn(GameplayRuleSettings settings)
    {
        settings.Validate();
        return settings;
    }

    private static void ValidateRange(
        int value,
        int minimum,
        int maximum,
        string parameterName,
        string message)
    {
        if (value < minimum || value > maximum)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, message);
        }
    }

    private static void ValidateRange(
        long value,
        long minimum,
        long maximum,
        string parameterName,
        string message)
    {
        if (value < minimum || value > maximum)
        {
            throw new ArgumentOutOfRangeException(parameterName, value, message);
        }
    }
}

public sealed record GameplayRuleOverrides(
    OpenTwVariant? Variant = null,
    int? RobFactorPercent = null,
    int? StealFactorPercent = null,
    int? TurnsPerDay = null,
    int? TurnAccumulationDays = null,
    bool? UnlimitedTurns = null,
    int? TraderFleeThresholdPercent = null,
    int? NavigationHazardDamagePerPercent = null,
    int? PlanetShieldDefensiveOddsTimes100 = null,
    int? PlanetOffensiveFighterOddsTimes100 = null,
    int? PlanetDefensiveFighterOddsTimes100 = null,
    long? InitialCredits = null,
    int? InitialHolds = null,
    long? InitialFighters = null,
    int? MaximumPlanetsPerSector = null,
    int? FerrengiMovementChanceDenominator = null,
    int? AlienMovementChanceDenominator = null,
    int? FighterLockDecayMinutes = null,
    int? FedSpaceShipLimit = null,
    int? PortBustClearDays = null,
    int? FerrengiRegenerationPercent = null,
    int? InactiveTraderDeletionDays = null,
    int? NavigationHazardDispersionPercent = null,
    int? RadiationLifetimeDays = null,
    bool? ClosedGame = null,
    bool? TournamentMode = null,
    int? TournamentDaysToEnter = null,
    TournamentLockoutMode? TournamentLockoutMode = null,
    int? TournamentMaximumDestroyed = null,
    DailyAccessScheduleEntry[]? AccessSchedule = null,
    PodlessCapturePolicy? PodlessCaptures = null,
    int? CaptureFailPercent = null,
    bool? InvincibleFerrengal = null,
    long? MaximumBankCredits = null,
    int? MaximumCorporationMembers = null,
    int? ExternHourLocal = null,
    int? ExternMinuteLocal = null,
    bool? MixedCorporationPenaltyEnabled = null,
    bool? DeathDelayEnabled = null,
    int? DeathsAllowedPerDay = null,
    int? LatencyMilliseconds = null,
    int? MoveDelayMilliseconds = null,
    bool? AlienGrudgesOverrideFederationProtection = null,
    int? SectorQCannonDamageMultiplierPercent = null,
    int? AtmosphericQCannonDamageMultiplierPercent = null,
    bool? AllowMbbsMegaRobBug = null,
    int? PhotonWaveDurationSeconds = null,
    bool? FedSpacePhotonsEnabled = null,
    bool? PhotonsDisablePlayers = null,
    bool? MultiplePhotonsEnabled = null,
    int? CloakFailPercent = null,
    int? PlanetaryTradePercent = null,
    int? PortRegenerationRatePercentPerDay = null,
    int? MaximumPortRegenerationPercentPerVisit = null,
    int? PortProductionMaximum = null,
    long? MaximumTerraColonists = null,
    TerraColonistRegenerationMode? TerraColonistRegenerationMode = null,
    int? TerraColonistRegenerationRate = null,
    bool? NewPlayerPlanetsEnabled = null,
    int? PortReportDelayMinutes = null,
    bool? StealFromBuyPorts = null,
    int? StartupAssetDropoffDeaths = null,
    bool? ShowWhosOnline = null,
    int? AlienShipDepreciationPercent = null,
    bool? FilterMatureContent = null,
    bool? MbbsCombatPenaltiesEnabled = null,
    int? InactivityTimeoutSeconds = null,
    bool? InteractiveSubPromptsEnabled = null,
    bool? AllowAliases = null,
    bool? AlienSleepWhenNoPlayers = null,
    ReportUpdateMode? HighScoreUpdateMode = null,
    HighScoreDisplayType? HighScoreDisplayType = null,
    ReportUpdateMode? RankingsUpdateMode = null,
    RankingsDisplayType? RankingsDisplayType = null,
    LogBlackoutMode? EntryLogBlackout = null,
    LogBlackoutMode? GameLogBlackout = null,
    bool? InternalAliensEnabled = null,
    bool? InternalFerrengiEnabled = null,
    string? TriCronInitialChampionName = null,
    int? TriCronInitialHighScore = null,
    long? TriCronInitialJackpot = null,
    bool? HiddenStardock = null,
    int? DefaultShipCategoryNumber = null,
    bool? SectorFightersPreventAlienInterdictorHold = null,
    PlayerPortMcicMode? PlayerPortMcicMode = null,
    int? PlayerPortFixedBuyingMcic = null,
    int? PlayerPortFixedSellingMcic = null,
    int? PlayerPortBuyingMcicMinimum = null,
    int? PlayerPortBuyingMcicMaximum = null,
    int? PlayerPortSellingMcicMinimum = null,
    int? PlayerPortSellingMcicMaximum = null)
{
    [JsonIgnore]
    public bool HasValues =>
        Variant is not null ||
        RobFactorPercent is not null ||
        StealFactorPercent is not null ||
        TurnsPerDay is not null ||
        TurnAccumulationDays is not null ||
        UnlimitedTurns is not null ||
        TraderFleeThresholdPercent is not null ||
        NavigationHazardDamagePerPercent is not null ||
        PlanetShieldDefensiveOddsTimes100 is not null ||
        PlanetOffensiveFighterOddsTimes100 is not null ||
        PlanetDefensiveFighterOddsTimes100 is not null ||
        InitialCredits is not null ||
        InitialHolds is not null ||
        InitialFighters is not null ||
        MaximumPlanetsPerSector is not null ||
        FerrengiMovementChanceDenominator is not null ||
        AlienMovementChanceDenominator is not null ||
        FighterLockDecayMinutes is not null ||
        FedSpaceShipLimit is not null ||
        PortBustClearDays is not null ||
        FerrengiRegenerationPercent is not null ||
        InactiveTraderDeletionDays is not null ||
        NavigationHazardDispersionPercent is not null ||
        RadiationLifetimeDays is not null ||
        ClosedGame is not null ||
        TournamentMode is not null ||
        TournamentDaysToEnter is not null ||
        TournamentLockoutMode is not null ||
        TournamentMaximumDestroyed is not null ||
        AccessSchedule is not null ||
        PodlessCaptures is not null ||
        CaptureFailPercent is not null ||
        InvincibleFerrengal is not null ||
        MaximumBankCredits is not null ||
        MaximumCorporationMembers is not null ||
        ExternHourLocal is not null ||
        ExternMinuteLocal is not null ||
        MixedCorporationPenaltyEnabled is not null ||
        DeathDelayEnabled is not null ||
        DeathsAllowedPerDay is not null ||
        LatencyMilliseconds is not null ||
        MoveDelayMilliseconds is not null ||
        AlienGrudgesOverrideFederationProtection is not null ||
        SectorQCannonDamageMultiplierPercent is not null ||
        AtmosphericQCannonDamageMultiplierPercent is not null ||
        AllowMbbsMegaRobBug is not null ||
        PhotonWaveDurationSeconds is not null ||
        FedSpacePhotonsEnabled is not null ||
        PhotonsDisablePlayers is not null ||
        MultiplePhotonsEnabled is not null ||
        CloakFailPercent is not null ||
        PlanetaryTradePercent is not null ||
        PortRegenerationRatePercentPerDay is not null ||
        MaximumPortRegenerationPercentPerVisit is not null ||
        PortProductionMaximum is not null ||
        MaximumTerraColonists is not null ||
        TerraColonistRegenerationMode is not null ||
        TerraColonistRegenerationRate is not null ||
        NewPlayerPlanetsEnabled is not null ||
        PortReportDelayMinutes is not null ||
        StealFromBuyPorts is not null ||
        StartupAssetDropoffDeaths is not null ||
        ShowWhosOnline is not null ||
        AlienShipDepreciationPercent is not null ||
        FilterMatureContent is not null ||
        MbbsCombatPenaltiesEnabled is not null ||
        InactivityTimeoutSeconds is not null ||
        InteractiveSubPromptsEnabled is not null ||
        AllowAliases is not null ||
        AlienSleepWhenNoPlayers is not null ||
        HighScoreUpdateMode is not null ||
        HighScoreDisplayType is not null ||
        RankingsUpdateMode is not null ||
        RankingsDisplayType is not null ||
        EntryLogBlackout is not null ||
        GameLogBlackout is not null ||
        InternalAliensEnabled is not null ||
        InternalFerrengiEnabled is not null ||
        TriCronInitialChampionName is not null ||
        TriCronInitialHighScore is not null ||
        TriCronInitialJackpot is not null ||
        HiddenStardock is not null ||
        DefaultShipCategoryNumber is not null ||
        SectorFightersPreventAlienInterdictorHold is not null ||
        PlayerPortMcicMode is not null ||
        PlayerPortFixedBuyingMcic is not null ||
        PlayerPortFixedSellingMcic is not null ||
        PlayerPortBuyingMcicMinimum is not null ||
        PlayerPortBuyingMcicMaximum is not null ||
        PlayerPortSellingMcicMinimum is not null ||
        PlayerPortSellingMcicMaximum is not null;

    public GameplayRuleSettings ApplyTo(GameplayRuleSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var current = settings.UpgradeToCurrent();
        var updated = current with
        {
            Variant = Variant ?? current.Variant,
            RobFactorPercent = RobFactorPercent ?? current.RobFactorPercent,
            StealFactorPercent = StealFactorPercent ?? current.StealFactorPercent,
            TurnsPerDay = TurnsPerDay ?? current.TurnsPerDay,
            TurnAccumulationDays =
                TurnAccumulationDays ?? current.TurnAccumulationDays,
            UnlimitedTurns = UnlimitedTurns ?? current.UnlimitedTurns,
            TraderFleeThresholdPercent =
                TraderFleeThresholdPercent ?? current.TraderFleeThresholdPercent,
            NavigationHazardDamagePerPercent =
                NavigationHazardDamagePerPercent ??
                current.NavigationHazardDamagePerPercent,
            PlanetShieldDefensiveOddsTimes100 =
                PlanetShieldDefensiveOddsTimes100 ??
                current.PlanetShieldDefensiveOddsTimes100,
            PlanetOffensiveFighterOddsTimes100 =
                PlanetOffensiveFighterOddsTimes100 ??
                current.PlanetOffensiveFighterOddsTimes100,
            PlanetDefensiveFighterOddsTimes100 =
                PlanetDefensiveFighterOddsTimes100 ??
                current.PlanetDefensiveFighterOddsTimes100,
            InitialCredits = InitialCredits ?? current.InitialCredits,
            InitialHolds = InitialHolds ?? current.InitialHolds,
            InitialFighters = InitialFighters ?? current.InitialFighters,
            MaximumPlanetsPerSector =
                MaximumPlanetsPerSector ?? current.MaximumPlanetsPerSector,
            FerrengiMovementChanceDenominator =
                FerrengiMovementChanceDenominator ??
                current.FerrengiMovementChanceDenominator,
            AlienMovementChanceDenominator =
                AlienMovementChanceDenominator ??
                current.AlienMovementChanceDenominator,
            FighterLockDecayMinutes =
                FighterLockDecayMinutes ?? current.FighterLockDecayMinutes,
            FedSpaceShipLimit = FedSpaceShipLimit ?? current.FedSpaceShipLimit,
            PortBustClearDays = PortBustClearDays ?? current.PortBustClearDays,
            FerrengiRegenerationPercent =
                FerrengiRegenerationPercent ?? current.FerrengiRegenerationPercent,
            InactiveTraderDeletionDays =
                InactiveTraderDeletionDays ?? current.InactiveTraderDeletionDays,
            NavigationHazardDispersionPercent =
                NavigationHazardDispersionPercent ??
                current.NavigationHazardDispersionPercent,
            RadiationLifetimeDays =
                RadiationLifetimeDays ?? current.RadiationLifetimeDays,
            ClosedGame = ClosedGame ?? current.ClosedGame,
            TournamentMode = TournamentMode ?? current.TournamentMode,
            TournamentDaysToEnter =
                TournamentDaysToEnter ?? current.TournamentDaysToEnter,
            TournamentLockoutMode =
                TournamentLockoutMode ?? current.TournamentLockoutMode,
            TournamentMaximumDestroyed =
                TournamentMaximumDestroyed ?? current.TournamentMaximumDestroyed,
            AccessSchedule = AccessSchedule ?? current.AccessSchedule,
            PodlessCaptures = PodlessCaptures ?? current.PodlessCaptures,
            CaptureFailPercent = CaptureFailPercent ?? current.CaptureFailPercent,
            InvincibleFerrengal =
                InvincibleFerrengal ?? current.InvincibleFerrengal,
            MaximumBankCredits =
                MaximumBankCredits ?? current.MaximumBankCredits,
            MaximumCorporationMembers =
                MaximumCorporationMembers ?? current.MaximumCorporationMembers,
            ExternHourLocal = ExternHourLocal ?? current.ExternHourLocal,
            ExternMinuteLocal = ExternMinuteLocal ?? current.ExternMinuteLocal,
            MixedCorporationPenaltyEnabled =
                MixedCorporationPenaltyEnabled ?? current.MixedCorporationPenaltyEnabled,
            DeathDelayEnabled = DeathDelayEnabled ?? current.DeathDelayEnabled,
            DeathsAllowedPerDay = DeathsAllowedPerDay ?? current.DeathsAllowedPerDay,
            LatencyMilliseconds =
                LatencyMilliseconds ?? current.LatencyMilliseconds,
            MoveDelayMilliseconds =
                MoveDelayMilliseconds ?? current.MoveDelayMilliseconds,
            AlienGrudgesOverrideFederationProtection =
                AlienGrudgesOverrideFederationProtection ??
                current.AlienGrudgesOverrideFederationProtection,
            SectorQCannonDamageMultiplierPercent =
                SectorQCannonDamageMultiplierPercent ??
                current.SectorQCannonDamageMultiplierPercent,
            AtmosphericQCannonDamageMultiplierPercent =
                AtmosphericQCannonDamageMultiplierPercent ??
                current.AtmosphericQCannonDamageMultiplierPercent,
            AllowMbbsMegaRobBug =
                AllowMbbsMegaRobBug ?? current.AllowMbbsMegaRobBug,
            PhotonWaveDurationSeconds =
                PhotonWaveDurationSeconds ?? current.PhotonWaveDurationSeconds,
            FedSpacePhotonsEnabled =
                FedSpacePhotonsEnabled ?? current.FedSpacePhotonsEnabled,
            PhotonsDisablePlayers =
                PhotonsDisablePlayers ?? current.PhotonsDisablePlayers,
            MultiplePhotonsEnabled =
                MultiplePhotonsEnabled ?? current.MultiplePhotonsEnabled,
            CloakFailPercent = CloakFailPercent ?? current.CloakFailPercent,
            PlanetaryTradePercent =
                PlanetaryTradePercent ?? current.PlanetaryTradePercent,
            PortRegenerationRatePercentPerDay =
                PortRegenerationRatePercentPerDay ??
                current.PortRegenerationRatePercentPerDay,
            MaximumPortRegenerationPercentPerVisit =
                MaximumPortRegenerationPercentPerVisit ??
                current.MaximumPortRegenerationPercentPerVisit,
            PortProductionMaximum =
                PortProductionMaximum ?? current.PortProductionMaximum,
            MaximumTerraColonists =
                MaximumTerraColonists ?? current.MaximumTerraColonists,
            TerraColonistRegenerationMode =
                TerraColonistRegenerationMode ?? current.TerraColonistRegenerationMode,
            TerraColonistRegenerationRate =
                TerraColonistRegenerationRate ?? current.TerraColonistRegenerationRate,
            NewPlayerPlanetsEnabled =
                NewPlayerPlanetsEnabled ?? current.NewPlayerPlanetsEnabled,
            PortReportDelayMinutes =
                PortReportDelayMinutes ?? current.PortReportDelayMinutes,
            StealFromBuyPorts =
                StealFromBuyPorts ?? current.StealFromBuyPorts,
            StartupAssetDropoffDeaths =
                StartupAssetDropoffDeaths ?? current.StartupAssetDropoffDeaths,
            ShowWhosOnline = ShowWhosOnline ?? current.ShowWhosOnline,
            AlienShipDepreciationPercent =
                AlienShipDepreciationPercent ?? current.AlienShipDepreciationPercent,
            FilterMatureContent =
                FilterMatureContent ?? current.FilterMatureContent,
            MbbsCombatPenaltiesEnabled =
                MbbsCombatPenaltiesEnabled ?? current.MbbsCombatPenaltiesEnabled,
            InactivityTimeoutSeconds =
                InactivityTimeoutSeconds ?? current.InactivityTimeoutSeconds,
            InteractiveSubPromptsEnabled =
                InteractiveSubPromptsEnabled ?? current.InteractiveSubPromptsEnabled,
            AllowAliases = AllowAliases ?? current.AllowAliases,
            AlienSleepWhenNoPlayers =
                AlienSleepWhenNoPlayers ?? current.AlienSleepWhenNoPlayers,
            HighScoreUpdateMode =
                HighScoreUpdateMode ?? current.HighScoreUpdateMode,
            HighScoreDisplayType =
                HighScoreDisplayType ?? current.HighScoreDisplayType,
            RankingsUpdateMode =
                RankingsUpdateMode ?? current.RankingsUpdateMode,
            RankingsDisplayType =
                RankingsDisplayType ?? current.RankingsDisplayType,
            EntryLogBlackout = EntryLogBlackout ?? current.EntryLogBlackout,
            GameLogBlackout = GameLogBlackout ?? current.GameLogBlackout,
            InternalAliensEnabled =
                InternalAliensEnabled ?? current.InternalAliensEnabled,
            InternalFerrengiEnabled =
                InternalFerrengiEnabled ?? current.InternalFerrengiEnabled,
            TriCronInitialChampionName =
                TriCronInitialChampionName ?? current.TriCronInitialChampionName,
            TriCronInitialHighScore =
                TriCronInitialHighScore ?? current.TriCronInitialHighScore,
            TriCronInitialJackpot =
                TriCronInitialJackpot ?? current.TriCronInitialJackpot,
            HiddenStardock = HiddenStardock ?? current.HiddenStardock,
            DefaultShipCategoryNumber = DefaultShipCategoryNumber ?? current.DefaultShipCategoryNumber,
            SectorFightersPreventAlienInterdictorHold =
                SectorFightersPreventAlienInterdictorHold ??
                current.SectorFightersPreventAlienInterdictorHold,
            PlayerPortMcicMode = PlayerPortMcicMode ?? current.PlayerPortMcicMode,
            PlayerPortFixedBuyingMcic = PlayerPortFixedBuyingMcic ?? current.PlayerPortFixedBuyingMcic,
            PlayerPortFixedSellingMcic = PlayerPortFixedSellingMcic ?? current.PlayerPortFixedSellingMcic,
            PlayerPortBuyingMcicMinimum = PlayerPortBuyingMcicMinimum ?? current.PlayerPortBuyingMcicMinimum,
            PlayerPortBuyingMcicMaximum = PlayerPortBuyingMcicMaximum ?? current.PlayerPortBuyingMcicMaximum,
            PlayerPortSellingMcicMinimum = PlayerPortSellingMcicMinimum ?? current.PlayerPortSellingMcicMinimum,
            PlayerPortSellingMcicMaximum = PlayerPortSellingMcicMaximum ?? current.PlayerPortSellingMcicMaximum
        };
        updated.Validate();
        return updated;
    }
}
