using OpenTW.Core.Output;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private static TerminalOutput RenderComputerMenu() =>
        TerminalOutput.FromText("\r\n\r\n" + TwgsMenuText.Get("TWCMENU") + "\r\n");
}
