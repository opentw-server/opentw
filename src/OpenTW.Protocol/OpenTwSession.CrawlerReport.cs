using System.Globalization;
using System.Security;
using System.Text;
using System.Xml;
using OpenTW.Core;
using OpenTW.Core.Output;

namespace OpenTW.Protocol;

public sealed partial class OpenTwSession
{
    private readonly Func<string> _serverNameProvider;
    private readonly int _maximumSessions;

    // Keep the crawler wire schema separate from the human S and extended OpenTW * reports.
    private TerminalOutput RenderCrawlerReport()
    {
        var output = new TerminalOutputBuilder();
        var text = new StringBuilder();
        using var xml = XmlWriter.Create(text, new XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            ConformanceLevel = ConformanceLevel.Fragment,
            NewLineChars = "\r\n",
            NewLineHandling = NewLineHandling.None,
            Indent = false
        });
        void Start(string name) { xml.WriteStartElement(name); xml.WriteWhitespace("\r\n"); }
        void End() { xml.WriteFullEndElement(); xml.WriteWhitespace("\r\n"); }
        void Field(string name, object value)
        {
            xml.WriteStartElement(name);
            // Compatibility framing escapes quotes and apostrophes in element text.
            var content = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            content = new string(content.Where(XmlConvert.IsXmlChar).ToArray());
            xml.WriteRaw(SecurityElement.Escape(content)!);
            xml.WriteFullEndElement();
            xml.WriteWhitespace("\r\n");
        }
        void Flush()
        {
            xml.Flush();
            output.AppendPreformattedText(text.ToString());
            text.Clear();
        }
        string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
        string Percent(long part, long total) => total == 0 ? "N/A" : Number(part * 100 / total);
        string Date(DateTimeOffset date) => date.ToString("MM/dd/yy", CultureInfo.InvariantCulture);
        string Credits(long value) => value.ToString("N0", CultureInfo.InvariantCulture) + " cr";

        xml.WriteWhitespace("\r\n\r\n");
        Start(CrawlerReportRootElement);
        Start("Server");
        Field("Host", _serverNameProvider());
        Field("Slots", 25);
        Field("Nodes", _maximumSessions);
        Field("ServerMajorVersion", OpenTwProduct.MajorVersion);
        Field("ServerMinorVersion", OpenTwProduct.MinorVersion);
        Field("GameMajorVersion", OpenTwProduct.MajorVersion);
        Field("GameMinorVersion", OpenTwProduct.MinorVersion);
        var now = _timeProvider.GetLocalNow();
        Field("ServerLocalTime", now.ToString("MM/dd/yyyy hh:mm tt", CultureInfo.InvariantCulture).ToLowerInvariant());
        var zone = _timeProvider.LocalTimeZone;
        Field("ServerLocalTimeZone", zone.IsDaylightSavingTime(now) ? zone.DaylightName : zone.StandardName);
        End();
        Start("Games");

