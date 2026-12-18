namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private const int MaximumClassicAlienSlots = 50;
    private const int MaximumClassicAlienNameLength = 25;
    private readonly List<ClassicAlienState> _classicAlienRoster = [];

    public IReadOnlyList<ClassicAlienState> ClassicAlienRoster
    {
        get
        {
            lock (_executionGate)
            {
                return _classicAlienRoster
                    .OrderBy(alien => alien.Slot)
                    .ToArray();
            }
        }
    }

    public void ReplaceClassicAlienRoster(IEnumerable<ClassicAlienState> roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        lock (_executionGate)
        {
            var validated = ValidateClassicAlienRoster(roster, _sectors);
            _classicAlienRoster.Clear();
            _classicAlienRoster.AddRange(validated);
        }
    }

    private static ClassicAlienState[] ValidateClassicAlienRoster(
        IEnumerable<ClassicAlienState> roster,
        IReadOnlyDictionary<long, Sector> sectors)
    {
        var validated = roster
            .OrderBy(alien => alien.Slot)
            .ToArray();
        if (validated.Length > MaximumClassicAlienSlots ||
            validated.Select(alien => alien.Slot).Distinct().Count() != validated.Length)
        {
            throw new InvalidDataException(
                "OpenTW classic alien state contains duplicate or excess roster slots.");
        }

        foreach (var alien in validated)
        {
            if (alien.Slot is < 1 or > MaximumClassicAlienSlots ||
                !IsValidClassicAlienName(alien.Name) ||
                !IsValidClassicAlienName(alien.ShipName) ||
                alien.ShipMake is < 0 or > 9 ||
                alien.ShipClass is < 0 or > 26 ||
                (alien.CurrentSectorId != 0 && !sectors.ContainsKey(alien.CurrentSectorId)) ||
                alien.Shields is < 0 or > 2_000 ||
                alien.Fighters is < 0 or > 30_000 ||
                alien.Holds is < 0 or > 250 ||
                alien.Corbomite is < 0 or > 1_000 ||
                alien.Experience is < 0 or > short.MaxValue ||
                alien.Alignment is < short.MinValue or > short.MaxValue ||
                !double.IsFinite(alien.Credits) ||
                alien.Credits < 0)
            {
                throw new InvalidDataException("OpenTW snapshot contains invalid classic alien state.");
            }
        }

        return validated;
    }

    private static bool IsValidClassicAlienName(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= MaximumClassicAlienNameLength &&
        !value.Any(char.IsControl);

    private ShipClassDefinition? FindClassicAlienShipClass(ClassicAlienState alien) =>
        ShipCatalog.FirstOrDefault(ship => ship.CategoryNumber == alien.ShipClass);

    private string GetClassicAlienShipType(ClassicAlienState alien) =>
        FindClassicAlienShipClass(alien)?.Name ??
        "Ship Class " + alien.ShipClass.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private double GetClassicAlienDefensiveOdds(ClassicAlienState alien) =>
        FindClassicAlienShipClass(alien)?.DefensiveOdds ?? 1d;

    private ClassicAlienState UpdateClassicAlienCombatState(
        ClassicAlienState alien,
        int shields,
        int fighters)
    {
        var updated = alien with
        {
            Shields = shields,
            Fighters = fighters
        };
        var index = _classicAlienRoster.FindIndex(candidate => candidate.Slot == alien.Slot);
        if (index >= 0)
        {
            _classicAlienRoster[index] = updated;
        }

        return updated;
    }

    private void AppendClassicAlienCombatReward(
        PlayerState attacker,
        ClassicAlienState target,
        long fightersLost,
        System.Text.StringBuilder output)
    {
        var relationship = DetermineAlignmentRelationship(attacker.Alignment, target.Alignment);
        var delta = OpenTwFormulas.CalculateTraderCombatDelta(
            fightersLost,
            target.Alignment,
            relationship);
        var experience = (long)Math.Floor(delta.Experience);
        var alignment = (long)Math.Truncate(delta.Alignment);
        var progress = ApplyTraderProgress(attacker, experience, alignment);
        if (experience > 0)
        {
            output
                .Append("For attacking this ")
                .Append(GetClassicAlienCombatDescriptor(target))
                .Append(" you receive ")
                .Append(progress.AppliedExperience.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
                .Append(" experience point(s).\r\n")
                .Append(RenderProgressRankChange(progress, attacker));
        }

        AppendAlignmentChange(output, progress);
    }

    private bool ResolveClassicAlienDefeat(
        PlayerState attacker,
        ClassicAlienState target,
        System.Text.StringBuilder output)
    {
        IncrementCurrentShipKillCount(attacker);
        var reward = OpenTwFormulas.CalculateTraderDefeatReward(target.Experience, target.Alignment);
        var progress = ApplyTraderProgress(
            attacker,
            (long)Math.Floor(reward.Experience),
            (long)Math.Truncate(reward.Alignment));
        var credits = (long)Math.Clamp(Math.Floor(target.Credits), 0d, long.MaxValue);
        attacker.Credits = checked(attacker.Credits + credits);

        output
            .Append("For defeating this ")
            .Append(GetClassicAlienCombatDescriptor(target))
            .Append(" you receive ")
            .Append(progress.AppliedExperience.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
            .Append(" experience point(s).\r\n")
            .Append(RenderProgressRankChange(progress, attacker));
        AppendAlignmentChange(output, progress);
        if (credits > 0)
        {
            output
                .Append("You find ")
                .Append(target.Name)
                .Append("'s credits worth ")
                .Append(credits.ToString("N0", System.Globalization.CultureInfo.InvariantCulture))
                .Append("!\r\n");
        }

        var shipType = GetClassicAlienShipType(target);
        var captured = HasFreeShipRecord(attacker, attacker.CorporationNumber > 0) &&
            CanCaptureShip(hasEscapePod: true, occupied: true);
        _classicAlienRoster.RemoveAll(alien => alien.Slot == target.Slot);
        if (captured && FindClassicAlienShipClass(target) is { } shipClass)
        {
            var shipId = NextOwnedShipId(attacker);
            var ship = CreatePurchasedShip(
                shipId,
                target.ShipName,
                shipClass,
                target.CurrentSectorId,
                attacker.CorporationNumber > 0,
                string.Empty);
            ship.Holds = Math.Min(target.Holds, ship.MaxHolds);
            ship.Fighters = 0;
            ship.Shields = 0;
            ship.CorbomiteDevices = target.Corbomite;
            attacker.Ships[shipId] = ship;
            RecordDailyLog(attacker.Name + " captured Alien Trader " + target.Name + "'s " + shipType + "!");
            output.Append("The ship is abandoned! Its all yours!\r\n");
            return false;
        }

        RecordDailyLog(attacker.Name + " DESTROYED Alien Trader " + target.Name + "'s " + shipType + "!");
        if (_sectors.TryGetValue(target.CurrentSectorId, out var sector))
        {
            sector.AddNavigationHazard(1);
        }
        output
            .Append("The ship is abandoned! Its all yours!\r\n")
            .Append("Just as you're ready to board it, it self destructs!\r\n");
        return false;
    }

    private static string GetClassicAlienCombatDescriptor(ClassicAlienState target) =>
        target.Alignment < 0 ? "slimeball" : target.Alignment > 0 ? "do-gooder" : "trader";
}
