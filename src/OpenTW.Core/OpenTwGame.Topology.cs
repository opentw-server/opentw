namespace OpenTW.Core;

public sealed record OpenTwTopologyRow(long SectorId, IReadOnlyList<long> Warps);
public sealed record OpenTwTopologySnapshot(long Revision, IReadOnlyList<OpenTwTopologyRow> Rows);

public sealed partial class OpenTwGame
{
    private long _topologyRevision;
    public long TopologyRevision => Interlocked.Read(ref _topologyRevision);

    public OpenTwTopologySnapshot CaptureTopology()
    {
        lock (_executionGate)
            return new(_topologyRevision, EnumerateTopologyRows().ToArray());
    }

    public IEnumerable<OpenTwTopologyRow> EnumerateTopologyRows()
    {
        for (long sectorId = 1; sectorId <= _sectors.Count; sectorId++)
        {
            if (!_sectors.TryGetValue(sectorId, out var sector))
            {
                throw new InvalidDataException($"Universe topology is missing sector {sectorId:N0}.");
            }

            yield return new OpenTwTopologyRow(sectorId, sector.Warps);
        }
    }
}
