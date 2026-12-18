using System.Globalization;
using System.Reflection;
using Microsoft.VisualBasic.FileIO;

namespace OpenTW.Core;

internal sealed record OpenTwGrimyTraderTip(
    int RecordNumber,
    string Keyword,
    string Plural,
    int Price,
    byte AlignmentExclusion,
    int Weight,
    string Text1,
    string Text2);

internal static class OpenTwGrimyTraderCatalog
{
    private const string ResourceName = "OpenTW.Core.Assets.Trader.trader-text.csv";

    public static IReadOnlyList<OpenTwGrimyTraderTip> Tips { get; } = Load();

    private static IReadOnlyList<OpenTwGrimyTraderTip> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
        if (stream is null) return [];
        using var parser = new TextFieldParser(stream)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");

        _ = parser.ReadFields();
        var tips = new List<OpenTwGrimyTraderTip>(201);
        while (!parser.EndOfData)
        {
            var fields = parser.ReadFields();
            if (fields is null || fields.Length != 6)
            {
                throw new InvalidDataException("Malformed Grimy Trader catalog row.");
            }

            var metadata = fields[3]
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(value => byte.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
                .ToArray();
            if (metadata.Length != 5)
            {
                throw new InvalidDataException($"Malformed Grimy Trader metadata on row {fields[0]}.");
            }

            tips.Add(new OpenTwGrimyTraderTip(
                int.Parse(fields[0], CultureInfo.InvariantCulture),
                fields[1].Trim(),
                fields[2].Trim(),
                metadata[0] | (metadata[1] << 8),
                metadata[2],
                metadata[3] | (metadata[4] << 8),
                fields[4].TrimEnd(),
                fields[5].TrimEnd()));
        }

        if (tips.Count != 201)
        {
            throw new InvalidDataException($"Expected 201 Grimy Trader records, found {tips.Count}.");
        }

        return tips;
    }
}
