using System.Collections.Concurrent;
using System.Text.Json.Serialization;
using OpenTW.Core.Output;

namespace OpenTW.Core;

public enum AlienAiMode
{
    Sleep,
    Seek,
    Move,
    Scan,
    Trade,
    Rob,
    Attack,
    ReturnHome,
    Resupply,
    FortifyHomeworld,
    FortifyHomeSpace
}

public enum AutopilotTravelMode
{
    Normal,
    SingleStep,
    Express
}

public enum PlayerDestructionCause
{
    Unknown,
    SelfDestructed,
    Ferrengi,
    Accident,
    DeletedPlayer,
    Editor,
    Botlink,
    Player
}

public sealed class PlayerState
{
    [JsonConstructor]
    public PlayerState(Guid id, string name, long currentSectorId, string? accountName = null)
    {
        Id = id;
        Name = name;
        AccountName = string.IsNullOrWhiteSpace(accountName) ? name : accountName;
        CurrentSectorId = currentSectorId;
        MovePromptDefaultSectorId = currentSectorId;
        Ships[ShipId] = new PlayerShipState(ShipId, ShipName, ShipType, currentSectorId)
        {
            IsCorporate = CurrentShipCorporate,
            Holds = Holds,
            MaxHolds = MaxHolds,
            FuelOre = FuelOre,
            Organics = Organics,
            Equipment = Equipment,
            Colonists = Colonists,
            Fighters = Fighters,
            MaxFighters = MaxFighters,
            MaxFightersPerAttack = MaxFightersPerAttack,
            OffensiveOdds = OffensiveOdds,
            DefensiveOdds = DefensiveOdds,
            TurnsPerWarp = TurnsPerWarp,
            Shields = Shields,
            MaxShields = MaxShields,
            PhotonMissiles = PhotonMissiles,
            ArmidMines = ArmidMines,
            LimpetMines = LimpetMines,
            LimpetsAttached = LimpetsAttached,
            GenesisTorpedoes = GenesisTorpedoes,
            AtomicDetonators = AtomicDetonators,
            MarkerBeacons = MarkerBeacons,
            CorbomiteDevices = CorbomiteDevices,
            CloakingDevices = CloakingDevices,
            EtherProbes = EtherProbes,
            MineDisruptors = MineDisruptors,
            PlanetScanner = PlanetScanner,
            PsychicProbe = PsychicProbe,
            TransWarpDrive = TransWarpDrive,
            LongRangeScanner = LongRangeScanner,
            CanLandOnPlanets = CanLandOnPlanets,
            HasEscapePod = HasEscapePod,
            IsEscapePod = IsEscapePod,
            HasInterdictorGenerator = HasInterdictorGenerator,
            InterdictorActive = InterdictorActive,
            InterdictorReadyAtUtc = InterdictorReadyAtUtc,
            InterdictorActivationPending = InterdictorActivationPending,
            Password = ShipPassword
        };
    }

    internal Action CaptureExternUndo(Func<PlayerShipState, PlayerShipState> cloneShip)
    {
        var before = (PlayerState)MemberwiseClone();
        before.Ships = Ships.ToDictionary(pair => pair.Key, pair => cloneShip(pair.Value));
        before.Mailbox = [.. Mailbox];
        before.AlienRaceGrudgePlayerIds = [.. AlienRaceGrudgePlayerIds];
        before.AlienSatisfiedGrudgePlayerIds = [.. AlienSatisfiedGrudgePlayerIds];
        var notifications = PendingSystemNotifications.ToArray();
        return () =>
        {
            foreach (var field in ExternUndoFields)
                field.SetValue(this, field.GetValue(before));
            PendingSystemNotifications.Clear();
            foreach (var notification in notifications)
                PendingSystemNotifications.Enqueue(notification);
        };
    }

    // Include transient prompt and tow fields, which a persisted player clone omits.
    private static readonly System.Reflection.FieldInfo[] ExternUndoFields = typeof(PlayerState)
        .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
        .Where(field => !field.IsInitOnly &&
            field.Name != $"<{nameof(DailyPlayTimeLocalDate)}>k__BackingField" &&
            field.Name != $"<{nameof(DailyPlayTimeMilliseconds)}>k__BackingField")
        .ToArray();

    public Guid Id { get; }

    public int TraderNumber { get; set; }

    public string Name { get; internal set; }

    public string AccountName { get; }

    public string AccountPasswordHash { get; set; } = string.Empty;

    public DateTimeOffset LastActiveAtUtc { get; set; }

    public string DailyPlayTimeLocalDate { get; set; } = string.Empty;

    public long DailyPlayTimeMilliseconds { get; set; }

    [JsonIgnore]
    public string PendingAccountPassword { get; set; } = string.Empty;

