namespace OpenTW.Core;

// An immutable baseline for distinguishing continuous production from direct
// stock changes. Sharing it with a snapshot cannot mutate the captured state.
public sealed record PlanetLiveEditInventoryState(Guid Token,
    long FuelOre, long Organics, long Equipment, long Fighters, long TreasuryCredits,
    int FuelOreColonists, int OrganicsColonists, int EquipmentColonists)
{
    internal static PlanetLiveEditInventoryState Capture(PlanetInventory p, Guid token) =>
        new(token, p.FuelOre, p.Organics, p.Equipment, p.Fighters, p.TreasuryCredits,
            p.FuelOreColonists, p.OrganicsColonists, p.EquipmentColonists);

    private bool Matches(PlanetInventory p) =>
        FuelOre == p.FuelOre && Organics == p.Organics && Equipment == p.Equipment &&
        Fighters == p.Fighters && TreasuryCredits == p.TreasuryCredits &&
        FuelOreColonists == p.FuelOreColonists && OrganicsColonists == p.OrganicsColonists &&
        EquipmentColonists == p.EquipmentColonists;

    internal PlanetLiveEditInventoryState Observe(PlanetInventory p) =>
        Matches(p) ? this : Capture(p, Guid.NewGuid());

    internal PlanetLiveEditInventoryState CaptureAutomaticProduction(PlanetInventory p) =>
        Matches(p) ? this : Capture(p, Token);
}
