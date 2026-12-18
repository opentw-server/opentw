namespace OpenTW.Core;

public enum ClassicFerrengiOperatingMode
{
    Scouting,
    Attacking,
    BloodHunt,
    Invading,
    Raiding,
    Retreating,
    Trapped,
    Defending
}

public sealed record ClassicFerrengiState(
    int Slot,
    string Name,
    string ShipName,
    long CurrentSectorId,
    int Fighters,
    int Shields,
    int Corbomite,
    long DestinationSectorId,
    short FirstGrudge,
    short SecondGrudge,
    short ThirdGrudge,
    ClassicFerrengiOperatingMode OperatingMode,
    ushort Generation = 0);