    public long CurrentSectorId { get; set; }

    public long? PreviousSectorId { get; set; }

    [JsonIgnore]
    public long? MovePromptDefaultSectorId { get; set; }

    public PromptMode PromptMode { get; set; } = PromptMode.Command;

    [JsonIgnore]
    public bool IsOnline { get; internal set; }

    public bool IsCloaked { get; set; }

    public bool IsEliminated { get; set; }

    public PlayerDestructionCause LastDestructionCause { get; set; }

    public string LastDestructionActorName { get; set; } = string.Empty;

    public bool ReplacementShipNeedsNaming { get; set; }

    public string ReplacementShipDisplayType { get; set; } = string.Empty;

    public bool HasCompletedGameEntry { get; set; }

    public string LastGameEntryLocalDate { get; set; } = string.Empty;

    public int TournamentDestructionCount { get; set; }

    public int TotalDestructionCount { get; set; }

    public string DeathCountLocalDate { get; set; } = string.Empty;

    public int DeathsOnCurrentLocalDay { get; set; }

    public DateTimeOffset DeathDelayUntilUtc { get; set; }

    public string LastRussianRoulettePlayedLocalDate { get; set; } = string.Empty;

    [JsonIgnore]
    public long PendingRussianRouletteOfferCredits { get; set; }

    public string PendingGameEntryNotice { get; set; } = string.Empty;

    public bool IsAlien { get; set; }

    [JsonIgnore]
    public bool IsObserver { get; set; }

    public string AlienRaceName { get; set; } = string.Empty;

    public string AlienRankTitle { get; set; } = string.Empty;

    public DateTimeOffset NextAlienMoveAtUtc { get; set; }

    public int AlienMoveCounter { get; set; }

    public int AlienMoveAttemptCounter { get; set; }

    public int AlienAttackCounter { get; set; }

    public Guid? PendingAlienReactionTargetPlayerId { get; set; }

    public Guid? PendingAlienReactionTargetShipOwnerId { get; set; }

    public int? PendingAlienReactionTargetShipId { get; set; }

    public DateTimeOffset PendingAlienReactionDueAtUtc { get; set; }

    public bool PendingAlienReactionIsProvoked { get; set; }

    public AlienAiMode AlienAiMode { get; set; } = AlienAiMode.Sleep;

    public long? AlienHomeSectorId { get; set; }

    public long? AlienTargetSectorId { get; set; }

    public int AlienTradeCounter { get; set; }

    public int AlienRobCounter { get; set; }

    public long? AlienTradePortAId { get; set; }

    public long? AlienTradePortBId { get; set; }

    public int AlienTradePortAProductMask { get; set; }

    public int AlienTradePortBProductMask { get; set; }

    public SortedSet<long> AlienExploredSectorIds { get; set; } = [];

    public SortedSet<long> AlienHomeSpaceSectorIds { get; set; } = [];

    public List<Guid> AlienRaceGrudgePlayerIds { get; set; } = [];

    public SortedSet<Guid> AlienSatisfiedGrudgePlayerIds { get; set; } = [];

    public IReadOnlyList<long> PendingAutopilotPath { get; set; } = [];

    public AutopilotTravelMode PendingAutopilotTravelMode { get; set; }

    public SortedSet<long> KnownSectorIds { get; set; } = [];

    public SortedSet<long> ExploredSectorIds { get; set; } = [];

    [JsonIgnore]
    public PromptMode ScanReturnPromptMode { get; set; } = PromptMode.Command;

    public long? PendingTransWarpDestinationId { get; set; }

    public IReadOnlyList<long> PendingTransWarpPath { get; set; } = [];

    public DateTimeOffset? PendingTransWarpLockAcquiredAtUtc { get; set; }

    public DateTimeOffset? PendingTransWarpLocatorLostAtUtc { get; set; }

    public long? PendingAvoidedMoveDestinationId { get; set; }

    [JsonIgnore]
    public bool PendingMinedSectorAvoidOffer { get; set; }

    public string? CurrentPlanetName { get; set; }

    public long? CurrentPlanetRegistryNumber { get; set; }

    public bool IsInCitadel { get; set; }

    public bool IsRetiredInCitadel { get; set; }

    public bool AllowTeamShipTradeWhileOffline { get; set; }

    public bool MessagesSilenced { get; set; }

    public bool AnsiGraphicsEnabled { get; set; } = true;

    [JsonIgnore]
    public string? PendingCinePlexSelection { get; set; }

    public bool AnimationDisplayEnabled { get; set; }

    public bool PageOnMessagesEnabled { get; set; }

    public int SubspaceRadioChannel { get; set; } = 9595;

    public DateTimeOffset? SubspaceRadioChannelChangedAtUtc { get; set; }

