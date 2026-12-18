using System.Globalization;
using System.Security;
using System.Text;
using OpenTW.Core;
using OpenTW.Core.Output;
using OpenTW.Protocol.Output;

namespace OpenTW.Protocol;

public sealed partial class OpenTwSession
{
    private const int PostGameEntryPaddingFields = 5;
    private static readonly TimeSpan ServerMenuTriggerArmDelay = TimeSpan.FromMilliseconds(50);
    public static readonly TimeSpan DefaultInactivityWarningDelay = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan InactivityGracePeriod = TimeSpan.FromMinutes(1);

    private readonly IReadOnlyDictionary<string, OpenTwGame> _games;
    private readonly bool _requireAccountPasswords;
    private readonly bool _presentStartupSequence;
    private readonly bool _basicCrawlerMenuPresentation;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _inactivityWarningDelay;
    private readonly Guid _sessionId = Guid.NewGuid();
    private readonly object _inactivityLock = new();
    private readonly object _pendingOutputOrderLock = new();
    private OpenTwGame? _activeGame;
    private OpenTwGame? _pendingGame;
    private PlayerState? _player;
    private SessionMode _mode = SessionMode.AwaitingName;
    private string _requestedName = "Trader";
    private bool _compatibilityGameMenuRequested;
    private int _postGameEntryPaddingFieldsRemaining;
    private bool _isSinkingPostGameEntryText;
    private bool _pendingShowTodaysLog;
    private bool _pendingSinkPostGameEntryPadding;
    private bool _establishingLegacyPassword;
    private bool _acceptSingleCorporationAccessOffer;
    private string _pendingAccountPassword = string.Empty;
    private int _failedAccountPasswordAttempts;
    private string _pendingTraderAlias = string.Empty;
    private string _pendingShipName = string.Empty;
    private NewPlayerStarterShipOffer? _pendingNewPlayerStarterShip;
    private NewPlayerHomePlanetOffer? _pendingNewPlayerHomePlanet;
    private PendingGameEntryContinuation? _pendingGameEntryContinuation;
    private DateTimeOffset _lastActivityAtUtc;
    private bool _inactivityWarningIssued;
    private int _inactivityWarningStage;
    private bool _inactivityDisconnectIssued;
    private bool _submittedResponsePending;
    private DateTimeOffset? _dailyPlayTimeAccountedAtUtc;
    private long _dailyPlayTimeAccountedThisSessionMilliseconds;
    private readonly Queue<PendingSessionOutput> _pendingSessionOutput = new();
    private readonly Queue<TerminalOutput> _pendingDisplayPages = new();
    private readonly IClientOutputRenderer _ansiOutputRenderer;
    private readonly Func<string, bool> _gameAdmissionAllowed;
    private readonly Func<OpenTwGame, ClientMapDescriptor?>? _clientMapDescriptorProvider;

    public OpenTwSession(
        IReadOnlyDictionary<string, OpenTwGame> games,
        bool requireAccountPasswords = false,
        TimeProvider? timeProvider = null,
        TimeSpan? inactivityWarningDelay = null,
        bool presentStartupSequence = false,
        Func<string, bool>? gameAdmissionAllowed = null,
        Func<OpenTwGame, ClientMapDescriptor?>? clientMapDescriptorProvider = null,
        Func<string>? serverNameProvider = null,
        int maximumSessions = 1_000,
        Func<IReadOnlyList<ServerPlayerPresence>>? publicPresenceProvider = null,
        Func<bool>? publicOnlineNamesVisibleProvider = null,
        bool basicCrawlerMenuPresentation = false)
    {
        _games = games;
        _requireAccountPasswords = requireAccountPasswords;
        _presentStartupSequence = presentStartupSequence;
        _basicCrawlerMenuPresentation = basicCrawlerMenuPresentation;
        _serverNameProvider = serverNameProvider ?? (() => "OpenTW");
        _maximumSessions = maximumSessions;
        _publicPresenceProvider = publicPresenceProvider;
        _publicOnlineNamesVisibleProvider = publicOnlineNamesVisibleProvider ?? (() => true);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _inactivityWarningDelay = inactivityWarningDelay ?? DefaultInactivityWarningDelay;
        _ansiOutputRenderer = AsciiClientOutputRenderer.CreateAnsi(
            ResolveShipNameMarkup,
            ResolvePlanetNameMarkup);
        _gameAdmissionAllowed = gameAdmissionAllowed ?? (_ => true);
        _clientMapDescriptorProvider = clientMapDescriptorProvider;
        if (_inactivityWarningDelay <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(inactivityWarningDelay),
                "The inactivity warning delay must be greater than zero.");
        }

