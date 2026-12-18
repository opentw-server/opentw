using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTW.Core;
using OpenTW.Data;

try
{
    var commandLine = CommandLine.Parse(args);
    var store = new JsonGameStateStore(commandLine.StatePath);
    var lifecycle = new GameStateLifecycleManager(store);

    switch (commandLine.Command)
    {
        case "list":
            foreach (var game in await lifecycle.ListAsync())
            {
                Console.WriteLine(FormatSummary(game));
            }

            break;

        case "create":
            {
                var game = await lifecycle.CreateAsync(
                    commandLine.GameKey,
                    commandLine.GameName ?? $"OpenTW {commandLine.GameKey}",
                    commandLine.GenerationSettings,
                    commandLine.GameplayRules);
                Console.WriteLine("Created " + FormatSummary(game));
                break;
            }

        case "rebang":
            {
                var game = await lifecycle.RebangAsync(
                    commandLine.GameKey,
                    commandLine.GameName,
                    commandLine.GenerationSettings,
                    commandLine.GameplayRules);
                Console.WriteLine("Rebanged " + FormatSummary(game));
                break;
            }

        case "reset":
            {
                var game = await lifecycle.ResetAsync(commandLine.GameKey);
                Console.WriteLine("Reset " + FormatSummary(game));
                break;
            }

        case "configure-rules":
            {
                var game = await lifecycle.ConfigureRulesAsync(
                    commandLine.GameKey,
                    commandLine.GameplayRuleOverrides ??
                    throw new InvalidOperationException(
                        "The configure-rules command requires at least one rule option."));
                Console.WriteLine("Configured rules for " + FormatSummary(game));
                break;
            }

        case "configure-prices":
            {
                var game = await lifecycle.ConfigureRefitPricesAsync(
                    commandLine.GameKey,
                    commandLine.RefitPriceOverrides ??
                    throw new InvalidOperationException(
                        "The configure-prices command requires --twa-settings PATH."));
                Console.WriteLine("Configured prices for " + FormatSummary(game));
                break;
            }

        case "validate":
            {
                var inspection = await lifecycle.ValidateAsync();
                PrintValidation("primary", inspection.Primary);
                PrintValidation("backup", inspection.Backup);
                if (!inspection.IsValid)
                {
                    Environment.ExitCode = 1;
                }

                break;
            }

        case "backup":
            {
                var result = await lifecycle.BackupAsync(
                    commandLine.OutputPath ??
                    throw new InvalidOperationException("The backup command requires --output PATH."));
                Console.WriteLine(
                    $"Backed up primary '{result.SourcePath}' to '{result.BackupPath}'.");
                PrintValidation("backup", result.Validation);
                break;
            }

        case "restore-backup":
            {
                var result = await lifecycle.RestoreBackupAsync();
                Console.WriteLine(
                    $"Restored automatic backup '{result.BackupPath}' to '{result.StatePath}'.");
                Console.WriteLine(
                    result.PreRestoreArchivePath is null
                        ? "No primary state existed to archive."
                        : $"Archived previous primary to '{result.PreRestoreArchivePath}'.");
                PrintValidation("primary", result.Validation);
                break;
            }

        case "export-game":
            {
                var result = await lifecycle.ExportGameAsync(
                    commandLine.GameKey,
                    commandLine.OutputPath ??
                    throw new InvalidOperationException(
                        "The export-game command requires --output PATH."));
                Console.WriteLine(
                    $"Exported configuration for {FormatSummary(result.Game)} to '{result.Path}'.");
                break;
            }

        case "import-game":
            {
                var result = await lifecycle.ImportGameAsync(
                    commandLine.InputPath ??
                    throw new InvalidOperationException(
                        "The import-game command requires --input PATH."),
                    commandLine.ImportKey,
                    commandLine.GameName,
                    commandLine.Replace);
                Console.WriteLine(
                    $"Imported {FormatSummary(result.Game)} from '{result.Path}'.");
                break;
            }

        default:
            throw new InvalidOperationException($"Unsupported command '{commandLine.Command}'.");
    }
}
catch (Exception exception) when (exception is not OperationCanceledException)
{
    Console.Error.WriteLine("OpenTW admin failed: " + exception.Message);
    Console.Error.WriteLine(CommandLine.Usage);
    Environment.ExitCode = 1;
}

static void PrintValidation(string label, OpenTwStateFileValidation validation)
{
    var status = validation.IsValid
        ? "valid"
        : validation.Exists
            ? "invalid"
            : "missing";
    Console.WriteLine($"{label} {status}: {validation.Path}");
    if (validation.Error is not null)
    {
        Console.WriteLine($"  error: {validation.Error}");
    }

    foreach (var game in validation.Games)
    {
        Console.WriteLine(
            $"  game {game.Key}: \"{game.Name}\", sectors={game.SectorCount:N0}, " +
            (game.IsValid ? "valid" : "invalid"));
        foreach (var issue in game.Issues)
        {
            Console.WriteLine($"    {issue.Code}: {issue.Message}");
        }
    }
}