    public byte SubspaceRadioChannelCooldownLevel { get; set; }

    public bool FederationCommLinkEnabled { get; set; }

    public PromptMode ComputerReturnPromptMode { get; set; } = PromptMode.Command;

    [JsonIgnore]
    public PromptMode CorporateReturnPromptMode { get; set; } = PromptMode.Command;

    [JsonIgnore]
    public bool PendingComputerAlienRankList { get; set; }

    public PromptMode SubspaceReturnPromptMode { get; set; } = PromptMode.Command;

    [JsonIgnore]
    public bool PendingSubspaceSingleLineMessage { get; set; }

    public PromptMode FederationCommReturnPromptMode { get; set; } = PromptMode.Command;

    [JsonIgnore]
    public bool PendingFederationSingleLineMessage { get; set; }

    public PromptMode TavernChatReturnPromptMode { get; set; } = PromptMode.Command;

    public PromptMode MailboxCleanupReturnPromptMode { get; set; } = PromptMode.Command;

    public bool ReceivePrivateHails { get; set; } = true;

    public PromptMode HailingFrequencyReturnPromptMode { get; set; } = PromptMode.Command;

    public PromptMode TransporterReturnPromptMode { get; set; } = PromptMode.Command;

    [JsonIgnore]
    public int? PendingTransporterShipId { get; set; }

    [JsonIgnore]
    public Guid? PendingTransporterShipOwnerId { get; set; }

    [JsonIgnore]
    public string PendingTransporterPasswordQuestion { get; set; } = string.Empty;

    public Guid? PendingHailingFrequencyTargetId { get; set; }

    public string PendingHailingFrequencyTargetName { get; set; } = string.Empty;

    public string PendingHailingFrequencyQuery { get; set; } = string.Empty;

    [JsonIgnore]
    public string? PendingHailingFrequencyOneShotMessage { get; set; }

    [JsonIgnore]
    internal Stack<PendingHailingFrequencyReturn> PendingHailingFrequencyReturns { get; } = [];

    [JsonIgnore]
    public Guid? ActivePrivateCommPartnerId { get; set; }

    [JsonIgnore]
    public string ActivePrivateCommPartnerName { get; set; } = string.Empty;

    public bool AbortDisplayOnKeysAll { get; set; }

    public bool MessageDisplayLong { get; set; }

    public bool ScreenPausesEnabled { get; set; }

    public bool OnlineAutoFleeEnabled { get; set; }

    public bool SectorAutoReturnEnabled { get; set; }

    public List<PlayerMailMessage> Mailbox { get; set; } = [];

    public string PendingComputerAnnouncement { get; set; } = string.Empty;

    public Guid? PendingComputerMailTargetId { get; set; }

    public string PendingComputerMailTargetName { get; set; } = string.Empty;

    [JsonIgnore]
    public List<Guid> PendingComputerMailCandidateIds { get; } = [];

    [JsonIgnore]
    public int PendingComputerMailCandidateIndex { get; set; }

    public List<string> PendingComputerMailLines { get; } = [];

    [JsonIgnore]
    public bool PendingComputerMailUsesGmsReroute { get; set; }

    public long? PendingCourseStartSectorId { get; set; }

    [JsonIgnore]
    public long? PendingSectorQuestionDefault { get; set; }

    [JsonIgnore]
    public int? PendingSubspaceChannelDefault { get; set; }

    public long? PendingInterrogationStartSectorId { get; set; }

    public long? PendingInterrogationDestinationSectorId { get; set; }

    public string PendingDailyLogSearch { get; set; } = string.Empty;

    public SortedSet<long> AvoidedSectorIds { get; set; } = [];

    public long?[] NavPointSectorIds { get; set; } = [3, 6, 11, 12];

    public int? PendingNavPointSlot { get; set; }

    public Dictionary<int, PlayerShipState> Ships { get; set; } = [];

    public int? TowedShipId { get; set; }

    public int? PendingTowShipId { get; set; }

    [JsonIgnore]
    public string PendingTowPasswordQuestion { get; set; } = string.Empty;

    [JsonIgnore]
    public Guid? TowedPlayerId { get; set; }

    public long? PendingTowMovementOriginSectorId { get; set; }

    [JsonIgnore]
    public Guid? PendingTowPlayerId { get; set; }

    [JsonIgnore]
    public string PendingTowPlayerName { get; set; } = string.Empty;

    public PortTradeState? PendingPortTrade { get; set; }

    public PendingPlanetaryPortTrade? PendingPlanetaryPortTrade { get; set; }

    public PendingPortTheft? PendingPortTheft { get; set; }

    [JsonIgnore]
    public PendingPortAttack? PendingPortAttack { get; set; }

    public long? LastPortCrimeSectorId { get; set; }

