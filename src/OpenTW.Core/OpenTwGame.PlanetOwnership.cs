using System.Text.Json.Serialization;

namespace OpenTW.Core;

public enum PlanetOwnerKind
{
    Unresolved,
    Unclaimed,
    Trader,
    Corporation,
    AlienRace,
    Rogue
}

public sealed record PlanetOwnership(
    PlanetOwnerKind Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] Guid PlayerId = default,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int CorporationNumber = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AlienRaceId = null);

public sealed partial class OpenTwGame
{
    private static PlanetOwnership PlanetOwnershipFor(PlayerState player, bool corporate) =>
        corporate && player.CorporationNumber > 0
            ? new(PlanetOwnerKind.Corporation, CorporationNumber: player.CorporationNumber)
            : new(PlanetOwnerKind.Trader, PlayerId: player.Id);

    private static bool IsLegacyNeutralPlanetOwner(string name) =>
        string.IsNullOrWhiteSpace(name) ||
        name.Equals("OpenTW", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("<UNKNOWN>", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("Unclaimed", StringComparison.OrdinalIgnoreCase);

    private bool IsPlanetOwnedByAlienRace(PlanetInventory inventory, string raceName)
    {
        if (inventory.Ownership is not { } owner)
            return inventory.OwnerName.Equals(raceName, StringComparison.OrdinalIgnoreCase);
        if (owner.Kind == PlanetOwnerKind.AlienRace)
            return _alienRaceDefinitions.Any(race =>
                race.RaceId.Equals(owner.AlienRaceId, StringComparison.OrdinalIgnoreCase) &&
                race.SingularName.Equals(raceName, StringComparison.OrdinalIgnoreCase));
        return owner.Kind == PlanetOwnerKind.Trader &&
            _players.TryGetValue(owner.PlayerId, out var player) && player.IsAlien &&
            player.AlienRaceName.Equals(raceName, StringComparison.OrdinalIgnoreCase);
    }

    private void RestoreLegacyPlanetOwnership()
    {
        foreach (var sectorId in _planetSectorIds)
        {
            var sector = _sectors[sectorId];
            for (var i = 0; i < sector.Planets.Count; i++)
            {
                var planet = sector.GetPlanetInventoryAt(i);
                planet.Ownership ??= InferLegacyPlanetOwnership(planet.OwnerName);
                var owner = planet.Ownership;
                if (!Enum.IsDefined(owner.Kind) ||
                    (owner.Kind == PlanetOwnerKind.Trader) != (owner.PlayerId != Guid.Empty) ||
                    (owner.Kind == PlanetOwnerKind.Corporation) != (owner.CorporationNumber > 0) ||
                    owner.CorporationNumber < 0 ||
                    (owner.Kind == PlanetOwnerKind.AlienRace) != !string.IsNullOrWhiteSpace(owner.AlienRaceId))
                    throw new InvalidDataException("Planet ownership identity is invalid.");
            }
        }
    }

    private PlanetOwnership InferLegacyPlanetOwnership(string displayName)
    {
        if (IsLegacyNeutralPlanetOwner(displayName)) return new(PlanetOwnerKind.Unclaimed);
        var candidates = new HashSet<PlanetOwnership>();
        if (TryParsePlanetCorporationNumber(displayName, out var corporation))
            candidates.Add(new(PlanetOwnerKind.Corporation, CorporationNumber: corporation));
        if (displayName.Equals("Rogue", StringComparison.OrdinalIgnoreCase))
            candidates.Add(new(PlanetOwnerKind.Rogue));
        foreach (var race in _alienRaceDefinitions)
            if (race.SingularName.Equals(displayName, StringComparison.OrdinalIgnoreCase))
                candidates.Add(new(PlanetOwnerKind.AlienRace, AlienRaceId: race.RaceId));
        var suffix = displayName.LastIndexOf(" [", StringComparison.Ordinal);
        var personalCorpName = suffix > 0 && displayName.EndsWith(']') &&
            int.TryParse(displayName.AsSpan(suffix + 2, displayName.Length - suffix - 3), out var number) && number > 0
                ? displayName[..suffix] : null;
        foreach (var player in _players.Values)
        {
            if (player.IsAlien || player.IsObserver) continue;
            if (displayName.Equals(player.Name, StringComparison.OrdinalIgnoreCase) ||
                displayName.Equals(player.AccountName, StringComparison.OrdinalIgnoreCase) ||
                player.Name.Equals(personalCorpName, StringComparison.OrdinalIgnoreCase))
                candidates.Add(new(PlanetOwnerKind.Trader, PlayerId: player.Id));
        }
        // Ambiguous legacy labels must not grant either candidate access.
        return candidates.Count == 1 ? candidates.Single() : new(PlanetOwnerKind.Unresolved);
    }
}
