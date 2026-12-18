using System.Text;
using System.Text.RegularExpressions;
using OpenTW.Core;
using OpenTW.Core.Output;
using OpenTW.Protocol.Output;

internal static class CommerceAnsiTests
{
    private const string Docking = "-=-=-        Docking Log        -=-=-";
    private const string Heading = " Items     Status  Trading % of max OnBoard";
    private const string Separator = " -----     ------  ------- -------- -------";
    private const string Green = "\u001b[0;32m";
    private const string Magenta = "\u001b[0;35m";
    private const string BrightCyan = "\u001b[0;1;36m";
    private const string Cyan = "\u001b[0;36m";
    private const string BrightRed = "\u001b[0;1;31m";
    private const string Yellow = "\u001b[0;1;33m";
    private const string Reset = "\u001b[0m";

    public static void Run()
    {
        VerifyReport("N", hasLog: true);
        VerifyReport("T", hasLog: false);
        VerifyReport("CR", hasLog: false);
        VerifyAdjacentPalettes();
        foreach (var dock in new[] { PromptMode.PortRefitChoice, PromptMode.ShipyardRefitChoice })
        {
            VerifyHoldRefit("Y", dock);
            VerifyHoldRefit("N", dock);
        }
        Console.WriteLine("PASS commerce report ANSI for planetary trade, ship trade and remote reports");
    }

    private static void VerifyHoldRefit(string answer, PromptMode dock)
    {
        var game = OpenTwGame.CreateDemo();
        var player = game.Join("Refit Observer");
        player.Credits = 2_000_000;
        player.MaxHolds = player.Holds + 1;
        var original = player.Holds;
        var balance = player.Credits;
        if (dock == PromptMode.ShipyardRefitChoice)
        {
            player.CurrentSectorId = 9;
            foreach (var command in new[] { "P", "S", "S", "P" })
                game.Execute(player, command);
        }
        else
        {
            game.Execute(player, "P");
            game.Execute(player, "T");
        }
        game.Execute(player, "A");
        game.Execute(player, "1");
        var result = game.Execute(player, answer);
        var reportAt = result.Text.IndexOf("Commerce report for:", StringComparison.Ordinal);
        var promptAt = result.Text.IndexOf("Which item do you wish to buy?", StringComparison.Ordinal);
        if (reportAt <= 0 || promptAt <= reportAt || player.PromptMode != dock ||
            (answer == "Y" ? player.Holds != original + 1 || player.Credits >= balance :
                player.Holds != original || player.Credits != balance))
            throw new InvalidOperationException("Hold confirmation did not return to a refreshed refit report: " + result.Text);
        var row = result.Text.Split("\r\n").Single(line => line.StartsWith("A  Cargo holds"));
        if (row.TrimEnd()[^1] != (answer == "Y" ? '0' : '1'))
            throw new InvalidOperationException("Refit report does not show the updated hold capacity: " + row);
    }

    private static void VerifyReport(string command, bool hasLog)
    {
        var game = OpenTwGame.CreateDemo();
        var player = game.Join("Commerce Observer");
        player.CurrentSectorId = 11;
        player.ExploredSectorIds.Add(11);
        player.FuelOre = 7;
        game.TryGetSector(11, out var sector);
        var port = new PortInfo("Test Junction", 2, "BSB")
        {
            LastDockedTraderName = hasLog ? "Previous Trader" : string.Empty,
            LastDockedAtUtc = hasLog ? DateTimeOffset.UtcNow.AddDays(-2) : default
        };
        sector!.Port = port;
        GameCommandResult result;
        if (command == "CR")
        {
            game.Execute(player, "C");
            game.Execute(player, "R");
            result = game.Execute(player, "");
        }
        else
        {
            game.Execute(player, "P");
            result = game.Execute(player, command);
        }

        var wire = Encoding.Latin1.GetString(AsciiClientOutputRenderer.Instance.Render(result.Output));
        var lines = wire.Split("\r\n");
        var plain = Regex.Replace(wire, @"\x1b\[[0-?]*[ -/]*[@-~]", "");
        var title = plain.Split("\r\n").Single(line => line.StartsWith("Commerce report for Test Junction:"));
        ContainsLine(lines, Yellow + "Commerce report for " + BrightCyan + "Test Junction" +
            Yellow + title["Commerce report for Test Junction".Length..] + Reset);
        ContainsLine(lines, Green + Heading + Reset);
        ContainsLine(lines, Magenta + Separator + Reset);
        foreach (var product in new[] { "Fuel Ore", "Organics", "Equipment" })
        {
            var row = plain.Split("\r\n").Single(line => line.StartsWith(product) &&
                (line.Contains("Buying") || line.Contains("Selling")));
            var fields = Regex.Match(row, @"^(.+?)( +(?:Buying|Selling) +)(\d+)( +\d+)%( +\d+)$").Groups;
            ContainsLine(lines, BrightCyan + fields[1].Value + Green + fields[2].Value +
                BrightCyan + fields[3].Value + Green + fields[4].Value + BrightRed + "%" +
                Cyan + fields[5].Value + Reset);
        }
        if (command != "CR")
        {
            ContainsLine(lines, Magenta + Docking + Reset);
            ContainsLine(lines, hasLog
                ? BrightCyan + "Previous Trader" + Green + " docked " + BrightCyan + "2" + Green + " day(s) ago." + Reset
                : Green + "No current ship docking log on file." + Reset);
        }
        else if (plain.Contains(Docking))
            throw new InvalidOperationException("Remote commerce report unexpectedly contains a docking log.");

        if (command == "N")
        {
            ContainsLine(lines, "\u001b[0;1;44m<Negotiate Planetary TradeAgreement>" + Reset);
            ContainsLine(lines, "\u001b[0;1;5;31mDocking..." + Reset);
            var registry = plain.Split("\r\n").Single(line => line.StartsWith("Registry# and Planet Name"));
            ContainsLine(lines, Green + registry + Reset);
            ContainsLine(lines, Yellow + new string('-', 47) + Reset);
            var fixture = sector.GetPlanetInventoryAt(0).RegistryNumber.ToString();
            var listing = plain.Split("\r\n").First(line => line.TrimStart().StartsWith(fixture + "> "));
            ContainsLine(lines, Magenta + listing[..4] + Green + listing[4..listing.IndexOf('>')] +
                Magenta + "> " + BrightCyan + listing[(listing.IndexOf('>') + 2)..] + Reset);
        }
    }

    private static void VerifyAdjacentPalettes()
    {
        const string dockHeading = " Items     Status  Trading On Dock OnBoard";
        const string dockSeparator = " -----     ------  ------- ------- -------";
        const string shipHeading = "Ship   Sector   Ship Name";
        var wire = Encoding.Latin1.GetString(AsciiClientOutputRenderer.Instance.Render(
            TerminalOutput.FromText(string.Join("\r\n", dockHeading, dockSeparator, shipHeading) + "\r\n")));
        var lines = wire.Split("\r\n");
        ContainsLine(lines, Green + dockHeading + Reset);
        ContainsLine(lines, Magenta + dockSeparator + Reset);
        ContainsLine(lines, "\u001b[0;1;32m" + shipHeading + Reset);
    }

    private static void ContainsLine(string[] lines, string expected)
    {
        if (!lines.Contains(expected, StringComparer.Ordinal))
            throw new InvalidOperationException($"Expected ANSI line {expected.Replace("\u001b", "<ESC>")} in:\n" +
                string.Join("\n", lines).Replace("\u001b", "<ESC>"));
    }
}