    public long LastPortCrimeAttemptAmount { get; set; }

    public bool LastPortCrimeWasRob { get; set; }

    public int PortCrimeAttemptCount { get; set; }

    public long Credits { get; set; } = 1_000_000;

    public int Turns { get; set; } = 250;

    public DateTimeOffset LastTurnAccrualAtUtc { get; set; }

    public long Fighters { get; set; } = 100;

    public int Holds { get; set; } = 20;

    public int FuelOre { get; set; }

    public int Organics { get; set; }

    public int Equipment { get; set; }

    public int Colonists { get; set; }

    public long Shields { get; set; }

    public long Alignment { get; set; }

    public long Experience { get; set; }

    public DateTimeOffset LastColonistJettisonPenaltyExternAtUtc { get; set; }

    public bool IsFederallyCommissioned { get; set; }

    public long FederalBountyCredits { get; set; }

    public int FederalBountyCount { get; set; }

    public long UnclaimedFederalRewardCredits { get; set; }

    public Dictionary<Guid, long> UnclaimedFederalRewardsByTarget { get; set; } = [];

    public long UndergroundBountyCredits { get; set; }

    public int UndergroundBountyCount { get; set; }

    public long UnclaimedUndergroundRewardCredits { get; set; }

    public Dictionary<Guid, long> UnclaimedUndergroundRewardsByTarget { get; set; } = [];

    public Dictionary<Guid, int> UnclaimedUndergroundRewardCountsByTarget { get; set; } = [];

    public int UndergroundPasswordFailures { get; set; }

    public bool CorporateBreakInPenaltyApplied { get; set; }

    [JsonIgnore]
    public int CorporatePasswordFailures { get; set; }

    public int CorporationNumber { get; set; }

    public int ShipId { get; set; } = 1;

    public string ShipType { get; set; } = "Standard Issue";

    public string ShipName { get; set; } = "Voyager";

    public string ShipPassword { get; set; } = string.Empty;

    public bool CurrentShipCorporate { get; set; }

    public bool CanLandOnPlanets { get; set; } = true;

    public bool HasEscapePod { get; set; } = true;

    public bool IsEscapePod { get; set; }

    public int MaxHolds { get; set; } = 175;

    public long MaxFighters { get; set; } = 8_000;

    public long MaxFightersPerAttack { get; set; } = 750;

    public double OffensiveOdds { get; set; } = 1.0d;

    public double DefensiveOdds { get; set; } = 1.5d;

    public int TurnsPerWarp { get; set; } = 2;

    public long MaxShields { get; set; } = 4_000;

    public int PhotonMissiles { get; set; }

    public DateTimeOffset? LastPhotonLaunchTime { get; set; }

    public DateTimeOffset? PhotonDisabledUntil { get; set; }

    public string PendingPhotonHitNotification { get; set; } = string.Empty;

    [JsonIgnore]
    public ConcurrentQueue<PlayerSystemNotification> PendingSystemNotifications { get; } = new();

    public int ArmidMines { get; set; }

    public int LimpetMines { get; set; }

    public int LimpetsAttached { get; set; }

    public int GenesisTorpedoes { get; set; }

    public int AtomicDetonators { get; set; }

    public int MarkerBeacons { get; set; }

    public int CorbomiteDevices { get; set; }

    public int CloakingDevices { get; set; }

    public int EtherProbes { get; set; }

    public int MineDisruptors { get; set; }

    public bool PlanetScanner { get; set; }

    public bool PsychicProbe { get; set; }

    public int TransWarpDrive { get; set; }

    public int TransportRange { get; set; } = 5;

    public bool HasInterdictorGenerator { get; set; }

    public bool InterdictorActive { get; set; }

    public DateTimeOffset? InterdictorReadyAtUtc { get; set; }

    public bool InterdictorActivationPending { get; set; }

    [JsonIgnore]
    public bool? PendingShipInterdictorTargetActive { get; set; }

    [JsonIgnore]
    public bool? PendingPlanetInterdictorTargetActive { get; set; }

    public bool TransWarpAlwaysAvailable { get; set; } = true;

    public string LongRangeScanner { get; set; } = "Holo";

    public long BankCredits { get; set; }

    public PendingHardwarePurchase? PendingHardwarePurchase { get; set; }

    [JsonIgnore]
    public string PendingBankOperation { get; set; } = string.Empty;

    [JsonIgnore]
    public long PendingBankAmountMaximum { get; set; }

    public Guid? PendingBankTransferTargetId { get; set; }

    public Guid? PendingFederalBountyTargetId { get; set; }

    [JsonIgnore]
    public PendingTraderNameSelection? PendingTraderNameSelection { get; set; }

    [JsonIgnore]
    public bool IsConfirmingTraderName => PendingTraderNameSelection?.PromptMode == PromptMode;

