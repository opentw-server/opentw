using System.Reflection;

namespace OpenTW.Core.Output;

internal static class OpenTwAnsiAssets
{
    public static TerminalOutput CinePlexMenu { get; } = Load("CINEPLEX.ans");

    public static TerminalOutput TerraLanding { get; } = Load("Planets", "TERRA.ans");

    public static TerminalOutput LibramEntrance { get; } = Load("Libram", "LIBRAM.ANS");

    private static TerminalOutput VulcanThunder { get; } = Load("VULCANTH.ans");

    private static TerminalOutput StarTrek { get; } = Load("STARTREK.ans");

    private static TerminalOutput DebbieDoesRigel { get; } = Load("DEBBIEDO.ans");

    public static TerminalOutput GetCinePlexFeature(string selection)
    {
        return selection switch
        {
            "1" => VulcanThunder,
            "3" => StarTrek,
            "5" => DebbieDoesRigel,
            _ => throw new ArgumentOutOfRangeException(nameof(selection))
        };
    }

    private static TerminalOutput Load(string fileName)
    {
        return Load("CinePlex", fileName);
    }

    private static TerminalOutput Load(string directory, string fileName)
    {
        var resourceName = "OpenTW.Core.Assets." + directory + "." + fileName;
        using var stream = typeof(OpenTwAnsiAssets).Assembly.GetManifestResourceStream(resourceName);
        if (stream is null) return TerminalOutput.Empty;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return TerminalOutput.FromElements(
            [TerminalOutputElement.ControlBytes(buffer.GetBuffer().AsSpan(0, checked((int)buffer.Length)))]);
    }
}