        _lastActivityAtUtc = _timeProvider.GetUtcNow();
    }

    public TerminalOutput ConnectedOutput()
    {
        return TerminalOutput.FromText(
            ConnectionDetectedOutput().ToPlainText() +
            LoginNamePromptOutput().ToPlainText());
    }

    public TerminalOutput ConnectionDetectedOutput()
    {
        return TerminalOutput.FromText("Telnet connection detected.\n\r\n\r");
    }

    public TerminalOutput LoginNamePromptOutput()
    {
        return TerminalOutput.FromText("Please enter your name (ENTER for none): ");
    }

    public string ConnectedText()
    {
        return ConnectedOutput().ToPlainText();
    }

    public bool AnsiGraphicsEnabled => _player?.AnsiGraphicsEnabled ?? true;

    public Guid SessionId => _sessionId;

    public string? ActiveGameKey => _activeGame?.Key;

    public string? PendingGameKey => _pendingGame?.Key;

    public string TraderName => _player?.Name ?? _requestedName;

    public string State => _mode.ToString();

    public IClientOutputRenderer OutputRenderer =>
        _basicCrawlerMenuPresentation || !AnsiGraphicsEnabled
            ? AsciiClientOutputRenderer.Plain
            : _ansiOutputRenderer;

    public int LatencyMilliseconds => _activeGame?.GameplayRules.LatencyMilliseconds ?? 0;

    public int InputBandwidthBitsPerSecond =>
        (_activeGame ?? _pendingGame)?.GameplayRules.InputBandwidthBitsPerSecond ??
        GameplayRuleSettings.DefaultInputBandwidthBitsPerSecond;

    public int OutputBandwidthBitsPerSecond =>
        (_activeGame ?? _pendingGame)?.GameplayRules.OutputBandwidthBitsPerSecond ??
        GameplayRuleSettings.DefaultOutputBandwidthBitsPerSecond;

    private string? ResolveShipNameMarkup(string shipName)
    {
        var game = _activeGame ?? _pendingGame;
        if (game is null)
        {
            return null;
        }

        return game.ResolveShipNameMarkup(shipName);
    }

    private string? ResolvePlanetNameMarkup(string planetClassName)
    {
        var game = _activeGame ?? _pendingGame;
        if (game is null)
        {
            return null;
        }

        return game.ResolvePlanetNameMarkup(planetClassName);
    }

    public bool EchoCurrentBufferedInput =>
        InputMode is (InputDispatchMode.Line or
            InputDispatchMode.Password or
            InputDispatchMode.GameEntryMenuLine);

    public bool PreserveCommunicationInputEchoColor =>
        _player?.PromptMode is
            PromptMode.SubspaceMessage or
            PromptMode.FederationCommMessage or
            PromptMode.HailingFrequencyMessage;

    public string? GetInputEchoAnsiSequence(string text) => _player?.PromptMode switch
    {
        PromptMode.TransWarpConfirmation => "\u001b[0;1;36m",
        PromptMode.AutopilotConfirmation => "\u001b[0;35m",
        PromptMode.Computer => "\u001b[0;35m",
        PromptMode.Command => "\u001b[0;35m",
        PromptMode.GenesisPlanetName => "\u001b[0;33m",
        PromptMode.StarportName => "\u001b[0;32m",
        PromptMode.TavernGrimyTraderTopic => "\u001b[0;33m",
        PromptMode.ComputerShipPassword => "\u001b[0;1;44m",
        PromptMode.ComputerCourseStartSector or PromptMode.ComputerCourseDestinationSector or
            PromptMode.ComputerPortReportSector or PromptMode.ComputerInterSectorWarps => "\u001b[0;1;33m",
        PromptMode.SectorFighterAction or PromptMode.MineQuantity => "\u001b[0;1;33m",
        PromptMode.SectorFighterQuantity when _player?.PendingFighterTransfer?.Leaving == true => "\u001b[0;1;33m",
        _ => null
    };

    public bool PreserveLeadingSpaceInBufferedInput => _player?.PromptMode is
        PromptMode.StarportName or
        PromptMode.BeaconText or
        PromptMode.SubspaceMessage or
        PromptMode.FederationCommMessage or
        PromptMode.HailingFrequencyMessage or
        PromptMode.ComputerAnnouncement or
        PromptMode.ComputerSendMailBody or
        PromptMode.CorporateCreateName or
        PromptMode.CorporateMemo or
        PromptMode.ShipyardBuyName or
        PromptMode.ShipyardReregisterName or
        PromptMode.UndergroundAliasName or
        PromptMode.TavernConversationRemark or
        PromptMode.TavernWallLine or
        PromptMode.TavernAnnouncementLine or
        PromptMode.TavernGrimyTraderTopic or
        PromptMode.TavernGrimyTraderName;

    public string ImmediateBufferedInputCommands => _player?.PromptMode switch
    {
        PromptMode.TransporterShip => "IQ",
        PromptMode.TransporterDetailsShip => "Q",
        _ => string.Empty
    };

    public NumericInputRange? CurrentNumericInputRange =>
        _mode == SessionMode.InGame && _pendingDisplayPages.Count == 0 &&
        _activeGame is not null && _player is not null
            ? _activeGame.GetNumericInputRange(_player)
            : null;

    public int? CurrentTextInputMaximumLength =>
        _mode == SessionMode.InGame && _pendingDisplayPages.Count == 0 &&
        _player is not null
            ? _player.PromptMode switch
            {
                PromptMode.ComputerSettingsAccountNewPassword or PromptMode.ComputerSettingsAccountPasswordConfirmation or
                    PromptMode.CorporateCreatePassword or PromptMode.CorporateJoinPassword or PromptMode.CorporateSecurityPassword => 8,
                PromptMode.ComputerShipPassword or PromptMode.TransporterPassword or PromptMode.TowShipPassword or
                    PromptMode.CitadelShipExchangePassword or PromptMode.ShipyardSellPassword or PromptMode.ShipyardBuyPassword => 10,
                PromptMode.TavernGrimyTraderTopic => 15,
                PromptMode.UndergroundPassword or PromptMode.UndergroundPasswordChange => 25,
                PromptMode.ShipyardBuyName or PromptMode.ShipyardReregisterName => 30,
                PromptMode.CorporateCreateName or PromptMode.GenesisPlanetName or PromptMode.StarportName or
                    PromptMode.BeaconText or PromptMode.UndergroundAliasName => 41,
                PromptMode.TavernConversationRemark or PromptMode.TavernWallLine or PromptMode.TavernAnnouncementLine => 79,
                PromptMode.ComputerAnnouncement => 155,
                PromptMode.SubspaceMessage when _player.PendingSubspaceSingleLineMessage => 155,
                PromptMode.FederationCommMessage when _player.PendingFederationSingleLineMessage => 155,
                PromptMode.FedPoliceClaimTrader or
                    PromptMode.UndergroundClaimTrader or PromptMode.UndergroundContractTrader or
                    PromptMode.TavernGrimyTraderName or PromptMode.StardockBankTransferRecipient or
                    PromptMode.TowMannedTrader or PromptMode.ComputerSendMailRecipient or
                    PromptMode.HailingFrequencyTarget when !_player.IsConfirmingTraderName => 41,
                _ => null
            }
            : null;

    public bool CurrentInputAllowsGlobalCommands =>
        _mode != SessionMode.InGame || _player?.PromptMode is not (
            PromptMode.SubspaceMessage or PromptMode.FederationCommMessage or PromptMode.HailingFrequencyMessage or
            PromptMode.ComputerAnnouncement or PromptMode.ComputerSendMailBody or PromptMode.CorporateMemo or
            PromptMode.TavernConversationRemark or PromptMode.TavernWallLine or PromptMode.TavernAnnouncementLine);

    public char? GameEntryDuplicatePrefix =>
        InputMode == InputDispatchMode.GameEntryMenuLine &&
        _pendingGame?.Key.Length > 0
            ? char.ToUpperInvariant(_pendingGame.Key[0])
            : null;

    // Game-entry selectors plus the raw and crawler-report commands.
    // A is appended only when a distinct startup announcement exists.
    public string GameEntryAcceptedCharacters =>
        HasStartupAnnouncement(_pendingGame) ? "TIHSXM*$A" : "TIHSXM*$";

    public bool SuppressInlineTerminatorAfterImmediateInput =>
        _pendingDisplayPages.Count > 0 ||
        _player?.PromptMode is PromptMode.TransporterShip or PromptMode.TransporterDetailsShip ||
        (_player is null && _mode is
            SessionMode.GameLogConfirmation or
            SessionMode.NewCharacterConfirmation or
            SessionMode.NewAccountObserverConfirmation or
            SessionMode.NewAccountAliasConfirmation or
                SessionMode.NewAccountShipNameConfirmation) ||
        _mode == SessionMode.ReplacementShipNameConfirmation;

    public string InputContextKey =>
        _pendingDisplayPages.Count > 0
            ? $"{_mode}:Pause"
            :
        _player is null
            ? _mode.ToString()
            : $"{_mode}:{_player.PromptMode}";

    public void RegisterActivity()
    {
        lock (_inactivityLock)
        {
            _lastActivityAtUtc = _timeProvider.GetUtcNow();
            _inactivityWarningIssued = false;
            _inactivityWarningStage = 0;
            _inactivityDisconnectIssued = false;
        }
    }

    public bool TryGetInactivityResponse(out SessionResponse response)
    {
        lock (_pendingOutputOrderLock)
        {
            if (_submittedResponsePending)
            {
                response = new SessionResponse(TerminalOutput.Empty);
                return false;
            }
            return TryGetInactivityResponseCore(out response);
        }
    }

    private bool TryGetInactivityResponseCore(out SessionResponse response)
    {
        if (TryExitForDailyTimeLimit(out response))
        {
            return true;
        }

        lock (_inactivityLock)
        {
            var idleDuration = _timeProvider.GetUtcNow() - _lastActivityAtUtc;
            var selectedGame = _activeGame ?? _pendingGame;
            if (selectedGame is not null)
            {
                var timeout = TimeSpan.FromSeconds(
                    selectedGame.GameplayRules.InactivityTimeoutSeconds);
                if (idleDuration >= timeout)
                {
                    if (_inactivityDisconnectIssued)
                    {
                        response = new SessionResponse(TerminalOutput.Empty);
                        return false;
                    }

                    _inactivityDisconnectIssued = true;
                    response = new SessionResponse(TerminalOutput.Empty, Disconnect: true);
                    return true;
                }

                var secondsRemaining = (int)Math.Ceiling((timeout - idleDuration).TotalSeconds);
                var warningStage = secondsRemaining <= 10
                    ? 3
                    : secondsRemaining <= 30
                        ? 2
                        : secondsRemaining <= 60
                            ? 1
                            : 0;
                if (warningStage <= _inactivityWarningStage)
                {
                    response = new SessionResponse(TerminalOutput.Empty);
                    return false;
                }

                _inactivityWarningStage = warningStage;
                var warning = warningStage switch
                {
                    1 => "  Your session will be terminated in Sixty seconds.",
                    2 => "  You now have Thirty seconds until termination.",
                    3 => "  Only TEN seconds remain.  Session termination is imminent.",
                    _ => string.Empty
                };
                response = new SessionResponse(
                    TerminalOutput.FromText("\r\nINACTIVITY WARNING:\r\n" +
                    warning + "\r\n\r\n").Append(RenderCurrentPromptOutput()));
                return true;
            }

            if (idleDuration < _inactivityWarningDelay)
            {
                response = new SessionResponse(TerminalOutput.Empty);
                return false;
            }

            if (!_inactivityWarningIssued)
            {
                _inactivityWarningIssued = true;
                response = new SessionResponse(
                    TerminalOutput.FromText("\r\nINACTIVITY WARNING:\r\n" +
                    "  Your session will be terminated in Sixty seconds.\r\n\r\n").Append(RenderCurrentPromptOutput()));
                return true;
            }

            if (_inactivityDisconnectIssued ||
                idleDuration < _inactivityWarningDelay + InactivityGracePeriod)
            {
                response = new SessionResponse(TerminalOutput.Empty);
                return false;
            }

            _inactivityDisconnectIssued = true;
            response = new SessionResponse(TerminalOutput.Empty, Disconnect: true);
            return true;
        }
    }

    public bool TryDequeuePendingOutput(out TerminalOutput output)
    {
        lock (_pendingOutputOrderLock)
        {
            if (_submittedResponsePending)
            {
                output = TerminalOutput.Empty;
                return false;
            }

            if (_pendingSessionOutput.Count > 0)
            {
                var pendingOutput = _pendingSessionOutput.Peek();
                if (pendingOutput.ReadyAtUtc > _timeProvider.GetUtcNow())
                {
                    output = TerminalOutput.Empty;
                    return false;
                }

                output = _pendingSessionOutput.Dequeue().Output;
                return true;
            }

            var activeGame = _activeGame;
            var player = _player;
            if (activeGame is null || player is null)
            {
                output = TerminalOutput.Empty;
                return false;
            }

            if (TryExitForDailyTimeLimit(out var timeLimitResponse))
            {
                output = timeLimitResponse.Output;
                return true;
            }

            if (!activeGame.TryDequeueSessionNotification(
                    player,
                    _sessionId,
                    out output,
                    out var exitToGameMenu,
                    gameplayReady: _mode == SessionMode.InGame && _pendingDisplayPages.Count == 0))
            {
                return false;
            }

            if (!exitToGameMenu)
            {
                return true;
            }

            CommitDailyPlayTime(applyMinimumLoginCharge: true);
            activeGame.Leave(player, _sessionId);
            ClearPendingGameEntry();
            _pendingDisplayPages.Clear();
            _pendingSessionOutput.Clear();
            _postGameEntryPaddingFieldsRemaining = 0;
            _isSinkingPostGameEntryText = false;
            _activeGame = null;
            _player = null;
            _mode = _presentStartupSequence
                ? SessionMode.GameEntryMenu
                : SessionMode.GameMenu;
            if (_presentStartupSequence)
            {
                _pendingGame = activeGame;
            }
            output = new TerminalOutputBuilder()
                .AppendOutput(output)
                .AppendText(_presentStartupSequence
                    ? RenderGameEntryMenu(activeGame)
                    : RenderGameMenu())
                .ToOutput();
            return true;
        }
    }

    public void BeginSubmittedResponse()
    {
        lock (_pendingOutputOrderLock)
        {
            _submittedResponsePending = true;
        }
    }

    public void EndSubmittedResponse()
    {
        lock (_pendingOutputOrderLock)
        {
            _submittedResponsePending = false;
        }
    }

    public InputDispatchMode InputMode
    {
        get
        {
            if (_pendingDisplayPages.Count > 0)
            {
                return InputDispatchMode.Pause;
            }

            if (_mode is SessionMode.AwaitingName or SessionMode.ReplacementShipName)
            {
                return InputDispatchMode.Line;
            }

            if (_mode == SessionMode.GameMenu)
            {
                return InputDispatchMode.SingleCharacter;
            }

            if (_mode == SessionMode.GameDescriptions)
            {
                return InputDispatchMode.SingleCharacter;
            }

            if (_mode == SessionMode.GameStats)
            {
                return InputDispatchMode.SingleCharacter;
            }

            if (_mode == SessionMode.GameEntryMenu)
            {
                return InputDispatchMode.GameEntryMenuLine;
            }

            if (_mode == SessionMode.GameLogConfirmation)
            {
                return InputDispatchMode.YesNo;
            }

            if (_mode == SessionMode.NewCharacterConfirmation)
            {
                return InputDispatchMode.YesNo;
            }

            if (_mode == SessionMode.NewAccountObserverConfirmation)
            {
                return InputDispatchMode.YesNo;
            }

            if (_mode == SessionMode.NewAccountAliasChoice)
            {
                return InputDispatchMode.SingleCharacterOrEnter;
            }

            if (_mode is SessionMode.NewAccountAliasConfirmation or
                SessionMode.NewAccountShipNameConfirmation or
                SessionMode.ReplacementShipNameConfirmation)
            {
                return InputDispatchMode.YesNo;
            }

            if (_mode is SessionMode.NewAccountAliasName or
                SessionMode.NewAccountShipName or
                SessionMode.NewAccountHomePlanetName)
            {
                return InputDispatchMode.Line;
            }

            if (_mode == SessionMode.SingleCorporationJoinConfirmation)
            {
                return InputDispatchMode.YesNo;
            }

            if (_mode == SessionMode.GameEntryMailboxPause)
            {
                return InputDispatchMode.Pause;
            }

            if (_mode == SessionMode.FutureDatedGameEntryPause)
            {
                return InputDispatchMode.Pause;
            }

            if (_mode is SessionMode.GameEntryMailboxDeleteConfirmation or
                SessionMode.GameEntryAvoidClearSomeConfirmation or
                SessionMode.GameEntryAvoidClearAllConfirmation)
            {
                return InputDispatchMode.YesNo;
            }

            if (_mode == SessionMode.GameEntryAvoidClearSector)
            {
                return InputDispatchMode.Line;
            }

            if (_mode is SessionMode.AccountPassword or
                SessionMode.NewAccountPassword or
                SessionMode.NewAccountPasswordConfirmation)
            {
                return InputDispatchMode.Password;
            }

            if (_player?.IsConfirmingTraderName == true)
                return InputDispatchMode.YesNo;

            return _player?.PromptMode switch
            {
                PromptMode.Command => InputDispatchMode.CommandPrompt,
                PromptMode.CommandDisplayMenuConfirmation => InputDispatchMode.YesNo,
                PromptMode.MoveDestination => InputDispatchMode.Line,
                PromptMode.TransWarpConfirmation => InputDispatchMode.YesNo,
                PromptMode.TransWarpAllSystemsReady => InputDispatchMode.YesNo,
                PromptMode.BlindTransWarpConfirmation => InputDispatchMode.YesNo,
                PromptMode.AvoidedSectorConfirmation => InputDispatchMode.YesNo,
                PromptMode.MinedSectorAvoidConfirmation => InputDispatchMode.YesNo,
                PromptMode.ScanSelection => InputDispatchMode.SingleCharacter,
                PromptMode.AutopilotConfirmation => InputDispatchMode.SingleCharacter,
                PromptMode.AutopilotStop => InputDispatchMode.SingleCharacter,
                PromptMode.AutopilotExpressConfirmation => InputDispatchMode.SingleCharacter,
                PromptMode.AutopilotPortShutdownConfirmation => InputDispatchMode.SingleCharacter,
                PromptMode.AttackInstructions => InputDispatchMode.SingleCharacter,
                PromptMode.AttackMacroQuantitySink => InputDispatchMode.Line,
                PromptMode.MarkerBeaconDestroyConfirmation => InputDispatchMode.YesNo,
                PromptMode.HostileFighterOption => InputDispatchMode.SingleCharacter,
                PromptMode.HostileFighterAttackQuantity => InputDispatchMode.Line,
                PromptMode.HostileFighterTollConfirmation => InputDispatchMode.YesNo,
                PromptMode.HostileFighterSurrenderConfirmation => InputDispatchMode.YesNo,
                PromptMode.PlayerAttackConfirmation => InputDispatchMode.YesNo,
                PromptMode.PlayerAttackQuantity => InputDispatchMode.Line,
                PromptMode.ClassicFerrengiContact => InputDispatchMode.SingleCharacter,
                PromptMode.SectorFighterAction => InputDispatchMode.CommandPrompt,
                PromptMode.SectorFighterQuantity => InputDispatchMode.CommandPrompt,
                PromptMode.SectorFighterOwner => InputDispatchMode.SingleCharacter,
                PromptMode.SectorFighterDisposition => InputDispatchMode.SingleCharacter,
                PromptMode.DeployedMineScanSelection => InputDispatchMode.SingleCharacter,
                PromptMode.MineType => InputDispatchMode.SingleCharacter,
                PromptMode.MineOwner => InputDispatchMode.SingleCharacter,
                PromptMode.MineQuantity => InputDispatchMode.Line,
                PromptMode.EtherProbeDestination => InputDispatchMode.Line,
                PromptMode.StarportChoice => InputDispatchMode.SingleCharacter,
                PromptMode.StarportBuildConfirmation => InputDispatchMode.YesNo,
                PromptMode.StarportName => InputDispatchMode.Line,
                PromptMode.StarportUpgradeQuantity => InputDispatchMode.Line,
                PromptMode.GenesisLaunchConfirmation => InputDispatchMode.YesNo,
                PromptMode.GenesisOverloadAbortConfirmation => InputDispatchMode.YesNo,
                PromptMode.GenesisPlanetName => InputDispatchMode.Line,
                PromptMode.GenesisPlanetOwner => InputDispatchMode.SingleCharacter,
                PromptMode.BeaconText => InputDispatchMode.Line,
                PromptMode.BeaconConfirmation => InputDispatchMode.YesNo,
                PromptMode.OpenTwDocsInstructions => InputDispatchMode.YesNo,
                PromptMode.JettisonConfirmation => InputDispatchMode.YesNo,
                PromptMode.CommandInterdictorToggleConfirmation => InputDispatchMode.YesNo,
                PromptMode.GlobalMailboxCleanupConfirmation => InputDispatchMode.YesNo,
                PromptMode.SubspaceMessage => InputDispatchMode.Line,
                PromptMode.FederationCommMessage => InputDispatchMode.Line,
                PromptMode.HailingFrequencyTarget => InputDispatchMode.Line,
                PromptMode.HailingFrequencyConfirmation => InputDispatchMode.YesNo,
                PromptMode.HailingFrequencyMessage => InputDispatchMode.Line,
                PromptMode.Computer => InputDispatchMode.SingleCharacter,
                PromptMode.ComputerDisplayMenuConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerAnnouncement => InputDispatchMode.Line,
                PromptMode.ComputerAnnouncementConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerInterrogation when _player.PendingInterrogationStartSectorId is not null => InputDispatchMode.Line,
                PromptMode.ComputerInterrogation => InputDispatchMode.InterrogationPrompt,
                PromptMode.ComputerInterrogationRouteFrom => InputDispatchMode.Line,
                PromptMode.ComputerInterSectorWarps => InputDispatchMode.Line,
                PromptMode.ComputerInterrogationClearAvoidsConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerCourseStartSector => InputDispatchMode.Line,
                PromptMode.ComputerCourseDestinationSector => InputDispatchMode.Line,
                PromptMode.ComputerAvoidSector => InputDispatchMode.Line,
                PromptMode.ComputerAvoidClearSomeConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerAvoidClearAllConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerAvoidClearSector => InputDispatchMode.Line,
                PromptMode.ComputerKnownUniverseSelection => InputDispatchMode.SingleCharacter,
                PromptMode.ComputerTransWarpPreference => InputDispatchMode.YesNo,
                PromptMode.ComputerPortReportSector => InputDispatchMode.Line,
                PromptMode.ComputerRankList => InputDispatchMode.SingleCharacter,
                PromptMode.ComputerPlanetSpecSelection => InputDispatchMode.SingleCharacter,
                PromptMode.ComputerDailyLogSearch => InputDispatchMode.Line,
                PromptMode.ComputerDailyLogStampConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerReadMessagesDeleteConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerSendMailRecipient => InputDispatchMode.Line,
                PromptMode.ComputerSendMailRecipientConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerSendMailBody => InputDispatchMode.Line,
                PromptMode.ComputerSettings => InputDispatchMode.SingleCharacter,
                PromptMode.ComputerSettingsSubspaceChannel => InputDispatchMode.Line,
                PromptMode.ComputerSettingsAccountCurrentPassword => InputDispatchMode.Password,
                PromptMode.ComputerSettingsAccountNewPassword => InputDispatchMode.Password,
                PromptMode.ComputerSettingsAccountPasswordConfirmation => InputDispatchMode.Password,
                PromptMode.ComputerShipPassword => InputDispatchMode.Password,
                PromptMode.ComputerShipOwnership => InputDispatchMode.SingleCharacter,
                PromptMode.ComputerShipCatalogSelection => InputDispatchMode.SingleCharacter,
                PromptMode.ComputerSelfDestructConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerPhotonConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerPhotonSector => InputDispatchMode.Line,
                PromptMode.ComputerMineDisruptorConfirmation => InputDispatchMode.YesNo,
                PromptMode.ComputerMineDisruptorSector => InputDispatchMode.Line,
                PromptMode.NavPointSelection => InputDispatchMode.SingleCharacter,
                PromptMode.NavPointSettingsSelection => InputDispatchMode.SingleCharacter,
                PromptMode.NavPointSettingsSector => InputDispatchMode.Line,
                PromptMode.TransporterShip => InputDispatchMode.Line,
                PromptMode.TransporterDetailsShip => InputDispatchMode.Line,
                PromptMode.TransporterPassword => InputDispatchMode.Password,
                PromptMode.TowMannedConfirmation => InputDispatchMode.YesNo,
                PromptMode.TowMannedTrader => InputDispatchMode.Line,
                PromptMode.TowMannedTargetConfirmation => InputDispatchMode.SingleCharacter,
                PromptMode.TowShipSelection => InputDispatchMode.Line,
                PromptMode.TowShipPassword => InputDispatchMode.Password,
                PromptMode.PlanetLanding => InputDispatchMode.Line,
                PromptMode.TerraColonistAction => InputDispatchMode.SingleCharacter,
                PromptMode.TerraColonistQuantity => InputDispatchMode.Line,
                PromptMode.Planet => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetCitadelConstructionConfirmation => InputDispatchMode.YesNo,
                PromptMode.PlanetOwnership => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetMilitaryDisplay => InputDispatchMode.YesNo,
                PromptMode.PlanetMilitaryAction => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetMilitaryQuantity => InputDispatchMode.Line,
                PromptMode.PlanetColonistDisplay => InputDispatchMode.YesNo,
                PromptMode.PlanetColonistAction => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetColonistSelection => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetColonistQuantity => InputDispatchMode.Line,
                PromptMode.PlanetProductDisplay => InputDispatchMode.YesNo,
                PromptMode.PlanetProductAction => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetProductSelection => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetProductQuantity => InputDispatchMode.Line,
                PromptMode.PlanetPopulationDisplay => InputDispatchMode.YesNo,
                PromptMode.PlanetPopulationSelection => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetPopulationLevel => InputDispatchMode.Line,
                PromptMode.PlanetPopulationDestination => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetCombatOption => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetCombatAttackQuantity => InputDispatchMode.Line,
                PromptMode.PlanetaryAttack => InputDispatchMode.SingleCharacter,
                PromptMode.PlanetaryAttackColonistConfirmation => InputDispatchMode.YesNo,
                PromptMode.PlanetaryAttackColonistQuantity => InputDispatchMode.Line,
                PromptMode.PlanetaryAttackDetonationConfirmation => InputDispatchMode.YesNo,
                PromptMode.Citadel => InputDispatchMode.SingleCharacter,
                PromptMode.CitadelOvernightConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelOvernightTradeShipConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelTreasuryDirection => InputDispatchMode.SingleCharacter,
                PromptMode.CitadelTreasuryAmount => InputDispatchMode.Line,
                PromptMode.CitadelPlanetaryTransWarpDestination => InputDispatchMode.Line,
                PromptMode.CitadelPlanetaryTransWarpEngage => InputDispatchMode.YesNo,
                PromptMode.CitadelPlanetaryTransporterPurchaseConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelPlanetaryTransporterUpgradeConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelPlanetaryTransporterAvoidedConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelPlanetaryTransporterBlindConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelPlanetaryTransporterEngage => InputDispatchMode.YesNo,
                PromptMode.CitadelShieldConstructionConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelShieldTransferDirection => InputDispatchMode.SingleCharacter,
                PromptMode.CitadelShieldTransferToAmount => InputDispatchMode.Line,
                PromptMode.CitadelShieldTransferFromAmount => InputDispatchMode.Line,
                PromptMode.CitadelMilitaryReactionLevel => InputDispatchMode.Line,
                PromptMode.CitadelQCannonLevelSelection => InputDispatchMode.SingleCharacter,
                PromptMode.CitadelQCannonLevelAmount => InputDispatchMode.Line,
                PromptMode.CitadelUpgradeConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelInterdictorToggleConfirmation => InputDispatchMode.YesNo,
                PromptMode.CitadelShipExchangeTrader => InputDispatchMode.YesNo,
                PromptMode.CitadelShipExchangePassword => InputDispatchMode.Password,
                PromptMode.CitadelEmergencyLiftoffConfirmation => InputDispatchMode.YesNo,
                PromptMode.Corporate => InputDispatchMode.SingleCharacter,
                PromptMode.CorporateInstructionsConfirmation => InputDispatchMode.YesNo,
                PromptMode.CorporateListing => InputDispatchMode.SingleCharacter,
                PromptMode.CorporateCreateName => InputDispatchMode.Line,
                PromptMode.CorporateCreateNameConfirmation => InputDispatchMode.YesNo,
                PromptMode.CorporateCreatePassword => InputDispatchMode.Password,
                PromptMode.CorporateCreatePasswordConfirmation => InputDispatchMode.YesNo,
                PromptMode.CorporateJoinNumber => InputDispatchMode.Line,
                PromptMode.CorporateJoinPassword => InputDispatchMode.Password,
                PromptMode.CorporateLeaveConfirmation => InputDispatchMode.YesNo,
                PromptMode.CorporateCreditTargetConfirmation => InputDispatchMode.YesNo,
                PromptMode.CorporateCreditDirection => InputDispatchMode.SingleCharacter,
                PromptMode.CorporateCreditAmount => InputDispatchMode.Line,
                PromptMode.CorporateMineTransferType => InputDispatchMode.SingleCharacter,
                PromptMode.CorporateAssetTargetConfirmation => InputDispatchMode.YesNo,
                PromptMode.CorporateAssetDirection => InputDispatchMode.SingleCharacter,
                PromptMode.CorporateAssetAmount => InputDispatchMode.Line,
                PromptMode.CorporateSecurityPassword => InputDispatchMode.Password,
                PromptMode.CorporateSecurityPasswordConfirmation => InputDispatchMode.YesNo,
                PromptMode.CorporateDropMemberSelection => InputDispatchMode.Line,
                PromptMode.CorporateDropMemberConfirmation => InputDispatchMode.YesNo,
                PromptMode.CorporateMemo => InputDispatchMode.Line,
                PromptMode.StardockRebuildConfirmation => InputDispatchMode.YesNo,
                PromptMode.DestroyedPortDockingConfirmation => InputDispatchMode.YesNo,
                PromptMode.PortChoice => InputDispatchMode.SingleCharacter,
                PromptMode.PortQuantity => InputDispatchMode.Line,
                PromptMode.PortOffer => InputDispatchMode.Line,
                PromptMode.PortPlanetaryTradePlanet => InputDispatchMode.Line,
                PromptMode.PortPlanetaryTradeQuantity => InputDispatchMode.Line,
                PromptMode.PortPlanetaryTradeOffer => InputDispatchMode.Line,
                PromptMode.PortAttackConfirmation => InputDispatchMode.YesNo,
                PromptMode.PortAttackQuantity => InputDispatchMode.Line,
                PromptMode.PortThieveryAction => InputDispatchMode.SingleCharacter,
                PromptMode.PortThieveryProduct => InputDispatchMode.SingleCharacter,
                PromptMode.PortThieveryQuantity => InputDispatchMode.Line,
                PromptMode.PortRobAmount => InputDispatchMode.Line,
                PromptMode.PortRefitChoice => InputDispatchMode.SingleCharacter,
                PromptMode.PortLimpetRemovalConfirmation => InputDispatchMode.YesNo,
                PromptMode.Stardock => InputDispatchMode.SingleCharacter,
                PromptMode.StardockRussianRoulette => InputDispatchMode.SingleCharacter,
                PromptMode.StardockLimpetRemovalConfirmation => InputDispatchMode.YesNo,
                PromptMode.StardockSinglesBarConfirmation => InputDispatchMode.YesNo,
                PromptMode.CinePlex => InputDispatchMode.SingleCharacter,
                PromptMode.CinePlexPurchaseConfirmation => InputDispatchMode.YesNo,
                PromptMode.Shipyards => InputDispatchMode.SingleCharacter,
                PromptMode.ShipyardSellSelection => InputDispatchMode.Line,
                PromptMode.ShipyardSellPassword => InputDispatchMode.Password,
                PromptMode.ShipyardSellConfirmation => InputDispatchMode.YesNo,
                PromptMode.ShipyardTradeInConfirmation => InputDispatchMode.YesNo,
                PromptMode.ShipyardTradeInStillInterested => InputDispatchMode.YesNo,
                PromptMode.ShipyardReadyConfirmation => InputDispatchMode.YesNo,
                PromptMode.ShipyardBuySelection => InputDispatchMode.SingleCharacter,
                PromptMode.ShipyardBuyConfirmation => InputDispatchMode.YesNo,
                PromptMode.ShipyardBuyOwnership => InputDispatchMode.SingleCharacter,
                PromptMode.ShipyardBuyName => InputDispatchMode.Line,
                PromptMode.ShipyardBuyPasswordConfirmation => InputDispatchMode.YesNo,
                PromptMode.ShipyardBuyPassword => InputDispatchMode.Password,
                PromptMode.ShipyardShipCatalogSelection => InputDispatchMode.SingleCharacter,
                PromptMode.ShipyardReregisterConfirmation => InputDispatchMode.YesNo,
                PromptMode.ShipyardReregisterName => InputDispatchMode.Line,
                PromptMode.ShipyardReregisterNameConfirmation => InputDispatchMode.YesNo,
                PromptMode.ShipyardRefitChoice => InputDispatchMode.SingleCharacter,
                PromptMode.ShipyardCargoHolds => InputDispatchMode.Line,
                PromptMode.ShipyardCargoHoldsConfirmation => InputDispatchMode.YesNo,
                PromptMode.ShipyardFighters => InputDispatchMode.Line,
                PromptMode.ShipyardShields => InputDispatchMode.Line,
                PromptMode.Hardware => InputDispatchMode.SingleCharacter,
                PromptMode.HardwareQuantity => InputDispatchMode.Line,
                PromptMode.HardwareConfirmation => InputDispatchMode.YesNo,
                PromptMode.HardwareScannerChoice => InputDispatchMode.SingleCharacter,
                PromptMode.HardwareTransWarpChoice => InputDispatchMode.SingleCharacter,
                PromptMode.StardockBank => InputDispatchMode.SingleCharacter,
                PromptMode.StardockBankAmount => InputDispatchMode.Line,
                PromptMode.StardockBankTransferRecipient => InputDispatchMode.Line,
                PromptMode.StardockBankTransferAmount => InputDispatchMode.Line,
                PromptMode.FedPolice => InputDispatchMode.SingleCharacter,
                PromptMode.FedPoliceClaimTrader => InputDispatchMode.Line,
                PromptMode.FedPoliceBountyRank => InputDispatchMode.Line,
                PromptMode.FedPoliceBountyAmount => InputDispatchMode.Line,
                PromptMode.UndergroundPassword => InputDispatchMode.Password,
                PromptMode.UndergroundPasswordChangeConfirmation => InputDispatchMode.YesNo,
                PromptMode.UndergroundPasswordChange => InputDispatchMode.Password,
                PromptMode.Underground => InputDispatchMode.SingleCharacter,
                PromptMode.UndergroundClaimTrader => InputDispatchMode.Line,
                PromptMode.UndergroundContractTrader => InputDispatchMode.Line,
                PromptMode.UndergroundContractAmount => InputDispatchMode.Line,
                PromptMode.UndergroundAliasConfirmation => InputDispatchMode.YesNo,
                PromptMode.UndergroundAliasName => InputDispatchMode.Line,
                PromptMode.UndergroundAliasNameConfirmation => InputDispatchMode.YesNo,
                PromptMode.Tavern => InputDispatchMode.SingleCharacter,
                PromptMode.TavernBar => InputDispatchMode.YesNo,
                PromptMode.TavernFood => InputDispatchMode.YesNo,
                PromptMode.TavernConversation => InputDispatchMode.YesNo,
                PromptMode.TavernConversationRemark => InputDispatchMode.Line,
                PromptMode.TavernRestroomReadConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernWall => InputDispatchMode.SingleCharacter,
                PromptMode.TavernWallLine => InputDispatchMode.Line,
                PromptMode.TavernAnnouncementConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernAnnouncementLine => InputDispatchMode.Line,
                PromptMode.TavernTriCronInstructionsConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernTriCronPlayConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernTriCronPosition => InputDispatchMode.SingleCharacter,
                PromptMode.TavernTriCronPlayAgainConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernGrimyTraderTopic => InputDispatchMode.Line,
                PromptMode.TavernGrimyTraderTipConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernGrimyTraderTraceConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernGrimyTraderName => InputDispatchMode.Line,
                PromptMode.TavernGrimyTraderTracePaymentConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernGrimyTraderUndergroundConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernGrimyTraderUndergroundPaymentConfirmation => InputDispatchMode.YesNo,
                PromptMode.TavernGrimyTraderBribeAmount => InputDispatchMode.Line,
                PromptMode.LibramArchive => InputDispatchMode.SingleCharacter,
                PromptMode.LibramAlien => InputDispatchMode.SingleCharacter,
                PromptMode.LibramOrganization => InputDispatchMode.SingleCharacter,
                PromptMode.LibramRaceArchive => InputDispatchMode.SingleCharacter,
                PromptMode.LibramRaceShipDescription => InputDispatchMode.SingleCharacter,
                PromptMode.LibramRacePlanetDescription => InputDispatchMode.SingleCharacter,
                PromptMode.LibramMiscArchive => InputDispatchMode.SingleCharacter,
                PromptMode.LibramShipDescription => InputDispatchMode.SingleCharacter,
                PromptMode.LibramPlanetDescription => InputDispatchMode.SingleCharacter,
                PromptMode.QuitConfirmation => InputDispatchMode.QuitConfirmation,
                PromptMode.QuitCloakConfirmation => InputDispatchMode.YesNo,
                _ => InputDispatchMode.Line
            };
        }
    }

    public string CurrentPrompt => RenderCurrentPrompt();

    public bool AbortDisplayOnKeysAll => _player?.AbortDisplayOnKeysAll ?? false;

    public SessionResponse HandleLine(
        string line,
        bool pendingDisplayAbortRequested = false,
        bool pendingClientInputAvailable = false)
    {
        lock (_pendingOutputOrderLock)
            return HandleLineCore(line, pendingDisplayAbortRequested, pendingClientInputAvailable);
    }

    private SessionResponse HandleLineCore(
        string line,
        bool pendingDisplayAbortRequested,
        bool pendingClientInputAvailable)
    {
        RegisterActivity();
        if (_pendingDisplayPages.Count > 0)
        {
            return new SessionResponse(_pendingDisplayPages.Dequeue());
        }

        return _mode switch
        {
            SessionMode.AwaitingName => HandleName(line),
            SessionMode.GameMenu => HandleGameSelection(line),
            SessionMode.GameDescriptions => HandleGameDescriptionSelection(line),
            SessionMode.GameStats => HandleGameStatsSelection(line),
            SessionMode.GameEntryMenu => HandleGameEntrySelection(line),
            SessionMode.GameLogConfirmation => HandleGameLogConfirmation(line),
            SessionMode.NewCharacterConfirmation => HandleNewCharacterConfirmation(line),
            SessionMode.SingleCorporationJoinConfirmation =>
                HandleSingleCorporationJoinConfirmation(line),
            SessionMode.GameEntryMailboxPause => HandleGameEntryMailboxPause(),
            SessionMode.FutureDatedGameEntryPause => HandleFutureDatedGameEntryPause(),
            SessionMode.GameEntryMailboxDeleteConfirmation =>
                HandleGameEntryMailboxDeleteConfirmation(line),
            SessionMode.GameEntryAvoidClearSomeConfirmation =>
                HandleGameEntryAvoidClearSomeConfirmation(line),
            SessionMode.GameEntryAvoidClearAllConfirmation =>
                HandleGameEntryAvoidClearAllConfirmation(line),
            SessionMode.GameEntryAvoidClearSector => HandleGameEntryAvoidClearSector(line),
            SessionMode.AccountPassword => HandleAccountPassword(line),
            SessionMode.NewAccountPassword => HandleNewAccountPassword(line),
            SessionMode.NewAccountPasswordConfirmation => HandleNewAccountPasswordConfirmation(line),
            SessionMode.NewAccountObserverConfirmation => HandleNewAccountObserverConfirmation(line),
            SessionMode.NewAccountAliasChoice => HandleNewAccountAliasChoice(line),
            SessionMode.NewAccountAliasName => HandleNewAccountAliasName(line),
            SessionMode.NewAccountAliasConfirmation => HandleNewAccountAliasConfirmation(line),
            SessionMode.NewAccountShipName => HandleNewAccountShipName(line),
            SessionMode.NewAccountShipNameConfirmation =>
                HandleNewAccountShipNameConfirmation(line),
            SessionMode.NewAccountHomePlanetName => HandleNewAccountHomePlanetName(line),
            SessionMode.ReplacementShipName => HandleReplacementShipName(line),
            SessionMode.ReplacementShipNameConfirmation =>
                HandleReplacementShipNameConfirmation(line),
            SessionMode.InGame => HandleGameCommand(
                line,
                pendingDisplayAbortRequested,
                pendingClientInputAvailable),
            _ => new SessionResponse("Session state reset.\r\n" + RenderGameMenu())
        };
    }

    public void Close()
    {
        _pendingGameEntryContinuation = null;
        if (_activeGame is not null && _player is not null)
        {
            CommitDailyPlayTime(applyMinimumLoginCharge: true);
            _activeGame.Leave(_player, _sessionId);
            _activeGame = null;
            _player = null;
        }
    }

    public void CompleteActionDelay(GameActionDelayKind kind)
    {
        if (_activeGame is not null && _player is not null)
        {
            _activeGame.CompleteActionDelay(_player, kind);
        }
    }

    private SessionResponse HandleName(string line)
    {
        _requestedName = string.IsNullOrWhiteSpace(line) ? "Trader" : line.Trim();
        _mode = SessionMode.GameMenu;
        return new SessionResponse(
            new TerminalOutputBuilder()
                .AppendText(RenderServerHandshake())
                .AppendPause(ServerMenuTriggerArmDelay)
                .AppendText(RenderGameMenu())
                .ToOutput());
    }

    private SessionResponse HandleGameSelection(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line) ? string.Empty : line.Trim().ToUpperInvariant();

        if (selection == "$")
        {
            return new SessionResponse(RenderCrawlerReport());
        }

        if (selection == "Q" || (!_presentStartupSequence && selection is "X" or "QUIT"))
        {
            return new SessionResponse(_presentStartupSequence ? string.Empty : "Disconnecting from OpenTW.\r\n", Disconnect: true);
        }

        if (selection == "?")
        {
            return new SessionResponse(RenderGameMenu());
        }

        if (selection == "!")
        {
            _mode = SessionMode.GameDescriptions;
            return _presentStartupSequence
                ? PresentManagerReport("!", RenderGameDescriptionMenu())
                : new SessionResponse(RenderGameDescriptionMenu());
        }

        if (selection == "#")
        {
            _compatibilityGameMenuRequested = !_presentStartupSequence;
            return _presentStartupSequence
                ? PresentManagerReport("#", RenderPublicPlayersOnline())
                : new SessionResponse(RenderPlayersOnline() + RenderGameMenuPrompt());
        }

        if (_presentStartupSequence)
        {
            // Presented menus admit configured slots plus ? ! # $ Q.
            // Per-game commands must not shadow slots or select a default game.
            return _games.TryGetValue(selection, out var presentedGame)
                ? BeginPresentedGameSelection(presentedGame)
                : SilentlyIgnoreImmediateInput();
        }

        if (selection == "N")
        {
            return new SessionResponse(RenderGameMenuChoicePrompt());
        }

        if (selection == "T")
        {
            if (_presentStartupSequence)
            {
                var firstGame = _games.Values.OrderBy(candidate => candidate.Key).First();
                return BeginPresentedGameSelection(firstGame);
            }

            _mode = SessionMode.GameLogConfirmation;
            return new SessionResponse("Show today's log? (Y/N) [N] ");
        }

        if (selection == "S")
        {
            var settingsGame = _pendingGame ?? _games.Values.OrderBy(candidate => candidate.Key).First();
            return BeginHumanGameSettingsReport(settingsGame, RenderGameMenu());
        }

        if (selection == "*")
        {
            _mode = SessionMode.GameStats;
            return new SessionResponse(RenderPreformattedGameSettings());
        }

        if (selection == "H")
        {
            var scoreGame = _games.Values.OrderBy(candidate => candidate.Key).First();
            return new SessionResponse(scoreGame.RenderHighScoreReport() + "\r\n" + RenderGameMenu());
        }

        if (selection == "I")
        {
            return new SessionResponse(RenderIntroductionAndHelp() + "\r\n" + RenderGameMenu());
        }

        if (selection == "M")
        {
            var accessGame = _games.Values.OrderBy(candidate => candidate.Key).First();
            return new SessionResponse(RenderAccessModes(accessGame) + "\r\n" + RenderGameMenu());
        }

        if (!_games.TryGetValue(selection, out var game))
        {
            return new SessionResponse("Invalid selection.\r\n\r\n" + RenderGameMenuPrompt());
        }

        if (_presentStartupSequence)
        {
            return BeginPresentedGameSelection(game);
        }

        if (_compatibilityGameMenuRequested)
        {
            _compatibilityGameMenuRequested = false;
            _pendingGame = game;
            _mode = SessionMode.GameEntryMenu;
            return new SessionResponse(RenderGameEntryMenu(game));
        }

        return BeginGameEntry(game, showTodaysLog: false, sinkPostGameEntryPadding: false);
    }

    private SessionResponse HandleGameDescriptionSelection(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? string.Empty
            : line.Trim().ToUpperInvariant();
        if (selection == "Q")
        {
            _mode = SessionMode.GameMenu;
            if (_presentStartupSequence)
                return PresentManagerReport("Q\r\n", ManagerClearScreen + RenderServerHandshake() + RenderGameMenu());
            return new SessionResponse(RenderGameMenu());
        }

        if (!_games.TryGetValue(selection, out var game))
        {
            // Filter selections against the current slot mask.
            return SilentlyIgnoreImmediateInput();
        }

        _pendingDisplayPages.Enqueue(_presentStartupSequence
            ? new TerminalOutputBuilder().AppendPreformattedText("\r\n" + RenderGameDescriptionMenu()).ToOutput()
            : TerminalOutput.FromText(RenderGameDescriptionMenu()));
        var description = string.IsNullOrWhiteSpace(game.Description)
            ? "No description..."
            : game.Description.TrimEnd();
        return _presentStartupSequence
            ? PresentManagerReport(selection, ManagerClearScreen + description + "\r\n\r\n[ANY KEY]")
            : new SessionResponse(description + "\r\n\r\n[ANY KEY]\r\n");
    }

    private SessionResponse BeginPresentedGameSelection(OpenTwGame game)
    {
        if (!_gameAdmissionAllowed(game.Key))
        {
            return RejectGameMaintenance(game);
        }
        // Admission may have waited while a replacement universe was installed.
        var admittedGame = _games.GetValueOrDefault(game.Key) ??
            _games.Values.FirstOrDefault(candidate => candidate.Key.Equals(game.Key, StringComparison.OrdinalIgnoreCase));
        if (admittedGame is null) return RejectGameMaintenance(game);
        game = admittedGame;
        _compatibilityGameMenuRequested = false;
        _pendingGame = game;
        _mode = SessionMode.GameEntryMenu;
        _pendingDisplayPages.Enqueue(TerminalOutput.FromText(RenderGameEntryMenu(game)));
        return new SessionResponse(
            new TerminalOutputBuilder()
                .AppendText("OpenTW game module now loading.\r\n")
                .AppendOutput(RenderGameStartupScreen())
                .AppendText("\r\n[Pause]\r\n")
                .ToOutput());
    }

    private SessionResponse HandleGameStatsSelection(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line) ? string.Empty : line.Trim().ToUpperInvariant();
        if (selection is "X" or "Q")
        {
            _compatibilityGameMenuRequested = true;
            _mode = SessionMode.GameMenu;
            return new SessionResponse(RenderGameMenu());
        }

        return new SessionResponse("X - Exit\r\n");
    }

    private SessionResponse HandleGameEntrySelection(string line)
    {
        var game = _pendingGame;
        if (game is null)
        {
            _mode = SessionMode.GameMenu;
            return new SessionResponse(RenderGameMenu());
        }

        if (string.IsNullOrWhiteSpace(line) && !_presentStartupSequence)
        {
            return new SessionResponse(RenderGameEntryMenuPrompt());
        }

        var selection = string.IsNullOrWhiteSpace(line)
            ? "T"
            : line.Trim().ToUpperInvariant();
        if (selection == "T")
        {
            if (_presentStartupSequence)
            {
                _mode = SessionMode.GameLogConfirmation;
                return new SessionResponse("Show today's log? (Y/N) [N] ");
            }

            return BeginGameEntry(
                game,
                showTodaysLog: false,
                sinkPostGameEntryPadding: true);
        }

        if (selection == "I")
        {
            _pendingDisplayPages.Enqueue(RenderSelectedShellPause(
                TerminalOutput.FromText(RenderIntroductionAndHelp()),
                leadingBreak: false));
            _pendingDisplayPages.Enqueue(TerminalOutput.FromText(RenderGameEntryMenu(game)));
            return new SessionResponse(RenderSelectedShellPause(TerminalOutput.FromText(
                "...To abort the listing of instructions, press SPACE_BAR while scrolling,\r\n" +
                "or press A at pause prompt.\r\n")));
        }

        if (selection == "S")
        {
            return BeginHumanGameSettingsReport(game, RenderGameEntryMenu(game));
        }

        if (selection == "*")
        {
            return new SessionResponse(
                new TerminalOutputBuilder()
                    .AppendOutput(RenderPreformattedGameSettings())
                    .AppendText(RenderGameEntryMenu(game))
                    .ToOutput());
        }

        if (selection == "$")
        {
            return new SessionResponse(
                new TerminalOutputBuilder()
                    .AppendOutput(RenderSelectedGameStatsXml())
                    .AppendText(RenderGameEntryMenu(game))
                    .ToOutput());
        }

        if (selection == "H")
        {
            return BeginSelectedShellPause(game.RenderHighScoreReport(), game);
        }

        if (selection == "M")
        {
            return BeginSelectedShellPause(RenderSelectedAccessModes(game), game);
        }

        if (selection == "A" && HasStartupAnnouncement(game))
        {
            return BeginSelectedShellPause(RenderStartupAnnouncement(game), game);
        }

        if (selection == "X")
        {
            ClearPendingGameEntry();
            _mode = SessionMode.GameMenu;
            return new SessionResponse(
                new TerminalOutputBuilder()
                    .AppendText("\r\n...Now leaving OpenTW and returning to system.\r\n\r\n")
                    .AppendPreformattedText(ManagerClearScreen + RenderServerHandshake() + RenderGameMenu())
                    .ToOutput());
        }

        return SilentlyIgnoreImmediateInput();
    }

    private SessionResponse BeginSelectedShellPause(string report, OpenTwGame game)
    {
        return BeginSelectedShellPause(TerminalOutput.FromText(report), game);
    }

    private SessionResponse BeginSelectedShellPause(TerminalOutput report, OpenTwGame game)
    {
        _pendingDisplayPages.Enqueue(TerminalOutput.FromText(RenderGameEntryMenu(game)));
        return new SessionResponse(RenderSelectedShellPause(report));
    }

    private static TerminalOutput RenderSelectedShellPause(
        TerminalOutput body,
        bool leadingBreak = true)
    {
        var output = new TerminalOutputBuilder();
        if (leadingBreak)
        {
            output.AppendPreformattedText("\r\n");
        }

        return output
            .AppendOutput(body)
            .AppendPreformattedText("\r\n")
            .AppendAnsiSequence("\u001b[0;35m")
            .AppendPreformattedText("[Pause]\r")
            .AppendAnsiSequence("\u001b[0m")
            .AppendPreformattedText("\n")
            .ToOutput();
    }

    private static TerminalOutput RenderSelectedAccessModes(OpenTwGame game)
    {
        var schedule = game.GameplayRules.AccessSchedule ?? GameAccessSchedule.Default;
        if (schedule.Length == 1)
        {
            var output = new TerminalOutputBuilder()
                .AppendAnsiSequence("\u001b[0;1;35m")
                .AppendPreformattedText(schedule[0].Mode == GameAccessMode.Closed
                    ? "This game is currently "
                    : "This game allows ")
                .AppendAnsiSequence(schedule[0].Mode == GameAccessMode.Closed
                    ? "\u001b[0;31m"
                    : "\u001b[0;33m")
                .AppendPreformattedText(schedule[0].Mode == GameAccessMode.Multiplayer
                    ? "unlimited multiplayer access"
                    : schedule[0].Mode == GameAccessMode.Closed
                        ? "closed"
                        : GameAccessSchedule.GetModeName(schedule[0].Mode))
                .AppendAnsiSequence("\u001b[0;35m")
                .AppendPreformattedText(".");
            return FinishSelectedAccessLine(output).ToOutput();
        }

        var state = game.CurrentAccessScheduleState;
        var outputBuilder = new TerminalOutputBuilder()
            .AppendAnsiSequence("\u001b[0;1;35m")
            .AppendPreformattedText("Access to this game is limited.  Access modes are as follows:");
        FinishSelectedAccessLine(outputBuilder)
            .AppendPreformattedText("\r\n");

        for (var index = 0; index < schedule.Length; index++)
        {
            var entry = schedule[index];
            var next = schedule[(index + 1) % schedule.Length];
            if (entry == state.CurrentEntry)
            {
                outputBuilder
                    .AppendAnsiSequence("\u001b[0;1;34m")
                    .AppendPreformattedText("> ")
                    .AppendAnsiSequence("\u001b[0;33m");
            }
            else
            {
                outputBuilder
                    .AppendPreformattedText("  ")
                    .AppendAnsiSequence("\u001b[0;1;33m");
            }

            outputBuilder
                .AppendPreformattedText(entry.StartTime)
                .AppendAnsiSequence("\u001b[0;35m")
                .AppendPreformattedText("-")
                .AppendAnsiSequence("\u001b[0;1;33m")
                .AppendPreformattedText(next.StartTime)
                .AppendPreformattedText(" ")
                .AppendAnsiSequence("\u001b[0;35m")
                .AppendPreformattedText(": ")
                .AppendAnsiSequence("\u001b[0;1;36m")
                .AppendPreformattedText(GameAccessSchedule.GetModeName(entry.Mode));
            FinishSelectedAccessLine(outputBuilder);
        }

        outputBuilder
            .AppendPreformattedText("\r\n")
            .AppendAnsiSequence("\u001b[0;1;35m")
            .AppendPreformattedText("Current time: ")
            .AppendAnsiSequence("\u001b[0;33m")
            .AppendPreformattedText(game.GetStellarLocalNow().ToString("hh:mm tt", CultureInfo.InvariantCulture));
        FinishSelectedAccessLine(outputBuilder)
            .AppendAnsiSequence("\u001b[0;1;35m")
            .AppendPreformattedText("Current mode: ")
            .AppendAnsiSequence("\u001b[0;36m")
            .AppendPreformattedText(GameAccessSchedule.GetModeName(state.CurrentMode));
        return FinishSelectedAccessLine(outputBuilder).ToOutput();
    }

    private static TerminalOutputBuilder FinishSelectedAccessLine(TerminalOutputBuilder output) =>
        output
            .AppendPreformattedText("\r")
            .AppendAnsiSequence("\u001b[0m")
            .AppendPreformattedText("\n");

    private static bool HasStartupAnnouncement(OpenTwGame? game) =>
        !string.IsNullOrWhiteSpace(game?.GameplayRules.StartupAnnouncement);

    private static TerminalOutput RenderStartupAnnouncement(OpenTwGame game)
    {
        var announcement = game.GameplayRules.StartupAnnouncement
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\n", "\r\n", StringComparison.Ordinal)
            .TrimEnd('\r', '\n');

        var output = new TerminalOutputBuilder();
        if (game.GameplayRules.StartupAnnouncementIsAnsi)
        {
            output.AppendPreformattedText(announcement);
        }
        else
        {
            output.AppendText(announcement);
        }

        return output.AppendPreformattedText("\r\n").ToOutput();
    }

    private SessionResponse HandleGameLogConfirmation(string line)
    {
        var rawSelection = string.IsNullOrWhiteSpace(line) || line.Trim() is "*" or "?"
            ? "N"
            : line.Trim().ToUpperInvariant();
        var sinkPostGameEntryPadding = string.IsNullOrWhiteSpace(line) || line.Trim() is "*" or "?";
        var selection = rawSelection;

        if (selection is "Q" or "X")
        {
            if (_presentStartupSequence && _pendingGame is not null)
            {
                _mode = SessionMode.GameEntryMenu;
                return new SessionResponse(RenderGameEntryMenu(_pendingGame));
            }

            _mode = SessionMode.GameMenu;
            return new SessionResponse(RenderGameMenu());
        }

        if (selection is not ("Y" or "N"))
        {
            return SilentlyIgnoreImmediateInput();
        }

        var game = _pendingGame ?? _games.Values.OrderBy(candidate => candidate.Key).First();
        if (_presentStartupSequence)
        {
            var next = BeginGameEntry(
                game,
                showTodaysLog: false,
                sinkPostGameEntryPadding: false,
                leadingText: "\r\n");
            _pendingDisplayPages.Enqueue(next.Output);
            return new SessionResponse(
                RenderGameWelcomeScreen(game, selection == "Y") + "[Pause]\r\n",
                next.Disconnect,
                next.PreserveNextTerminator);
        }

        return BeginGameEntry(game, showTodaysLog: selection == "Y", sinkPostGameEntryPadding);
    }

    private sealed record PendingSessionOutput(
        TerminalOutput Output,
        DateTimeOffset ReadyAtUtc);

    private sealed record PendingGameEntryContinuation(
        OpenTwGame Game,
        PlayerState Player,
        GameEntryPreparation Preparation,
        string GameEntryNotice,
        bool RenderEntryBanner,
        bool RenderInitialSector);

    private SessionResponse BeginGameEntry(
        OpenTwGame game,
        bool showTodaysLog,
        bool sinkPostGameEntryPadding,
        bool acceptSingleCorporationAccessOffer = false,
        string? leadingText = null)
    {
        if (!_gameAdmissionAllowed(game.Key))
        {
            return RejectGameMaintenance(game);
        }
        var admittedGame = _games.GetValueOrDefault(game.Key) ??
            _games.Values.FirstOrDefault(candidate => candidate.Key.Equals(game.Key, StringComparison.OrdinalIgnoreCase));
        if (admittedGame is null) return RejectGameMaintenance(game);
        game = admittedGame;
        var introduction = leadingText ??
            "Initializing...\r\n\r\n" +
            $"Hello {_requestedName}, welcome to {game.Name}.\r\n\r\n";
        if (game.IsTraderTournamentLockedOut(_requestedName))
        {
            return RejectTournamentDestroyed(introduction);
        }

        var entryRestriction = game.GetNewTraderEntryRestriction(_requestedName);
        if (entryRestriction != NewTraderEntryRestriction.None)
        {
            return RejectNewTraderEntry(entryRestriction, introduction);
        }

        var accessResult = game.GetSessionAccessResult(_requestedName);
        if (accessResult != TraderSessionEntryResult.Entered &&
            !(acceptSingleCorporationAccessOffer &&
              accessResult == TraderSessionEntryResult.SingleCorporationAccessDenied &&
              game.TryGetSingleCorporationAccessOffer(_requestedName, out _)))
        {
            if (accessResult == TraderSessionEntryResult.SingleCorporationAccessDenied &&
                game.TryGetSingleCorporationAccessOffer(_requestedName, out var offer))
            {
                _pendingGame = game;
                _pendingShowTodaysLog = showTodaysLog;
                _pendingSinkPostGameEntryPadding = sinkPostGameEntryPadding;
                _mode = SessionMode.SingleCorporationJoinConfirmation;
                return new SessionResponse(
                    introduction +
                    "Corporation #" + offer!.CorporationNumber.ToString(CultureInfo.InvariantCulture) +
                    ", " + offer.CorporationName + " is already playing!\r\n" +
                    "Do you want to join that corporation? ");
            }

            return RejectAccessMode(game, accessResult, introduction);
        }

        _acceptSingleCorporationAccessOffer = acceptSingleCorporationAccessOffer;

        if (!_requireAccountPasswords)
        {
            var entryResult = game.TryJoinTraderForSession(
                _requestedName,
                _sessionId,
                out var player,
                acceptSingleCorporationAccessOffer);
            if (entryResult == TraderSessionEntryResult.GameFull)
            {
                return RejectFullGame();
            }
            if (entryResult == TraderSessionEntryResult.ShipRegistryFull)
            {
                return RejectExhaustedShipRegistry();
            }
            if (entryResult != TraderSessionEntryResult.Entered)
            {
                return RejectAccessMode(game, entryResult);
            }

            ArgumentNullException.ThrowIfNull(player);

            return CompleteGameEntry(
                game,
                player,
                showTodaysLog,
                sinkPostGameEntryPadding);
        }

        _pendingGame = game;
        _pendingShowTodaysLog = showTodaysLog;
        _pendingSinkPostGameEntryPadding = sinkPostGameEntryPadding;
        _pendingAccountPassword = string.Empty;
        _establishingLegacyPassword = false;

        if (!game.IsTraderRegistered(_requestedName))
        {
            _mode = SessionMode.NewCharacterConfirmation;
            return new SessionResponse(
                introduction +
                "You were not found in the player database.\r\n" +
                "Would you like to start a new character in this game?  (Type Y or N) ");
        }

        if (!game.TraderHasAccountPassword(_requestedName))
        {
            _establishingLegacyPassword = true;
            _mode = SessionMode.NewAccountPassword;
            return new SessionResponse(
                introduction +
                "Please enter a password for this game account.\r\n\r\n" +
                "Password? ");
        }

        _mode = SessionMode.AccountPassword;
        return new SessionResponse(
            introduction +
            "A password is required to enter this game.\r\n\r\n" +
            "Password? ");
    }

    private SessionResponse RejectGameMaintenance(OpenTwGame game)
    {
        ClearPendingGameEntry();
        _mode = SessionMode.GameMenu;
        return new SessionResponse(
            $"\r\n{game.Name} is temporarily unavailable for administration.\r\n" +
            "Please select another game or try again shortly.\r\n\r\n" +
            RenderGameMenu());
    }

    private SessionResponse HandleSingleCorporationJoinConfirmation(string line)
    {
        var game = _pendingGame
            ?? throw new InvalidOperationException("No game is pending corporation access.");
        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection == "Y")
        {
            return BeginGameEntry(
                game,
                _pendingShowTodaysLog,
                _pendingSinkPostGameEntryPadding,
                acceptSingleCorporationAccessOffer: true,
                leadingText: "\r\n");
        }

        if (selection == "N")
        {
            return RejectAccessMode(game, TraderSessionEntryResult.SingleCorporationAccessDenied);
        }

        return SilentlyIgnoreImmediateInput();
    }

    private SessionResponse HandleNewCharacterConfirmation(string line)
    {
        if (_pendingSinkPostGameEntryPadding && string.IsNullOrWhiteSpace(line))
        {
            return new SessionResponse(TerminalOutput.Empty);
        }

        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection == "Y")
        {
            if (_pendingGame is not null)
            {
                var entryRestriction =
                    _pendingGame.GetNewTraderEntryRestriction(_requestedName);
                if (entryRestriction != NewTraderEntryRestriction.None)
                {
                    return RejectNewTraderEntry(entryRestriction);
                }

                if (!_pendingGame.CanRegisterNewTrader(_requestedName))
                {
                    return RejectFullGame();
                }
            }

            _mode = SessionMode.NewAccountPassword;
            return new SessionResponse(
                "\r\nPlease enter a password for this game account.\r\n\r\n" +
                "Password? ");
        }

        if (selection == "N")
        {
            ClearPendingGameEntry();
            _mode = SessionMode.GameMenu;
            return new SessionResponse(
                "\r\nVery well, hope you decide to join the game later!\r\n\r\n" +
                RenderGameMenu());
        }

        return SilentlyIgnoreImmediateInput();
    }

    private SessionResponse HandleAccountPassword(string line)
    {
        if (_pendingSinkPostGameEntryPadding && string.IsNullOrWhiteSpace(line))
        {
            return new SessionResponse(TerminalOutput.Empty);
        }

        var game = _pendingGame
            ?? throw new InvalidOperationException("No game is pending account authentication.");
        var entryResult = game.TryAuthenticateTraderForSession(
            _requestedName,
            line,
            _sessionId,
            out var player,
            _acceptSingleCorporationAccessOffer);
        if (entryResult == TraderSessionEntryResult.InvalidCredentials && line.Length > 8)
        {
            entryResult = game.TryAuthenticateTraderForSession(
                _requestedName,
                line[..8],
                _sessionId,
                out player,
                _acceptSingleCorporationAccessOffer);
        }
        if (entryResult == TraderSessionEntryResult.InvalidCredentials || player is null)
        {
            if (entryResult is not TraderSessionEntryResult.InvalidCredentials)
            {
                return RejectAccessMode(game, entryResult);
            }

            _failedAccountPasswordAttempts++;
            if (_failedAccountPasswordAttempts >= 3)
            {
                ClearPendingGameEntry();
                _mode = SessionMode.GameMenu;
                return new SessionResponse(
                    "Invalid password.\r\n\r\nAccess denied!\r\n",
                    Disconnect: true);
            }

            return new SessionResponse("Invalid password.\r\n\r\nPassword? ");
        }

        if (!_presentStartupSequence)
        {
            return CompletePendingGameEntry(game, player);
        }

        var entry = CompletePendingGameEntry(game, player, renderEntryBanner: false);
        _pendingDisplayPages.Enqueue(entry.Output);
        return new SessionResponse(
            game.RenderLoginRoster(player) +
            "\r\n[Pause]\r\n");
    }

    private SessionResponse HandleNewAccountPassword(string line)
    {
        if (_pendingSinkPostGameEntryPadding && string.IsNullOrWhiteSpace(line))
        {
            return new SessionResponse(TerminalOutput.Empty);
        }

        if (string.IsNullOrEmpty(line))
        {
            return new SessionResponse(
                "Passwords must contain 1 to 8 characters.\r\n\r\nPassword? ");
        }

        _pendingAccountPassword = line.Length > 8 ? line[..8] : line;
        _mode = SessionMode.NewAccountPasswordConfirmation;
        return new SessionResponse("Repeat password to verify.\r\nPassword? ");
    }

    private SessionResponse HandleNewAccountPasswordConfirmation(string line)
    {
        if (_pendingSinkPostGameEntryPadding && string.IsNullOrWhiteSpace(line))
        {
            return new SessionResponse(TerminalOutput.Empty);
        }

        var password = line.Length > 8 ? line[..8] : line;
        if (!password.Equals(_pendingAccountPassword, StringComparison.Ordinal))
        {
            _pendingAccountPassword = string.Empty;
            _mode = SessionMode.NewAccountPassword;
            return new SessionResponse(
                "Passwords do not match.\r\n\r\n" +
                "Please enter a password for this game account.\r\n\r\n" +
                "Password? ");
        }

        var game = _pendingGame
            ?? throw new InvalidOperationException("No game is pending account registration.");
        if (!_establishingLegacyPassword && game.IsObserverEligibleAccount(_requestedName))
        {
            _mode = SessionMode.NewAccountObserverConfirmation;
            return new SessionResponse("Would you like this character to be an Observer? ");
        }

        return ContinueNewAccountAfterPassword(game);
    }

    private SessionResponse HandleNewAccountObserverConfirmation(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection == "N")
        {
            var game = _pendingGame
                ?? throw new InvalidOperationException("No game is pending account registration.");
            return ContinueNewAccountAfterPassword(game);
        }

        if (selection != "Y")
        {
            return SilentlyIgnoreImmediateInput();
        }

        var observerGame = _pendingGame
            ?? throw new InvalidOperationException("No game is pending account registration.");
        PlayerState observer;
        try
        {
            observer = observerGame.RegisterObserverForSession(
                _requestedName,
                _pendingAccountPassword,
                _sessionId);
        }
        catch (GameAccessDeniedException exception)
        {
            return RejectAccessMode(observerGame, exception.Result);
        }
        catch (InvalidOperationException)
        {
            ClearPendingGameEntry();
            _mode = SessionMode.GameMenu;
            return new SessionResponse(
                "That trader account changed while you were signing in.\r\n\r\n" +
                RenderGameMenu());
        }

        var showTodaysLog = _pendingShowTodaysLog;
        ClearPendingGameEntry();
        return CompleteGameEntry(
            observerGame,
            observer,
            showTodaysLog,
            sinkPostGameEntryPadding: false,
            leadingText: "\r\nInitializing character in Observer mode!\r\n\r\n",
            renderEntryBanner: false,
            renderInitialSector: true);
    }

    private SessionResponse ContinueNewAccountAfterPassword(OpenTwGame game)
    {
        if (_presentStartupSequence && !_establishingLegacyPassword)
        {
            _pendingTraderAlias = _requestedName;
            if (game.GameplayRules.AllowAliases)
            {
                _mode = SessionMode.NewAccountAliasChoice;
                _pendingDisplayPages.Enqueue(TerminalOutput.FromText(RenderNewAccountIdentityPrompt()));
            }
            else
            {
                _pendingNewPlayerStarterShip = game.PrepareNewPlayerStarterShip();
                _mode = SessionMode.NewAccountShipName;
                _pendingDisplayPages.Enqueue(TerminalOutput.FromText(
                    RenderNewAccountShipNamingPrompt(_pendingNewPlayerStarterShip.DisplayType)));
            }

            return new SessionResponse(
                "\r\nGreat! You're on your way to becoming a Galactic Power!\r\n" +
                game.RenderLoginRoster() +
                "[Pause]\r\n");
        }

        PlayerState player;
        try
        {
            player = _establishingLegacyPassword
                ? game.EstablishTraderPasswordForSession(
                    _requestedName,
                    _pendingAccountPassword,
                    _sessionId,
                    _acceptSingleCorporationAccessOffer)
                : game.RegisterTraderForSession(
                    _requestedName,
                    _pendingAccountPassword,
                    _sessionId);
        }
        catch (GameUserCapacityExceededException)
        {
            return RejectFullGame();
        }
        catch (GameShipCapacityExceededException)
        {
            return RejectExhaustedShipRegistry();
        }
        catch (GameAccessDeniedException exception)
        {
            return RejectAccessMode(game, exception.Result);
        }
        catch (InvalidOperationException)
        {
            ClearPendingGameEntry();
            _mode = SessionMode.GameMenu;
            return new SessionResponse(
                "That trader account changed while you were signing in.\r\n\r\n" +
                RenderGameMenu());
        }

        return CompletePendingGameEntry(
            game,
            player,
            "Great! You're on your way to becoming a Galactic Power!\r\n\r\n");
    }

    private SessionResponse HandleNewAccountAliasChoice(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? "B"
            : line.Trim().ToUpperInvariant();
        if (selection == "B")
        {
            var game = _pendingGame
                ?? throw new InvalidOperationException("No game is pending account registration.");
            var validation = game.ValidateTraderAlias(_requestedName);
            if (validation.Result != TraderAliasValidationResult.Valid)
            {
                _pendingTraderAlias = string.Empty;
                _mode = SessionMode.NewAccountAliasName;
                return new SessionResponse(
                    OpenTwGame.RenderNewAccountAliasValidationFailure(validation) + "\r\n" +
                    "You must use an Alias.\r\n" +
                    "What Alias do you want to use? ");
            }

            _pendingTraderAlias = validation.Alias;
            return BeginNewAccountShipNaming();
        }

        if (selection == "N")
        {
            _mode = SessionMode.NewAccountAliasName;
            return new SessionResponse("\r\nWhat Alias do you want to use? ");
        }

        return new SessionResponse("Use (N)ew Name or (B)BS Name [B] ? ");
    }

    private SessionResponse HandleNewAccountAliasName(string line)
    {
        var game = _pendingGame
            ?? throw new InvalidOperationException("No game is pending account registration.");
        var validation = game.ValidateTraderAlias(line);
        if (validation.Result != TraderAliasValidationResult.Valid)
        {
            return new SessionResponse(
                OpenTwGame.RenderNewAccountAliasValidationFailure(validation) + "\r\n" +
                "What Alias do you want to use? ");
        }

        _pendingTraderAlias = validation.Alias;
        _mode = SessionMode.NewAccountAliasConfirmation;
        return new SessionResponse(
            "\r\nThat alias would look like this in the game:\r\n" +
            $"Commander {_pendingTraderAlias} is attacking with 10,000 fighters!\r\n\r\n" +
            $"{_pendingTraderAlias} is what you want? (Y/N) ");
    }

    private SessionResponse HandleNewAccountAliasConfirmation(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection == "Y")
        {
            var game = _pendingGame
                ?? throw new InvalidOperationException("No game is pending account registration.");
            var validation = game.ValidateTraderAlias(_pendingTraderAlias);
            if (validation.Result != TraderAliasValidationResult.Valid)
            {
                _mode = SessionMode.NewAccountAliasName;
                return new SessionResponse(
                    "\r\n" + OpenTwGame.RenderNewAccountAliasValidationFailure(validation) + "\r\n" +
                    "What Alias do you want to use? ");
            }

            _pendingTraderAlias = validation.Alias;
            return BeginNewAccountShipNaming();
        }

        if (selection == "N")
        {
            _mode = SessionMode.NewAccountAliasName;
            return new SessionResponse("\r\nWhat Alias do you want to use? ");
        }

        return SilentlyIgnoreImmediateInput();
    }

    private static SessionResponse SilentlyIgnoreImmediateInput() =>
        new(
            TerminalOutput.Empty,
            PreserveNextTerminator: true,
            SuppressInputEcho: true);

    private SessionResponse BeginNewAccountShipNaming()
    {
        var game = _pendingGame
            ?? throw new InvalidOperationException("No game is pending account registration.");
        _pendingNewPlayerStarterShip ??= game.PrepareNewPlayerStarterShip();
        _mode = SessionMode.NewAccountShipName;
        return new SessionResponse(
            RenderNewAccountShipNamingPrompt(_pendingNewPlayerStarterShip.DisplayType));
    }

    private static string RenderNewAccountShipNamingPrompt(string starterDisplayType)
    {
        return
            "\r\nYour ship is being initialized.\r\n\r\n" +
            "You must now christen your new " + starterDisplayType + "\r\n" +
            "Choose a name carefully as you will have it for a while!\r\n\r\n" +
            "What do you want to name your ship? (30 letters)\r\n";
    }

    private SessionResponse HandleNewAccountShipName(string line)
    {
        var shipName = NormalizeBoundedName(line, 30);
        if (!IsValidPrintableName(shipName, 30))
        {
            return new SessionResponse(
                "You cannot have a blank ship name.\r\n\r\n" +
                "What do you want to name your ship? (30 letters)\r\n");
        }

        _pendingShipName = shipName;
        _mode = SessionMode.NewAccountShipNameConfirmation;
        return new SessionResponse($"\r\n{shipName} is what you want? (Y/N) ");
    }

    private SessionResponse HandleNewAccountShipNameConfirmation(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection == "N")
        {
            _pendingShipName = string.Empty;
            _mode = SessionMode.NewAccountShipName;
            return new SessionResponse(
                "\r\nWhat do you want to name your ship? (30 letters)\r\n");
        }

        if (selection != "Y")
        {
            return SilentlyIgnoreImmediateInput();
        }

        var game = _pendingGame
            ?? throw new InvalidOperationException("No game is pending account registration.");
        if (game.GameplayRules.NewPlayerPlanetsEnabled)
        {
            _pendingNewPlayerHomePlanet = game.PrepareNewPlayerHomePlanet();
            if (_pendingNewPlayerHomePlanet is not null)
            {
                _mode = SessionMode.NewAccountHomePlanetName;
                return new SessionResponse(
                    game.RenderNewPlayerHomePlanetOffer(_pendingNewPlayerHomePlanet));
            }
        }

        return CompleteNewAccountRegistrationWithoutHomePlanet(game);
    }

    private SessionResponse HandleReplacementShipName(string line)
    {
        var shipName = NormalizeBoundedName(line, 30);
        if (!IsValidPrintableName(shipName, 30))
        {
            return new SessionResponse(
                "You cannot have a blank ship name.\r\n\r\n" +
                "What do you want to name your ship? (30 letters)\r\n");
        }

        _pendingShipName = shipName;
        _mode = SessionMode.ReplacementShipNameConfirmation;
        return new SessionResponse("\r\n" + shipName + " is what you want? (Y/N) ");
    }

    private SessionResponse HandleReplacementShipNameConfirmation(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection == "N")
        {
            _pendingShipName = string.Empty;
            _mode = SessionMode.ReplacementShipName;
            return new SessionResponse(
                "\r\nWhat do you want to name your ship? (30 letters)\r\n");
        }

        if (selection != "Y")
        {
            return SilentlyIgnoreImmediateInput();
        }

        if (_activeGame is null || _player is null ||
            !_activeGame.NameReplacementShip(_player, _pendingShipName))
        {
            _mode = SessionMode.GameMenu;
            return new SessionResponse("Session state reset.\r\n" + RenderGameMenu());
        }

        _pendingShipName = string.Empty;
        _mode = SessionMode.InGame;
        return FinishGameEntrySector(
            new TerminalOutputBuilder().AppendText("You are being moved to sector 1\r\n\r\n"),
            _activeGame, _player, renderInitialSector: false);
    }

    private SessionResponse HandleNewAccountHomePlanetName(string line)
    {
        var game = _pendingGame
            ?? throw new InvalidOperationException("No game is pending account registration.");
        var offer = _pendingNewPlayerHomePlanet
            ?? throw new InvalidOperationException("No home planet is pending account registration.");
        var planetName = line.Trim();
        if (planetName.Length == 0)
        {
            return new SessionResponse(
                new TerminalOutputBuilder()
                    .AppendAnsiSequence("\u001b[0;32m")
                    .AppendPreformattedText("You cannot have a blank planet name.\r\n")
                    .AppendOutput(game.RenderNewPlayerHomePlanetNamePrompt(offer))
                    .ToOutput());
        }

        if (planetName.Length > 41)
        {
            planetName = planetName[..41];
        }

        PlayerState player;
        bool planetCreated;
        try
        {
            player = game.RegisterTraderWithHomePlanetForSession(
                _requestedName,
                _pendingTraderAlias,
                _pendingAccountPassword,
                _pendingShipName,
                _pendingNewPlayerStarterShip,
                offer,
                planetName,
                _sessionId,
                out planetCreated);
        }
        catch (GameUserCapacityExceededException)
        {
            return RejectFullGame();
        }
        catch (GameShipCapacityExceededException)
        {
            return RejectExhaustedShipRegistry();
        }
        catch (GameAccessDeniedException exception)
        {
            return RejectAccessMode(game, exception.Result);
        }
        catch (InvalidOperationException)
        {
            ClearPendingGameEntry();
            _mode = SessionMode.GameMenu;
            return new SessionResponse(
                "That trader account changed while you were signing in.\r\n\r\n" +
                RenderGameMenu());
        }

        var showTodaysLog = _pendingShowTodaysLog;
        var federationTax = ApplyInitialFederationTax(player);
        ClearPendingGameEntry();
        return CompleteGameEntry(
            game,
            player,
            showTodaysLog,
            sinkPostGameEntryPadding: false,
            leadingText: "\r\n" +
                (planetCreated
                    ? string.Empty
                    : "\r\nI'm sorry, but not enough free matter exists for you to have a planet.\r\n" +
                      "You will be started without one.\r\n") +
                federationTax,
            renderEntryBanner: false,
            renderInitialSector: !planetCreated);
    }

    private SessionResponse CompleteNewAccountRegistrationWithoutHomePlanet(OpenTwGame game)
    {
        PlayerState player;
        try
        {
            player = game.RegisterTraderForSession(
                _requestedName,
                _pendingTraderAlias,
                _pendingAccountPassword,
                _pendingShipName,
                _pendingNewPlayerStarterShip,
                _sessionId);
        }
        catch (GameUserCapacityExceededException)
        {
            return RejectFullGame();
        }
        catch (GameShipCapacityExceededException)
        {
            return RejectExhaustedShipRegistry();
        }
        catch (GameAccessDeniedException exception)
        {
            return RejectAccessMode(game, exception.Result);
        }
        catch (InvalidOperationException)
        {
            ClearPendingGameEntry();
            _mode = SessionMode.GameMenu;
            return new SessionResponse(
                "That trader account changed while you were signing in.\r\n\r\n" +
                RenderGameMenu());
        }

        var showTodaysLog = _pendingShowTodaysLog;
        var federationTax = ApplyInitialFederationTax(player);
        var noPlanetText = game.GameplayRules.NewPlayerPlanetsEnabled
            ? "I'm sorry, but not enough free matter exists for you to have a planet.\r\n" +
              "You will be started without one.\r\n\r\n"
            : string.Empty;
        ClearPendingGameEntry();
        return CompleteGameEntry(
            game,
            player,
            showTodaysLog,
            sinkPostGameEntryPadding: false,
            leadingText: "\r\n\r\n" + noPlanetText + federationTax,
            renderEntryBanner: false,
            renderInitialSector: true);
    }

    private static string ApplyInitialFederationTax(PlayerState player)
    {
        if (player.Credits <= 100_000 || player.Alignment < 0)
        {
            return string.Empty;
        }

        var tax = (long)Math.Floor(player.Credits * 0.05m);
        player.Credits -= tax;
        var alignmentIncrease = tax / 1_500;
        if (alignmentIncrease > 0 && alignmentIncrease < 32_000)
        {
            player.Alignment += alignmentIncrease;
        }

        var contribution = alignmentIncrease switch
        {
            >= 32_000 => "For this generous contribution the Federation thanks you for your aid!\r\n",
            > 0 => $"For this generous contribution your alignment went up by {alignmentIncrease:N0} point(s).\r\n",
            _ => string.Empty
        };
        return
            $"Tax time! You are being taxed {tax:N0} credits (5%)\r\n" +
            "to help support the Federation's struggle against the Ferrengi.\r\n" +
            contribution +
            "\r\n";
    }

    private static string NormalizeBoundedName(string value, int maximumLength)
    {
        var normalized = value.Trim();
        return normalized.Length > maximumLength
            ? normalized[..maximumLength]
            : normalized;
    }

    private static bool IsValidPrintableName(string value, int maximumLength)
    {
        return value.Length > 0 && value.Length <= maximumLength && !value.Any(char.IsControl);
    }

    private string RenderNewAccountIdentityPrompt()
    {
        return
            "\r\nNotice: If you don't play for 30 days, your ship\r\n" +
            "and your assets will be removed to make room for someone else.\r\n\r\n" +
            "Do you wish to make up a new Alias for your Trader Name,\r\n" +
            $"or would you rather use your BBS name of {_requestedName}?\r\n" +
            "Use (N)ew Name or (B)BS Name [B] ? ";
    }

    private SessionResponse RejectFullGame()
    {
        ClearPendingGameEntry();
        _mode = SessionMode.GameMenu;
        return new SessionResponse(
            "\r\nI'm sorry but the game is full.\r\n" +
            "Please leave a message for the Sysop so\r\n" +
            "he can save a space for you when one opens up.\r\n\r\n" +
            RenderGameMenu());
    }

    private SessionResponse RejectExhaustedShipRegistry()
    {
        ClearPendingGameEntry();
        _mode = SessionMode.GameMenu;
        _pendingDisplayPages.Enqueue(TerminalOutput.FromText(RenderGameMenu()));
        return new SessionResponse(
            "\r\nWe're sorry, but all of the ships are in use in OpenTW.\r\n" +
            "Please inform the Sysop and perhaps they can remove some\r\n" +
            "inactive players.   \r\n\r\n" +
            "[Pause]\r\n");
    }

    private SessionResponse RejectAccessMode(
        OpenTwGame game,
        TraderSessionEntryResult result,
        string leadingText = "")
    {
        if (result == TraderSessionEntryResult.FutureDatedGameEntry)
        {
            ClearPendingGameEntry();
            _pendingGame = game;
            _mode = SessionMode.FutureDatedGameEntryPause;
            return new SessionResponse(
                leadingText +
                game.RenderFutureDatedGameEntryDenial(_requestedName) +
                "[Pause]\r\n");
        }

        ClearPendingGameEntry();
        _mode = SessionMode.GameMenu;
        if (result == TraderSessionEntryResult.AlreadyActive)
        {
            return new SessionResponse(
                leadingText +
                "\r\nThis player is already in the game and is not responding!\r\n" +
                "Please report this to the sysop.\r\n",
                Disconnect: true);
        }

        var schedule = game.GameplayRules.AccessSchedule;
        var accessDescription = schedule is { Length: > 1 }
            ? "Access to this game is limited.  Access modes are as follows:\r\n\r\n" +
              game.RenderAccessSchedule() + "\r\n"
            : string.Empty;
        var message = result switch
        {
            TraderSessionEntryResult.SinglePlayerAccessDenied =>
                "Another player is already playing!\r\n\r\nPlease try back later!",
            TraderSessionEntryResult.SingleCorporationAccessDenied =>
                "Another corporation is already playing!  Please try back later!",
            TraderSessionEntryResult.GameClosed => RenderClosedAccessMessage(game),
            TraderSessionEntryResult.DeathDelayed =>
                "You have been destroyed too many times today.\r\n\r\n" +
                "You may enter the game again after midnight.",
            _ => throw new ArgumentOutOfRangeException(nameof(result), result, null)
        };
        return new SessionResponse(
            leadingText + accessDescription + message + "\r\n\r\n" + RenderGameMenu());
    }

    private SessionResponse HandleFutureDatedGameEntryPause()
    {
        _pendingGame = null;
        _mode = SessionMode.GameMenu;
        return new SessionResponse(TerminalOutput.Empty, Disconnect: true);
    }

    private static string RenderClosedAccessMessage(OpenTwGame game)
    {
        var state = game.CurrentAccessScheduleState;
        if (state.NextEntry is null || state.NextEntry.Mode == GameAccessMode.Closed)
        {
            return "The game is currently closed.\r\n\r\nPlease try back later!";
        }

        return "The game is currently closed.\r\n\r\nIt will reopen at " +
            state.NextEntry.StartTime + ".  Please try back later!";
    }

    private SessionResponse RejectNewTraderEntry(
        NewTraderEntryRestriction restriction,
        string leadingText = "")
    {
        ClearPendingGameEntry();
        _mode = SessionMode.GameMenu;
        var message = restriction switch
        {
            NewTraderEntryRestriction.ClosedGame =>
                "I'm sorry, but this is a closed game.  You must request a player account from\r\n" +
                "the game administrator before joining this game.\r\n",
            NewTraderEntryRestriction.TournamentEntryClosed =>
                "I'm sorry, but the game is in tournament mode and is no longer\r\n" +
                "accepting new players.  If you have any questions, write\r\n" +
                "mail to the Sysop.\r\n",
            _ => throw new ArgumentOutOfRangeException(nameof(restriction), restriction, null)
        };
        return new SessionResponse(
            leadingText + message + "\r\n" + RenderGameMenu());
    }

    private SessionResponse RejectTournamentDestroyed(string leadingText)
    {
        ClearPendingGameEntry();
        _mode = SessionMode.GameMenu;
        return new SessionResponse(
            leadingText +
            "Sorry, you have been blown up too many times and are\r\n" +
            "now out of the tournament!\r\n\r\n" +
            RenderGameMenu());
    }

    private SessionResponse CompletePendingGameEntry(
        OpenTwGame game,
        PlayerState player,
        string leadingText = "",
        bool renderEntryBanner = true)
    {
        var showTodaysLog = _pendingShowTodaysLog;
        var sinkPostGameEntryPadding = _pendingSinkPostGameEntryPadding;
        ClearPendingGameEntry();
        return CompleteGameEntry(
            game,
            player,
            showTodaysLog,
            sinkPostGameEntryPadding,
            leadingText,
            renderEntryBanner);
    }

    private void ClearPendingGameEntry()
    {
        _pendingGameEntryContinuation = null;
        _pendingGame = null;
        _pendingShowTodaysLog = false;
        _pendingSinkPostGameEntryPadding = false;
        _establishingLegacyPassword = false;
        _acceptSingleCorporationAccessOffer = false;
        _pendingAccountPassword = string.Empty;
        _failedAccountPasswordAttempts = 0;
        _pendingTraderAlias = string.Empty;
        _pendingShipName = string.Empty;
        _pendingNewPlayerStarterShip = null;
        _pendingNewPlayerHomePlanet = null;
    }

    private SessionResponse CompleteGameEntry(
        OpenTwGame game,
        PlayerState player,
        bool showTodaysLog,
        bool sinkPostGameEntryPadding,
        string leadingText = "",
        bool renderEntryBanner = true,
        bool renderInitialSector = false)
    {
        BeginDailyPlayTimeAccounting(player);
        if (HasReachedDailyTimeLimit(game, player))
        {
            game.Leave(player, _sessionId);
            _player = null;
            _mode = _presentStartupSequence
                ? SessionMode.GameEntryMenu
                : SessionMode.GameMenu;
            if (_presentStartupSequence)
            {
                _pendingGame = game;
            }

            return new SessionResponse(
                leadingText +
                "\r\nYou are out of time for the day.\r\n\r\n" +
                (_presentStartupSequence ? RenderGameEntryMenu(game) : RenderGameMenu()));
        }

        _activeGame = game;
        _postGameEntryPaddingFieldsRemaining = sinkPostGameEntryPadding ? PostGameEntryPaddingFields : 0;
        _isSinkingPostGameEntryText = false;
        var gameEntryPreparation = game.PrepareGameEntryState(player);
        var gameEntryNotice = game.ConsumeGameEntryNotice(player);

        if (_presentStartupSequence &&
            gameEntryPreparation.VisitKind != GameEntryVisitKind.FirstEntry)
        {
            _pendingGameEntryContinuation = new PendingGameEntryContinuation(
                game,
                player,
                gameEntryPreparation,
                gameEntryNotice,
                renderEntryBanner,
                renderInitialSector);

            var returningOutput = new TerminalOutputBuilder()
                .AppendText(leadingText)
                .AppendText(showTodaysLog ? game.RenderEntryDailyLog() + "\r\n" : string.Empty);
            if (gameEntryPreparation.VisitKind == GameEntryVisitKind.SameDayReturn)
            {
                returningOutput.AppendText(gameEntryPreparation.Text);
            }

            returningOutput.AppendOutput(game.RenderGameEntryMessageSearchOutput(player, out var hasMessages));
            if (!hasMessages)
            {
                _mode = SessionMode.GameEntryMailboxPause;
                returningOutput.AppendText("[Pause]\r\n");
            }
            else
            {
                _mode = SessionMode.GameEntryMailboxDeleteConfirmation;
                returningOutput.AppendText("[Pause] - Delete messages? (Y/N) [N] ");
            }

            return new SessionResponse(returningOutput.ToOutput());
        }

        if (player.ReplacementShipNeedsNaming)
        {
            _mode = SessionMode.ReplacementShipName;
            return new SessionResponse(
                new TerminalOutputBuilder()
                    .AppendText(leadingText)
                    .AppendText(showTodaysLog ? game.RenderEntryDailyLog() + "\r\n" : string.Empty)
                    .AppendText(gameEntryPreparation.Text)
                    .AppendText(gameEntryNotice)
                    .ToOutput());
        }

        _mode = SessionMode.InGame;

        var output = new TerminalOutputBuilder()
            .AppendText(leadingText)
            .AppendText(showTodaysLog ? game.RenderEntryDailyLog() + "\r\n" : string.Empty)
            .AppendText(gameEntryPreparation.Text)
            .AppendText(gameEntryNotice)
            .AppendText(renderEntryBanner && !_presentStartupSequence
                ? "OpenTW game module now loading.\r\n\r\n"
                : string.Empty)
            .AppendText(renderEntryBanner ? $"Welcome to {game.Name}, {player.Name}.\r\n\r\n" : string.Empty);

        return FinishGameEntrySector(output, game, player, renderEntryBanner || renderInitialSector);
    }

    private SessionResponse HandleGameEntryMailboxPause()
    {
        return ContinueGameEntryWithAvoidScan();
    }

    private SessionResponse HandleGameEntryMailboxDeleteConfirmation(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection is not ("Y" or "N"))
        {
            return SilentlyIgnoreImmediateInput();
        }

        var continuation = RequirePendingGameEntryContinuation();
        if (selection == "Y" && !continuation.Game.TryClearGameEntryMailbox(continuation.Player, _sessionId))
        {
            return RejectStaleGameEntry();
        }

        return ContinueGameEntryWithAvoidScan();
    }

    private SessionResponse ContinueGameEntryWithAvoidScan()
    {
        var continuation = RequirePendingGameEntryContinuation();
        var output = continuation.Game.RenderGameEntryAvoidScanOutput(continuation.Player, out var hasAvoids);
        if (!hasAvoids)
        {
            return FinishReturningGameEntry(output);
        }

        _mode = SessionMode.GameEntryAvoidClearSomeConfirmation;
        return new SessionResponse(output);
    }

    private SessionResponse HandleGameEntryAvoidClearSomeConfirmation(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection is not ("Y" or "N"))
        {
            return SilentlyIgnoreImmediateInput();
        }

        if (selection == "N")
        {
            return FinishReturningGameEntry(TerminalOutput.FromText("\r\n"));
        }

        _mode = SessionMode.GameEntryAvoidClearAllConfirmation;
        return new SessionResponse("Do you wish to clear ALL avoids? (Y/N) [N] ");
    }

    private SessionResponse HandleGameEntryAvoidClearAllConfirmation(string line)
    {
        var selection = string.IsNullOrWhiteSpace(line)
            ? "N"
            : line.Trim().ToUpperInvariant();
        if (selection is not ("Y" or "N"))
        {
            return SilentlyIgnoreImmediateInput();
        }

        var continuation = RequirePendingGameEntryContinuation();
        if (selection == "Y")
        {
            if (!continuation.Game.TryClearGameEntryAvoids(continuation.Player, _sessionId))
                return RejectStaleGameEntry();
            return FinishReturningGameEntry(
                TerminalOutput.FromText("Avoided sectors Cleared.\r\n\r\n"));
        }

        _mode = SessionMode.GameEntryAvoidClearSector;
        return new SessionResponse("Enter the sector you wish to clear  ");
    }

    private SessionResponse HandleGameEntryAvoidClearSector(string line)
    {
        var continuation = RequirePendingGameEntryContinuation();
        var input = line.Trim();
        TerminalOutput output;
        if (!long.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sectorId) ||
            sectorId < 1 ||
            !continuation.Game.TryGetSector(sectorId, out _))
        {
            output = TerminalOutput.FromText("Invalid sector number \r\n\r\n");
        }
        else
        {
            if (!continuation.Game.TryClearGameEntryAvoids(continuation.Player, _sessionId, sectorId))
                return RejectStaleGameEntry();
            output = TerminalOutput.FromText(
                sectorId.ToString(CultureInfo.InvariantCulture) +
                "  has been cleared and will be used in future plots.\r\n\r\n");
        }

        return FinishReturningGameEntry(output);
    }

    private SessionResponse RejectStaleGameEntry()
    {
        // The current owner may be using the same player object; do not charge
        // play time to it while tearing down this stale session.
        _pendingGameEntryContinuation = null;
        _activeGame = null;
        _player = null;
        return new SessionResponse("This trader session is no longer active.\r\n",
            Disconnect: true, DiscardPendingInput: true);
    }

    private SessionResponse FinishReturningGameEntry(TerminalOutput leadingOutput)
    {
        var continuation = RequirePendingGameEntryContinuation();
        _pendingGameEntryContinuation = null;
        var output = new TerminalOutputBuilder()
            .AppendOutput(leadingOutput);
        if (continuation.Preparation.VisitKind == GameEntryVisitKind.PriorDayReturn)
        {
            output.AppendText(continuation.Preparation.Text);
        }

        output.AppendText(continuation.GameEntryNotice);
        if (continuation.Player.ReplacementShipNeedsNaming)
        {
            _mode = SessionMode.ReplacementShipName;
            return new SessionResponse(output.ToOutput());
        }

        _mode = SessionMode.InGame;
        output
            .AppendText(continuation.RenderEntryBanner && !_presentStartupSequence
                ? "OpenTW game module now loading.\r\n\r\n"
                : string.Empty)
            .AppendText(continuation.RenderEntryBanner
                ? $"Welcome to {continuation.Game.Name}, {continuation.Player.Name}.\r\n\r\n"
                : string.Empty);
        return FinishGameEntrySector(output, continuation.Game, continuation.Player,
            continuation.RenderEntryBanner || continuation.RenderInitialSector);
    }

    private SessionResponse FinishGameEntrySector(
        TerminalOutputBuilder output,
        OpenTwGame game,
        PlayerState player,
        bool renderInitialSector)
    {
        var result = game.CompleteGameEntry(player, renderInitialSector);
        output.AppendOutput(result.Output);
        if (result.ExitToGameMenu)
        {
            CommitDailyPlayTime(applyMinimumLoginCharge: true);
            game.Leave(player, _sessionId);
            _activeGame = null;
            _player = null;
            _mode = _presentStartupSequence ? SessionMode.GameEntryMenu : SessionMode.GameMenu;
            if (_presentStartupSequence)
            {
                _pendingGame = game;
            }

            output.AppendText(_presentStartupSequence ? RenderGameEntryMenu(game) : RenderGameMenu());
        }

        return new SessionResponse(output.ToOutput());
    }

    private PendingGameEntryContinuation RequirePendingGameEntryContinuation()
    {
        return _pendingGameEntryContinuation
            ?? throw new InvalidOperationException("No returning game entry is pending.");
    }

    private SessionResponse HandleGameCommand(
        string line,
        bool pendingDisplayAbortRequested,
        bool pendingClientInputAvailable)
    {
        if (_activeGame is null || _player is null)
        {
            _mode = SessionMode.GameMenu;
            return new SessionResponse("No active game.\r\n" + RenderGameMenu());
        }

        if (TrySinkPostGameEntryPadding(line, out var paddingResponse))
        {
            return paddingResponse;
        }

        AccrueDailyPlayTime();
        if (HasReachedDailyTimeLimit(_activeGame, _player))
        {
            return ExitForDailyTimeLimit();
        }

        if (_requireAccountPasswords &&
            _player.PromptMode == PromptMode.ComputerSettingsAccountNewPassword &&
            string.IsNullOrEmpty(line))
        {
            return new SessionResponse("Passwords must contain 1 to 8 characters.\r\n\r\nPassword? ");
        }

        if (_player.PromptMode == PromptMode.Command &&
            line == "+" &&
            _clientMapDescriptorProvider?.Invoke(_activeGame) is { } descriptor)
        {
            var output = new TerminalOutputBuilder()
                .AppendPreformattedText("\r\n" + descriptor.ToFrame() + "\r\n")
                .AppendPreformattedText(_activeGame.RenderCurrentPrompt(_player))
                .ToOutput();
            return new SessionResponse(
                output,
                SuppressInputEcho: true);
        }

        var promptBefore = _player.PromptMode;
        var traderNameSelectionBefore = _player.PendingTraderNameSelection;
        var hailingTargetBefore = _player.PendingHailingFrequencyTargetId;
        var sectorBefore = _player.CurrentSectorId;
        var gameplayRules = _activeGame.GameplayRules;
        var result = _activeGame.Execute(
            _player,
            line,
            pendingDisplayAbortRequested,
            pendingClientInputAvailable);
        var actionDelayKind = result.ActionDelayKind;
        if (actionDelayKind == GameActionDelayKind.None &&
            _player.CurrentSectorId != sectorBefore)
        {
            actionDelayKind = promptBefore is PromptMode.CitadelPlanetaryTransWarpEngage
                ? GameActionDelayKind.PlanetMovement
                : GameActionDelayKind.ShipMovement;
        }

        var actionDelayNormalUnits = actionDelayKind == GameActionDelayKind.ShipMovement
            ? Math.Max(1, _player.TurnsPerWarp)
            : result.ActionDelayNormalUnits;
        var actionDelayMilliseconds = gameplayRules.EffectiveActionDelays.ResolveMilliseconds(
            actionDelayKind,
            actionDelayNormalUnits,
            result.ActionDelayDistance);
        result = result with
        {
            Output = ResolveConfiguredActionDelays(
                result.Output,
                gameplayRules.EffectiveActionDelays)
        };
        var interruptActionDelayOnInput =
            actionDelayMilliseconds > 0 ||
            result.Output.Elements.Any(element => element.InterruptDelayOnInput);
        if (result.ExitToGameMenu)
        {
            var exitedGame = _activeGame;
            CommitDailyPlayTime(applyMinimumLoginCharge: true);
            exitedGame.Leave(_player, _sessionId);
            _activeGame = null;
            _player = null;
            _mode = _presentStartupSequence
                ? SessionMode.GameEntryMenu
                : SessionMode.GameMenu;
            if (_presentStartupSequence)
            {
                _pendingGame = exitedGame;
            }

            var output = new TerminalOutputBuilder()
                .AppendOutput(result.Output)
                .AppendText(_presentStartupSequence
                    ? RenderGameEntryMenu(exitedGame)
                    : RenderGameMenu())
                .ToOutput();

            return new SessionResponse(
                output,
                result.Disconnect,
                DiscardPendingInput: result.DiscardPendingInput,
                LatencyMilliseconds: gameplayRules.LatencyMilliseconds,
                ActionDelayMilliseconds: actionDelayMilliseconds,
                ActionDelayKind: actionDelayKind,
                InterruptActionDelayOnInput:
                    result.InterruptActionDelayOnInput || interruptActionDelayOnInput);
        }

        var changedTraderNameQuestion = !ReferenceEquals(traderNameSelectionBefore, _player.PendingTraderNameSelection) ||
            promptBefore == PromptMode.HailingFrequencyConfirmation && hailingTargetBefore != _player.PendingHailingFrequencyTargetId;
        var answeredServiceNameConfirmation = traderNameSelectionBefore?.PromptMode == promptBefore;
        if (answeredServiceNameConfirmation)
        {
            result = result with
            {
                Output = new TerminalOutputBuilder()
                    .AppendAnsiSequence("\u001b[0;1;36m")
                    .AppendPreformattedText(line.Equals("Y", StringComparison.OrdinalIgnoreCase) ? "Yes" : "No")
                    .AppendAnsiSequence("\u001b[0m")
                    .AppendPreformattedText("\r\n")
                    .AppendOutput(result.Output)
                    .ToOutput()
            };
        }
        var silentlyIgnoredInput = !changedTraderNameQuestion && IsSilentlyIgnoredPromptInput(
            promptBefore,
            _player.PromptMode,
            line,
            result);
        if (silentlyIgnoredInput)
        {
            result = result with { Output = TerminalOutput.Empty };
        }
        var preserveNextTerminator = silentlyIgnoredInput;
        return PaginateResponse(new SessionResponse(
            result.Output,
            result.Disconnect,
            PreserveNextTerminator: preserveNextTerminator,
            SuppressInputEcho: silentlyIgnoredInput || answeredServiceNameConfirmation,
            LatencyMilliseconds: gameplayRules.LatencyMilliseconds,
            ActionDelayMilliseconds: actionDelayMilliseconds,
            DiscardPendingInput: result.DiscardPendingInput,
            ActionDelayKind: actionDelayKind,
            InterruptActionDelayOnInput:
                result.InterruptActionDelayOnInput || interruptActionDelayOnInput));
    }

    private static TerminalOutput ResolveConfiguredActionDelays(
        TerminalOutput output,
        GameplayActionDelaySettings settings)
    {
        if (!output.Elements.Any(element => element.Kind == TerminalOutputElementKind.ActionDelay))
        {
            return output;
        }

        var resolved = new List<TerminalOutputElement>(output.Elements.Count);
        foreach (var element in output.Elements)
        {
            if (element.Kind != TerminalOutputElementKind.ActionDelay)
            {
                resolved.Add(element);
                continue;
            }

            var milliseconds = settings.ResolveMilliseconds(
                element.ActionDelayKind,
                element.ActionDelayNormalUnits,
                element.ActionDelayDistance);
            if (milliseconds > 0)
            {
                resolved.Add(TerminalOutputElement.Pause(
                    TimeSpan.FromMilliseconds(milliseconds),
                    interruptOnInput: true));
            }
        }

        return TerminalOutput.FromElements(resolved);
    }

    private void BeginDailyPlayTimeAccounting(PlayerState player)
    {
        _player = player;
        NormalizeDailyPlayTimeDate(player);
        _dailyPlayTimeAccountedAtUtc = _timeProvider.GetUtcNow();
        _dailyPlayTimeAccountedThisSessionMilliseconds = 0;
    }

    private void NormalizeDailyPlayTimeDate(PlayerState player)
    {
        var localDate = _timeProvider.GetLocalNow()
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (player.DailyPlayTimeLocalDate.Equals(localDate, StringComparison.Ordinal))
        {
            return;
        }

        player.DailyPlayTimeLocalDate = localDate;
        player.DailyPlayTimeMilliseconds = 0;
        _dailyPlayTimeAccountedThisSessionMilliseconds = 0;
        _dailyPlayTimeAccountedAtUtc = _timeProvider.GetUtcNow();
    }

    private void AccrueDailyPlayTime()
    {
        if (_activeGame is null || _player is null || _dailyPlayTimeAccountedAtUtc is null)
        {
            return;
        }

        NormalizeDailyPlayTimeDate(_player);
        var now = _timeProvider.GetUtcNow();
        var elapsedMilliseconds = Math.Max(
            0L,
            (long)(now - _dailyPlayTimeAccountedAtUtc.Value).TotalMilliseconds);
        if (elapsedMilliseconds > 0)
        {
            _player.DailyPlayTimeMilliseconds = checked(
                _player.DailyPlayTimeMilliseconds + elapsedMilliseconds);
            _dailyPlayTimeAccountedThisSessionMilliseconds = checked(
                _dailyPlayTimeAccountedThisSessionMilliseconds + elapsedMilliseconds);
        }

        _dailyPlayTimeAccountedAtUtc = now;
    }

    private void CommitDailyPlayTime(bool applyMinimumLoginCharge)
    {
        AccrueDailyPlayTime();
        if (!applyMinimumLoginCharge || _activeGame is null || _player is null)
        {
            return;
        }

        var minimumMilliseconds = checked(
            (long)_activeGame.GameplayRules.MinimumLoginMinutes * 60_000L);
        var additionalCharge = Math.Max(
            0L,
            minimumMilliseconds - _dailyPlayTimeAccountedThisSessionMilliseconds);
        _player.DailyPlayTimeMilliseconds = checked(
            _player.DailyPlayTimeMilliseconds + additionalCharge);
        _dailyPlayTimeAccountedThisSessionMilliseconds += additionalCharge;
        _dailyPlayTimeAccountedAtUtc = null;
    }

    private static bool HasReachedDailyTimeLimit(OpenTwGame game, PlayerState player)
    {
        var limitMinutes = game.GameplayRules.TimeLimitMinutesPerDay;
        return limitMinutes > 0 &&
            player.DailyPlayTimeMilliseconds >= checked((long)limitMinutes * 60_000L);
    }

    private bool TryExitForDailyTimeLimit(out SessionResponse response)
    {
        if (_activeGame is null || _player is null)
        {
            response = new SessionResponse(TerminalOutput.Empty);
            return false;
        }

        AccrueDailyPlayTime();
        if (!HasReachedDailyTimeLimit(_activeGame, _player))
        {
            response = new SessionResponse(TerminalOutput.Empty);
            return false;
        }

        response = ExitForDailyTimeLimit();
        return true;
    }

    private SessionResponse ExitForDailyTimeLimit()
    {
        var exitedGame = _activeGame!;
        var player = _player!;
        exitedGame.Leave(player, _sessionId);
        ClearPendingGameEntry();
        _pendingDisplayPages.Clear();
        _pendingSessionOutput.Clear();
        _postGameEntryPaddingFieldsRemaining = 0;
        _isSinkingPostGameEntryText = false;
        _activeGame = null;
        _player = null;
        _dailyPlayTimeAccountedAtUtc = null;
        _mode = _presentStartupSequence
            ? SessionMode.GameEntryMenu
            : SessionMode.GameMenu;
        if (_presentStartupSequence)
        {
            _pendingGame = exitedGame;
        }

        return new SessionResponse(
            "\r\nYou are out of time for the day.\r\n\r\n" +
            (_presentStartupSequence ? RenderGameEntryMenu(exitedGame) : RenderGameMenu()));
    }

    private bool IsSilentlyIgnoredPromptInput(
        PromptMode promptBefore,
        PromptMode promptAfter,
        string input,
        GameCommandResult result)
    {
        if (promptBefore != promptAfter ||
            promptBefore is PromptMode.Stardock)
        {
            return false;
        }

        var inputMode = InputMode;
        if (inputMode is InputDispatchMode.YesNo or InputDispatchMode.QuitConfirmation &&
            input.Length == 1 &&
            char.ToUpperInvariant(input[0]) is 'Y' or 'N')
        {
            return false;
        }

        var isImmediatePrompt =
            inputMode is InputDispatchMode.SingleCharacter or
                InputDispatchMode.SingleCharacterOrEnter or
                InputDispatchMode.YesNo or
                InputDispatchMode.QuitConfirmation ||
            inputMode == InputDispatchMode.CommandPrompt &&
                promptBefore is (PromptMode.SectorFighterAction or
                    PromptMode.SectorFighterQuantity);
        var canBeSilentlyIgnored =
            input.Length == 1 ||
            input.Length == 0 && inputMode == InputDispatchMode.SingleCharacter;
        if (!isImmediatePrompt || !canBeSilentlyIgnored)
        {
            return false;
        }

        if (result.Output.Elements.Count == 0)
        {
            return true;
        }

        if (result.Output.Elements.Any(element => element.Kind == TerminalOutputElementKind.ControlBytes && !element.Bytes.IsEmpty))
            return false;

        var text = result.Text;
        return text.Equals(_activeGame!.RenderCurrentPrompt(_player!), StringComparison.Ordinal) ||
            text.StartsWith("Invalid ", StringComparison.Ordinal) ||
            text.StartsWith("Please answer Yes or No.", StringComparison.Ordinal) ||
            text.StartsWith("That is not a valid ", StringComparison.Ordinal);
    }

    private SessionResponse PaginateResponse(SessionResponse response)
    {
        const string pauseMarker = "[Pause]\r\n";
        var text = response.Text;
        var isDailyJournal =
            text.Contains("OpenTW -=-=-=-=-=-=-=-=-=-", StringComparison.Ordinal) &&
            text.Contains("Daily Journal", StringComparison.Ordinal);
        var isComputerMail = text.Contains("<Read messages>", StringComparison.Ordinal);
        var isComputerHelp = text.Contains("COMPUTER MENU\r\n", StringComparison.Ordinal);
        var isStarportConstructionHelp = _player?.PromptMode == PromptMode.StarportChoice &&
            text.Contains("-=-=- StarPort Construction -=-=-\r\n", StringComparison.Ordinal);
        var isTransporterDetails =
            text.Contains("Ship Name      :", StringComparison.Ordinal) &&
            text.Contains("Choose which ship to beam to (Q=Quit) ", StringComparison.Ordinal);
        var isTransporterEntry = _player?.PromptMode == PromptMode.TransporterShip &&
            text.Contains("<Transport to Ship>\r\n", StringComparison.Ordinal);
        if (!isDailyJournal && !isComputerMail && !isComputerHelp && !isStarportConstructionHelp &&
            !isTransporterDetails && !isTransporterEntry)
        {
            return response;
        }

        var markerIndex = text.IndexOf(pauseMarker, StringComparison.Ordinal);
        if (markerIndex < 0)
        {
            return response;
        }

        var pages = response.Output.SplitAfterText(pauseMarker);
        if (pages.Count <= 1)
        {
            return response;
        }

        foreach (var page in pages)
        {
            _pendingDisplayPages.Enqueue(page);
        }

        var firstPage = _pendingDisplayPages.Dequeue();
        return new SessionResponse(
            firstPage,
            response.Disconnect,
            response.PreserveNextTerminator,
            response.SuppressInputEcho,
            response.LatencyMilliseconds,
            response.ActionDelayMilliseconds,
            response.DiscardPendingInput);
    }

    private bool TrySinkPostGameEntryPadding(string line, out SessionResponse response)
    {
        response = new SessionResponse(TerminalOutput.Empty);

        if (_postGameEntryPaddingFieldsRemaining <= 0)
        {
            return false;
        }

        var trimmed = line.Trim();
        if (trimmed is "/" or "#" or "@" or "^" or "|")
        {
            _postGameEntryPaddingFieldsRemaining = 0;
            _isSinkingPostGameEntryText = false;
            return false;
        }

        if (trimmed.Length == 0 || trimmed == "*")
        {
            _postGameEntryPaddingFieldsRemaining--;
            _isSinkingPostGameEntryText = false;
            return true;
        }

        if (_isSinkingPostGameEntryText)
        {
            return true;
        }

        if (IsPostGameEntryPaddingText(trimmed))
        {
            _isSinkingPostGameEntryText = true;
            if (trimmed.Length > 1)
            {
                _postGameEntryPaddingFieldsRemaining--;
                _isSinkingPostGameEntryText = false;
            }

            return true;
        }

        _postGameEntryPaddingFieldsRemaining = 0;
        return false;
    }

    private static bool IsPostGameEntryPaddingText(string text)
    {
        return text.Length > 0 && text.All(character => char.IsLetterOrDigit(character) || character is '_' or '-' or '.');
    }

    private string RenderGameMenu()
    {
        if (_basicCrawlerMenuPresentation)
        {
            var basicMenu = new StringBuilder();
            var games = _games.Values.OrderBy(game => game.Key).ToArray();
            for (var index = 0; index < games.Length; index += 2)
            {
                var left = $"<{games[index].Key}> {games[index].Name}";
                basicMenu.Append(index + 1 < games.Length ? left.PadRight(40) : left);
                if (index + 1 < games.Length)
                {
                    basicMenu.Append('<')
                        .Append(games[index + 1].Key)
                        .Append("> ")
                        .Append(games[index + 1].Name);
                }
                basicMenu.Append("\n\r");
            }

            return basicMenu
                .Append("\n\r<#> Players Online\n\r")
                .Append("<!> View game descriptions\n\r\n\r")
                .Append("<Q> Quit\n\r\r\n")
                .Append(RenderGameMenuPrompt())
                .ToString();
        }

        if (_presentStartupSequence)
        {
            var serverMenu = new StringBuilder()
                .Append("                                 Games Online\r\n\r\n");

            var games = _games.Values.OrderBy(game => game.Key).ToArray();
            foreach (var game in games)
            {
                serverMenu
                    .Append('<')
                    .Append(game.Key)
                    .Append("> ")
                    .Append(game.Name.PadRight(24))
                    .Append(" [")
                    .Append(game.SectorCount)
                    .Append(" sectors]  ")
                    .Append(game.OnlineCount)
                    .Append(" online\r\n");
            }

            serverMenu
                .Append("\r\n<#> Players Online\r\n")
                .Append("<!> View game descriptions\r\n");

            return serverMenu
                .Append("<Q> Quit\r\n\r\n")
                .Append(RenderGameMenuPrompt())
                .ToString();
        }

        var output = new StringBuilder();

        output.Append("   ==-- OpenTW --==\r\n\r\n");
        output.Append("   T - Play OpenTW\r\n");
        output.Append("   I - Introduction & Help\r\n");
        output.Append("   S - View Game Settings\r\n");
        output.Append("   H - High scores\r\n");
        output.Append("   M - View Access Modes\r\n");
        output.Append("   X - Exit\r\n\r\n");
        output.Append("                                 Games Online\r\n\r\n");

        foreach (var game in _games.Values.OrderBy(game => game.Key))
        {
            output
                .Append('<')
                .Append(game.Key)
                .Append("> ")
                .Append(game.Name.PadRight(24))
                .Append(" [")
                .Append(game.SectorCount)
                .Append(" sectors]  ")
                .Append(game.OnlineCount)
                .Append(" online\r\n");
        }

        output.Append("\r\n<!> View game descriptions  <Q> Quit (Disconnect)\r\n\r\n");
        output.Append(RenderGameMenuPrompt());
        return output.ToString();
    }

    private static string RenderGameMenuPrompt()
    {
        return "Selection (? for menu): ";
    }

    private static string RenderGameMenuChoicePrompt()
    {
        return "Enter your choice: ";
    }

    private string RenderGameDescriptionMenu()
    {
        var games = _games.Values.OrderBy(game => game.Key).ToArray();
        var output = new StringBuilder(_presentStartupSequence ? ManagerClearScreen : string.Empty)
            .Append("Show Game Descriptions\r\n\r\n");
        for (var index = 0; index < games.Length; index += 2)
        {
            var entry = FormatDescriptionMenuEntry(games[index]);
            output.Append(index + 1 < games.Length ? entry.PadRight(_presentStartupSequence ? 39 : 40) : entry);
            if (index + 1 < games.Length)
            {
                output.Append(FormatDescriptionMenuEntry(games[index + 1]));
            }
            output.Append(_presentStartupSequence ? "\n\r" : "\r\n\r\n");
        }

        if (_presentStartupSequence) output.Append("\r\n");
        return output.Append("Select game (Q for none): ").ToString();
    }

    private static string FormatDescriptionMenuEntry(OpenTwGame game)
    {
        const int maximumNameLength = 34;
        var name = game.Name.Length <= maximumNameLength
            ? game.Name
            : game.Name[..maximumNameLength];
        return $"<{game.Key}> {name}";
    }

    private TerminalOutput RenderCurrentPromptOutput()
    {
        // A queued display page still owns the reader, not its successor prompt.
        if (_pendingDisplayPages.Count > 0)
            return TerminalOutput.Empty;

        return _mode switch
        {
            SessionMode.InGame when _activeGame is not null && _player is not null =>
                _activeGame.RenderCurrentPromptOutput(_player),
            SessionMode.NewAccountHomePlanetName when _pendingGame is not null && _pendingNewPlayerHomePlanet is not null =>
                _pendingGame.RenderNewPlayerHomePlanetNamePrompt(_pendingNewPlayerHomePlanet),
            _ => TerminalOutput.FromText(RenderCurrentPrompt())
        };
    }

    private string RenderCurrentPrompt()
    {
        return _mode switch
        {
            SessionMode.AwaitingName => "Please enter your name (ENTER for none): ",
            SessionMode.GameMenu => RenderGameMenuPrompt(),
            SessionMode.GameDescriptions => "Select game (Q for none): ",
            SessionMode.GameStats => "X - Exit\r\n",
            SessionMode.GameEntryMenu => RenderGameEntryMenuPrompt(),
            SessionMode.GameLogConfirmation => "Show today's log? (Y/N) [N] ",
            SessionMode.NewCharacterConfirmation =>
                "Would you like to start a new character in this game?  (Type Y or N) ",
            SessionMode.NewAccountAliasChoice => "Use (N)ew Name or (B)BS Name [B] ? ",
            SessionMode.NewAccountAliasName => "What Alias do you want to use? ",
            SessionMode.NewAccountAliasConfirmation =>
                $"{_pendingTraderAlias} is what you want? (Y/N) ",
            SessionMode.NewAccountShipName =>
                "What do you want to name your ship? (30 letters)\r\n",
            SessionMode.NewAccountShipNameConfirmation =>
                $"{_pendingShipName} is what you want? (Y/N) ",
            SessionMode.ReplacementShipName =>
                "What do you want to name your ship? (30 letters)\r\n",
            SessionMode.ReplacementShipNameConfirmation =>
                $"{_pendingShipName} is what you want? (Y/N) ",
            SessionMode.NewAccountHomePlanetName when
                _pendingGame is not null && _pendingNewPlayerHomePlanet is not null =>
                _pendingGame.RenderNewPlayerHomePlanetNamePrompt(
                    _pendingNewPlayerHomePlanet).ToPlainText(),
            SessionMode.SingleCorporationJoinConfirmation =>
                "Do you want to join that corporation? ",
            SessionMode.AccountPassword or
            SessionMode.NewAccountPassword or
            SessionMode.NewAccountPasswordConfirmation => "Password? ",
            SessionMode.NewAccountObserverConfirmation =>
                "Would you like this character to be an Observer? ",
            SessionMode.InGame when _activeGame is not null && _player is not null =>
                _activeGame.RenderCurrentPrompt(_player),
            _ => string.Empty
        };
    }

    private string RenderServerHandshake()
    {
        if (_basicCrawlerMenuPresentation)
        {
            return
                "OpenTW Game Server\n\r" +
                $"{OpenTwProduct.Identity}\n\r" +
                "\n\r" +
                "Server registered to OpenTW.org\n\r" +
                $"Supports up to 25 games and {_maximumSessions} nodes\n\r\n\r";
        }

        return $"OpenTW Server\r\nServer type: {OpenTwProduct.Identity}\r\n\r\n";
    }

    // The historical XML element is a discovery protocol field, not branding.
    private const string CrawlerReportRootElement = "TWGSData";

    private string RenderGameEntryMenu(OpenTwGame game)
    {
        var announcementOption = HasStartupAnnouncement(game)
            ? "   A - View Announcement\r\n"
            : string.Empty;
        if (_presentStartupSequence)
        {
            return
                "\r\n   ==-- OpenTW --==\r\n\r\n" +
                "   T - Play OpenTW\r\n" +
                "   I - Introduction & Help\r\n" +
                "   S - View Game Settings\r\n" +
                "   H - High scores\r\n" +
                "   M - View Access Modes\r\n" +
                announcementOption +
                "   X - Exit\r\n\r\n" +
                RenderGameEntryMenuPrompt();
        }

        return
            "OpenTW game module now loading.\r\n\r\n" +
            $"OpenTW Game: {game.Name}\r\n\r\n" +
            "   T - Play OpenTW\r\n" +
            "   I - Introduction & Help\r\n" +
            "   S - View Game Settings\r\n" +
            "   H - High scores\r\n" +
            "   M - View Access Modes\r\n" +
            announcementOption +
            "   X - Return to server\r\n\r\n" +
            RenderGameEntryMenuPrompt();
    }

    private static TerminalOutput RenderGameStartupScreen()
    {
        return OpenTwOpeningAssets.StartupScreen;
    }

    private string RenderGameWelcomeScreen(OpenTwGame game, bool showTodaysLog)
    {
        var output = new StringBuilder("\r\n");
        if (showTodaysLog)
        {
            output.Append(game.RenderEntryDailyLog()).Append("\r\n");
        }

        return output
            .Append("Initializing...\r\n\r\n")
            .Append("       Hello ")
            .Append(_requestedName)
            .Append(", welcome to:\r\n\r\n")
            .Append($"                    OpenTW version {OpenTwProduct.ReleaseName}\r\n\r\n")
            .Append("OpenTW is an interactive game of exploration, trade, and conflict.\r\n")
            .Append("Your account and ship are stored with this game.\r\n\r\n")
            .ToString();
    }

    private string RenderPlayersOnline()
    {
        var output = new StringBuilder()
            .Append("Players Online\r\n")
            .Append("--------------\r\n");

        foreach (var game in _games.Values.OrderBy(game => game.Key))
        {
            output
                .Append('<')
                .Append(game.Key)
                .Append("> ")
                .Append(game.Name)
                .Append(": ")
                .Append(game.OnlineCount)
                .Append(" online\r\n");
        }

        return output.Append("\r\n").ToString();
    }

    private static string RenderGameEntryMenuPrompt()
    {
        return "Enter your choice: ";
    }

    private string RenderGameSettings()
    {
        var game = _pendingGame ?? _activeGame ?? _games
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => pair.Value)
            .FirstOrDefault();
        var gameplayRules = game?.GameplayRules ?? GameplayRuleSettings.Default;
        var sectorCount = game?.SectorCount ?? 0;
        var generationSettings = game?.GenerationSettings;
        var refitPrices = game?.RefitPrices ?? RefitPriceSettings.Default;
        var actionDelays = gameplayRules.EffectiveActionDelays;
        var snapshot = game?.CaptureSnapshot();
        var humans = snapshot is null
            ? Array.Empty<PlayerState>()
            : snapshot.Players.Where(player => !player.IsAlien).ToArray();
        var aliens = snapshot is null
            ? Array.Empty<PlayerState>()
            : snapshot.Players.Where(player => player.IsAlien).ToArray();
        var ports = snapshot is null
            ? Array.Empty<OpenTwPortSnapshot>()
            : snapshot.Sectors
                .Where(sector => sector.Port is { ConstructionDaysRemaining: <= 0 })
                .Select(sector => sector.Port!)
                .ToArray();
        var planets = snapshot is null
            ? Array.Empty<OpenTwPlanetSnapshot>()
            : snapshot.Sectors.SelectMany(sector => sector.Planets).ToArray();
        var activeShipCount = snapshot?.Players.Sum(player => player.Ships.Count) ?? 0;
        var activeCorporationCount = snapshot?.Corporations.Count ?? 0;
        var activeFighterCount = snapshot is null
            ? 0
            : snapshot.Sectors.Sum(sector => sector.Fighters) +
              planets.Sum(planet => planet.Inventory.Fighters) +
              snapshot.Players.Sum(player => player.Ships.Values.Sum(ship => ship.Fighters));
        var activeMineCount = snapshot?.Sectors.Sum(
            sector => sector.ArmidMines + sector.LimpetMines) ?? 0;
        var portValue = ports.Sum(port => port.TreasuryCredits);
        var citadelPercent = planets.Length == 0
            ? 0
            : (int)Math.Round(
                planets.Count(planet => planet.Inventory.CitadelLevel > 0) * 100d / planets.Length,
                MidpointRounding.AwayFromZero);
        var maximumAlienPopulation = game?.ActiveAlienRaces.Sum(
            race => race.Behavior.MaximumPopulation) ?? 0;
        var localNow = game?.GetStellarLocalNow() ?? _timeProvider.GetLocalNow();
        var startDay = game is null
            ? "01/01/54"
            : game.GetStellarLocalTime(game.CreatedAtUtc)
                .ToString("MM/dd/yy", CultureInfo.InvariantCulture);
        var lastExternDay = game is null || snapshot is null
            ? startDay
            : game.GetStellarLocalTime(snapshot.LastFederationExternAtUtc)
                .ToString("MM/dd/yy", CultureInfo.InvariantCulture);
        var lastBustClearDay = game is null || snapshot is null
            ? startDay
            : game.GetStellarLocalTime(snapshot.LastPortBustClearAtUtc)
                .ToString("MM/dd/yy", CultureInfo.InvariantCulture);
        var gameAgeDays = game?.GameAgeDays ?? 0;

        return
            "Game Stats:\r\n" +
            "[Version]\r\n" +
            "Major Version=OpenTW\r\n" +
            $"Minor Version={OpenTwProduct.ReleaseName}\r\n" +
            "Revision=1\r\n" +
            RenderStatsAccessSchedule(gameplayRules) +
            "[Bigbang Settings]\r\n" +
            $"Gold Enabled={gameplayRules.Variant == OpenTwVariant.Gold}\r\n" +
            $"MBBS Compatibility={gameplayRules.Variant == OpenTwVariant.Mbbs}\r\n" +
            "Bubbles=True\r\n" +
            "[General Info]\r\n" +
            $"Start Day={startDay}\r\n" +
            $"Game Age={gameAgeDays} Days\r\n" +
            $"Last Extern Day={lastExternDay}\r\n" +
            $"Internal Aliens={gameplayRules.InternalAliensEnabled}\r\n" +
            $"Internal Ferrengi={game?.GameplayRules.InternalFerrengiEnabled == true}\r\n" +
            $"Closed Game={gameplayRules.ClosedGame}\r\n" +
            $"Show Stardock={!gameplayRules.HiddenStardock}\r\n" +
            "Turn Base=" +
            (gameplayRules.UnlimitedTurns
                ? "Unlimited"
                : gameplayRules.TurnsPerDay.ToString(CultureInfo.InvariantCulture)) +
            "\r\n" +
            "Time Online=" +
            (gameplayRules.TimeLimitMinutesPerDay == 0
                ? "Unlimited"
                : gameplayRules.TimeLimitMinutesPerDay.ToString(CultureInfo.InvariantCulture) + " Minutes") +
            "\r\n" +
            $"Inactive Time={gameplayRules.InactivityTimeoutSeconds} Sec\r\n" +
            $"Last Bust Clear Day={lastBustClearDay}\r\n" +
            "[Startup]\r\n" +
            $"Initial Fighters={gameplayRules.InitialFighters}\r\n" +
            $"Initial Credits={gameplayRules.InitialCredits}\r\n" +
            $"Initial Holds={gameplayRules.InitialHolds}\r\n" +
            $"New Player Planets={gameplayRules.NewPlayerPlanetsEnabled}\r\n" +
            "[Settings]\r\n" +
            $"Days Til Deletion={gameplayRules.InactiveTraderDeletionDays} Days\r\n" +
            "Max Commands=4000\r\n" +
            "Colonist Regen Rate=" +
            gameplayRules.TerraColonistRegenerationPerDay.ToString("N0", CultureInfo.InvariantCulture) +
            "\r\n" +
            $"Max Terra Colonists={gameplayRules.MaximumTerraColonists:N0}\r\n" +
            $"Max Planet Sector={gameplayRules.MaximumPlanetsPerSector}\r\n" +
            $"Max Corp Members={gameplayRules.MaximumCorporationMembers}\r\n" +
            $"FedSpace Ship Limit={gameplayRules.FedSpaceShipLimit}\r\n" +
            $"Photon Missile Duration={gameplayRules.PhotonWaveDurationSeconds} Sec\r\n" +
            $"FedSpace Photons={gameplayRules.FedSpacePhotonsEnabled}\r\n" +
            $"Photons Disable Players={gameplayRules.PhotonsDisablePlayers}\r\n" +
            $"Cloak Fail Percent={gameplayRules.CloakFailPercent}%\r\n" +
            $"Debris Loss Percent={gameplayRules.NavigationHazardDispersionPercent}%\r\n" +
            $"Trade Percent={gameplayRules.PlanetaryTradePercent}%\r\n" +
            $"Steal Buy={gameplayRules.StealFromBuyPorts}\r\n" +
            $"Production Rate={gameplayRules.PortRegenerationRatePercentPerDay}\r\n" +
            $"Max Production Regen={gameplayRules.MaximumPortRegenerationPercentPerVisit}\r\n" +
            $"Multiple Photons={gameplayRules.MultiplePhotonsEnabled}\r\n" +
            $"Clear Bust Days={gameplayRules.PortBustClearDays} Days\r\n" +
            $"Ferrengi Regeneration={gameplayRules.FerrengiRegenerationPercent}%\r\n" +
            $"Steal Factor={gameplayRules.StealFactorPercent}%\r\n" +
            $"Rob Factor={gameplayRules.RobFactorPercent}%\r\n" +
            $"Auto Flee Threshold={gameplayRules.TraderFleeThresholdPercent}%\r\n" +
            $"NavHaz Damage Per Percent={gameplayRules.NavigationHazardDamagePerPercent}\r\n" +
            $"Sector Q-Cannon Damage={gameplayRules.SectorQCannonDamageMultiplierPercent}%\r\n" +
            $"Atmospheric Q-Cannon Damage={gameplayRules.AtmosphericQCannonDamageMultiplierPercent}%\r\n" +
            string.Create(
                CultureInfo.InvariantCulture,
                $"Planet Shield Defensive Odds={gameplayRules.PlanetShieldDefensiveOdds:0.00}\r\n" +
                $"Planet Offensive Fighter Odds={gameplayRules.PlanetOffensiveFighterOdds:0.00}\r\n" +
                $"Planet Defensive Fighter Odds={gameplayRules.PlanetDefensiveFighterOdds:0.00}\r\n") +
            $"Port Production Max={gameplayRules.PortProductionMaximum}\r\n" +
            $"Radiation Lifetime={gameplayRules.RadiationLifetimeDays} Days\r\n" +
            "Fighter Lock Decay=" +
            (gameplayRules.FighterLockDecayMinutes < 0
                ? "Disabled"
                : gameplayRules.FighterLockDecayMinutes.ToString(CultureInfo.InvariantCulture) + " Min") +
            "\r\n" +
            $"Invincible Ferengal={gameplayRules.InvincibleFerrengal}\r\n" +
            $"High Scores Update Mode={FormatReportUpdateMode(gameplayRules.HighScoreUpdateMode)}\r\n" +
            $"Startup Log View Delay={FormatLogBlackout(gameplayRules.EntryLogBlackout)}\r\n" +
            $"MBBS Combat={gameplayRules.MbbsCombatPenaltiesEnabled}\r\n" +
            $"Death Delay={gameplayRules.DeathDelayEnabled}\r\n" +
            $"Deaths Per Day={gameplayRules.DeathsAllowedPerDay}\r\n" +
            $"Startup Asset Dropoff={gameplayRules.StartupAssetDropoffDeaths}\r\n" +
            $"Show Whos Online={gameplayRules.ShowWhosOnline}\r\n" +
            $"Alien Ship Depreciation={gameplayRules.AlienShipDepreciationPercent}%\r\n" +
            $"Filter Mature Content={gameplayRules.FilterMatureContent}\r\n" +
            $"Interactive Sub-prompts={gameplayRules.InteractiveSubPromptsEnabled}\r\n" +
            $"Allow Aliases={gameplayRules.AllowAliases}\r\n" +
            $"Alien Sleep Mode={(gameplayRules.AlienSleepWhenNoPlayers ? "Sleeping" : "Active")}\r\n" +
            $"Allow MBBS MegaRob Bug={gameplayRules.AllowMbbsMegaRobBug}\r\n" +
            "Minimum Login Time=" +
            (gameplayRules.MinimumLoginMinutes == 0
                ? "None"
                : gameplayRules.MinimumLoginMinutes.ToString(CultureInfo.InvariantCulture) + " Min") +
            "\r\n" +
            $"Turn Accumulation Days={gameplayRules.TurnAccumulationDays}\r\n" +
            $"Podless Captures={gameplayRules.PodlessCaptures}\r\n" +
            $"Capture Fail Percent={gameplayRules.CaptureFailPercent}%\r\n" +
            $"Max Bank Credits={gameplayRules.MaximumBankCredits:N0} cr\r\n" +
            "[Reports]\r\n" +
            $"High Score Mode={FormatReportUpdateMode(gameplayRules.HighScoreUpdateMode)}\r\n" +
            $"High Score Type={FormatHighScoreDisplayType(gameplayRules.HighScoreDisplayType)}\r\n" +
            $"Rankings Mode={FormatReportUpdateMode(gameplayRules.RankingsUpdateMode)}\r\n" +
            $"Rankings Type={FormatRankingsDisplayType(gameplayRules.RankingsDisplayType)}\r\n" +
            $"Entry Log Blackout={FormatLogBlackout(gameplayRules.EntryLogBlackout)}\r\n" +
            $"Game Log Blackout={FormatLogBlackout(gameplayRules.GameLogBlackout)}\r\n" +
            "Port Report Delay=" +
            (gameplayRules.PortReportDelayMinutes == 0
                ? "No Delay"
                : gameplayRules.PortReportDelayMinutes.ToString(CultureInfo.InvariantCulture) + " Min") +
            "\r\n" +
            "[Emulation]\r\n" +
            $"Input Bandwidth={FormatBandwidth(gameplayRules.InputBandwidthBitsPerSecond)}\r\n" +
            $"Output Bandwidth={FormatBandwidth(gameplayRules.OutputBandwidthBitsPerSecond)}\r\n" +
            $"Latency={gameplayRules.LatencyMilliseconds} ms\r\n" +
            "[Timing]\r\n" +
            $"Ship Delay={FormatActionDelay(actionDelays.ShipMovement)}\r\n" +
            $"Planet Delay={FormatActionDelay(actionDelays.PlanetMovement)}\r\n" +
            $"Other Attacks Delay={FormatActionDelay(actionDelays.OtherAttack)}\r\n" +
            $"EProbe Delay={FormatActionDelay(actionDelays.EtherProbe)}\r\n" +
            $"Crime Delay={FormatActionDelay(actionDelays.Crime)}\r\n" +
            $"Photon Launch Delay={FormatActionDelay(actionDelays.PhotonLaunch)}\r\n" +
            $"Photon Wave Delay={FormatActionDelay(actionDelays.PhotonWave)}\r\n" +
            $"Genesis Launch Delay={FormatActionDelay(actionDelays.GenesisTorpedo)}\r\n" +
            $"IC Powerup Delay={FormatActionDelay(actionDelays.ShipInterdictorPowerUp)}\r\n" +
            $"PIG Powerup Delay={FormatActionDelay(actionDelays.PlanetInterdictorPowerUp)}\r\n" +
            $"Planet Landing/Takeoff Delay={FormatActionDelay(actionDelays.PlanetLandTakeoff)}\r\n" +
            $"Port Dock/Depart Delay={FormatActionDelay(actionDelays.PortDockDepart)}\r\n" +
            $"Ship Transporter Delay={FormatActionDelay(actionDelays.ShipTransporter)}\r\n" +
            $"Planet Transporter Delay={FormatActionDelay(actionDelays.PlanetTransporter)}\r\n" +
            $"Take/Drop Fighters Delay={FormatActionDelay(actionDelays.FighterTransfer)}\r\n" +
            $"Drop/Take Mines Delay={FormatActionDelay(actionDelays.MineTransfer)}\r\n" +
            "[Costs]\r\n" +
            $"Tavern Announcement={refitPrices.TavernAnnouncementPrice:N0} cr\r\n" +
            $"Limpet Removal={refitPrices.LimpetRemovalPrice:N0} cr\r\n" +
            $"Reregister Ship={refitPrices.ShipReregistrationPrice:N0} cr\r\n" +
            $"Citadel Transport Unit={refitPrices.PlanetTransportUnitPrice:N0} cr\r\n" +
            $"Citadel Transport Upgrade={refitPrices.PlanetTransportUpgradePrice:N0} cr\r\n" +
            $"Genesis Torpedo={refitPrices.GenesisTorpedoUnitPrice:N0} cr\r\n" +
            $"Armid Mine={refitPrices.ArmidMineUnitPrice:N0} cr\r\n" +
            $"Limpet Mine={refitPrices.LimpetMineUnitPrice:N0} cr\r\n" +
            $"Beacon={refitPrices.BeaconUnitPrice:N0} cr\r\n" +
            $"Type I TWarp={refitPrices.Type1TransWarpDrivePrice:N0} cr\r\n" +
            $"Type II TWarp={refitPrices.Type2TransWarpDrivePrice:N0} cr\r\n" +
            $"TWarp Upgrade={refitPrices.TransWarpUpgradePrice:N0} cr\r\n" +
            $"Psychic Probe={refitPrices.PsychicProbePrice:N0} cr\r\n" +
            $"Planet Scanner={refitPrices.PlanetScannerPrice:N0} cr\r\n" +
            $"Atomic Detonator={refitPrices.AtomicDetonatorUnitPrice:N0} cr\r\n" +
            $"Corbomite={refitPrices.CorbomiteUnitPrice:N0} cr\r\n" +
            $"Ether Probe={refitPrices.EtherProbeUnitPrice:N0} cr\r\n" +
            $"Photon Missile={refitPrices.PhotonMissileUnitPrice:N0} cr\r\n" +
            $"Cloaking Device={refitPrices.CloakingDeviceUnitPrice:N0} cr\r\n" +
            $"Mine Disruptor={refitPrices.MineDisruptorUnitPrice:N0} cr\r\n" +
            $"Holographic Scanner={refitPrices.HolographicScannerPrice:N0} cr\r\n" +
            $"Density Scanner={refitPrices.DensityScannerPrice:N0} cr\r\n" +
            "[Universe]\r\n" +
            $"Sectors={sectorCount}\r\n" +
            $"Users={generationSettings?.MaximumUsers ?? 200}\r\n" +
            $"Aliens={maximumAlienPopulation}\r\n" +
            $"Ships={generationSettings?.MaximumShips ?? 800}\r\n" +
            $"Ports={game?.MaximumPortCount ?? 0}\r\n" +
            $"Planets={game?.MaximumPlanetCount ?? 0}\r\n" +
            (generationSettings is null
                ? string.Empty
                : $"Max Course Length={generationSettings.MaximumCourseLength}\r\n") +
            "[Tournament]\r\n" +
            $"Tournament Mode={(gameplayRules.TournamentMode ? 1 : 0)}\r\n" +
            $"Days To Enter={gameplayRules.TournamentDaysToEnter} Days\r\n" +
            $"Lockout Mode={FormatTournamentLockoutMode(gameplayRules.TournamentLockoutMode)}\r\n" +
            "Max Times Blown Up=" +
            (gameplayRules.TournamentMode &&
             gameplayRules.TournamentLockoutMode != TournamentLockoutMode.None
                ? gameplayRules.TournamentMaximumDestroyed.ToString(CultureInfo.InvariantCulture)
                : "N/A") +
            "\r\n" +
            "[Dynamic]\r\n" +
            $"Local Game Time={localNow:MM/dd/yy hh:mm:ss tt}\r\n" +
            $"Active Players={humans.Length}\r\n" +
            $"Percent Players Good={FormatStatsPopulationPercent(humans)}\r\n" +
            $"Active Aliens={aliens.Length}\r\n" +
            $"Percent Aliens Good={FormatStatsPopulationPercent(aliens)}\r\n" +
            $"Active Ports={ports.Length}\r\n" +
            $"Port Value={portValue}\r\n" +
            $"Active Planets={planets.Length}\r\n" +
            $"Percent Planet Citadels={citadelPercent}\r\n" +
            $"Active Ships={activeShipCount}\r\n" +
            $"Active Corps={activeCorporationCount}\r\n" +
            $"Active Figs={activeFighterCount}\r\n" +
            $"Active Mines={activeMineCount}\r\n" +
            "End Stats.\r\n";
    }

    private TerminalOutput RenderPreformattedGameSettings()
    {
        return new TerminalOutputBuilder()
            .AppendPreformattedText(RenderGameSettings())
            .ToOutput();
    }

    private TerminalOutput RenderSelectedGameStatsXml()
    {
        var output = new StringBuilder("<GameStats>\r\n");
        string? section = null;
        foreach (var line in RenderGameSettings().Split("\r\n", StringSplitOptions.None))
        {
            if (line is "Game Stats:" or "End Stats." || line.Length == 0)
            {
                continue;
            }

            if (line[0] == '[' && line[^1] == ']')
            {
                if (section is not null)
                {
                    output.Append("</").Append(section).Append(">\r\n");
                }

                section = SelectedStatsXmlName(line[1..^1]);
                if (section == "Version")
                {
                    section = null;
                    continue;
                }

                output.Append('<').Append(section).Append(">\r\n");
                continue;
            }

            if (section is null)
            {
                continue;
            }

            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var name = SelectedStatsXmlName(line[..separator]);
            var value = SecurityElement.Escape(line[(separator + 1)..]) ?? string.Empty;
            output.Append('<').Append(name).Append('>')
                .Append(value)
                .Append("</").Append(name).Append(">\r\n");
        }

        if (section is not null)
        {
            output.Append("</").Append(section).Append(">\r\n");
        }

        output.Append("</GameStats>\r\n");
        return new TerminalOutputBuilder().AppendPreformattedText(output.ToString()).ToOutput();
    }

    private static string SelectedStatsXmlName(string value) =>
        new(value.Where(character => char.IsLetterOrDigit(character) || character == '-').ToArray());

    private static string RenderStatsAccessSchedule(GameplayRuleSettings rules)
    {
        var schedule = rules.AccessSchedule ?? GameAccessSchedule.Default;
        var output = new StringBuilder("[Access Schedule]\r\n");
        for (var index = 0; index < schedule.Length; index++)
        {
            var entry = schedule[index];
            output
                .Append("Range ")
                .Append(index + 1)
                .Append('=');
            if (schedule.Length == 1)
            {
                output.Append("All day");
            }
            else
            {
                var next = schedule[(index + 1) % schedule.Length];
                output
                    .Append(entry.StartTime)
                    .Append(" to ")
                    .Append(next.StartTime);
            }

            output
                .Append(": ")
                .Append(GameAccessSchedule.GetModeName(entry.Mode))
                .Append("\r\n");
        }

        return output.ToString();
    }

    private static string FormatTournamentLockoutMode(TournamentLockoutMode mode) => mode switch
    {
        TournamentLockoutMode.PodsAndDeaths => "Pods and Deaths",
        TournamentLockoutMode.DeathsOnly => "Deaths Only",
        TournamentLockoutMode.None => "None",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static string FormatHumanTournamentLockoutMode(TournamentLockoutMode mode) => mode switch
    {
        TournamentLockoutMode.PodsAndDeaths => "Pods+Deaths",
        TournamentLockoutMode.DeathsOnly => "Deaths",
        TournamentLockoutMode.None => "None",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static string FormatStatsPopulationPercent(IReadOnlyCollection<PlayerState> players)
    {
        var humanValue = FormatPopulationPercent(players);
        return humanValue.EndsWith('%') ? humanValue[..^1] : humanValue;
    }

    private SessionResponse BeginHumanGameSettingsReport(OpenTwGame game, string returnMenu)
    {
        var (firstPage, secondPage) = RenderHumanGameSettings(game);
        _pendingDisplayPages.Enqueue(secondPage);
        _pendingDisplayPages.Enqueue(TerminalOutput.FromText(returnMenu));
        return new SessionResponse(firstPage);
    }

    private (TerminalOutput FirstPage, TerminalOutput SecondPage) RenderHumanGameSettings(OpenTwGame game)
    {
        var snapshot = game.CaptureSnapshot();
        var rules = game.GameplayRules;
        var generation = game.GenerationSettings;
        var humans = snapshot.Players.Where(player => !player.IsAlien).ToArray();
        var aliens = snapshot.Players.Where(player => player.IsAlien).ToArray();
        var ports = snapshot.Sectors
            .Where(sector => sector.Port is { ConstructionDaysRemaining: <= 0 })
            .Select(sector => sector.Port!)
            .ToArray();
        var planets = snapshot.Sectors.SelectMany(sector => sector.Planets).ToArray();
        var corporationCount = snapshot.Corporations.Count;
        var shipCount = snapshot.Players.Sum(player => player.Ships.Count);
        var fighterCount = snapshot.Sectors.Sum(sector => sector.Fighters) +
            planets.Sum(planet => planet.Inventory.Fighters) +
            snapshot.Players.Sum(player => player.Ships.Values.Sum(ship => ship.Fighters));
        var mineCount = snapshot.Sectors.Sum(sector => sector.ArmidMines + sector.LimpetMines);
        var portValue = ports.Sum(port => port.TreasuryCredits);
        var citadelPercent = planets.Length == 0
            ? 0
            : (int)Math.Round(
                planets.Count(planet => planet.Inventory.CitadelLevel > 0) * 100d / planets.Length,
                MidpointRounding.AwayFromZero);
        var alienMaximum = game.ActiveAlienRaces.Sum(race => race.Behavior.MaximumPopulation);
        var localNow = TimeZoneInfo.ConvertTime(_timeProvider.GetUtcNow(), _timeProvider.LocalTimeZone);
        var lastBustClearLocal = TimeZoneInfo.ConvertTime(
            snapshot.LastPortBustClearAtUtc,
            _timeProvider.LocalTimeZone);
        var lastBustClear = lastBustClearLocal.Date == localNow.Date
            ? "Today"
            : lastBustClearLocal.ToString("MM/dd/yy", CultureInfo.InvariantCulture);

        var firstPage = new TerminalOutputBuilder().AppendPreformattedText("\r\n");
        AppendHumanSettingsRow(firstPage, HumanField("Registered to    : ", "OpenTW"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Version          : ", OpenTwProduct.Identity),
            HumanField("Host type           : ", "OpenTW"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Age of game      : ", game.GameAgeDays, " days"),
            HumanField("Days since start    : ", game.GameAgeDays, " days"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Delete if idle   : ", rules.InactiveTraderDeletionDays, " days"),
            padLeftColumn: true);
        firstPage.AppendPreformattedText("\r\n");

        AppendHumanSettingsRow(firstPage,
            HumanMaximumField("Players in game  : ", humans.Length, generation?.MaximumUsers ?? 200, 4, "  of max "),
            HumanField("Percent good        : ", FormatPopulationPercent(humans)));
        AppendHumanSettingsRow(firstPage,
            HumanMaximumField("Aliens in game   : ", aliens.Length, alienMaximum, 4, "  of max "),
            HumanField("Percent good        : ", FormatPopulationPercent(aliens)));
        AppendHumanSettingsRow(firstPage,
            HumanMaximumField("Ports in game    : ", ports.Length, game.MaximumPortCount, 5, " of max "),
            HumanField("Value of ports      : ", portValue));
        AppendHumanSettingsRow(firstPage,
            HumanMaximumField("Planets in game  : ", planets.Length, game.MaximumPlanetCount, 4, "  of max "),
            HumanField("Percent w/ Citadels : ", citadelPercent, "%"));
        AppendHumanSettingsRow(firstPage,
            HumanMaximumField("Ships in game    : ", shipCount, generation?.MaximumShips ?? shipCount, 4, "  of max "),
            HumanField("Corps in game       : ", corporationCount));
        AppendHumanSettingsRow(firstPage,
            HumanField("Figs in game     : ", fighterCount),
            HumanField("Mines in game       : ", mineCount));
        firstPage.AppendPreformattedText("\r\n");

        AppendHumanSettingsRow(firstPage,
            HumanField("Game type        : ", rules.ClosedGame ? "Closed" : "Open"),
            HumanField("Game time           : ", localNow.ToString("hh:mm:ss tt", CultureInfo.InvariantCulture)));
        AppendHumanSettingsRow(firstPage,
            HumanField("Time per day     : ", rules.TimeLimitMinutesPerDay == 0 ? "Unlimited" : rules.TimeLimitMinutesPerDay + " minutes"),
            HumanField("Turns per day       : ", rules.UnlimitedTurns ? "Unlimited" : rules.TurnsPerDay));
        AppendHumanSettingsRow(firstPage,
            HumanField("Planetary Trade %: ", rules.PlanetaryTradePercent, "%"),
            HumanField("Steal from BUY port : ", rules.StealFromBuyPorts ? "Yes" : "No"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Initial fighters : ", rules.InitialFighters),
            HumanField("Clear Busts Every   : ", rules.PortBustClearDays, " Days"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Initial credits  : ", rules.InitialCredits.ToString("N0", CultureInfo.InvariantCulture)),
            HumanField("Last Bust Clear     : ", lastBustClear, lastBustClear == "Today" ? HumanBrightYellow : HumanBrightCyan));
        AppendHumanSettingsRow(firstPage,
            HumanField("Initial holds    : ", rules.InitialHolds),
            HumanField("Multiple Photon fire: ", rules.MultiplePhotonsEnabled ? "Yes" : "No"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Sectors in game  : ", game.SectorCount),
            HumanField("Display StarDock    : ", rules.HiddenStardock ? "No" : "Yes"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Start with planet: ", rules.NewPlayerPlanetsEnabled ? "Yes" : "No"),
            HumanField("Classic Ferrengi    : ", rules.InternalFerrengiEnabled ? "Yes" : "No"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Production Rate  : ", rules.PortRegenerationRatePercentPerDay, "% / Day"),
            HumanField("Max Regen per Visit : ", rules.MaximumPortRegenerationPercentPerVisit, "%"));
        AppendHumanSettingsRow(firstPage,
            HumanField("Tournament Mode  : ", rules.TournamentMode ? "On" : "Off"),
            HumanField("Invincible Ferrengal: ", rules.InvincibleFerrengal ? "Yes" : "No"));
        if (rules.TournamentMode)
        {
            var daysToEnter = rules.TournamentDaysToEnter == 0
                ? "Unlimited"
                : rules.TournamentDaysToEnter - game.GameAgeDays < 0
                    ? "Closed"
                    : (rules.TournamentDaysToEnter - game.GameAgeDays).ToString(CultureInfo.InvariantCulture);
            var lockout = rules.TournamentLockoutMode == TournamentLockoutMode.None
                ? "None"
                : $"{rules.TournamentMaximumDestroyed} {FormatHumanTournamentLockoutMode(rules.TournamentLockoutMode)}";
            AppendHumanSettingsRow(firstPage,
                HumanField("Days to enter    : ", daysToEnter),
                HumanField("Lockout Mode        : ", lockout));
        }
        AppendHumanSettingsHeading(firstPage, "[Pause]");

        var delays = rules.EffectiveActionDelays;
        var secondPage = new TerminalOutputBuilder().AppendPreformattedText("\r\n");
        AppendHumanSettingsHeading(secondPage, "Report Settings");
        secondPage.AppendPreformattedText("\r\n");
        AppendHumanSettingsRow(secondPage,
            HumanField("High Score Mode    : ", FormatReportUpdateMode(rules.HighScoreUpdateMode)),
            HumanField("High Score Type   : ", FormatHighScoreDisplayType(rules.HighScoreDisplayType)));
        AppendHumanSettingsRow(secondPage,
            HumanField("Rankings Mode      : ", FormatReportUpdateMode(rules.RankingsUpdateMode)),
            HumanField("Rankings Type     : ", FormatRankingsDisplayType(rules.RankingsDisplayType)));
        AppendHumanSettingsRow(secondPage,
            HumanField("Entry Log Blackout : ", FormatLogBlackout(rules.EntryLogBlackout)),
            HumanField("Game Log Blackout : ", FormatLogBlackout(rules.GameLogBlackout)));
        AppendHumanSettingsRow(secondPage,
            HumanField("Port Report Delay  : ", rules.PortReportDelayMinutes == 0 ? "No Delay" : rules.PortReportDelayMinutes + " minutes"),
            padLeftColumn: true);
        secondPage.AppendPreformattedText("\r\n");
        AppendHumanSettingsHeading(secondPage, "Delays");
        secondPage.AppendPreformattedText("\r\n");
        AppendHumanSettingsRow(secondPage, HumanDelayField("Ship Attack/Move : ", delays.ShipMovement), HumanDelayField("Planet Move    : ", delays.PlanetMovement));
        AppendHumanSettingsRow(secondPage, HumanDelayField("Other Attack     : ", delays.OtherAttack), HumanDelayField("Rob/Steal      : ", delays.Crime));
        AppendHumanSettingsRow(secondPage, HumanDelayField("Photon Launch    : ", delays.PhotonLaunch), HumanDelayField("Photon Blast   : ", delays.PhotonWave));
        AppendHumanSettingsRow(secondPage, HumanDelayField("Ship IG          : ", delays.ShipInterdictorPowerUp), HumanDelayField("Planetary IG   : ", delays.PlanetInterdictorPowerUp));
        AppendHumanSettingsRow(secondPage, HumanDelayField("Dock/Depart      : ", delays.PortDockDepart), HumanDelayField("Land/Takeoff   : ", delays.PlanetLandTakeoff));
        AppendHumanSettingsRow(secondPage, HumanDelayField("Drop/Take Mines  : ", delays.MineTransfer), HumanDelayField("Drop/Take Figs : ", delays.FighterTransfer));
        AppendHumanSettingsRow(secondPage, HumanDelayField("Planet Transport : ", delays.PlanetTransporter), HumanDelayField("Ship Transport : ", delays.ShipTransporter));
        AppendHumanSettingsRow(secondPage, HumanDelayField("EtherProbe Move  : ", delays.EtherProbe), HumanDelayField("GenTorp Launch : ", delays.GenesisTorpedo));
        secondPage.AppendPreformattedText("\r\n");
        AppendHumanSettingsHeading(secondPage, "IO Emulation");
        secondPage.AppendPreformattedText("\r\n");
        AppendHumanSettingsRow(secondPage, HumanField("Input Bandwidth  : ", FormatBandwidth(rules.InputBandwidthBitsPerSecond)));
        AppendHumanSettingsRow(secondPage, HumanField("Output Bandwidth : ", FormatBandwidth(rules.OutputBandwidthBitsPerSecond)));
        AppendHumanSettingsRow(secondPage, HumanField("Latency          : ", rules.LatencyMilliseconds, " ms"));
        secondPage.AppendPreformattedText("\r\n");
        AppendHumanSettingsHeading(secondPage, "[Pause]");

        return (firstPage.ToOutput(), secondPage.ToOutput());
    }

    private const string HumanGreen = "\u001b[0;32m";
    private const string HumanBrightCyan = "\u001b[0;1;36m";
    private const string HumanBrightYellow = "\u001b[0;1;33m";
    private const string HumanYellow = "\u001b[0;33m";
    private const string HumanMagenta = "\u001b[0;35m";
    private const string HumanReset = "\u001b[0m";

    private sealed record HumanSettingsSegment(string Text, string Ansi);

    private sealed record HumanSettingsField(string Label, IReadOnlyList<HumanSettingsSegment> Segments);

    private static HumanSettingsField HumanField(string label, object value, string suffix = "")
    {
        var valueSegment = new HumanSettingsSegment(
            Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
            HumanBrightCyan);
        return suffix.Length == 0
            ? new HumanSettingsField(label, [valueSegment])
            : new HumanSettingsField(label, [valueSegment, new(suffix, HumanGreen)]);
    }

    private static HumanSettingsField HumanField(string label, string value, string valueAnsi) =>
        new(label, [new(value, valueAnsi)]);

    private static HumanSettingsField HumanMaximumField(
        string label,
        long current,
        long maximum,
        int currentWidth,
        string separator) =>
        new(label,
        [
            new(current.ToString(CultureInfo.InvariantCulture).PadRight(currentWidth), HumanBrightCyan),
            new(separator, HumanGreen),
            new(maximum.ToString(CultureInfo.InvariantCulture), HumanBrightCyan)
        ]);

    private static HumanSettingsField HumanDelayField(string label, ActionDelayRule? rule)
    {
        var (name, detail) = FormatHumanActionDelay(rule);
        return new HumanSettingsField(label,
        [
            new(name, HumanBrightCyan),
            new(detail, HumanYellow)
        ]);
    }

    private static void AppendHumanSettingsHeading(TerminalOutputBuilder output, string text)
    {
        output
            .AppendAnsiSequence(HumanMagenta)
            .AppendPreformattedText(text + "\r")
            .AppendAnsiSequence(HumanReset)
            .AppendPreformattedText("\n");
    }

    private static void AppendHumanSettingsRow(
        TerminalOutputBuilder output,
        HumanSettingsField left,
        HumanSettingsField? right = null,
        bool padLeftColumn = false)
    {
        var leftLength = AppendHumanSettingsField(output, left);
        if (right is not null || padLeftColumn)
        {
            output.AppendPreformattedText(new string(' ', Math.Max(0, 40 - leftLength)));
        }

        if (right is not null)
        {
            AppendHumanSettingsField(output, right);
        }

        output
            .AppendPreformattedText("\r")
            .AppendAnsiSequence(HumanReset)
            .AppendPreformattedText("\n");
    }

    private static int AppendHumanSettingsField(TerminalOutputBuilder output, HumanSettingsField field)
    {
        output
            .AppendAnsiSequence(HumanGreen)
            .AppendPreformattedText(field.Label);
        var length = field.Label.Length;
        foreach (var segment in field.Segments)
        {
            output
                .AppendAnsiSequence(segment.Ansi)
                .AppendPreformattedText(segment.Text);
            length += segment.Text.Length;
        }

        return length;
    }

    private static string FormatPopulationPercent(IReadOnlyCollection<PlayerState> players)
    {
        if (players.Count == 0)
        {
            return "N/A";
        }

        var good = players.Count(player => player.Alignment >= 0);
        return (good * 100 / players.Count).ToString(CultureInfo.InvariantCulture) + "%";
    }

    private static (string Name, string Detail) FormatHumanActionDelay(ActionDelayRule? rule)
    {
        return rule?.Mode switch
        {
            null or ActionDelayMode.None => ("None", string.Empty),
            ActionDelayMode.Normal => ("Normal", " (1 s/t)"),
            ActionDelayMode.Quarter => ("Quarter", " (1/4 s/t)"),
            ActionDelayMode.Third => ("Third", " (1/3 s/t)"),
            ActionDelayMode.Half => ("Half", " (1/2 s/t)"),
            ActionDelayMode.Double => ("Double", " (2 s/t)"),
            ActionDelayMode.Constant => ("Constant", $" ({FormatHumanDelayDuration(rule.Milliseconds)})"),
            ActionDelayMode.Linear => ("Linear", $" ({FormatHumanDelayDuration(rule.Milliseconds)}/hop)"),
            _ => ("None", string.Empty)
        };
    }

    private static string FormatHumanDelayDuration(int milliseconds) => milliseconds switch
    {
        0 => "No Delay",
        < 1_000 => milliseconds.ToString(CultureInfo.InvariantCulture) + " ms",
        _ => (milliseconds / 1_000m)
            .ToString(milliseconds % 1_000 == 0 ? "0" : "0.00", CultureInfo.InvariantCulture) + " s"
    };

    private static string FormatBandwidth(int bitsPerSecond)
    {
        return bitsPerSecond switch
        {
            1_200 => "1200 modem",
            2_400 => "2400 modem",
            4_800 => "4800 modem",
            9_600 => "9600 modem",
            14_400 => "14.4 modem",
            28_800 => "28.8 modem",
            33_600 => "33.6 modem",
            57_344 => "56K modem",
            65_536 => "64 kbit ISDN",
            131_072 => "128 kbit ISDN",
            147_456 => "144 kbit IDSL",
            262_144 => "256 Kps Broadband",
            524_288 => "512 Kps Broadband",
            786_432 => "768 Kps Broadband",
            1_048_576 => "1 Mps Broadband",
            < 1_024 => bitsPerSecond.ToString(CultureInfo.InvariantCulture) + " bps",
            < 1_048_576 => (bitsPerSecond / 1_024m).ToString("0.00", CultureInfo.InvariantCulture) + " Kps",
            _ => (bitsPerSecond / 1_048_576m).ToString("0.00", CultureInfo.InvariantCulture) + " Mps"
        };
    }

    private static string FormatReportUpdateMode(ReportUpdateMode mode) => mode switch
    {
        ReportUpdateMode.OnDemand => "On demand",
        ReportUpdateMode.AtExtern => "At EXTERN",
        ReportUpdateMode.Hourly => "Hourly",
        ReportUpdateMode.HalfDaily => "Half-daily",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static string FormatHighScoreDisplayType(HighScoreDisplayType type) => type switch
    {
        HighScoreDisplayType.Values => "Values",
        HighScoreDisplayType.Titles => "Titles",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static string FormatRankingsDisplayType(RankingsDisplayType type) => type switch
    {
        RankingsDisplayType.ValuesAndTitles => "Values + Titles",
        RankingsDisplayType.Titles => "Titles",
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    private static string FormatLogBlackout(LogBlackoutMode mode) => mode switch
    {
        LogBlackoutMode.None => "None",
        LogBlackoutMode.OneMinute => "1 minute",
        LogBlackoutMode.OneHour => "1 hour",
        LogBlackoutMode.NoLog => "No Log",
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    private static string FormatActionDelay(ActionDelayRule? rule)
    {
        return rule?.Mode switch
        {
            null or ActionDelayMode.None => "None",
            ActionDelayMode.Normal => "Normal",
            ActionDelayMode.Quarter => "Quarter",
            ActionDelayMode.Third => "Third",
            ActionDelayMode.Half => "Half",
            ActionDelayMode.Double => "Double",
            ActionDelayMode.Constant => rule.Milliseconds.ToString(
                CultureInfo.InvariantCulture) + " ms",
            ActionDelayMode.Linear => rule.Milliseconds.ToString(
                CultureInfo.InvariantCulture) + " ms/Hop",
            _ => "None"
        };
    }

    private static string RenderIntroductionAndHelp()
    {
        return
            "OpenTW Introduction & Help\r\n" +
            "==========================\r\n\r\n" +
            "OpenTW is a multiplayer terminal game of exploration, commerce, cooperation,\r\n" +
            "and conflict in a persistent universe. Build your fleet by trading between\r\n" +
            "ports, establish planets and defenses, join a corporation, and explore the\r\n" +
            "warp network one sector at a time.\r\n\r\n" +
            "Choose T from the game menu to enter the active universe. Once in game, use\r\n" +
            "? for command help, / for quick statistics, C for the ship computer, and Q\r\n" +
            "to return to this menu.\r\n";
    }

    private static string RenderAccessModes(OpenTwGame game)
    {
        var schedule = game.GameplayRules.AccessSchedule ?? GameAccessSchedule.Default;
        if (schedule.Length == 1)
        {
            return schedule[0].Mode switch
            {
                GameAccessMode.Multiplayer =>
                    "This game allows unlimited multiplayer access.\r\n",
                GameAccessMode.Closed => "This game is currently closed.\r\n",
                _ => "This game allows " +
                    GameAccessSchedule.GetModeName(schedule[0].Mode) + ".\r\n"
            };
        }

        return "Access to this game is limited.  Access modes are as follows:\r\n\r\n" +
            game.RenderAccessSchedule();
    }

    private enum SessionMode
    {
        AwaitingName,
        GameMenu,
        GameDescriptions,
        GameStats,
        GameEntryMenu,
        GameLogConfirmation,
        NewCharacterConfirmation,
        SingleCorporationJoinConfirmation,
        AccountPassword,
        NewAccountPassword,
        NewAccountPasswordConfirmation,
        NewAccountObserverConfirmation,
        NewAccountAliasChoice,
        NewAccountAliasName,
        NewAccountAliasConfirmation,
        NewAccountShipName,
        NewAccountShipNameConfirmation,
        NewAccountHomePlanetName,
        ReplacementShipName,
        ReplacementShipNameConfirmation,
        GameEntryMailboxPause,
        FutureDatedGameEntryPause,
        GameEntryMailboxDeleteConfirmation,
        GameEntryAvoidClearSomeConfirmation,
        GameEntryAvoidClearAllConfirmation,
        GameEntryAvoidClearSector,
        InGame
    }
}

public sealed record SessionResponse(
    TerminalOutput Output,
    bool Disconnect = false,
    bool PreserveNextTerminator = false,
    bool SuppressInputEcho = false,
    int LatencyMilliseconds = 0,
    int ActionDelayMilliseconds = 0,
    bool DiscardPendingInput = false,
    GameActionDelayKind ActionDelayKind = GameActionDelayKind.None,
    bool InterruptActionDelayOnInput = false)
{
    public SessionResponse(
        string text,
        bool Disconnect = false,
        bool PreserveNextTerminator = false,
        bool SuppressInputEcho = false,
        int LatencyMilliseconds = 0,
        int ActionDelayMilliseconds = 0,
        bool DiscardPendingInput = false,
        GameActionDelayKind ActionDelayKind = GameActionDelayKind.None,
        bool InterruptActionDelayOnInput = false)
        : this(
            TerminalOutput.FromText(text),
            Disconnect,
            PreserveNextTerminator,
            SuppressInputEcho,
            LatencyMilliseconds,
            ActionDelayMilliseconds,
            DiscardPendingInput,
            ActionDelayKind,
            InterruptActionDelayOnInput)
    {
    }

    public string Text => Output.ToPlainText();
}
