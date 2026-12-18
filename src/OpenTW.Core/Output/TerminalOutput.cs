using System.Text;

namespace OpenTW.Core.Output;

public sealed class TerminalOutput
{
    private TerminalOutput(IReadOnlyList<TerminalOutputElement> elements)
    {
        Elements = elements;
    }

    public static TerminalOutput Empty { get; } = new([]);

    public IReadOnlyList<TerminalOutputElement> Elements { get; }

    public static TerminalOutput FromText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        return text.Length == 0
            ? Empty
            : new TerminalOutput([TerminalOutputElement.PlainText(text)]);
    }

    public static TerminalOutput FromElements(IEnumerable<TerminalOutputElement> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);

        var materializedElements = elements.ToArray();
        return materializedElements.Length == 0
            ? Empty
            : new TerminalOutput(materializedElements);
    }

    public TerminalOutput Append(TerminalOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        if (Elements.Count == 0)
        {
            return output;
        }

        if (output.Elements.Count == 0)
        {
            return this;
        }

        return new TerminalOutput([.. Elements, .. output.Elements]);
    }

    public string ToPlainText()
    {
        var text = new StringBuilder();

        foreach (var element in Elements)
        {
            if (element.Kind is TerminalOutputElementKind.Text or
                TerminalOutputElementKind.PreformattedText or
                TerminalOutputElementKind.AbortableText or
                TerminalOutputElementKind.AbortablePreformattedText)
            {
                text.Append(element.Text);
            }
        }

        return text.ToString();
    }

    public TerminalOutput WithoutAbortableText()
    {
        return FromElements(Elements.Where(element =>
            element.Kind is not TerminalOutputElementKind.AbortableText and
                not TerminalOutputElementKind.AbortablePreformattedText));
    }

    public TerminalOutput AbortPendingDisplay(string activePrompt)
    {
        ArgumentNullException.ThrowIfNull(activePrompt);
        return WithoutAbortableText();
    }

    public IReadOnlyList<TerminalOutput> SplitAfterText(string marker)
    {
        ArgumentException.ThrowIfNullOrEmpty(marker);

        var pages = new List<TerminalOutput>();
        var currentPage = new List<TerminalOutputElement>();
        foreach (var element in Elements)
        {
            if (element.Kind is not (
                    TerminalOutputElementKind.Text or
                    TerminalOutputElementKind.PreformattedText or
                    TerminalOutputElementKind.AbortableText or
                    TerminalOutputElementKind.AbortablePreformattedText))
            {
                currentPage.Add(element);
                continue;
            }

            var remaining = element.Text;
            while (remaining.Length > 0)
            {
                var markerIndex = remaining.IndexOf(marker, StringComparison.Ordinal);
                if (markerIndex < 0)
                {
                    currentPage.Add(CreateTextElement(element.Kind, remaining));
                    break;
                }

                var pageTextLength = markerIndex + marker.Length;
                currentPage.Add(CreateTextElement(element.Kind, remaining[..pageTextLength]));
                pages.Add(FromElements(currentPage));
                currentPage = [];
                remaining = remaining[pageTextLength..];
            }
        }

        if (currentPage.Count > 0)
        {
            pages.Add(FromElements(currentPage));
        }

        return pages.Count == 0 ? [Empty] : pages;
    }

    private static TerminalOutputElement CreateTextElement(
        TerminalOutputElementKind kind,
        string text)
    {
        return kind switch
        {
            TerminalOutputElementKind.Text => TerminalOutputElement.PlainText(text),
            TerminalOutputElementKind.PreformattedText => TerminalOutputElement.PreformattedText(text),
            TerminalOutputElementKind.AbortableText => TerminalOutputElement.AbortableText(text),
            TerminalOutputElementKind.AbortablePreformattedText => TerminalOutputElement.AbortablePreformattedText(text),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    public bool StartsWithText(string value, StringComparison comparisonType = StringComparison.Ordinal)
    {
        ArgumentNullException.ThrowIfNull(value);
        return ToPlainText().StartsWith(value, comparisonType);
    }
}
