using OpenTW.Core;
using OpenTW.Core.Output;
using OpenTW.Protocol.Output;
using OpenTW.Server;

internal static class AssetFreeCandidateTests
{
    public static void Run()
    {
        foreach (var assembly in new[] { typeof(OpenTwGame).Assembly, typeof(AsciiClientOutputRenderer).Assembly })
            if (assembly.GetManifestResourceNames().Any(name =>
                    name.Contains(".Assets.", StringComparison.Ordinal) || name.EndsWith("LiteralStyles.json")))
                throw new InvalidOperationException("The asset-free build contains held resources.");

        var game = OpenTwGame.CreateDemo();
        var player = game.Join("Release smoke");
        Check(OpenTwOpeningAssets.StartupScreen.ToPlainText(), "OpenTW");
        Check(game.Execute(player, "?").Text, "Navigation");
        game.Execute(player, "C");
        Check(game.Execute(player, "?").Text, "Ship Computer");
        Check(game.Execute(player, "!").Text, "plot a route");
        game.Execute(player, "Q");
        player.CurrentSectorId = 9;
        game.Execute(player, "P");
        game.Execute(player, "S");
        Check(game.Execute(player, "L").Text, "Main Index");
        game.Execute(player, "Q");
        var missingCatalog = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "presets.json");
        if (AdminGamePresetCatalog.Load(missingCatalog).List().Count != 0)
            throw new InvalidOperationException("Unexpected bundled preset.");
        _ = AsciiClientOutputRenderer.Instance.Render(game.Execute(player, "?").Output);
        Console.WriteLine("PASS no held game resources; text startup, help, Libram and empty presets work");
    }

    private static void Check(string text, string expected)
    {
        if (!text.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException($"Missing '{expected}' from candidate output: {text}");
    }
}
