using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace OpenTW.Protocol.Output;

// Exact static-line palettes take precedence over heuristic coloring.
// Dynamic fields, user text, ambiguous literals and short values are excluded.
internal static partial class TwgsLiteralStyles
{
    private static readonly FrozenDictionary<string, string> Lines = Load();
    private static readonly FrozenDictionary<string, MenuGlyph[]> MenuRows = LoadMenuRows();

    public static bool TryGet(string line, out string styled)
    {
        if (Lines.TryGetValue(line, out styled!)) return true;
        if (line.Length < 2 || line[0] is not ('\u00ba' or '\u2551') ||
            !MenuRows.TryGetValue(NormalizeMenuRow(line), out var glyphs)) return false;
        // Match only an entire known menu row, ignoring layout whitespace and
        // equivalent CP437 box glyph spellings. Never match user/dynamic fields.
        var output = new StringBuilder();
        var index = 0;
        string? previous = null;
        foreach (var character in line)
        {
            var style = glyphs[Math.Min(index, glyphs.Length - 1)].Style;
            if (style != previous) output.Append(style);
            output.Append(character);
            previous = style;
            if (!char.IsWhiteSpace(character)) index++;
        }
        styled = output.Append("\u001b[0m").ToString();
        return true;
    }

    private sealed record MenuGlyph(char Character, string Style);

    private static FrozenDictionary<string, MenuGlyph[]> LoadMenuRows()
    {
        using var stream = typeof(TwgsLiteralStyles).Assembly.GetManifestResourceStream(
            "OpenTW.Protocol.Output.TwgsLiteralStyles.json");
        if (stream is null) return FrozenDictionary<string, MenuGlyph[]>.Empty;
        using var document = JsonDocument.Parse(stream);
        var candidates = new Dictionary<string, List<MenuGlyph[]>>(StringComparer.Ordinal);
        foreach (var entry in document.RootElement.GetProperty("entries").EnumerateArray())
        {
            var text = entry.GetProperty("text").GetString()!;
            if (!entry.TryGetProperty("menuRow", out var menuRow) || !menuRow.GetBoolean() ||
                text.Length < 2 || text[0] != '\u00ba' || text[^1] != '\u00ba') continue;
            var wire = Render(entry.GetProperty("markup").GetString()!);
            var glyphs = new List<MenuGlyph>();
            var position = 0;
            var style = "\u001b[0m";
            foreach (Match escape in SgrSequence().Matches(wire))
            {
                foreach (var character in wire.AsSpan(position, escape.Index - position))
                    if (!char.IsWhiteSpace(character)) glyphs.Add(new MenuGlyph(character, style));
                style = escape.Value;
                position = escape.Index + escape.Length;
            }
            var key = NormalizeMenuRow(text);
            if (!candidates.TryGetValue(key, out var variants)) candidates[key] = variants = [];
            variants.Add(glyphs.ToArray());
        }
        return candidates.Where(pair => pair.Value.All(variant => variant.SequenceEqual(pair.Value[0])))
            .ToFrozenDictionary(pair => pair.Key, pair => pair.Value[0], StringComparer.Ordinal);
    }

    private static string NormalizeMenuRow(string row) => new(row.Where(character => !char.IsWhiteSpace(character))
        .Select(character => character switch
        {
            '\u2551' => '\u00ba',
            '\u2554' => '\u00c9',
            '\u2550' => '\u00cd',
            '\u2557' => '\u00bb',
            '\u255a' => '\u00c8',
            '\u255d' => '\u00bc',
            _ => character
        }).ToArray());

    private static FrozenDictionary<string, string> Load()
    {
        using var stream = typeof(TwgsLiteralStyles).Assembly.GetManifestResourceStream(
            "OpenTW.Protocol.Output.TwgsLiteralStyles.json");
        if (stream is null) return FrozenDictionary<string, string>.Empty;
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.GetProperty("entries").EnumerateArray().ToFrozenDictionary(
            entry => entry.GetProperty("text").GetString()!,
            entry => Render(entry.GetProperty("markup").GetString()!), StringComparer.Ordinal);
    }

    private static string Render(string markup)
    {
        var output = new StringBuilder();
        var position = 0;
        int foreground = 37, background = 40;
        bool bold = false, blink = false;
        foreach (Match token in MarkupToken().Matches(markup))
        {
            output.Append(markup.AsSpan(position, token.Index - position));
            foreach (var command in token.Groups[1].Value)
            {
                if (command == 'N') { foreground = 37; background = 40; bold = false; blink = false; }
                else if (command is '+' or '-') bold = command == '+';
                else if (command is 'F' or 'f') blink = command == 'F';
                else
                {
                    var index = "krgybmcw".IndexOf(char.ToLowerInvariant(command));
                    if (index < 0) throw new InvalidDataException($"Unreviewed TWGS markup command: {command}");
                    if (char.IsUpper(command)) background = 40 + index;
                    else foreground = 30 + index;
                }
            }
            output.Append("\u001b[0;");
            if (bold) output.Append("1;");
            if (blink) output.Append("5;");
            output.Append(foreground);
            if (background != 40) output.Append(';').Append(background);
            output.Append('m');
            position = token.Index + token.Length;
        }
        return output.Append(markup.AsSpan(position)).Append("\u001b[0m").ToString();
    }

    [GeneratedRegex(@"\{([^{}]*)\}", RegexOptions.CultureInvariant)]
    private static partial Regex MarkupToken();

    [GeneratedRegex(@"\x1b\[[0-9;]*m", RegexOptions.CultureInvariant)]
    private static partial Regex SgrSequence();
}
