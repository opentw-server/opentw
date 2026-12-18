using System.Reflection;
using System.Text;

namespace OpenTW.Core.Output;

internal static class OpenTwHelpAssets
{
    public static string ComputerHelp { get; } = Load("CONHELP.txt");
    public static string StarportConstructionHelp { get; } = Load("StarportConstruction.txt");

    private static string Load(string fileName)
    {
        var resourceName = "OpenTW.Core.Assets.Help." + fileName;
        using var stream = typeof(OpenTwHelpAssets).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
            return fileName == "CONHELP.txt"
                ? "Use F to plot a route, R for a port report, and Q to leave the computer.\r\n"
                : "Select a port class from the construction table. Supply the required cargo from a planet in this sector.\r\n";
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd()
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .TrimEnd('\n')
            .Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n";
    }
}