    [JsonIgnore]
    public long? PendingFederalBountyMaximumCredits { get; set; }

    [JsonIgnore]
    public Guid? PendingUndergroundContractTargetId { get; set; }

    [JsonIgnore]
    public long PendingUndergroundContractMaximumCredits { get; set; }

    [JsonIgnore]
    public long PendingUndergroundAliasCost { get; set; }

    [JsonIgnore]
    public bool PendingUndergroundAliasPaid { get; set; }

    [JsonIgnore]
    public string PendingUndergroundAliasName { get; set; } = string.Empty;

    public TavernTriCronGame? PendingTriCronGame { get; set; }

    [JsonIgnore]
    public string PendingGrimyTraderTopic { get; set; } = string.Empty;

    [JsonIgnore]
    public int PendingGrimyTraderTipRecord { get; set; } = -1;

    [JsonIgnore]
    public long PendingGrimyTraderPrice { get; set; }

    [JsonIgnore]
    public Guid? PendingGrimyTraderTargetId { get; set; }

    [JsonIgnore]
    public long GrimyTraderBribe { get; set; }

    [JsonIgnore]
    public bool GrimyTraderDeepTrace { get; set; }

    [JsonIgnore]
    public bool GrimyTraderInsulted { get; set; }

    public bool GrimyTraderLanguagePenaltyApplied { get; set; }

    public int TavernDrinkCount { get; set; }

    public int TavernMealCount { get; set; }

    [JsonIgnore]
    public long? PendingTavernPurchaseCost { get; set; }

    public int TavernConversationCount { get; set; }

    [JsonIgnore]
    public int PendingTavernWallPostIndex { get; set; } = -1;

    [JsonIgnore]
    public int PendingTavernConversationPostIndex { get; set; } = -1;

    public string PendingLibramRaceId { get; set; } = string.Empty;

    public bool PendingLibramOrganization { get; set; }

    public int LibramCatalogPage { get; set; }

    public ShipClassDefinition? PendingShipPurchase { get; set; }

    public bool PendingShipyardTradeIn { get; set; }

    public bool PendingShipyardCorporate { get; set; }

    public int? PendingShipyardSaleShipId { get; set; }

    [JsonIgnore]
    public string PendingShipyardSellPasswordQuestion { get; set; } = string.Empty;

    public int ShipCatalogPage { get; set; }

    public string PendingShipyardName { get; set; } = string.Empty;

    public int PendingShipyardCargoHolds { get; set; }

    public long PendingShipyardCargoHoldsCost { get; set; }

    [JsonIgnore]
    public PendingRefitPurchase? PendingRefitPurchase { get; set; }

    public PendingFighterTransfer? PendingFighterTransfer { get; set; }

    [JsonIgnore]
    public PendingFighterToll? PendingFighterToll { get; set; }

    public Guid? PendingAttackTargetId { get; set; }

    public string PendingAttackTargetName { get; set; } = string.Empty;

    [JsonIgnore]
    public string PendingAttackConfirmationQuestion { get; set; } = string.Empty;

    [JsonIgnore]
    public TerminalOutput? PendingAttackConfirmationOutput { get; set; }

    [JsonIgnore]
    public long? PendingShipAttackMaximumFighters { get; set; }

    [JsonIgnore]
    public long? PendingDefenseAttackMaximumFighters { get; set; }

    public Guid? PendingAttackShipOwnerId { get; set; }

    public int? PendingAttackShipId { get; set; }

    public int? PendingClassicAlienSlot { get; set; }

    [JsonIgnore]
    public int? PendingClassicFerrengiSlot { get; set; }

    [JsonIgnore]
    public bool PendingClassicFerrengiReturnToContact { get; set; }

    [JsonIgnore]
    public bool PendingClassicFerrengiFleeAfterCombat { get; set; }

    [JsonIgnore]
    public int ClassicFerrengiDisposition { get; set; } = 1;

    [JsonIgnore]
    public int ClassicFerrengiThreatCounter { get; set; }

    public string PendingFederationPatrolId { get; set; } = string.Empty;

    public PendingMineTransfer? PendingMineTransfer { get; set; }

    public PendingStarportConstruction? PendingStarportConstruction { get; set; }

    public string? PendingGenesisPlanetName { get; set; }

    public string? PendingGenesisPlanetClass { get; set; }

    public int? PendingGenesisPlanetCategoryNumber { get; set; }

    public string? PendingBeaconText { get; set; }

    public bool PendingTerraColonistTake { get; set; } = true;

    [JsonIgnore]
    public int? PendingTerraColonistDefaultQuantity { get; set; }

    [JsonIgnore]
    public int? PendingTerraColonistMaximumQuantity { get; set; }