        var first = true;
        foreach (var game in _games.Values.OrderBy(game => game.Key, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            if (!first)
            {
                Flush();
                // Preserve the required one-second gap between game records.
                output.AppendPause(TimeSpan.FromSeconds(1));
            }
            first = false;
            var data = game.CaptureDiscoverySnapshot();
            var rules = data.Rules;
            var prices = data.Prices;
            var generation = data.Generation;
            var delays = rules.EffectiveActionDelays;
            Start("Game");
            Start("ID");
            Field("GameSlot", data.Key);
            Field("GameName", data.Name);
            Field("StartDate", "N/A");
            Field("StartTime", "N/A");
            End();
            Start("AccessSchedule");
            var schedule = rules.AccessSchedule ?? GameAccessSchedule.Default;
            for (var i = 0; i < schedule.Length; i++)
            {
                var range = schedule.Length == 1 ? "All day" :
                    schedule[i].StartTime + " to " + schedule[(i + 1) % schedule.Length].StartTime;
                Field("Range" + Number(i + 1), range + ": " + GameAccessSchedule.GetModeName(schedule[i].Mode));
            }
            End();
            Start("BigbangSettings");
            Field("GoldEnabled", rules.Variant == OpenTwVariant.Gold);
            Field("MBBSCompatibility", rules.MbbsCompatibilityEnabled ?? rules.Variant == OpenTwVariant.Mbbs);
            Field("Bubbles", generation?.BubbleCount > 0);
            End();
            Start("GeneralInfo");
            Field("StartDay", Date(data.StartTime));
            Field("GameAge", Number(data.AgeDays) + " Days");
            Field("LastExternDay", Date(data.LastExternTime));
            Field("InternalAliens", rules.InternalAliensEnabled);
            Field("InternalFerrengi", rules.InternalFerrengiEnabled);
            Field("ClosedGame", rules.ClosedGame);
            Field("ShowStardock", !rules.HiddenStardock);
            Field("TurnBase", rules.UnlimitedTurns ? "Unlimited" : Number(rules.TurnsPerDay) + " Turns");
            Field("TimeOnline", rules.TimeLimitMinutesPerDay == 0 ? "Unlimited" : Number(rules.TimeLimitMinutesPerDay) + " Min");
            Field("InactiveTime", Number(rules.InactivityTimeoutSeconds) + " Sec");
            Field("LastBustClearDay", Date(data.LastBustClearTime));
            End();
            Start("Startup");
            Field("InitialFighters", rules.InitialFighters);
            Field("InitialCredits", rules.InitialCredits);
            Field("InitialHolds", rules.InitialHolds);
            Field("NewPlayerPlanets", rules.NewPlayerPlanetsEnabled);
            End();
            Start("Settings");
            Field("DaysTilDeletion", Number(rules.InactiveTraderDeletionDays) + " Days");
            Field("ColonistRegenRate", rules.TerraColonistRegenerationPerDay);
            Field("MaxPlanetSector", rules.MaximumPlanetsPerSector);
            Field("MaxCorpMembers", rules.MaximumCorporationMembers);
            Field("FedSpaceShipLimit", rules.FedSpaceShipLimit);
            Field("PhotonMissileDuration", Number(rules.PhotonWaveDurationSeconds) + " Sec");
            Field("FedSpacePhotons", rules.FedSpacePhotonsEnabled);
            Field("PhotonsDisablePlayers", rules.PhotonsDisablePlayers);
            Field("CloakFailPercent", Number(rules.CloakFailPercent) + "%");
            Field("DebrisLossPercent", Number(rules.NavigationHazardDispersionPercent) + "%");
            Field("TradePercent", Number(rules.PlanetaryTradePercent) + "%");
            Field("StealBuy", rules.StealFromBuyPorts);
            Field("ProductionRate", rules.PortRegenerationRatePercentPerDay);
            Field("MaxProductionRegen", rules.MaximumPortRegenerationPercentPerVisit);
            Field("MultiplePhotons", rules.MultiplePhotonsEnabled);
            Field("ClearBustDays", Number(rules.PortBustClearDays) + " Days");
            Field("StealFactor", Number(rules.StealFactorPercent) + "%");
            Field("RobFactor", Number(rules.RobFactorPercent) + "%");
            Field("PortProductionMax", rules.PortProductionMaximum);
            Field("RadiationLifetime", Number(rules.RadiationLifetimeDays) + " Days");
            Field("FighterLockDecay", rules.FighterLockDecayMinutes switch
            {
                < 0 => "N/A",
                0 => "1 Min Exact",
                _ => Number(rules.FighterLockDecayMinutes) + " Min"
            });
            Field("InvincibleFerengal", rules.InvincibleFerrengal);
            Field("MBBSCombat", rules.MbbsCombatPenaltiesEnabled);
            Field("DeathDelay", rules.DeathDelayEnabled);
            if (rules.DeathDelayEnabled) Field("DeathsPerDay", rules.DeathsAllowedPerDay);
            Field("StartupAssetDropoff", rules.StartupAssetDropoffDeaths == 0 ? "No dropoff" : Number(rules.StartupAssetDropoffDeaths) + " deaths");
            Field("ShowWhosOnline", rules.ShowWhosOnline);
            Field("InteractiveSub-prompts", rules.InteractiveSubPromptsEnabled);
            Field("AllowAliases", rules.AllowAliases);
            Field("AlienSleepMode", rules.Variant != OpenTwVariant.Gold ? "N/A" : rules.AlienSleepWhenNoPlayers ? "Sleeping" : "Active");
            Field("AllowMBBSMegaRobBug", (rules.MbbsCompatibilityEnabled ?? rules.Variant == OpenTwVariant.Mbbs)
                ? rules.AllowMbbsMegaRobBug.ToString() : "N/A");
            Field("MaxTerraColonists", rules.MaximumTerraColonists);
            Field("MinimumLoginTime", rules.MinimumLoginMinutes == 0 ? "None" : Number(rules.MinimumLoginMinutes) + " Min");
            Field("TurnAccumulationDays", rules.TurnAccumulationDays + 1L);
            Field("PodlessCaptures", rules.PodlessCaptures);
            Field("CaptureFailPercent", Number(rules.CaptureFailPercent) + "%");
            Field("MaxBankCredits", Credits(rules.MaximumBankCredits));
            End();
            Start("Reports");
            Field("HighScoreMode", FormatReportUpdateMode(rules.HighScoreUpdateMode));
            Field("HighScoreType", FormatHighScoreDisplayType(rules.HighScoreDisplayType));
            Field("RankingsMode", FormatReportUpdateMode(rules.RankingsUpdateMode));
            Field("RankingsType", FormatRankingsDisplayType(rules.RankingsDisplayType));
            Field("EntryLogBlackout", FormatLogBlackout(rules.EntryLogBlackout));
            Field("GameLogBlackout", FormatLogBlackout(rules.GameLogBlackout));
            Field("PortReportDelay", rules.PortReportDelayMinutes == 0 ? "No Delay" : Number(rules.PortReportDelayMinutes) + " Min");
            End();
            Start("Emulation");
            Field("InputBandwidth", FormatCrawlerBandwidth(rules.InputBandwidthBitsPerSecond));
            Field("OutputBandwidth", FormatCrawlerBandwidth(rules.OutputBandwidthBitsPerSecond));
            Field("Latency", Number(rules.LatencyMilliseconds) + " ms");
            End();
            Start("Timing");
            Field("ShipDelay", FormatCrawlerDelay(delays.ShipMovement));
            Field("PlanetDelay", FormatCrawlerDelay(delays.PlanetMovement));
            Field("OtherAttacksDelay", FormatCrawlerDelay(delays.OtherAttack));
            Field("EProbeDelay", FormatCrawlerDelay(delays.EtherProbe));
            Field("CrimeDelay", FormatCrawlerDelay(delays.Crime));
            Field("PhotonLaunchDelay", FormatCrawlerDelay(delays.PhotonLaunch));
            Field("PhotonWaveDelay", FormatCrawlerDelay(delays.PhotonWave));
            Field("GenesisLaunchDelay", FormatCrawlerDelay(delays.GenesisTorpedo));
            Field("ICPowerupDelay", FormatCrawlerDelay(delays.ShipInterdictorPowerUp));
            Field("PIGPowerupDelay", FormatCrawlerDelay(delays.PlanetInterdictorPowerUp));
            Field("PlanetLandingTakeoffDelay", FormatCrawlerDelay(delays.PlanetLandTakeoff));
            Field("PortDockDepartDelay", FormatCrawlerDelay(delays.PortDockDepart));
            Field("ShipTransporterDelay", FormatCrawlerDelay(delays.ShipTransporter));
            Field("PlanetTransporterDelay", FormatCrawlerDelay(delays.PlanetTransporter));
            Field("TakeDropFightersDelay", FormatCrawlerDelay(delays.FighterTransfer));
            Field("DropTakeMinesDelay", FormatCrawlerDelay(delays.MineTransfer));
            End();
            Start("Costs");
            Field("TavernAnnouncement", Credits(prices.TavernAnnouncementPrice));
            Field("LimpetRemoval", Credits(prices.LimpetRemovalPrice));
            Field("ReregisterShip", Credits(prices.ShipReregistrationPrice));
            Field("CitadelTransportUnit", Credits(prices.PlanetTransportUnitPrice));
            Field("CitadelTransportUpgrade", Credits(prices.PlanetTransportUpgradePrice));
            Field("GenesisTorpedo", Credits(prices.GenesisTorpedoUnitPrice));
            Field("ArmidMine", Credits(prices.ArmidMineUnitPrice));
            Field("LimpetMine", Credits(prices.LimpetMineUnitPrice));
            Field("Beacon", Credits(prices.BeaconUnitPrice));
            Field("TypeITWarp", Credits(prices.Type1TransWarpDrivePrice));
            Field("TypeIITWarp", Credits(prices.Type2TransWarpDrivePrice));
            Field("TWarpUpgrade", Credits(prices.TransWarpUpgradePrice));
            Field("PsychicProbe", Credits(prices.PsychicProbePrice));
            Field("PlanetScanner", Credits(prices.PlanetScannerPrice));
            Field("AtomicDetonator", Credits(prices.AtomicDetonatorUnitPrice));
            Field("Corbomite", Credits(prices.CorbomiteUnitPrice));
            Field("EtherProbe", Credits(prices.EtherProbeUnitPrice));
            Field("PhotonMissile", Credits(prices.PhotonMissileUnitPrice));
            Field("CloakingDevice", Credits(prices.CloakingDeviceUnitPrice));
            Field("MineDisruptor", Credits(prices.MineDisruptorUnitPrice));
            Field("HolographicScanner", Credits(prices.HolographicScannerPrice));
            Field("DensityScanner", Credits(prices.DensityScannerPrice));
            End();
            Start("Universe");
            Field("Sectors", data.Sectors);
            Field("Users", generation?.MaximumUsers ?? 200);
            Field("Aliens", data.MaximumAliens);
            Field("Ships", generation?.MaximumShips ?? 800);
            Field("Ports", data.MaximumPorts);
            Field("Planets", data.MaximumPlanets);
            Field("MaxCourseLength", generation?.MaximumCourseLength ?? new UniverseGenerationSettings().MaximumCourseLength);
            End();
            Start("Tournament");
            Field("TournamentMode", rules.TournamentMode ? 1 : 0);
            Field("DaysToEnter", Number(rules.TournamentDaysToEnter) + " Days");
            Field("LockoutMode", rules.TournamentLockoutMode == TournamentLockoutMode.PodsAndDeaths
                ? "Pods + Deaths" : FormatTournamentLockoutMode(rules.TournamentLockoutMode));
            Field("MaxTimesBlownUp", rules.TournamentMode && rules.TournamentLockoutMode != TournamentLockoutMode.None
                ? Number(rules.TournamentMaximumDestroyed) : "N/A");
            End();
            Start("Dynamic");
            Field("LocalGameTime", data.LocalTime.ToString("MM/dd/yy hh:mm:ss tt", CultureInfo.InvariantCulture));
            Field("ActivePlayers", data.Players);
            Field("PercentPlayersGood", Percent(data.GoodPlayers, data.Players));
            Field("ActiveAliens", data.Aliens);
            Field("PercentAliensGood", Percent(data.GoodAliens, data.Aliens));
            Field("ActivePorts", data.Ports);
            Field("PortValue", data.PortValue);
            Field("ActivePlanets", data.Planets);
            Field("PercentPlanetCitadels", Percent(data.Citadels, data.Planets));
            Field("ActiveShips", data.Ships);
            Field("ActiveCorps", data.Corporations);
            Field("ActiveFigs", data.Fighters);
            Field("ActiveMines", data.Mines);
            End();
            End();
        }
        End();
        End();
        Flush();
        output.AppendPreformattedText("\r\n" + RenderGameMenuPrompt());
        return output.ToOutput();
    }

