namespace OpenTW.Core.Output;

public enum TerminalOutputElementKind
{
    Text,
    PreformattedText,
    AbortableText,
    AbortablePreformattedText,
    AnsiSequence,
    ControlBytes,
    Delay,
    ActionDelay
}

public sealed class TerminalOutputElement
{
    private readonly byte[] _bytes;

    private TerminalOutputElement(
        TerminalOutputElementKind kind,
        string text,
        byte[] bytes,
        TimeSpan delay,
        GameActionDelayKind actionDelayKind = GameActionDelayKind.None,
        int actionDelayNormalUnits = 1,
        int actionDelayDistance = 1,
        bool interruptDelayOnInput = false)
    {
        Kind = kind;
        Text = text;
        _bytes = bytes;
        Delay = delay;
        ActionDelayKind = actionDelayKind;
        ActionDelayNormalUnits = actionDelayNormalUnits;
        ActionDelayDistance = actionDelayDistance;
        InterruptDelayOnInput = interruptDelayOnInput;
    }

    public TerminalOutputElementKind Kind { get; }

    public string Text { get; }

    public ReadOnlyMemory<byte> Bytes => _bytes;

    public TimeSpan Delay { get; }

    public GameActionDelayKind ActionDelayKind { get; }

    public int ActionDelayNormalUnits { get; }

    public int ActionDelayDistance { get; }

    public bool InterruptDelayOnInput { get; }

    public static TerminalOutputElement PlainText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new TerminalOutputElement(TerminalOutputElementKind.Text, text, [], TimeSpan.Zero);
    }

    public static TerminalOutputElement AbortableText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new TerminalOutputElement(TerminalOutputElementKind.AbortableText, text, [], TimeSpan.Zero);
    }

    public static TerminalOutputElement AbortablePreformattedText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new TerminalOutputElement(
            TerminalOutputElementKind.AbortablePreformattedText,
            text,
            [],
            TimeSpan.Zero);
    }

    public static TerminalOutputElement PreformattedText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new TerminalOutputElement(TerminalOutputElementKind.PreformattedText, text, [], TimeSpan.Zero);
    }

    public static TerminalOutputElement AnsiSequence(string sequence)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        return new TerminalOutputElement(TerminalOutputElementKind.AnsiSequence, sequence, [], TimeSpan.Zero);
    }

    public static TerminalOutputElement ControlBytes(ReadOnlySpan<byte> bytes)
    {
        return new TerminalOutputElement(TerminalOutputElementKind.ControlBytes, string.Empty, bytes.ToArray(), TimeSpan.Zero);
    }

    public static TerminalOutputElement Pause(
        TimeSpan duration,
        bool interruptOnInput = false)
    {
        if (duration < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(duration), "Delay cannot be negative.");
        }

        return new TerminalOutputElement(
            TerminalOutputElementKind.Delay,
            string.Empty,
            [],
            duration,
            interruptDelayOnInput: interruptOnInput);
    }

    public static TerminalOutputElement ConfiguredActionDelay(
        GameActionDelayKind kind,
        int normalUnits = 1,
        int distance = 1)
    {
        if (kind == GameActionDelayKind.None)
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "A configured delay requires an action kind.");
        }

        if (normalUnits < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(normalUnits));
        }

        if (distance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(distance));
        }

        return new TerminalOutputElement(
            TerminalOutputElementKind.ActionDelay,
            string.Empty,
            [],
            TimeSpan.Zero,
            kind,
            normalUnits,
            distance);
    }
}
