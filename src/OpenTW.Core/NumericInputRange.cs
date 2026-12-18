namespace OpenTW.Core;

public readonly record struct NumericInputRange(
    long Minimum,
    long Maximum,
    bool AllowGlobalCommands = false,
    bool AllowCommandPromptEndpoints = false);
