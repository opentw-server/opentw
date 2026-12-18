using System.Reflection;

namespace OpenTW.Core.Output;

public static class OpenTwOpeningAssets
{
    public static TerminalOutput StartupScreen { get; } = LoadStartupScreen();

    private static TerminalOutput LoadStartupScreen()
    {
        const string resourceName = "OpenTW.Core.Assets.Opening.OPENTW.ANS";
        using var stream = typeof(OpenTwOpeningAssets).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null) return TerminalOutput.FromText("\r\nOpenTW\r\n\r\n");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return TerminalOutput.FromElements(
            [TerminalOutputElement.ControlBytes(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)))]);
    }
}
