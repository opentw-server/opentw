using OpenTW.Core.Output;

namespace OpenTW.Protocol.Output;

public interface IClientOutputRenderer
{
    ClientOutputCapabilities Capabilities { get; }

    byte[] Render(TerminalOutput output);

    byte[] RenderText(string text)
    {
        return Render(TerminalOutput.FromText(text));
    }
}
