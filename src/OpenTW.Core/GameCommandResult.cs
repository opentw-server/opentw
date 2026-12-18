using OpenTW.Core.Output;

namespace OpenTW.Core;

public sealed record GameCommandResult(
    TerminalOutput Output,
    bool Disconnect = false,
    bool ExitToGameMenu = false,
    bool DiscardPendingInput = false,
    GameActionDelayKind ActionDelayKind = GameActionDelayKind.None,
    int ActionDelayNormalUnits = 1,
    int ActionDelayDistance = 1,
    bool InterruptActionDelayOnInput = false)
{
    public GameCommandResult(
        string text,
        bool Disconnect = false,
        bool ExitToGameMenu = false,
        bool DiscardPendingInput = false,
        GameActionDelayKind ActionDelayKind = GameActionDelayKind.None,
        int ActionDelayNormalUnits = 1,
        int ActionDelayDistance = 1,
        bool InterruptActionDelayOnInput = false)
        : this(
            TerminalOutput.FromText(text),
            Disconnect,
            ExitToGameMenu,
            DiscardPendingInput,
            ActionDelayKind,
            ActionDelayNormalUnits,
            ActionDelayDistance,
            InterruptActionDelayOnInput)
    {
    }

    public string Text => Output.ToPlainText();
}
