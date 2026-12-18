namespace OpenTW.Core;

public static class ConnectionEmulationMath
{
    public static double GetTransmissionMilliseconds(
        int byteCount,
        int bandwidthBitsPerSecond)
    {
        if (byteCount <= 0)
        {
            return 0;
        }

        if (bandwidthBitsPerSecond is < 300 or > GameplayRuleSettings.MaximumBandwidthBitsPerSecond)
        {
            throw new ArgumentOutOfRangeException(nameof(bandwidthBitsPerSecond));
        }

        var bitsPerByte = bandwidthBitsPerSecond <= 33_600 ? 10 : 8;
        return byteCount * bitsPerByte * 1_000d / bandwidthBitsPerSecond;
    }
}
