namespace OpenTW.Protocol;

public static class PendingDisplayAbort
{
    public static SessionResponse Apply(
        SessionResponse response,
        bool abortOnAllKeys,
        ReadOnlySpan<byte> pendingInput,
        byte? nextQueuedInput,
        string activePrompt,
        string submittedInput = "")
    {
        if (!ShouldAbort(abortOnAllKeys, pendingInput, nextQueuedInput))
        {
            return response;
        }

        var suppressRedisplayPaddingEcho =
            submittedInput.Equals("0", StringComparison.Ordinal) &&
            response.Output.StartsWithText("<Re-Display>", StringComparison.Ordinal);

        return response with
        {
            Output = response.Output.AbortPendingDisplay(activePrompt),
            SuppressInputEcho = response.SuppressInputEcho || suppressRedisplayPaddingEcho
        };
    }

    public static bool ShouldAbort(
        bool abortOnAllKeys,
        ReadOnlySpan<byte> pendingInput,
        byte? nextQueuedInput = null)
    {
        var nextInput = TryGetFirstClientInput(pendingInput, out var currentInput)
            ? currentInput
            : nextQueuedInput;

        return nextInput is byte value && IsAbortKey(abortOnAllKeys, value);
    }

    public static bool IsAbortKey(bool abortOnAllKeys, byte value) =>
        abortOnAllKeys
            ? value is not ((byte)'\r') and not ((byte)'\n')
            : value == (byte)' ';

    public static bool TryGetFirstClientInput(ReadOnlySpan<byte> input, out byte value)
    {
        return TryGetFirstClientInputIndex(input, out _, out value);
    }

    public static bool TryGetFirstClientInputIndex(
        ReadOnlySpan<byte> input,
        out int inputIndex,
        out byte value)
    {
        var telnetCommands = new TelnetCommandFilter();
        for (var index = 0; index < input.Length; index++)
        {
            if (!telnetCommands.IsApplicationByte(input[index]))
            {
                continue;
            }

            // TWX uses this marker to preserve the terminator following an
            // immediate command. It is protocol framing, not a player key.
            if (input[index] == 145)
            {
                continue;
            }

            inputIndex = index;
            value = input[index];
            return true;
        }

        inputIndex = -1;
        value = default;
        return false;
    }
}
