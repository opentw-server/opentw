using OpenTW.Core.Output;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private const int MaximumClassicFerrengiSlots = 40;
    private const int MaximumClassicFerrengiNameLength = 25;
    private const short MinimumClassicFerrengiCorporationGrudge = -60;
    private const short MaximumClassicFerrengiCorporationGrudge = -11;
    private readonly List<ClassicFerrengiState> _classicFerrengiRoster = [];

    private readonly record struct ClassicFerrengiSurrenderResult(
        int FuelOreTaken,
        int OrganicsTaken,
        int EquipmentTaken,
        int ColonistsJettisoned,
        int HoldsSeized,
        int TributeValue,
        bool InsufficientTribute,
        ClassicFerrengiState Ferrengi);

    public IReadOnlyList<ClassicFerrengiState> ClassicFerrengiRoster
    {
        get
        {
            lock (_executionGate)
            {
                return _classicFerrengiRoster
                    .OrderBy(ferrengi => ferrengi.Slot)
                    .ToArray();
            }
        }
    }

    public void ReplaceClassicFerrengiRoster(IEnumerable<ClassicFerrengiState> roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        lock (_executionGate)
        {
            var validated = ValidateClassicFerrengiRoster(roster, _sectors);
            _classicFerrengiRoster.Clear();
            _classicFerrengiRoster.AddRange(validated);
        }
    }

    private ClassicFerrengiState[] ValidateClassicFerrengiRoster(
        IEnumerable<ClassicFerrengiState> roster,
        IReadOnlyDictionary<long, Sector> sectors)
    {
        var validated = roster
            .OrderBy(ferrengi => ferrengi.Slot)
            .ToArray();
        if (validated.Length > MaximumClassicFerrengiSlots ||
            validated.Select(ferrengi => ferrengi.Slot).Distinct().Count() != validated.Length)
        {
            throw new InvalidDataException(
                "OpenTW classic Ferrengi state contains duplicate or excess roster slots.");
        }

        foreach (var ferrengi in validated)
        {
            if (ferrengi.Slot is < 1 or > MaximumClassicFerrengiSlots ||
                !IsValidClassicFerrengiName(ferrengi.Name) ||
                !IsValidClassicFerrengiName(ferrengi.ShipName) ||
                (ferrengi.CurrentSectorId != 0 &&
                    (IsFederationArmamentSector(ferrengi.CurrentSectorId) ||
                     !sectors.ContainsKey(ferrengi.CurrentSectorId))) ||
                (ferrengi.DestinationSectorId != 0 &&
                    !sectors.ContainsKey(ferrengi.DestinationSectorId)) ||
                ferrengi.Fighters is < 0 or > 30_000 ||
                ferrengi.Shields is < 0 or > 2_000 ||
                ferrengi.Corbomite is < 0 or > 1_000 ||
                !IsValidClassicFerrengiGrudge(ferrengi.FirstGrudge) ||
                !IsValidClassicFerrengiGrudge(ferrengi.SecondGrudge) ||
                !IsValidClassicFerrengiGrudge(ferrengi.ThirdGrudge) ||
                !Enum.IsDefined(ferrengi.OperatingMode))
            {
                throw new InvalidDataException("OpenTW snapshot contains invalid classic Ferrengi state.");
            }
        }

        return validated;
    }

    private static bool IsValidClassicFerrengiName(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= MaximumClassicFerrengiNameLength &&
        !value.Any(char.IsControl);

    private static bool IsValidClassicFerrengiGrudge(short grudge) =>
        grudge >= 0 ||
        grudge is >= MinimumClassicFerrengiCorporationGrudge and <= MaximumClassicFerrengiCorporationGrudge;

    private static short EncodeClassicFerrengiCorporationGrudge(int corporationNumber)
    {
        if (corporationNumber is < 1 or > 50)
        {
            throw new ArgumentOutOfRangeException(
                nameof(corporationNumber),
                corporationNumber,
                "Classic Ferrengi corporation grudges require corporation 1 through 50.");
        }

        return checked((short)(-10 - corporationNumber));
    }

    private static int? DecodeClassicFerrengiCorporationGrudge(short grudge) =>
        grudge is >= MinimumClassicFerrengiCorporationGrudge and <= MaximumClassicFerrengiCorporationGrudge
            ? -10 - grudge
            : null;

    private static ClassicFerrengiState AdvanceClassicFerrengiGeneration(ClassicFerrengiState ferrengi) =>
        ferrengi with { Generation = unchecked((ushort)(ferrengi.Generation + 1)) };

    private static string GetClassicFerrengiShipType(ClassicFerrengiState ferrengi) =>
        ferrengi.Slot switch
        {
            < 20 => "Ferrengi Assault Trader",
            < 30 => "Ferrengi Battle Cruiser",
            _ => "Ferrengi Dreadnought"
        };

    private static ClassicFerrengiSurrenderResult ResolveClassicFerrengiSurrender(
        PlayerState player,
        ClassicFerrengiState ferrengi)
    {
        var fuelOre = Math.Max(0, player.FuelOre);
        var organics = Math.Max(0, player.Organics);
        var equipment = Math.Max(0, player.Equipment);
        var colonists = Math.Max(0, player.Colonists);
        var tributeValue = checked((fuelOre * 25) + (organics * 50) + (equipment * 90));

        player.FuelOre = 0;
        player.Organics = 0;
        player.Equipment = 0;
        player.Colonists = 0;

        var insufficientTribute = tributeValue < checked(player.Holds * 50);
        var holdsSeized = insufficientTribute
            ? (int)Math.Truncate(player.Holds * 0.1d)
            : 0;
        player.Holds = Math.Max(0, player.Holds - holdsSeized);

        var updatedFerrengi = ferrengi with
        {
            Corbomite = (int)Math.Truncate(tributeValue / 1_000d) + holdsSeized
        };

        return new ClassicFerrengiSurrenderResult(
            fuelOre,
            organics,
            equipment,
            colonists,
            holdsSeized,
            tributeValue,
            insufficientTribute,
            updatedFerrengi);
    }

    private ShipClassDefinition? FindClassicFerrengiShipClass(ClassicFerrengiState ferrengi) =>
        ShipCatalog.FirstOrDefault(ship => ship.CategoryNumber == GetClassicFerrengiShipCategory(ferrengi));

    private static int GetClassicFerrengiShipCategory(ClassicFerrengiState ferrengi) =>
        ferrengi.Slot switch
        {
            < 20 => 17,
            < 30 => 18,
            _ => 19
        };

    private double GetClassicFerrengiDefensiveOdds(ClassicFerrengiState ferrengi) =>
        FindClassicFerrengiShipClass(ferrengi)?.DefensiveOdds ?? 1d;

    private ClassicFerrengiState UpdateClassicFerrengiCombatState(
        ClassicFerrengiState ferrengi,
        int shields,
        int fighters)
    {
        var updated = AdvanceClassicFerrengiGeneration(ferrengi with
        {
            Shields = shields,
            Fighters = fighters
        });
        var index = _classicFerrengiRoster.FindIndex(candidate => candidate.Slot == ferrengi.Slot);
        if (index >= 0)
        {
            _classicFerrengiRoster[index] = updated;
        }

        return updated;
    }

    private ClassicFerrengiState? ResolvePendingClassicFerrengiTarget(PlayerState player)
    {
        if (player.PendingClassicFerrengiSlot is not { } slot)
        {
            return null;
        }

        return _classicFerrengiRoster.FirstOrDefault(ferrengi =>
            ferrengi.Slot == slot &&
            ferrengi.CurrentSectorId == player.CurrentSectorId &&
            ferrengi.CurrentSectorId != 0);
    }

    private ClassicFerrengiState? FindClassicFerrengiContact(PlayerState player)
    {
        if (!_gameplayRules.InternalFerrengiEnabled ||
            player.ClassicFerrengiDisposition <= 0 ||
            player.PromptMode != PromptMode.Command ||
            player.Fighters + player.Shields <= 50 &&
            player.Holds <= (FindCurrentShipClass(player)?.StartHolds ?? _gameplayRules.InitialHolds))
        {
            return null;
        }

        return _classicFerrengiRoster
            .Where(ferrengi =>
                ferrengi.CurrentSectorId == player.CurrentSectorId &&
                ferrengi.CurrentSectorId != 0)
            .OrderBy(ferrengi => ferrengi.Slot)
            .FirstOrDefault();
    }

    private string RenderCommandCyclePrompt(PlayerState player)
    {
        var ferrengi = FindClassicFerrengiContact(player);
        if (ferrengi is null)
        {
            return RenderBaseCommandPrompt(player);
        }

        player.PendingClassicFerrengiSlot = ferrengi.Slot;
        if (HasClassicFerrengiGrudge(ferrengi, player))
        {
            player.ClassicFerrengiDisposition = Math.Max(3, player.ClassicFerrengiDisposition);
            var output = new System.Text.StringBuilder(RenderClassicFerrengiThreat(player));
            var eliminated = ResolveClassicFerrengiAttack(player, ferrengi, output);
            player.PendingClassicFerrengiSlot = null;
            player.PromptMode = PromptMode.Command;
            if (eliminated || player.CurrentSectorId != ferrengi.CurrentSectorId)
            {
                AppendPendingSystemNotificationsInline(player, output);
            }

            if (!eliminated)
            {
                output.Append(RenderBaseCommandPrompt(player));
            }
            return output.ToString();
        }

        if (player.ClassicFerrengiDisposition == 2)
        {
            var output = new System.Text.StringBuilder();
            var eliminated = ResolveClassicFerrengiAttack(player, ferrengi, output);
            if (eliminated)
            {
                player.PendingClassicFerrengiSlot = null;
                player.PromptMode = PromptMode.Command;
                AppendPendingSystemNotificationsInline(player, output);
                return output.ToString();
            }

            if (player.CurrentSectorId != ferrengi.CurrentSectorId)
            {
                player.PendingClassicFerrengiSlot = null;
                player.PromptMode = PromptMode.Command;
                AppendPendingSystemNotificationsInline(player, output);
                output.Append(RenderBaseCommandPrompt(player));
                return output.ToString();
            }

            player.PromptMode = PromptMode.ClassicFerrengiContact;
            output.Append(RenderClassicFerrengiEncounter(ferrengi));
            return output.ToString();
        }

        player.PromptMode = PromptMode.ClassicFerrengiContact;
        return RenderClassicFerrengiEncounter(ferrengi);
    }

    private static bool HasClassicFerrengiGrudge(ClassicFerrengiState ferrengi, PlayerState player)
    {
        var grudges = new[] { ferrengi.FirstGrudge, ferrengi.SecondGrudge, ferrengi.ThirdGrudge };
        return grudges.Any(grudge =>
            grudge == player.TraderNumber ||
            player.CorporationNumber > 0 && DecodeClassicFerrengiCorporationGrudge(grudge) == player.CorporationNumber);
    }

    private static string RenderClassicFerrengiEncounter(ClassicFerrengiState ferrengi) =>
        "\r\n" +
        "We will exact tribute from you and then be on our way, otherwise we \r\n" +
        "will turn your excuse for a ship into so many pieces of space junk. \r\n\r\n" +
        RenderClassicFerrengiContactPrompt();

    private static string RenderClassicFerrengiContactPrompt() =>
        "Choose your action, Captain : (F)lee, (A)ttack, (S)urrender, (I)nfo ? ";

    private GameCommandResult ExecuteClassicFerrengiContactPrompt(PlayerState player, string command)
    {
        var ferrengi = ResolvePendingClassicFerrengiTarget(player);
        if (ferrengi is null)
        {
            player.PendingClassicFerrengiSlot = null;
            player.PromptMode = PromptMode.Command;
            return new GameCommandResult("\r\n" + RenderCommandCyclePrompt(player));
        }

        var selection = command.Length == 0 ? 'F' : char.ToUpperInvariant(command[0]);
        return selection switch
        {
            'A' => EnterClassicFerrengiCombat(player, ferrengi, returnToContact: true, fleeAfterCombat: false),
            'F' => ExecuteClassicFerrengiFlee(player, ferrengi),
            'I' => new GameCommandResult(RenderInfo(player) + "\r\n" + RenderClassicFerrengiContactPrompt()),
            'S' => ExecuteClassicFerrengiSurrender(player, ferrengi),
            _ => new GameCommandResult(string.Empty)
        };
    }

    private GameCommandResult EnterClassicFerrengiCombat(
        PlayerState player,
        ClassicFerrengiState ferrengi,
        bool returnToContact,
        bool fleeAfterCombat)
    {
        SetPendingAttackTarget(player, new AttackConfirmationTarget(null, null, null, null, ferrengi));
        player.PendingClassicFerrengiReturnToContact = returnToContact;
        player.PendingClassicFerrengiFleeAfterCombat = fleeAfterCombat;
        if (fleeAfterCombat)
        {
            player.ClassicFerrengiDisposition = 2;
        }

        player.PromptMode = PromptMode.PlayerAttackQuantity;
        var scanner = FindCurrentShipClass(player)?.HasCombatScanner == true
            ? RenderClassicFerrengiCombatScannerLine(ferrengi)
            : string.Empty;
        return new GameCommandResult(scanner + BeginShipAttackQuantityRead(player));
    }

    private GameCommandResult ExecuteClassicFerrengiFlee(
        PlayerState player,
        ClassicFerrengiState ferrengi)
    {
        player.ClassicFerrengiDisposition = 2;
        var output = new System.Text.StringBuilder();
        var eliminated = ResolveClassicFerrengiAttack(player, ferrengi, output);
        output.Append("\r\nWe WILL meet again, Hooman!\r\n");
        var currentFerrengi = _classicFerrengiRoster.FirstOrDefault(candidate => candidate.Slot == ferrengi.Slot);
        if (currentFerrengi is not null)
        {
            MoveClassicFerrengiAfterContact(currentFerrengi);
        }
        player.PendingClassicFerrengiSlot = null;
        player.PromptMode = PromptMode.Command;
        if (eliminated || player.CurrentSectorId != ferrengi.CurrentSectorId)
        {
            AppendPendingSystemNotificationsInline(player, output);
        }

        if (!eliminated)
        {
            output.Append(RenderBaseCommandPrompt(player));
        }

        return new GameCommandResult(output.ToString(), ExitToGameMenu: eliminated);
    }

    private static void AppendPendingSystemNotificationsInline(
        PlayerState player,
        System.Text.StringBuilder output)
    {
        while (player.PendingSystemNotifications.TryDequeue(out var notification))
        {
            output
                .Append("\r\n")
                .Append(notification.Text)
                .Append("\r\n");
        }
    }

    private bool ResolveClassicFerrengiAttack(
        PlayerState player,
        ClassicFerrengiState ferrengi,
        System.Text.StringBuilder output)
    {
        if (IsTruceActive) return false;
        var shipClass = FindClassicFerrengiShipClass(ferrengi);
        var maximumWave = checked((int)Math.Min(
            ferrengi.Fighters,
            Math.Max(1, shipClass?.MaxFightersPerAttack ?? ferrengi.Fighters)));
        if (maximumWave <= 0)
        {
            return false;
        }

        var wave = CalculateClassicFerrengiAttackWave(ferrengi, maximumWave);
        output
            .Append("\r\na Ferrengi ship is powering up weapons systems!\r\n")
            .Append("a Ferrengi ship launches a wave of fighters at ")
            .Append(player.Name)
            .Append("\r\n");

        var damage = OpenTwFormulas.CalculateShipCombatDamage(
            wave,
            shipClass?.OffensiveOdds ?? 1d,
            GetCombatDefensiveOdds(player),
            player.Shields,
            player.Fighters,
            _randomNext);
        player.Shields = Math.Max(0, player.Shields - damage.ShieldDamage);
        player.Fighters = Math.Max(0, player.Fighters - damage.FighterDamage);
        UpdateClassicFerrengiCombatState(
            ferrengi,
            ferrengi.Shields,
            ferrengi.Fighters - checked((int)damage.AttackerLosses));
        QueueClassicFerrengiCombatReport(player, ferrengi, damage);
        if (damage.BattlePoints > 0)
        {
            ApplyAccidentalPhotonDetonation(player);
        }

        if (!IsShipDestroyed(player))
        {
            SyncCurrentShip(player);
            return false;
        }

        var destroyedShipType = player.ShipType;
        return LaunchEscapePod(
            player,
            "Ferrengi " + ferrengi.Name,
            salvageOwner: null,
            destroyedShipType,
            player.HasEscapePod,
            player.IsEscapePod,
            abandonedShip: false);
    }

    private static int CalculateClassicFerrengiAttackWave(
        ClassicFerrengiState ferrengi,
        int maximum)
    {
        var sequence = ferrengi.Slot + ((long)ferrengi.Generation * 37);
        var percentage = 25 + (int)Math.Abs(sequence % 76);
        return Math.Max(1, maximum * percentage / 100);
    }

    private void QueueClassicFerrengiCombatReport(
        PlayerState target,
        ClassicFerrengiState ferrengi,
        ShipCombatDamage damage)
    {
        var report = new System.Text.StringBuilder("Ferrengi ")
            .Append(ferrengi.Name)
            .Append(" destroyed ");
        if (damage.ShieldDamage > 0)
        {
            report
                .Append(damage.ShieldDamage.ToString(System.Globalization.CultureInfo.InvariantCulture))
                .Append(" shield points and ");
        }

        report
            .Append(damage.FighterDamage.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Append(" fighters.");
        target.Mailbox.Add(new PlayerMailMessage(
            "Shipboard Computers",
            _timeProvider.GetUtcNow(),
            [report.ToString()]));
        target.PendingSystemNotifications.Enqueue(new PlayerSystemNotification(
            "Shipboard Computers " + report));
    }

    private GameCommandResult ExecuteClassicFerrengiSurrender(
        PlayerState player,
        ClassicFerrengiState ferrengi)
    {
        var result = ResolveClassicFerrengiSurrender(player, ferrengi);
        var index = _classicFerrengiRoster.FindIndex(candidate => candidate.Slot == ferrengi.Slot);
        if (index >= 0)
        {
            _classicFerrengiRoster[index] = AdvanceClassicFerrengiGeneration(result.Ferrengi);
        }

        player.ClassicFerrengiDisposition = 0;
        player.PendingClassicFerrengiSlot = null;
        player.PromptMode = PromptMode.Command;
        SyncCurrentShip(player);

        var output = new System.Text.StringBuilder("\r\n");
        AppendClassicFerrengiTributeLine(output, result.FuelOreTaken, "Fule Ore");
        AppendClassicFerrengiTributeLine(output, result.OrganicsTaken, "Organics");
        AppendClassicFerrengiTributeLine(output, result.EquipmentTaken, "Equipment");
        if (result.ColonistsJettisoned > 0)
        {
            output
                .Append("The Ferrengi shove all ")
                .Append(result.ColonistsJettisoned.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
                .Append(" hold(s) of Colonists into deep space!\r\n");
        }

        if (result.InsufficientTribute)
        {
            output
                .Append("Hooman! This is NOT ENOUGH!\r\n")
                .Append("We will take some of your holds to make it worth our time!\r\n")
                .Append("The Ferrengi take ")
                .Append(result.HoldsSeized.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
                .Append(" holds.\r\n");
        }

        output.Append("\r\n").Append(RenderCommandCyclePrompt(player));
        return new GameCommandResult(output.ToString());
    }

    private static void AppendClassicFerrengiTributeLine(
        System.Text.StringBuilder output,
        int quantity,
        string product)
    {
        if (quantity <= 0)
        {
            return;
        }

        output
            .Append("The Ferrengi take all ")
            .Append(quantity.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
            .Append(" hold(s) of ")
            .Append(product)
            .Append("\r\n");
    }

    private string RenderClassicFerrengiThreat(PlayerState player)
    {
        var threat = player.ClassicFerrengiThreatCounter++ switch
        {
            0 => "\"I've been searching for you " + player.Name + "...\"",
            1 => "\"You Hooman Vermeen!  I will kill you!\"",
            2 => "\"You will NOT escape me, " + player.Name + "...\"",
            3 => "\"Ferrengi Children fight better than " + player.Name + "...\"",
            4 => "\"You sniveling monkey man, we will eat your heart!\"",
            5 => "\"Nothing can save you, you eater of grubs!\"",
            6 => "\"I bet you think you're pretty smart, you stupid Hooman!\"",
            7 => "\"I'm calling the whole Ferrengi Empire to attack you!\"",
            8 => "\"The Ferrengi will not rest until you are DEAD HOOMAN!\"",
            9 => "\"We will attack when you LEAST expect it monkey man!\"",
            _ => "\"To the DEATH then, Hooman Scum!\""
        };
        return "\r\n" + threat + "\r\n";
    }

    private string RenderClassicFerrengiCombatScannerLine(ClassicFerrengiState target) =>
        RenderCombatScannerLine(target.Shields, FindClassicFerrengiShipClass(target)?.MaxShields ?? target.Shields);

    private bool ResolveClassicFerrengiDefeat(
        PlayerState attacker,
        ClassicFerrengiState target,
        System.Text.StringBuilder output)
    {
        IncrementCurrentShipKillCount(attacker);
        var shipType = GetClassicFerrengiShipType(target);
        var captured = HasFreeShipRecord(attacker, attacker.CorporationNumber > 0) &&
            CanCaptureShip(hasEscapePod: true, occupied: true);
        _classicFerrengiRoster.RemoveAll(ferrengi => ferrengi.Slot == target.Slot);

        output
            .Append("The craven Ferrengi turns tail and runs in his escape pod!\r\n")
            .Append("Too bad, the Feds will not grant you a reward for this.\r\n\r\n")
            .Append("The ship is abandoned! Its all yours!\r\n");
        if (captured && FindClassicFerrengiShipClass(target) is { } shipClass)
        {
            var shipId = NextOwnedShipId(attacker);
            var ship = CreatePurchasedShip(
                shipId,
                target.ShipName,
                shipClass,
                target.CurrentSectorId,
                attacker.CorporationNumber > 0,
                string.Empty);
            ship.Holds = Math.Min(shipClass.StartHolds, ship.MaxHolds);
            ship.Fighters = 0;
            ship.Shields = 0;
            ship.CorbomiteDevices = target.Corbomite;
            attacker.Ships[shipId] = ship;
            RecordDailyLog(attacker.Name + " captured Ferrengi " + target.Name + "'s " + shipType + "!");
            return false;
        }

        RecordDailyLog(attacker.Name + " DESTROYED Ferrengi " + target.Name + "'s " + shipType + "!");
        if (_sectors.TryGetValue(target.CurrentSectorId, out var sector))
        {
            sector.AddNavigationHazard(1);
        }

        output.Append("Just as you're ready to board it, it self destructs!\r\n");
        return false;
    }

    private void MoveClassicFerrengiAfterContact(ClassicFerrengiState ferrengi)
    {
        if (!_sectors.TryGetValue(ferrengi.CurrentSectorId, out var sector))
        {
            return;
        }

        var destinations = sector.Warps
            .Where(destination => destination >= 11 && _sectors.ContainsKey(destination))
            .ToArray();
        if (destinations.Length == 0)
        {
            return;
        }

        var destination = destinations[_randomNext(0, destinations.Length)];
        var index = _classicFerrengiRoster.FindIndex(candidate => candidate.Slot == ferrengi.Slot);
        if (index >= 0)
        {
            _classicFerrengiRoster[index] = AdvanceClassicFerrengiGeneration(ferrengi with
            {
                CurrentSectorId = destination
            });
        }
    }

    private static TerminalOutput RenderClassicFerrengiAttackConfirmationOutput(
        PlayerState attacker,
        ClassicFerrengiState target)
    {
        var output = new TerminalOutputBuilder()
            .AppendAnsiSequence("\u001b[0;32m").AppendPreformattedText("Attack ")
            .AppendAnsiSequence("\u001b[0;1;36m").AppendPreformattedText(target.Name + "'s ")
            .AppendAnsiSequence("\u001b[0;1;31m").AppendPreformattedText(GetClassicFerrengiShipType(target));
        return AppendAttackConfirmationStrengths(output, attacker.Fighters, target.Fighters);
    }
}
