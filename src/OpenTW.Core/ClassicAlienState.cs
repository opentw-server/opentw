namespace OpenTW.Core;

public sealed record ClassicAlienState(
    int Slot,
    ushort Generation,
    string Name,
    string ShipName,
    int ShipMake,
    int ShipClass,
    long CurrentSectorId,
    int Shields,
    int Fighters,
    int Holds,
    int Corbomite,
    int Experience,
    int Alignment,
    double Credits,
    ushort ReservedWord4C = 0);
