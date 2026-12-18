using System.Text;

namespace OpenTW.Core.Output;

internal static class OpenTwAlienOathAssets
{
    public static IReadOnlyList<string> Oaths { get; } = Load();

    private static IReadOnlyList<string> Load()
    {
        const string resourceName = "OpenTW.Core.Assets.Oaths.OATHTEXT.DAT";
        using var stream = typeof(OpenTwAlienOathAssets).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null) return ["# transmits: We'll settle this another time, @."];
        using var reader = new StreamReader(stream, Encoding.ASCII, detectEncodingFromByteOrderMarks: false);
        var lines = reader.ReadToEnd()
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 ||
            !int.TryParse(lines[0].AsSpan().TrimStart()[..2], out var declaredCount) ||
            declaredCount != lines.Length - 1)
        {
            throw new InvalidOperationException("Embedded OATHTEXT.DAT has an invalid oath count.");
        }

        return lines[1..];
    }
}
