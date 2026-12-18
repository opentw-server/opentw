using System.Globalization;
using System.Text;
using OpenTW.Core;
using OpenTW.Core.Output;

namespace OpenTW.Protocol;

// Public discovery deliberately has no remote address, password or game-state fields.
public sealed record ServerPlayerPresence(int Node, string Name, string? GameKey);

public sealed partial class OpenTwSession
{
    private const string ManagerClearScreen = "\u001b[2J\u001b[H\u001b[0m";
    private readonly Func<IReadOnlyList<ServerPlayerPresence>>? _publicPresenceProvider;
    private readonly Func<bool> _publicOnlineNamesVisibleProvider;

    private static SessionResponse PresentManagerReport(string echo, string report) => new(
        new TerminalOutputBuilder().AppendPreformattedText(echo + report).ToOutput(),
        SuppressInputEcho: true);

    private string RenderPublicPlayersOnline()
    {
        // Compatibility layout: centered heading followed by stable node rows.
        var output = new StringBuilder(ManagerClearScreen)
            .Append(CenteredManagerLine(OpenTwProduct.Identity))
            .Append("\n\r");
        output.Append(CenteredManagerLine("Players Online")).Append("\n\r");
        var players = _publicPresenceProvider?.Invoke() ??
            [new ServerPlayerPresence(1, TraderName, ActiveGameKey ?? PendingGameKey)];
        if (!_publicOnlineNamesVisibleProvider())
        {
            return output.Append(players.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" Online\n\r\r\n")
                .Append(RenderGameMenuPrompt())
                .ToString();
        }
        foreach (var player in players.OrderBy(player => player.Node))
        {
            output.Append("Node ")
                .Append(player.Node.ToString(CultureInfo.InvariantCulture).PadRight(3))
                .Append(player.GameKey is null ? " Menu   : " : $" Game {player.GameKey} : ")
                .Append(SafeManagerName(player.Name).PadRight(40))
                .Append(" \n\r");
        }
        if (players.Count == 0) output.Append("None\n\r");
        return output.Append("\r\n").Append(RenderGameMenuPrompt()).ToString();
    }

    private static string CenteredManagerLine(string value) =>
        new string(' ', Math.Max(0, 40 - value.Length / 2)) + value + "\n\r";

    private static string SafeManagerName(string value) =>
        new(value.Where(character => !char.IsControl(character)).ToArray());
}