    private static string FormatCrawlerDelay(ActionDelayRule? rule)
    {
        string Duration(int milliseconds) => milliseconds switch
        {
            0 => "No Delay",
            < 1000 => milliseconds.ToString(CultureInfo.InvariantCulture) + " ms",
            _ => (milliseconds / 1000m).ToString(milliseconds % 1000 == 0 ? "0" : "0.00", CultureInfo.InvariantCulture) + " s"
        };
        return rule?.Mode switch
        {
            null or ActionDelayMode.None => "None",
            ActionDelayMode.Normal => "Normal (1 s/t)",
            ActionDelayMode.Quarter => "Quarter (1/4 s/t)",
            ActionDelayMode.Third => "Third (1/3 s/t)",
            ActionDelayMode.Half => "Half (1/2 s/t)",
            ActionDelayMode.Double => "Double (2 s/t)",
            ActionDelayMode.Constant => "Constant (" + Duration(rule.Milliseconds) + ")",
            ActionDelayMode.Linear => "Linear (" + Duration(rule.Milliseconds) + "/hop)",
            _ => throw new ArgumentOutOfRangeException(nameof(rule))
        };
    }

    private static string FormatCrawlerBandwidth(int bitsPerSecond) => bitsPerSecond switch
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
        < 1024 => bitsPerSecond.ToString(CultureInfo.InvariantCulture) + " bps",
        < 1_048_576 => (bitsPerSecond / 1024m).ToString("0.00", CultureInfo.InvariantCulture) + " Kps",
        _ => (bitsPerSecond / 1048576m).ToString("0.00", CultureInfo.InvariantCulture) + " Mps"
    };
}