static string FormatSummary(OpenTwGameSummary game)
{
    var generation = game.GenerationSettings is null
        ? "legacy/demo"
        : string.Create(
            CultureInfo.InvariantCulture,
            $"seed={game.GenerationSettings.Seed} lanes={game.GenerationSettings.TwoWayWarpDensityPercent}%/" +
            $"{game.GenerationSettings.OneWayWarpDensityPercent}% ports={game.GenerationSettings.PortPercent}% " +
            $"planets={game.GenerationSettings.ResolveMaximumPlanetCount():N0} bubbles={game.GenerationSettings.BubbleCount} " +
            $"max-users={game.GenerationSettings.MaximumUsers} " +
            $"max-ships={game.GenerationSettings.MaximumShips}");
    return
        $"game {game.Key}: \"{game.Name}\", sectors={game.SectorCount:N0}, {generation}, " +
        $"variant={game.GameplayRules.Variant} rob={game.GameplayRules.RobFactorPercent}% " +
        $"steal={game.GameplayRules.StealFactorPercent}% " +
        (game.GameplayRules.UnlimitedTurns
            ? "turns=unlimited"
            : $"turns={game.GameplayRules.TurnsPerDay}/day " +
                $"accumulate={game.GameplayRules.TurnAccumulationDays}d") +
        string.Create(
            CultureInfo.InvariantCulture,
            $" flee={game.GameplayRules.TraderFleeThresholdPercent}% " +
            $"navhaz={game.GameplayRules.NavigationHazardDamagePerPercent} " +
            $"fighter-lock={game.GameplayRules.FighterLockDecayMinutes}m " +
            $"fedspace-ships={game.GameplayRules.FedSpaceShipLimit} " +
            $"latency={game.GameplayRules.LatencyMilliseconds}ms " +
            $"move-delay={game.GameplayRules.MoveDelayMilliseconds}ms " +
            $"cloak-fail={game.GameplayRules.CloakFailPercent}% " +
            $"planetary-trade={game.GameplayRules.PlanetaryTradePercent}% " +
            $"bust-clear={game.GameplayRules.PortBustClearDays}d " +
            $"ferrengi-regen={game.GameplayRules.FerrengiRegenerationPercent}% " +
            $"inactive-delete={game.GameplayRules.InactiveTraderDeletionDays}d " +
            $"navhaz-dispersion={game.GameplayRules.NavigationHazardDispersionPercent}% " +
            $"radiation={game.GameplayRules.RadiationLifetimeDays}d " +
            $"planet-odds={game.GameplayRules.PlanetShieldDefensiveOdds:0.00}/" +
            $"{game.GameplayRules.PlanetOffensiveFighterOdds:0.00}/" +
            $"{game.GameplayRules.PlanetDefensiveFighterOdds:0.00} " +
            $"max-planets={game.GameplayRules.MaximumPlanetsPerSector} " +
            $"max-corp={game.GameplayRules.MaximumCorporationMembers} " +
            $"npc-move=1/{game.GameplayRules.FerrengiMovementChanceDenominator}:ferrengi," +
            $"1/{game.GameplayRules.AlienMovementChanceDenominator}:alien " +
            $"start={game.GameplayRules.InitialCredits:N0}cr/" +
            $"{game.GameplayRules.InitialHolds}h/" +
            $"{game.GameplayRules.InitialFighters:N0}f " +
            $"access={(game.GameplayRules.ClosedGame ? "closed" : "open")}/" +
            $"tournament={(game.GameplayRules.TournamentMode ? "on" : "off")}/" +
            $"entry={game.GameplayRules.TournamentDaysToEnter}d/" +
            $"lockout={game.GameplayRules.TournamentLockoutMode}/" +
            $"max={game.GameplayRules.TournamentMaximumDestroyed} " +
            $"capture={game.GameplayRules.PodlessCaptures}/" +
            $"fail={game.GameplayRules.CaptureFailPercent}% " +
            $"max-bank={game.GameplayRules.MaximumBankCredits:N0}cr");
}