    public PendingPlanetProductTransfer? PendingPlanetProductTransfer { get; set; }

    public PendingPlanetFighterTransfer? PendingPlanetFighterTransfer { get; set; }

    public PendingPlanetColonistTransfer? PendingPlanetColonistTransfer { get; set; }

    public string? PendingPlanetPopulationTarget { get; set; }

    public int PendingPlanetPopulationQuantity { get; set; }

    public bool PendingPlanetShortcutPrefix { get; set; }

    [JsonIgnore]
    public long? PendingPlanetAssaultRegistryNumber { get; set; }

    [JsonIgnore]
    public long? PendingPlanetAssaultMaximumFighters { get; set; }

    [JsonIgnore]
    public long? PendingColonistAttackMaximumFighters { get; set; }

    public PendingCitadelTreasuryTransfer? PendingCitadelTreasuryTransfer { get; set; }

    public long PendingCitadelShieldTransferMaximumAmount { get; set; }

    public string? PendingQCannonLevelTarget { get; set; }

    public PendingCitadelUpgrade? PendingCitadelUpgrade { get; set; }

    [JsonIgnore]
    public Guid? PendingCitadelShipExchangeTargetId { get; set; }

    [JsonIgnore]
    public int? PendingCitadelShipExchangePlayerShipId { get; set; }

    [JsonIgnore]
    public int? PendingCitadelShipExchangeTargetShipId { get; set; }

    [JsonIgnore]
    public string PendingCitadelShipExchangeQuestion { get; set; } = string.Empty;

    public long? PendingPlanetaryTransWarpDestinationId { get; set; }

    public IReadOnlyList<long> PendingPlanetaryTransWarpPath { get; set; } = [];

    public bool PendingPlanetaryTransWarpPreconfirmed { get; set; }

    public long? PendingPlanetaryTransporterDestinationId { get; set; }

    public IReadOnlyList<long> PendingPlanetaryTransporterPath { get; set; } = [];

    public string PendingCorporationName { get; set; } = string.Empty;

    public int? PendingCorporationNumber { get; set; }

    public string PendingCorporationPassword { get; set; } = string.Empty;

    public Guid? PendingCorporateCreditTargetId { get; set; }

    [JsonIgnore]
    public string PendingCorporateTransferQuestion { get; set; } = string.Empty;

    public List<Guid> PendingCorporateCreditCandidateIds { get; } = [];

    public PendingCorporateCreditTransfer? PendingCorporateCreditTransfer { get; set; }

    public CorporateAssetType? PendingCorporateAssetType { get; set; }

    public Guid? PendingCorporateAssetTargetId { get; set; }

    public List<Guid> PendingCorporateAssetCandidateIds { get; } = [];

    public PendingCorporateAssetTransfer? PendingCorporateAssetTransfer { get; set; }

    public Guid? PendingCorporateDropTargetId { get; set; }

    [JsonIgnore]
    public string PendingCorporateRemovalQuestion { get; set; } = string.Empty;

    public List<Guid> PendingCorporateDropCandidateIds { get; } = [];

    public List<string> PendingCorporateMemoLines { get; } = [];

    public DateTimeOffset LoginTime { get; } = DateTimeOffset.UtcNow;
}

public sealed record PortTradeState(
    string Product,
    bool BuyingFromPort,
    int DefaultQuantity,
    int UnitPrice,
    int Quantity = 0,
    long CurrentQuote = 0,
    long AcceptancePrice = 0,
    long LastOffer = 0,
    int OfferRound = 0,
    bool FinalOffer = false,
    int ProductIndex = 0,
    int TradeSequenceIndex = 0,
    int FinalOfferRound = 0,
    int MaximumChangePercent = 0,
    double HiddenUnitPrice = 0,
    int QuoteVariance = 0,
    int BasePriceVariation = 0);

public sealed record PendingPlanetaryPortTrade(
    string PlanetName,
    long PlanetRegistryNumber = 0,
    int ProductIndex = -1,
    string Product = "",
    int DefaultQuantity = 0,
    int UnitPrice = 0,
    int Quantity = 0,
    long CurrentQuote = 0,
    long AcceptancePrice = 0,
    long LastOffer = 0,
    int OfferRound = 0,
    bool FinalOffer = false,
    int FinalOfferRound = 0,
    int MaximumChangePercent = 0,
    double HiddenUnitPrice = 0,
    int QuoteVariance = 0,
    int BasePriceVariation = 0);

internal sealed record PendingHailingFrequencyReturn(
    PromptMode PromptMode,
    PromptMode ReturnPromptMode,
    Guid? TargetId,
    string TargetName,
    string Query,
    string? OneShotMessage);

public sealed record PendingPortTheft(string Product = "");

