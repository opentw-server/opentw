namespace OpenTW.Protocol.Output;

public sealed record ClientOutputCapabilities(
    bool CleanAscii,
    bool CodePage437,
    bool AnsiSequences,
    bool ControlBytes,
    bool Delays);
