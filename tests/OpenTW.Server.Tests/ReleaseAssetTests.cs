using OpenTW.Core;
using OpenTW.Core.Output;
using OpenTW.Protocol.Output;
using OpenTW.Server;

internal static class ReleaseAssetTests
{
    public static void Run()
    {
        var coreResources = typeof(OpenTwGame).Assembly.GetManifestResourceNames();
        foreach (var suffix in new[] { "OPENTW.ANS", "LIBRAM.ANS", "TERRA.ans", "CINEPLEX.ans",
                     "DEBBIEDO.ans", "VULCANTH.ans", "STARTREK.ans", "twgs-menus.json", "CONHELP.txt",
                     "StarportConstruction.txt", "OATHTEXT.DAT", "trader-text.csv" })
            if (!coreResources.Any(name => name.EndsWith("." + suffix, StringComparison.Ordinal)))
                throw new InvalidOperationException($"Missing runtime asset: {suffix}");
        if (!typeof(AsciiClientOutputRenderer).Assembly.GetManifestResourceNames().Any(name =>
                name.EndsWith(".TwgsLiteralStyles.json", StringComparison.Ordinal)))
            throw new InvalidOperationException("Missing ANSI palette.");
        var adminWeb = Path.Combine(AppContext.BaseDirectory, "AdminWeb");
        var adminIndex = File.ReadAllText(Path.Combine(adminWeb, "index.html"));
        Check(adminIndex, "class=\"auth-emblem\" src=\"assets/opentw-warp-icon.png\"");
        Check(adminIndex, "class=\"auth-wordmark\" src=\"assets/opentw-wordmark.png\"");
        Check(adminIndex, "class=\"brand-emblem\" src=\"assets/opentw-warp-icon.png\"");
        Check(adminIndex, "class=\"brand-wordmark\" src=\"assets/opentw-wordmark.png\"");
        foreach (var file in new[] { "opentw-warp-icon.png", "opentw-wordmark.png" })
        {
            var image = File.ReadAllBytes(Path.Combine(adminWeb, "assets", file));
            if (!image.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
                throw new InvalidOperationException($"Admin branding asset is not a PNG: {file}");
        }

        var game = OpenTwGame.CreateDemo();
        var player = game.Join("Release smoke");
        CheckArtwork(OpenTwOpeningAssets.StartupScreen);
        Check(game.Execute(player, "?").Text, "Global Commands");
        game.Execute(player, "C");
        Check(game.Execute(player, "?").Text, "Course Plotter");
        if (game.Execute(player, "!").Text.Length < 1000)
            throw new InvalidOperationException("Computer help fell back to short text.");
        game.Execute(player, "Q");
        player.CurrentSectorId = 9;
        game.Execute(player, "P");
        game.Execute(player, "S");
        var libram = game.Execute(player, "L");
        Check(libram.Text, "Main Index");
        CheckArtwork(libram.Output);
        game.Execute(player, "Q");
        var missingCatalog = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "presets.json");
        if (AdminGamePresetCatalog.Load(missingCatalog).List().Count != 0)
            throw new InvalidOperationException("Unexpected bundled preset.");
        _ = AsciiClientOutputRenderer.Instance.Render(game.Execute(player, "?").Output);
        Console.WriteLine("PASS embedded release palettes, menus, help and ANSI artwork");
    }

    private static void CheckArtwork(TerminalOutput output)
    {
        if (!output.Elements.Any(element => element.Kind == TerminalOutputElementKind.ControlBytes))
            throw new InvalidOperationException("Expected ANSI artwork, not a text fallback.");
    }

    private static void Check(string text, string expected)
    {
        if (!text.Contains(expected, StringComparison.Ordinal))
            throw new InvalidOperationException($"Missing '{expected}' from candidate output: {text}");
    }
}