public sealed record PendingPortAttack(
    long SectorId,
    long RemainingDefensePoints,
    double DefensiveOdds = 1.0d);

public sealed class TavernTriCronGame
{
    public int RoundNumber { get; set; } = 1;

    public int CronIndex { get; set; }

    public int CurrentCron { get; set; }

    public long Stake { get; set; }

    public long Jackpot { get; set; }

    public int ChampionScore { get; set; }

    public int[] PlayerDigits { get; } = [-1, -1, -1];

    public int[] DealerDigits { get; } = [-1, -1, -1];

    public int PlayerTotal { get; set; }

    public int DealerTotal { get; set; }
}

public sealed record PlayerMailMessage(
    string Sender,
    DateTimeOffset ReceivedAt,
    IReadOnlyList<string> Lines);

public sealed record LimpetAttachmentState(
    Guid? OwnerPlayerId,
    int? OwnerCorporationNumber,
    string OwnerName);

public sealed class PlayerShipState
{
    public PlayerShipState(int id, string name, string type, long sectorId)
    {
        Id = id;
        Name = name;
        Type = type;
        SectorId = sectorId;
    }

    public int Id { get; }

    public string Name { get; set; }

    public string Type { get; set; }

    public long SectorId { get; set; }

    public bool IsCorporate { get; set; }

    public int Holds { get; set; } = 20;

    public int MaxHolds { get; set; } = 175;

    public int FuelOre { get; set; }

    public int Organics { get; set; }

    public int Equipment { get; set; }

    public int Colonists { get; set; }

    public long Fighters { get; set; } = 100;

    public long MaxFighters { get; set; } = 8_000;

    public long MaxFightersPerAttack { get; set; } = 750;

    public double OffensiveOdds { get; set; } = 1.0d;

    public double DefensiveOdds { get; set; } = 1.5d;

    public int TurnsPerWarp { get; set; } = 1;

    public long Shields { get; set; }

    public long MaxShields { get; set; } = 4_000;

    public int PhotonMissiles { get; set; }

    public int ArmidMines { get; set; }

    public int LimpetMines { get; set; }

    public int LimpetsAttached { get; set; }

    public List<LimpetAttachmentState> LimpetAttachments { get; set; } = [];

    public int GenesisTorpedoes { get; set; }

    public int AtomicDetonators { get; set; }

    public int MarkerBeacons { get; set; }

    public int CorbomiteDevices { get; set; }

    public int CloakingDevices { get; set; }

    public int EtherProbes { get; set; }

    public int MineDisruptors { get; set; }

    public bool PlanetScanner { get; set; }

    public bool PsychicProbe { get; set; }

    public int TransWarpDrive { get; set; }

    public string LongRangeScanner { get; set; } = "None";

    public bool CanLandOnPlanets { get; set; } = true;

    public bool HasEscapePod { get; set; } = true;

    public bool IsEscapePod { get; set; }

    public bool HasInterdictorGenerator { get; set; }

    public bool InterdictorActive { get; set; }

    public DateTimeOffset? InterdictorReadyAtUtc { get; set; }

    public bool InterdictorActivationPending { get; set; }

    public int TransportRange { get; set; } = 5;

    public string Password { get; set; } = string.Empty;

    public DateTimeOffset BuiltAtUtc { get; set; }

    public int PortedCount { get; set; }

    public int KillCount { get; set; }
}

