using System.Text;
using OpenTW.Core.Output;

namespace OpenTW.Protocol;

public static class SubmittedResponseOutput
{
    public static bool NeedsInputEchoSeparator(string inputEcho, TerminalOutput output)
    {
        if (inputEcho.EndsWith("\r\n", StringComparison.Ordinal) || output.StartsWithText("\r\n"))
            return false;
        foreach (var element in output.Elements)
        {
            if (element.Kind is TerminalOutputElementKind.AnsiSequence or TerminalOutputElementKind.Delay or TerminalOutputElementKind.ActionDelay)
                continue;
            if (element.Kind == TerminalOutputElementKind.ControlBytes && element.Bytes.IsEmpty)
                continue;
            return element.Kind != TerminalOutputElementKind.ControlBytes;
        }
        return false;
    }

    public static TerminalOutput WithoutRepeatedBooleanEcho(string inputEcho, TerminalOutput output)
    {
        if (inputEcho is not ("Yes" or "No")) return output;

        var prefix = new StringBuilder(7);
        foreach (var element in output.Elements)
        {
            if (element.Kind == TerminalOutputElementKind.AnsiSequence) continue;
            if (!IsText(element.Kind)) break;
            prefix.Append(element.Text.AsSpan(0, Math.Min(element.Text.Length, 7 - prefix.Length)));
            if (prefix.Length == 7) break;
        }

        var text = prefix.ToString();
        var length = text.StartsWith(inputEcho + "\r\n", StringComparison.Ordinal)
            ? inputEcho.Length
            : text.StartsWith("\r\n" + inputEcho + "\r\n", StringComparison.Ordinal)
                ? inputEcho.Length + 2
                : 0;
        if (length == 0) return output;

        // Keep semantic delays, controls and ANSI intact; only the repeated leading word is consumed.
        var elements = new List<TerminalOutputElement>(output.Elements.Count);
        foreach (var element in output.Elements)
        {
            if (length == 0 || !IsText(element.Kind)) { elements.Add(element); continue; }
            var removed = Math.Min(length, element.Text.Length);
            length -= removed;
            var remaining = element.Text[removed..];
            if (remaining.Length == 0) continue;
            elements.Add(element.Kind switch
            {
                TerminalOutputElementKind.Text => TerminalOutputElement.PlainText(remaining),
                TerminalOutputElementKind.PreformattedText => TerminalOutputElement.PreformattedText(remaining),
                TerminalOutputElementKind.AbortableText => TerminalOutputElement.AbortableText(remaining),
                TerminalOutputElementKind.AbortablePreformattedText => TerminalOutputElement.AbortablePreformattedText(remaining),
                _ => throw new InvalidOperationException()
            });
        }
        return TerminalOutput.FromElements(elements);
    }

    private static bool IsText(TerminalOutputElementKind kind) => kind is
        TerminalOutputElementKind.Text or TerminalOutputElementKind.PreformattedText or
        TerminalOutputElementKind.AbortableText or TerminalOutputElementKind.AbortablePreformattedText;
}