internal sealed record CommandLine(
    string Command,
    string StatePath,
    string GameKey,
    string? GameName,
    UniverseGenerationSettings GenerationSettings,
    GameplayRuleSettings? GameplayRules,
    GameplayRuleOverrides? GameplayRuleOverrides,
    RefitPriceOverrides? RefitPriceOverrides,
    string? OutputPath,
    string? InputPath,
    string? ImportKey,
    bool Replace)
{
    public const string Usage =
        """
        Usage:
          opentw-admin list [--state-file PATH]
          opentw-admin create --key KEY [--name NAME] [generation options]
          opentw-admin rebang --key KEY [--name NAME] [generation options]
          opentw-admin reset --key KEY [--state-file PATH]
          opentw-admin configure-rules --key KEY [rule options]
          opentw-admin configure-prices --key KEY --twa-settings PATH
          opentw-admin validate [--state-file PATH]
          opentw-admin backup --output PATH [--state-file PATH]
          opentw-admin restore-backup [--state-file PATH]
          opentw-admin export-game --key KEY --output EDIT.otw [--state-file PATH]
          opentw-admin import-game --input PATH [--key KEY] [--name NAME]
            [--replace true] [--state-file PATH]

        Generation options:
          --sectors COUNT          12..1,000,000 (default 1000)
          --seed NUMBER            deterministic seed (default 1)
          --port-percent NUMBER    0..100 (default 40)
          --initial-port-percent N 0..100 (default 95)
          --planet-percent NUMBER  0..100 (default 20)
          --max-planets NUMBER     0 derives the initial count; otherwise global record ceiling
          --two-way-density N      0..200 (default 30)
          --one-way-density N      0..100 (default 3)
          --max-course-length N    0 or 20..255 (default 20)
          --fedspace-sectors N     protected sectors 1..N, minimum 10 (default 10)
          --class-nine-ports N     0 is automatic; otherwise explicit count
          --max-users N            1..2,147,483,647 user records (default 200)
          --max-ships N            1..2,147,483,647 ship records (default 800)
          --bubbles N              0..100 (default 0)
          --min-bubble-size N      default 100
          --max-bubble-size N      default 900
          --min-bubble-links N     1..100 (default 1)
          --max-bubble-links N     1..100 (default 4)
          --min-tunnel-depth N     0..100 (default 0)
          --max-tunnel-depth N     0..100 (default 0)
          --ferrengal-placement V  Yes, No, or Maybe (default Maybe)
          --alien-races PATH       extractor output or alien definitions JSON array
          --planet-classes PATH    extractor output or planet definitions JSON array
          --average-warps NUMBER   legacy OpenTW package compatibility only
          --variant NAME           Gold, Classic, or Mbbs (default Gold)
          --rob-factor NUMBER      1..255 percent (default 50)
          --steal-factor NUMBER    1..255 percent (default 70)
          --turns-per-day NUMBER   1..1,000,000 (default 250)
          --turn-accumulation-days 0..30 additional days (default 0)
          --unlimited-turns BOOL   true or false (default false)
          --closed-game BOOL       require a pre-existing trader account (default false)
          --tournament-mode BOOL   enable tournament rules (default false)
          --tournament-days-to-enter N 0 is unlimited; otherwise 1..65,535 days
          --tournament-lockout MODE PodsAndDeaths, DeathsOnly, or None
          --tournament-max-destroyed N 1..255 when lockout is enabled
          --podless-captures MODE Always, Never, or Unoccupied
          --capture-fail-percent N 0..100 self-destruct probability
          --invincible-ferrengal BOOL force Ferrengi to engage defensive/toll fighters
          --access-schedule PATH  JSON array of daily start-minute and mode entries
          --trader-flee-percent N  1..1,000 (default 125)
          --navhaz-damage NUMBER   0..1,000 per hazard percent (default 10)
          --fighter-lock-decay N   -1 disables residual locks; 0..1,440 minutes
          --fedspace-ship-limit N  0..255 ships per FedSpace sector (default 3)
          --latency-ms N           0..60,000 effective ping floor (default 50)
          --move-delay-ms N        0..60,000 movement delay (default 0)
          --photon-duration-seconds N 0 disables photons; otherwise 1..60 (default 30)
          --fedspace-photons BOOL  allow protected players to launch photons (default false)
          --photons-disable-players BOOL remove turns or apply extended disable time (default true)
          --multiple-photons BOOL  allow overlapping photon waves per player (default false)
          --cloak-fail-percent N  0..100 cumulative daily failure after 24 hours (default 3)
          --planetary-trade-percent N 0..100 percent of low-volume price offered for planetary trades (default 100)
          --port-bust-clear-days N 1..255 days between global bust clears (default 14)
          --ferrengi-regen-percent N 0..100 percent of age-scaled daily maximum (default 20)
          --inactive-deletion-days N 1..255 inactive days before trader deletion (default 30)
          --navhaz-dispersion N    0..100 percent cleared during maintenance (default 3)
          --radiation-lifetime N   1..255 days before destroyed-port radiation clears (default 14)
          --planet-shield-odds N   0.01..1,000.00 (default 20.00)
          --planet-offensive-odds N 0.01..1,000.00 (default 2.00)
          --planet-defensive-odds N 0.01..1,000.00 (default 3.00)
          --max-planets-per-sector N 1..100 (default 5)
          --max-corp-members N      0 disables limit; otherwise 1..255 (default 5)
          --max-bank-credits N    0..999,999,999,999,999 (default 500,000)
          --ferrengi-move-chance N 1-in-N odds, 2..255 (default 20)
          --alien-move-chance N   1-in-N odds, 2..255 (default 20)
          --sector-fighters-prevent-alien-ig BOOL deployed fighters bypass IG holds for aliens
          --initial-credits NUMBER 0..999,999,999,999,999 (default 1,000,000)
          --initial-holds NUMBER   1..255 (default 20)
          --initial-fighters NUMBER 0..65,535 (default 100)
          --new-player-planets BOOL start new traders with a generated home planet
          --twa-settings PATH      JSON output from tools/twa_extract_settings.py
          --state-file PATH        default ~/.opentw/state.json

        Lifecycle commands are offline operations and fail while the server owns the state file.
        """;

    public static CommandLine Parse(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            throw new InvalidOperationException("A lifecycle command is required.");
        }

        var command = args[0].ToLowerInvariant();
        if (command is not (
            "list" or
            "create" or
            "rebang" or
            "reset" or
            "configure-rules" or
            "configure-prices" or
            "validate" or
            "backup" or
            "restore-backup" or
            "export-game" or
            "import-game"))
        {
            throw new InvalidOperationException($"Unknown lifecycle command '{args[0]}'.");
        }

        var options = ParseOptions(args[1..]);
        ValidateOptions(command, options.Keys);
        var statePath = GetOption(options, "state-file") ??
            Environment.GetEnvironmentVariable("OPENTW_STATE_FILE") ??
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".opentw",
                "state.json");
        var importKey = GetOption(options, "key");
        var key = importKey ?? "A";
        var name = GetOption(options, "name");
        var outputPath = GetOption(options, "output");
        var inputPath = GetOption(options, "input");
        var replace = ParseBool(options, "replace", defaultValue: false);
        if (command == "backup" && string.IsNullOrWhiteSpace(outputPath))
        {
            throw new InvalidOperationException("The backup command requires --output PATH.");
        }
        if (command == "export-game" && string.IsNullOrWhiteSpace(outputPath))
        {
            throw new InvalidOperationException(
                "The export-game command requires --output PATH.");
        }
        if (command == "import-game" && string.IsNullOrWhiteSpace(inputPath))
        {
            throw new InvalidOperationException(
                "The import-game command requires --input PATH.");
        }

        var refitPriceOverrides = command == "configure-prices"
            ? ParseTwaRefitPrices(options)
            : null;

        var settings = new UniverseGenerationSettings(
            SectorCount: ParseInt(options, "sectors", 1_000),
            Seed: ParseInt(options, "seed", 1),
            AverageWarpsTimes100: ParseAverageWarps(options),
            PortPercent: ParseInt(options, "port-percent", 40),
            PlanetPercent: ParseInt(options, "planet-percent", 20),
            MaximumPlanets: ParseInt(options, "max-planets", 0),
            MaximumCourseLength: ParseInt(options, "max-course-length", 20),
            MaximumUsers: ParseInt(options, "max-users", 200),
            MaximumShips: ParseInt(options, "max-ships", 800),
            InitialPortPopulationPercent: ParseInt(options, "initial-port-percent", 95),
            TwoWayWarpDensityPercent: ParseInt(options, "two-way-density", 30),
            OneWayWarpDensityPercent: ParseInt(options, "one-way-density", 3),
            BubbleCount: ParseInt(options, "bubbles", 0),
            MinimumBubbleSize: ParseInt(options, "min-bubble-size", 100),
            MaximumBubbleSize: ParseInt(options, "max-bubble-size", 900),
            MinimumBubbleLinks: ParseInt(options, "min-bubble-links", 1),
            MaximumBubbleLinks: ParseInt(options, "max-bubble-links", 4),
            MinimumLinkTunnelDepth: ParseInt(options, "min-tunnel-depth", 0),
            MaximumLinkTunnelDepth: ParseInt(options, "max-tunnel-depth", 0),
            FerrengalPlacement: GetOption(options, "ferrengal-placement") ?? "Maybe",
            AlienRaces: ParseAlienRaces(options),
            PlanetClasses: ParsePlanetClasses(options),
            ClassNinePortCount: ParseInt(options, "class-nine-ports", 0),
            ProtectedFedSpaceSectorCount: ParseInt(options, "fedspace-sectors", 10));
        settings.Validate();

        var hasGameplayRuleOptions =
            options.ContainsKey("variant") ||
            options.ContainsKey("rob-factor") ||
            options.ContainsKey("steal-factor") ||
            options.ContainsKey("turns-per-day") ||
            options.ContainsKey("turn-accumulation-days") ||
            options.ContainsKey("unlimited-turns") ||
            options.ContainsKey("closed-game") ||
            options.ContainsKey("tournament-mode") ||
            options.ContainsKey("tournament-days-to-enter") ||
            options.ContainsKey("tournament-lockout") ||
            options.ContainsKey("tournament-max-destroyed") ||
            options.ContainsKey("podless-captures") ||
            options.ContainsKey("capture-fail-percent") ||
            options.ContainsKey("invincible-ferrengal") ||
            options.ContainsKey("access-schedule") ||
            options.ContainsKey("trader-flee-percent") ||
            options.ContainsKey("navhaz-damage") ||
            options.ContainsKey("planet-shield-odds") ||
            options.ContainsKey("planet-offensive-odds") ||
            options.ContainsKey("planet-defensive-odds") ||
            options.ContainsKey("max-planets-per-sector") ||
            options.ContainsKey("max-corp-members") ||
            options.ContainsKey("max-bank-credits") ||
            options.ContainsKey("ferrengi-move-chance") ||
            options.ContainsKey("alien-move-chance") ||
            options.ContainsKey("sector-fighters-prevent-alien-ig") ||
            options.ContainsKey("fighter-lock-decay") ||
            options.ContainsKey("fedspace-ship-limit") ||
            options.ContainsKey("latency-ms") ||
            options.ContainsKey("move-delay-ms") ||
            options.ContainsKey("photon-duration-seconds") ||
            options.ContainsKey("fedspace-photons") ||
            options.ContainsKey("photons-disable-players") ||
            options.ContainsKey("multiple-photons") ||
            options.ContainsKey("cloak-fail-percent") ||
            options.ContainsKey("planetary-trade-percent") ||
            options.ContainsKey("port-bust-clear-days") ||
            options.ContainsKey("ferrengi-regen-percent") ||
            options.ContainsKey("inactive-deletion-days") ||
            options.ContainsKey("navhaz-dispersion") ||
            options.ContainsKey("radiation-lifetime") ||
            options.ContainsKey("initial-credits") ||
            options.ContainsKey("initial-holds") ||
            options.ContainsKey("initial-fighters") ||
            options.ContainsKey("new-player-planets");
        if (command == "rebang" &&
            hasGameplayRuleOptions &&
            !(options.ContainsKey("variant") &&
                options.ContainsKey("rob-factor") &&
                options.ContainsKey("steal-factor") &&
                options.ContainsKey("turns-per-day") &&
                options.ContainsKey("turn-accumulation-days") &&
                options.ContainsKey("unlimited-turns") &&
                options.ContainsKey("closed-game") &&
                options.ContainsKey("tournament-mode") &&
                options.ContainsKey("tournament-days-to-enter") &&
                options.ContainsKey("tournament-lockout") &&
                options.ContainsKey("tournament-max-destroyed") &&
                options.ContainsKey("podless-captures") &&
                options.ContainsKey("capture-fail-percent") &&
                options.ContainsKey("invincible-ferrengal") &&
                options.ContainsKey("trader-flee-percent") &&
                options.ContainsKey("navhaz-damage") &&
                options.ContainsKey("planet-shield-odds") &&
                options.ContainsKey("planet-offensive-odds") &&
                options.ContainsKey("planet-defensive-odds") &&
                options.ContainsKey("max-planets-per-sector") &&
                options.ContainsKey("max-corp-members") &&
                options.ContainsKey("max-bank-credits") &&
                options.ContainsKey("ferrengi-move-chance") &&
                options.ContainsKey("alien-move-chance") &&
                options.ContainsKey("sector-fighters-prevent-alien-ig") &&
                options.ContainsKey("fighter-lock-decay") &&
                options.ContainsKey("fedspace-ship-limit") &&
                options.ContainsKey("latency-ms") &&
                options.ContainsKey("move-delay-ms") &&
                options.ContainsKey("photon-duration-seconds") &&
                options.ContainsKey("fedspace-photons") &&
                options.ContainsKey("photons-disable-players") &&
                options.ContainsKey("multiple-photons") &&
                options.ContainsKey("cloak-fail-percent") &&
                options.ContainsKey("planetary-trade-percent") &&
                options.ContainsKey("port-bust-clear-days") &&
                options.ContainsKey("ferrengi-regen-percent") &&
                options.ContainsKey("inactive-deletion-days") &&
                options.ContainsKey("navhaz-dispersion") &&
                options.ContainsKey("radiation-lifetime") &&
                options.ContainsKey("initial-credits") &&
                options.ContainsKey("initial-holds") &&
                options.ContainsKey("initial-fighters") &&
                options.ContainsKey("new-player-planets")))
        {
            throw new InvalidOperationException(
                "Rebang gameplay rule changes require --variant, --rob-factor, " +
                "--steal-factor, --turns-per-day, --turn-accumulation-days, " +
                "--unlimited-turns, --closed-game, --tournament-mode, " +
                "--tournament-days-to-enter, --tournament-lockout, " +
                "--tournament-max-destroyed, all combat rule options, " +
                "--invincible-ferrengal, " +
                "--max-planets-per-sector, both alien movement options, " +
                "--sector-fighters-prevent-alien-ig, " +
                "--max-corp-members, " +
                "--max-bank-credits, " +
                "--fighter-lock-decay, --fedspace-ship-limit, " +
                "--latency-ms, --move-delay-ms, all photon options, " +
                "--port-bust-clear-days, --ferrengi-regen-percent, " +
                "--inactive-deletion-days, --navhaz-dispersion, " +
                "--radiation-lifetime, and " +
                "all initial loadout options plus --new-player-planets together.");
        }

        if (command == "configure-rules" && !hasGameplayRuleOptions)
        {
            throw new InvalidOperationException(
                "The configure-rules command requires at least one rule option.");
        }

        GameplayRuleOverrides? gameplayRuleOverrides = null;
        if (hasGameplayRuleOptions)
        {
            gameplayRuleOverrides = new GameplayRuleOverrides(
                Variant: options.ContainsKey("variant")
                    ? ParseVariant(options)
                    : null,
                RobFactorPercent: ParseOptionalInt(options, "rob-factor"),
                StealFactorPercent: ParseOptionalInt(options, "steal-factor"),
                TurnsPerDay: ParseOptionalInt(options, "turns-per-day"),
                TurnAccumulationDays:
                    ParseOptionalInt(options, "turn-accumulation-days"),
                UnlimitedTurns: ParseOptionalBool(options, "unlimited-turns"),
                ClosedGame: ParseOptionalBool(options, "closed-game"),
                TournamentMode: ParseOptionalBool(options, "tournament-mode"),
                TournamentDaysToEnter:
                    ParseOptionalInt(options, "tournament-days-to-enter"),
                TournamentLockoutMode:
                    ParseOptionalTournamentLockoutMode(options),
                TournamentMaximumDestroyed:
                    ParseOptionalInt(options, "tournament-max-destroyed"),
                PodlessCaptures: ParseOptionalPodlessCapturePolicy(options),
                CaptureFailPercent:
                    ParseOptionalInt(options, "capture-fail-percent"),
                InvincibleFerrengal:
                    ParseOptionalBool(options, "invincible-ferrengal"),
                AccessSchedule: ParseAccessSchedule(options),
                TraderFleeThresholdPercent:
                    ParseOptionalInt(options, "trader-flee-percent"),
                NavigationHazardDamagePerPercent:
                    ParseOptionalInt(options, "navhaz-damage"),
                PlanetShieldDefensiveOddsTimes100:
                    ParseOptionalHundredths(options, "planet-shield-odds"),
                PlanetOffensiveFighterOddsTimes100:
                    ParseOptionalHundredths(options, "planet-offensive-odds"),
                PlanetDefensiveFighterOddsTimes100:
                    ParseOptionalHundredths(options, "planet-defensive-odds"),
                MaximumPlanetsPerSector:
                    ParseOptionalInt(options, "max-planets-per-sector"),
                MaximumCorporationMembers:
                    ParseOptionalInt(options, "max-corp-members"),
                MaximumBankCredits:
                    ParseOptionalLong(options, "max-bank-credits"),
                FerrengiMovementChanceDenominator:
                    ParseOptionalInt(options, "ferrengi-move-chance"),
                AlienMovementChanceDenominator:
                    ParseOptionalInt(options, "alien-move-chance"),
                SectorFightersPreventAlienInterdictorHold:
                    ParseOptionalBool(options, "sector-fighters-prevent-alien-ig"),
                FighterLockDecayMinutes:
                    ParseOptionalInt(options, "fighter-lock-decay"),
                FedSpaceShipLimit:
                    ParseOptionalInt(options, "fedspace-ship-limit"),
                LatencyMilliseconds:
                    ParseOptionalInt(options, "latency-ms"),
                MoveDelayMilliseconds:
                    ParseOptionalInt(options, "move-delay-ms"),
                PhotonWaveDurationSeconds:
                    ParseOptionalInt(options, "photon-duration-seconds"),
                FedSpacePhotonsEnabled:
                    ParseOptionalBool(options, "fedspace-photons"),
                PhotonsDisablePlayers:
                    ParseOptionalBool(options, "photons-disable-players"),
                MultiplePhotonsEnabled:
                    ParseOptionalBool(options, "multiple-photons"),
                CloakFailPercent:
                    ParseOptionalInt(options, "cloak-fail-percent"),
                PlanetaryTradePercent:
                    ParseOptionalInt(options, "planetary-trade-percent"),
                PortBustClearDays:
                    ParseOptionalInt(options, "port-bust-clear-days"),
                FerrengiRegenerationPercent:
                    ParseOptionalInt(options, "ferrengi-regen-percent"),
                InactiveTraderDeletionDays:
                    ParseOptionalInt(options, "inactive-deletion-days"),
                NavigationHazardDispersionPercent:
                    ParseOptionalInt(options, "navhaz-dispersion"),
                RadiationLifetimeDays:
                    ParseOptionalInt(options, "radiation-lifetime"),
                InitialCredits: ParseOptionalLong(options, "initial-credits"),
                InitialHolds: ParseOptionalInt(options, "initial-holds"),
                InitialFighters: ParseOptionalLong(options, "initial-fighters"),
                NewPlayerPlanetsEnabled:
                    ParseOptionalBool(options, "new-player-planets"));
        }

        GameplayRuleSettings? gameplayRules = null;
        if (command == "create" || hasGameplayRuleOptions)
        {
            gameplayRules =
                (gameplayRuleOverrides ?? new GameplayRuleOverrides())
                .ApplyTo(GameplayRuleSettings.Default);
        }

        return new CommandLine(
            command,
            statePath,
            key,
            name,
            settings,
            gameplayRules,
            gameplayRuleOverrides,
            refitPriceOverrides,
            outputPath,
            inputPath,
            command == "import-game" ? importKey : null,
            replace);
    }

    private static void ValidateOptions(string command, IEnumerable<string> optionNames)
    {
        var allowed = command switch
        {
            "list" or "validate" or "restore-backup" => new HashSet<string>(
                ["state-file"],
                StringComparer.OrdinalIgnoreCase),
            "reset" => new HashSet<string>(
                ["state-file", "key"],
                StringComparer.OrdinalIgnoreCase),
            "configure-rules" => new HashSet<string>(
                [
                    "state-file",
                    "key",
                    "variant",
                    "rob-factor",
                    "steal-factor",
                    "turns-per-day",
                    "turn-accumulation-days",
                    "unlimited-turns",
                    "closed-game",
                    "tournament-mode",
                    "tournament-days-to-enter",
                    "tournament-lockout",
                    "tournament-max-destroyed",
                    "podless-captures",
                    "capture-fail-percent",
                    "invincible-ferrengal",
                    "access-schedule",
                    "trader-flee-percent",
                    "navhaz-damage",
                    "planet-shield-odds",
                    "planet-offensive-odds",
                    "planet-defensive-odds",
                    "max-planets-per-sector",
                    "max-corp-members",
                    "max-bank-credits",
                    "ferrengi-move-chance",
                    "alien-move-chance",
                    "sector-fighters-prevent-alien-ig",
                    "fighter-lock-decay",
                    "fedspace-ship-limit",
                    "latency-ms",
                    "move-delay-ms",
                    "photon-duration-seconds",
                    "fedspace-photons",
                    "photons-disable-players",
                    "multiple-photons",
                    "cloak-fail-percent",
                    "planetary-trade-percent",
                    "port-bust-clear-days",
                    "ferrengi-regen-percent",
                    "inactive-deletion-days",
                    "navhaz-dispersion",
                    "radiation-lifetime",
                    "initial-credits",
                    "initial-holds",
                    "initial-fighters",
                    "new-player-planets"
                ],
                StringComparer.OrdinalIgnoreCase),
            "configure-prices" => new HashSet<string>(
                ["state-file", "key", "twa-settings"],
                StringComparer.OrdinalIgnoreCase),
            "backup" => new HashSet<string>(
                ["state-file", "output"],
                StringComparer.OrdinalIgnoreCase),
            "export-game" => new HashSet<string>(
                ["state-file", "key", "output"],
                StringComparer.OrdinalIgnoreCase),
            "import-game" => new HashSet<string>(
                ["state-file", "input", "key", "name", "replace"],
                StringComparer.OrdinalIgnoreCase),
            _ => new HashSet<string>(
                [
                    "state-file",
                    "key",
                    "name",
                    "sectors",
                    "seed",
                    "average-warps",
                    "port-percent",
                    "planet-percent",
                    "max-planets",
                    "initial-port-percent",
                    "two-way-density",
                    "one-way-density",
                    "max-course-length",
                    "fedspace-sectors",
                    "class-nine-ports",
                    "max-users",
                    "max-ships",
                    "bubbles",
                    "min-bubble-size",
                    "max-bubble-size",
                    "min-bubble-links",
                    "max-bubble-links",
                    "min-tunnel-depth",
                    "max-tunnel-depth",
                    "ferrengal-placement",
                    "alien-races",
                    "planet-classes",
                    "variant",
                    "rob-factor",
                    "steal-factor",
                    "turns-per-day",
                    "turn-accumulation-days",
                    "unlimited-turns",
                    "closed-game",
                    "tournament-mode",
                    "tournament-days-to-enter",
                    "tournament-lockout",
                    "tournament-max-destroyed",
                    "podless-captures",
                    "capture-fail-percent",
                    "invincible-ferrengal",
                    "access-schedule",
                    "trader-flee-percent",
                    "navhaz-damage",
                    "planet-shield-odds",
                    "planet-offensive-odds",
                    "planet-defensive-odds",
                    "max-planets-per-sector",
                    "max-corp-members",
                    "max-bank-credits",
                    "ferrengi-move-chance",
                    "alien-move-chance",
                    "sector-fighters-prevent-alien-ig",
                    "fighter-lock-decay",
                    "fedspace-ship-limit",
                    "latency-ms",
                    "move-delay-ms",
                    "photon-duration-seconds",
                    "fedspace-photons",
                    "photons-disable-players",
                    "multiple-photons",
                    "cloak-fail-percent",
                    "planetary-trade-percent",
                    "port-bust-clear-days",
                    "ferrengi-regen-percent",
                    "inactive-deletion-days",
                    "navhaz-dispersion",
                    "radiation-lifetime",
                    "initial-credits",
                    "initial-holds",
                    "initial-fighters",
                    "new-player-planets"
                ],
                StringComparer.OrdinalIgnoreCase)
        };

        var unknown = optionNames.FirstOrDefault(option => !allowed.Contains(option));
        if (unknown is not null)
        {
            throw new InvalidOperationException(
                $"Option '--{unknown}' is not valid for the '{command}' command.");
        }
    }

    private static Dictionary<string, string> ParseOptions(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < args.Length; index++)
        {
            var argument = args[index];
            if (!argument.StartsWith("--", StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Unexpected argument '{argument}'.");
            }

            var equalsIndex = argument.IndexOf('=');
            string key;
            string value;
            if (equalsIndex >= 0)
            {
                key = argument[2..equalsIndex];
                value = argument[(equalsIndex + 1)..];
            }
            else
            {
                key = argument[2..];
                if (++index >= args.Length || args[index].StartsWith("--", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Option '--{key}' requires a value.");
                }

                value = args[index];
            }

            if (!options.TryAdd(key, value))
            {
                throw new InvalidOperationException($"Option '--{key}' was specified more than once.");
            }
        }

        return options;
    }

    private static string? GetOption(
        IReadOnlyDictionary<string, string> options,
        string name)
    {
        return options.TryGetValue(name, out var value) ? value : null;
    }

    private static IReadOnlyList<AlienRaceDefinition>? ParseAlienRaces(
        IReadOnlyDictionary<string, string> options)
    {
        var path = GetOption(options, "alien-races");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var json = File.ReadAllText(Path.GetFullPath(path));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object &&
            (root.TryGetProperty("alien_race_definitions", out var extracted) ||
             root.TryGetProperty("alienRaceDefinitions", out extracted)))
        {
            root = extracted;
        }

        if (root.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                "The alien-races file must be an array or a TWA extractor result.");
        }

        var serializerOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };
        return JsonSerializer.Deserialize<IReadOnlyList<AlienRaceDefinition>>(
            root.GetRawText(),
            serializerOptions)
            ?? throw new InvalidOperationException("The alien-races file is empty.");
    }

    private static IReadOnlyList<PlanetClassDefinition>? ParsePlanetClasses(
        IReadOnlyDictionary<string, string> options)
    {
        var path = GetOption(options, "planet-classes");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var json = File.ReadAllText(Path.GetFullPath(path));
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind == JsonValueKind.Object &&
            (root.TryGetProperty("planet_class_definitions", out var extracted) ||
             root.TryGetProperty("planetClassDefinitions", out extracted)))
        {
            root = extracted;
        }

        if (root.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                "The planet-classes file must be an array or a TWA extractor result.");
        }

        var serializerOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };
        return JsonSerializer.Deserialize<IReadOnlyList<PlanetClassDefinition>>(
            root.GetRawText(),
            serializerOptions)
            ?? throw new InvalidOperationException("The planet-classes file is empty.");
    }

    private static RefitPriceOverrides ParseTwaRefitPrices(
        IReadOnlyDictionary<string, string> options)
    {
        var path = GetOption(options, "twa-settings");
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException(
                "The configure-prices command requires --twa-settings PATH.");
        }

        using var document = JsonDocument.Parse(File.ReadAllText(Path.GetFullPath(path)));
        if (!document.RootElement.TryGetProperty("twcfig", out var twcfig) ||
            !twcfig.TryGetProperty("groups", out var groups) ||
            !groups.TryGetProperty("costs", out var costs))
        {
            throw new InvalidOperationException(
                "The TWA settings file does not contain twcfig.groups.costs.");
        }

        return new RefitPriceOverrides(
            TavernAnnouncementPrice: ReadTwaPrice(costs, "tavern_announcement_cost"),
            LimpetRemovalPrice: ReadTwaPrice(costs, "limpet_removal_cost"),
            ShipReregistrationPrice: ReadTwaPrice(costs, "ship_reregistry_cost"),
            PlanetTransportUnitPrice: ReadTwaLongPrice(costs, "planet_transport_cost"),
            PlanetTransportUpgradePrice: ReadTwaLongPrice(costs, "planet_transport_upgrade_cost"),
            ArmidMineUnitPrice: ReadTwaPrice(costs, "armid_mine_cost"),
            GenesisTorpedoUnitPrice: ReadTwaPrice(costs, "genesis_torpedo_cost"),
            LimpetMineUnitPrice: ReadTwaPrice(costs, "limpet_mine_cost"),
            BeaconUnitPrice: ReadTwaPrice(costs, "beacon_cost"),
            Type1TransWarpDrivePrice: ReadTwaPrice(costs, "twarp_i_drive_cost"),
            Type2TransWarpDrivePrice: ReadTwaPrice(costs, "twarp_ii_drive_cost"),
            TransWarpUpgradePrice: ReadTwaPrice(costs, "twarp_upgrade_cost"),
            PsychicProbePrice: ReadTwaPrice(costs, "psychic_probe_cost"),
            PlanetScannerPrice: ReadTwaPrice(costs, "planet_scanner_cost"),
            AtomicDetonatorUnitPrice: ReadTwaPrice(costs, "atomic_detonator_cost"),
            CorbomiteUnitPrice: ReadTwaPrice(costs, "corbomite_cost"),
            EtherProbeUnitPrice: ReadTwaPrice(costs, "ether_probe_cost"),
            PhotonMissileUnitPrice: ReadTwaPrice(costs, "photon_missile_cost"),
            CloakingDeviceUnitPrice: ReadTwaPrice(costs, "cloaking_device_cost"),
            MineDisruptorUnitPrice: ReadTwaPrice(costs, "mine_disruptor_cost"),
            HolographicScannerPrice: ReadTwaPrice(costs, "holographic_scanner_cost"),
            DensityScannerPrice: ReadTwaPrice(costs, "density_scanner_cost"));
    }

    private static int ReadTwaPrice(JsonElement costs, string name)
    {
        if (!costs.TryGetProperty(name, out var field) ||
            !field.TryGetProperty("value", out var value) ||
            !value.TryGetInt32(out var parsed))
        {
            throw new InvalidOperationException(
                $"The TWA settings file is missing numeric cost '{name}'.");
        }

        return parsed;
    }

    private static long ReadTwaLongPrice(JsonElement costs, string name)
    {
        if (!costs.TryGetProperty(name, out var field) ||
            !field.TryGetProperty("value", out var value) ||
            !value.TryGetInt64(out var parsed))
        {
            throw new InvalidOperationException(
                $"The TWA settings file is missing numeric cost '{name}'.");
        }

        return parsed;
    }

    private static DailyAccessScheduleEntry[]? ParseAccessSchedule(
        IReadOnlyDictionary<string, string> options)
    {
        var path = GetOption(options, "access-schedule");
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var serializerOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };
        var schedule = JsonSerializer.Deserialize<DailyAccessScheduleEntry[]>(
            File.ReadAllText(Path.GetFullPath(path)),
            serializerOptions)
            ?? throw new InvalidOperationException("The access-schedule file is empty.");
        GameAccessSchedule.Validate(schedule);
        return schedule;
    }

    private static int ParseInt(
        IReadOnlyDictionary<string, string> options,
        string name,
        int defaultValue)
    {
        var value = GetOption(options, name);
        if (value is null)
        {
            return defaultValue;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            throw new InvalidOperationException($"Option '--{name}' requires an integer.");
        }

        return parsed;
    }

    private static int? ParseOptionalInt(
        IReadOnlyDictionary<string, string> options,
        string name)
    {
        return options.ContainsKey(name)
            ? ParseInt(options, name, defaultValue: 0)
            : null;
    }

    private static long ParseLong(
        IReadOnlyDictionary<string, string> options,
        string name,
        long defaultValue)
    {
        var value = GetOption(options, name);
        if (value is null)
        {
            return defaultValue;
        }

        if (!long.TryParse(
            value,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var parsed))
        {
            throw new InvalidOperationException($"Option '--{name}' requires an integer.");
        }

        return parsed;
    }

    private static long? ParseOptionalLong(
        IReadOnlyDictionary<string, string> options,
        string name)
    {
        return options.ContainsKey(name)
            ? ParseLong(options, name, defaultValue: 0)
            : null;
    }

    private static int? ParseOptionalHundredths(
        IReadOnlyDictionary<string, string> options,
        string name)
    {
        var value = GetOption(options, name);
        if (value is null)
        {
            return null;
        }

        if (!decimal.TryParse(
            value,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var parsed))
        {
            throw new InvalidOperationException(
                $"Option '--{name}' requires a decimal number.");
        }

        var scaled = parsed * 100;
        if (scaled != decimal.Truncate(scaled))
        {
            throw new InvalidOperationException(
                $"Option '--{name}' supports at most two decimal places.");
        }

        return checked((int)scaled);
    }

    private static int ParseAverageWarps(IReadOnlyDictionary<string, string> options)
    {
        var value = GetOption(options, "average-warps");
        if (value is null)
        {
            return 350;
        }

        if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            throw new InvalidOperationException("Option '--average-warps' requires a decimal number.");
        }

        var scaled = parsed * 100;
        if (scaled != decimal.Truncate(scaled))
        {
            throw new InvalidOperationException(
                "Option '--average-warps' supports at most two decimal places.");
        }

        return checked((int)scaled);
    }

    private static OpenTwVariant ParseVariant(
        IReadOnlyDictionary<string, string> options)
    {
        var value = GetOption(options, "variant") ?? OpenTwVariant.Gold.ToString();
        if (!Enum.TryParse<OpenTwVariant>(value, ignoreCase: true, out var variant) ||
            !Enum.IsDefined(variant))
        {
            throw new InvalidOperationException(
                "Option '--variant' must be Gold, Classic, or Mbbs.");
        }

        return variant;
    }

    private static TournamentLockoutMode? ParseOptionalTournamentLockoutMode(
        IReadOnlyDictionary<string, string> options)
    {
        var value = GetOption(options, "tournament-lockout");
        if (value is null)
        {
            return null;
        }

        if (!Enum.TryParse<TournamentLockoutMode>(value, ignoreCase: true, out var mode) ||
            !Enum.IsDefined(mode))
        {
            throw new InvalidOperationException(
                "Option '--tournament-lockout' must be PodsAndDeaths, DeathsOnly, or None.");
        }

        return mode;
    }

    private static PodlessCapturePolicy? ParseOptionalPodlessCapturePolicy(
        IReadOnlyDictionary<string, string> options)
    {
        var value = GetOption(options, "podless-captures");
        if (value is null)
        {
            return null;
        }

        if (!Enum.TryParse<PodlessCapturePolicy>(value, ignoreCase: true, out var policy) ||
            !Enum.IsDefined(policy))
        {
            throw new InvalidOperationException(
                "Option '--podless-captures' must be Always, Never, or Unoccupied.");
        }

        return policy;
    }

    private static bool ParseBool(
        IReadOnlyDictionary<string, string> options,
        string name,
        bool defaultValue)
    {
        var value = GetOption(options, name);
        if (value is null)
        {
            return defaultValue;
        }

        if (!bool.TryParse(value, out var parsed))
        {
            throw new InvalidOperationException(
                $"Option '--{name}' requires true or false.");
        }

        return parsed;
    }

    private static bool? ParseOptionalBool(
        IReadOnlyDictionary<string, string> options,
        string name)
    {
        return options.ContainsKey(name)
            ? ParseBool(options, name, defaultValue: false)
            : null;
    }
}
