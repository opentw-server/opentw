using System.Text.Json;

namespace OpenTW.Core.Output;

internal static class TwgsMenuText
{
    private static readonly IReadOnlyDictionary<string, string> Menus = Load();

    public static string Get(string name) => Menus.TryGetValue(name, out var menu) ? menu : name switch
    {
        "TWMENU" => "Navigation\r\n  D Sector   M Move   P Port   L Land   S Scan   N Navpoint   Y Set navpoints\r\n" +
            "Ship\r\n  I Info   A Attack   F Fighters   G Fighter grid   H Mines   K Mine grid\r\n" +
            "  W Tow   X Transport   B Interdictor   E Probe   J Jettison   R Beacon\r\n" +
            "Other\r\n  C Computer   T Corporation   U Genesis   O Build port   Z Docs   Q Quit\r\n",
        "TWCMENU" => "Ship Computer\r\n  F Route   I Warps   K Known universe   R Port report   U TransWarp\r\n" +
            "  V Add avoid   X List avoids   C Ship specs   J Planet specs   D Daily log\r\n" +
            "  E/G Rank thresholds   H Aliens   L Rankings   Y Planets   Z Active ships\r\n" +
            "  ; Current ship   N Personal settings   O Ship settings   T Time\r\n" +
            "  A Announce   B Self-destruct   M Read mail   S Send mail   P Photon\r\n" +
            "  W Disrupt mines   ! Help   Q Exit\r\n",
        "CITADEL" => "Citadel\r\n  B Transport   C Computer   D Traders   E Exchange ships   G Shields\r\n" +
            "  I Ship info   L Cannon   M Military   N Interdictor   P Planetary warp\r\n" +
            "  R Retire   S Scan   T Treasury   U Upgrade   V Liftoff   X Corporation   Q Exit\r\n",
        "CORPMENU" => "Corporation\r\n  A Assets   C Transfer credits   D List   F Fighters   H Mines   J Join\r\n" +
            "  L Planets   M Create   P Security   R Drop member   S Shields\r\n" +
            "  T Memo   X Leave corporation   Q Exit\r\n",
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    private static IReadOnlyDictionary<string, string> Load()
    {
        using var stream = typeof(TwgsMenuText).Assembly.GetManifestResourceStream(
            "OpenTW.Core.Assets.Help.twgs-menus.json");
        return stream is null ? new Dictionary<string, string>() :
            JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }
}
