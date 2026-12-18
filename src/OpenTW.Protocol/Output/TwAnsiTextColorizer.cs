using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenTW.Protocol.Output;

internal static partial class TwAnsiTextColorizer
{
    private const string ClearLine = "\u001b[K";
    private const string CursorUpOneLine = "\u001b[1A";
    private const string Reset = "\u001b[0m";
    // Semantic styles reset prior SGR state so bold, blink, and backgrounds
    // cannot leak across independently rendered fields or responses.
    private const string Bold = "\u001b[1m";
    private const string Green = "\u001b[0;32m";
    private const string BrightGreen = "\u001b[0;1;32m";
    private const string Red = "\u001b[0;31m";
    private const string Yellow = "\u001b[0;33m";
    private const string BrightYellow = "\u001b[0;1;33m";
    private const string BrightBlue = "\u001b[0;1;34m";
    private const string ClassicBlue = "\u001b[0;34m";
    private const string ClassicDarkBlue = "\u001b[0;34m";
    private const string ClassicGreen = "\u001b[0;32m";
    private const string ClassicYellow = "\u001b[0;33m";
    private const string ClassicCyan = "\u001b[0;36m";
    private const string ClassicRed = "\u001b[0;31m";
    private const string ClassicMagenta = "\u001b[0;35m";
    private const string ClassicGray = "\u001b[0;37m";
    private const string Magenta = "\u001b[0;35m";
    private const string BrightMagenta = "\u001b[0;1;35m";
    private const string Cyan = "\u001b[0;36m";
    private const string BrightCyan = "\u001b[0;1;36m";
    private const string BrightRed = "\u001b[0;1;31m";
    private const string BlinkingRed = "\u001b[0;5;31m";
    private const string BrightBlinkingRed = "\u001b[0;1;5;31m";
    private const string BrightBlinkingBlue = "\u001b[0;1;5;34m";
    private const string BrightBlack = "\u001b[0;1;30m";
    private const string BrightWhite = "\u001b[0;1;37m";
    // TWX scripts match these compact, stateful TWGS sector sequences byte-for-byte.
    // Keep them scoped to sector output; semantic styles elsewhere deliberately reset state.
    private static readonly string TwgsBold = "\u001b[1m";
    private static readonly string TwgsBoldGreen = "\u001b[1;32m";
    private static readonly string TwgsYellow = "\u001b[33m";
    private static readonly string TwgsCyan = "\u001b[36m";
    private const string BlackOnCyan = "\u001b[0;30;46m";
    private const string GreenOnBlack = "\u001b[0;32;40m";
    private const string BrightBlueBackground = "\u001b[0;1;44m";
    private const string BrightCyanOnBlack = "\u001b[0;1;36;40m";
    private const string CyanOnWhite = "\u001b[0;36;47m";
    private const string BrightCyanOnWhite = "\u001b[0;1;36;47m";
    private const string BrightBlackOnRed = "\u001b[0;1;30;41m";
    private const string BrightRedBackground = "\u001b[0;1;41m";
    private const string BrightBlueOnGreen = "\u001b[0;1;34;42m";
    private const string BrightRedOnMagenta = "\u001b[0;1;31;45m";
    private const string YellowOnMagenta = "\u001b[0;33;45m";
    private const string BlackOnWhite = "\u001b[0;30;47m";
    private const string BlinkingRedOnWhite = "\u001b[0;5;31;47m";
    private const string WhiteOnRed = "\u001b[0;37;41m";
    private const string QuickStats = "\u001b[0;30;47m";

    public static string Colorize(
        string text,
        Func<string, string?>? shipNameMarkupResolver = null,
        Func<string, string?>? planetNameMarkupResolver = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length == 0)
        {
            return text;
        }

        var output = new StringBuilder(text.Length + text.Length / 2);
        var index = 0;
        var emergencyLiftoffRoster = false;
        var selfDestructNarrative = false;
        var availableShipScan = false;
        var avoidedSectorReport = false;
        var planetDisplay = false;
        var gameConfigurationStatus = false;
        var humanGameSettings = false;
        var transporterShipDetails = false;
        var classicInfo = false;
        var infoMovementTurnCost = 1;
        var infoHasTow = false;
        var coursePlot = false;
        var densityScan = false;
        var journalAnnouncement = false;

        while (index < text.Length)
        {
            var lineEnd = index;
            while (lineEnd < text.Length && text[lineEnd] is not '\r' and not '\n')
            {
                lineEnd++;
            }

            var line = text[index..lineEnd];
            if (RelativeDensityHeadingRegex().IsMatch(line))
            {
                densityScan = true;
            }
            else if (densityScan && line.Length > 0 &&
                !TableSeparatorRegex().IsMatch(line) && !DensityScanRowRegex().IsMatch(line))
            {
                densityScan = false;
            }
            if (ShortestPathLineRegex().IsMatch(line) ||
                index == 0 && line.Contains('>') && CoursePlotRowRegex().IsMatch(line))
            {
                coursePlot = true;
            }
            else if (coursePlot && !CoursePlotRowRegex().IsMatch(line))
            {
                coursePlot = false;
            }
            if (AvailableShipScanTitleRegex().IsMatch(line))
            {
                availableShipScan = true;
            }
            if (line.Equals("<List Avoided Sectors>", StringComparison.Ordinal))
            {
                avoidedSectorReport = true;
            }
            if (line.Equals(
                    "You issue the command to your Ship computer to start the Corbomite",
                    StringComparison.Ordinal))
            {
                selfDestructNarrative = true;
            }
            if (PlanetDisplayHeaderRegex().IsMatch(line))
            {
                planetDisplay = true;
            }
            if (line.EndsWith("OpenTW Game Configuration and Status", StringComparison.Ordinal))
            {
                gameConfigurationStatus = true;
            }
            if (line.StartsWith("Registered to    : ", StringComparison.Ordinal) ||
                line.Equals("Report Settings", StringComparison.Ordinal))
            {
                humanGameSettings = true;
            }
            if (line.Equals("<Info>", StringComparison.Ordinal))
            {
                classicInfo = true;
                infoMovementTurnCost = 1;
                infoHasTow = false;
            }
            if (classicInfo && line.StartsWith("Command [", StringComparison.Ordinal))
            {
                classicInfo = false;
            }
            if (classicInfo && line.StartsWith("Turns to Warp  : ", StringComparison.Ordinal) &&
                int.TryParse(line[17..], out var turnCost))
            {
                infoMovementTurnCost = turnCost;
            }
            if (classicInfo && line.StartsWith("Tractor Beam   : ", StringComparison.Ordinal))
            {
                infoHasTow = true;
            }
            if (!classicInfo && line.StartsWith("Ship Name      : ", StringComparison.Ordinal))
            {
                transporterShipDetails = true;
            }
            output.Append(
                journalAnnouncement
                    ? Wrap(BrightBlue, line)
                : densityScan && TableSeparatorRegex().IsMatch(line)
                    ? Wrap(BrightRed, line)
                : coursePlot && CoursePlotRowRegex().IsMatch(line)
                    ? ColorizeCoursePlotRow(line)
                : classicInfo && TryColorizeClassicInfoLine(line, shipNameMarkupResolver,
                    5L * Math.Max(1, infoMovementTurnCost / (infoHasTow ? 3 : 1)), out var infoLine)
                    ? infoLine
                : transporterShipDetails && TryColorizeTransporterShipDetailLine(
                    line,
                    shipNameMarkupResolver,
                    out var transporterShipDetailLine)
                    ? transporterShipDetailLine
                : availableShipScan && line.Equals(
                    "Ship  Sect Name                  Fighters Shields Hops Type",
                    StringComparison.Ordinal)
                    ? Wrap(Magenta, line)
                    : availableShipScan && line.Equals(
                        "-----------------------------------------------------------------------------",
                        StringComparison.Ordinal)
                        ? Wrap(BrightBlueBackground, line)
                    : avoidedSectorReport && AvoidedSectorRowRegex().IsMatch(line)
                        ? Wrap(BrightGreen, line)
                    : avoidedSectorReport && line.Equals(
                        "No Sectors are currently being avoided.",
                        StringComparison.Ordinal)
                        ? Wrap(BrightRed, line)
                : emergencyLiftoffRoster && line.Length > 0
                    ? Wrap(BrightCyan, line)
                    : selfDestructNarrative && line.Length > 0
                        ? ColorizeSelfDestructLine(line)
                : planetDisplay && line.Length > 0
                    ? ColorizePlanetDisplayLine(line, planetNameMarkupResolver)
                    : humanGameSettings && line.Length > 0
                        ? ColorizeHumanGameSettingsLine(line)
                    : gameConfigurationStatus &&
                      line.Length > 0 &&
                      !line.StartsWith("Command ", StringComparison.Ordinal)
                        ? ColorizeGameConfigurationStatusLine(line)
                    : ColorizeLine(
                        line,
                        shipNameMarkupResolver,
                        planetNameMarkupResolver));
            journalAnnouncement = line.EndsWith(" posted this universal announcement:", StringComparison.Ordinal);

            if (line.Equals("Captain's ships Blasting off:", StringComparison.Ordinal))
            {
                emergencyLiftoffRoster = true;
            }
            else if (emergencyLiftoffRoster && line.Length == 0)
            {
                emergencyLiftoffRoster = false;
            }

            if (line.Equals(
                    "Maybe you'll have better luck with a different ship!",
                    StringComparison.Ordinal))
            {
                selfDestructNarrative = false;
            }

            if (availableShipScan && line.Length == 0)
            {
                availableShipScan = false;
            }
            if (avoidedSectorReport && line.StartsWith("Computer command ", StringComparison.Ordinal))
            {
                avoidedSectorReport = false;
            }
            if (planetDisplay && line.StartsWith("Planet command ", StringComparison.Ordinal))
            {
                planetDisplay = false;
            }
            if (gameConfigurationStatus && line.StartsWith("Command ", StringComparison.Ordinal))
            {
                gameConfigurationStatus = false;
            }
            if (humanGameSettings && line.StartsWith("[Pause]", StringComparison.Ordinal))
            {
                humanGameSettings = false;
            }
            if (transporterShipDetails && line.Equals("[Pause]", StringComparison.Ordinal))
            {
                transporterShipDetails = false;
            }
            if (lineEnd >= text.Length)
            {
                break;
            }

            if (text[lineEnd] == '\r' && lineEnd + 1 < text.Length && text[lineEnd + 1] == '\n')
            {
                output.Append("\r\n");
                index = lineEnd + 2;
            }
            else
            {
                output.Append(text[lineEnd]);
                index = lineEnd + 1;
            }
        }

        return output.ToString();
    }

    private static string ColorizeHumanGameSettingsLine(string line)
    {
        if (line is "Report Settings" or "Delays" or "IO Emulation")
        {
            return Wrap(Magenta, line);
        }

        if (line.StartsWith("[Pause]", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.Length > 40 && line.AsSpan(40).Contains(':'))
        {
            return ColorizeHumanGameSettingsField(line[..40]) +
                ColorizeHumanGameSettingsField(line[40..]);
        }

        return ColorizeHumanGameSettingsField(line);
    }

    private static string ColorizeHumanGameSettingsField(string field)
    {
        var separator = field.IndexOf(':');
        if (separator < 0)
        {
            return Wrap(Green, field);
        }

        return Green + field[..(separator + 1)] + BrightCyan + field[(separator + 1)..] + Reset;
    }

    private static string ColorizeLine(
        string line,
        Func<string, string?>? shipNameMarkupResolver = null,
        Func<string, string?>? planetNameMarkupResolver = null)
    {
        if (line.Length == 0)
        {
            return line;
        }

        // Commerce headers need their own palette even without optional assets.
        if (line == "-=-=-        Docking Log        -=-=-" || CommerceTableSeparatorRegex().IsMatch(line))
            return Wrap(ClassicMagenta, line);
        if (CommerceTableHeadingRegex().IsMatch(line))
            return Wrap(ClassicGreen, line);

        if (TwgsLiteralStyles.TryGet(line, out var referenceLine))
        {
            return referenceLine;
        }

        if (line == "Are you sure you want to really destroy this port? ")
            return Wrap(BrightYellow, line);
        if (line.StartsWith("Your ", StringComparison.Ordinal) && RefitCapacityWarningRegex().IsMatch(line))
            return Wrap(BrightBlinkingRed, line);
        if (line.StartsWith("Sorry, you may not have more than ", StringComparison.Ordinal) &&
            CreditBalanceLimitRegex().Match(line) is { Success: true } balanceLimit)
            return Green + "Sorry, you may not have more than " + BrightYellow + balanceLimit.Groups["amount"].Value +
                Green + balanceLimit.Groups["suffix"].Value + Reset;
        if (TransporterCreditShortageRegex().Match(line) is { Success: true } transportShortage)
            return Green + "in credits.  Try again when you have more than " + BrightYellow +
                transportShortage.Groups["amount"].Value + Green + " credits." + Reset;
        if (line.StartsWith("The cost for a field upgrade to this transporter is ", StringComparison.Ordinal) &&
            TransporterUpgradeQuoteRegex().Match(line) is { Success: true } transportUpgrade)
            return Green + "The cost for a field upgrade to this transporter is " + BrightYellow +
                transportUpgrade.Groups["amount"].Value + Magenta + "." + Reset;
        if (line.Length > 0 && char.IsAsciiDigit(line[0]))
        {
            if (TransporterPurchaseQuoteRegex().Match(line) is { Success: true } transportPurchase)
                return BrightYellow + transportPurchase.Groups["amount"].Value + Green +
                    " and get a free beamed installation!  Upgrades are" + Reset;
            if (PersonalFundsDeductionRegex().Match(line) is { Success: true } fundsDeduction)
                return BrightYellow + fundsDeduction.Groups["amount"].Value + Green +
                    " credits have been deducted from your personal funds." + Reset;
        }
        if (line == "Captain! Are you sure you want to port here? ")
            return Wrap(BrightBlinkingRed, line);
        if (line == "How many credits do you want to try to embezzle ? (0 to quit) ")
            return Magenta + "How many credits do you want to try to embezzle ? (" + Green + "0 to quit" + Magenta + ") " + Reset;
        if (PortRobJournalEstimateRegex().Match(line) is { Success: true } robEstimate)
            return BrightCyan + "The Trade Journals estimate this port has in excess of " +
                BrightYellow + robEstimate.Groups["amount"].Value + BrightCyan + " creds onhand." + Reset;
        if (line is "(Y/N) " or "and removal? : (Y/N) ")
        {
            var prefix = line[..line.IndexOf('(')];
            return Green + prefix + "(" + BrightCyan + "Y/N" + Green + ") " + Reset;
        }

        if (DeploymentQuantityPromptRegex().IsMatch(line))
            return Green + line[..^1] + BrightYellow + " " + Reset;

        if (DeploymentCompletionRegex().Match(line) is { Success: true } deploymentCompletion)
            return BrightCyan + "Done. You have " + BrightYellow + deploymentCompletion.Groups["amount"].Value +
                BrightCyan + deploymentCompletion.Groups["suffix"].Value + Reset;

        if (line == "Do you wish to launch one (Y/N) [N]? ")
            return Magenta + "Do you wish to launch one " + BrightYellow + "(Y/N)" + Magenta + " [N]? " + Reset;
        if (line == "Do you wish to launch a Marker Beacon here? (Y/N) [N] ")
            return Magenta + "Do you wish to launch a Marker Beacon here? " + BrightYellow + "(Y/N)" +
                Yellow + " [N] " + Reset;
        if (line == "What message should be on this beacon? (41 chars)") return Wrap(Green, line);
        if (line == "Should this be a (C)orporate planet or (P)ersonal planet? ")
            return Wrap(Green, HighlightPromptChoices(line, Green));

        if (line is "You have to destroy the fighters to remain in this sector." or
            "You have to destroy the fighters or pay their toll to remain in this sector.")
            return Wrap(BrightCyan, line);
        if (FighterEncounterStatusRegex().Match(line) is { Success: true } fighterStatus)
            return Green + "Your fighters: " + BrightYellow + fighterStatus.Groups["yours"].Value +
                Green + " vs. theirs: " + BrightYellow + fighterStatus.Groups["theirs"].Value + Reset;
        if (FighterEncounterOptionRegex().Match(line) is { Success: true } fighterOption)
            return Magenta + "Option? " + BrightYellow + fighterOption.Groups["choices"].Value + Magenta + ":? " + Reset;
        if (line == "Are you sure you want to surrender? ") return Wrap(BrightYellow, line);
        if (ShipAttackQuantityPromptRegex().Match(line) is { Success: true } attackQuantity)
            return Magenta + "How many fighters do you wish to use (" + BrightYellow + "0 to " +
                attackQuantity.Groups["maximum"].Value + Magenta + ") " + BrightYellow + "[0]" + Magenta + "? " + Reset;
        if (line == "Choose your action, Captain : (F)lee, (A)ttack, (S)urrender, (I)nfo ? ")
            return Magenta + "Choose your action, Captain " + BrightCyan + ":" + Magenta + " " +
                HighlightPromptChoices("(F)lee, (A)ttack, (S)urrender, (I)nfo ? ", Magenta) + Reset;

        if (line.StartsWith("           (Under Construction - ", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }
        const string debris = "Ports   :  <=-DANGER-=>  ";
        if (line.StartsWith(debris, StringComparison.Ordinal))
        {
            return Magenta + "Ports   " + BrightYellow + ": " + BrightBlinkingRed +
                " <=-DANGER-=> " + BrightYellow + " " + line[debris.Length..] + Reset;
        }
        if (line.StartsWith("                       ", StringComparison.Ordinal) &&
            (line.Contains("radiation due to recent destruction", StringComparison.Ordinal) ||
             line.Contains("StarPort that occupied", StringComparison.Ordinal) ||
             line.Contains("officer advises immediate retreat", StringComparison.Ordinal)))
        {
            return Wrap(BrightYellow, line);
        }
        if (PortCreationCostRegex().Match(line) is { Success: true } creation)
        {
            return Green + "Port Class " + BrightCyan + creation.Groups["class"].Value +
                Green + " will require " + BrightCyan + creation.Groups["credits"].Value +
                Green + " credits." + Reset;
        }
        if (PortDailyConstructionRegex().Match(line) is { Success: true } daily)
        {
            return BrightCyan + daily.Groups["amount"].Value + Green + " units of " +
                daily.Groups["product"].Value + "/day for " + BrightCyan + daily.Groups["days"].Value +
                Green + " days" + Reset;
        }
        if (line is "Captain! We must leave this sector!" or "Rad levels are way too high to build here!")
            return Wrap(BrightYellow, line);
        if (line == "You are going to need a planet in this sector to do this!")
            return Wrap(BrightBlinkingRed, line);
        if (line is "The workers thank you for stopping by, but this port is still" or
            "under construction.  Try back later when its done!" or
            "This port is under construction.  Try again later when it's done." or
            "You can not upgrade a Class 0 or Class 9 port.")
            return Wrap(BrightCyan, line);
        if (line is "Your first officer smiles and says that he's glad you changed" or "your mind.")
            return Wrap(Magenta, line);

        if (line.Equals("Invalid password.", StringComparison.Ordinal) ||
            line.Equals("Access denied!", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        const string limpetRemovalPricePrefix = "your ship.  Do you want to pay the ";
        const string limpetRemovalPriceSuffix = " credit fee for search";
        if (line.StartsWith(limpetRemovalPricePrefix, StringComparison.Ordinal) &&
            line.EndsWith(limpetRemovalPriceSuffix, StringComparison.Ordinal))
        {
            var amount = line[limpetRemovalPricePrefix.Length..^limpetRemovalPriceSuffix.Length];
            return Green + limpetRemovalPricePrefix + BrightYellow + amount + Green +
                limpetRemovalPriceSuffix + Reset;
        }

        if (line.Equals("The port official frowns at you (you haven't the funds!) and storms", StringComparison.Ordinal) ||
            line.Equals("away in search of more profitable work. ", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals("NOTICE: If you remain in this sector you will be in violation", StringComparison.Ordinal))
        {
            return BrightCyan + "NOTICE: " + Green + "If you remain in this sector you will be in violation" + Reset;
        }

        if (line.Equals("of U.F.P. Regulation number FS-32.4b which limits the number", StringComparison.Ordinal))
        {
            return Green + "of " + BrightYellow + "U.F.P." + Green + " Regulation number " +
                BrightYellow + "FS-32.4b " + Green + "which limits the number" + Reset;
        }

        if (line.Equals("of ships that may remain parked in a FedSpace sector.  Violation", StringComparison.Ordinal))
        {
            return Green + "of ships that may remain parked in " + BrightYellow + "a FedSpace" +
                Green + " sector.  Violation" + Reset;
        }

        if (line.Equals("of this regulation will cause immediate eviction from the sector", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals("of FedSpace as soon as a Federation Ship becomes aware of the", StringComparison.Ordinal))
        {
            return Green + "of " + BrightYellow + "FedSpace" + Green + " as soon as " +
                BrightYellow + "a Federation" + Green + " Ship becomes aware of the" + Reset;
        }

        if (FedSpaceParkingLimitRegex().Match(line) is { Success: true } fedSpaceParkingLimit)
        {
            return Green + "infraction.  " + BrightYellow + "FS-32.4b" + Green +
                " limits squatters to " + BrightYellow + fedSpaceParkingLimit.Groups["limit"].Value +
                Green + " per sector." + Reset;
        }

        if (line.Equals("Sorry... All of the StarPort Licenses have been granted.", StringComparison.Ordinal) ||
            line.Equals("You'll have to wait until some other port goes out of business.", StringComparison.Ordinal) ||
            line.Equals("(Or gets destroyed!)", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("You don't have enough credits to do that.", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line.Equals("That is too large an upgrade for this port.", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("StarPort upgraded!", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Equals("No more corporations can be formed at this time...", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        const string fighterTollPrefix = "These fighters have collected ";
        const string tollOfferPrefix = "These fighters will let you pass for a toll of ";
        const string tollOfferSuffix = " credits.";
        if (line.StartsWith(tollOfferPrefix, StringComparison.Ordinal) &&
            line.EndsWith(tollOfferSuffix, StringComparison.Ordinal))
        {
            return Magenta + tollOfferPrefix + BrightYellow +
                line[tollOfferPrefix.Length..^tollOfferSuffix.Length] + Magenta + tollOfferSuffix + Reset;
        }

        if (line.Equals("Do you want to pay it? ", StringComparison.Ordinal)) return Wrap(Magenta, line);
        if (line.Equals("You do not have enough credits.", StringComparison.Ordinal))
            return Green + "You do not have enough " + BrightCyan + "credits" + Green + "." + Reset;

        if (FighterTollPaymentRegex().Match(line) is { Success: true } tollPayment)
        {
            return BrightCyan + tollPayment.Groups["name"].Value + Green + " paid the toll of " +
                BrightYellow + tollPayment.Groups["amount"].Value + Green + " " + BrightCyan + "credits" +
                Green + " to your fighters in sector " + BrightYellow + tollPayment.Groups["sector"].Value + Reset;
        }

        const string fighterTollSuffix = " credits toll!";
        if (line.StartsWith(fighterTollPrefix, StringComparison.Ordinal) &&
            line.EndsWith(fighterTollSuffix, StringComparison.Ordinal))
        {
            var amount = line[fighterTollPrefix.Length..^fighterTollSuffix.Length];
            return ClassicGreen +
                fighterTollPrefix +
                BrightYellow +
                amount +
                ClassicGreen +
                " " +
                BrightCyan +
                "credits" +
                ClassicGreen +
                " toll!" +
                Reset;
        }

        if (line.Equals("These fighters have not collected any tolls.", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.Equals("You transfer the credits to your ship.", StringComparison.Ordinal))
        {
            return ClassicGreen +
                "You transfer the " +
                BrightCyan +
                "credits" +
                ClassicGreen +
                " to your ship." +
                Reset;
        }

        if (CombatScannerReportRegex().Match(line) is { Success: true } combatScanner)
        {
            return Green +
                "Combat scanners show enemy shields at " +
                BrightYellow +
                combatScanner.Groups["percent"].Value +
                Green +
                "%" +
                Reset;
        }

        if (EtherProbeRouteRegex().Match(line) is { Success: true } etherProbeRoute)
        {
            return ClassicYellow +
                "Probe entering sector " +
                Bold +
                ": " +
                ClassicCyan +
                etherProbeRoute.Groups["sector"].Value +
                Reset;
        }

        if (line.Equals("Probe Destroyed!", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line.Equals("Probe Self Destructs", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (EtherProbeFighterReportRegex().Match(line) is { Success: true } fighterReport)
        {
            return Green +
                "Your fighters in sector " +
                BrightYellow +
                fighterReport.Groups["sector"].Value +
                Green +
                " destroyed a Sub Space Ether Probe." +
                Reset;
        }

        if (EtherProbeTraceReportRegex().Match(line) is { Success: true } traceReport)
        {
            return Green +
                " They traced it's transmission to " +
                BrightCyan +
                traceReport.Groups["trader"].Value +
                Green +
                "'s I.D. code." +
                Reset;
        }

        if (PsychicProbeResultRegex().IsMatch(line))
        {
            return ColorizePsychicProbeResult(line);
        }

        if (PortTradeRewardRegex().Match(line) is { Success: true } reward)
        {
            return ColorizePortTradeReward(reward);
        }

        if (PortTradeCreditSummaryRegex().Match(line) is { Success: true } creditSummary)
        {
            return ColorizePortTradeCreditSummary(creditSummary);
        }

        if (line.Trim().Equals("The Bad Guys", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.Trim().Equals("The Good Guys", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals("You're not on a team!", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (AlienDefeatOathRegex().IsMatch(line))
        {
            return Wrap(Yellow, line);
        }

        if (line.Equals("Which Listing? ", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.Equals("<List Corporations>", StringComparison.Ordinal) ||
            line.Equals("<Ranking Corporations>", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Contains("T h e   C o r p o r a t e   R e g i s t e r", StringComparison.Ordinal) ||
            line.Contains("R a n k e d     C o r p o r a t i o n s", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.Equals("Corp Number                 Corp Name", StringComparison.Ordinal) ||
            line.Equals("Rank C# Name                              C.E.O.", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("-----------------------------------------------------", StringComparison.Ordinal) ||
            line.Equals("---- -- --------------------------------- --------------------------------", StringComparison.Ordinal))
        {
            return Wrap(BrightBlack, line);
        }

        if (line.StartsWith("        Corporate Experience:", StringComparison.Ordinal) ||
            line.StartsWith("Corp C.E.O.  ->", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.StartsWith("Rank        Title", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (TraderRankThresholdSeparatorRegex().IsMatch(line))
        {
            return Wrap(Green, line);
        }

        if (TraderRankThresholdRowRegex().IsMatch(line))
        {
            return ColorizeTraderRankThresholdRow(line);
        }

        if (SelfDestructPromptRegex().IsMatch(line))
        {
            return BrightBlinkingRed + "ÛÛÛÛÛÛÛÛÛÛ" +
                BrightRed + " ARE YOU SURE CAPTAIN? " +
                BrightYellow + "(Y/N) [N] " + Reset;
        }

        if (line.Equals("Yes", StringComparison.Ordinal) ||
            line.Equals("No", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (NewAccountDeletionNoticeRegex().Match(line) is { Success: true } deletionNotice)
        {
            return ClassicGreen +
                deletionNotice.Groups["prefix"].Value +
                BrightYellow +
                deletionNotice.Groups["days"].Value +
                ClassicGreen +
                deletionNotice.Groups["suffix"].Value +
                Reset;
        }

        if (line.Equals(
                "and your assets will be removed to make room for someone else.",
                StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.Equals(
                "Do you wish to make up a new Alias for your Trader Name,",
                StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (NewAccountBbsNameRegex().Match(line) is { Success: true } bbsName)
        {
            return BrightCyan +
                bbsName.Groups["prefix"].Value +
                BrightYellow +
                bbsName.Groups["name"].Value +
                BrightCyan +
                "?" +
                Reset;
        }

        if (line.Equals("Your ship is being initialized.", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        const string christeningPrefix = "You must now christen your new ";
        if (line.StartsWith(christeningPrefix, StringComparison.Ordinal))
        {
            return BrightCyan +
                christeningPrefix +
                BrightYellow +
                line[christeningPrefix.Length..] +
                Reset;
        }

        if (line.Equals(
                "Choose a name carefully as you will have it for a while!",
                StringComparison.Ordinal) ||
            line.Equals(
                "What do you want to name your ship? (30 letters)",
                StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (NewAccountShipNameConfirmationRegex().Match(line) is { Success: true } shipConfirmation)
        {
            return BrightYellow +
                shipConfirmation.Groups["name"].Value +
                BrightCyan +
                " is what you want? (" +
                BrightYellow +
                "Y/N" +
                BrightCyan +
                ") " +
                Reset;
        }

        if (OnlineAlienMovementRegex().Match(line) is { Success: true } alienMovement)
        {
            return ClassicGreen +
                "The " +
                BrightYellow +
                alienMovement.Groups["race"].Value +
                Green +
                " are on the move!" +
                Reset;
        }

        if (IsComputerSettingsOptionLine(line))
        {
            return ColorizeComputerSettingsOption(line);
        }

        if (line.Equals("Settings command (?=Help) [Q] ", StringComparison.Ordinal))
        {
            return Magenta +
                "Settings command (" +
                BrightYellow +
                "?=Help" +
                Magenta +
                ") [Q] " +
                Reset;
        }

        if (line.Equals("<Your Known Universe>", StringComparison.Ordinal))
        {
            return Wrap(BrightBlueBackground, line);
        }

        if (line.StartsWith("You have explored ", StringComparison.Ordinal) &&
            line.EndsWith("% of the known Universe.", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals(
                "Do you want to list your (E)xplored or (U)nexplored sectors? (E/U) ",
                StringComparison.Ordinal))
        {
            return Green +
                "Do you want to list your (" +
                BrightYellow +
                "E" +
                Green +
                ")xplored or (" +
                BrightYellow +
                "U" +
                Green +
                ")nexplored sectors? (E/U) " +
                Reset;
        }

        if (TryColorizeComputerSettingsLine(line, out var computerSettingsLine))
        {
            return computerSettingsLine;
        }

        const string avoidSectorPrompt = "Which sector do you want to avoid? [0 clears voids] ";
        if (line.Equals(avoidSectorPrompt, StringComparison.Ordinal))
        {
            return BrightCyan +
                "Which sector do you want to avoid? " +
                BrightYellow +
                "[0 clears voids] " +
                Reset;
        }

        if (line.Equals("Do you wish to clear some avoids? (Y/N) [N] ", StringComparison.Ordinal) ||
            line.Equals("Do you wish to clear ALL avoids? (Y/N) [N] ", StringComparison.Ordinal))
        {
            var defaultStart = line.LastIndexOf("[N]", StringComparison.Ordinal);
            return Magenta +
                line[..defaultStart] +
                BrightYellow +
                "[N]" +
                Magenta +
                line[(defaultStart + 3)..] +
                Reset;
        }

        if (line.Equals("Enter the sector you wish to clear  ", StringComparison.Ordinal))
        {
            return Magenta + line[..^1] + BrightYellow + line[^1] + Reset;
        }

        if (line.Equals("Avoided sectors Cleared.", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals("Invalid sector number ", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (AvoidedSectorClearedRegex().Match(line) is { Success: true } clearedSector)
        {
            return BrightCyan +
                clearedSector.Groups["sector"].Value +
                ClassicGreen +
                "  has been cleared and will be used in future plots." +
                Reset;
        }

        if (line.Equals("Self Destruct Aborted...", StringComparison.Ordinal) ||
            line.Equals("Self Destruct Aborted!", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        const string announcementPrompt = "Enter your general announcement now ";
        if (line.Equals(announcementPrompt + "[155 chars]", StringComparison.Ordinal))
        {
            return Magenta + announcementPrompt + BrightYellow + "[155 chars]" + Reset;
        }

        if (line.Equals(
                "--------------------------------------------------------------------------",
                StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("Is this what you want to send universally? ", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.Contains('\u001b', StringComparison.Ordinal))
        {
            return line;
        }

        if (line.StartsWith("Negotiate agreement with which planet ", StringComparison.Ordinal))
        {
            return Magenta +
                "Negotiate agreement with which planet " +
                BrightYellow +
                "<Q to abort>" +
                Magenta +
                " ? " +
                Reset;
        }

        if (GalacticBankPromptRegex().IsMatch(line))
        {
            return Magenta +
                "<" +
                Yellow +
                "Galactic Bank" +
                Magenta +
                "> So, how can I help you Citizen? " +
                BrightYellow +
                "(?) " +
                Magenta +
                "? " +
                Reset;
        }

        if (BankAccountStatusRegex().Match(line) is { Success: true } bankStatus)
        {
            return ClassicGreen +
                bankStatus.Groups["prefix"].Value +
                BrightYellow +
                bankStatus.Groups["amount"].Value +
                ClassicGreen +
                bankStatus.Groups["suffix"].Value +
                Reset;
        }

        if (BankAmountPromptRegex().Match(line) is { Success: true } bankAmountPrompt)
        {
            return Magenta +
                bankAmountPrompt.Groups["prefix"].Value +
                BrightYellow +
                "(" + bankAmountPrompt.Groups["amount"].Value + ")" +
                Magenta +
                bankAmountPrompt.Groups["suffix"].Value +
                Reset;
        }

        if (BankTransactionResultRegex().Match(line) is { Success: true } bankResult)
        {
            return BrightCyan +
                bankResult.Groups["amount"].Value +
                ClassicGreen +
                bankResult.Groups["suffix"].Value +
                Reset;
        }

        if (line is "Who do you want to transfer money to?" or "Who do you want to transfer money to? " ||
            line.Equals("Transfer voided", StringComparison.Ordinal) ||
            line.Equals("The TellBorg stares at you strangely.", StringComparison.Ordinal) ||
            line.Equals("You leave the Galactic Bank.", StringComparison.Ordinal) ||
            line.StartsWith(
                "The Tellborg informs you that the authorities will be warned",
                StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals("INACTIVITY WARNING:", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.Equals("No information available.", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.StartsWith("The Galaxy only has sectors from ", StringComparison.Ordinal))
        {
            return BrightCyan +
                NumberRegex().Replace(
                    line,
                    match => BrightYellow + match.Value + BrightCyan) +
                Reset;
        }

        const string neverVisitedSectorPrefix = "You have never visted sector ";
        if (line.StartsWith(neverVisitedSectorPrefix, StringComparison.Ordinal))
        {
            return ClassicGreen +
                neverVisitedSectorPrefix +
                BrightYellow +
                line[neverVisitedSectorPrefix.Length..] +
                Reset;
        }

        if (line.Equals("I have no information about a port in that sector.", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.StartsWith("This sector (", StringComparison.Ordinal) &&
            line.Contains(") has warps to sector(s) :", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.Equals("That is not an adjacent sector", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals(
            "Launch a Disruptor into which sector? (Q to quit) ",
            StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.Equals(
                "Launch a Photon Missile into which sector? (Q to quit) ",
                StringComparison.Ordinal) ||
            line.Equals("Do you wish to launch one ? ", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.Equals("Select (A)tmospheric control or (S)ector control", StringComparison.Ordinal))
        {
            return Green +
                "Select " +
                Magenta + "(" + BrightYellow + "A" + Magenta + ")" +
                Green + "tmospheric control or " +
                Magenta + "(" + BrightYellow + "S" + Magenta + ")" +
                Green + "ector control" +
                Reset;
        }

        if (line.Equals("Qcannon Control Type : ", StringComparison.Ordinal))
        {
            return Magenta + BrightYellow + "Qcannon" + Magenta + " Control Type : " + Reset;
        }

        if (line.StartsWith("Military Reaction level is currently set to : ", StringComparison.Ordinal))
        {
            return Wrap(Magenta, HighlightNumbers(line, Magenta));
        }

        if (line.StartsWith("The Quasar Cannon ", StringComparison.Ordinal) &&
            line.Contains(" Reaction level is currently set to : ", StringComparison.Ordinal))
        {
            var highlighted = HighlightNumbers(line, Magenta).Replace(
                "Quasar Cannon",
                BrightYellow + "Quasar Cannon" + Magenta,
                StringComparison.Ordinal);
            highlighted = highlighted.Replace(
                "Atmospheric",
                BrightCyan + "Atmospheric" + Magenta,
                StringComparison.Ordinal);
            highlighted = highlighted.Replace(
                "Sector",
                BrightCyan + "Sector" + Magenta,
                StringComparison.Ordinal);
            return Wrap(Magenta, highlighted);
        }

        if (line.Equals("Quasar Cannon dampened.", StringComparison.Ordinal))
        {
            return Green + BrightYellow + "Quasar Cannon" + Green + " dampened." + Reset;
        }

        if (line.Equals("What level do you want (0-100) ? ", StringComparison.Ordinal))
        {
            return Magenta +
                "What level do you want " +
                BrightYellow + "(0-100)" +
                Magenta + " ? " +
                Reset;
        }

        const string photonVictimMarker = " launched a P-Missile in sector ";
        if (line.Contains(photonVictimMarker, StringComparison.Ordinal) &&
            line.EndsWith(" damaging your ship.", StringComparison.Ordinal))
        {
            var markerIndex = line.IndexOf(photonVictimMarker, StringComparison.Ordinal);
            var sectorStart = markerIndex + photonVictimMarker.Length;
            var damageIndex = line.IndexOf(" damaging your ship.", sectorStart, StringComparison.Ordinal);
            return BrightCyan + line[..markerIndex] +
                Green + photonVictimMarker +
                BrightYellow + line[sectorStart..damageIndex] +
                Green + line[damageIndex..] +
                Reset;
        }

        if (line.StartsWith("You have ", StringComparison.Ordinal) &&
            line.EndsWith(" Photon Missiles left.", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.StartsWith("Photon Missile launched into sector ", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.StartsWith("  The Photon Missile Detonation rocks your ship", StringComparison.Ordinal) ||
            line.StartsWith("shields.  Your sensors fail momentarily", StringComparison.Ordinal) ||
            line.Equals("is in effect, make ready to invade!", StringComparison.Ordinal) ||
            line.StartsWith("The Feds do not permit ", StringComparison.Ordinal) ||
            line.Equals("from FedSpace!", StringComparison.Ordinal) ||
            line.Equals("That would be suicide, Captain", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.StartsWith("There were no mines in sector ", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.StartsWith("You destroyed all ", StringComparison.Ordinal) &&
            line.Contains(" of the mines in sector ", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, HighlightNumbers(line, BrightCyan));
        }

        const string barkeepPrefix = "The barkeep eyes you and says: ";
        if (line.StartsWith(barkeepPrefix + "\"It'll be ", StringComparison.Ordinal) &&
            line.EndsWith(" credits, will you pay?\" ", StringComparison.Ordinal))
            return Green + barkeepPrefix + BrightYellow + line[barkeepPrefix.Length..] + Reset;

        if (line.StartsWith('(') && line.EndsWith(" credits/plate, pay it?) ", StringComparison.Ordinal))
            return Wrap(Magenta, line);

        if (line is "Do you still want to post one? " or "Would you like to rebuild now? ")
            return Wrap(Green, line);

        const string genesisWarning = "\u00db\u00db\u00db\u00db WARNING! It is potentially hazardous to place more than";
        if (line == genesisWarning)
        {
            const string block = "\u00db";
            const string flashingWhiteOnRed = "\u001b[0;5;37;41m";
            return BlinkingRedOnWhite + block + flashingWhiteOnRed + block +
                BlinkingRedOnWhite + block + flashingWhiteOnRed + block + Reset + " " +
                BrightBlinkingRed + "WARNING! " + BrightCyan + "It is potentially hazardous to place more than" + Reset;
        }
        const string genesisLimitPrefix = "              ";
        const string genesisLimitSuffix = " planets in one sector.";
        if (line.Length > genesisLimitPrefix.Length + genesisLimitSuffix.Length &&
            line.StartsWith(genesisLimitPrefix, StringComparison.Ordinal) && line.EndsWith(genesisLimitSuffix, StringComparison.Ordinal) &&
            int.TryParse(line.AsSpan(genesisLimitPrefix.Length, line.Length - genesisLimitPrefix.Length - genesisLimitSuffix.Length), out _))
            return BrightCyan + genesisLimitPrefix + "\u001b[0;1;37;44m" +
                line[genesisLimitPrefix.Length..^genesisLimitSuffix.Length] + BrightCyan + genesisLimitSuffix + Reset;

        if (line is "Do you need instructions? (Y/N) " or "Do you want to play a match? (Y/N) " or "Play again? " or
            "Display Menu? " or "Do you want instructions (Y/N) [N]? " or "Confirmed? (Y/N)? " or
            "Do you wish to change it? (Y/N) " or "Do you want to change this setting? (Y/N) " or
            "Do you wish to engage a Cloaking Device? ")
            return Wrap(Magenta, line);

        const string shipInterdictorPrefix = "Your Interdictor generator is now ";
        const string planetInterdictorPrefix = "Your Interdictor Generator is now ";
        if (line is "Your Interdictor generator is now ON" or "Your Interdictor generator is now OFF" or
            "Your Interdictor Generator is now ACTIVE" or "Your Interdictor Generator is now INACTIVE")
        {
            var prefix = line.StartsWith(shipInterdictorPrefix, StringComparison.Ordinal) ? shipInterdictorPrefix : planetInterdictorPrefix;
            return Green + prefix + BrightCyan + line[prefix.Length..] + Reset;
        }

        const string attackControlPrefix = "Your computer can only control ";
        const string attackControlSuffix = " fighters at once in an attack.";
        if (line.StartsWith(attackControlPrefix, StringComparison.Ordinal) && line.EndsWith(attackControlSuffix, StringComparison.Ordinal))
            return BrightCyan + attackControlPrefix + BrightYellow + line[attackControlPrefix.Length..^attackControlSuffix.Length] +
                BrightCyan + attackControlSuffix + Reset;

        if (TriCronPositionRegex().Match(line) is { Success: true } cron)
            return Magenta + "Cron " + BrightYellow + "#" + cron.Groups["index"].Value + Magenta + ", Your hand " +
                string.Concat(cron.Groups["hand"].Value.Select(digit => (digit == '*' ? BrightYellow : BrightRed) + digit)) +
                Green + " (123) ? " + Reset;
        if (line.StartsWith("Round ", StringComparison.Ordinal) && int.TryParse(line.AsSpan(6), out _))
            return Wrap(Yellow, line);
        if (line.StartsWith("The current ante is ", StringComparison.Ordinal) && line.EndsWith(" credits per match.", StringComparison.Ordinal))
            return Wrap(Green, HighlightNumbers(line, Green));

        const string traceOfferPrefix = "\"Would ye pay ";
        const string traceOfferSuffix = " for me to do a trace on em?\" ";
        if (line.StartsWith(traceOfferPrefix, StringComparison.Ordinal) && line.EndsWith(traceOfferSuffix, StringComparison.Ordinal))
            return BrightYellow + traceOfferPrefix + BrightCyan + line[traceOfferPrefix.Length..^traceOfferSuffix.Length] +
                BrightYellow + traceOfferSuffix + Reset;

        if (line.StartsWith("\"Would ye pay me ", StringComparison.Ordinal) && line.EndsWith(" credits for it?\" ", StringComparison.Ordinal) ||
            line.StartsWith("\"The password will cost ya ", StringComparison.Ordinal) && line.EndsWith(", will ye pay?\" ", StringComparison.Ordinal) ||
            line is "\"Is it a particular person you be int'rsted in mate?\" " or "\"Would ye like to know the password to get in?\" ")
            return Wrap(BrightYellow, line);

        if (line.Equals("How much will you offer for a bribe? ", StringComparison.Ordinal))
            return Wrap(Green, line);

        if (line.Equals("> ", StringComparison.Ordinal))
            return BrightYellow + ">" + Yellow + " " + Reset;

        if (line is "Known Alien Races" or
            "Known Galactic Organizations" or
            "Preferred Spacecraft" or
            "Homeworld" or
            "Miscellaneous Spacecraft")
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.StartsWith("Archive Registry #", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, HighlightNumbers(line, ClassicGreen));
        }

        if (line.Equals("This is a rather seedy looking single's bar.", StringComparison.Ordinal) ||
            line.Equals("Are you sure you want to go in there? ", StringComparison.Ordinal) ||
            line.Equals(
                "You feel rather nervous as you enter this rather seedy establishment.",
                StringComparison.Ordinal) ||
            line.StartsWith("But after a few drinks you begin to carouse", StringComparison.Ordinal) ||
            line.StartsWith("sex and you forget about your surroundings.", StringComparison.Ordinal) ||
            line.StartsWith("a few hours later with a nasty headache", StringComparison.Ordinal) ||
            line.StartsWith("on your VidCreditCard is much lower", StringComparison.Ordinal) ||
            line.StartsWith("You wander about the port but find nothing", StringComparison.Ordinal) ||
            line.StartsWith("You do notice some rather rough looking", StringComparison.Ordinal) ||
            line.StartsWith("Maybe its not such a good idea to wander", StringComparison.Ordinal) ||
            line.StartsWith("As you wonder about looking down dark corridors", StringComparison.Ordinal) ||
            line.StartsWith("you.  You spin around to see who is approaching", StringComparison.Ordinal) ||
            line.Equals("dark as you are hit.", StringComparison.Ordinal) ||
            line.Equals(
                "You wake up a few hours later and find most of your money gone.",
                StringComparison.Ordinal) ||
            line.StartsWith("You enter a rusty side door off the main street", StringComparison.Ordinal) ||
            line.StartsWith("Inside are some very large, angry looking guards", StringComparison.Ordinal) ||
            line.StartsWith("\"I'm here to play Russian Roulette\"", StringComparison.Ordinal) ||
            line.StartsWith("the back corner of the room", StringComparison.Ordinal) ||
            line.StartsWith("There is a single .45 caliber revolver", StringComparison.Ordinal) ||
            line.StartsWith("only one round in the 6-shot chamber", StringComparison.Ordinal) ||
            line.Equals("ask you if you want to play.", StringComparison.Ordinal) ||
            line.StartsWith("The man at the table offers you ", StringComparison.Ordinal) ||
            line.StartsWith("You put the gun to your head", StringComparison.Ordinal) ||
            line.StartsWith("You hear a click and nothing else.", StringComparison.Ordinal) ||
            line.Equals("You place the gun back on the table and collect your money.", StringComparison.Ordinal) ||
            line.StartsWith("The man shakes his head.", StringComparison.Ordinal) ||
            line.Equals("He spins the chamber and makes you a new offer:", StringComparison.Ordinal) ||
            line.Equals("\"Pull the trigger again and double your money\"", StringComparison.Ordinal) ||
            line.Equals("You hear nothing else as the world fades to black.", StringComparison.Ordinal) ||
            line.Equals(
                "You try the door, but it is locked, so you head back to the main street.",
                StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.Equals("I'm sorry but the game is full.", StringComparison.Ordinal) ||
            line.Equals("Please leave a message for the Sysop so", StringComparison.Ordinal) ||
            line.Equals("he can save a space for you when one opens up.", StringComparison.Ordinal) ||
            line.Equals(
                "I'm sorry, but the game is in tournament mode and is no longer",
                StringComparison.Ordinal) ||
            line.Equals(
                "accepting new players.  If you have any questions, write",
                StringComparison.Ordinal) ||
            line.Equals("mail to the Sysop.", StringComparison.Ordinal) ||
            line.Equals(
                "Sorry, you have been blown up too many times and are",
                StringComparison.Ordinal) ||
            line.Equals("now out of the tournament!", StringComparison.Ordinal))
        {
            return Wrap(Yellow, line);
        }

        if (line.Equals(
                "I'm sorry, but this is a closed game.  You must request a player account from",
                StringComparison.Ordinal) ||
            line.Equals(
                "the game administrator before joining this game.",
                StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Equals(
                "Access to this game is limited.  Access modes are as follows:",
                StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.Equals("This game allows unlimited multiplayer access.", StringComparison.Ordinal))
        {
            return BrightMagenta +
                "This game allows " +
                BrightYellow +
                "unlimited multiplayer access" +
                BrightMagenta +
                "." +
                Reset;
        }

        if (line.Equals("This game is currently closed.", StringComparison.Ordinal))
        {
            return Magenta +
                "This game is currently " +
                BrightRed +
                "closed" +
                Magenta +
                "." +
                Reset;
        }

        if (line.Equals("Another player is already playing!", StringComparison.Ordinal) ||
            line.Equals(
                "Another corporation is already playing!  Please try back later!",
                StringComparison.Ordinal) ||
            line.Equals("Please try back later!", StringComparison.Ordinal) ||
            line.Equals("You no longer have access to this game!", StringComparison.Ordinal) ||
            line.Equals("This game is now closed!", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (SingleCorporationPlayingRegex().Match(line) is { Success: true } activeCorporation)
        {
            return BrightRed +
                "Corporation " +
                BrightYellow +
                "#" + activeCorporation.Groups["number"].Value +
                ", " + activeCorporation.Groups["name"].Value +
                BrightRed +
                " is already playing!" +
                Reset;
        }

        if (AccessScheduleRowRegex().Match(line) is { Success: true } accessRow)
        {
            return (accessRow.Groups["active"].Success ? BrightBlue : Magenta) +
                accessRow.Groups["active"].Value +
                Magenta +
                accessRow.Groups["prefix"].Value +
                BrightYellow +
                accessRow.Groups["start"].Value +
                Magenta +
                accessRow.Groups["separator"].Value +
                BrightYellow +
                accessRow.Groups["end"].Value +
                Magenta +
                " : " +
                BrightCyan +
                accessRow.Groups["mode"].Value +
                Reset;
        }

        if (AccessCurrentValueRegex().Match(line) is { Success: true } accessValue)
        {
            return Magenta +
                accessValue.Groups["label"].Value +
                (accessValue.Groups["label"].Value == "Current time: " ? BrightYellow : BrightCyan) +
                accessValue.Groups["value"].Value +
                Reset;
        }

        if (AccessTransitionRegex().Match(line) is { Success: true } accessTransition)
        {
            return Magenta +
                accessTransition.Groups["prefix"].Value +
                (accessTransition.Groups["mode"].Success
                    ? BrightCyan + accessTransition.Groups["mode"].Value + Magenta
                    : string.Empty) +
                accessTransition.Groups["middle"].Value +
                BrightYellow +
                accessTransition.Groups["duration"].Value +
                Magenta +
                "." +
                (accessTransition.Groups["boot"].Success
                    ? BrightRed + accessTransition.Groups["boot"].Value
                    : string.Empty) +
                Reset;
        }

        if (AccessModeChangedRegex().Match(line) is { Success: true } accessModeChanged)
        {
            return Magenta +
                accessModeChanged.Groups["prefix"].Value +
                BrightCyan +
                accessModeChanged.Groups["mode"].Value +
                Magenta +
                " mode." +
                Reset;
        }

        if (line.Equals(
            "  Your session will be terminated in Sixty seconds.",
            StringComparison.Ordinal))
        {
            return Cyan +
                "  Your session will be terminated in " +
                BlinkingRed +
                "Sixty " +
                Cyan +
                "seconds." +
                Reset;
        }

        if (line.Equals("Please verify Emergency Liftoff command", StringComparison.Ordinal) ||
            line.Equals("You enter the code into the Citadel computer to start an", StringComparison.Ordinal) ||
            line.Equals("Emergency launch of all ships. (Except yours of course!)", StringComparison.Ordinal) ||
            line.Equals("You watch with a grin as the other ships blast off automatically", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.StartsWith(
                "Are you sure you want to force the other ships to blast off?",
                StringComparison.Ordinal) ||
            line.Equals("Captain's ships Blasting off:", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (EmergencyLiftoffEvictionRegex().Match(line) is { Success: true } eviction)
        {
            return BrightCyan +
                eviction.Groups["captain"].Value +
                Green +
                " just evicted you from this planet." +
                Reset;
        }

        if (DailyLogBannerRegex().IsMatch(line))
        {
            return ColorizeDailyLogBanner(line);
        }

        if (DailyLogDatePromptRegex().Match(line) is { Success: true } dailyLogDatePrompt)
        {
            return Green +
                dailyLogDatePrompt.Groups["prefix"].Value +
                BrightYellow +
                dailyLogDatePrompt.Groups["date"].Value +
                Reset;
        }

        if (line.StartsWith("Use the format MM/DD/YY", StringComparison.Ordinal) ||
            line.StartsWith("Or you may enter any text to search for", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.StartsWith("Input search date :", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.Equals("No log entries today.", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.Equals("The last minute of the daily log is blacked out.", StringComparison.Ordinal) ||
            line.Equals("The last hour of the daily log is blacked out.", StringComparison.Ordinal) ||
            line.Equals("The daily log is disabled.", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Contains("Daily Journal S.D.", StringComparison.Ordinal))
        {
            return BrightBlue + line[..line.IndexOf("Daily Journal", StringComparison.Ordinal)] +
                BrightYellow + "Daily Journal " + BrightCyan +
                line.Substring(line.IndexOf("S.D.", StringComparison.Ordinal), 13) +
                BrightBlue + line[(line.IndexOf("S.D.", StringComparison.Ordinal) + 13)..] + Reset;
        }

        if (line.Contains("End Daily Journal", StringComparison.Ordinal))
        {
            return BrightBlue +
                line[..line.IndexOf("End Daily Journal", StringComparison.Ordinal)] +
                BrightYellow +
                "End Daily Journal " +
                BrightBlue +
                line[(line.IndexOf("End Daily Journal", StringComparison.Ordinal) + "End Daily Journal ".Length)..] +
                Reset;
        }

        if (DailyLogStampRegex().Match(line) is { Success: true } stamp)
        {
            return BrightRed +
                "-- " +
                Magenta +
                stamp.Groups["date"].Value +
                BrightRed +
                " -- " +
                Magenta +
                stamp.Groups["time"].Value +
                BrightRed +
                " --" +
                Reset;
        }

        if (TryColorizeDailyLogEvent(line, out var dailyLogEvent))
        {
            return dailyLogEvent;
        }

        if (line.Equals("Corp Menu", StringComparison.Ordinal))
        {
            return Wrap(BrightBlueBackground, line);
        }

        if (line.Contains("C u r r e n t     C o n t r a c t s", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.StartsWith("   Level   Corp        Trader Name", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.StartsWith("----------- -- ------------------------------", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        foreach (var contractStatus in new[] { "   Yours to claim", "   Already Claimed" })
        {
            if (line.EndsWith(contractStatus, StringComparison.Ordinal))
            {
                return line[..^contractStatus.Length] +
                    ClassicYellow +
                    contractStatus +
                    Reset;
            }
        }

        if (line.StartsWith("You pass through the grimy portal", StringComparison.Ordinal) ||
            line.StartsWith("From the other side of a magnetically sealed door", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals("Your reply :", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line.StartsWith("The magnetic shielding goes down", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.StartsWith("You move over to take a seat next to Kal Durak's desk", StringComparison.Ordinal) ||
            line.StartsWith("the alien searches his computer for info about you.", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.StartsWith("\"Seems you're a total unknown", StringComparison.Ordinal) ||
            line.StartsWith("\"Hardly anyone has ever heard", StringComparison.Ordinal) ||
            line.StartsWith("\"No one has heard of you", StringComparison.Ordinal) ||
            line.StartsWith("\"This won't be too hard", StringComparison.Ordinal) ||
            line.StartsWith("\"You're getting well known", StringComparison.Ordinal) ||
            line.StartsWith("\"This may be hard", StringComparison.Ordinal) ||
            line.StartsWith("\"Hmmm, this is going to be", StringComparison.Ordinal) ||
            line.StartsWith("\"This is going to cost you", StringComparison.Ordinal) ||
            line.StartsWith("\"So whats the point", StringComparison.Ordinal) ||
            line.StartsWith("\"You must be insane", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.StartsWith("\"We can give you a new identity for ", StringComparison.Ordinal))
        {
            return BrightYellow +
                NumberRegex().Replace(
                    line,
                    match => BrightCyan + match.Value + BrightYellow) +
                Reset;
        }

        if (line.Equals("Game Settings", StringComparison.Ordinal) ||
            line.Equals("Game Stats:", StringComparison.Ordinal))
        {
            return Wrap(BrightBlueBackground, line);
        }

        if (GameSettingsSectionLineRegex().IsMatch(line))
        {
            return Wrap(BrightBlue, line);
        }

        if (GameSettingsLineRegex().IsMatch(line))
        {
            return ColorizeGameSettingsLine(line);
        }

        if (GameMenuTitleRegex().IsMatch(line))
        {
            return ColorizeGameMenuTitle(line);
        }

        if (GameMenuOptionRegex().IsMatch(line))
        {
            return ColorizeGameMenuOption(line);
        }

        if (GameModuleLoadingRegex().IsMatch(line))
        {
            return ColorizeGameModuleLoading(line);
        }

        if (WelcomeLineRegex().IsMatch(line))
        {
            return ColorizeWelcomeLine(line);
        }

        if (line.Equals("OpenTW Global Commands", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (GlobalCommandLineRegex().IsMatch(line))
        {
            return ColorizeGlobalCommandLine(line);
        }

        if (line.StartsWith("OpenTW Version ", StringComparison.Ordinal) ||
            line.Equals(" - Win32", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (GameStatusLagLineRegex().IsMatch(line))
        {
            return ColorizeGameStatusLagLine(line);
        }

        if (GlobalPreferenceStatusRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.StartsWith("Show today's log?", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightPromptChoices(line, Green));
        }

        if (NoticeHeadingRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (StandaloneHeadingRegex().IsMatch(line))
        {
            return ColorizeAngleChoiceLine(line, BrightBlueBackground);
        }

        if (TryColorizePortCrimeResult(line, out var portCrimeResult))
        {
            return portCrimeResult;
        }

        if (line.Equals(
                "The port Guards surround you in a flash and the port Administrator is called.",
                StringComparison.Ordinal) ||
            line.StartsWith("He arrives shortly and fines you ", StringComparison.Ordinal) ||
            line.Equals(
                "The port droids remove the holds from your ship and send you fleeing.",
                StringComparison.Ordinal) ||
            line.StartsWith("For getting caught your alignment went down by ", StringComparison.Ordinal) ||
            line.StartsWith("and you LOSE ", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, HighlightNumbers(line, ClassicGreen));
        }

        if (line.Equals(
            "audacity. \"Don't let me find you around here again\", he spits.",
            StringComparison.Ordinal))
        {
            return ClassicGreen +
                "audacity. " +
                BrightYellow +
                "\"Don't let me find you around here again\"" +
                ClassicGreen +
                ", he spits." +
                Reset;
        }

        if (line.Equals(
            "(You suddenly remember that you were caught stealing here before)",
            StringComparison.Ordinal))
        {
            return ClassicGreen +
                "(" +
                ClassicYellow +
                "You suddenly remember that you were caught stealing here before" +
                ClassicGreen +
                ")" +
                Reset;
        }

        if (PortAssaultReadyRegex().IsMatch(line) ||
            line.Equals("Now scanning defensive structure and armament of port", StringComparison.Ordinal) ||
            PortAttackWarningRegex().IsMatch(line) ||
            line.Equals("You destroyed the Star Port!", StringComparison.Ordinal) ||
            line.Equals("The laser blasts rock your ship!", StringComparison.Ordinal) ||
            line.Equals("Photon Missile Blast!", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line.Equals("Attacks on Federation ports are prohibited!", StringComparison.Ordinal))
        {
            return BrightRed +
                "Attacks on " +
                BrightYellow +
                "Federation" +
                BrightRed +
                " ports are prohibited!" +
                Reset;
        }

        if (line.Equals("Incoming Transmission from Federation HQ...", StringComparison.Ordinal))
        {
            return ClassicGray +
                "Incoming Transmission from " +
                BrightYellow +
                "Federation" +
                ClassicGray +
                " HQ..." +
                Reset;
        }

        if (line.Equals(
                "\"You have betrayed your Federal Commission!  Return that vessel to\"",
                StringComparison.Ordinal) ||
            line.Equals(
                "\"You are not commissioned to captain that ship!  Return that FedShip to\"",
                StringComparison.Ordinal) ||
            line.Equals("\"the StarDock or face the consequences!\"", StringComparison.Ordinal) ||
            line.Equals("\"You have been demoted and your ship is forfeit\"", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Equals(
                "You are quietly escorted from the bridge and placed into an escape pod.",
                StringComparison.Ordinal))
        {
            return Wrap(ClassicGray, line);
        }

        if (line.StartsWith("OH NO! THE ", StringComparison.Ordinal) &&
            line.EndsWith(" IS FIRING ON US!", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.Equals("Captain, you do realize what this will mean?", StringComparison.Ordinal) ||
            line.Equals("Hostilities against the Federation will NOT be tolerated!", StringComparison.Ordinal) ||
            line.Equals("Your ship is forfeit.", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Equals("The battle begins...", StringComparison.Ordinal) ||
            line.Equals("All Systems Down! Fighters inactive!", StringComparison.Ordinal) ||
            line.Equals("Incoming Combined Fighter and Ion Cannon attack.", StringComparison.Ordinal) ||
            line.StartsWith("Perhaps you need some shore leave Captain.", StringComparison.Ordinal) ||
            line.StartsWith("already been destroyed...", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (PortDefenseRatingRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (PortDefenseDescriptionRegex().Match(line) is { Success: true } defenseDescription)
        {
            return Magenta +
                defenseDescription.Groups["description"].Value +
                BrightYellow +
                defenseDescription.Groups["separator"].Value +
                Magenta +
                defenseDescription.Groups["armament"].Value +
                Reset;
        }

        if (PortAttackStatusRegex().Match(line) is { Success: true } attackStatus)
        {
            return Magenta +
                "You have " +
                BrightYellow +
                attackStatus.Groups["fighters"].Value +
                Magenta +
                " fighters and " +
                BrightYellow +
                attackStatus.Groups["shields"].Value +
                Magenta +
                " shields left." +
                Reset;
        }

        if (IncomingPortBarrageRegex().Match(line) is { Success: true } portBarrage)
        {
            return BrightBlinkingRed +
                "Incoming laser barrage from " +
                Reset +
                BrightYellow +
                portBarrage.Groups["port"].Value +
                Reset;
        }

        if (PortAttackProgressRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.Equals("OH NO!  THE PORT IS FIRING ON US!", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.StartsWith("Hmmm, are you confused Captain?", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.StartsWith("The Sergeant ", StringComparison.Ordinal) ||
            line.StartsWith("You need an alignment of at least ", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.Equals("\"Try to not break any laws and defeat more villains!\"", StringComparison.Ordinal) ||
            line.Equals("\"You're going to have to work harder if you want to be commissioned!\"", StringComparison.Ordinal) ||
            line.Equals("\"You're definately improving now!\"", StringComparison.Ordinal) ||
            line.Equals("\"You still have a ways to go!\"", StringComparison.Ordinal) ||
            line.Equals("\"You're getting very close though, keep up the good work!\"", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.StartsWith("So, you want to claim a reward eh?", StringComparison.Ordinal))
            return Wrap(Green, line);

        if ((line.StartsWith("How much reward do you want to offer? (You have ", StringComparison.Ordinal) ||
            line.StartsWith("How much do you want to offer? (You have ", StringComparison.Ordinal)) &&
            line.EndsWith(") ", StringComparison.Ordinal))
        {
            var balance = line.IndexOf('(');
            return Magenta + line[..balance] + BrightYellow + line[balance..] + Reset;
        }

        if (line.Equals("\"Sorry Citizen, you do not have that many credits!\"", StringComparison.Ordinal))
            return Wrap(BrightYellow, line);

        if (line.StartsWith("Well, I guess you're right!", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.StartsWith("\"Good choice, ", StringComparison.Ordinal) ||
            line.StartsWith("\"Sorry Citizen, ", StringComparison.Ordinal) ||
            line.Equals("\"Hey you bum!  Ya ain't got the dough!\"", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Equals("You think twice about that, they might recognize you!", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals("Displaying the entire history.", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("You have explored the following sectors:", StringComparison.Ordinal) ||
            line.Equals("You have NOT explored the following sectors:", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (KnownUniverseSectorRowRegex().IsMatch(line))
        {
            return Wrap(BrightYellow, line);
        }

        if (AvailableShipScanTitleRegex().IsMatch(line))
        {
            return ColorizeAvailableShipScanTitle(line);
        }

        if (TransporterPowerLineRegex().IsMatch(line))
        {
            return ColorizePlanetPowerLine(line);
        }

        if (BlueHeadingLineRegex().IsMatch(line))
        {
            return Wrap(BrightBlueBackground, line);
        }

        if (CitadelLockedTraderRowRegex().Match(line) is { Success: true } lockedTrader)
        {
            return Green +
                lockedTrader.Groups["prefix"].Value +
                BrightBlinkingRed +
                "L" +
                Green +
                lockedTrader.Groups["suffix"].Value +
                Reset;
        }

        if (line.Equals(
                "L means you are locked out of that Ship and cannot use it.",
                StringComparison.Ordinal))
        {
            return BrightBlinkingRed + "L" + Green + line[1..] + Reset;
        }

        if (line is
            "You bring your ship into approach for the Federation StarDock." or
            "This has to be the single, largest man-made object you've ever seen.  It" or
            "continues on for miles and contains the factories for all of the major" or
            "brands of Space-going craft.  Since the materials wars of 1998 on Earth, all" or
            "ship builders relocated here.  You've heard many strange stories about the" or
            "people and places here, but you haven't found many of either, yet." or
            "You lose sight of the boundless reaches of space as your craft descends" or
            "amongst the giant buildings onto a landing pad.")
        {
            return Wrap(BrightCyan, line);
        }

        if (line.StartsWith("\"All systems secured, welcome to ", StringComparison.Ordinal) ||
            line.Equals("intercom.", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Equals("Collision Damage! Asteroids/Debris!", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (PlanetCombatHeadingRegex().IsMatch(line))
        {
            return Wrap(
                line.Equals("Fighter Attack!", StringComparison.Ordinal)
                    ? BrightBlinkingRed
                    : ClassicGreen,
                line);
        }

        if (line.Equals("The Fighters aren't attacking!", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (PlanetCombatPhaseRegex().IsMatch(line))
        {
            var color = line switch
            {
                "Landing sequence engaged..." => BrightBlinkingRed,
                "Scanning for Defensive forces on planet surface." => BrightRed,
                "Fighters standing down, landing site cleared for your approach." => BrightCyan,
                _ => ClassicGreen
            };
            return Wrap(color, line);
        }

        if (PlanetCombatWarningRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (PlanetCombatDamageRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (PlanetCombatClearRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (RelativeDensityHeadingRegex().IsMatch(line))
        {
            return Wrap(Yellow, line);
        }

        if (line.Equals("(Upgrade StarPort)", StringComparison.Ordinal))
        {
            return Wrap(BrightBlueBackground, line);
        }

        if (BoxLineRegex().IsMatch(line))
        {
            return ColorizeBoxLine(line);
        }

        if (line.Length >= 2 &&
            line[0] is 'º' or '║' &&
            line[^1] is 'º' or '║')
        {
            return ColorizeBoxLine(line);
        }

        if (ShipSpecTitleRegex().IsMatch(line))
        {
            return ColorizeShipSpecTitle(line, shipNameMarkupResolver);
        }

        if (CenteredShipClassTitleRegex().IsMatch(line) ||
            line.StartsWith("          ", StringComparison.Ordinal) &&
            line.EndsWith("          ", StringComparison.Ordinal) &&
            !string.IsNullOrEmpty(shipNameMarkupResolver?.Invoke(line.Trim())))
        {
            return ColorizeCenteredShipClassTitle(line, shipNameMarkupResolver);
        }

        if (PlanetSpecTitleRegex().IsMatch(line))
        {
            return ColorizePlanetSpecTitle(line, planetNameMarkupResolver);
        }

        if (PlanetSpecProductLineRegex().IsMatch(line))
        {
            var slash = line.IndexOf(" / ", StringComparison.Ordinal);
            var values = slash < 0 ? line : line[..slash];
            return BrightWhite + PlanetSpecProductValueRegex().Replace(values,
                match => BrightCyan + match.Value + BrightWhite) + (slash < 0 ? "" : line[slash..]) + Reset;
        }

        if (PlanetSpecCitadelDaysRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (ShipSpecRestrictionLineRegex().IsMatch(line) ||
            ShipSpecCapabilityLineRegex().IsMatch(line) ||
            ShipSpecMetricLineRegex().IsMatch(line))
        {
            return ColorizeLabelValueLine(line);
        }

        if (line.StartsWith("Command [TL=", StringComparison.Ordinal) ||
            line.StartsWith("Computer command [TL=", StringComparison.Ordinal) ||
            line.StartsWith("Corporate command [TL=", StringComparison.Ordinal))
        {
            return ColorizeTimedPrompt(line, Magenta);
        }

        if (SubspaceRadioPromptRegex().IsMatch(line) ||
            FederationCommPromptRegex().IsMatch(line))
        {
            return ColorizeCommOpenPrompt(line);
        }

        if (SubspaceSentRegex().IsMatch(line))
        {
            return ColorizeSubspaceSent(line);
        }

        if (line.StartsWith("<DANGER> Are you sure you want to do this?", StringComparison.Ordinal))
        {
            return ColorizeAtomicDetonatorPrompt(line);
        }

        if (line.Equals(
                "ÛÛÛÛÛÛ SAFETY OVERRIDE ENGAGED!  Attempt to attack Corporation",
                StringComparison.Ordinal))
        {
            return
                BrightBlinkingRed + "ÛÛÛÛÛÛ" +
                BrightRed + " SAFETY OVERRIDE ENGAGED!  " +
                BrightCyan + "Attempt to attack Corporation" +
                Reset;
        }

        if (line.Equals(
                "ship detected. Fighters standing down and returning to formation.",
                StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (AnsweredPromptRegex().IsMatch(line))
        {
            return ColorizeAnsweredPrompt(line);
        }

        if (line.Equals("What Class of port do you want to build? (1-8, H for Help, Q to Quit) [?] ",
                StringComparison.Ordinal))
        {
            return Magenta + "What Class of port do you want to build? " + BrightYellow +
                "(1-8, H for Help, Q to Quit)" + Magenta + " [?] " + Reset;
        }

        if (StarportUpgradeCostLineRegex().IsMatch(line))
        {
            return ColorizeStarportUpgradeCostLine(line);
        }

        if (StarportUpgradeQuantityPromptRegex().IsMatch(line))
        {
            return ColorizeStarportUpgradeQuantityPrompt(line);
        }

        if (StarportUpgradeRewardRegex().IsMatch(line) ||
            StarportUpgradeAlignmentRegex().IsMatch(line))
        {
            return Wrap(ClassicGreen, HighlightNumbers(line, ClassicGreen));
        }

        if (line.Equals("Who do you want to send a message to? ", StringComparison.Ordinal) ||
            line.Equals("Establishing connection with Galactic M.A.I.L. Server.", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("Which Trader ? (Full or Partial Name) - ", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (line is "Do you wish to tow a manned ship? (Y/N) " or
            "Choose which ship to tow (Q=Quit) " or
            "Choose which ship to beam to (Q=Quit) " or
            "Who do you want to tow? " or "Which ship do you want to tow? ")
        {
            return Wrap(Magenta, line);
        }

        if (line == "Details on which ship [Q] : ")
        {
            return Magenta + "Details on which ship [" + BrightYellow + "Q" + Magenta + "] : " + Reset;
        }

        if (line.StartsWith("Do you mean ", StringComparison.Ordinal) &&
            line.EndsWith("? ", StringComparison.Ordinal))
        {
            return Green +
                "Do you mean " +
                BrightYellow +
                line["Do you mean ".Length..^2] +
                Green +
                "? " +
                Reset;
        }

        if (line.Equals("Unknown Trader!", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.Equals("You'll need to select a radio channel first.", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals(
                "The crew is disturbed by your incoherent mumbling.  Perhaps you",
                StringComparison.Ordinal) ||
            line.Equals(
                "should continue this conversation in your ready-room.",
                StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (CommInputInstructionsRegex().IsMatch(line))
        {
            return ColorizeCommInputInstructions(line);
        }

        if (CommStatusRegex().IsMatch(line))
        {
            return ColorizeCommStatus(line);
        }

        if (SubspaceEchoRegex().IsMatch(line))
        {
            return ColorizeSubspaceEcho(line);
        }

        if (CommunicationInputEchoRegex().IsMatch(line))
        {
            return ColorizeCommunicationInputEcho(line);
        }

        if (IncomingRadioLineRegex().IsMatch(line))
        {
            return ColorizeIncomingRadioLine(line);
        }

        if (PrefixedSectorLineRegex().IsMatch(line))
        {
            return ColorizePrefixedSectorLine(line);
        }

        if (NavPointPortLineRegex().IsMatch(line))
        {
            return ColorizeNavPointPortLine(line);
        }

        if (line.StartsWith("    Planets : ", StringComparison.Ordinal))
        {
            return "    " +
                ClassicMagenta +
                "Planets " +
                BrightYellow +
                ":" +
                BrightCyan +
                ColorizePlanetSectorValue(line[13..]);
        }

        if (NavPointPlanetContinuationRegex().IsMatch(line))
        {
            return "    " + ColorizePlanetContinuationLine(line[4..]);
        }

        if (line.Equals(" * Current Sector", StringComparison.Ordinal))
        {
            return " " + BrightRed + "* Current Sector" + Reset;
        }

        if (line.Equals("NavPoint not currently set.", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.StartsWith("Choose NavPoint (?=Help) [Q] :", StringComparison.Ordinal))
        {
            return Magenta +
                "Choose NavPoint (" +
                BrightYellow +
                "?=Help" +
                Magenta +
                ") [" +
                BrightYellow +
                "Q" +
                Magenta +
                "] :" +
                line["Choose NavPoint (?=Help) [Q] :".Length..] +
                Reset;
        }

        if (ReceivedMessageHeaderRegex().IsMatch(line))
        {
            return ColorizeReceivedMessageHeader(line);
        }

        if (QuotedMessageLineRegex().IsMatch(line))
        {
            return ColorizeQuotedMessageLine(line);
        }

        if (line.StartsWith("Planet command ", StringComparison.Ordinal) ||
            line.StartsWith("Citadel command ", StringComparison.Ordinal))
        {
            var prefix = line.StartsWith("Planet command ", StringComparison.Ordinal)
                ? "Planet command "
                : "Citadel command ";
            var suffix = line[prefix.Length..];
            var helpEnd = suffix.IndexOf(')');
            var highlightEnd = helpEnd + 1;
            if (prefix == "Planet command " &&
                highlightEnd < suffix.Length &&
                suffix[highlightEnd] == ' ')
            {
                highlightEnd++;
            }
            return Magenta +
                prefix +
                BrightYellow +
                suffix[..highlightEnd] +
                Magenta +
                suffix[highlightEnd..] +
                Reset;
        }

        if (PlanetaryTransporterDestinationPromptRegex().IsMatch(line))
        {
            return ColorizePlanetaryTransporterDestinationPrompt(line);
        }

        if (line.StartsWith("This transporter has a range of ", StringComparison.Ordinal) &&
            line.EndsWith(" hops.", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, NumberRegex().Replace(line,
                match => BrightBlueBackground + match.Value + ClassicGreen));
        }

        if (PortMenuChoiceLineRegex().IsMatch(line))
        {
            return ColorizePortMenuChoiceLine(line);
        }

        const string archiveMenu = "<Libram Universitatus>";
        if (line.StartsWith(archiveMenu + " Select ", StringComparison.Ordinal) &&
            line.EndsWith(" (?=List) ? ", StringComparison.Ordinal))
        {
            var choiceStart = line.Length - " (?=List) ? ".Length;
            return Magenta + "<" + Yellow + "Libram Universitatus" + Magenta +
                line[(archiveMenu.Length - 1)..choiceStart] + BrightYellow + " (?=List) " +
                Magenta + "? " + Reset;
        }

        if (MenuPromptRegex().IsMatch(line))
        {
            return ColorizeMenuPrompt(line);
        }

        if (line.StartsWith("Sector  : ", StringComparison.Ordinal))
        {
            return ColorizeSectorLine(line);
        }

        if (AutoWarpingLineRegex().IsMatch(line))
        {
            return ColorizeAutoWarpingLine(line);
        }

        if (AutopilotArrivalLineRegex().IsMatch(line))
        {
            return ColorizeAutopilotArrivalLine(line);
        }

        if (line.StartsWith("Stop in this sector ", StringComparison.Ordinal))
        {
            return ColorizeAutopilotStopPrompt(line);
        }

        if (line.StartsWith("Engage Express mode? ", StringComparison.Ordinal))
        {
            return Magenta +
                "Engage Express mode? " +
                BrightYellow +
                "(Y/N) " +
                Green +
                "[N]" + line["Engage Express mode? (Y/N) [N]".Length..] +
                Reset;
        }

        if (line.StartsWith("Shutdown Autopilot and stay here? ", StringComparison.Ordinal))
        {
            return Magenta +
                "Shutdown Autopilot and stay here? " +
                BrightYellow +
                "(Y/N) " +
                Green +
                "[N]" + line["Shutdown Autopilot and stay here? (Y/N) [N]".Length..] +
                Reset;
        }

        if (BlindTransWarpWarningRegex().IsMatch(line))
        {
            return ColorizeBlindTransWarpWarning(line);
        }

        if (line.Equals("A fitting fate for you, coward: you didn't escape!", StringComparison.Ordinal) ||
            line.Equals("...this time...", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line.Equals("What incredible luck! You escaped!", StringComparison.Ordinal) ||
            line.Equals("The oncoming horde is fast & powerful, but your ship armor held...", StringComparison.Ordinal) ||
            line.Equals("Your fighters make a valiant attempt to stall the oncoming horde.", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (HostileFighterRetreatCountRegex().Match(line) is { Success: true } retreatCount)
        {
            return ClassicGreen +
                "You have " +
                BrightYellow +
                retreatCount.Groups["amount"].Value +
                ClassicGreen +
                " fighter(s) left." +
                Reset;
        }

        if (line.Equals("-=-=-=- TransWarp Drive Engaged! -=-=-=-", StringComparison.Ordinal))
        {
            return BrightCyan + "-" + ClassicYellow + "=" + ClassicCyan + "-" +
                ClassicYellow + "=" + ClassicCyan + "-" + ClassicYellow + "=" +
                ClassicCyan + "- " + ClassicRed + "TransWarp Drive Engaged! " +
                ClassicCyan + "-" + ClassicYellow + "=" + ClassicCyan + "-" +
                ClassicYellow + "=" + ClassicCyan + "-" + ClassicYellow + "=" +
                ClassicCyan + "-" + Reset;
        }

        if (line.Equals("YOUR SHIP MATERIALIZED IN A SOLID MASS!", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line.Equals("For losing this ship, ", StringComparison.Ordinal) ||
            line.Equals("Your trusty Escape Pod is functioning normally.", StringComparison.Ordinal) ||
            line.Equals("You barely make it into your trusty escape pod.", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (BlindTransWarpExperienceLossRegex().Match(line) is { Success: true } blindLoss)
        {
            return ClassicGreen +
                blindLoss.Groups["prefix"].Value +
                BrightYellow +
                blindLoss.Groups["amount"].Value +
                ClassicGreen +
                " experience point(s)." +
                Reset;
        }

        if (BlindTransWarpDestroyedShipRegex().Match(line) is { Success: true } destroyedShip)
        {
            return ClassicGreen +
                "Your " +
                BrightCyan +
                destroyedShip.Groups["ship"].Value +
                ClassicGreen +
                " has been destroyed!" +
                Reset;
        }

        if (BlindTransWarpAvoidedSectorRegex().Match(line) is { Success: true } avoidedSector)
        {
            return ClassicGreen +
                "Sector " +
                BrightYellow +
                avoidedSector.Groups["sector"].Value +
                ClassicGreen +
                " will now be avoided in future navigation calculations." +
                Reset;
        }

        if (line.Equals("-=- Danger Warning Overridden -=-", StringComparison.Ordinal))
        {
            return BrightRed + "-" + BrightYellow + "=" + BrightRed +
                "- Danger Warning Overridden -" + BrightYellow + "=" + BrightRed + "-" + Reset;
        }

        if (line.Equals(
                "An Interdictor Generator in this sector holds you fast!",
                StringComparison.Ordinal))
        {
            return ClassicGreen +
                "An " +
                BrightCyan +
                "Interdictor Generator" +
                ClassicGreen +
                " in this sector holds you fast!" +
                Reset;
        }

        if (line.Equals("\"You don't have the credits!\"", StringComparison.Ordinal))
        {
            return ClassicGreen +
                "\"You don't have the " +
                BrightCyan +
                "credits" +
                ClassicGreen +
                "!\"" +
                Reset;
        }

        if (line.StartsWith("Warps to Sector(s) : ", StringComparison.Ordinal))
        {
            return ColorizeWarpLine(line);
        }

        if (PlanetContinuationLineRegex().IsMatch(line))
        {
            return ColorizePlanetContinuationLine(line);
        }

        if (MineContinuationLineRegex().IsMatch(line))
        {
            return ColorizeMineContinuationLine(line);
        }

        if (AlienSectorContinuationRegex().IsMatch(line))
        {
            return ColorizeAlienSectorContinuation(line, shipNameMarkupResolver);
        }

        if (line.StartsWith("          ", StringComparison.Ordinal) &&
            (line.Contains(", w/ ", StringComparison.Ordinal) ||
             line.Contains("[Owned by]", StringComparison.Ordinal)))
        {
            return Reset + "          " + ColorizeSectorOccupantValue(line[10..], false);
        }

        if (WarpingLineRegex().IsMatch(line))
        {
            return ColorizeWarpingLine(line);
        }

        if (ShortestPathLineRegex().IsMatch(line))
        {
            return ColorizeShortestPathLine(line);
        }

        if (line.StartsWith("Computing shortest path...", StringComparison.Ordinal))
        {
            const string prefix = "Computing shortest path...";
            return BrightBlinkingBlue + prefix + BrightBlue + line[prefix.Length..] + Reset;
        }

        if (line.TrimEnd().Equals("Computed.", StringComparison.Ordinal))
        {
            return Wrap(BrightBlue, line);
        }

        if (line.Equals("Do you want to engage the TransWarp drive? ", StringComparison.Ordinal))
        {
            return Green + "Do you want to engage the " + BrightCyan + "TransWarp " +
                Green + "drive? " + Reset;
        }

        if (line.Equals("All Systems Ready, shall we engage? ", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (CourseStartQuestionRegex().Match(line) is { Success: true } courseStart)
        {
            return Magenta + "What is the starting sector " + BrightCyan + "[" + courseStart.Groups["sector"].Value +
                "] " + Magenta + "?" + BrightYellow + " " + Reset;
        }

        if (line == "What is the destination sector? ")
        {
            return Magenta + "What is the destination sector?" + BrightYellow + " " + Reset;
        }

        if (PortReportQuestionRegex().Match(line) is { Success: true } reportQuestion)
        {
            return Magenta + "What sector is the port in? " + BrightYellow + "[" + reportQuestion.Groups["sector"].Value + "] " + Reset;
        }

        if (InterSectorQuestionRegex().Match(line) is { Success: true } interSector)
            return Magenta + "What sector do you wish to examine? [" + BrightYellow + interSector.Groups["sector"].Value +
                Magenta + "]" + BrightYellow + " " + Reset;

        if (line.Equals("Do you want to make this jump blind? ", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("Engage the Autopilot? (Y/N/Single step/Express) [Y] ", StringComparison.Ordinal))
        {
            return Magenta + "Engage the Autopilot? " + BrightYellow +
                "(Y/N/Single step/Express)" + Magenta + " [Y] " + Reset;
        }

        if (ShipboardCombatNotificationRegex().IsMatch(line))
        {
            return ColorizeShipboardCombatNotification(line);
        }

        if (ShipboardInterdictorNotificationRegex().IsMatch(line))
        {
            return ColorizeShipboardInterdictorNotification(line);
        }

        if (TowObserverMovementNotificationRegex().IsMatch(line))
        {
            return ColorizeTowObserverMovementNotification(line);
        }

        if (CloakedTowObserverMovementNotificationRegex().IsMatch(line))
        {
            return ColorizeCloakedTowObserverMovementNotification(line);
        }

        if (NamedSectorLaunchNotificationRegex().IsMatch(line))
        {
            return ColorizeNamedSectorLaunchNotification(line);
        }

        if (PhotonSectorNotificationRegex().IsMatch(line))
        {
            return ColorizePhotonSectorNotification(line);
        }

        if (EtherProbeSectorNotificationRegex().IsMatch(line))
        {
            return ColorizeEtherProbeSectorNotification(line);
        }

        if (PortExplosionNotificationRegex().IsMatch(line))
        {
            return ColorizePortExplosionNotification(line);
        }

        if (AlienMovementNotificationRegex().IsMatch(line))
        {
            return ColorizeAlienMovementNotification(line);
        }

        if (AlienAttackActivityRegex().IsMatch(line))
        {
            return ColorizeAlienAttackActivity(line);
        }

        if (AlienResourceActivityRegex().IsMatch(line))
        {
            return ColorizeAlienResourceActivity(line);
        }

        if (AlienDestructionActivityRegex().IsMatch(line))
        {
            return ColorizeAlienDestructionActivity(line);
        }

        if (TowedShipMovementNotificationRegex().IsMatch(line))
        {
            return ColorizeTowedShipMovementNotification(line);
        }

        if (line.Equals("Scanners detect a wormhole opening in this sector!", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (TransWarpDepartureNotificationRegex().IsMatch(line))
        {
            return ColorizeTransWarpDepartureNotification(line);
        }

        if (PlanetaryTransWarpNotificationRegex().IsMatch(line))
        {
            return ColorizePlanetaryTransWarpNotification(line);
        }

        if (PlanetaryAtomicReactionNotificationRegex().IsMatch(line))
        {
            var match = PlanetaryAtomicReactionNotificationRegex().Match(line);
            return BrightCyan +
                match.Groups["planet"].Value +
                BrightYellow +
                " was just engulfed in a massive " +
                BrightCyan +
                "atomic reaction" +
                BrightYellow +
                "!" +
                Reset;
        }

        if (PlanetaryRubbleNotificationRegex().IsMatch(line))
        {
            var match = PlanetaryRubbleNotificationRegex().Match(line);
            return BrightCyan +
                match.Groups["name"].Value +
                BrightYellow +
                " appears from the planetary rubble." +
                Reset;
        }

        if (line.Equals("You are no longer locked in tow.", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (NamedTowReleaseNotificationRegex().IsMatch(line))
        {
            var match = NamedTowReleaseNotificationRegex().Match(line);
            return BrightCyan +
                match.Groups["name"].Value +
                "  " +
                Green +
                "is no longer locked in tow." +
                Reset;
        }

        if (MailArrivalNotificationRegex().IsMatch(line))
        {
            var match = MailArrivalNotificationRegex().Match(line);
            return Green +
                "You have " +
                match.Groups["kind"].Value +
                " from " +
                BrightCyan +
                match.Groups["sender"].Value +
                Green +
                "." +
                Reset;
        }

        if (AutoFleeCleanupNotificationRegex().IsMatch(line))
        {
            return line.StartsWith("Your Interdictor Generator", StringComparison.Ordinal)
                ? Green +
                    "Your " +
                    BrightCyan +
                    "Interdictor Generator" +
                    Green +
                    " is powered down as you flee." +
                    Reset
                : Wrap(Green, line);
        }

        if (line.Equals(
                "Tractor Beam disengaged for TransWarp, no longer towing.",
                StringComparison.Ordinal))
        {
            return Green +
                "Tractor Beam disengaged for " +
                BrightCyan +
                "TransWarp" +
                Green +
                ", no longer towing." +
                Reset;
        }

        if (line.Equals(
                "Locator beam lost.  Warp lock integrity has failed!",
                StringComparison.Ordinal))
        {
            return BrightRed +
                "Locator beam lost.  " +
                BrightCyan +
                "Warp" +
                BrightRed +
                " lock integrity has failed!" +
                Reset;
        }

        if (line.Equals(
                "Locator beam lost.  Warp lock integrity is decaying!",
                StringComparison.Ordinal))
        {
            return BrightRed +
                "Locator beam lost.  " +
                BrightCyan +
                "Warp" +
                BrightRed +
                " lock integrity is decaying!" +
                Reset;
        }

        if (line.Equals(
                "Warp lock has decayed.  Unable to complete TransWarp.",
                StringComparison.Ordinal))
        {
            return Green +
                BrightCyan +
                "Warp" +
                Green +
                " lock has decayed.  Unable to complete " +
                BrightCyan +
                "TransWarp" +
                Green +
                "." +
                Reset;
        }

        if (line.Equals(
                "Two planets in this sector just collided!",
                StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (TransWarpArrivalNotificationRegex().IsMatch(line))
        {
            return ColorizeTransWarpArrivalNotification(line);
        }

        if (SectorOccupancyNotificationRegex().IsMatch(line))
        {
            return ColorizeSectorOccupancyNotification(line);
        }

        if (PlanetaryQCannonAlertRegex().IsMatch(line))
        {
            return ColorizePlanetaryQCannonAlert(line);
        }

        if (PlanetaryDefenseKillAlertRegex().IsMatch(line))
        {
            return ColorizePlanetaryDefenseKillAlert(line);
        }

        if (PlanetaryDefenseAlertRegex().IsMatch(line))
        {
            return ColorizePlanetaryDefenseAlert(line);
        }

        if (PlanetaryCaptureAlertRegex().IsMatch(line))
        {
            return ColorizePlanetaryCaptureAlert(line);
        }

        if (CombatRetreatOutcomeRegex().IsMatch(line))
        {
            return Wrap(Green, line);
        }

        if (CombatResultLineRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (FighterAlertRegex().IsMatch(line))
        {
            return ColorizeFighterAlert(line, shipNameMarkupResolver);
        }

        if (FighterAttackingAlertRegex().IsMatch(line))
        {
            return ColorizeFighterAttackingAlert(line);
        }

        if (FighterRetreatedAlertRegex().IsMatch(line))
        {
            return ColorizeFighterRetreatedAlert(line);
        }

        if (FighterDestroyedAlertRegex().IsMatch(line))
        {
            return ColorizeFighterDestroyedAlert(line);
        }

        if (FighterAttackLossAlertRegex().IsMatch(line))
        {
            return ColorizeFighterAttackLossAlert(line);
        }

        if (MineDamageAlertRegex().IsMatch(line))
        {
            return ColorizeMineDamageAlert(line);
        }

        if (FederationDestroyedAlertRegex().IsMatch(line))
        {
            return ColorizeFederationDestroyedAlert(line);
        }

        if (FederationQuasarDestroyedAlertRegex().IsMatch(line))
        {
            return ColorizeFederationQuasarDestroyedAlert(line);
        }

        if (FederationTowAlertRegex().IsMatch(line))
        {
            return ColorizeFederationTowAlert(line);
        }

        if (FederationRepossessionAlertRegex().IsMatch(line))
        {
            return ColorizeFederationRepossessionAlert(line);
        }

        if (MixedCorporationExternAlertRegex().IsMatch(line))
        {
            return ColorizeMixedCorporationExternAlert(line);
        }

        if (line == "Ok!  You're off the Corp...")
        {
            return Wrap(BrightCyan, line);
        }

        if (line is "Shipboard computers revert the fighters here to your control." or
            "Your Corporate fighters (outside this sector) turn rogue!")
        {
            return Wrap(Green, line);
        }

        if (line is "DO NOT deploy fighters on the major Space Lanes!" or
            "DO NOT deploy mines on the major Space Lanes!" or
            "DO NOT deploy offensive planets on the Major Space Lanes!")
        {
            return Wrap(Green, line);
        }

        if (PromotionLineRegex().IsMatch(line))
        {
            return ColorizePromotionLine(line);
        }

        if (TryColorizeOnlineTraderLine(line, out var onlineTraderLine))
        {
            return onlineTraderLine;
        }

        if (TurnRecoveryAlertRegex().IsMatch(line))
        {
            return ColorizeTurnRecoveryAlert(line);
        }

        if (BlastingOffRegex().IsMatch(line))
        {
            return ColorizeBlastingOff(line);
        }

        if (line.StartsWith("Which product are you ", StringComparison.Ordinal) ||
            line.Equals("Which production group are you changing?", StringComparison.Ordinal) ||
            line.StartsWith("Which production group are you moving Colonists from?", StringComparison.Ordinal) ||
            line.Equals("And which group are you moving them to?", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (SectorFieldRegex().IsMatch(line))
        {
            return ColorizeSectorField(line);
        }

        if (AlienSectorFieldRegex().IsMatch(line))
        {
            return ColorizeAlienSectorField(line);
        }

        if (PortProductRowRegex().IsMatch(line))
        {
            return ColorizePortProductRow(line);
        }

        if (ClassZeroRefitRowRegex().IsMatch(line))
        {
            return ColorizeClassZeroRefitRow(line);
        }

        if (CommerceReportTitleRegex().IsMatch(line))
        {
            return ColorizeCommerceReportTitle(line);
        }

        if (CommerceCreditRegex().IsMatch(line))
        {
            return ColorizeCommerceCredit(line);
        }

        if (line.StartsWith("Which item do you wish to buy? (A,B,C,Q,?)", StringComparison.Ordinal))
        {
            return ColorizeClassZeroRefitPrompt(line);
        }

        if (ClassZeroQuantityPromptRegex().IsMatch(line))
        {
            return ColorizeClassZeroQuantityPrompt(line);
        }

        if (line.Equals("Docking...", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (FederationTaxRegex().IsMatch(line))
        {
            return ColorizeFederationTax(line);
        }

        if (line.Equals(
                "to help support the Federation's struggle against the Ferrengi.",
                StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (FederationTaxAlignmentRegex().IsMatch(line))
        {
            return ColorizeFederationTaxAlignment(line);
        }

        if (ActionAlignmentRegex().IsMatch(line))
        {
            var match = ActionAlignmentRegex().Match(line);
            return ClassicGreen +
                match.Groups["prefix"].Value +
                BrightYellow +
                match.Groups["amount"].Value +
                Green +
                match.Groups["suffix"].Value +
                Reset;
        }

        if (PortDockingLogEntryRegex().IsMatch(line))
        {
            return ColorizePortDockingLogEntry(line);
        }

        if (CommerceStatusRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.StartsWith("Remember that your fighters will be used up", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (ColonistAttackStatusRegex().Match(line) is { Success: true } colonistStatus)
        {
            return colonistStatus.Groups["planet"].Success
                ? BrightCyan + colonistStatus.Groups["planet"].Value + Green + " has " +
                    BrightYellow + colonistStatus.Groups["population"].Value + Green + " Colonists on it." + Reset
                : Wrap(Green, line);
        }

        if (ColonistAttackQuantityPromptRegex().Match(line) is { Success: true } colonistAttack)
        {
            return Magenta + "How many fighters do you wish to use? " + BrightYellow +
                colonistAttack.Groups["fighters"].Value + Green + " [0 to quit] " + Reset;
        }

        if (line.StartsWith("For killing off ", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line is
            "There aren't any Colonists left on this planet." or
            "You don't have that many fighters left!")
        {
            return Wrap(Green, line);
        }

        if (line is
            "There aren't that many on the planet!" or
            "They don't have room for that many on the planet!" or
            "You don't have room for that many!")
        {
            return Wrap(ClassicGreen, line);
        }

        if (AtomicDetonationNarrativeRegex().IsMatch(line))
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Equals("Your ship was hit by a Photon and has been disabled.", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line.Equals("Accidental Photon Missile Blast!", StringComparison.Ordinal) ||
            line.StartsWith("One of your Photon Missiles was detonated", StringComparison.Ordinal) ||
            line.StartsWith("The Mains are down!", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.StartsWith("Photon Wave Duration", StringComparison.Ordinal) ||
            line.Contains(" is Pwave dampened.", StringComparison.Ordinal) ||
            line.StartsWith("Engines will be back online within ", StringComparison.Ordinal))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.Equals("You do not have any Photon Missiles!", StringComparison.Ordinal) ||
            line.Equals("You don't have a Photon Missile to launch!", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.StartsWith("For killing these Colonists, your alignment went down by ", StringComparison.Ordinal) ||
            line.StartsWith("For blowing up this planet you receive ", StringComparison.Ordinal) ||
            line.StartsWith("and your alignment went down by ", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, HighlightNumbers(line, ClassicGreen));
        }

        if (line.Equals("Ranking Traders...", StringComparison.Ordinal) ||
            line.Equals("Ranking Aliens...", StringComparison.Ordinal))
        {
            return Wrap(Magenta, line);
        }

        if (TraderRankingsTitleRegex().Match(line) is { Success: true } rankingsTitle)
        {
            return BrightCyan +
                rankingsTitle.Groups["title"].Value +
                ClassicYellow +
                rankingsTitle.Groups["timestamp"].Value +
                Reset;
        }

        if (TraderRankingsHeaderRegex().IsMatch(line))
        {
            return Wrap(Magenta, line);
        }

        if (TraderRankingsSeparatorRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (TraderRankingValueRowRegex().IsMatch(line))
        {
            return ColorizeTraderRankingValueRow(line, shipNameMarkupResolver);
        }

        if (TraderRankingTitleRowRegex().IsMatch(line))
        {
            return ColorizeTraderRankingTitleRow(line, shipNameMarkupResolver);
        }

        if (line.Equals("-----------------------------------------------", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (PlanetaryTradeRegistryRowRegex().IsMatch(line))
        {
            return ColorizePlanetaryTradeRegistryRow(line);
        }

        if (HyphenSeparatorRegex().IsMatch(line))
        {
            return Wrap(BrightRed, line);
        }

        if (PlanetLandingHeaderRegex().IsMatch(line))
        {
            return Wrap(ClassicGreen, line);
        }

        if (PlanetLandingRowRegex().IsMatch(line))
        {
            return ColorizePlanetLandingRow(line);
        }

        if (SimplePlanetLandingRowRegex().IsMatch(line))
        {
            return ColorizeSimplePlanetLandingRow(line);
        }

        if (line.StartsWith("Land on which planet <Q to abort> ?", StringComparison.Ordinal))
        {
            return Magenta +
                "Land on which planet " +
                BrightYellow +
                "<Q to abort>" +
                Magenta +
                line["Land on which planet <Q to abort>".Length..] +
                Reset;
        }

        if (PlanetOwnerLineRegex().IsMatch(line))
        {
            return ColorizePlanetOwnerLine(line);
        }

        if (CitadelConstructionNarrativeRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals(
                "Citadel construction on this type of planet requires the following:",
                StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (CitadelConstructionRequirementRegex().IsMatch(line))
        {
            return ColorizeCitadelConstructionRequirement(line);
        }

        if (CitadelConstructionMissingRegex().Match(line) is { Success: true } missing)
        {
            var product = missing.Groups["product"];
            return Green + "You need " + BrightYellow + missing.Groups["amount"].Value + Green +
                (product.Success ? " units of " + BrightCyan + product.Value + Green : " Colonists") +
                missing.Groups["suffix"].Value + Reset;
        }

        if (CitadelConstructionCompletionRegex().Match(line) is { Success: true } completion)
        {
            return Green +
                completion.Groups["prefix"].Value +
                BrightYellow +
                completion.Groups["days"].Value +
                Green +
                completion.Groups["suffix"].Value +
                Reset;
        }

        if (PlanetTransferActionPromptRegex().IsMatch(line))
        {
            return ColorizePlanetTransferActionPrompt(line);
        }

        if (PlanetTransferProductPromptRegex().IsMatch(line))
        {
            return Magenta + HighlightPromptChoices(line, Magenta) + BrightCyan;
        }

        if (PlanetTransferQuantityPromptRegex().IsMatch(line))
        {
            return ColorizePlanetTransferQuantityPrompt(line);
        }

        if (PlanetMilitaryStatusRegex().IsMatch(line))
        {
            return ColorizePlanetMilitaryStatus(line);
        }

        if (PlanetMilitaryActionPromptRegex().IsMatch(line))
        {
            return ColorizePlanetMilitaryActionPrompt(line);
        }

        if (PlanetMilitaryQuantityPromptRegex().IsMatch(line))
        {
            return ColorizePlanetMilitaryQuantityPrompt(line);
        }

        if (line.Equals("You leave the citadel and return to your ship.", StringComparison.Ordinal))
        {
            return Wrap(ClassicMagenta, line);
        }

        if (line.Equals("The Fighters join your battle force.", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (DeployedFighterScanTitleRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (DeployedFighterScanHeadingRegex().IsMatch(line))
        {
            return Wrap(BrightGreen, line);
        }

        if (DeployedFighterScanRowRegex().IsMatch(line))
        {
            return ColorizeDeployedFighterScanRow(line);
        }

        if (DeployedFighterScanTotalRegex().IsMatch(line))
        {
            return ColorizeDeployedFighterScanTotal(line);
        }

        if (DeployedFighterReportRowRegex().IsMatch(line))
        {
            return ColorizeDeployedFighterReportRow(line);
        }

        if (DeployedMineScanTitleRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        if (DeployedMineScanHeadingRegex().IsMatch(line))
        {
            return Wrap(BrightGreen, line);
        }

        if (DeployedMineScanRowRegex().IsMatch(line))
        {
            return ColorizeDeployedMineScanRow(line);
        }

        if (ActivatedLimpetScanRowRegex().IsMatch(line))
        {
            return ColorizeActivatedLimpetScanRow(line);
        }

        if (MineScanTotalRegex().IsMatch(line))
        {
            return ColorizeMineScanTotal(line);
        }

        if (DeployedMineReportRowRegex().IsMatch(line))
        {
            return ColorizeDeployedMineReportRow(line);
        }

        if (CorporateAssetRowRegex().IsMatch(line))
        {
            return ColorizeCorporateAssetRow(line);
        }

        if (AvailableShipScanRowRegex().IsMatch(line))
        {
            return ColorizeAvailableShipScanRow(line, shipNameMarkupResolver);
        }

        if (DensityScanRowRegex().IsMatch(line))
        {
            return ColorizeDensityScanRow(line);
        }

        if (ActiveShipScanRowRegex().IsMatch(line))
        {
            return ColorizeActiveShipScanRow(line, shipNameMarkupResolver);
        }

        if (line.StartsWith(" Sector  Planet Name", StringComparison.Ordinal) ||
            line.StartsWith(" Shields Population", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("==============================================================================", StringComparison.Ordinal) ||
            line.Equals("======   ============  ==== ==== ==== ===== ===== ===== ========== ==========", StringComparison.Ordinal))
        {
            return Wrap(ClassicMagenta, line);
        }

        if (PlanetScanEntryRowRegex().IsMatch(line))
        {
            return ColorizePlanetScanEntryRow(line, planetNameMarkupResolver);
        }

        if (PlanetScanTotalsRowRegex().IsMatch(line))
        {
            return ColorizePlanetScanInventoryRow(line);
        }

        if (line.Equals("No Planets claimed", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (StructuredTableHeadingRegex().IsMatch(line))
        {
            return Wrap(BrightGreen, line);
        }

        if (TableSeparatorRegex().IsMatch(line))
        {
            return Wrap(Green, line);
        }

        if (BoxLineRegex().IsMatch(line) ||
            line.Length >= 2 &&
            line[0] is 'º' or '║' &&
            line[^1] is 'º' or '║')
        {
            return ColorizeBoxLine(line);
        }

        if (AngleChoiceLineRegex().IsMatch(line))
        {
            return ColorizeAngleChoiceLine(line, Green);
        }

        if (SingleLetterMenuLineRegex().IsMatch(line))
        {
            return ColorizeSingleLetterMenuLine(line);
        }

        if (line.StartsWith("OpenTW Server", StringComparison.Ordinal) ||
            line.StartsWith("OpenTW Game:", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, HighlightNumbers(line, BrightCyan));
        }

        if (line.StartsWith("Enter your choice:", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, HighlightPromptChoices(line, BrightCyan));
        }

        if (line.StartsWith("Enter your choice [T] ?", StringComparison.Ordinal))
        {
            return ColorizePortChoicePrompt(line);
        }

        if (line.StartsWith("Please enter your name", StringComparison.Ordinal) ||
            line.StartsWith("Selection (", StringComparison.Ordinal) ||
            line.StartsWith("Select(", StringComparison.Ordinal))
        {
            return Wrap(Magenta, HighlightPromptChoices(line, Magenta));
        }

        if (line is "Yes" or "No")
        {
            return Wrap(BrightCyan, line);
        }

        if (line.Equals("Now Showing", StringComparison.Ordinal))
        {
            return Wrap(BrightBlueBackground, line);
        }

        if (line.StartsWith("          ", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        var quickStatsLine = line.TrimStart();
        if (quickStatsLine.StartsWith("Sect ", StringComparison.Ordinal) ||
            quickStatsLine.StartsWith("Org ", StringComparison.Ordinal) ||
            quickStatsLine.StartsWith("AtmDt ", StringComparison.Ordinal) ||
            quickStatsLine.StartsWith("Exp ", StringComparison.Ordinal))
        {
            return Wrap(QuickStats, line);
        }

        if (DockHoldCostQuoteRegex().Match(line) is { Success: true } holdQuote)
            return Magenta + "The cost for " + BrightYellow + holdQuote.Groups["quantity"].Value +
                Magenta + " more holds is " + BrightCyan + holdQuote.Groups["cost"].Value + Magenta + " credits." + Reset;

        if (StatusLineRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line == "You don't have that many mines available." || MineCollectionCapacityWarningRegex().IsMatch(line))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (FighterMineAvailabilityRegex().IsMatch(line) ||
            FighterMineCapacityRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (FighterMineControlPromptRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightPromptChoices(HighlightNumbers(line, Green), Green));
        }

        if (PortTradeAvailabilityRegex().IsMatch(line))
        {
            return ColorizePortTradeAvailability(line);
        }

        if (PortTradeQuantityPromptRegex().Match(line) is { Success: true } tradeQuantity)
            return ColorizePortQuantityPrompt(tradeQuantity, BrightCyan);
        if (PortTheftQuantityPromptRegex().Match(line) is { Success: true } theftQuantity)
            return ColorizePortQuantityPrompt(theftQuantity, Green);
        if (PortOfferPromptRegex().Match(line) is { Success: true } portOffer)
            return Magenta + "Your offer [" + BrightYellow + portOffer.Groups["default"].Value + Magenta + "] ? " + Reset;

        if (PlanetaryTradeAvailabilityRegex().IsMatch(line))
        {
            return ColorizePlanetaryTradeAvailability(line);
        }

        if (PlanetaryTradeQuantityPromptRegex().IsMatch(line))
        {
            return ColorizePlanetaryTradeQuantityPrompt(line);
        }

        if (HardwareQuantityPromptRegex().IsMatch(line))
        {
            return ColorizeHardwareQuantityPrompt(line);
        }

        if (line is "How many Cargo Holds do you want installed? " or "Are you still interested in buying them? ")
            return Wrap(Green, line);

        if (line is "Do you want to set a password for this ship? (Y/N) " or
            "Input Ship Password (10 chars) " or "What do you want to name your ship? (30 chars)")
            return Wrap(Magenta, line);

        if (line == "Enter a new password (up to 10 chars) : ")
            return Magenta + "Enter a new password " + Yellow + "(up to 10 chars)" + Magenta + " : " + Reset;

        const string previousShipPasswordPrefix = "tell it to.  Your last password was : ";
        if (line.StartsWith(previousShipPasswordPrefix, StringComparison.Ordinal))
            return Green + previousShipPasswordPrefix + BrightCyan + line[previousShipPasswordPrefix.Length..] + Reset;

        const string changedShipPasswordPrefix = "Password changed to : ";
        if (line.StartsWith(changedShipPasswordPrefix, StringComparison.Ordinal))
            return BrightCyan + changedShipPasswordPrefix + BrightBlinkingRed + line[changedShipPasswordPrefix.Length..] + Reset;

        if (line == "Should this be a (C)orporate ship or (P)ersonal ship? ")
            return Wrap(Green, HighlightPromptChoices(line, Green));

        if (line is "Which would you like? (H/D/Quit) " or "Which would you like? (1/2/U/Quit) ")
        {
            const string prefix = "Which would you like? ";
            return Magenta + prefix + BrightYellow + line[prefix.Length..^1] + Magenta + " " + Reset;
        }

        if (HardwareInstallQuoteRegex().Match(line) is { Success: true } installQuote)
            return Magenta + "I can let you have one for " + BrightYellow + installQuote.Groups["cost"].Value +
                Magenta + "  credits, interested? " + Reset;

        const string armidDamagePrefix = "We stock the traditional Armid Mines that do up to 30 points of";
        if (line.StartsWith(armidDamagePrefix, StringComparison.Ordinal))
        {
            return ClassicGreen +
                "We stock the traditional Armid Mines that do up to " +
                BrightYellow +
                "30 " +
                ClassicGreen +
                line[armidDamagePrefix.IndexOf("points of", StringComparison.Ordinal)..] +
                Reset;
        }

        if (HardwareDescriptionLineRegex().IsMatch(line))
        {
            return Wrap(ClassicGreen, HighlightNumbers(line, ClassicGreen));
        }

        if (line is
            "Agreed! We'll purchase them!" or
            "Done, we'll take the lot." or
            "You drive a hard bargain, but we'll take them." or
            "You are a rogue! We'll take them anyway." or
            "If only more honest traders would port here, we'll take them though." or
            "You are robbing me, but we'll buy them anyway." or
            "Oh well, maybe I can sell these to some other fool, we'll take them." or
            "You insult my intelligence, but we'll buy them anyway." or
            "FINE, we'll take them, just leave!" or
            "Very well, we'll buy them.")
        {
            return Wrap(ClassicMagenta, line);
        }

        if (line is
            "\"Why not sell your ship to the Ferrengi for target practice!\"" or
            "\"How do you manage to get anywhere in that thing?\"" or
            "\"That ship of yours will need a major overhaul.\"" or
            "\"Your ship won't get a real good trade in, I'm afraid.\"" or
            "\"Your ship has seen better days.\"" or
            "\"Your ship will need a minor overhaul.\"" or
            "\"Your ship needs a little work.\"" or
            "\"Your ship is in decent shape.\"" or
            "\"Fairly clean ship you have there.\"" or
            "\"That's a nice, clean ship you have there.\"")
        {
            return Wrap(ClassicGreen, line);
        }

        if (line is
            "I PAID more than that!  But we'll sell them to you anyway." or
            "You are a shrewd trader, they're all yours." or
            "Agreed, and a pleasure doing business with you!" or
            "I could have twice that much in the Androcan Empire, but they're yours." or
            "You will put me out of business, I'll take your offer." or
            "Cheapskate.  Here, take them and leave me alone." or
            "(Sigh) Very well, pay up and take them away." or
            "SOLD!  Come back anytime!" or
            "I hate haggling, they're all yours." or
            "Very well, we'll take that offer.")
        {
            return Wrap(ClassicGreen, line);
        }

        if (line is
            "We're having a \"hump day\" special!" or
            "You're in luck, we're having a weekend special.")
        {
            return Wrap(ClassicGreen, line);
        }

        if (line is
            "What do you take me for, a fool?  Make a real offer!" or
            "My patience grows short with you." or
            "WHAT?!@!? you must be crazy!" or
            "So, you think I'm as stupid as you look? Make a real offer." or
            "I have much better things to do than waste my time.  Try again." or
            "Get real ion-brain, make me a real offer." or
            "Make a real offer or get off my starport!" or
            "Make a real offer or get the h*ll out of here!" or
            "HA! HA, ha hahahhah hehehe hhhohhohohohh!  You choke me up!" or
            "Quit playing around, you're wasting my time!" or
            "This is the big leagues Jr.  Make a real offer.")
        {
            return Wrap(BrightCyan, line);
        }

        if (line is
            "I'm afraid we don't have enough inventory to fill that order..." or
            "You don't have enough credits!" or
            "You don't have enough cargo space!" or
            "You don't have enough cargo to fill the order!" or
            "That would put us over our stocking limits." or
            "I'm afraid we don't have the credits buy the cargo...")
        {
            return Wrap(BrightCyan, line);
        }

        if (line is
            "Nothing in this universe is free, my friend." or
            "Thank you very much!")
        {
            return Wrap(BrightWhite, line);
        }

        if (line.Equals("We don't want that many.", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line is
            "We're not selling that many." or
            "You don't have that many in your holds." or
            "You don't have enough cargo holds.")
        {
            return Wrap(BrightBlinkingRed, line);
        }

        const string planetaryInventoryPrefix = "You don't have that many on ";
        if (line.StartsWith(planetaryInventoryPrefix, StringComparison.Ordinal) &&
            line.EndsWith(".", StringComparison.Ordinal))
        {
            return BrightRed +
                planetaryInventoryPrefix +
                BrightCyan +
                line[planetaryInventoryPrefix.Length..] +
                Reset;
        }

        if (line is
            "Invalid registry number, aborted." or
            "That planet is not in this sector." or
            "You don't own that planet!  Were you expecting us to invade it?" or
            "just to load up the cargo you're trying to sell!  You swindler!")
        {
            return Wrap(Green, line);
        }

        if (line.Equals(
            "You don't have anything on that planet they want to buy.",
            StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line.StartsWith("You don't have enough money. ", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (line is
            "HA!  You think me a fool?  Thats insane!  Get out of here!" or
            "Get lost creep, that junk isn't worth half that much!" or
            "I think you'd better leave if you value your life!" or
            "Swine, go peddle your wares somewhere else, you make me sick." or
            "I see you are as stupid as you look, get lost..." or
            "These are not free!  Get lost..." or
            "Thief!  I will not do business with you." or
            "HA!  You crack me up.  Now get lost." or
            "When you want to make me a real offer, drop back by." or
            "How have you survived this long?  Get lost, I'm not interested.")
        {
            return Wrap(BrightYellow, line);
        }

        if (line.Equals("We're not interested.", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (PortFinalOfferRegex().Match(line) is { Success: true } finalOffer)
        {
            return ClassicGreen +
                "Our final offer is " +
                BrightYellow +
                finalOffer.Groups["amount"].Value +
                ClassicGreen +
                " credits." +
                Reset;
        }

        if (TradeAgreementRegex().IsMatch(line))
        {
            return ColorizeTradeAgreement(line);
        }

        if (TradeQuoteRegex().IsMatch(line))
        {
            return ColorizeTradeQuote(line);
        }

        if (OfferAcceptedRegex().IsMatch(line))
        {
            return Wrap(BrightGreen, line);
        }

        if (line is
            "The Federation does not allow beacons in their space." or
            "You do not have any Marker Beacons." or
            "Beacon Launched!" ||
            line.Equals(
                "Your beacon collides with the one that was already here and both detonate!",
                StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.StartsWith("Too many fighters in your fleet!", StringComparison.Ordinal) ||
            line.StartsWith("There aren't enough fighters in this sector!", StringComparison.Ordinal))
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line is "You don't have any fighters!" or "There aren't any fighters here!")
        {
            return Wrap(BrightBlinkingRed, line);
        }

        if (line is "You cannot launch disruptors from a planet's surface.")
        {
            return Wrap(Green, line);
        }

        if (line.Equals(
            "You can't seem to find anyone to talk to.",
            StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line.Equals("You don't have a Cloaking Device!", StringComparison.Ordinal))
        {
            return Wrap(BrightYellow, line);
        }

        if (OfferRejectedRegex().IsMatch(line) || GameplayFailureLineRegex().IsMatch(line))
        {
            return Wrap(BrightRed, HighlightNumbers(line, BrightRed));
        }

        if (line.Equals(
            "Security code accepted, engaging transporter control.",
            StringComparison.Ordinal))
        {
            return Wrap(ClassicYellow, line);
        }

        if (line.StartsWith("Enter the password for ", StringComparison.Ordinal))
        {
            const string prefix = "Enter the password for ";
            const string suffix = " : ";
            if (line.EndsWith(suffix, StringComparison.Ordinal))
                return Magenta + prefix + BrightCyan + line[prefix.Length..^suffix.Length] + Magenta + suffix + Reset;
            return Wrap(Magenta, line);
        }

        if (line.StartsWith("SECURITY BREACH!", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        if (line.Equals("Cloaking Device disengaging.", StringComparison.Ordinal))
        {
            return Wrap(Green, line);
        }

        if (line is
            "You release the ship in tow before initiating the attack." or
            "You are released from the tractor beam as you begin your attack." or
            "You are released from the tractor beam before you begin docking maneuvers." or
            "You are released from the tractor beam before you begin your descent." or
            "You are released from the tractor beam as you leave the sector." or
            "You disengage your tractor beam before transporting off ship." or
            "You are released from the tractor beam before transporting off ship." or
            "You are released from tow as you engage your tractor beam.")
        {
            return Wrap(Green, line);
        }

        if (GameplayResultLineRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, HighlightNumbers(line, BrightCyan));
        }

        if (InfoLabelValueLineRegex().IsMatch(line))
        {
            return ColorizeInfoLabelValueLine(line);
        }

        if (line is
            "Transfers are not currently allowed in Citadels." or
            "Your Associate must be in the same sector to conduct transfers!")
        {
            return Wrap(Green, line);
        }

        if (line.Contains("Invalid ", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("not implemented", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("don't have enough", StringComparison.OrdinalIgnoreCase))
        {
            return Wrap(BrightRed, line);
        }

        if (line.StartsWith("Delete messages?", StringComparison.Ordinal))
        {
            return BrightRed + "Delete messages?" + Magenta + HighlightPromptChoices(line["Delete messages?".Length..], Magenta) + Reset;
        }

        if (line.Equals("[Pause]", StringComparison.Ordinal))
        {
            return Magenta + line + Reset;
        }

        if (line.StartsWith("[Pause] - Delete messages?", StringComparison.Ordinal))
        {
            return Magenta + "[Pause] - " + BrightRed + "Delete messages?" + Magenta + HighlightPromptChoices(line["[Pause] - Delete messages?".Length..], Magenta) + Reset;
        }

        if (line.Equals("Which ship are you interested in (?=List) ? ", StringComparison.Ordinal) ||
            line.Equals("Which planet type are you interested in (?=List) ? ", StringComparison.Ordinal))
        {
            return Magenta + line[..line.IndexOf(" (?=List)", StringComparison.Ordinal)] +
                BrightYellow + " (?=List) " + Magenta + "? " + Reset;
        }

        if (line.EndsWith("? ", StringComparison.Ordinal) ||
            line.EndsWith("? : ", StringComparison.Ordinal) ||
            line.Contains(" ? ", StringComparison.Ordinal) ||
            line.Contains(" [", StringComparison.Ordinal) ||
            line.Contains("] ", StringComparison.Ordinal))
        {
            return Wrap(Magenta, HighlightPromptChoices(line, Magenta));
        }

        if (ClassicFerrengiTributeRegex().IsMatch(line) || ReportLineRegex().IsMatch(line))
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        if (line.Contains("deployed", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("classic", StringComparison.OrdinalIgnoreCase) ||
            line.StartsWith("Done. You have ", StringComparison.Ordinal) ||
            line.Contains("file aboard your ship", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("Cargo jettison", StringComparison.OrdinalIgnoreCase) ||
            line.Contains("jettisoned", StringComparison.OrdinalIgnoreCase))
        {
            return Wrap(BrightCyan, HighlightNumbers(line, BrightCyan));
        }

        return Wrap(Green, line);
    }

    private static bool TryColorizeDailyLogEvent(string line, out string colored)
    {
        var match = DailyLogUnstablePlanetaryMassRegex().Match(line);
        if (match.Success)
        {
            colored =
                ClassicGreen +
                "An unstable planetary mass was detected in sector " +
                BrightYellow +
                match.Groups["sector"].Value +
                Reset;
            return true;
        }

        match = DailyLogFederationRewardRegex().Match(line);
        if (match.Success)
        {
            colored =
                ClassicYellow +
                "The Federation hereby posts a reward of " +
                Bold +
                match.Groups["amount"].Value +
                Yellow +
                " credits" +
                Reset;
            return true;
        }

        match = DailyLogFederationRewardTargetRegex().Match(line);
        if (match.Success)
        {
            colored =
                ClassicYellow +
                "  for the destruction of " +
                BrightCyan +
                match.Groups["trader"].Value +
                " " +
                Yellow +
                "ship!" +
                Reset;
            return true;
        }

        match = DailyLogFederalCommissionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightGreen +
                match.Groups["trader"].Value +
                ClassicRed +
                " was awarded a Federal Commission." +
                Reset;
            return true;
        }

        match = DailyLogShipDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["attacker"].Value +
                BlinkingRed +
                " DESTROYED " +
                BrightCyan +
                match.Groups["target"].Value +
                "'s " +
                BlackOnCyan +
                match.Groups["ship"].Value +
                GreenOnBlack +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogShipCaptureRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["attacker"].Value +
                BlinkingRed +
                " captured " +
                BrightCyan +
                match.Groups["target"].Value +
                "'s " +
                BlackOnCyan +
                match.Groups["ship"].Value +
                GreenOnBlack +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogShipSurrenderRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                " " +
                Green +
                "surrendered " +
                BlackOnCyan +
                match.Groups["ship"].Value +
                GreenOnBlack +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogAtomicFusionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                "'s " +
                BlackOnCyan +
                match.Groups["ship"].Value +
                ClassicGreen +
                " was destroyed" +
                ClassicGreen +
                " by atomic fusion!" +
                Reset;
            return true;
        }

        match = DailyLogPlanetCollisionDeathRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                " " +
                ClassicRed +
                "GOT BLOWN UP TOO!" +
                Reset;
            return true;
        }

        match = DailyLogAlienMineDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                "'s " +
                BlackOnCyan +
                match.Groups["ship"].Value +
                BlinkingRed +
                " was destroyed" +
                ClassicGreen +
                " by mines!" +
                Reset;
            return true;
        }

        match = DailyLogCorbomiteRadiationRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["attacker"].Value +
                BlinkingRed +
                " took radiation damage attacking " +
                BrightYellow +
                match.Groups["target"].Value +
                Reset;
            return true;
        }

        match = DailyLogAlienCorbomiteDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                "'s " +
                BlackOnCyan +
                match.Groups["ship"].Value +
                BlinkingRed +
                " was destroyed" +
                ClassicGreen +
                " by " +
                BrightCyan +
                "a Corbomite Reaction" +
                ClassicGreen +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogDeployedFighterAttackRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["target"].Value +
                ClassicGreen +
                " was attacked by " +
                BrightYellow +
                match.Groups["owner"].Value +
                ClassicGreen +
                "'s fighters!" +
                Reset;
            return true;
        }

        match = DailyLogAlienSectorFighterDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                "'s " +
                BlackOnCyan +
                match.Groups["ship"].Value +
                BlinkingRed +
                " was destroyed" +
                ClassicGreen +
                " by " +
                BrightYellow +
                match.Groups["owner"].Value +
                ClassicGreen +
                "'s fighters!" +
                Reset;
            return true;
        }

        match = DailyLogQCannonBlastRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                Green +
                " was blasted by " +
                BrightCyan +
                "a Quasar Cannon" +
                Green +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogPlanetShieldDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                BlinkingRed +
                " destroyed the Shields on " +
                BrightYellow +
                match.Groups["planet"].Value +
                Green +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogPlanetInvasionRegex().Match(line);
        if (match.Success)
        {
            var action = match.Groups["action"].Value;
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                (action.Equals("invaded", StringComparison.Ordinal) ? BlinkingRed : Green) +
                " " +
                action +
                " " +
                BrightYellow +
                match.Groups["planet"].Value +
                Green +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogAlienPlanetaryDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                "'s " +
                Green +
                "ship was " +
                BlinkingRed +
                "destroyed" +
                Green +
                " while invading " +
                BrightCyan +
                match.Groups["planet"].Value +
                Green +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogEnvironmentalDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                "'s " +
                BlackOnCyan +
                match.Groups["ship"].Value +
                ClassicRed +
                " was destroyed" +
                ClassicGreen +
                " " +
                match.Groups["cause"].Value +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogPortDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                BlinkingRed +
                " DESTROYED " +
                ClassicGreen +
                "the Star Port in sector " +
                BrightYellow +
                match.Groups["sector"].Value +
                Green +
                "!" +
                Reset;
            return true;
        }

        match = DailyLogPlanetDestructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                BlinkingRed +
                " DESTROYED" +
                ClassicGreen +
                " the planet " +
                BrightCyan +
                match.Groups["planet"].Value +
                Green +
                "." +
                Reset;
            return true;
        }

        match = DailyLogCorporationCreationRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                Green +
                " created a Trading Corp under the name of " +
                BrightYellow +
                match.Groups["corporation"].Value +
                Green +
                "." +
                Reset;
            return true;
        }

        match = DailyLogCorporationJoinRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                Green +
                " joined up with " +
                BrightYellow +
                match.Groups["corporation"].Value +
                Green +
                "." +
                Reset;
            return true;
        }

        match = DailyLogCorporationDesertionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                Green +
                " " + match.Groups["action"].Value + " Corp " +
                BrightYellow +
                match.Groups["corporation"].Value +
                Green +
                "." +
                Reset;
            return true;
        }

        match = DailyLogCorporationRemovalRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                Green +
                " removed " +
                BrightYellow +
                match.Groups["member"].Value +
                Green +
                " from Corp#" +
                BrightYellow +
                match.Groups["corporation"].Value +
                Green +
                "." +
                Reset;
            return true;
        }

        match = DailyLogPortConstructionRegex().Match(line);
        if (match.Success)
        {
            colored =
                Green + "Starport " + BrightCyan +
                match.Groups["port"].Value +
                Green +
                " began construction!" +
                Reset;
            return true;
        }

        match = DailyLogPortProgressRegex().Match(line);
        if (match.Success)
        {
            var failed = match.Groups["action"].Value == "construction did not advance.";
            colored = (match.Groups["prefix"].Success ? Green + "Port " : string.Empty) +
                BrightCyan + match.Groups["port"].Value +
                (failed ? BlinkingRed : Green) + " " + match.Groups["action"].Value + Reset;
            return true;
        }

        match = DailyLogCorporationBreakInRegex().Match(line);
        if (match.Success)
        {
            colored = BrightCyan + match.Groups["trader"].Value + Green +
                " tried to break into Corp: " + BrightYellow + match.Groups["corp"].Value + Green + "!" + Reset;
            return true;
        }

        match = DailyLogFederationConstructionRegex().Match(line);
        if (match.Success)
        {
            colored = Green + "Federation construction of " + BrightCyan +
                match.Groups["port"].Value + Green + " is now complete." + Reset;
            return true;
        }

        match = DailyLogFederationRepossessionRegex().Match(line);
        if (match.Success)
        {
            colored = BrightCyan + "The Federation Repossessed " + BrightYellow +
                match.Groups["ship"].Value + BrightCyan + " which was abandoned in FedSpace by " +
                BrightYellow + match.Groups["owner"].Value + Reset;
            return true;
        }

        match = DailyLogFederationTowRegex().Match(line);
        if (match.Success)
        {
            colored = BrightCyan + match.Groups["trader"].Value + ClassicYellow +
                " was towed out of FedSpace " + Reset;
            return true;
        }
        match = DailyLogPlanetCollisionRegex().Match(line);
        if (match.Success)
        {
            colored = BrightRed + "Planets " + BrightCyan + match.Groups["first"].Value +
                BrightRed + " and " + BrightCyan + match.Groups["second"].Value + BrightRed + " collided!" + Reset;
            return true;
        }
        match = DailyLogCollateralDeathRegex().Match(line);
        if (match.Success)
        {
            colored = BrightCyan + match.Groups["trader"].Value + Green + " " + match.Groups["action"].Value + Reset;
            return true;
        }
        if (line is "for violating the limited armaments regulations" or "for violating U.F.P. regulation FS-32.4b")
        {
            colored = ClassicYellow + line + Reset;
            return true;
        }

        match = DailyLogTraderActionRegex().Match(line);
        if (match.Success)
        {
            colored =
                BrightCyan +
                match.Groups["trader"].Value +
                Green +
                " " +
                match.Groups["action"].Value +
                Reset;
            return true;
        }

        colored = string.Empty;
        return false;
    }

    private static string ColorizePortTradeAvailability(string line)
    {
        var match = PortTradeAvailabilityRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return Green +
            "We are " +
            match.Groups["action"].Value +
            " up to " +
            BrightYellow +
            match.Groups["available"].Value +
            Green +
            ".  You have " +
            BrightCyan +
            match.Groups["onboard"].Value +
            Green +
            " in your holds." +
            Reset;
    }

    private static string ColorizePlanetaryTradeRegistryRow(string line)
    {
        var match = PlanetaryTradeRegistryRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(ClassicMagenta, line);
        }

        return ClassicMagenta +
            match.Groups["leading"].Value +
            Green +
            match.Groups["registry"].Value +
            ClassicMagenta +
            "> " +
            BrightCyan +
            match.Groups["name"].Value +
            Reset;
    }

    private static string ColorizePlanetaryTradeAvailability(string line)
    {
        var match = PlanetaryTradeAvailabilityRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(ClassicMagenta, line);
        }

        return ClassicMagenta +
            "We are buying up to " +
            BrightYellow +
            match.Groups["available"].Value +
            ClassicMagenta +
            ".  You have " +
            BrightYellow +
            match.Groups["onPlanet"].Value +
            ClassicMagenta +
            " on planet " +
            BrightCyan +
            match.Groups["planet"].Value +
            "." +
            Reset;
    }

    private static string ColorizePortQuantityPrompt(Match match, string productColor) =>
        Magenta + match.Groups["prefix"].Value + productColor + match.Groups["product"].Value +
        Magenta + match.Groups["suffix"].Value + BrightYellow + match.Groups["default"].Value +
        Magenta + match.Groups["closing"].Value + Reset;

    private static string ColorizePlanetaryTradeQuantityPrompt(string line)
    {
        var match = PlanetaryTradeQuantityPromptRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, line);
        }

        return Magenta +
            "How many units of " +
            BrightCyan +
            match.Groups["product"].Value +
            Magenta +
            " do you want to sell [" +
            BrightYellow +
            match.Groups["default"].Value +
            Magenta +
            "]? " +
            Reset;
    }

    private static string ColorizeHardwareQuantityPrompt(string line)
    {
        var match = HardwareQuantityPromptRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return Green +
            match.Groups["prefix"].Value +
            BrightCyan +
            "(Max " + match.Groups["maximum"].Value + ")" +
            BrightYellow +
            " [0] " +
            Green +
            "? " +
            Reset;
    }

    private static string ColorizeTradeAgreement(string line)
    {
        var match = TradeAgreementRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(BrightCyan, HighlightNumbers(line, BrightCyan));
        }

        return BrightCyan +
            "Agreed, " +
            BrightYellow +
            match.Groups["quantity"].Value +
            BrightCyan +
            " units." +
            Reset;
    }

    private static string ColorizeTradeQuote(string line)
    {
        var match = TradeQuoteRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return Green +
            "We'll " +
            match.Groups["action"].Value +
            " them for " +
            BrightYellow +
            match.Groups["amount"].Value +
            Green +
            " credits." +
            Reset;
    }

    private static string ColorizePsychicProbeResult(string line)
    {
        var match = PsychicProbeResultRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(BrightCyan, line);
        }

        return ClassicYellow +
            "<P-Probe estimates your offer was " +
            BrightYellow +
            match.Groups["percent"].Value +
            ClassicYellow +
            "% of best price>" +
            Reset;
    }

    private static string ColorizePortTradeReward(Match match)
    {
        return ClassicGreen +
            "For your " +
            match.Groups["quality"].Value +
            " trading you receive " +
            BrightYellow +
            match.Groups["amount"].Value +
            ClassicGreen +
            " experience point(s)." +
            Reset;
    }

    private static string ColorizePortTradeCreditSummary(Match match)
    {
        return ClassicGreen +
            match.Groups["prefix"].Value +
            BrightYellow +
            match.Groups["credits"].Value +
            ClassicGreen +
            match.Groups["middle"].Value +
            BrightYellow +
            match.Groups["holds"].Value +
            ClassicGreen +
            match.Groups["suffix"].Value +
            Reset;
    }

    private static string ColorizeMenuPrompt(string line)
    {
        var match = MenuPromptRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, HighlightPromptChoices(line, Magenta));
        }

        var menu = match.Groups["menu"].Value;
        if (menu == "<StarDock>")
        {
            return Magenta +
                "<" +
                Yellow +
                "StarDock" +
                Magenta +
                "> Where to? (" +
                BrightYellow +
                "?=Help" +
                Magenta +
                ") " +
                Reset;
        }

        if (menu is "<Hardware Emporium>" or "<Shipyards>")
        {
            var name = menu[1..^1];
            var prompt = name == "Shipyards"
                ? " Your option "
                : " So what are you looking for ";
            return Magenta +
                "<" +
                Yellow +
                name +
                Magenta +
                ">" +
                prompt +
                BrightYellow +
                "(?) " +
                Magenta +
                "? " +
                Reset;
        }

        return BrightCyan +
            menu +
            Magenta +
            HighlightPromptChoices(line[menu.Length..], Magenta) +
            Reset;
    }

    private static bool IsComputerSettingsOptionLine(string line)
    {
        if (line.Length < 4 || line[0] != '(' || line[2] != ')' || line[3] != ' ')
        {
            return false;
        }

        return line[1] is >= '1' and <= '9' or 'A' or 'B' or 'C' or 'E';
    }

    private static string ColorizeComputerSettingsOption(string line)
    {
        var separatorIndex = line.IndexOf(" - ", StringComparison.Ordinal);
        var labelEnd = separatorIndex >= 0 ? separatorIndex + 1 : line.Length;
        var output = new StringBuilder(line.Length + 48)
            .Append(ClassicMagenta)
            .Append('(')
            .Append(BrightYellow)
            .Append(line[1])
            .Append(Magenta)
            .Append(line.AsSpan(2, labelEnd - 2));

        if (separatorIndex >= 0)
        {
            output
                .Append(ClassicGreen)
                .Append("- ")
                .Append(line[1] == '9' ? BrightYellow : BrightCyan)
                .Append(line.AsSpan(separatorIndex + 3));
        }

        return output.Append(Reset).ToString();
    }

    private static bool TryColorizeComputerSettingsLine(string line, out string colored)
    {
        if (line.Equals("Sector Autoreturn", StringComparison.Ordinal))
        {
            colored = Wrap(BrightBlueBackground, line);
            return true;
        }

        if (line.StartsWith("Tune to which sub-space channel? [", StringComparison.Ordinal))
        {
            const string prefix = "Tune to which sub-space channel? ";
            colored = Magenta + prefix + BrightYellow + line[prefix.Length..] + Reset;
            return true;
        }

        var settingStatusPrefix =
            line.StartsWith("ANSI graphics are now ", StringComparison.Ordinal)
                ? "ANSI graphics are now "
                : line.StartsWith("Animation effects are now ", StringComparison.Ordinal)
                    ? "Animation effects are now "
                    : line.StartsWith(" The message beep is now ", StringComparison.Ordinal)
                        ? " The message beep is now "
                        : line.StartsWith(
                            "Your Federation comm-link reception is now ",
                            StringComparison.Ordinal)
                            ? "Your Federation comm-link reception is now "
                            : null;
        if (settingStatusPrefix is not null)
        {
            colored = BrightCyan +
                settingStatusPrefix +
                BrightYellow +
                line[settingStatusPrefix.Length..] +
                Reset;
            return true;
        }

        if (line.StartsWith("The \"Abort Display\" keys are ", StringComparison.Ordinal))
        {
            const string prefix = "The \"Abort Display\" keys are ";
            colored = BrightCyan + prefix + BrightYellow + line[prefix.Length..] + Reset;
            return true;
        }

        if (line.StartsWith("Message display mode is now ", StringComparison.Ordinal))
        {
            const string prefix = "Message display mode is now ";
            colored = ClassicMagenta + prefix + BrightYellow + line[prefix.Length..] + Reset;
            return true;
        }

        if (line.StartsWith("Ok, you will send and receive sub-space messages on channel ", StringComparison.Ordinal))
        {
            colored = BrightCyan + NumberRegex().Replace(
                line,
                match => BrightYellow + match.Value + BrightCyan) + Reset;
            return true;
        }

        if (line.Equals("Valid numbers are from 1 to 60000.", StringComparison.Ordinal) ||
            line.Equals("Invalid Password!", StringComparison.Ordinal))
        {
            colored = Wrap(BrightBlinkingRed, line);
            return true;
        }

        if (line.Equals("Enter current password.", StringComparison.Ordinal) ||
            line.Equals("Enter NEW password.", StringComparison.Ordinal) ||
            line.Equals("Repeat password to verify.", StringComparison.Ordinal))
        {
            colored = Wrap(BrightYellow, line);
            return true;
        }

        if (line.Equals("Password? ", StringComparison.Ordinal))
        {
            colored = Wrap(Magenta, line);
            return true;
        }

        if (line.Equals("Passwords didn't match.  Try again.", StringComparison.Ordinal))
        {
            colored = Wrap(BrightRed, line);
            return true;
        }

        if (line.StartsWith("For games with 5,000 sectors or less", StringComparison.Ordinal) ||
            line.StartsWith("automatically return when an unambiguous sector", StringComparison.Ordinal) ||
            line.StartsWith("For example, sector 600 is unambiguous", StringComparison.Ordinal) ||
            line.StartsWith("It can therefore be entered in 3 digits", StringComparison.Ordinal) ||
            line.StartsWith("and therefore requires all 4 digits", StringComparison.Ordinal) ||
            line.StartsWith("When Sector Autoreturn is disabled", StringComparison.Ordinal) ||
            line.StartsWith("when entering a sector at the command prompt", StringComparison.Ordinal))
        {
            colored = Wrap(Green, line);
            return true;
        }

        if (line.StartsWith("Enter a number from 0 to 60000", StringComparison.Ordinal) ||
            line.StartsWith("channel.  If you wish to disable reception", StringComparison.Ordinal) ||
            line.StartsWith("from other players, enter -1 instead.", StringComparison.Ordinal) ||
            line.StartsWith("Ok, you will no longer receive sub-space messages", StringComparison.Ordinal) ||
            line.Equals("other players.", StringComparison.Ordinal) ||
            line.StartsWith("You will no longer receive private hails.", StringComparison.Ordinal) ||
            line.StartsWith("You will now receive private hails.", StringComparison.Ordinal) ||
            line.StartsWith("Silencing all messages.", StringComparison.Ordinal) ||
            line.StartsWith("Displaying all messages.", StringComparison.Ordinal) ||
            line.StartsWith("Tactical displays will", StringComparison.Ordinal) ||
            line.StartsWith("When online, ship will", StringComparison.Ordinal) ||
            line.StartsWith("Sector prompts will", StringComparison.Ordinal) ||
            line.StartsWith("Because this game has more than 5,000 sectors", StringComparison.Ordinal) ||
            line.Equals("be changed.", StringComparison.Ordinal) ||
            line.Equals("No password.", StringComparison.Ordinal))
        {
            colored = Wrap(BrightCyan, line);
            return true;
        }

        colored = string.Empty;
        return false;
    }

    private static string ColorizeGameMenuTitle(string line)
    {
        var leading = line[..line.IndexOf("==--", StringComparison.Ordinal)];
        return leading + Cyan + "==" + Bold + "-" + Reset + "- " + Bold + "OpenTW " + Reset + "-" + BrightCyan + "-" + Cyan + "==" + Reset;
    }

    private static string ColorizeGameMenuOption(string line)
    {
        var match = GameMenuOptionRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Cyan, line);
        }

        return match.Groups["leading"].Value +
            Bold +
            match.Groups["choice"].Value +
            " " +
            Cyan +
            "- " +
            match.Groups["description"].Value +
            Reset;
    }

    private static string ColorizeGameModuleLoading(string line)
    {
        var moduleIndex = line.IndexOf("game module now loading.", StringComparison.Ordinal);
        if (moduleIndex < 0)
        {
            return Wrap(Cyan, line);
        }

        return BrightCyan + line[..moduleIndex] + Yellow + line[moduleIndex..] + Reset;
    }

    private static string ColorizeWelcomeLine(string line)
    {
        var match = WelcomeLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return Green +
            "Welcome to " +
            BrightCyan +
            match.Groups["game"].Value +
            Green +
            ", " +
            BrightCyan +
            match.Groups["player"].Value +
            Green +
            "." +
            Reset;
    }

    private static string ColorizeGameSettingsLine(string line)
    {
        var equalsIndex = line.IndexOf('=');
        if (equalsIndex <= 0)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return Green +
            line[..equalsIndex] +
            BrightYellow +
            "=" +
            BrightCyan +
            ColorizeValue(line[(equalsIndex + 1)..], BrightCyan) +
            Reset;
    }

    private static string ColorizeGameConfigurationStatusLine(string line)
    {
        if (line.EndsWith("OpenTW Game Configuration and Status", StringComparison.Ordinal))
        {
            return Wrap(BrightRed, line);
        }

        const string statsPrefix = "-=-=-=-  ";
        const string statsSuffix = " -=-=-=-";
        if (line.StartsWith(statsPrefix, StringComparison.Ordinal) &&
            line.EndsWith(statsSuffix, StringComparison.Ordinal))
        {
            return BrightYellow +
                statsPrefix +
                Magenta +
                line[statsPrefix.Length..^statsSuffix.Length] +
                BrightYellow +
                statsSuffix +
                Reset;
        }

        if (line.Contains("ports are open for business", StringComparison.Ordinal) ||
            line.Contains("planets exist in the universe", StringComparison.Ordinal) ||
            line.Contains("Fighters and", StringComparison.Ordinal) ||
            line.Contains("Corporations are in business", StringComparison.Ordinal))
        {
            return Green + HighlightNumbers(line, Green) + Reset;
        }

        var tradersIndex = line.IndexOf(" Traders (", StringComparison.Ordinal);
        if (tradersIndex >= 0)
        {
            var closingParenthesis = line.IndexOf(')', tradersIndex);
            if (closingParenthesis > tradersIndex)
            {
                return Green +
                    HighlightNumbers(line[..tradersIndex], Green) +
                    " Traders " +
                    Magenta +
                    line[(tradersIndex + " Traders ".Length)..(closingParenthesis + 1)] +
                    Green +
                    line[(closingParenthesis + 1)..] +
                    Reset;
            }
        }

        var colored = NumberRegex().Replace(
            line,
            match => BrightCyan + match.Value + Green);
        colored = colored.Replace(
            "Unlimited",
            BrightCyan + "Unlimited" + Green,
            StringComparison.Ordinal);
        colored = colored.Replace(
            "OpenTW.",
            BrightCyan + "OpenTW." + Green,
            StringComparison.Ordinal);
        return Green + colored + Reset;
    }

    private static string ColorizeReceivedMessageHeader(string line)
    {
        var match = ReceivedMessageHeaderRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, HighlightNumbers(line, Magenta));
        }

        return Magenta +
            "Received from " +
            BrightCyan +
            match.Groups["sender"].Value +
            Magenta +
            " at " +
            BrightYellow +
            match.Groups["time"].Value +
            Magenta +
            " S.D. " +
            BrightYellow +
            match.Groups["date"].Value +
            Magenta +
            ":" +
            Reset;
    }

    private static string ColorizeCommOpenPrompt(string line)
    {
        var match = SubspaceRadioPromptRegex().Match(line);
        if (!match.Success)
        {
            match = FederationCommPromptRegex().Match(line);
        }

        if (!match.Success)
        {
            return Wrap(Green, HighlightPromptChoices(line, Green));
        }

        var output = new StringBuilder();
        output.Append(Green);

        var channel = match.Groups["channel"];
        if (channel.Success)
        {
            output
                .Append("Sub-space radio (")
                .Append(BrightCyan)
                .Append(channel.Value)
                .Append(Green)
                .Append("): ");
        }
        else
        {
            output.Append("Federation comm-link: ");
        }

        output
            .Append('[')
            .Append(BrightYellow)
            .Append("<ENTER> for multiple lines")
            .Append(Green)
            .Append(']')
            .Append(Reset);

        return output.ToString();
    }

    private static string ColorizeSubspaceSent(string line)
    {
        var match = SubspaceSentRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, HighlightNumbers(line, Magenta));
        }

        return Magenta +
            "Message sent on sub-space channel " +
            BrightCyan +
            match.Groups["channel"].Value +
            Magenta +
            "." +
            Reset;
    }

    private static string ColorizeAnsweredPrompt(string line)
    {
        var match = AnsweredPromptRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightPromptChoices(line, Green));
        }

        var question = match.Groups["question"].Value;
        var answer = match.Groups["answer"].Value;
        var baseColor = question.StartsWith("Do you wish to kill off some Colonists?", StringComparison.Ordinal)
            ? Magenta
            : question.StartsWith("Do you want to make this jump blind?", StringComparison.Ordinal)
                ? BrightCyan
                : question.StartsWith("Do you ", StringComparison.Ordinal) ||
                question.StartsWith("All Systems Ready", StringComparison.Ordinal)
                    ? Green
                    : Magenta;

        var highlightedQuestion = HighlightPromptChoices(question, baseColor)
            .Replace("TransWarp", BrightCyan + "TransWarp" + baseColor, StringComparison.Ordinal);

        return baseColor + highlightedQuestion + BrightCyan + answer + Reset;
    }

    private static string ColorizeSubspaceEcho(string line)
    {
        var match = SubspaceEchoRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, line);
        }

        return Magenta +
            match.Groups["prefix"].Value +
            ClassicYellow +
            match.Groups["message"].Value +
            (match.Groups["message"].Length == 0 ? string.Empty : Reset);
    }

    private static string ColorizeCommunicationInputEcho(string line)
    {
        var match = CommunicationInputEchoRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, line);
        }

        return Magenta +
            match.Groups["prefix"].Value +
            ClassicYellow +
            match.Groups["message"].Value +
            (match.Groups["message"].Length == 0 ? string.Empty : Reset);
    }

    private static string ColorizeDailyLogBanner(string line)
    {
        const string title = "OpenTW";
        var titleIndex = line.IndexOf(title, StringComparison.Ordinal);
        return BrightBlue + line[..titleIndex] +
            BrightCyan + title +
            BrightBlue + line[(titleIndex + title.Length)..] +
            Reset;
    }

    private static string ColorizeCommInputInstructions(string line)
    {
        var match = CommInputInstructionsRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        var prefix = match.Groups["prefix"].Value;
        var instruction = line[prefix.Length..];
        const string instructionBody = "<ENTER> to send line. Blank line to end transmission";
        var bodyStart = instruction.IndexOf(instructionBody, StringComparison.Ordinal);
        if (bodyStart < 0)
        {
            return (prefix.Length > 0 ? Magenta + prefix : string.Empty) +
                Green + instruction + Reset;
        }

        return (prefix.Length > 0 ? Magenta + prefix : string.Empty) +
            Green + instruction[..bodyStart] +
            BrightYellow + instructionBody +
            Green + instruction[(bodyStart + instructionBody.Length)..] +
            Reset;
    }

    private static string ColorizeIncomingRadioLine(string line)
    {
        var match = IncomingRadioLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Cyan, line);
        }

        return ClearLine +
            Cyan +
            match.Groups["channel"].Value +
            " " +
            Bold +
            match.Groups["trader"].Value +
            Cyan +
            match.Groups["gap"].Value +
            ClassicYellow +
            match.Groups["message"].Value +
            Reset;
    }

    private static string ColorizeCommStatus(string line)
    {
        if (line.Equals("Federation comm-link established, Captain.", StringComparison.Ordinal) ||
            line.Equals("Rerouting message to Galactic M.A.I.L. Server.", StringComparison.Ordinal))
        {
            return Wrap(BrightCyan, line);
        }

        if (CommRequestStatusRegex().Match(line) is { Success: true } request)
        {
            return Magenta + request.Groups["prefix"].Value +
                BrightCyan + request.Groups["name"].Value + Reset;
        }

        if (CommEstablishedStatusRegex().Match(line) is { Success: true } established)
        {
            return Green + established.Groups["prefix"].Value +
                BrightCyan + established.Groups["name"].Value + Reset;
        }

        if (CommHailingStatusRegex().Match(line) is { Success: true } hailing)
        {
            return BrightCyan + hailing.Groups["name"].Value +
                Green + hailing.Groups["suffix"].Value + Reset;
        }

        if (CommIncomingMessageRegex().Match(line) is { Success: true } message)
        {
            return BrightCyan + message.Groups["name"].Value +
                Green + " is" +
                BrightYellow + ": " + message.Groups["message"].Value + Reset;
        }

        if (CommTerminationStatusRegex().Match(line) is { Success: true } termination)
        {
            return BrightCyan + termination.Groups["name"].Value +
                Green + termination.Groups["suffix"].Value + Reset;
        }

        if (CommNotRespondingStatusRegex().Match(line) is { Success: true } notResponding)
        {
            return BrightCyan + notResponding.Groups["name"].Value +
                Magenta + " is not responding, Captain." + Reset;
        }

        return Wrap(Magenta, HighlightCommStatus(line, Magenta));
    }

    private static string ColorizeAtomicDetonatorPrompt(string line)
    {
        const string prefix = "<DANGER> ";
        var remainder = line[prefix.Length..];
        var answer = string.Empty;
        if (remainder.EndsWith(" Yes", StringComparison.Ordinal))
        {
            remainder = remainder[..^"Yes".Length];
            answer = "Yes";
        }
        else if (remainder.EndsWith(" No", StringComparison.Ordinal))
        {
            remainder = remainder[..^"No".Length];
            answer = "No";
        }

        return BrightBlinkingRed +
            prefix +
            Reset +
            Green +
            remainder +
            (answer.Length > 0 ? BrightCyan + answer : string.Empty) +
            Reset;
    }

    private static string ColorizeSelfDestructLine(string line)
    {
        if (BlindTransWarpDestroyedShipRegex().IsMatch(line))
        {
            return Wrap(BrightCyan, line);
        }

        return Wrap(ClassicGreen, line);
    }

    private static string ColorizePrefixedSectorLine(string line)
    {
        var match = PrefixedSectorLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, line);
        }

        return ClassicMagenta +
            "(" +
            (match.Groups["prefix"].Value == "*" ? BrightRed : BrightYellow) +
            match.Groups["prefix"].Value +
            Magenta +
            ") " +
            ColorizeSectorLine(match.Groups["sectorLine"].Value);
    }

    private static string ColorizeNavPointPortLine(string line)
    {
        var match = NavPointPortLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        var output = new StringBuilder(line.Length + 64)
            .Append("    ")
            .Append(Magenta)
            .Append("Ports   ")
            .Append(BrightYellow)
            .Append(": ")
            .Append(BrightCyan)
            .Append(match.Groups["name"].Value)
            .Append(BrightYellow)
            .Append(", ")
            .Append(Magenta)
            .Append("Class ")
            .Append(BrightCyan)
            .Append(match.Groups["class"].Value)
            .Append(' ')
            .Append(Magenta)
            .Append('(');

        AppendPortProductPattern(output, match.Groups["pattern"].Value);

        output.Append(Magenta).Append(')');
        if (match.Groups["stardock"].Success)
        {
            output.Append(Yellow).Append(match.Groups["stardock"].Value);
        }

        return output.Append(Reset).ToString();
    }

    private static void AppendPortProductPattern(StringBuilder output, string pattern)
    {
        if (pattern.Equals("Special", StringComparison.Ordinal))
        {
            output.Append(BrightCyan).Append(pattern);
            return;
        }

        string? currentColor = null;
        foreach (var product in pattern)
        {
            var color = product == 'S' ? BrightCyan : Green;
            if (!string.Equals(color, currentColor, StringComparison.Ordinal))
            {
                output.Append(color);
                currentColor = color;
            }

            output.Append(product);
        }
    }

    private static string ColorizeQuotedMessageLine(string line)
    {
        var match = QuotedMessageLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        var message = match.Groups["message"].Value;
        var coloredMessage = message.Length == 0
            ? string.Empty
            : ColorizeLine(message).Replace(
                ClearLine + CursorUpOneLine,
                ClearLine,
                StringComparison.Ordinal);
        return BrightBlueBackground + ">" + Reset + " " + coloredMessage;
    }

    private static string ColorizeBoxLine(string line)
    {
        if (line.Equals("º  Upgrade Starport Production   º", StringComparison.Ordinal) ||
            line.Equals("║  Upgrade Starport Production   ║", StringComparison.Ordinal))
        {
            return ClassicGreen +
                line[..3] +
                BrightCyan +
                "Upgrade Starport Production" +
                ClassicGreen +
                line[30..] +
                Reset;
        }

        if (StarportUpgradeMenuProductRegex().Match(line) is { Success: true } product)
        {
            return ClassicGreen +
                product.Groups["left"].Value +
                BrightYellow +
                product.Groups["choice"].Value +
                ClassicMagenta +
                product.Groups["body"].Value +
                BrightYellow +
                product.Groups["cost"].Value +
                ClassicMagenta +
                product.Groups["unit"].Value +
                ClassicGreen +
                product.Groups["right"].Value +
                Reset;
        }

        if (line.Equals("º   Choose 1, 2, 3 or Q to quit  º", StringComparison.Ordinal) ||
            line.Equals("║   Choose 1, 2, 3 or Q to quit  ║", StringComparison.Ordinal))
        {
            return ClassicGreen + line[..4] +
                ClassicMagenta + "Choose " +
                BrightYellow + "1" + ClassicMagenta + ", " +
                BrightYellow + "2" + ClassicMagenta + ", " +
                BrightYellow + "3" + ClassicMagenta + " or " +
                BrightYellow + "Q" + ClassicMagenta + " to quit  " +
                ClassicGreen + line[^1] + Reset;
        }

        var menuChoice = BoxMenuChoiceLineRegex().Match(line);
        if (menuChoice.Success)
        {
            var helpOrQuit = menuChoice.Groups["choice"].Value is "!" or "Q";
            return ClassicGreen +
                menuChoice.Groups["prefix"].Value +
                ClassicMagenta +
                "<" +
                (helpOrQuit ? BrightYellow : ClassicGreen) +
                menuChoice.Groups["choice"].Value +
                ClassicMagenta +
                "> " +
                (helpOrQuit ? BrightYellow : BrightCyan) +
                menuChoice.Groups["label"].Value +
                menuChoice.Groups["padding"].Value +
                ClassicGreen +
                menuChoice.Groups["suffix"].Value +
                Reset;
        }

        if (line.Equals("║       this planet           ║", StringComparison.Ordinal) ||
            line.Equals("º       this planet           º", StringComparison.Ordinal))
        {
            return ClassicGreen +
                line[..8] +
                BrightCyan +
                "this planet" +
                ClassicGreen +
                line[19..] +
                Reset;
        }

        var titleColon = line.IndexOf(':');
        if (titleColon >= 0 &&
            line.Length >= 2 &&
            line[0] is 'º' or '║' &&
            line[^1] is 'º' or '║')
        {
            return ClassicGreen +
                line[..titleColon] +
                BrightYellow +
                ":" +
                ClassicGreen +
                line[(titleColon + 1)..] +
                Reset;
        }

        var output = new StringBuilder(line.Length + line.Length / 2);

        foreach (var character in line)
        {
            if (character is 'É' or 'Í' or 'Ì' or '¹' or '»' or 'º' or 'È' or '¼' or
                '╔' or '═' or '╠' or '╣' or '╗' or '║' or '╚' or '╝' or
                '┌' or '─' or '┐' or '│' or '└' or '┘' or
                '├' or '┤' or '┬' or '┴' or '┼')
            {
                output.Append(ClassicGreen).Append(character);
            }
            else
            {
                output.Append(character);
            }
        }

        return ClassicGreen + HighlightAngleChoices(output.ToString(), ClassicGreen) + Reset;
    }

    private static string ColorizeStarportUpgradeCostLine(string line)
    {
        var match = StarportUpgradeCostLineRegex().Match(line);
        return ClassicGreen +
            match.Groups["prefix"].Value +
            BrightCyan +
            match.Groups["cost"].Value +
            ClassicGreen +
            match.Groups["middle"].Value +
            BrightYellow +
            match.Groups["product"].Value +
            Reset;
    }

    private static string ColorizeStarportUpgradeQuantityPrompt(string line)
    {
        var match = StarportUpgradeQuantityPromptRegex().Match(line);
        return ClassicMagenta +
            match.Groups["prompt"].Value +
            BrightYellow +
            match.Groups["limits"].Value +
            Reset;
    }

    private static string ColorizeCommerceReportTitle(string line)
    {
        var match = CommerceReportTitleRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(BrightYellow, HighlightNumbers(line, BrightYellow));
        }

        if (match.Groups["port"].Success)
        {
            return BrightYellow +
                "Commerce report for " +
                BrightCyan +
                match.Groups["port"].Value +
                BrightYellow +
                match.Groups["tail"].Value +
                Reset;
        }

        var tail = match.Groups["tail"].Value;
        const string buyHeading = "     You can buy:";
        var buyHeadingIndex = tail.LastIndexOf(buyHeading, StringComparison.Ordinal);
        if (buyHeadingIndex < 0)
        {
            return BrightYellow + "Commerce report for: " + ClassicCyan + tail + Reset;
        }

        return BrightYellow +
            "Commerce report for: " +
            ClassicCyan +
            tail[..buyHeadingIndex] +
            ClassicYellow +
            tail[buyHeadingIndex..] +
            Reset;
    }

    private static string ColorizeCommerceCredit(string line)
    {
        var match = CommerceCreditRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(ClassicGreen, line);
        }

        return ClassicGreen +
            match.Groups["prefix"].Value +
            BrightCyan +
            match.Groups["credits"].Value +
            Green +
            match.Groups["suffix"].Value +
            Reset;
    }

    private static string ColorizeClassZeroRefitRow(string line)
    {
        var match = ClassZeroRefitRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(ClassicGreen, line);
        }

        return ClassicGreen +
            match.Groups["choice"].Value +
            ClassicMagenta +
            match.Groups["label"].Value +
            BrightYellow +
            match.Groups["separator"].Value +
            ClassicCyan +
            match.Groups["price"].Value +
            ClassicMagenta +
            match.Groups["detail"].Value +
            BrightCyan +
            match.Groups["available"].Value +
            Reset;
    }

    private static string ColorizeClassZeroRefitPrompt(string line)
    {
        const string prompt = "Which item do you wish to buy? ";
        const string choices = "(A,B,C,Q,?) ";
        var choicesIndex = line.IndexOf(choices, StringComparison.Ordinal);
        if (choicesIndex < 0)
        {
            return Wrap(Magenta, line);
        }

        return Magenta +
            prompt +
            BrightYellow +
            choices +
            Magenta +
            line[(choicesIndex + choices.Length)..] +
            Reset;
    }

    private static string ColorizeClassZeroQuantityPrompt(string line)
    {
        var match = ClassZeroQuantityPromptRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return Green +
            match.Groups["prefix"].Value +
            BrightCyan +
            match.Groups["maximum"].Value +
            BrightYellow +
            match.Groups["default"].Value +
            Green +
            match.Groups["question"].Value +
            Reset;
    }

    private static string ColorizePortDockingLogEntry(string line)
    {
        var match = PortDockingLogEntryRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return BrightCyan +
            match.Groups["name"].Value +
            Green +
            " docked " +
            BrightCyan +
            match.Groups["days"].Value +
            Green +
            " day(s) ago." +
            Reset;
    }

    private static string ColorizeFederationTax(string line)
    {
        var match = FederationTaxRegex().Match(line);
        return BrightBlinkingRed +
            "Tax time!" +
            Reset +
            BrightCyan +
            " You are being taxed " +
            ClassicYellow +
            match.Groups["amount"].Value +
            ClassicCyan +
            " credits (5%)" +
            Reset;
    }

    private static string ColorizeFederationTaxAlignment(string line)
    {
        var match = FederationTaxAlignmentRegex().Match(line);
        return ClassicGreen +
            "For this generous contribution your alignment went up by " +
            BrightYellow +
            match.Groups["amount"].Value +
            Green +
            " point(s)." +
            Reset;
    }

    private static string ColorizeAngleChoiceLine(string line, string baseColor)
    {
        return Wrap(baseColor, HighlightAngleChoices(line, baseColor));
    }

    private static string ColorizePortMenuChoiceLine(string line)
    {
        var match = PortMenuChoiceLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(ClassicGreen, line);
        }

        return ClassicMagenta +
            "<" +
            ClassicGreen +
            match.Groups["choice"].Value +
            ClassicMagenta +
            ">" +
            ClassicGreen +
            " " +
            match.Groups["label"].Value +
            Reset;
    }

    private static string ColorizePortChoicePrompt(string line)
    {
        const string prefix = "Enter your choice ";
        const string defaultChoice = "[T]";
        var defaultIndex = line.IndexOf(defaultChoice, StringComparison.Ordinal);
        if (defaultIndex < 0)
        {
            return Wrap(Magenta, line);
        }

        return Magenta +
            prefix +
            BrightYellow +
            defaultChoice + " " +
            Magenta +
            line[(defaultIndex + defaultChoice.Length + 1)..] +
            Reset;
    }

    private static string ColorizeGlobalCommandLine(string line)
    {
        return Green +
            "<" +
            BrightYellow +
            line[1] +
            Green +
            ">" +
            line[3..] +
            Reset;
    }

    private static string ColorizeGameStatusLagLine(string line)
    {
        var match = GameStatusLagLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(ClassicMagenta, HighlightNumbers(line, ClassicMagenta));
        }

        return ClassicMagenta +
            match.Groups["label"].Value +
            BrightYellow +
            match.Groups["value"].Value +
            ClassicGreen +
            " ms" +
            BrightYellow +
            match.Groups["percent"].Value +
            Reset;
    }

    private static string ColorizeSingleLetterMenuLine(string line)
    {
        var match = SingleLetterMenuLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return BrightYellow +
            match.Groups["choice"].Value +
            Green +
            line[match.Groups["choice"].Length..].Replace(":", BrightYellow + ":" + Green, StringComparison.Ordinal) +
            Reset;
    }

    private static string ColorizeAvailableShipScanTitle(string line)
    {
        return Wrap(BrightCyan, line);
    }

    private static string ColorizePlanetaryTransporterDestinationPrompt(string line)
    {
        var match = PlanetaryTransporterDestinationPromptRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, HighlightPromptChoices(line, Magenta));
        }

        if (match.Groups["upgrade"].Success)
        {
            return Wrap(BrightGreen, line);
        }

        return Magenta +
            "Beam to what sector? (" +
            BrightYellow +
            "U" +
            Magenta +
            "=" +
            BrightCyan +
            match.Groups["range"].Value +
            Magenta +
            ") " +
            Reset;
    }

    private static string ColorizeFighterAlert(
        string line,
        Func<string, string?>? shipNameMarkupResolver)
    {
        var match = FighterAlertRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return ClearLine +
            (match.Groups["channel"].Success ? CursorUpOneLine : string.Empty) +
            (match.Groups["channel"].Success ? BrightYellow + "Deployed Fighters " : string.Empty) +
            Green + "Report Sector " +
            BrightYellow + match.Groups["sector"].Value +
            Green + ": " +
            ColorizeTraderName(match.Groups["trader"].Value) +
            Reset +
            ColorizeShipClass(match.Groups["ship"].Value, shipNameMarkupResolver) +
            Green + " entered sector." +
            Reset;
    }

    private static string ColorizeShipboardCombatNotification(string line)
    {
        var match = ShipboardCombatNotificationRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        var output = new StringBuilder()
            .Append(ClearLine)
            .Append(Green)
            .Append("Shipboard Computers ")
            .Append(ColorizeTraderName(match.Groups["attacker"].Value))
            .Append(Green)
            .Append("destroyed ");

        if (match.Groups["shields"].Success)
        {
            output
                .Append(BrightYellow)
                .Append(match.Groups["shields"].Value)
                .Append(Green)
                .Append(" shield points and ");
        }

        return output
            .Append(BrightYellow)
            .Append(match.Groups["fighters"].Value)
            .Append(Green)
            .Append(" fighters.")
            .Append(Reset)
            .ToString();
    }

    private static string ColorizeShipboardInterdictorNotification(string line)
    {
        var match = ShipboardInterdictorNotificationRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return ClearLine +
            Green +
            "Shipboard Computers The Interdictor Generator on " +
            BrightCyan +
            match.Groups["ship"].Value +
            Green +
            " prevented " +
            BrightCyan +
            match.Groups["target"].Value +
            Green +
            " from escaping on " +
            BrightYellow +
            match.Groups["date"].Value +
            Green +
            " at " +
            BrightYellow +
            match.Groups["time"].Value +
            Reset;
    }

    private static string ColorizeAlienMovementNotification(string line)
    {
        var match = AlienMovementNotificationRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return BrightCyan +
            match.Groups["name"].Value +
            " " +
            Green +
            "warps " +
            match.Groups["direction"].Value +
            " the sector." +
            Reset;
    }

    private static string ColorizeTowObserverMovementNotification(string line)
    {
        var match = TowObserverMovementNotificationRegex().Match(line);
        return !match.Success
            ? Wrap(Green, line)
            : BrightCyan +
                match.Groups["subject"].Value +
                Green +
                " (" +
                match.Groups["kind"].Value +
                " in tow) " +
                match.Groups["direction"].Value +
                " the sector with " +
                BrightCyan +
                match.Groups["tower"].Value +
                Green +
                "." +
                Reset;
    }

    private static string ColorizeCloakedTowObserverMovementNotification(string line)
    {
        var match = CloakedTowObserverMovementNotificationRegex().Match(line);
        return !match.Success
            ? Wrap(Green, line)
            : Green +
                "A cloaked ship " +
                match.Groups["direction"].Value +
                " the sector with " +
                BrightCyan +
                match.Groups["tower"].Value +
                Green +
                "." +
                Reset;
    }

    private static string ColorizeNamedSectorLaunchNotification(string line)
    {
        var match = NamedSectorLaunchNotificationRegex().Match(line);
        return !match.Success
            ? Wrap(Green, line)
            : BrightCyan +
                match.Groups["name"].Value +
                " " +
                Green +
                match.Groups["prefix"].Value +
                BrightCyan +
                match.Groups["device"].Value +
                Green +
                match.Groups["suffix"].Value +
                Reset;
    }

    private static string ColorizePhotonSectorNotification(string line)
    {
        var match = PhotonSectorNotificationRegex().Match(line);
        return !match.Success
            ? Wrap(Green, line)
            : Green +
                "A " +
                BrightCyan +
                "Photon Torpedo" +
                Green +
                match.Groups["action"].Value +
                Reset;
    }

    private static string ColorizeEtherProbeSectorNotification(string line)
    {
        var match = EtherProbeSectorNotificationRegex().Match(line);
        return !match.Success
            ? Wrap(Green, line)
            : Green +
                "An " +
                BrightCyan +
                "EtherProbe" +
                Green +
                match.Groups["action"].Value +
                Reset;
    }

    private static string ColorizePortExplosionNotification(string line)
    {
        var match = PortExplosionNotificationRegex().Match(line);
        return !match.Success
            ? Wrap(Green, line)
            : Green +
                "Port " +
                BrightCyan +
                match.Groups["port"].Value +
                Green +
                " just exploded, bathing the area in deadly radiation!" +
                Reset;
    }

    private static string ColorizeAlienAttackActivity(string line)
    {
        var match = AlienAttackActivityRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        var output = new StringBuilder()
            .Append(BrightCyan)
            .Append(match.Groups["ship"].Value)
            .Append(' ')
            .Append(Green);
        if (match.Groups["power"].Success)
        {
            output.Append(match.Groups["power"].Value);
        }
        else
        {
            output
                .Append("launches a wave of fighters at ");
            if (match.Groups["article"].Success)
            {
                output.Append(match.Groups["article"].Value);
            }

            output
                .Append(BrightCyan)
                .Append(match.Groups["target"].Value);
        }

        return output.Append(Reset).ToString();
    }

    private static string ColorizeAlienResourceActivity(string line)
    {
        var match = AlienResourceActivityRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return BrightCyan +
            match.Groups["name"].Value +
            " " +
            Green +
            match.Groups["action"].Value +
            Reset;
    }

    private static string ColorizeAlienDestructionActivity(string line)
    {
        var match = AlienDestructionActivityRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        if (match.Groups["pod"].Success)
        {
            return BrightCyan + "An Escape Pod " + Green +
                "warps out of this sector!" + Reset;
        }

        return BrightCyan + match.Groups["destruction"].Value + Green +
            " just exploded into a brilliant fireball!" + Reset;
    }

    private static string ColorizeTowedShipMovementNotification(string line)
    {
        var match = TowedShipMovementNotificationRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return BrightCyan +
            match.Groups["name"].Value +
            " " +
            Green +
            "(ship) enters the sector with you." +
            Reset;
    }

    private static string ColorizeTransWarpArrivalNotification(string line)
    {
        var match = TransWarpArrivalNotificationRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return BrightCyan +
            match.Groups["name"].Value +
            " " +
            Green +
            "appears in a brilliant flash of warp energies!" +
            Reset;
    }

    private static string ColorizeTransWarpDepartureNotification(string line)
    {
        var match = TransWarpDepartureNotificationRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return BrightCyan +
            match.Groups["name"].Value +
            Green +
            match.Groups["action"].Value +
            Reset;
    }

    private static string ColorizePlanetaryTransWarpNotification(string line)
    {
        var match = PlanetaryTransWarpNotificationRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        if (match.Groups["departure"].Success)
        {
            return Green +
                "Your scanners indicate that " +
                BrightCyan +
                match.Groups["departure"].Value +
                Green +
                " is no longer in this sector!" +
                Reset;
        }

        return BrightCyan +
            match.Groups["arrival"].Value +
            Green +
            " has just materialized from the void!" +
            Reset;
    }

    private static string ColorizeSectorOccupancyNotification(string line)
    {
        var match = SectorOccupancyNotificationRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        var action = match.Groups["action"].Value;
        if (action is "enters the tavern." or "exits the tavern.")
        {
            var verb = action.StartsWith("enters", StringComparison.Ordinal)
                ? "enters "
                : "exits ";
            return BrightCyan +
                match.Groups["name"].Value +
                " " +
                Green +
                verb +
                BrightCyan +
                "the tavern" +
                Green +
                "." +
                Reset;
        }

        return BrightCyan +
            match.Groups["name"].Value +
            " " +
            Green +
            match.Groups["action"].Value +
            Reset;
    }

    private static string ColorizeFighterAttackingAlert(string line)
    {
        var match = FighterAttackingAlertRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return ClearLine +
            (match.Groups["channel"].Success ? CursorUpOneLine : string.Empty) +
            (match.Groups["channel"].Success ? BrightYellow + "Deployed Fighters " : string.Empty) +
            Green + "Report Sector " +
            BrightYellow + match.Groups["sector"].Value +
            Green + ": " +
            ColorizeTraderName(match.Groups["trader"].Value) +
            Reset +
            Green + "is attacking!" +
            Reset;
    }

    private static string ColorizeFighterRetreatedAlert(string line)
    {
        var match = FighterRetreatedAlertRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return ClearLine +
            (match.Groups["channel"].Success ? CursorUpOneLine : string.Empty) +
            (match.Groups["channel"].Success ? BrightYellow + "Deployed Fighters " : string.Empty) +
            Green + "Report Sector " +
            BrightYellow + match.Groups["sector"].Value +
            Green + ": " +
            ColorizeTraderName(match.Groups["trader"].Value) +
            Reset +
            Green + "retreated." +
            Reset;
    }

    private static string ColorizeFighterDestroyedAlert(string line)
    {
        var match = FighterDestroyedAlertRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return ClearLine +
            ColorizeTraderName(match.Groups["trader"].Value) +
            Reset +
            Green + "destroyed " +
            BrightYellow + match.Groups["count"].Value +
            Green + " of your fighters in sector " +
            BrightYellow + match.Groups["sector"].Value +
            Reset;
    }

    private static string ColorizeFighterAttackLossAlert(string line)
    {
        var match = FighterAttackLossAlertRegex().Match(line);
        return Green + "Your " +
            (match.Groups["corporate"].Success ? "Corp's " : string.Empty) +
            "fighters in sector " +
            BrightYellow + match.Groups["sector"].Value +
            Green + " lost " +
            BrightYellow + match.Groups["count"].Value +
            Green + " " + match.Groups["action"].Value + " " +
            ColorizeTraderName(match.Groups["trader"].Value).TrimEnd() +
            Reset;
    }

    private static string ColorizePlanetaryQCannonAlert(string line)
    {
        var match = PlanetaryQCannonAlertRegex().Match(line);
        return Green + "Quasar Cannon on " +
            BrightYellow + match.Groups["planet"].Value +
            Green + " blasted " +
            ColorizeTraderName(match.Groups["trader"].Value) +
            Green + "for " +
            BrightYellow + match.Groups["damage"].Value +
            Green + " points (" +
            BrightYellow + match.Groups["scope"].Value +
            Green + ")" + Reset;
    }

    private static string ColorizePlanetaryDefenseKillAlert(string line)
    {
        var match = PlanetaryDefenseKillAlertRegex().Match(line);
        return Green + "Your fighters " +
            BlinkingRed + "DESTROYED " +
            ColorizeTraderName(match.Groups["trader"].Value).TrimEnd() +
            "'s" +
            Green + " ship!" +
            Reset;
    }

    private static string ColorizePlanetaryDefenseAlert(string line)
    {
        var match = PlanetaryDefenseAlertRegex().Match(line);
        if (match.Groups["reaction"].Success)
        {
            return Green + "Your fighters on planet " +
                BrightYellow + match.Groups["planet"].Value +
                Green + " lost " +
                BrightYellow + match.Groups["count"].Value +
                Green + " attacking " +
                ColorizeTraderName(match.Groups["trader"].Value) +
                Reset;
        }

        if (match.Groups["wipe"].Success)
        {
            return ColorizeTraderName(match.Groups["trader"].Value) +
                Green + match.Groups["wipe"].Value + " the Shields on " +
                BrightYellow + match.Groups["planet"].Value +
                Green + match.Groups["bang"].Value + Reset;
        }

        return ColorizeTraderName(match.Groups["trader"].Value) +
            Green + "destroyed " +
            BrightYellow + match.Groups["count"].Value +
            Green + " of your " + match.Groups["asset"].Value + " on planet " +
            BrightYellow + match.Groups["planet"].Value + Reset;
    }

    private static string ColorizePlanetaryCaptureAlert(string line)
    {
        var match = PlanetaryCaptureAlertRegex().Match(line);
        return ColorizeTraderName(match.Groups["name"].Value) +
            Green + match.Groups["action"].Value + " " +
            BrightYellow + match.Groups["planet"].Value + Reset;
    }

    private static string ColorizeMineDamageAlert(string line)
    {
        var match = MineDamageAlertRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return ClearLine +
            Green + "Your mines in " +
            BrightYellow + match.Groups["sector"].Value +
            Green + " did " +
            BrightYellow + match.Groups["damage"].Value +
            Green + " damage to " +
            ColorizeTraderName(match.Groups["trader"].Value) +
            Reset;
    }

    private static string ColorizeFederationDestroyedAlert(string line)
    {
        var match = FederationDestroyedAlertRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return (match.Groups["federation"].Success
                ? ClearLine + CursorUpOneLine + BrightYellow + "The Federation "
                : string.Empty) +
            Green +
            "We destroyed your" +
            (match.Groups["corporate"].Success ? " Corp's " : " ") +
            BrightYellow +
            match.Groups["count"].Value +
            Green +
            " " +
            match.Groups["asset"].Value +
            " in sector " +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            "." +
            Reset;
    }

    private static string ColorizeFederationQuasarDestroyedAlert(string line)
    {
        var match = FederationQuasarDestroyedAlertRegex().Match(line);
        return (match.Groups["federation"].Success
                ? ClearLine + CursorUpOneLine + BrightYellow + "The Federation "
                : string.Empty) +
            Green +
            "We destroyed the " +
            BrightYellow +
            "Quasar Cannon" +
            Green +
            " on " +
            BrightYellow +
            match.Groups["planet"].Value +
            Green +
            " in sector " +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            "." +
            Reset;
    }

    private static string ColorizeFederationTowAlert(string line)
    {
        var match = FederationTowAlertRegex().Match(line);
        return ClassicYellow +
            BrightYellow +
            "The Federation" +
            ClassicYellow +
            " towed you out of " +
            BrightYellow +
            "FedSpace" +
            ClassicYellow +
            " for violating " +
            (match.Groups["regulation"].Success
                ? BrightYellow + "U.F.P." + ClassicYellow + " regulation FS-32.4b"
                : "the limited armaments regulations") +
            Reset;
    }

    private static string ColorizeFederationRepossessionAlert(string line)
    {
        var match = FederationRepossessionAlertRegex().Match(line);
        return ClearLine +
            BrightYellow +
            "The Federation " +
            Green +
            "We repossessed " +
            BrightYellow +
            match.Groups["ship"].Value +
            Green +
            " which you abandoned in " +
            BrightYellow +
            "FedSpace" +
            Reset;
    }

    private static string ColorizeMixedCorporationExternAlert(string line)
    {
        var match = MixedCorporationExternAlertRegex().Match(line);
        return Green +
            match.Groups["reason"].Value +
            " your Experience went down by " +
            BrightYellow +
            match.Groups["loss"].Value +
            Reset;
    }

    private static string ColorizePromotionLine(string line)
    {
        var match = PromotionLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        var rank = match.Groups["rank"].Value;
        return Green +
            "You have been promoted to " +
            (EvilTraderRankTitles.Contains(rank) ? Red : BrightCyan) +
            rank +
            Green +
            "!" +
            Reset;
    }

    private static bool TryColorizeOnlineTraderLine(string line, out string colored)
    {
        foreach (var rank in TraderRankTitles)
        {
            if (!line.StartsWith(rank + " ", StringComparison.Ordinal))
            {
                continue;
            }

            var nameAndCorporation = line[(rank.Length + 1)..];
            var corporationMatch = CorporationTagRegex().Match(nameAndCorporation);
            var name = corporationMatch.Success
                ? corporationMatch.Groups["name"].Value
                : nameAndCorporation;
            var evil = EvilTraderRankTitles.Contains(rank);
            var output = new StringBuilder()
                .Append(evil ? BrightRed : ClassicGreen)
                .Append(rank)
                .Append(' ')
                .Append(evil ? ClassicCyan : BrightCyan)
                .Append(name);

            if (corporationMatch.Success)
            {
                output
                    .Append(' ')
                    .Append(ClassicDarkBlue)
                    .Append('[')
                    .Append(BrightCyan)
                    .Append(corporationMatch.Groups["corp"].Value)
                    .Append(ClassicDarkBlue)
                    .Append(']');
            }

            colored = output.Append(Reset).ToString();
            return true;
        }

        colored = string.Empty;
        return false;
    }

    private static string ColorizePlanetScanEntryRow(
        string line,
        Func<string, string?>? planetNameMarkupResolver)
    {
        const int expectedWidth = 77;
        if (line.Length != expectedWidth)
        {
            return Wrap(ClassicGreen, line);
        }

        var sector = line[..6];
        var marker = line[6..8];
        var planet = line[9..40];
        var planetClass = line[40..65];
        var citadel = line[65..];
        var planetSeparator = planet.IndexOf("   ", StringComparison.Ordinal);
        var registryLength = planetSeparator >= 0
            ? Math.Min(planetSeparator + 2, planet.Length)
            : planet.Length;

        var output = new StringBuilder()
            .Append(BrightMagenta)
            .Append(sector)
            .Append(ClassicCyan);

        if (marker.Contains('T'))
        {
            output
                .Append(marker[0])
                .Append(BrightWhite)
                .Append('T')
                .Append(ClassicCyan);
        }
        else
        {
            output.Append(marker);
        }

        output
            .Append(line[8])
            .Append(Magenta)
            .Append(planet[..registryLength])
            .Append(BrightCyan)
            .Append(planet[registryLength..]);

        var commaIndex = planetClass.IndexOf(", ", StringComparison.Ordinal);
        if (planetClass.StartsWith("Class ", StringComparison.Ordinal) && commaIndex > 6)
        {
            var classCode = planetClass[6..commaIndex];
            var classNameAndPadding = planetClass[(commaIndex + 2)..];
            var className = classNameAndPadding.TrimEnd();
            var padding = classNameAndPadding[className.Length..];

            output
                .Append(ClassicMagenta)
                .Append("Class ")
                .Append("\u001b[0;1;37;44m")
                .Append(classCode[0]);

            if (classCode.Length > 1)
            {
                output
                    .Append(Reset)
                    .Append(classCode[1..]);
            }

            output
                .Append(Magenta)
                .Append(", ")
                .Append(Reset)
                .Append(ColorizePlanetClassName(className, planetNameMarkupResolver))
                .Append(GreenOnBlack)
                .Append(padding)
                .Append(Reset);
        }
        else
        {
            output.Append(ClassicGreen).Append(planetClass);
        }

        var levelIndex = citadel.IndexOf("Level ", StringComparison.Ordinal);
        if (levelIndex >= 0)
        {
            output
                .Append(ClassicGreen)
                .Append(citadel[..(levelIndex + "Level ".Length)])
                .Append(BrightYellow)
                .Append(citadel[(levelIndex + "Level ".Length)..]);
        }
        else
        {
            output.Append(ClassicGreen).Append(citadel);
        }

        return output.Append(Reset).ToString();
    }

    private static string ColorizePlanetScanInventoryRow(string line)
    {
        const int expectedWidth = 77;
        if (line.Length != expectedWidth)
        {
            return Wrap(ClassicGreen, line);
        }

        return BrightRed + line[..6] +
            ClassicBlue + line[6..21] +
            Green + line[21..37] +
            BrightYellow + line[37..55] +
            ClassicRed + line[55..66] +
            Magenta + line[66..] +
            Reset;
    }

    private static string ColorizeTurnRecoveryAlert(string line)
    {
        var match = TurnRecoveryAlertRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, HighlightNumbers(line, Magenta));
        }

        return ClearLine +
            CursorUpOneLine +
            Magenta +
            "You recover " +
            BrightCyan +
            match.Groups["turns"].Value +
            Magenta +
            " of your turns." +
            Reset;
    }

    private static string ColorizeBlastingOff(string line)
    {
        var match = BlastingOffRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return Green + "Blasting off from " + BrightCyan + match.Groups["planet"].Value + Reset;
    }

    private static string ColorizePortProductRow(string line)
    {
        var match = PortProductRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return BrightCyan +
            match.Groups["product"].Value +
            Green +
            match.Groups["gap1"].Value +
            match.Groups["status"].Value +
            match.Groups["gap2"].Value +
            BrightCyan +
            match.Groups["quantity"].Value +
            Green +
            match.Groups["gap3"].Value +
            match.Groups["percent"].Value +
            BrightRed +
            match.Groups["percentSign"].Value +
            Cyan +
            match.Groups["gap4"].Value +
            match.Groups["onboard"].Value +
            Reset;
    }

    private static string ColorizePlanetLandingRow(string line)
    {
        var match = PlanetLandingRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return ClassicMagenta +
            match.Groups["leading"].Value +
            "<" +
            ClassicGreen +
            match.Groups["registry"].Value +
            ClassicMagenta +
            "> " +
            BrightCyan +
            match.Groups["name"].Value +
            ColorizePlanetLandingCitadel(match.Groups["citadel"].Value) +
            ClassicCyan +
            match.Groups["gap1"].Value +
            match.Groups["reaction"].Value +
            Green +
            "%" +
            match.Groups["gap2"].Value +
            BrightYellow +
            match.Groups["fighters"].Value +
            match.Groups["gap3"].Value +
            ColorizePlanetLandingQCannon(match.Groups["qcan"].Value) +
            Green +
            match.Groups["gap4"].Value +
            match.Groups["class"].Value +
            Reset;
    }

    private static string ColorizePlanetLandingCitadel(string value)
    {
        if (value.EndsWith("None", StringComparison.Ordinal))
        {
            return BrightYellow + value;
        }

        const string prefix = "Level ";
        return Yellow + prefix + Bold + value[prefix.Length..];
    }

    private static string ColorizePlanetLandingQCannon(string value)
    {
        if (value == "None")
        {
            return BrightYellow + value;
        }

        return ClassicCyan + value[..^1] + Green + "%";
    }

    private static string ColorizeSimplePlanetLandingRow(string line)
    {
        var match = SimplePlanetLandingRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return ClassicMagenta +
            match.Groups["leading"].Value +
            "<" +
            ClassicGreen +
            match.Groups["registry"].Value +
            ClassicMagenta +
            "> " +
            BrightCyan +
            match.Groups["name"].Value +
            Reset;
    }

    private static string ColorizeCitadelConstructionRequirement(string line)
    {
        var match = CitadelConstructionRequirementRegex().Match(line);
        var prefix = match.Groups["leading"].Value +
            BrightYellow +
            match.Groups["amount"].Value +
            Green;
        var label = match.Groups["label"].Value;

        return label switch
        {
            "units of Fuel Ore," => prefix + "units of " + BrightCyan + "Fuel Ore" + Green + "," + Reset,
            "units of Organics," => prefix + "units of " + BrightCyan + "Organics" + Green + "," + Reset,
            "units of Equipment and" => prefix + "units of " + BrightCyan + "Equipment" + Green + " and" + Reset,
            _ => prefix + label + Reset
        };
    }

    private static string ColorizePlanetTransferActionPrompt(string line)
    {
        var match = PlanetTransferActionPromptRegex().Match(line);
        return Magenta +
            "(" +
            BrightYellow +
            "L" +
            Magenta +
            ")eave or (" +
            BrightYellow +
            "T" +
            Magenta +
            ")ake " +
            match.Groups["kind"].Value +
            "? " +
            BrightYellow +
            match.Groups["default"].Value +
            " " +
            Cyan;
    }

    private static string ColorizePlanetTransferQuantityPrompt(string line)
    {
        var match = PlanetTransferQuantityPromptRegex().Match(line);
        return Magenta +
            match.Groups["prefix"].Value +
            BrightCyan +
            "[" +
            BrightYellow +
            match.Groups["maximum"].Value +
            BrightCyan +
            "]" +
            Magenta +
            match.Groups["suffix"].Value;
    }

    private static string ColorizePlanetMilitaryStatus(string line)
    {
        var match = PlanetMilitaryStatusRegex().Match(line);
        return ClassicYellow +
            match.Groups["prefix"].Value +
            BrightYellow +
            match.Groups["fighters"].Value +
            " " +
            ClassicYellow +
            match.Groups["suffix"].Value +
            Reset;
    }

    private static string ColorizePlanetMilitaryActionPrompt(string line)
    {
        var match = PlanetMilitaryActionPromptRegex().Match(line);
        return Magenta +
            "Do you wish to (" +
            BrightYellow +
            "L" +
            Magenta +
            ")eave or (" +
            BrightYellow +
            "T" +
            Magenta +
            ")ake Fighters? " +
            BrightYellow +
            "[T] (Q to Exit) " +
            Cyan +
            match.Groups["answer"].Value +
            Reset;
    }

    private static string ColorizePlanetMilitaryQuantityPrompt(string line)
    {
        var match = PlanetMilitaryQuantityPromptRegex().Match(line);
        return Magenta +
            match.Groups["prefix"].Value +
            BrightYellow +
            match.Groups["limit"].Value +
            " " +
            match.Groups["default"].Value +
            Magenta +
            " ? " +
            Reset;
    }

    private static string ColorizePlanetOwnerLine(string line)
    {
        var match = PlanetOwnerLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        var owner = match.Groups["owner"].Value;
        var ownerPrefix = owner.StartsWith(' ') ? " " : string.Empty;
        var ownerValue = ownerPrefix.Length == 0 ? owner : owner[1..];
        return match.Groups["leading"].Value +
            ClassicGreen +
            "Owned by:" +
            BrightCyan +
            ownerPrefix +
            ClassicYellow +
            ColorizeOwnerValue(ownerValue) +
            Reset;
    }

    private static string ColorizePlanetDisplayLine(
        string line,
        Func<string, string?>? planetNameMarkupResolver)
    {
        if (PlanetDisplayHeaderRegex().Match(line) is { Success: true } header)
        {
            return ClassicGreen +
                "Planet " +
                BrightYellow +
                "#" +
                ClassicCyan +
                header.Groups["registry"].Value +
                Green +
                " in sector " +
                BrightYellow +
                header.Groups["sector"].Value +
                Green +
                ":" +
                BrightCyan +
                header.Groups["name"].Value +
                Reset;
        }

        if (PlanetDisplayClassRegex().Match(line) is { Success: true } planetClass)
        {
            var suffix = planetClass.Groups["suffix"].Value;
            return ClassicMagenta +
                "Class " +
                "\u001b[0;1;37;44m" +
                planetClass.Groups["class"].Value +
                (suffix.Length > 0 ? Reset + suffix + ClassicMagenta : Magenta) +
                ", " +
                Reset +
                ColorizePlanetClassName(
                    planetClass.Groups["name"].Value,
                    planetNameMarkupResolver) +
                Green +
                Reset;
        }

        if (PlanetDisplayOwnerRegex().Match(line) is { Success: true } owner)
        {
            var label = owner.Groups["label"].Value;
            var value = owner.Groups["owner"].Value;
            if (label == "Created by:" && value.StartsWith(' '))
            {
                return ClassicMagenta +
                    label + " " +
                    BrightCyan +
                    ColorizeOwnerValue(value[1..]) +
                    Reset;
            }

            if (label == "Claimed by:" && value.StartsWith(' '))
            {
                return ClassicMagenta +
                    label +
                    BrightCyan +
                    " " +
                    ClassicYellow +
                    ColorizeOwnerValue(value[1..]) +
                    Reset;
            }

            return ClassicMagenta + label + BrightCyan + ColorizeOwnerValue(value) + Reset;
        }

        if (PlanetDisplayProductRowRegex().Match(line) is { Success: true } product)
        {
            return ClassicGreen +
                product.Groups["item"].Value +
                BrightYellow + product.Groups["colonists"].Value +
                Red + product.Groups["ratio"].Value +
                BrightBlue + product.Groups["daily"].Value +
                BrightCyan + product.Groups["planet"].Value +
                Magenta + product.Groups["ship"].Value +
                ClassicYellow + product.Groups["maximum"].Value +
                Reset;
        }

        if (PlanetDisplayCitadelRegex().Match(line) is { Success: true } citadel)
        {
            return ClassicYellow +
                "Planet has a level " +
                Bold + citadel.Groups["level"].Value + " " +
                Yellow +
                "Citadel, treasury contains " +
                Bold + citadel.Groups["credits"].Value +
                Yellow +
                " credits." +
                Reset;
        }

        if (PlanetDisplayMilitaryRegex().Match(line) is { Success: true } military)
        {
            return ClassicYellow +
                "Military reaction=" +
                Bold + military.Groups["reaction"].Value +
                Yellow +
                "%," +
                BrightCyan +
                " QCannon" +
                Yellow +
                " power=" +
                Bold + military.Groups["power"].Value +
                Yellow +
                "%, AtmosLvl=" +
                Bold + military.Groups["atmosphere"].Value +
                Yellow +
                "%, SectLvl=" +
                Bold + military.Groups["sector"].Value +
                Yellow +
                "%" +
                Reset;
        }

        if (TransporterPowerLineRegex().IsMatch(line))
        {
            return ColorizePlanetPowerLine(line);
        }

        if (PlanetDisplayShieldRegex().Match(line) is { Success: true } shield)
        {
            return shield.Groups["leading"].Value +
                ColorizePlanetShieldBlocks(resetFirst: false) +
                "  " +
                ClassicRed +
                "Planetary Defense Shielding Power Level " +
                BrightYellow +
                "= " +
                BrightCyan +
                shield.Groups["power"].Value +
                "  " +
                ColorizePlanetShieldBlocks(resetFirst: true) +
                Reset;
        }

        if (PlanetDisplayInterdictorRegex().Match(line) is { Success: true } interdictor)
        {
            return interdictor.Groups["leading"].Value +
                ClassicRed +
                "Planetary Interdictor Generator = " +
                BrightCyan +
                interdictor.Groups["state"].Value +
                Reset;
        }

        if (line.StartsWith("  Item    Colonists", StringComparison.Ordinal) ||
            line.StartsWith("           (1000s)", StringComparison.Ordinal))
        {
            return Wrap(ClassicGreen, line);
        }

        if (line.StartsWith(" -------  ---------", StringComparison.Ordinal))
        {
            return Wrap(ClassicMagenta, line);
        }

        return ColorizeLine(line);
    }

    private static string ColorizeOwnerValue(string owner)
    {
        if (owner.Length == 0)
        {
            return owner;
        }

        return CorporationTagAnywhereRegex().Replace(
            owner,
            match => ClassicDarkBlue + "[" + BrightCyan + match.Groups["corp"].Value + ClassicDarkBlue + "]");
    }

    private static string PlanetClassNameColor(string name)
    {
        if (name.Equals("Earth Type", StringComparison.OrdinalIgnoreCase))
        {
            return ClassicYellow;
        }

        if (name.Equals("Mountainous", StringComparison.OrdinalIgnoreCase))
        {
            return ClassicGreen;
        }

        if (name.Equals("Glacial", StringComparison.OrdinalIgnoreCase))
        {
            return BrightWhite;
        }

        if (name.Equals("Vaporous/Gaseous", StringComparison.OrdinalIgnoreCase))
        {
            return BrightBlueBackground;
        }

        if (name.Contains("Orion", StringComparison.OrdinalIgnoreCase))
        {
            return "\u001b[0;1;32;43m";
        }

        if (name.Contains("Tundra", StringComparison.OrdinalIgnoreCase))
        {
            return CyanOnWhite;
        }

        if (name.Contains("Organic Colony", StringComparison.OrdinalIgnoreCase))
        {
            return BrightCyanOnWhite;
        }

        if (name.Contains("Antares", StringComparison.OrdinalIgnoreCase))
        {
            return BrightBlackOnRed;
        }

        if (name.Contains("Vulcan", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Volcanic", StringComparison.OrdinalIgnoreCase))
        {
            return BrightRed;
        }

        if (name.Contains("Striking Distanc", StringComparison.OrdinalIgnoreCase))
        {
            return BrightRedBackground;
        }

        if (name.Contains("Desert", StringComparison.OrdinalIgnoreCase))
        {
            return BrightYellow;
        }

        if (name.Contains("Ocean", StringComparison.OrdinalIgnoreCase))
        {
            return BrightCyan;
        }

        if (name.Contains("Swamp", StringComparison.OrdinalIgnoreCase))
        {
            return BrightBlueOnGreen;
        }

        if (name.Contains("Romulan Colony", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Romulan Haven", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Mountain", StringComparison.OrdinalIgnoreCase))
        {
            return BrightBlue;
        }

        if (name.Contains("Gaia", StringComparison.OrdinalIgnoreCase))
        {
            return BrightGreen;
        }

        if (name.Contains("Terran", StringComparison.OrdinalIgnoreCase))
        {
            return ClassicGreen;
        }

        if (name.Contains("Arid", StringComparison.OrdinalIgnoreCase))
        {
            return ClassicRed;
        }

        if (name.Contains("Dead Colony", StringComparison.OrdinalIgnoreCase))
        {
            return BlackOnWhite;
        }

        if (name.Contains("Radiated", StringComparison.OrdinalIgnoreCase))
        {
            return BrightRedOnMagenta;
        }

        if (name.Contains("Barren", StringComparison.OrdinalIgnoreCase))
        {
            return BrightBlack;
        }

        if (name.Contains("Toxic", StringComparison.OrdinalIgnoreCase))
        {
            return YellowOnMagenta;
        }

        if (name.Contains("Earth", StringComparison.OrdinalIgnoreCase))
        {
            return Bold;
        }

        return ClassicGreen;
    }

    private static string ColorizePlanetClassName(
        string name,
        Func<string, string?>? planetNameMarkupResolver)
    {
        var markup = planetNameMarkupResolver?.Invoke(name);
        return string.IsNullOrEmpty(markup)
            ? PlanetClassNameColor(name) + name
            : ConvertTwNameMarkupToAnsiUsingDisplayText(markup, name);
    }

    private static string ColorizePlanetPowerLine(string line)
    {
        var match = TransporterPowerLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(BrightBlue, HighlightNumbers(line, BrightBlue));
        }

        return match.Groups["leading"].Value +
            ColorizePlanetPowerDecoration() +
            " " +
            BrightCyan +
            match.Groups["kind"].Value +
            Magenta +
            " power " +
            BrightYellow +
            "= " +
            BrightCyan +
            match.Groups["range"].Value +
            Green +
            " hops " +
            ColorizePlanetPowerDecoration() +
            Reset;
    }

    private static string ColorizePlanetPowerDecoration()
    {
        var decoration =
            BrightCyan + "-" +
            ClassicYellow + "=" +
            ClassicCyan + "-" +
            ClassicYellow + "=" +
            ClassicCyan + "-" +
            BlinkingRed + "=" +
            Reset +
            BrightCyan + "-" +
            ClassicYellow + "=" +
            ClassicCyan + "-";
        return decoration +
            ClassicYellow + "=" +
            ClassicCyan + "-";
    }

    private static string ColorizePlanetShieldBlocks(bool resetFirst)
    {
        return (resetFirst ? "\u001b[0;5;31;47m" : BlinkingRedOnWhite) +
            "█" +
            WhiteOnRed +
            "█" +
            Reset +
            BlinkingRedOnWhite +
            "█" +
            WhiteOnRed +
            "█" +
            Reset;
    }

    private static string ColorizeDeployedFighterReportRow(string line)
    {
        var match = DeployedFighterReportRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return Green +
            match.Groups["leading"].Value +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            match.Groups["gap1"].Value +
            BrightCyan +
            match.Groups["fighters"].Value +
            Green +
            match.Groups["gap2"].Value +
            Cyan +
            match.Groups["owner"].Value +
            Green +
            match.Groups["gap3"].Value +
            Yellow +
            match.Groups["type"].Value +
            Reset;
    }

    private static string ColorizeDeployedFighterScanRow(string line)
    {
        var match = DeployedFighterScanRowRegex().Match(line);
        return Green +
            match.Groups["leading"].Value +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            match.Groups["gap1"].Value +
            BrightCyan +
            match.Groups["fighters"].Value +
            Green +
            match.Groups["gap2"].Value +
            Cyan +
            match.Groups["owner"].Value +
            Green +
            match.Groups["gap3"].Value +
            Yellow +
            match.Groups["mode"].Value +
            Green +
            match.Groups["gap4"].Value +
            BrightCyan +
            match.Groups["tolls"].Value +
            Reset;
    }

    private static string ColorizeDeployedFighterScanTotal(string line)
    {
        var match = DeployedFighterScanTotalRegex().Match(line);
        return Green +
            match.Groups["leading"].Value +
            BrightCyan +
            match.Groups["fighters"].Value +
            Green +
            match.Groups["middle"].Value +
            BrightCyan +
            match.Groups["tolls"].Value +
            Green +
            match.Groups["suffix"].Value +
            Reset;
    }

    private static string ColorizeDeployedMineReportRow(string line)
    {
        var match = DeployedMineReportRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return Green +
            match.Groups["leading"].Value +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            match.Groups["gap1"].Value +
            BrightCyan +
            match.Groups["armid"].Value +
            Green +
            match.Groups["gap2"].Value +
            BrightCyan +
            match.Groups["limpet"].Value +
            Green +
            match.Groups["gap3"].Value +
            Cyan +
            match.Groups["owner"].Value +
            Reset;
    }

    private static string ColorizeDeployedMineScanRow(string line)
    {
        var match = DeployedMineScanRowRegex().Match(line);
        return Green +
            match.Groups["leading"].Value +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            match.Groups["gap1"].Value +
            BrightCyan +
            match.Groups["mines"].Value +
            Green +
            match.Groups["gap2"].Value +
            Cyan +
            match.Groups["owner"].Value +
            match.Groups["trailing"].Value +
            Reset;
    }

    private static string ColorizeActivatedLimpetScanRow(string line)
    {
        var match = ActivatedLimpetScanRowRegex().Match(line);
        return Green +
            match.Groups["leading"].Value +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            match.Groups["gap"].Value +
            Cyan +
            match.Groups["owner"].Value +
            match.Groups["trailing"].Value +
            Reset;
    }

    private static string ColorizeMineScanTotal(string line)
    {
        var match = MineScanTotalRegex().Match(line);
        return Green +
            match.Groups["leading"].Value +
            BrightCyan +
            match.Groups["total"].Value +
            Green +
            match.Groups["suffix"].Value +
            Reset;
    }

    private static string ColorizeCorporateAssetRow(string line)
    {
        var match = CorporateAssetRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return Green +
            match.Groups["name"].Value +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            match.Groups["gap1"].Value +
            BrightCyan +
            match.Groups["fighters"].Value +
            Green +
            match.Groups["gap2"].Value +
            BrightCyan +
            match.Groups["shields"].Value +
            Green +
            match.Groups["gap3"].Value +
            BrightCyan +
            match.Groups["mines"].Value +
            Green +
            match.Groups["gap4"].Value +
            BrightYellow +
            match.Groups["credits"].Value +
            Reset;
    }

    private static string ColorizeTraderRankingValueRow(
        string line,
        Func<string, string?>? shipNameMarkupResolver)
    {
        var match = TraderRankingValueRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        var valueColor = match.Groups["experience"].Value[0] == '-' ||
            match.Groups["alignment"].Value[0] == '-'
                ? BrightRed
                : Green;
        var corporationColor = match.Groups["corporation"].Value == "**" ? BrightBlue : Green;
        var ship = match.Groups["ship"].Value;
        var coloredShip = ship.Equals("# Ship Destroyed #", StringComparison.Ordinal)
            ? ClassicYellow + ship
            : ColorizeShipClass(ship, shipNameMarkupResolver, BrightCyan);

        return Green +
            match.Groups["rank"].Value +
            match.Groups["gap1"].Value +
            valueColor +
            match.Groups["experience"].Value +
            match.Groups["gap2"].Value +
            match.Groups["alignment"].Value +
            Green +
            match.Groups["gap3"].Value +
            corporationColor +
            match.Groups["corporation"].Value +
            Green +
            match.Groups["gap4"].Value +
            BrightCyan +
            match.Groups["name"].Value +
            Green +
            match.Groups["gap5"].Value +
            coloredShip +
            Reset;
    }

    private static string ColorizeTraderRankingTitleRow(
        string line,
        Func<string, string?>? shipNameMarkupResolver)
    {
        var match = TraderRankingTitleRowRegex().Match(line);
        var title = match.Groups["title"].Value;
        var corporationColor = match.Groups["corporation"].Value == "**" ? BrightBlue : Green;
        var ship = match.Groups["ship"].Value;
        return Green +
            match.Groups["rank"].Value +
            match.Groups["gap1"].Value +
            (EvilTraderRankTitles.Contains(title.TrimEnd()) ? BrightRed : Green) +
            title +
            Green +
            match.Groups["gap2"].Value +
            corporationColor +
            match.Groups["corporation"].Value +
            Green +
            match.Groups["gap3"].Value +
            BrightCyan +
            match.Groups["name"].Value +
            Green +
            match.Groups["gap4"].Value +
            (ship.Equals("# Ship Destroyed #", StringComparison.Ordinal)
                ? ClassicYellow + ship
                : ColorizeShipClass(ship, shipNameMarkupResolver, BrightCyan)) +
            Reset;
    }

    private static string ColorizeTraderRankThresholdRow(string line)
    {
        var match = TraderRankThresholdRowRegex().Match(line);
        var evil = EvilTraderRankTitles.Contains(match.Groups["leftTitle"].Value.TrimEnd());
        var titleColor = evil ? BrightRed : Green;
        return Magenta + "<" +
            BrightYellow + match.Groups["leftRank"].Value +
            Magenta + "> " +
            titleColor + match.Groups["leftTitle"].Value +
            BrightYellow + match.Groups["leftGap"].Value + match.Groups["leftExperience"].Value +
            Magenta + match.Groups["middle"].Value + "<" +
            BrightYellow + match.Groups["rightRank"].Value +
            Magenta + "> " +
            titleColor + match.Groups["rightTitle"].Value +
            BrightYellow + match.Groups["rightGap"].Value + match.Groups["rightExperience"].Value +
            Reset;
    }

    private static string ColorizeAvailableShipScanRow(
        string line,
        Func<string, string?>? shipNameMarkupResolver)
    {
        var match = AvailableShipScanRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return BrightBlue +
            match.Groups["leading"].Value +
            match.Groups["ship"].Value +
            Green +
            match.Groups["gap1"].Value +
            (match.Groups["owner"].Success ? Green : BrightCyan) +
            match.Groups["sector"].Value +
            (match.Groups["active"].Success
                ? BrightBlinkingRed + "+" + BrightYellow
                : Green) +
            match.Groups["gap2"].Value +
            BrightYellow +
            match.Groups["name"].Value +
            Green +
            match.Groups["ownerGap"].Value +
            (match.Groups["owner"].Success
                ? Magenta + match.Groups["owner"].Value + Green
                : string.Empty) +
            match.Groups["gap4"].Value +
            BrightCyan +
            match.Groups["fighters"].Value +
            Green +
            match.Groups["gap5"].Value +
            Yellow +
            match.Groups["shields"].Value +
            Green +
            match.Groups["gap6"].Value +
            Green +
            match.Groups["hops"].Value +
            Green +
            match.Groups["gap7"].Value +
            ColorizeShipClass(
                match.Groups["type"].Value,
                shipNameMarkupResolver,
                Green) +
            match.Groups["trailing"].Value +
            Reset;
    }

    private static string ColorizeDensityScanRow(string line)
    {
        var match = DensityScanRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        var hazard = int.Parse(match.Groups["navhaz"].Value, CultureInfo.InvariantCulture);
        var hazardColor = hazard > 10 ? BrightBlinkingRed : hazard > 0 ? BrightYellow : Magenta;
        return Green +
            "Sector" +
            match.Groups["gap1"].Value +
            (match.Groups["unexplored"].Success
                ? Magenta + "(" + BrightRed + match.Groups["sector"].Value + Magenta + ")"
                : BrightCyan + match.Groups["sector"].Value) +
            Green +
            match.Groups["gap2"].Value +
            "==>" +
            match.Groups["gap3"].Value +
            Magenta +
            match.Groups["density"].Value +
            Green +
            match.Groups["gap4"].Value +
            "Warps" +
            BrightCyan +
            match.Groups["colon1"].Value +
            BrightYellow +
            match.Groups["warps"].Value +
            Green +
            match.Groups["gap5"].Value +
            "NavHaz" +
            BrightCyan +
            match.Groups["colon2"].Value +
            hazardColor +
            match.Groups["navhaz"].Value +
            "%" +
            Green +
            match.Groups["gap6"].Value +
            "Anom" +
            BrightCyan +
            match.Groups["colon3"].Value +
            ColorizeDensityAnomaly(match.Groups["anom"].Value) +
            Reset;
    }

    private static string ColorizeDensityAnomaly(string value)
    {
        return value.Equals("No", StringComparison.OrdinalIgnoreCase)
            ? BrightYellow + value
            : value;
    }

    private static string ColorizeActiveShipScanRow(
        string line,
        Func<string, string?>? shipNameMarkupResolver)
    {
        var match = ActiveShipScanRowRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, HighlightNumbers(line, Green));
        }

        return Green +
            match.Groups["leading"].Value +
            BrightYellow +
            match.Groups["ship"].Value +
            Green +
            match.Groups["gap1"].Value +
            BrightYellow +
            match.Groups["sector"].Value +
            Green +
            match.Groups["gap2"].Value +
            Cyan +
            match.Groups["name"].Value +
            Green +
            match.Groups["gap3"].Value +
            ColorizeShipClass(
                match.Groups["type"].Value,
                shipNameMarkupResolver,
                BrightCyan) +
            Green +
            match.Groups["tail"].Value +
            Reset;
    }

    private static string ColorizeInfoLabelValueLine(string line)
    {
        var match = InfoLabelValueLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, HighlightNumbers(line, Magenta));
        }

        var label = match.Groups["label"].Value;
        var value = match.Groups["value"].Value;
        var colorizedValue = label switch
        {
            "Trader Name" => ClassicCyan + value,
            "Credits" => value,
            _ => ClassicCyan + ColorizeValue(value, ClassicCyan)
        };

        return ClassicMagenta +
            label +
            match.Groups["gap"].Value +
            BrightYellow +
            ": " +
            colorizedValue +
            Reset;
    }

    private static bool TryColorizeClassicInfoLine(
        string line,
        Func<string, string?>? shipNameMarkupResolver,
        long lowTurnsThreshold,
        out string result)
    {
        var corporation = InfoCorporationRegex().Match(line);
        if (corporation.Success)
        {
            result = Magenta + "Corp" + corporation.Groups["gap"].Value + BrightYellow + "# " +
                Green + corporation.Groups["number"].Value + BrightYellow + ", " +
                Green + corporation.Groups["name"].Value + Reset;
            return true;
        }

        var match = InfoLabelValueLineRegex().Match(line);
        if (!match.Success)
        {
            return TryColorizeTransporterShipDetailLine(line, shipNameMarkupResolver, out result);
        }
        var label = match.Groups["label"].Value;
        var value = match.Groups["value"].Value;
        var prefix = Magenta + label + match.Groups["gap"].Value + BrightYellow + ": ";
        switch (label)
        {
            case "Trader Name":
            case "Times Blown Up":
            case "Turns to Warp":
                result = prefix + Green + value + Reset;
                return true;
            case "Rank and Exp":
                var rank = InfoRankValueRegex().Match(value);
                if (!rank.Success) break;
                result = prefix + BrightCyan + rank.Groups["experience"].Value + Green + " points" +
                    BrightYellow + "," + Green + " Alignment" + BrightYellow + "=" +
                    BrightCyan + rank.Groups["alignment"].Value + BrightRed + " " +
                    rank.Groups["description"].Value + Reset;
                return true;
            case "Turns left":
                var color = value == "Unlimited" ? BrightRed :
                    TryParseInfoNumber(value, out var turns) && turns < lowTurnsThreshold ? BrightBlinkingRed : BrightCyan;
                result = prefix + color + value + Reset;
                return true;
            case "Credits":
            case "Tractor Beam":
                result = prefix + BrightCyan + value + Reset;
                return true;
        }
        return TryColorizeTransporterShipDetailLine(line, shipNameMarkupResolver, out result);
    }

    private static bool TryParseInfoNumber(string value, out long number) =>
        long.TryParse(value, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out number);

    private static bool TryColorizeTransporterShipDetailLine(
        string line,
        Func<string, string?>? shipNameMarkupResolver,
        out string result)
    {
        result = string.Empty;

        if (line.Equals("TransWarp Power", StringComparison.Ordinal))
        {
            result = Wrap(ClassicMagenta, line);
            return true;
        }

        if (line.StartsWith("  (Type 1 Jump): ", StringComparison.Ordinal) ||
            line.StartsWith("  (Type 2 Jump): ", StringComparison.Ordinal))
        {
            var colonIndex = line.IndexOf(':');
            var hopsIndex = line.LastIndexOf(" hops", StringComparison.Ordinal);
            if (colonIndex > 0 && hopsIndex > colonIndex)
            {
                result = ClassicMagenta +
                    line[..colonIndex] +
                    BrightYellow +
                    ": " +
                    BrightCyan +
                    line[(colonIndex + 2)..hopsIndex] +
                    ClassicGreen +
                    line[hopsIndex..] +
                    Reset;
                return true;
            }
        }

        var firstColonIndex = line.IndexOf(':');
        if (line.Length > 40 &&
            firstColonIndex > 0 &&
            firstColonIndex < 40 &&
            IsTransporterPairedDetailLabel(line[..firstColonIndex].TrimEnd()))
        {
            result = ColorizeTransporterDetailSegment(line[..40]) +
                ColorizeTransporterDetailSegment(line[40..]) +
                Reset;
            return true;
        }

        var match = InfoLabelValueLineRegex().Match(line);
        if (!match.Success || !IsTransporterDetailLabel(match.Groups["label"].Value))
        {
            return false;
        }

        var label = match.Groups["label"].Value;
        var labelPrefix = ClassicMagenta +
            label +
            match.Groups["gap"].Value +
            BrightYellow +
            ": ";
        var value = match.Groups["value"].Value;

        if (label is "Ship Name" or "Date Built")
        {
            result = labelPrefix + ClassicGreen + value + Reset;
            return true;
        }

        if (label.Equals("Ship Info", StringComparison.Ordinal))
        {
            var portedIndex = value.LastIndexOf(" Ported=", StringComparison.Ordinal);
            var killsIndex = value.LastIndexOf(" Kills=", StringComparison.Ordinal);
            if (portedIndex >= 0 && killsIndex > portedIndex)
            {
                result = labelPrefix +
                    ColorizeShipClass(value[..portedIndex], shipNameMarkupResolver, ClassicGreen) +
                    ClassicMagenta +
                    " Ported" + BrightYellow + "=" +
                    BrightCyan +
                    value[(portedIndex + " Ported=".Length)..killsIndex] +
                    ClassicMagenta +
                    " Kills" + BrightYellow + "=" +
                    BrightCyan +
                    value[(killsIndex + " Kills=".Length)..] +
                    Reset;
                return true;
            }

            result = labelPrefix + ClassicGreen + value + Reset;
            return true;
        }

        if (label.Equals("Interdictor ON", StringComparison.Ordinal))
        {
            result = labelPrefix +
                (value.Equals("Yes", StringComparison.Ordinal) ? BrightCyan : BrightRed) +
                value +
                Reset;
            return true;
        }

        if (label.Equals("Total Holds", StringComparison.Ordinal))
        {
            var colored = new StringBuilder(labelPrefix).Append(BrightCyan);
            var index = 0;
            foreach (Match cargo in InfoCargoEntryRegex().Matches(value))
            {
                colored.Append(value[index..cargo.Index]).Append(Green).Append(cargo.Groups["label"].Value)
                    .Append(BrightYellow).Append('=').Append(BrightCyan).Append(cargo.Groups["amount"].Value);
                index = cargo.Index + cargo.Length;
            }
            result = colored.Append(value[index..]).Append(Reset).ToString();
            return true;
        }

        if (label == "Fighters" && TryParseInfoNumber(value, out var fighters) && fighters < 10)
        {
            result = labelPrefix + BrightBlinkingRed + value + Reset;
            return true;
        }

        result = labelPrefix + BrightCyan + value + Reset;
        return true;
    }

    private static string ColorizeTransporterDetailSegment(string segment)
    {
        var colonIndex = segment.IndexOf(':');
        if (colonIndex < 0)
        {
            return segment;
        }

        return ClassicMagenta +
            segment[..colonIndex] +
            BrightYellow +
            ": " +
            BrightCyan +
            segment[(colonIndex + 2)..];
    }

    private static bool IsTransporterPairedDetailLabel(string label)
    {
        return label is
            "Armid Mines  T1" or
            "Photon Missiles" or
            "Genesis Torps" or
            "Atomic Detn." or
            "Cloaking Devices" or
            "Cloaking Device" or
            "Psychic Probe";
    }

    private static bool IsTransporterDetailLabel(string label)
    {
        return label is
            "Ship Name" or
            "Ship Info" or
            "Date Built" or
            "Current Sector" or
            "Total Holds" or
            "Fighters" or
            "Shield points" or
            "Fuel Ore" or
            "Organics" or
            "Equipment" or
            "Colonists" or
            "Photon Missiles" or
            "Armid Mines" or
            "Armid Mines  T1" or
            "Limpet Mines T2" or
            "Genesis Torps" or
            "Atomic Detn." or
            "Corbomite Level" or
            "Ether Probes" or
            "Cloaking Devices" or
            "Cloaking Device" or
            "Marker Beacons" or
            "Mine Disruptors" or
            "Psychic Probe" or
            "Planet Scanner" or
            "LongRange Scan" or
            "Interdictor ON";
    }

    private static string ColorizeShipSpecTitle(string line, Func<string, string?>? shipNameMarkupResolver)
    {
        var match = ShipSpecTitleRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Green, line);
        }

        return Green +
            match.Groups["leading"].Value +
            "Ship Category #" +
            BrightYellow +
            match.Groups["category"].Value +
            Green +
            "   Ship Class : " +
            ColorizeShipClass(match.Groups["shipClass"].Value, shipNameMarkupResolver, BrightCyan) +
            Reset +
            match.Groups["trailing"].Value +
            Reset;
    }

    private static string ColorizeCenteredShipClassTitle(string line, Func<string, string?>? shipNameMarkupResolver)
    {
        var name = line.Trim();
        var nameStart = line.IndexOf(name, StringComparison.Ordinal);
        var leading = line[..nameStart];
        var trailing = line[(nameStart + name.Length)..];
        if (string.IsNullOrEmpty(shipNameMarkupResolver?.Invoke(name)) &&
            !OpenTW.Core.OpenTwGame.DefaultShipClasses.Any(ship => ship.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            // This legacy matcher also recognizes unrelated centered scan headings.
            return BrightBlueBackground + leading + BrightCyan + name +
                BrightBlueBackground + trailing + Reset;
        }

        return Reset +
            leading +
            ColorizeShipClass(name, shipNameMarkupResolver, BrightCyan) +
            Reset +
            trailing +
            Reset;
    }

    private static string ColorizePlanetSpecTitle(string line, Func<string, string?>? planetNameMarkupResolver)
    {
        var match = PlanetSpecTitleRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(BrightBlueBackground, line);
        }

        var classText = match.Groups["class"].Value;
        var comma = classText.IndexOf(", ", StringComparison.Ordinal);
        var coloredClass = comma > 6
            ? Magenta + "Class " + "\u001b[0;1;37;44m" + classText[6] +
                Reset + classText[7..comma] + Magenta + ", " + Reset +
                ColorizePlanetClassName(classText[(comma + 2)..], planetNameMarkupResolver)
            : ClassicGreen + classText;
        return ClassicGreen +
            "Planet Category #" +
            BrightYellow +
            match.Groups["category"].Value +
            Reset + "  " + coloredClass +
            Reset;
    }

    private static string ColorizeLabelValueLine(string line)
    {
        var output = new StringBuilder(line.Length + line.Length / 2);
        var currentIndex = 0;
        var firstMatch = true;

        foreach (Match match in LabelValueRegex().Matches(line))
        {
            if (match.Index > currentIndex)
            {
                var separator = line[currentIndex..match.Index];
                if (firstMatch)
                {
                    output.Append(separator);
                }
                else
                {
                    // OpenTW leaves one column in the prior value color before
                    // switching the remaining field separator back to green.
                    output.Append(separator[0]).Append(Green).Append(separator[1..]);
                }
            }

            output
                .Append(match.Groups["label"].Value)
                .Append(BrightYellow)
                .Append(':')
                .Append(BrightCyan)
                .Append(match.Groups["gap"].Value)
                .Append(match.Groups["label"].Value.EndsWith("Odds", StringComparison.Ordinal)
                    ? ColorizeShipSpecOddsValue(match.Groups["value"].Value)
                    : match.Groups["value"].Value);

            currentIndex = match.Index + match.Length;
            firstMatch = false;
        }

        if (currentIndex < line.Length)
        {
            output.Append(line[currentIndex..]);
        }

        return Reset + ClassicGreen + output + Reset;
    }

    private static string ColorizeTimedPrompt(string line, string baseColor)
    {
        var output = new StringBuilder();
        output.Append(baseColor);

        var tlIndex = line.IndexOf("[TL=", StringComparison.Ordinal);
        if (tlIndex < 0)
        {
            return Wrap(baseColor, HighlightPromptChoices(line, baseColor));
        }

        output.Append(line[..tlIndex]).Append('[').Append(BrightYellow).Append("TL").Append(Yellow).Append('=');

        var timeStart = tlIndex + "[TL=".Length;
        var timeEnd = line.IndexOf(']', timeStart);
        if (timeEnd < 0)
        {
            output.Append(line[timeStart..]).Append(Reset);
            return output.ToString();
        }

        output.Append(BrightYellow).Append(line[timeStart..timeEnd]).Append(baseColor).Append(']');

        var sectorStart = line.IndexOf('[', timeEnd + 1);
        var sectorEnd = sectorStart >= 0 ? line.IndexOf(']', sectorStart + 1) : -1;
        if (sectorStart < 0 || sectorEnd < 0)
        {
            output.Append(HighlightPromptChoices(line[(timeEnd + 1)..], Magenta)).Append(Reset);
            return output.ToString();
        }

        output
            .Append(BrightWhite)
            .Append(line[(timeEnd + 1)..sectorStart])
            .Append(baseColor)
            .Append('[')
            .Append(BrightCyan)
            .Append(line[(sectorStart + 1)..sectorEnd])
            .Append(baseColor)
            .Append(']');

        output.Append(HighlightPromptChoices(line[(sectorEnd + 1)..], baseColor));
        output.Append(Reset);
        return output.ToString();
    }

    private static string ColorizeSectorLine(string line)
    {
        var match = SectorLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(BrightGreen, line);
        }

        return TwgsBoldGreen +
            match.Groups["label"].Value +
            TwgsYellow +
            ": " +
            TwgsCyan +
            match.Groups["sector"].Value +
            " " +
            ColorizeSectorRegion(match.Groups["region"].Value) +
            Reset;
    }

    private static string ColorizeSectorRegion(string region)
    {
        const string sectorRegionPrefix = "in ";
        const string unexploredSuffix = " (unexplored).";
        var suffix = region.EndsWith(unexploredSuffix, StringComparison.Ordinal)
            ? BrightBlack + unexploredSuffix
            : string.Empty;
        var normalizedRegion = suffix.Length > 0
            ? region[..^unexploredSuffix.Length]
            : region;

        if (!normalizedRegion.StartsWith(sectorRegionPrefix, StringComparison.Ordinal))
        {
            return Green + normalizedRegion + suffix;
        }

        var name = normalizedRegion[sectorRegionPrefix.Length..];
        if (name.StartsWith("uncharted space", StringComparison.Ordinal))
        {
            return Green + sectorRegionPrefix + ClassicBlue + name + suffix;
        }

        if (name.StartsWith("The Federation", StringComparison.Ordinal))
        {
            return Green + sectorRegionPrefix + Bold + name + suffix;
        }

        if (name.Contains(" Space", StringComparison.Ordinal))
        {
            return Green + sectorRegionPrefix + BrightYellow + name + suffix;
        }

        return Green + normalizedRegion + suffix;
    }

    private static string ColorizeWarpLine(string line)
    {
        const string prefix = "Warps to Sector(s) : ";
        var value = line[prefix.Length..];
        return Reset + TwgsBoldGreen + "Warps to Sector(s) " + TwgsYellow + ": " + ColorizeWarpList(value.TrimStart()) + Reset;
    }

    private static string ColorizeWarpingLine(string line)
    {
        var match = WarpingLineRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(Magenta, HighlightNumbers(line, Magenta));
        }

        return Magenta +
            "Warping to Sector " +
            BrightYellow +
            match.Groups["sector"].Value +
            Magenta +
            match.Groups["tail"].Value +
            Reset;
    }

    private static string ColorizeAutoWarpingLine(string line)
    {
        var match = AutoWarpingLineRegex().Match(line);
        return ClassicYellow +
            "Auto Warping to sector " +
            Bold +
            match.Groups["sector"].Value +
            Reset;
    }

    private static string ColorizeAutopilotArrivalLine(string line)
    {
        var match = AutopilotArrivalLineRegex().Match(line);
        return BrightCyan +
            "Arriving sector :" +
            BrightBlueBackground +
            match.Groups["sector"].Value +
            BrightCyanOnBlack +
            "  Autopilot disengaging." +
            Reset;
    }

    private static string ColorizeAutopilotStopPrompt(string line)
    {
        const string prefix = "Stop in this sector ";
        const string choices = "(Y,N,E,I,R,S,D,P,?) (?=Help) ";
        return BrightCyan +
            prefix +
            Yellow +
            choices +
            Yellow +
            "[N]" +
            BrightCyan +
            " ? " +
            Reset;
    }

    private static string ColorizeBlindTransWarpWarning(string line)
    {
        var match = BlindTransWarpWarningRegex().Match(line);
        return BrightBlinkingRed +
            "*** WARNING *** " +
            Reset +
            BrightYellow +
            "No locating beam found for sector " +
            ClassicCyan +
            match.Groups["sector"].Value +
            Reset;
    }

    private static string ColorizeShortestPathLine(string line)
    {
        var output = new StringBuilder(line.Length + line.Length / 2);
        output.Append(Green);
        var currentIndex = 0;

        foreach (Match match in ShortestPathPartRegex().Matches(line))
        {
            if (match.Index > currentIndex)
            {
                output.Append(line[currentIndex..match.Index]);
            }

            if (match.Groups["summary"].Success)
            {
                output.Append(Magenta).Append(match.Value).Append(Green);
            }
            else
            {
                output.Append(BrightYellow).Append(match.Value).Append(Green);
            }

            currentIndex = match.Index + match.Length;
        }

        if (currentIndex < line.Length)
        {
            output.Append(line[currentIndex..]);
        }

        output.Append(Reset);
        return output.ToString();
    }

    private static string ColorizeCoursePlotRow(string line)
    {
        var output = new StringBuilder();
        var index = 0;
        foreach (Match match in CoursePlotTokenRegex().Matches(line))
        {
            var color = match.Value == ">" ? BrightYellow
                : match.Value[0] == '(' ? BrightRed
                : match.Index == 0 ? Yellow : Green;
            output.Append(color).Append(line[index..match.Index]).Append(match.Value);
            index = match.Index + match.Length;
        }
        return output.Append(line[index..]).Append(Reset).ToString();
    }

    private static string ColorizeWarpList(string value)
    {
        var output = new StringBuilder(value.Length + value.Length / 2);
        var currentIndex = 0;
        foreach (Match match in WarpSectorTokenRegex().Matches(value))
        {
            if (match.Index > currentIndex)
            {
                output.Append(Green).Append(value[currentIndex..match.Index]);
            }

            output.Append(match.Value[0] == '('
                ? Magenta + "(" + BrightRed + match.Value[1..^1] + Magenta + ")"
                : BrightCyan + match.Value);
            currentIndex = match.Index + match.Length;
        }

        if (currentIndex < value.Length)
        {
            output.Append(Green).Append(value[currentIndex..]);
        }

        return output.ToString();
    }

    private static string ColorizeSectorField(string line)
    {
        var colon = line.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0)
        {
            return Wrap(Magenta, line);
        }

        var label = line[..colon];
        var value = line[(colon + 1)..];

        if (label is "Traders " or "Ships   ")
        {
            return Reset + TwgsYellow + label + TwgsBold + ":" + ColorizeSectorOccupantValue(value, true);
        }

        if (label is "Planets ")
        {
            return ColorizePlanetSectorField(label, value);
        }

        if (label is "Mines   ")
        {
            return ColorizeMineSectorField(label, value);
        }

        if (label is "NavHaz  ")
        {
            return ColorizeNavHazSectorField(label, value);
        }

        if (label is "Beacon  ")
        {
            return Reset + Magenta + label + BrightYellow + ":" + Red + value + Reset;
        }

        if (label is "Ports   ")
        {
            return ColorizePortSectorField(line);
        }

        if (label is "Fighters")
        {
            return ColorizeFighterSectorField(label, value);
        }

        var highlightedValue = HighlightNumbers(value, BrightCyan);
        highlightedValue = highlightedValue
            .Replace("[Defensive]", Yellow + "[Defensive]" + BrightCyan, StringComparison.Ordinal)
            .Replace("[Offensive]", Yellow + "[Offensive]" + BrightCyan, StringComparison.Ordinal)
            .Replace("[Toll]", Yellow + "[Toll]" + BrightCyan, StringComparison.Ordinal);

        return Reset + Magenta + label + BrightYellow + ":" + BrightCyan + highlightedValue + Reset;
    }

    private static string ColorizePortSectorField(string line)
    {
        var match = SectorPortFieldRegex().Match(line);
        if (!match.Success)
        {
            var value = line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..];
            return Reset + Magenta + "Ports   " + BrightYellow + ":" + BrightCyan + value + Reset;
        }

        var output = new StringBuilder(line.Length + 64)
            .Append(Reset)
            .Append(Magenta)
            .Append("Ports   ")
            .Append(BrightYellow)
            .Append(": ")
            .Append(BrightCyan)
            .Append(match.Groups["name"].Value)
            .Append(BrightYellow)
            .Append(", ")
            .Append(Magenta)
            .Append("Class ")
            .Append(BrightCyan)
            .Append(match.Groups["class"].Value)
            .Append(' ')
            .Append(Magenta)
            .Append('(');

        AppendPortProductPattern(output, match.Groups["pattern"].Value);
        output.Append(Magenta).Append(')');
        if (match.Groups["stardock"].Success)
        {
            output.Append(Yellow).Append(match.Groups["stardock"].Value);
        }

        return output.Append(Reset).ToString();
    }

    private static string ColorizeFighterSectorField(string label, string value)
    {
        var match = SectorFightersFieldRegex().Match(value);
        if (!match.Success)
        {
            return Reset + Magenta + label + BrightYellow + ":" + BrightCyan + value + Reset;
        }

        return Reset +
            Magenta + label +
            BrightYellow + ": " +
            BrightCyan + match.Groups["count"].Value +
            ColorizeSectorAssetOwner(match.Groups["owner"].Value, " ") + " " +
            Yellow + "[" + match.Groups["disposition"].Value + "]" +
            Reset;
    }

    private static string ColorizeSectorAssetOwner(string owner, string prefix = "")
    {
        // TWGS uses {-m} for controlled assets and {+y} for foreign ownership.
        var color = owner.Equals("yours", StringComparison.OrdinalIgnoreCase) ||
            owner.Equals("belong to your Corp", StringComparison.OrdinalIgnoreCase)
                ? Magenta
                : BrightYellow;
        var text = owner.Equals("Abandoned", StringComparison.OrdinalIgnoreCase)
            ? BrightRed + owner + BrightYellow
            : owner;
        return color + prefix + "(" + text + ")";
    }

    private static string ColorizeNavHazSectorField(string label, string value)
    {
        var percentEnd = value.IndexOf('%');
        var descriptionStart = value.IndexOf('(', Math.Max(0, percentEnd + 1));
        var descriptionEnd = value.LastIndexOf(')');
        if (percentEnd < 0 || descriptionStart < 0 || descriptionEnd < descriptionStart)
        {
            return Reset + Magenta + label + BrightYellow + ":" + BrightBlinkingRed + value + Reset;
        }

        return Reset +
            Magenta + label +
            BrightYellow + ":" +
            BrightBlinkingRed + value[..(percentEnd + 1)] +
            ClassicDarkBlue + value[(percentEnd + 1)..(descriptionStart + 1)] +
            Cyan + value[(descriptionStart + 1)..descriptionEnd] +
            ClassicDarkBlue + value[descriptionEnd..] +
            Reset;
    }

    private static string ColorizePlanetSectorField(string label, string value)
    {
        return Reset + Magenta + label + BrightYellow + ":" + BrightCyan + ColorizePlanetSectorValue(value);
    }

    private static string ColorizePlanetContinuationLine(string line)
    {
        const int leadingSpaces = 10;
        return BrightCyan + line[..leadingSpaces] + ColorizePlanetSectorValue(line[leadingSpaces..]);
    }

    private static string ColorizePlanetSectorValue(string value)
    {
        var output = new StringBuilder(value.Length + value.Length / 2);
        var currentIndex = 0;

        foreach (Match match in ShieldedPlanetRegex().Matches(value))
        {
            if (match.Index > currentIndex)
            {
                output.Append(ColorizeUnshieldedPlanetText(value[currentIndex..match.Index]));
            }

            output
                .Append(BrightRed)
                .Append("<<<< ")
                .Append(Green)
                .Append('(')
                .Append(BrightYellow)
                .Append(match.Groups["class"].Value)
                .Append(Green)
                .Append(") ")
                .Append(ClassicBlue)
                .Append(match.Groups["name"].Value)
                .Append(' ')
                .Append(BrightRed)
                .Append(">>>>")
                .Append(match.Groups["after"].Value);

            currentIndex = match.Index + match.Length;
        }

        if (currentIndex < value.Length)
        {
            output.Append(ColorizeUnshieldedPlanetText(value[currentIndex..]));
        }

        var highlighted = output.ToString();

        return highlighted + Reset;
    }

    private static string ColorizeUnshieldedPlanetText(string value)
    {
        if (value.Length == 0 || string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var leadingSpaces = value.Length - value.TrimStart().Length;
        return value[..leadingSpaces] + Green + HighlightPlanetClass(value[leadingSpaces..], Green);
    }

    private static string HighlightPlanetClass(string value, string baseColor)
    {
        return PlanetClassMarkerRegex().Replace(
            value,
            match => "(" + BrightYellow + match.Groups["class"].Value + baseColor + ")");
    }

    private static string ColorizeMineSectorField(string label, string value)
    {
        return Reset + Magenta + label + BrightYellow + ":" + ColorizeMineSectorValue(value);
    }

    private static string ColorizeMineContinuationLine(string line)
    {
        const int leadingSpaces = 8;
        return line[..leadingSpaces] + BrightYellow + ":" + ColorizeMineSectorValue(line[(leadingSpaces + 1)..]);
    }

    private static string ColorizeMineSectorValue(string value)
    {
        var match = SectorMinesFieldRegex().Match(value);
        if (!match.Success)
        {
            return value + Reset;
        }

        var highlighted = " " + BrightBlinkingRed + match.Groups["count"].Value + " " +
            Reset + Magenta + "(" + Green + "Type " +
            BrightYellow + match.Groups["type"].Value + " " +
            Green + match.Groups["name"].Value + Magenta + ")";
        if (match.Groups["owner"].Success)
        {
            highlighted += " " + ColorizeSectorAssetOwner(match.Groups["owner"].Value);
        }

        return highlighted + Reset;
    }

    private static string ColorizeSectorOccupantValue(string value, bool includeLeadingValue)
    {
        var text = value.TrimStart();
        var ownedByIndex = text.IndexOf(" [Owned by] ", StringComparison.Ordinal);
        var fightersIndex = text.LastIndexOf(", w/ ", StringComparison.Ordinal);

        if (ownedByIndex >= 0 && fightersIndex > ownedByIndex)
        {
            var shipName = text[..ownedByIndex];
            var owner = text[(ownedByIndex + " [Owned by] ".Length)..fightersIndex];
            var tail = text[fightersIndex..];
            return (includeLeadingValue ? " " : string.Empty) +
                Cyan +
                shipName +
                " " +
                Magenta +
                "[" +
                Red +
                "Owned by" +
                Magenta +
                "] " +
                Cyan +
                owner +
                ColorizeSectorFighterTail(tail);
        }

        if (fightersIndex >= 0)
        {
            var nameAndCorp = text[..fightersIndex];
            var tail = text[fightersIndex..];
            var output = new StringBuilder(text.Length + text.Length / 2);
            output.Append(includeLeadingValue ? " " : string.Empty);
            AppendColoredTraderWithCorporation(output, nameAndCorp);
            output.Append(ColorizeSectorFighterTail(tail));
            return output.ToString();
        }

        return (includeLeadingValue ? " " : string.Empty) + BrightCyan + text + Reset;
    }

    private static void AppendColoredTraderWithCorporation(StringBuilder output, string nameAndCorp)
    {
        var corpMatch = CorporationTagRegex().Match(nameAndCorp);
        if (!corpMatch.Success)
        {
            output.Append(BrightCyan).Append(nameAndCorp);
            return;
        }

        output
            .Append(BrightCyan)
            .Append(corpMatch.Groups["name"].Value)
            .Append(' ')
            .Append(ClassicDarkBlue)
            .Append('[')
            .Append(BrightCyan)
            .Append(corpMatch.Groups["corp"].Value)
            .Append(ClassicDarkBlue)
            .Append(']');
    }

    private static string ColorizeSectorFighterTail(string tail)
    {
        var match = SectorFighterTailRegex().Match(tail);
        if (!match.Success)
        {
            return Yellow + tail + Reset;
        }

        return Yellow +
            "," +
            Green +
            " w/ " +
            BrightYellow +
            match.Groups["fighters"].Value +
            Green +
            match.Groups["suffix"].Value +
            Reset;
    }

    private static string ColorizeAlienSectorField(string line)
    {
        var match = AlienSectorFieldRegex().Match(line);
        if (!match.Success)
        {
            return Wrap(BrightYellow, HighlightNumbers(line, BrightYellow));
        }

        var rawValue = match.Groups["value"].Value;
        var commaIndex = rawValue.IndexOf(',', StringComparison.Ordinal);
        if (commaIndex >= 0)
        {
            var name = rawValue[..commaIndex];
            var rest = HighlightNumbers(rawValue[(commaIndex + 1)..], Green);
            return Reset +
                TwgsYellow +
                match.Groups["label"].Value +
                match.Groups["padding"].Value +
                TwgsBold +
                ": " +
                TwgsCyan +
                Red +
                name +
                BrightYellow +
                "," +
                Green +
                rest +
                Reset;
        }

        return Reset +
            TwgsYellow +
            match.Groups["label"].Value +
            match.Groups["padding"].Value +
            TwgsBold +
            ": " +
            TwgsCyan +
            Red +
            rawValue +
            Reset;
    }

    private static string ColorizeAlienSectorContinuation(
        string line,
        Func<string, string?>? shipNameMarkupResolver)
    {
        var match = AlienSectorContinuationRegex().Match(line);
        var shipType = match.Groups["type"].Value;
        var coloredShipType = TryColorizeConfiguredShipClass(
            shipType,
            shipNameMarkupResolver,
            out var configuredShipType)
                ? configuredShipType
                : ColorizeShipClass(shipType, shipNameMarkupResolver, ClassicBlue);
        return ClassicGreen +
            match.Groups["leading"].Value +
            "in " +
            ClassicCyan +
            match.Groups["ship"].Value +
            ClassicGreen +
            " (" +
            coloredShipType +
            ClassicGreen +
            ")" +
            Reset;
    }

    private static string HighlightPromptChoices(string line, string baseColor)
    {
        var highlighted = DefaultChoiceRegex().Replace(
            line,
            match => "[" + BrightCyan + match.Groups["default"].Value + baseColor + "]");

        highlighted = PromptChoiceRegex().Replace(
            highlighted,
            match => BrightYellow + match.Groups["choice"].Value + baseColor);

        highlighted = EnterTokenRegex().Replace(
            highlighted,
            match => BrightYellow + match.Value + baseColor);

        return highlighted
            .Replace("(Y/N)", "(" + BrightYellow + "Y/N" + baseColor + ")", StringComparison.Ordinal)
            .Replace("(?=Help)", "(" + BrightYellow + "?=Help" + baseColor + ")", StringComparison.Ordinal)
            .Replace("(?=help)", "(" + BrightYellow + "?=help" + baseColor + ")", StringComparison.Ordinal);
    }

    private static string HighlightCommStatus(string line, string baseColor)
    {
        var highlighted = NumberRegex().Replace(line, match => BrightYellow + match.Value + baseColor);
        return EnterTokenRegex().Replace(highlighted, match => BrightYellow + match.Value + baseColor);
    }

    private static string HighlightAngleChoices(string line, string baseColor)
    {
        return AngleChoiceRegex().Replace(
            line,
            match => "<" + BrightYellow + match.Groups["choice"].Value + baseColor + ">");
    }

    private static string HighlightNumbers(string line, string baseColor)
    {
        return NumberRegex().Replace(line, match => BrightYellow + match.Value + baseColor);
    }

    private static bool TryColorizePortCrimeResult(string line, out string result)
    {
        const string stealPrefix = "You start your droids loading the cargo and...";
        const string robPrefix = "You connect to their control computer to siphon the funds out and...";
        const string success = "\b\b\b Success!";
        const string busted = "\b\b\b Suddenly you're Busted!\a\a\a";
        const string standaloneBust = "Suddenly you're Busted!\a\a\a";

        var operationPrefix = line.StartsWith(stealPrefix, StringComparison.Ordinal)
            ? stealPrefix
            : line.StartsWith(robPrefix, StringComparison.Ordinal)
                ? robPrefix
                : string.Empty;
        var outcome = operationPrefix.Length == 0 ? line : line[operationPrefix.Length..];

        if (outcome.Equals(success, StringComparison.Ordinal))
        {
            result = ClassicGreen + operationPrefix + "\b\b\b" + BrightBlinkingBlue + " Success!" + Reset;
            return true;
        }

        if (outcome.Equals(busted, StringComparison.Ordinal))
        {
            result = (operationPrefix.Length == 0 ? string.Empty : ClassicGreen + operationPrefix) +
                "\b\b\b" + BrightBlinkingRed + " Suddenly you're Busted!\a\a\a" + Reset;
            return true;
        }

        if (outcome.Equals(standaloneBust, StringComparison.Ordinal))
        {
            result = BrightBlinkingRed + standaloneBust + Reset;
            return true;
        }

        result = string.Empty;
        return false;
    }

    private static string ColorizeValue(string value, string baseColor)
    {
        var highlighted = NumberRegex().Replace(value, match => BrightYellow + match.Value + baseColor);
        highlighted = BooleanValueRegex().Replace(
            highlighted,
            match => ColorizeBoolean(match.Value, baseColor));
        return highlighted;
    }

    private static string ColorizeOddsValue(string value)
    {
        return OddsRatioRegex().Replace(
            value,
            match =>
                ColorizeValue(match.Groups["left"].Value, ClassicCyan) +
                Red +
                ":" +
                BrightCyan +
                match.Groups["right"].Value +
                ClassicCyan);
    }

    private static string ColorizeShipSpecOddsValue(string value)
    {
        return OddsRatioRegex().Replace(
            value,
            match =>
                match.Groups["left"].Value +
                Red +
                ":" +
                BrightCyan +
                match.Groups["right"].Value);
    }

    private static string ColorizeBoolean(string value, string baseColor)
    {
        return value.Equals("Yes", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("True", StringComparison.OrdinalIgnoreCase)
            ? BrightGreen + value + baseColor
            : BrightRed + value + baseColor;
    }

    private static string ColorizeTraderName(string value)
    {
        foreach (var prefix in AlienNamePrefixes)
        {
            if (value.StartsWith(prefix + " ", StringComparison.Ordinal))
            {
                return BrightCyan + BrightYellow + prefix + BrightCyan + value[prefix.Length..] + " ";
            }
        }

        return BrightCyan + value + " ";
    }

    private static string ColorizeShipClass(
        string value,
        Func<string, string?>? shipNameMarkupResolver,
        string? fallbackColor = null)
    {
        if (TryColorizeConfiguredShipClass(
                value,
                shipNameMarkupResolver,
                out var configuredShipClass))
        {
            return configuredShipClass;
        }

        return value switch
        {
            "StarMaster" => BrightCyan + value,
            "Dragon Super Nova" => BrightRed + value,
            ">>> Dragon Knight <<<" => BrightYellow + value,
            "Missile Frigate" => Yellow + value,
            "Treasure Tram" => BrightBlue + value,
            "Dragon Nebula" => "\u001b[0;34;47m" + value + GreenOnBlack,
            "Subterfuge Mantis" or "Subterfuge Enterra" => ClassicBlue + value,
            "Ascian Boat of Humility" or "Ascian Troller" => ClassicRed + value,
            _ => (fallbackColor ?? BrightRed) + value
        };
    }

    private static bool TryColorizeConfiguredShipClass(
        string value,
        Func<string, string?>? shipNameMarkupResolver,
        out string colored)
    {
        foreach (var start in GetShipNameCandidateStarts(value))
        {
            var candidate = value[start..];
            var markup = shipNameMarkupResolver?.Invoke(candidate);
            if (string.IsNullOrEmpty(markup))
            {
                continue;
            }

            var prefix = value[..start];
            colored = ColorizeShipDisplayPrefix(prefix) +
                ConvertTwNameMarkupToAnsi(markup!, candidate);
            return true;
        }

        colored = string.Empty;
        return false;
    }

    private static IEnumerable<int> GetShipNameCandidateStarts(string value)
    {
        yield return 0;
        for (var index = 0; index < value.Length - 1; index++)
        {
            if (value[index] == ' ')
            {
                yield return index + 1;
            }
        }
    }

    private static string ColorizeShipDisplayPrefix(string prefix)
    {
        if (prefix.Length == 0)
        {
            return string.Empty;
        }

        var trimmed = prefix.TrimEnd();
        return Reset + Red + trimmed + Green + prefix[trimmed.Length..];
    }

    private static string ConvertTwNameMarkupToAnsi(string markup, string fallbackText)
    {
        if (markup.Length == 0)
        {
            return fallbackText;
        }

        var output = new StringBuilder(markup.Length + 16);
        for (var index = 0; index < markup.Length;)
        {
            if (markup[index] == '{')
            {
                var end = markup.IndexOf('}', index + 1);
                if (end >= 0 && end - index <= 8)
                {
                    AppendTwNameMarkupAnsi(output, markup[(index + 1)..end]);
                    index = end + 1;
                    continue;
                }
            }

            var nextMarkup = markup.IndexOf('{', index);
            var length = (nextMarkup < 0 ? markup.Length : nextMarkup) - index;
            output.Append(markup, index, length);
            index += length;
        }

        return output.Length == 0 ? fallbackText : output.ToString();
    }

    private static string ConvertTwNameMarkupToAnsiUsingDisplayText(string markup, string displayText)
    {
        if (markup.Length == 0)
        {
            return displayText;
        }

        var output = new StringBuilder(markup.Length + 16);
        var displayIndex = 0;
        for (var index = 0; index < markup.Length;)
        {
            if (markup[index] == '{')
            {
                var end = markup.IndexOf('}', index + 1);
                if (end >= 0 && end - index <= 8)
                {
                    AppendTwNameMarkupAnsi(output, markup[(index + 1)..end]);
                    index = end + 1;
                    continue;
                }
            }

            var nextMarkup = markup.IndexOf('{', index);
            var sourceLength = (nextMarkup < 0 ? markup.Length : nextMarkup) - index;
            var displayLength = Math.Min(sourceLength, displayText.Length - displayIndex);
            if (displayLength > 0)
            {
                output.Append(displayText, displayIndex, displayLength);
                displayIndex += displayLength;
            }
            index += sourceLength;
        }

        if (displayIndex < displayText.Length)
        {
            output.Append(displayText, displayIndex, displayText.Length - displayIndex);
        }

        return output.ToString();
    }

    private static void AppendTwNameMarkupAnsi(StringBuilder output, string markup)
    {
        foreach (var command in markup)
        {
            var code = command switch
            {
                'N' => 0,
                '+' => 1,
                '-' => 22,
                'F' => 5,
                'f' => 25,
                'k' => 30,
                'r' => 31,
                'g' => 32,
                'y' => 33,
                'b' => 34,
                'm' => 35,
                'c' => 36,
                'w' => 37,
                'K' => 40,
                'R' => 41,
                'G' => 42,
                'Y' => 43,
                'B' => 44,
                'M' => 45,
                'C' => 46,
                'W' => 47,
                _ => -1
            };
            if (code >= 0)
            {
                output.Append("\u001b[").Append(code).Append('m');
            }
        }
    }

    private static string Wrap(string ansi, string text)
    {
        return ansi + text + Reset;
    }

    private static readonly string[] AlienNamePrefixes =
    [
        "Ascian Wanderer",
        "Black Dragon",
        "Blacl Dragons",
        "Ferrengi",
        "Gold Dragon",
        "Green Dragon",
        "Iraqi",
        "Red Dragon",
        "SubterFuge"
    ];

    private static readonly string[] TraderRankTitles =
    [
        "Chief Warrant Officer",
        "Lieutenant Commander",
        "Enemy of Humankind",
        "Enemy of the People",
        "Private 1st Class",
        "Nuisance 3rd Class",
        "Nuisance 2nd Class",
        "Nuisance 1st Class",
        "Smuggler 3rd Class",
        "Smuggler 2nd Class",
        "Smuggler 1st Class",
        "Notorious Pirate",
        "Galactic Scourge",
        "Heinous Overlord",
        "Infamous Pirate",
        "Smuggler Savant",
        "Gunnery Sergeant",
        "Lance Corporal",
        "Sergeant Major",
        "Staff Sergeant",
        "Warrant Officer",
        "Enemy of the State",
        "Menace 3rd Class",
        "Menace 2nd Class",
        "Menace 1st Class",
        "Lieutenant J.G.",
        "Fleet Admiral",
        "Rear Admiral",
        "Vice Admiral",
        "Dread Pirate",
        "1st Sergeant",
        "Prime Evil",
        "Lieutenant",
        "Commodore",
        "Commander",
        "Annoyance",
        "Terrorist",
        "Corporal",
        "Civilian",
        "Sergeant",
        "Captain",
        "Admiral",
        "Private",
        "Robber",
        "Pirate",
        "Ensign"
    ];

    private static readonly HashSet<string> EvilTraderRankTitles =
    [
        "Annoyance",
        "Nuisance 3rd Class",
        "Nuisance 2nd Class",
        "Nuisance 1st Class",
        "Menace 3rd Class",
        "Menace 2nd Class",
        "Menace 1st Class",
        "Smuggler 3rd Class",
        "Smuggler 2nd Class",
        "Smuggler 1st Class",
        "Smuggler Savant",
        "Robber",
        "Terrorist",
        "Infamous Pirate",
        "Notorious Pirate",
        "Dread Pirate",
        "Pirate",
        "Galactic Scourge",
        "Enemy of the State",
        "Enemy of the People",
        "Enemy of Humankind",
        "Heinous Overlord",
        "Prime Evil"
    ];

    [GeneratedRegex(@"^<[^>]+>$", RegexOptions.CultureInvariant)]
    private static partial Regex StandaloneHeadingRegex();

    [GeneratedRegex("""^".+"(?:, a ghostly voice says\.|, .+ (?:states|chuckles|screams)\.|, (?:screams|exclaims|swears|cries|warns|shouts|states|says|yells|growls|slings|pledges|asks|laughs|admonishes|threatens|extolls|spits|taunts|curses|calls|berates|sputters|whines) .+\.)$""", RegexOptions.CultureInvariant)]
    private static partial Regex AlienDefeatOathRegex();

    [GeneratedRegex(@"^All systems ready for assault on Star Port .+$", RegexOptions.CultureInvariant)]
    private static partial Regex PortAssaultReadyRegex();

    [GeneratedRegex(@"^(?:Captain!@!@!  That's a massive port!  We don't stand a chance!|You don't really want to do this do you\?|It's huge Captain!  We're in trouble!)$", RegexOptions.CultureInvariant)]
    private static partial Regex PortAttackWarningRegex();

    [GeneratedRegex(@"^This port has a defensive rating of \d[\d,]*(?:\.\d+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex PortDefenseRatingRegex();

    [GeneratedRegex(@"^(?<description>(?:No|Class [1-5]) shielding evident)(?<separator>, )(?<armament>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PortDefenseDescriptionRegex();

    [GeneratedRegex(@"^You have (?<fighters>\d[\d,]*) fighters and (?<shields>\d[\d,]*) shields left\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PortAttackStatusRegex();

    [GeneratedRegex(@"^Incoming laser barrage from (?<port>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex IncomingPortBarrageRegex();

    [GeneratedRegex(@"^(?:For attacking this port your alignment went down by \d[\d,]* point\(s\)\.|You lost \d[\d,]* fighter\(s\)|For destroying this StarPort you receive \d[\d,]* experience point\(s\)\.|The console reports damages of \d[\d,]* battle points!|\d[\d,]* K3-A Fighters destroyed by the blast!)$", RegexOptions.CultureInvariant)]
    private static partial Regex PortAttackProgressRegex();

    [GeneratedRegex(@"^<(?:Computer activated|Computer deactivated|Preparing ship to land on planet surface|Atmospheric maneuvering system engaged)>$", RegexOptions.CultureInvariant)]
    private static partial Regex NoticeHeadingRegex();

    [GeneratedRegex(@"^(?<leading>\s*)--<(?<title>\s+Available (?:Ship Scan|Ships in (?:Orbit|Sector))\s+)>--(?<trailing>\s*)$", RegexOptions.CultureInvariant)]
    private static partial Regex AvailableShipScanTitleRegex();

    [GeneratedRegex(@"^(?: {0,6}\d{1,7}){1,6}$", RegexOptions.CultureInvariant)]
    private static partial Regex AvoidedSectorRowRegex();

    [GeneratedRegex(@"^(?<leading>\s*)-=-=-=-=-=- (?<kind>TransWarp|TransPort) power = (?<range>\d[\d,]*) hops -=-=-=-=-=-$", RegexOptions.CultureInvariant)]
    private static partial Regex TransporterPowerLineRegex();

    [GeneratedRegex(@"^Beam to what sector\? \(U=(?:(?<range>\d[\d,]*)|(?<upgrade>Upgrade Q=Quit))\) $", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryTransporterDestinationPromptRegex();

    [GeneratedRegex(@"^\s*-=-=-=-=-=-=-=-=-=- OpenTW -=-=-=-=-=-=-=-=-=-", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogBannerRegex();

    [GeneratedRegex(@"^<[^>]> (?:Federation Comm-Link|Sub-Space Radio|Hailing Frequencies|Who's Playing|Game Status|Quick-stats|Toggle Comm Silence|Enter Computer Interrogation Mode \(CIM\)|Toggle Screen Pauses|Toggle Online Auto Flee|Cleanup Mailbox|Show Game Access|List All Globals)$", RegexOptions.CultureInvariant)]
    private static partial Regex GlobalCommandLineRegex();

    [GeneratedRegex(@"^(?<label>(?:Average|Maximum) Interval Lag:\s+|Event Lag:\s+)(?<value>\d+) ms(?<percent> \(\d+%\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex GameStatusLagLineRegex();

    [GeneratedRegex(@"^(?:Pausing is (?:enabled|disabled)|Online Auto Flee is (?:enabled|disabled)|Silencing all messages|Displaying all messages)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex GlobalPreferenceStatusRegex();

    [GeneratedRegex(@"^(?<prefix>Enter the beginning date you wish to read from\. Today is )(?<date>\d{2}/\d{2}/\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogDatePromptRegex();

    [GeneratedRegex(@"^-- (?<date>\d{2}/\d{2}/\d{2}) -- (?<time>\d{2}:\d{2}:\d{2} [AP]M) --$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogStampRegex();

    [GeneratedRegex(@"^An unstable planetary mass was detected in sector (?<sector>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogUnstablePlanetaryMassRegex();

    [GeneratedRegex(@"^(?<trader>.+?) DESTROYED the Star Port in sector (?<sector>\d+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogPortDestructionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) was awarded a Federal Commission\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogFederalCommissionRegex();

    [GeneratedRegex(@"^The Federation hereby posts a reward of (?<amount>\d[\d,]*) credits$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogFederationRewardRegex();

    [GeneratedRegex(@"^  for the destruction of (?<trader>.+) ship!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogFederationRewardTargetRegex();

    [GeneratedRegex(@"^(?!Your fighters )(?<attacker>.+?) DESTROYED (?<target>.+?)'s (?<ship>.+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogShipDestructionRegex();

    [GeneratedRegex(@"^(?<attacker>.+?) captured (?<target>.+?)'s (?<ship>.+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogShipCaptureRegex();

    [GeneratedRegex(@"^(?<trader>.+?) surrendered (?<ship>.+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogShipSurrenderRegex();

    [GeneratedRegex(@"^(?<trader>.+?)'s (?<ship>.+?) was destroyed by atomic fusion!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogAtomicFusionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) GOT BLOWN UP TOO!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogPlanetCollisionDeathRegex();

    [GeneratedRegex(@"^(?<trader>.+?)'s (?<ship>.+?) was destroyed by mines!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogAlienMineDestructionRegex();

    [GeneratedRegex(@"^(?<attacker>.+?) took radiation damage attacking (?<target>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogCorbomiteRadiationRegex();

    [GeneratedRegex(@"^(?<trader>.+?)'s (?<ship>.+?) was destroyed by a Corbomite Reaction!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogAlienCorbomiteDestructionRegex();

    [GeneratedRegex(@"^(?<target>.+?) was attacked by (?<owner>.+)'s fighters!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogDeployedFighterAttackRegex();

    [GeneratedRegex(@"^(?<trader>.+?)'s (?<ship>.+?) was destroyed by (?<owner>.+)'s fighters!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogAlienSectorFighterDestructionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) was blasted by a Quasar Cannon!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogQCannonBlastRegex();

    [GeneratedRegex(@"^(?<trader>.+?) destroyed the Shields on (?<planet>.+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogPlanetShieldDestructionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) (?<action>was defeated invading|invaded) (?<planet>.+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogPlanetInvasionRegex();

    [GeneratedRegex(@"^(?<trader>.+?)'s ship was destroyed while invading (?<planet>.+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogAlienPlanetaryDestructionRegex();

    [GeneratedRegex(@"^(?<trader>.+?)'s (?<ship>.+?) was destroyed (?<cause>by a Quasar Cannon|by Armid mines|by collision with a Navigational Hazard)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogEnvironmentalDestructionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) DESTROYED the planet (?<planet>.+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogPlanetDestructionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) created a Trading Corp under the name of (?<corporation>.+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogCorporationCreationRegex();

    [GeneratedRegex(@"^(?<trader>.+?) joined up with (?<corporation>.+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogCorporationJoinRegex();

    [GeneratedRegex(@"^(?<trader>.+?) (?<action>deserted|disbanded) Corp (?<corporation>.+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogCorporationDesertionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) removed (?<member>.+?) from Corp#(?<corporation>\d+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogCorporationRemovalRegex();

    [GeneratedRegex(@"^Starport (?<port>.+?) began construction!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogPortConstructionRegex();

    [GeneratedRegex(@"^(?:(?<prefix>Port )(?<port>.+?) (?<action>construction did not advance\.|opened for business today\. \(\d{2}/\d{2}/\d{2}\))|(?<port>.+?) (?<action>construction advanced\.))$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogPortProgressRegex();

    [GeneratedRegex(@"^(?<trader>.+?) tried to break into Corp: (?<corp>\d+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogCorporationBreakInRegex();

    [GeneratedRegex(@"^Federation construction of (?<port>.+) is now complete\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogFederationConstructionRegex();

    [GeneratedRegex(@"^The Federation Repossessed (?<ship>.+?) which was abandoned in FedSpace by (?<owner>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogFederationRepossessionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) was towed out of FedSpace $", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogFederationTowRegex();

    [GeneratedRegex(@"^Planets (?<first>.+?) and (?<second>.+) collided!$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogPlanetCollisionRegex();

    [GeneratedRegex(@"^(?<trader>.+?) (?<action>was (?:on the planet|at the port) and got blown up!)$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogCollateralDeathRegex();

    [GeneratedRegex(@"^(?<trader>.+?) (?<action>entered the game\.|left the game\.|launched a Photon Missile somewhere!|posted this universal announcement:)$", RegexOptions.CultureInvariant)]
    private static partial Regex DailyLogTraderActionRegex();

    [GeneratedRegex(@"^\s+==-- OpenTW --==$", RegexOptions.CultureInvariant)]
    private static partial Regex GameMenuTitleRegex();

    [GeneratedRegex(@"^(?<leading>\s{3})(?<choice>[TISHMAX]) - (?<description>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex GameMenuOptionRegex();

    [GeneratedRegex(@"^\[(?:Version|Access Schedule|Bigbang Settings|General Info|Startup|Settings|Reports|Emulation|Timing|Costs|Universe|Tournament|Dynamic)\]$", RegexOptions.CultureInvariant)]
    private static partial Regex GameSettingsSectionLineRegex();

    [GeneratedRegex(@"^(?:Major Version|Minor Version|Revision|Gold Enabled|MBBS Compatibility|Bubbles|Start Day|Game Age|Last Extern Day|Internal Aliens|Internal Ferrengi|Closed Game|Show Stardock|Turn Base|Time Online|Inactive Time|Last Bust Clear Day|Initial Fighters|Initial Credits|Initial Holds|New Player Planets|Days Til Deletion|Max Commands|Colonist Regen Rate|Max Planet Sector|Max Corp Members|FedSpace Ship Limit|Photon Missile Duration|FedSpace Photons|Photons Disable Players|Cloak Fail Percent|Debris Loss Percent|Trade Percent|Steal Buy|Production Rate|Max Production Regen|Multiple Photons|Clear Bust Days|Steal Factor|Rob Factor|Auto Flee Threshold|NavHaz Damage Per Percent|Sector Q-Cannon Damage|Atmospheric Q-Cannon Damage|Planet Shield Defensive Odds|Planet Offensive Fighter Odds|Planet Defensive Fighter Odds|Port Production Max|Radiation Lifetime|Fighter Lock Decay|Invincible Ferengal|High Scores Update Mode|Startup Log View Delay|MBBS Combat|Death Delay|Deaths Per Day|Startup Asset Dropoff|Show Whos Online|Alien Ship Depreciation|Filter Mature Content|Interactive Sub-prompts|Allow Aliases|Alien Sleep Mode|Allow MBBS MegaRob Bug|Max Terra Colonists|Minimum Login Time|Turn Accumulation Days|Podless Captures|Capture Fail Percent|Max Bank Credits|High Score Mode|High Score Type|Rankings Mode|Rankings Type|Entry Log Blackout|Game Log Blackout|Port Report Delay|Input Bandwidth|Output Bandwidth|Latency|Ship Delay|Planet Delay|Other Attacks Delay|EProbe Delay|Crime Delay|Photon Launch Delay|Photon Wave Delay|Genesis Launch Delay|IC Powerup Delay|PIG Powerup Delay|Planet Landing/Takeoff Delay|Port Dock/Depart Delay|Ship Transporter Delay|Planet Transporter Delay|Take/Drop Fighters Delay|Drop/Take Mines Delay|Tavern Announcement|Limpet Removal|Reregister Ship|Citadel Transport Unit|Citadel Transport Upgrade|Genesis Torpedo|Armid Mine|Limpet Mine|Beacon|Type I TWarp|Type II TWarp|TWarp Upgrade|Psychic Probe|Planet Scanner|Atomic Detonator|Corbomite|Ether Probe|Photon Missile|Cloaking Device|Mine Disruptor|Holographic Scanner|Density Scanner|Sectors|Users|Aliens|Ships|Ports|Planets|Max Course Length|Tournament Mode|Days To Enter|Lockout Mode|Max Times Blown Up|Local Game Time|Active Players|Percent Players Good|Active Aliens|Percent Aliens Good|Active Ports|Port Value|Active Planets|Percent Planet Citadels|Active Ships|Active Corps|Active Figs|Active Mines)=", RegexOptions.CultureInvariant)]
    private static partial Regex GameSettingsLineRegex();

    [GeneratedRegex(@"^\S+ game module now loading\.$", RegexOptions.CultureInvariant)]
    private static partial Regex GameModuleLoadingRegex();

    [GeneratedRegex(@"^Welcome to (?<game>.+), (?<player>.+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex WelcomeLineRegex();

    [GeneratedRegex(@"^(Long Range Scan|Landing on Federation StarDock\.|No possible route!|\s*Who's Playing\s*|\s*Games Online\s*|\s*(?:Personal|Corporate) Planet Scan\s*|Other Traders Here\s+Ship Type\s+Fighters\s+Shields\s+Holds)$", RegexOptions.CultureInvariant)]
    private static partial Regex BlueHeadingLineRegex();

    [GeneratedRegex(@"^(?<prefix>.{53})L(?<suffix>\s+\S.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex CitadelLockedTraderRowRegex();

    [GeneratedRegex(@"^(Active Combat Control system detected:|Fighter Attack!)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetCombatHeadingRegex();

    [GeneratedRegex(@"^(Landing sequence engaged\.\.\.|Scanning for Defensive forces on planet surface\.|Fighters standing down, landing site cleared for your approach\.|No enemy forces deployed on the surface, landing site clear\.|You were repelled!)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetCombatPhaseRegex();

    [GeneratedRegex(@"^You have to destroy (?:the fighters|the Planetary Shields) defending the planet to land\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetCombatWarningRegex();

    [GeneratedRegex(@"^(?:Combat computer reports damages of \d[\d,]* battle points!|\d[\d,]* (?:K3-A Fighters|shield point\(s\)) destroyed by the attack!)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetCombatDamageRegex();

    [GeneratedRegex(@"^You destroyed all the (?:fighters, the planet is cleared to invade|Planetary Shields, the planet is open to invasion)!$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetCombatClearRegex();

    [GeneratedRegex(@"^\s*Relative Density Scan\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex RelativeDensityHeadingRegex();

    [GeneratedRegex(@"^[ÉÍÌ¹»ºÈ¼╔═╠╣╗║╚╝┌─┐│└┘├┤┬┴┼ ]+$", RegexOptions.CultureInvariant)]
    private static partial Regex BoxLineRegex();

    [GeneratedRegex(@"^(?<prefix>[º║] )<(?<choice>[A-Z!])> (?<label>\S(?:.*?\S)?)(?<padding>\s+)(?<suffix>[º║])$", RegexOptions.CultureInvariant)]
    private static partial Regex BoxMenuChoiceLineRegex();

    [GeneratedRegex(@"^(?<left>[º║] )(?<choice>[123])(?<body> .+ costs \$)(?<cost>\d[\d,]*)(?<unit>/unit\s+)(?<right>[º║])$", RegexOptions.CultureInvariant)]
    private static partial Regex StarportUpgradeMenuProductRegex();

    [GeneratedRegex(@"^(?<prefix>That will cost )(?<cost>\d[\d,]*)(?<middle> per unit to upgrade the )(?<product>Fuel Ore|Organics|Equipment)$", RegexOptions.CultureInvariant)]
    private static partial Regex StarportUpgradeCostLineRegex();

    [GeneratedRegex(@"^(?<prompt>How many units do you want to invest\? )(?<limits>\(\d[\d,]* max, 0 to quit\)) $", RegexOptions.CultureInvariant)]
    private static partial Regex StarportUpgradeQuantityPromptRegex();

    [GeneratedRegex(@"^For upgrading this StarPort, you receive \d[\d,]* experience point\(s\)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex StarportUpgradeRewardRegex();

    [GeneratedRegex(@"^(?:Your squadron is limited to \d[\d,]* fighters|Your ship is structurally limited to \d[\d,]* shield points)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex RefitCapacityWarningRegex();

    [GeneratedRegex(@"^Sorry, you may not have more than (?<amount>1,000,000,000(?:,000,000)?)(?<suffix> credits (?:in the treasury|on hand|in your possession)\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex CreditBalanceLimitRegex();

    [GeneratedRegex(@"^and your alignment went up by \d[\d,]* point\(s\)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex StarportUpgradeAlignmentRegex();

    [GeneratedRegex(@"^(Beacon  |Ports   |Planets |Traders |Ships   |Fighters|Mines   |NavHaz  ):", RegexOptions.CultureInvariant)]
    private static partial Regex SectorFieldRegex();

    [GeneratedRegex(@"^Ports   : (?<name>.+), Class (?<class>\d+) \((?<pattern>[^)]+)\)(?<stardock> \(StarDock\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex SectorPortFieldRegex();

    [GeneratedRegex(@"^(?<name>.+) paid the toll of (?<amount>\d[\d,]*) credits to your fighters in sector (?<sector>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterTollPaymentRegex();

    [GeneratedRegex(@"^ (?<count>\d[\d,]*) \((?<owner>.+)\) \[(?<disposition>Defensive|Offensive|Toll)\]$", RegexOptions.CultureInvariant)]
    private static partial Regex SectorFightersFieldRegex();

    [GeneratedRegex(@"^\s{10}(?:<<<< )?\([A-Za-z]\) .+", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetContinuationLineRegex();

    [GeneratedRegex(@"^\s{8}:\s+\d[\d,]* \(Type [12] (?:Armid|Limpet)\)", RegexOptions.CultureInvariant)]
    private static partial Regex MineContinuationLineRegex();

    [GeneratedRegex(@"\((?<class>[A-Za-z])\)", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetClassMarkerRegex();

    [GeneratedRegex(@"<<<<\s+\((?<class>[A-Za-z])\)\s+(?<name>.+?)\s+>>>>(?<after>\s*)", RegexOptions.CultureInvariant)]
    private static partial Regex ShieldedPlanetRegex();

    [GeneratedRegex(@"^ (?<count>\d[\d,]*) \(Type (?<type>[12]) (?<name>Armid|Limpet)\)(?: \((?<owner>.*)\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex SectorMinesFieldRegex();

    [GeneratedRegex(@"^(?<label>Androsynth|Arilou|Ascian W|Ascian|Chenjesu|Ferrengi|Ilwrath|Kohr-ah|Mmrnhrm|Mycon|Shofixti|Spathi|Syreen|Umgah|Ur-Quon|VUX|Yehat|SubterFu|SubterFuge|Federals)(?<padding>\s*):\s+(?<value>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex AlienSectorFieldRegex();

    [GeneratedRegex(@"^(?<leading>\s{11})in (?<ship>.+) \((?<type>.+)\)$", RegexOptions.CultureInvariant)]
    private static partial Regex AlienSectorContinuationRegex();

    [GeneratedRegex(@"^(?<prefix>Notice: If you don't play for )(?<days>\d+)(?<suffix> days, your ship)$", RegexOptions.CultureInvariant)]
    private static partial Regex NewAccountDeletionNoticeRegex();

    [GeneratedRegex(@"^(?<prefix>or would you rather use your BBS name of )(?<name>.+)\?$", RegexOptions.CultureInvariant)]
    private static partial Regex NewAccountBbsNameRegex();

    [GeneratedRegex(@"^(?<name>.+) is what you want\? \(Y/N\) $", RegexOptions.CultureInvariant)]
    private static partial Regex NewAccountShipNameConfirmationRegex();

    [GeneratedRegex(@"^The (?<race>.+) are on the move!$", RegexOptions.CultureInvariant)]
    private static partial Regex OnlineAlienMovementRegex();

    [GeneratedRegex(@"^(?<label>Sector  ):\s+(?<sector>\d+)\s+(?<region>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex SectorLineRegex();

    [GeneratedRegex(@"^(?<name>.+?) \[(?<corp>\d+)\]$", RegexOptions.CultureInvariant)]
    private static partial Regex CorporationTagRegex();

    [GeneratedRegex(@"\[(?<corp>\d+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex CorporationTagAnywhereRegex();

    [GeneratedRegex(@"^, w/ (?<fighters>\d[\d,]*)(?<suffix> ftrs,)$", RegexOptions.CultureInvariant)]
    private static partial Regex SectorFighterTailRegex();

    [GeneratedRegex(@"^(?<leading>\s*)Ship Category #(?<category>\d+)\s+Ship Class : (?<shipClass>.*?)(?<trailing>\s*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ShipSpecTitleRegex();

    [GeneratedRegex(@"^(?<leading>\s{10,})(?<shipClass>[*A-Za-z0-9][*A-Za-z0-9' .-]*?)(?<trailing>\s{10,})$", RegexOptions.CultureInvariant)]
    private static partial Regex CenteredShipClassTitleRegex();

    [GeneratedRegex(@"^Planet Category #(?<category>\d+)\s+(?<class>Class .+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetSpecTitleRegex();

    [GeneratedRegex(@"^\s+(?:Product Maximums: )?(?:Ore|Org|Eq|Figs)\s+- ", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetSpecProductLineRegex();

    [GeneratedRegex(@"\d[\d,]*(?::\d+)?|N/A", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetSpecProductValueRegex();

    [GeneratedRegex(@"^\s+Citadel construction days: ", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetSpecCitadelDaysRegex();

    [GeneratedRegex(@"^\s+(Fed|Land): ", RegexOptions.CultureInvariant)]
    private static partial Regex ShipSpecRestrictionLineRegex();

    [GeneratedRegex(@"^\s+(Basic Hold Cost|Main Drive Cost|Computer Cost|Ship Hull Cost|Ship Base Cost|Max Figs Per Attack|Maximum Holds): ", RegexOptions.CultureInvariant)]
    private static partial Regex ShipSpecMetricLineRegex();

    [GeneratedRegex(@"^\s+(Initial Holds|Maximum Shields|Max Fighters|Offensive Odds|Turns Per Warp|Defensive Odds|Mine Max|Beacon Max|Genesis Max|Long Range Scan|TransWarp Drive|Planet Scanner|Transport Range|Photon Missiles): ", RegexOptions.CultureInvariant)]
    private static partial Regex ShipSpecCapabilityLineRegex();

    [GeneratedRegex(@"(?<label>[A-Za-z][A-Za-z ]*[A-Za-z]|Ship IG|Req Exp|Eprobes|Atomics|Photon|Corbo):(?<gap>\s*)(?<value>.*?)(?=\s+[A-Za-z][A-Za-z ]*[A-Za-z]:|\s+Ship IG:|\s+Req Exp:|\s+Eprobes:|\s+Atomics:|\s+Photon:|\s+Corbo:|$)", RegexOptions.CultureInvariant)]
    private static partial Regex LabelValueRegex();

    [GeneratedRegex(@"(?<left>\d+(?:\.\d+)?):(?<right>\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex OddsRatioRegex();

    [GeneratedRegex(@"^(?<menu><[^>]+>)\s+", RegexOptions.CultureInvariant)]
    private static partial Regex MenuPromptRegex();

    [GeneratedRegex(@"^<Galactic Bank> So, how can I help you Citizen\? \(\?\) \? $", RegexOptions.CultureInvariant)]
    private static partial Regex GalacticBankPromptRegex();

    [GeneratedRegex(@"^(?<prefix>You have )(?<amount>\d[\d,]*)(?<suffix> credits in your account\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex BankAccountStatusRegex();

    [GeneratedRegex(@"^(?<prefix>How many credits do you want to (?:deposit|withdraw|transfer)\? )\((?<amount>\d[\d,]*)\)(?<suffix> )$", RegexOptions.CultureInvariant)]
    private static partial Regex BankAmountPromptRegex();

    [GeneratedRegex(@"^(?<amount>\d[\d,]*)(?<suffix> credits have been (?:deposited in|withdrawn from|transferred from) your account\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex BankTransactionResultRegex();

    [GeneratedRegex(@"^Warping to Sector (?<sector>\d[\d,]*)(?<tail>\s*)$", RegexOptions.CultureInvariant)]
    private static partial Regex WarpingLineRegex();

    [GeneratedRegex(@"^Auto Warping to sector (?<sector>\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex AutoWarpingLineRegex();

    [GeneratedRegex(@"^Arriving sector :(?<sector>\d[\d,]*)  Autopilot disengaging\.$", RegexOptions.CultureInvariant)]
    private static partial Regex AutopilotArrivalLineRegex();

    [GeneratedRegex(@"^\*\*\* WARNING \*\*\* No locating beam found for sector (?<sector>\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex BlindTransWarpWarningRegex();

    [GeneratedRegex(@"^You have (?<amount>\d[\d,]*) fighter\(s\) left\.$", RegexOptions.CultureInvariant)]
    private static partial Regex HostileFighterRetreatCountRegex();

    [GeneratedRegex(@"^(?<prefix>(?:you LOSE |For getting blown up you LOSE ))(?<amount>\d[\d,]*) experience point\(s\)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex BlindTransWarpExperienceLossRegex();

    [GeneratedRegex(@"^Your (?<ship>.+) has been destroyed!$", RegexOptions.CultureInvariant)]
    private static partial Regex BlindTransWarpDestroyedShipRegex();

    [GeneratedRegex(@"^Û{10} ARE YOU SURE CAPTAIN\? \(Y/N\) \[N\] $", RegexOptions.CultureInvariant)]
    private static partial Regex SelfDestructPromptRegex();

    [GeneratedRegex(@"^Sector (?<sector>\d[\d,]*) will now be avoided in future navigation calculations\.$", RegexOptions.CultureInvariant)]
    private static partial Regex BlindTransWarpAvoidedSectorRegex();

    [GeneratedRegex(@"^(?<sector>\d[\d,]*)  has been cleared and will be used in future plots\.$", RegexOptions.CultureInvariant)]
    private static partial Regex AvoidedSectorClearedRegex();

    [GeneratedRegex(@"^The shortest path \(\d+ hops, \d+ turns\) from sector \d[\d,]* to sector \d[\d,]* is:$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortestPathLineRegex();

    [GeneratedRegex(@"(?<summary>\(\d+ hops, \d+ turns\))|\d[\d,]*|:$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortestPathPartRegex();

    [GeneratedRegex(@"^\d+ >(?: (?:\d+|\(\d+\))(?: >)?)*$|^ (?:\d+|\(\d+\))(?: > (?:\d+|\(\d+\)))*(?: >)?$", RegexOptions.CultureInvariant)]
    private static partial Regex CoursePlotRowRegex();

    [GeneratedRegex(@"\(\d+\)|\d+|>", RegexOptions.CultureInvariant)]
    private static partial Regex CoursePlotTokenRegex();

    [GeneratedRegex(@"\(\d+\)|\d+", RegexOptions.CultureInvariant)]
    private static partial Regex WarpSectorTokenRegex();

    [GeneratedRegex(@"^Shipboard Computers (?<attacker>.+?) destroyed (?:(?<shields>\d[\d,]*) shield points and )?(?<fighters>\d[\d,]*) fighters\.$", RegexOptions.CultureInvariant)]
    private static partial Regex ShipboardCombatNotificationRegex();

    [GeneratedRegex(@"^Shipboard Computers The Interdictor Generator on (?<ship>.+?) prevented (?<target>.+?) from escaping on (?<date>\d{2}/\d{2}/\d{2}) at (?<time>\d{2}:\d{2}:\d{2} [AP]M)$", RegexOptions.CultureInvariant)]
    private static partial Regex ShipboardInterdictorNotificationRegex();

    [GeneratedRegex(@"^(?<name>.+?) warps (?<direction>into|out of) the sector\.$", RegexOptions.CultureInvariant)]
    private static partial Regex AlienMovementNotificationRegex();

    [GeneratedRegex(@"^(?<subject>(?:The )?.+?) \((?<kind>ship|trader) in tow\) (?<direction>enters|leaves) the sector with (?<tower>.+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex TowObserverMovementNotificationRegex();

    [GeneratedRegex(@"^A cloaked ship (?<direction>enters|leaves) the sector with (?<tower>.+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex CloakedTowObserverMovementNotificationRegex();

    [GeneratedRegex(@"^(?<name>.+?) (?<prefix>launches a |just launched a )(?<device>Genesis Torpedo|Photon Torpedo)(?<suffix> into the sector!|!)$", RegexOptions.CultureInvariant)]
    private static partial Regex NamedSectorLaunchNotificationRegex();

    [GeneratedRegex(@"^A Photon Torpedo(?<action> was just launched into this sector!| just detonated!)$", RegexOptions.CultureInvariant)]
    private static partial Regex PhotonSectorNotificationRegex();

    [GeneratedRegex(@"^An EtherProbe(?<action> passes through this sector\.| enters this sector and then self-destructs\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex EtherProbeSectorNotificationRegex();

    [GeneratedRegex(@"^Probe entering sector : (?<sector>\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex EtherProbeRouteRegex();

    [GeneratedRegex(@"^Your fighters in sector (?<sector>\d+) destroyed a Sub Space Ether Probe\.$", RegexOptions.CultureInvariant)]
    private static partial Regex EtherProbeFighterReportRegex();

    [GeneratedRegex(@"^ They traced it's transmission to (?<trader>.+)'s I\.D\. code\.$", RegexOptions.CultureInvariant)]
    private static partial Regex EtherProbeTraceReportRegex();

    [GeneratedRegex(@"^Port (?<port>.+?) just exploded, bathing the area in deadly radiation!$", RegexOptions.CultureInvariant)]
    private static partial Regex PortExplosionNotificationRegex();

    [GeneratedRegex(@"^(?:You release the ship in tow as you flee\.|You are released from the tractor beam as you flee\.|Your Interdictor Generator is powered down as you flee\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex AutoFleeCleanupNotificationRegex();

    [GeneratedRegex(@"^(?<name>.+?)  is no longer locked in tow\.$", RegexOptions.CultureInvariant)]
    private static partial Regex NamedTowReleaseNotificationRegex();

    [GeneratedRegex(@"^You have (?<kind>new mail|a corporate memo) from (?<sender>.+?)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex MailArrivalNotificationRegex();

    [GeneratedRegex(@"^(?<ship>.+? ship) (?:(?<power>is powering up weapons systems!)|launches a wave of fighters at (?<article>the )?(?<target>.+))$", RegexOptions.CultureInvariant)]
    private static partial Regex AlienAttackActivityRegex();

    [GeneratedRegex(@"^(?<name>.+?) (?<action>enters the game\.|exits the game\.|deploys some fighters\.|collects some fighters\.|collects the deployed fighters\.|deploys some space mines\.|collects some space mines\.|collects the deployed space mines\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex AlienResourceActivityRegex();

    [GeneratedRegex(@"^(?:(?<destruction>.+?) just exploded into a brilliant fireball!|(?<pod>An Escape Pod) warps out of this sector!)$", RegexOptions.CultureInvariant)]
    private static partial Regex AlienDestructionActivityRegex();

    [GeneratedRegex(@"^(?<name>.+?) \(ship\) enters the sector with you\.$", RegexOptions.CultureInvariant)]
    private static partial Regex TowedShipMovementNotificationRegex();

    [GeneratedRegex(@"^(?<name>.+?) appears in a brilliant flash of warp energies!$", RegexOptions.CultureInvariant)]
    private static partial Regex TransWarpArrivalNotificationRegex();

    [GeneratedRegex(@"^(?<name>.+?)(?<action> is surrounded by a glowing corona of warp energies!|'s ship vanishes from scanners with a brilliant flash!)$", RegexOptions.CultureInvariant)]
    private static partial Regex TransWarpDepartureNotificationRegex();

    [GeneratedRegex(@"^(?:Your scanners indicate that (?<departure>.+?) is no longer in this sector!|(?<arrival>.+?) has just materialized from the void!)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryTransWarpNotificationRegex();

    [GeneratedRegex(@"^(?<planet>.+?) was just engulfed in a massive atomic reaction!$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryAtomicReactionNotificationRegex();

    [GeneratedRegex(@"^(?<name>.+?) appears from the planetary rubble\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryRubbleNotificationRegex();

    [GeneratedRegex(@"^(?<name>.+?) (?<action>docks at .+\.|lands on .+\.|lifts off from .+\.|blasts off from the StarDock\.|enters the citadel\.|exits the citadel\.|enters the tavern\.|exits the tavern\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex SectorOccupancyNotificationRegex();

    [GeneratedRegex(@"^.+? (?:warps out of the sector!|tried to warp out of the sector but failed!)$", RegexOptions.CultureInvariant)]
    private static partial Regex CombatRetreatOutcomeRegex();

    [GeneratedRegex(@"^(?:You lost \d|You destroyed \d|Your Interdictor generator suddenly activates!)", RegexOptions.CultureInvariant)]
    private static partial Regex CombatResultLineRegex();

    [GeneratedRegex(@"^(?:(?<channel>Deployed Fighters) )?Report Sector (?<sector>\d+): (?<trader>.+?'s) (?<ship>.+) entered sector\.$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterAlertRegex();

    [GeneratedRegex(@"^(?:(?<channel>Deployed Fighters) )?Report Sector (?<sector>\d+): (?<trader>.+?) is attacking!$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterAttackingAlertRegex();

    [GeneratedRegex(@"^(?:(?<channel>Deployed Fighters) )?Report Sector (?<sector>\d+): (?<trader>.+?) retreated\.$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterRetreatedAlertRegex();

    [GeneratedRegex(@"^(?<trader>.+?) destroyed (?<count>\d[\d,]*) of your fighters in sector (?<sector>\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterDestroyedAlertRegex();

    [GeneratedRegex(@"^Your (?<corporate>Corp's )?fighters in sector (?<sector>\d[\d,]*) lost (?<count>\d[\d,]*) (?<action>attacking|fighting off) (?<trader>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterAttackLossAlertRegex();

    [GeneratedRegex(@"^Quasar Cannon on (?<planet>.+?) blasted (?<trader>.+?) for (?<damage>\d[\d,]*) points \((?<scope>sect|atmos)\)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryQCannonAlertRegex();

    [GeneratedRegex(@"^Your fighters DESTROYED (?<trader>.+?)'s ship!$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryDefenseKillAlertRegex();

    [GeneratedRegex(@"^(?:(?<reaction>Your fighters on planet) (?<planet>.+?) lost (?<count>\d[\d,]*) attacking (?<trader>.+)|(?<trader>.+?) destroyed (?<count>\d[\d,]*) of your (?<asset>fighters|Planetary Shields) on planet (?<planet>.+)|(?<trader>.+?) (?<wipe>wiped out|destroyed) the Shields on (?<planet>.+?)(?<bang>!)?)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryDefenseAlertRegex();

    [GeneratedRegex(@"^(?<name>.+?) (?<action>invaded and captured|claimed) (?<planet>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryCaptureAlertRegex();

    [GeneratedRegex(@"^Your mines in (?<sector>\d[\d,]*) did (?<damage>\d[\d,]*) damage to (?<trader>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex MineDamageAlertRegex();

    [GeneratedRegex(@"^(?:(?<federation>The Federation) )?We destroyed your(?<corporate> Corp's)? (?<count>\d[\d,]*) (?<asset>fighters|Armid mines|Limpet mines) in sector (?<sector>\d[\d,]*)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex FederationDestroyedAlertRegex();

    [GeneratedRegex(@"^(?:(?<federation>The Federation) )?We destroyed the Quasar Cannon on (?<planet>.+) in sector (?<sector>\d[\d,]*)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex FederationQuasarDestroyedAlertRegex();

    [GeneratedRegex(@"^The Federation towed you out of FedSpace for violating (?:(?<regulation>U\.F\.P\.) regulation FS-32\.4b|the limited armaments regulations)$", RegexOptions.CultureInvariant)]
    private static partial Regex FederationTowAlertRegex();

    [GeneratedRegex(@"^infraction\.  FS-32\.4b limits squatters to (?<limit>\d[\d,]*) per sector\.$", RegexOptions.CultureInvariant)]
    private static partial Regex FedSpaceParkingLimitRegex();

    [GeneratedRegex(@"^The Federation We repossessed (?<ship>.*) which you abandoned in FedSpace$", RegexOptions.CultureInvariant)]
    private static partial Regex FederationRepossessionAlertRegex();

    [GeneratedRegex(@"^(?<reason>For (?:consorting with (?:slime|do-gooders)|having a do-gooder|harboring a fugitive) in your Corp) your Experience went down by (?<loss>\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex MixedCorporationExternAlertRegex();

    [GeneratedRegex(@"^You have been promoted to (?<rank>.+)!$", RegexOptions.CultureInvariant)]
    private static partial Regex PromotionLineRegex();

    [GeneratedRegex(@"^You recover (?<turns>\d[\d,]*) of your turns\.$", RegexOptions.CultureInvariant)]
    private static partial Regex TurnRecoveryAlertRegex();

    [GeneratedRegex(@"^Received from (?<sender>.+?) at (?<time>\d{2}:\d{2}:\d{2} [AP]M) S\.D\. (?<date>\d{2}/\d{2}/\d{2}):$", RegexOptions.CultureInvariant)]
    private static partial Regex ReceivedMessageHeaderRegex();

    [GeneratedRegex(@"^>\s?(?<message>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex QuotedMessageLineRegex();

    [GeneratedRegex(@"^Sub-space radio \((?<channel>\d+)\): \[<ENTER> for multiple lines\]$", RegexOptions.CultureInvariant)]
    private static partial Regex SubspaceRadioPromptRegex();

    [GeneratedRegex(@"^Federation comm-link: \[<ENTER> for multiple lines\]$", RegexOptions.CultureInvariant)]
    private static partial Regex FederationCommPromptRegex();

    [GeneratedRegex(@"^Message sent on sub-space channel (?<channel>\d+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex SubspaceSentRegex();

    [GeneratedRegex(@"^(?<question>(?:Display [Pp]lanet\?|Do you .+\?|All Systems Ready, shall we engage\?) )(?<answer>Yes|No)$", RegexOptions.CultureInvariant)]
    private static partial Regex AnsweredPromptRegex();

    [GeneratedRegex(@"^What is the starting sector \[(?<sector>\d[\d,]*)\] \? $", RegexOptions.CultureInvariant)]
    private static partial Regex CourseStartQuestionRegex();

    [GeneratedRegex(@"^What sector is the port in\? \[(?<sector>\d[\d,]*)\] $", RegexOptions.CultureInvariant)]
    private static partial Regex PortReportQuestionRegex();

    [GeneratedRegex(@"^What sector do you wish to examine\? \[(?<sector>\d[\d,]*)\] $", RegexOptions.CultureInvariant)]
    private static partial Regex InterSectorQuestionRegex();

    [GeneratedRegex(@"^Cron #(?<index>[1-3]), Your hand (?<hand>[0-9*]{3}) \(123\) \? $", RegexOptions.CultureInvariant)]
    private static partial Regex TriCronPositionRegex();

    [GeneratedRegex(@"^(?:(?<prefix>M: ))?Type (?:sub-space|federation|FedComm|private|M\.A\.I\.L\.) message \[<ENTER> to send line\. Blank line to end transmission\]$", RegexOptions.CultureInvariant)]
    private static partial Regex CommInputInstructionsRegex();

    [GeneratedRegex(@"^(?:Message sent on Federation comm-link\.|Message sent on secure comm-link\.|Message sent\.|Comm-link open on sub-space band \d+|Sub-space comm-link terminated|Federation comm-link established, Captain\.|Federation comm-link terminated\.|Secure comm-link (?:established, Captain|terminated|interrupted)\.|Requesting comm-link with .+|Two way comm-link established with .+|.+ is hailing you!|.+ is: .+|.+ terminated (?:the incoming |the )?comm-link!|.+ is not responding, Captain\.|Rerouting message to Galactic M\.A\.I\.L\. Server\.|GMS link terminated\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommStatusRegex();

    [GeneratedRegex(@"^(?<prefix>[SFPCM]: )(?<message>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex SubspaceEchoRegex();

    [GeneratedRegex(@"^(?<prefix>['`])(?<message>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommunicationInputEchoRegex();

    [GeneratedRegex(@"^(?<channel>[RFT]) (?<trader>.+?)(?<gap> {2,})(?<message>\S.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex IncomingRadioLineRegex();

    [GeneratedRegex(@"^(?<prefix>Requesting comm-link with )(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommRequestStatusRegex();

    [GeneratedRegex(@"^(?<prefix>Two way comm-link established with )(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommEstablishedStatusRegex();

    [GeneratedRegex(@"^(?<name>.+?)(?<suffix> is hailing you!)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommHailingStatusRegex();

    [GeneratedRegex(@"^(?<name>.+?) is: (?<message>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommIncomingMessageRegex();

    [GeneratedRegex(@"^(?<name>.+?)(?<suffix> terminated (?:the incoming |the )?comm-link!)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommTerminationStatusRegex();

    [GeneratedRegex(@"^(?<name>.+?) is not responding, Captain\.$", RegexOptions.CultureInvariant)]
    private static partial Regex CommNotRespondingStatusRegex();

    [GeneratedRegex(@"^\((?<prefix>[TS1-4*])\) (?<sectorLine>Sector  : .+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PrefixedSectorLineRegex();

    [GeneratedRegex(@"^    Ports   : (?<name>.+), Class (?<class>\d+) \((?<pattern>[^)]+)\)(?<stardock> \(StarDock\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex NavPointPortLineRegex();

    [GeneratedRegex(@"^\s{14}(?:<<<< )?\([A-Za-z]\) .+", RegexOptions.CultureInvariant)]
    private static partial Regex NavPointPlanetContinuationRegex();

    [GeneratedRegex(@"^Blasting off from (?<planet>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex BlastingOffRegex();

    [GeneratedRegex(@"^(?<captain>.+) just evicted you from this planet\.$", RegexOptions.CultureInvariant)]
    private static partial Regex EmergencyLiftoffEvictionRegex();

    [GeneratedRegex(@"^Corporation #(?<number>\d+), (?<name>.+) is already playing!$", RegexOptions.CultureInvariant)]
    private static partial Regex SingleCorporationPlayingRegex();

    [GeneratedRegex(@"^(?<active>> )?(?<prefix>\s*)(?<start>(?:All day|\d{2}:\d{2} [AP]M))(?<separator>-?)(?<end>(?:\d{2}:\d{2} [AP]M)?)(?: : )(?<mode>Multiplayer Access|Single Player Access|Single Corp Access|Game Closed)$", RegexOptions.CultureInvariant)]
    private static partial Regex AccessScheduleRowRegex();

    [GeneratedRegex(@"^(?<label>Current (?:time|mode): )(?<value>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex AccessCurrentValueRegex();

    [GeneratedRegex(@"^(?<prefix>(?:Switching to )?)(?<mode>Multiplayer Access|Single Player Access|Single Corp Access|Game Closed)?(?<middle>(?: mode ends| mode in|Game will close in|Switching to )? ?)(?<duration>one minute|\d+ minutes)\.(?<boot>  You will be booted!)?$", RegexOptions.CultureInvariant)]
    private static partial Regex AccessTransitionRegex();

    [GeneratedRegex(@"^(?<prefix>The game is now in )(?<mode>Multiplayer Access|Single Player Access|Single Corp Access|Game Closed) mode\.$", RegexOptions.CultureInvariant)]
    private static partial Regex AccessModeChangedRegex();

    [GeneratedRegex(@"^(You have|There are currently|The cost for|Telnet connection detected|Initializing|No daily log entries|Average Interval Lag|Ship Category|Citadel treasury contains|Planet has|Citadel level|Planetary Interdictor Generator|Total deployed fighters|No fighters deployed|No mines deployed|No Limpet mines deployed|No Armid mines deployed|No Active Limpet mines detected|Disruptor launched|Mine disruption complete|Missile launched|That Warp Lane is not adjacent|Sector \d[\d,]* is \d[\d,]* hops away from here\.|P indicates Trader is on a planet in that sector)", RegexOptions.CultureInvariant)]
    private static partial Regex StatusLineRegex();

    [GeneratedRegex(@"^You have \d[\d,]* (?:fighters|Armid mines|Limpet mines) available\.$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterMineAvailabilityRegex();

    [GeneratedRegex(@"^Too many mines on your ship!  You are limited to \d[\d,]*$", RegexOptions.CultureInvariant)]
    private static partial Regex MineCollectionCapacityWarningRegex();

    [GeneratedRegex(@"^Your ship can support up to \d[\d,]* (?:fighters|Armid Mines|Limpet Mines), leaving \d[\d,]*$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterMineCapacityRegex();

    [GeneratedRegex(@"^(?:How many (?:fighters|Armid mines|Limpet mines) do you want defending this sector\?  |Should these be \(C\)orporate (?:fighters|mines) or \(P\)ersonal (?:fighters|mines)\? |Should they be \(D\)efensive, \(O\)ffensive or Charge a \(T\)oll \? )$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterMineControlPromptRegex();

    [GeneratedRegex(@"^We are (?<action>selling|buying) up to (?<available>\d[\d,]*)\.\s+You have (?<onboard>\d[\d,]*) in your holds\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PortTradeAvailabilityRegex();

    [GeneratedRegex(@"^(?<leading>\s{4})(?<registry>\s*\d+)> (?<name>.{37})$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryTradeRegistryRowRegex();

    [GeneratedRegex(@"^We are buying up to (?<available>\d[\d,]*)\.  You have (?<onPlanet>\d[\d,]*) on planet (?<planet>.+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryTradeAvailabilityRegex();

    [GeneratedRegex(@"^How many units of (?<product>Fuel Ore|Organics|Equipment) do you want to sell \[(?<default>\d[\d,]*)\]\? $", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetaryTradeQuantityPromptRegex();

    [GeneratedRegex(@"^(?<prefix>How many holds of )(?<product>Fuel Ore|Organics|Equipment)(?<suffix> do you want to (?:buy|sell) \[)(?<default>\d[\d,]*)(?<closing>\]\? )$", RegexOptions.CultureInvariant)]
    private static partial Regex PortTradeQuantityPromptRegex();

    [GeneratedRegex(@"^(?<prefix>How many holds of )(?<product>Fuel Ore|Organics|Equipment)(?<suffix> to swipe\? \[)(?<default>\d[\d,]*)(?<closing>\] )$", RegexOptions.CultureInvariant)]
    private static partial Regex PortTheftQuantityPromptRegex();

    [GeneratedRegex(@"^Your offer \[(?<default>\d[\d,]*)\] \? $", RegexOptions.CultureInvariant)]
    private static partial Regex PortOfferPromptRegex();

    [GeneratedRegex(@"^The Trade Journals estimate this port has in excess of (?<amount>\d[\d,]*) creds onhand\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PortRobJournalEstimateRegex();

    [GeneratedRegex(@"^(?<prefix>How many (?:mines|Genesis Torpedoes|Atomic Detonators|Beacons|Corbomite Transducers|Cloaking units|Probes|Photon Missiles|Mine Disruptors) do you want )\(Max (?<maximum>\d[\d,]*)\) \[0\] \? $", RegexOptions.CultureInvariant)]
    private static partial Regex HardwareQuantityPromptRegex();

    [GeneratedRegex(@"^The cost for (?<quantity>\d[\d,]*) more holds is (?<cost>\d[\d,]*) credits\.$", RegexOptions.CultureInvariant)]
    private static partial Regex DockHoldCostQuoteRegex();

    [GeneratedRegex(@"^I can let you have one for (?<cost>\d[\d,]*)  credits, interested\? $", RegexOptions.CultureInvariant)]
    private static partial Regex HardwareInstallQuoteRegex();

    [GeneratedRegex(@"^(?:We have the standard (?:Nuerevy|Sovremny)|remember that these|to obliterate a planet|We sell them for|Corbomite Transducers|trying to destroy your ship|will cause a tremendous|points when your ship is destroyed|each and you can line|Corellian Cloaking Devices|from prying eyes|to find your ship when cloaked|when you're not moving|going to be sitting still|remember these self-powered|We have Arrylex Ether Probes|you a nice, detailed report|forget that they can be easily|The Photon Missile is|it does no physical damage|the Photon Missile dampens|equipment\.  When one|defenses will be rendered|can block the Alpha wave|Ships and even planets|one of these\.|Ah yes, the Trantorian Psychic Probe|about the prices you've been getting|this jewel will let you know|bottom dollar\.  These pay|We stock the traditional Armid Mines|damage\.  These cost|variety that won't seek you|Ah yes! The revolutionary Marlin Limpet Mine|these are\.  Just deploy them|to sail through the sector|undetectable except by your personal scanner|scanning services here at the Stardock|YOUR ship should you run afoul|at only \d|Ever had one of those days|kept running into someone's mines|can help you out!|has mines in it and these disruptors|material in the mines|These cost \d|Hmmm, haven't heard of one of those\.)", RegexOptions.CultureInvariant)]
    private static partial Regex HardwareDescriptionLineRegex();

    [GeneratedRegex(@"^Agreed, (?<quantity>\d[\d,]*) units\.$", RegexOptions.CultureInvariant)]
    private static partial Regex TradeAgreementRegex();

    [GeneratedRegex(@"^We'll (?<action>sell|buy) them for (?<amount>\d[\d,]*) credits\.$", RegexOptions.CultureInvariant)]
    private static partial Regex TradeQuoteRegex();

    [GeneratedRegex(@"^Our final offer is (?<amount>\d[\d,]*) credits\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PortFinalOfferRegex();

    [GeneratedRegex(@"^<P-Probe estimates your offer was (?<percent>\s*\d+(?:\.\d+)?)% of best price>$", RegexOptions.CultureInvariant)]
    private static partial Regex PsychicProbeResultRegex();

    [GeneratedRegex(@"^For your (?<quality>good|great|excellent) trading you receive (?<amount>\d[\d,]*) experience point\(s\)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PortTradeRewardRegex();

    [GeneratedRegex(@"^(?<prefix>You have )(?<credits>\d[\d,]*)(?<middle> credits and )(?<holds>\d[\d,]*)(?<suffix> empty cargo holds\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex PortTradeCreditSummaryRegex();

    [GeneratedRegex(@"^Your offer is accepted!$", RegexOptions.CultureInvariant)]
    private static partial Regex OfferAcceptedRegex();

    [GeneratedRegex(@"^Your offer is not acceptable\.$", RegexOptions.CultureInvariant)]
    private static partial Regex OfferRejectedRegex();

    [GeneratedRegex(@"^(?:\*\*\* (?:WARNING|Error) \*\*\*|Invalid |Sorry,|There (?:aren't|isn't)|They don't|You (?:can't|don't|do not)|This .+ does not|Nothing to|No route from sector|Not enough|Insufficient|Suddenly you're Busted!|The port Guards surround you|He arrives shortly and fines you|audacity\.|The port droids remove the holds|For getting caught your alignment went down by|and you LOSE|\(You realize the guards saw you last time!\)|\(You suddenly remember that you were caught stealing here before\))", RegexOptions.CultureInvariant)]
    private static partial Regex GameplayFailureLineRegex();

    [GeneratedRegex(@"^(?:For finding this .+ you receive|You receive|You load|You leave|The Fighters join|The Colonists|You've wiped out the Colonists|Done!|Done\. You have|Cargo jettison|Autopilot engaged|Cloaking Device Engaged|Mine disruption complete|Disruptor launched|Missile launched)", RegexOptions.CultureInvariant)]
    private static partial Regex GameplayResultLineRegex();

    [GeneratedRegex(@"^(?:(?<planet>.+) has (?<population>\d[\d,]*) Colonists on it\.|\d[\d,]* Colonists remain\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex ColonistAttackStatusRegex();

    [GeneratedRegex(@"^How many fighters do you wish to use\? (?<fighters>\d[\d,]*) \[0 to quit\] $", RegexOptions.CultureInvariant)]
    private static partial Regex ColonistAttackQuantityPromptRegex();

    [GeneratedRegex(@"^How many (?:fighters|(?:Armid|Limpet) mines) do you want defending this sector\?  $", RegexOptions.CultureInvariant)]
    private static partial Regex DeploymentQuantityPromptRegex();

    [GeneratedRegex(@"^Done\. You have (?<amount>\d[\d,]*)(?<suffix> (?:fighter\(s\) in close support|(?:Armid|Limpet) mine\(s\) on board)\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex DeploymentCompletionRegex();

    [GeneratedRegex(@"^Your fighters: (?<yours>\d[\d,]*) vs\. theirs: (?<theirs>\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex FighterEncounterStatusRegex();

    [GeneratedRegex(@"^Option\? (?<choices>\(A,D,I,R,(?:P,)?S,\?\)):\? $", RegexOptions.CultureInvariant)]
    private static partial Regex FighterEncounterOptionRegex();

    [GeneratedRegex(@"^How many fighters do you wish to use \(0 to (?<maximum>\d[\d,]*)\) \[0\]\? $", RegexOptions.CultureInvariant)]
    private static partial Regex ShipAttackQuantityPromptRegex();

    [GeneratedRegex(@"^(?:As you give the order|that arms the most potent|the powerful Nuerevy|matter warhead|several of these disaster machines|the fault lines of a planetary body|to reduce it to the interstellar dust|your K3-A fighters takes|selected by the computer|off from the planet|your fleet triggers the massive reaction|Luckily, your crew|the blast range|well! Unfortunately|awesome implosion\.)", RegexOptions.CultureInvariant)]
    private static partial Regex AtomicDetonationNarrativeRegex();

    [GeneratedRegex(@"^(?<product>Fuel Ore|Organics|Equipment)(?<gap1>\s+)(?<status>Selling|Buying)(?<gap2>\s+)(?<quantity>\d[\d,]*)(?<gap3>\s+)(?<percent>\d+)(?<percentSign>%)(?<gap4>\s+)(?<onboard>\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex PortProductRowRegex();

    [GeneratedRegex(@"^Port Class (?<class>\d+) will require (?<credits>\d[\d,]*) credits\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PortCreationCostRegex();

    [GeneratedRegex(@"^(?<amount>\d+) units of (?<product>Ore|Organics|Equipment)/day for (?<days>\d+) days$", RegexOptions.CultureInvariant)]
    private static partial Regex PortDailyConstructionRegex();

    [GeneratedRegex(@"^(?<choice>[ABC])(?<label>  (?:(?:Cargo holds) {2}|(?:Fighters) {5}|Shield Points))(?<separator> {3}: )(?<price>\s*\d[\d,]*)(?<detail> credits (?:(?:/ next hold|per fighter) |per point {3}))(?<available>\s*\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassZeroRefitRowRegex();

    [GeneratedRegex(@"^(?<prefix>How many (?:K-3A fighters|shield armor points) do you want to buy )(?<maximum>\(Max \d[\d,]*\))(?<default> \[0\] )(?<question>\? )$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassZeroQuantityPromptRegex();

    [GeneratedRegex(@"^Registry# and Planet Name(?:\s+Citadel RLvl Fighters QCanRLvl Cls)?\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetLandingHeaderRegex();

    [GeneratedRegex(@"^(?<leading>\s*)<(?<registry>\s*\d+)>\s(?<name>.{35})(?<citadel>Level\s+\d+|  None)(?<gap1>\s+)(?<reaction>\d+)%(?<gap2>\s+)(?<fighters>\d[\d,]*(?:[KMTB])?)(?<gap3>\s+)(?<qcan>\d+%|None)(?<gap4>\s+)(?<class>[A-Za-z])$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetLandingRowRegex();

    [GeneratedRegex(@"^(?<leading>\s*)<(?<registry>\s*\d+)>\s(?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex SimplePlanetLandingRowRegex();

    [GeneratedRegex(@"^(?:This planet does not have a Citadel on it\..*|you must first have the raw materials on the planet to build (?:the Citadel|it)\.|Once a Citadel is built,.*|there overnight,.*|functions that can turn your planet.*|indeed!  Addition of a Combat computer.*|control all fighters on the planet.*|can give your Citadel the power.*|planet is in\.|This Citadel does not have a Planetary (?:TransWarp Drive|Shielding System|Interdictor Generator)\..*|With a fully operational Planetary (?:TransWarp drive|Shielding System).+|your planets to any sector you defend!|assured that no one will easily take over your planet!.*|will prevent not only enemy ships from landing,.*|the effects of the Photon Missile\..*|a series of geosynchronous satellites.*|to\.  You can build this level up to a considerable defensive power\.|one you must first have the raw materials on the planet to build it\.|An operational Interdictor Generator.*|intruders\..*|opponent from generating a warp field.*|sector\.|To upgrade this Citadel to level \d+, you must first have|the raw materials on the planet to build it\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex CitadelConstructionNarrativeRegex();

    [GeneratedRegex(@"^(?<leading> {12})(?<amount>.{11})(?<label>Colonists to support the construction,|units of Fuel Ore,|units of Organics,|units of Equipment and|days to construct\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex CitadelConstructionRequirementRegex();

    [GeneratedRegex(@"^You need (?<amount>\d[\d,]*)(?: units of (?<product>Fuel Ore|Organics|Equipment)| Colonists)(?<suffix> to build a citadel\.|\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex CitadelConstructionMissingRegex();

    [GeneratedRegex(@"^(?<prefix>Citadel will be completed in )(?<days>\d+)(?<suffix> days!)$", RegexOptions.CultureInvariant)]
    private static partial Regex CitadelConstructionCompletionRegex();

    [GeneratedRegex(@"^\(L\)eave or \(T\)ake (?<kind>Product|Colonists)\? (?<default>\[[TL]\]) $", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetTransferActionPromptRegex();

    [GeneratedRegex(@"^\(1\)Ore, \(2\)Org or \(3\)Equipment(?: Production)? ?\? $", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetTransferProductPromptRegex();

    [GeneratedRegex(@"^(?<prefix>How many (?:holds of .+|groups of Colonists) do you want to (?:take|leave) \()\[(?<maximum>\d[\d,]*)\](?<suffix> (?:empty holds|on board)\) \? )$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetTransferQuantityPromptRegex();

    [GeneratedRegex(@"^(?<prefix>There are currently )(?<fighters>\d[\d,]*)(?: )(?<suffix>Fighters on this planet\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetMilitaryStatusRegex();

    [GeneratedRegex(@"^Do you wish to \(L\)eave or \(T\)ake Fighters\? \[T\] \(Q to Exit\) (?<answer>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetMilitaryActionPromptRegex();

    [GeneratedRegex(@"^(?<prefix>How many Fighters do you want to (?:take|leave) )(?<limit>\([^)]*\)) (?<default>\[[^]]*\]) \? $", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetMilitaryQuantityPromptRegex();

    [GeneratedRegex(@"^(?<leading>\s*)Owned by:(?<owner>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetOwnerLineRegex();

    [GeneratedRegex(@"^Planet #(?<registry>\d+) in sector (?<sector>\d+):(?<name>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetDisplayHeaderRegex();

    [GeneratedRegex(@"^Class (?<class>[A-Za-z])(?<suffix>-[A-Za-z]+)?, (?<name>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetDisplayClassRegex();

    [GeneratedRegex(@"^(?<label>Created by:|Claimed by:)(?<owner>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetDisplayOwnerRegex();

    [GeneratedRegex(@"^(?<item>Fuel Ore |Organics |Equipment|Fighters )(?<colonists>.{10})(?<ratio>.{11})(?<daily>.{11})(?<planet>.{11})(?<ship>.{11})(?<maximum>.{11})$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetDisplayProductRowRegex();

    [GeneratedRegex(@"^Planet has a level (?<level>\d+) Citadel, treasury contains (?<credits>\d[\d,]*) credits\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetDisplayCitadelRegex();

    [GeneratedRegex(@"^in credits\.  Try again when you have more than (?<amount>\d[\d,]*) credits\.$", RegexOptions.CultureInvariant)]
    private static partial Regex TransporterCreditShortageRegex();

    [GeneratedRegex(@"^The cost for a field upgrade to this transporter is (?<amount>\d[\d,]*)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex TransporterUpgradeQuoteRegex();

    [GeneratedRegex(@"^(?<amount>\d[\d,]*) and get a free beamed installation!  Upgrades are$", RegexOptions.CultureInvariant)]
    private static partial Regex TransporterPurchaseQuoteRegex();

    [GeneratedRegex(@"^(?<amount>\d[\d,]*) credits have been deducted from your personal funds\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PersonalFundsDeductionRegex();

    [GeneratedRegex(@"^Military reaction=(?<reaction>\d+)%, QCannon power=(?<power>\d+)%, AtmosLvl=(?<atmosphere>\d+)%, SectLvl=(?<sector>\d+)%$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetDisplayMilitaryRegex();

    [GeneratedRegex(@"^(?<leading>\s*)████  Planetary Defense Shielding Power Level = (?<power>\d[\d,]*)  ████$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetDisplayShieldRegex();

    [GeneratedRegex(@"^(?<leading>\s*)Planetary Interdictor Generator = (?<state>ACTIVE|INACTIVE)$", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetDisplayInterdictorRegex();

    [GeneratedRegex(@"^Commerce report for (?<port>.+?)(?<tail>:\s+.*)$|^Commerce report for:\s+(?<tail>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommerceReportTitleRegex();

    [GeneratedRegex(@"^(?<prefix>You have )(?<credits>\d[\d,]*)(?<suffix> credits\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex CommerceCreditRegex();

    [GeneratedRegex(@"^Tax time! You are being taxed (?<amount>\d[\d,]*) credits \(5%\)$", RegexOptions.CultureInvariant)]
    private static partial Regex FederationTaxRegex();

    [GeneratedRegex(@"^For this generous contribution your alignment went up by (?<amount>\d[\d,]*) point\(s\)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex FederationTaxAlignmentRegex();

    [GeneratedRegex(@"^(?<prefix>For this (?:noble|malevolent) act your alignment went (?:up|down) by )(?<amount>\d[\d,]*)(?<suffix> point\(s\)\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex ActionAlignmentRegex();

    [GeneratedRegex(@"^(?<name>.+) docked (?<days>\d[\d,]*) day\(s\) ago\.$", RegexOptions.CultureInvariant)]
    private static partial Regex PortDockingLogEntryRegex();

    [GeneratedRegex(@"^(You have \d|Docking\.\.\.|No current ship docking log)", RegexOptions.CultureInvariant)]
    private static partial Regex CommerceStatusRegex();

    [GeneratedRegex(@"^(?<title>(?:OpenTW Trader Rankings : |Alien Rankings: ))(?<timestamp>\d{2}/\d{2}/\d{2} \d{2}:\d{2}:\d{2} [AP]M)$", RegexOptions.CultureInvariant)]
    private static partial Regex TraderRankingsTitleRegex();

    [GeneratedRegex(@"^ # .+ Corp        (?:Trader|Alien) Name                ?Ship Type\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TraderRankingsHeaderRegex();

    [GeneratedRegex(@"^--- -{21,22} -- ------------------------------ ------------------\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TraderRankingsSeparatorRegex();

    [GeneratedRegex(@"^(?<rank>\s*\d+)(?<gap1>\s+)(?<experience>-?\d[\d,]*)(?<gap2>\s+)(?<alignment>-?\d[\d,]*)(?<gap3>\s+)(?<corporation>\d+|\*\*)(?<gap4>\s+)(?<name>.{30})(?<gap5>\s)(?<ship>.+?)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TraderRankingValueRowRegex();

    [GeneratedRegex(@"^(?<rank>(?:  \d| \d{2}|\d{3}))(?<gap1> )(?<title>.{21})(?<gap2> )(?<corporation>(?: \d|\d{2}|\*\*))(?<gap3> )(?<name>.{30})(?<gap4> )(?<ship>.+?)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TraderRankingTitleRowRegex();

    [GeneratedRegex(@"^---- -{22} -{10}   ---- -{20,21} -{10}$", RegexOptions.CultureInvariant)]
    private static partial Regex TraderRankThresholdSeparatorRegex();

    [GeneratedRegex(@"^<(?<leftRank>\s*\d+)> (?<leftTitle>.+?)(?<leftGap>\s+)(?<leftExperience>\d[\d,]*)(?<middle>\s{3})<(?<rightRank>\s*\d+)> (?<rightTitle>.+?)(?<rightGap>\s+)(?<rightExperience>\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex TraderRankThresholdRowRegex();

    [GeneratedRegex(@"^[ ]*Items +Status +Trading +(?:% of max|On Dock) +OnBoard *$", RegexOptions.CultureInvariant)]
    private static partial Regex CommerceTableHeadingRegex();

    [GeneratedRegex(@"^[ ]*-{5} +-{6} +-{7} +(?:-{8}|-{7}) +-{7} *$", RegexOptions.CultureInvariant)]
    private static partial Regex CommerceTableSeparatorRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<sector>\d[\d,]*)(?<gap1>\s+)(?<fighters>\d[\d,]*)(?<gap2>\s{2,})(?<owner>.*?)(?<gap3>\s{2,})(?<type>Defensive|Offensive|Toll)$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedFighterReportRowRegex();

    [GeneratedRegex(@"^\s*Deployed  Fighter  Scan\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedFighterScanTitleRegex();

    [GeneratedRegex(@"^\s*Sector\s+Fighters\s+Personal/Corp\s+Mode\s+Tolls\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedFighterScanHeadingRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<sector>\d[\d,]*)(?<gap1>\s+)(?<fighters>\d[\d,]*[MBT]?)(?<gap2>\s+)(?<owner>Corp|Personal)(?<gap3>\s+)(?<mode>Defensive|Offensive|Toll)(?<gap4>\s+)(?<tolls>N/A|\d[\d,]*[MBT]?)$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedFighterScanRowRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<fighters>\d[\d,]*[MBT]?)(?<middle>\s+Total\s+)(?<tolls>\d[\d,]*[MBT]?)(?<suffix>\s+Total)$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedFighterScanTotalRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<sector>\d[\d,]*)(?<gap1>\s+)(?<armid>\d[\d,]*)(?<gap2>\s+)(?<limpet>\d[\d,]*)(?<gap3>\s{2,})(?<owner>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedMineReportRowRegex();

    [GeneratedRegex(@"^\s*(?:Deployed  Mine  Scan|Deployed  Limpet  Scan|Activated  Limpet  Scan)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedMineScanTitleRegex();

    [GeneratedRegex(@"^\s*Sector\s+(?:Mines\s+)?Personal/Corp\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedMineScanHeadingRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<sector>\d[\d,]*)(?<gap1>\s+)(?<mines>\d[\d,]*)(?<gap2>\s+)(?<owner>Corporate|Personal)(?<trailing>\s*)$", RegexOptions.CultureInvariant)]
    private static partial Regex DeployedMineScanRowRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<sector>\d[\d,]*)(?<gap>\s+)(?<owner>Corporate|Personal)(?<trailing>\s*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ActivatedLimpetScanRowRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<total>\d[\d,]*)(?<suffix>\s+Total)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex MineScanTotalRegex();

    [GeneratedRegex(@"^(?<name>\S.{0,38}\s+)(?<sector>\d+P?)(?<gap1>\s+)(?<fighters>\d[\d,]*(?:[KMTB])?)(?<gap2>\s+)(?<shields>\d[\d,]*(?:[KMTB])?)(?<gap3>\s+)(?<mines>\d[\d,]*)(?<gap4>\s+)(?<credits>\d[\d,]*(?:[KMTB])?)$", RegexOptions.CultureInvariant)]
    private static partial Regex CorporateAssetRowRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<ship>\d+)(?<gap1>\s+)(?<sector>\d+)(?<active>\+)?(?<gap2>\s*)(?<name>.{1,20}?)(?:(?<ownerGap>\s+)(?<owner>Corp))?(?<gap4>\s+)(?<fighters>\d[\d,]*(?:[KMTB])?)(?<gap5>\s+)(?<shields>\d[\d,]*(?:[KMTB])?)(?<gap6>\s+)(?<hops>\d+|\?+)(?<gap7>\s+)(?<type>.{1,23}?)(?<trailing>\s*)$", RegexOptions.CultureInvariant)]
    private static partial Regex AvailableShipScanRowRegex();

    [GeneratedRegex(@"^Sector(?<gap1>\s+)(?:(?<unexplored>\()(?<sector>\s*\d[\d,]*)\)|(?<sector>\d[\d,]*))(?<gap2>\s+)==>(?<gap3>\s+)(?<density>\d[\d,]*)(?<gap4>\s+)Warps(?<colon1>\s+:\s+)(?<warps>\d+)(?<gap5>\s+)NavHaz(?<colon2>\s+:\s+)(?<navhaz>\d+)%(?<gap6>\s+)Anom(?<colon3>\s+:\s+)(?<anom>Yes|No)$", RegexOptions.CultureInvariant)]
    private static partial Regex DensityScanRowRegex();

    [GeneratedRegex(@"^(?<leading>\s*)(?<ship>\d+)(?<gap1>\s+)(?<sector>\d+)(?<gap2>\s{2,})(?<name>.{1,21}?)(?<gap3>\s{2,})(?<type>.{1,20}?)(?<tail>\s+\d[\d,]*\s+\d[\d,]*\s+\d+/\d[\d,]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex ActiveShipScanRowRegex();

    [GeneratedRegex(@"^(?<label>Trader Name|Rank and Exp|Times Blown Up|Ship Name|Ship Info|Date Built|Turns to Warp|Current Sector|Turns left|Tractor Beam|Total Holds|Fighters|Shield points|Fuel Ore|Organics|Equipment|Colonists|Photon Missiles|Armid Mines(?:  T1)?|Limpet Mines T2|Genesis Torps|Atomic Detn\.|Corbomite Level|Ether Probes|Cloaking Devices?|Marker Beacons|Mine Disruptors|Psychic Probe|Planet Scanner|LongRange Scan|Interdictor ON|Transport Range|Credits)(?<gap>\s*): (?<value>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex InfoLabelValueLineRegex();

    [GeneratedRegex(@"^Corp(?<gap> +)# (?<number>\d+), (?<name>.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex InfoCorporationRegex();

    [GeneratedRegex(@"^(?<experience>\d[\d,]*) points, Alignment=(?<alignment>-?\d[\d,]*) (?<description>.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex InfoRankValueRegex();

    [GeneratedRegex(@"(?<label>Fuel Ore|Organics|Equipment|Colonists|Empty)=(?<amount>\d[\d,]*)", RegexOptions.CultureInvariant)]
    private static partial Regex InfoCargoEntryRegex();

    [GeneratedRegex(@"^(?:(?:\s{1,6}\d{1,6}|\d{7})){1,6}$", RegexOptions.CultureInvariant)]
    private static partial Regex KnownUniverseSectorRowRegex();

    [GeneratedRegex(@"^\s*\d+\s+T?\s+#\d+\s+", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetScanEntryRowRegex();

    [GeneratedRegex(@"^\s*(?:---|\d[\d,]*)\s+\([^)]+\)\s+", RegexOptions.CultureInvariant)]
    private static partial Regex PlanetScanTotalsRowRegex();

    [GeneratedRegex(@"^\s*(Ship\s+Sector\s+Ship Name|Ship\s+Sect\s+Name|Corp Member Name|Sector\s+Planet Name|Shields\s+Population|Items\s+Status|Deployed Fighters Report|Sector\s+Armid)", RegexOptions.CultureInvariant)]
    private static partial Regex StructuredTableHeadingRegex();

    [GeneratedRegex(@"^-{5,}$", RegexOptions.CultureInvariant)]
    private static partial Regex HyphenSeparatorRegex();

    [GeneratedRegex(@"^\s*(?:[-=]{5,}|[-=]{2,}(?:\s+[-=]{2,})+)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TableSeparatorRegex();

    [GeneratedRegex(@"^<(?<choice>[ANRSTQ])> (?<label>Attack this Port|Negotiate Planetary Trade Agreement|Rob this Port|Land on the StarDock|Trade at this Port|Quit, nevermind)$", RegexOptions.CultureInvariant)]
    private static partial Regex PortMenuChoiceLineRegex();

    [GeneratedRegex(@"^Combat scanners show enemy shields at (?<percent>\d+)%$", RegexOptions.CultureInvariant)]
    private static partial Regex CombatScannerReportRegex();

    [GeneratedRegex(@"<(?<choice>[A-Z0-9!+?])>", RegexOptions.CultureInvariant)]
    private static partial Regex AngleChoiceRegex();

    [GeneratedRegex(@"^\s*<[^>]+>|\s+<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex AngleChoiceLineRegex();

    [GeneratedRegex(@"^(?<choice>[A-Z])\s{1,2}[^:]+:", RegexOptions.CultureInvariant)]
    private static partial Regex SingleLetterMenuLineRegex();

    [GeneratedRegex(@"(?<=[(, ])(?<choice>[A-Z0-9?!/`';=])(?=[)])", RegexOptions.CultureInvariant)]
    private static partial Regex PromptChoiceRegex();

    [GeneratedRegex(@"\[(?<default>[^\]]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex DefaultChoiceRegex();

    [GeneratedRegex(@"<ENTER>", RegexOptions.CultureInvariant)]
    private static partial Regex EnterTokenRegex();

    [GeneratedRegex(@"\d[\d,]*", RegexOptions.CultureInvariant)]
    private static partial Regex NumberRegex();

    [GeneratedRegex(@"\b(?:Yes|No|True|False|N/A)\b", RegexOptions.CultureInvariant)]
    private static partial Regex BooleanValueRegex();

    [GeneratedRegex(@"^(Deployed Fighters Report|Mines are in use|Sector\s+Armid|Relative Density Scan|-{5,}|.*Report Sector)", RegexOptions.CultureInvariant)]
    private static partial Regex ReportLineRegex();

    [GeneratedRegex(@"^The Ferrengi (?:take all \d[\d,]* hold\(s\) of (?:Fule Ore|Organics|Equipment)|shove all \d[\d,]* hold\(s\) of Colonists into deep space!|take \d[\d,]* holds\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassicFerrengiTributeRegex();
}
