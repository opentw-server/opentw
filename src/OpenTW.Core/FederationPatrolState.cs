namespace OpenTW.Core;

public sealed record FederationPatrolState(
    string Id,
    string CaptainName,
    string ShipName,
    long Fighters,
    int Density,
    int MovePercent)
{
    public long CurrentSectorId { get; set; }

    public long? PreviousSectorId { get; set; }

    public DateTimeOffset NextMoveAtUtc { get; set; }

    public int MoveCounter { get; set; }
}
