namespace OpenTW.Core.Output;

public sealed class TerminalOutputBuilder
{
    private readonly List<TerminalOutputElement> _elements = [];

    public TerminalOutputBuilder AppendText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length > 0)
        {
            _elements.Add(TerminalOutputElement.PlainText(text));
        }

        return this;
    }

    public TerminalOutputBuilder AppendAbortableText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length > 0)
        {
            _elements.Add(TerminalOutputElement.AbortableText(text));
        }

        return this;
    }

    public TerminalOutputBuilder AppendAbortablePreformattedText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length > 0)
        {
            _elements.Add(TerminalOutputElement.AbortablePreformattedText(text));
        }

        return this;
    }

    public TerminalOutputBuilder AppendPreformattedText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (text.Length > 0)
        {
            _elements.Add(TerminalOutputElement.PreformattedText(text));
        }

        return this;
    }

    public TerminalOutputBuilder AppendOutput(TerminalOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        _elements.AddRange(output.Elements);
        return this;
    }

    public TerminalOutputBuilder AppendAnsiSequence(string sequence)
    {
        _elements.Add(TerminalOutputElement.AnsiSequence(sequence));
        return this;
    }

    public TerminalOutputBuilder AppendControlBytes(ReadOnlySpan<byte> bytes)
    {
        _elements.Add(TerminalOutputElement.ControlBytes(bytes));
        return this;
    }

    public TerminalOutputBuilder AppendPause(TimeSpan duration)
    {
        _elements.Add(TerminalOutputElement.Pause(duration));
        return this;
    }

    public TerminalOutputBuilder AppendActionDelay(
        GameActionDelayKind kind,
        int normalUnits = 1,
        int distance = 1)
    {
        _elements.Add(TerminalOutputElement.ConfiguredActionDelay(kind, normalUnits, distance));
        return this;
    }

    public TerminalOutput ToOutput()
    {
        return TerminalOutput.FromElements(_elements);
    }
}
