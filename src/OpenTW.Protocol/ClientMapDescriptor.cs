using System.Text;
using System.Text.Json;

namespace OpenTW.Protocol;

public sealed record ClientMapDescriptor(
    string GameKey,
    Guid UniverseId,
    string TopologyHash,
    int SectorCount,
    Uri MapUrl,
    string AccessToken,
    DateTimeOffset ExpiresAtUtc)
{
    public const string FramePrefix = "@OPENTW-MAP/1 ";

    public string ToFrame()
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            gameKey = GameKey,
            universeId = UniverseId,
            topologyHash = TopologyHash,
            sectorCount = SectorCount,
            mapUrl = MapUrl.AbsoluteUri,
            accessToken = AccessToken,
            expiresAtUtc = ExpiresAtUtc
        });
        return FramePrefix + Base64UrlEncode(payload);
    }

    private static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
