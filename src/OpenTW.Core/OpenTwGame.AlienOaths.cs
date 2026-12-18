using System.Text;
using OpenTW.Core.Output;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private const int AlienDefeatOathChancePercent = 33;

    private void AppendAlienDefeatOath(PlayerState attacker, PlayerState target, StringBuilder output)
    {
        if (!target.IsAlien || _randomNext(1, 101) > AlienDefeatOathChancePercent)
        {
            return;
        }

        var oaths = OpenTwAlienOathAssets.Oaths;
        var oath = oaths[_randomNext(0, oaths.Count)];
        oath = ReplaceFirst(oath, "@", attacker.Name);
        oath = ReplaceFirst(oath, "#", target.Name);
        output.Append(oath).Append("\r\n");
    }

    private static string ReplaceFirst(string text, string marker, string replacement)
    {
        var index = text.IndexOf(marker, StringComparison.Ordinal);
        return index < 0
            ? text
            : string.Concat(text.AsSpan(0, index), replacement, text.AsSpan(index + marker.Length));
    }
}