public sealed record ShipClassDefinition(
    string Key,
    string Name,
    long Price,
    int StartHolds,
    int MaxHolds,
    long MaxFighters,
    long MaxShields,
    bool HasTransWarp,
    bool HasPlanetScanner,
    string LongRangeScanner,
    bool CanLandOnPlanets = true,
    bool HasPhotonMissiles = false,
    int CategoryNumber = 0,
    string CatalogKey = "",
    int CatalogPage = 1,
    bool IsForSale = true,
    int TransportRange = 5,
    long MaxFightersPerAttack = 750,
    double OffensiveOdds = 1.0d,
    double DefensiveOdds = 1.5d,
    bool HasInterdictorGenerator = false,
    bool HasEscapePod = true,
    bool IsEscapePod = false,
    bool RequiresFederalCommission = false,
    long RequiredExperience = 0,
    int TurnsPerWarp = 1,
    string AlienRace = "",
    long BasicHoldCost = 10_000,
    long MainDriveCost = 1_000,
    long ComputerCost = 20_300,
    long ShipHullCost = 10_000,
    int MineMaximum = 50,
    int BeaconMaximum = 50,
    int GenesisMaximum = -1,
    int PhotonMaximum = 0,
    int EtherProbeMaximum = 25,
    int CloakMaximum = 5,
    int AtomicDetonatorMaximum = 5,
    int CorbomiteMaximum = 3_000,
    int MineDisruptorMaximum = 10,
    bool RequiresCorporation = false,
    bool RequiresCeo = false,
    bool IsGuardian = false,
    bool IsExchangeable = true,
    bool IsFunctional = true,
    bool IsUnique = false,
    bool IsAvailable = true,
    int AlienRoleMask = 0x1111,
    int DeploymentMode = 0,
    bool HasFusionDrive = false,
    bool HasCombatScanner = false,
    string LibramDescription = "",
    string NameMarkup = "",
    string ShipMaker = "",
    int EscapePodCategoryNumber = 0)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Key) || string.IsNullOrWhiteSpace(Name))
        {
            throw new ArgumentException("Ship key and name cannot be empty.");
        }

        if (Price < 0 || StartHolds < 0 || MaxHolds < StartHolds || MaxHolds > byte.MaxValue ||
            MaxFighters < 0 || MaxShields < 0 || MaxFightersPerAttack < 0 ||
            !double.IsFinite(OffensiveOdds) || !double.IsFinite(DefensiveOdds) ||
            OffensiveOdds <= 0 || DefensiveOdds <= 0 ||
            TurnsPerWarp is < 1 or > byte.MaxValue || TransportRange < 0 ||
            AlienRoleMask is < 0 or > ushort.MaxValue ||
            DeploymentMode is < 0 or > 2 || EscapePodCategoryNumber is < 0 or > byte.MaxValue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(Name),
                $"Ship class '{Name}' contains invalid capacity, combat, or movement values.");
        }

        ArgumentNullException.ThrowIfNull(LongRangeScanner);
        if (!LongRangeScanner.Equals("None", StringComparison.OrdinalIgnoreCase) &&
            !LongRangeScanner.Equals("Density", StringComparison.OrdinalIgnoreCase) &&
            !LongRangeScanner.Equals("Holo", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentOutOfRangeException(
                nameof(LongRangeScanner),
                "Long-range scanner must be None, Density, or Holo.");
        }

        var maxima = new[]
        {
            MineMaximum,
            BeaconMaximum,
            GenesisMaximum,
            PhotonMaximum,
            EtherProbeMaximum,
            CloakMaximum,
            AtomicDetonatorMaximum,
            CorbomiteMaximum,
            MineDisruptorMaximum
        };
        if (maxima.Any(value => value < -1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(Name),
                $"Ship class '{Name}' contains an invalid equipment maximum.");
        }
    }
}

public sealed record PendingRefitPurchase(int MaximumQuantity, long UnitPrice);

public sealed record PendingHardwarePurchase(
    string Key,
    string Name,
    int UnitPrice,
    int MaxQuantity,
    int CurrentQuantity,
    bool IsBoolean = false,
    string? BooleanValue = null);

public sealed record PendingFighterTransfer(
    bool Leaving,
    int Quantity = 0,
    string Owner = "yours",
    bool UsesDesiredSectorCount = false,
    int? MaximumQuantity = null,
    int? OwnerCorporationNumber = null);

public sealed record PendingFighterToll(
    long SectorId,
    long Credits,
    Guid? OwnerPlayerId,
    int? OwnerCorporationNumber,
    Guid? OwnerAlienId,
    string LegacyOwner);

public sealed record PendingMineTransfer(string MineType, bool Leaving, int Quantity = 0, string Owner = "yours");

public sealed record PendingTraderNameSelection(PromptMode PromptMode, string Query, Guid CandidateId, string CandidateName);

public sealed record PendingStarportConstruction(
    int Choice,
    PortProduct? Product = null,
    int? MaximumUpgradeUnits = null);

public sealed record PendingPlanetProductTransfer(
    bool Taking,
    string Product = "",
    int? MaximumQuantity = null,
    int? DefaultQuantity = null);

public sealed record PendingPlanetFighterTransfer(bool Taking, long? MaximumQuantity = null);

public sealed record PendingPlanetColonistTransfer(bool Taking, string Product = "", int? MaximumQuantity = null);

public sealed record PendingCitadelTreasuryTransfer(
    bool ToTreasury,
    long MaximumAmount);

public sealed record PendingCorporateCreditTransfer(
    Guid TargetId,
    bool ToTarget,
    long MaximumAmount);

public enum CorporateAssetType
{
    Fighters,
    Shields,
    ArmidMines,
    LimpetMines
}

public sealed record PendingCorporateAssetTransfer(
    Guid TargetId,
    CorporateAssetType AssetType,
    bool ToTarget,
    long MaximumAmount);

public sealed record PendingCitadelUpgrade(
    int TargetLevel,
    string SystemName,
    int RequiredColonists,
    int RequiredFuelOre,
    int RequiredOrganics,
    int RequiredEquipment,
    int BuildDays);
