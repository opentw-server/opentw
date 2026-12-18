namespace OpenTW.Core;

public static class AlienRankCatalog
{
    public const int MaximumRankExperience = 4_500_000;

    private static readonly IReadOnlyList<string> DefaultGoodTitles =
        TraderRanks.Ladder.Select(rank => rank.GoodTitle).ToArray();

    private static readonly IReadOnlyList<string> DefaultEvilTitles =
        TraderRanks.Ladder.Select(rank => rank.EvilTitle).ToArray();

    private static readonly IReadOnlyList<string> FerrengiTitles =
    [
        "Servant",
        "Capitalist",
        "Trader",
        "Entrepreneur",
        "Merchant Apprentice",
        "Merchant",
        "Executive Merchant",
        "Merchant Baron",
        "Merchant Prince",
        "Grand Merchant",
        "Financier",
        "Tycoon",
        "Mogul",
        "Supreme Mogul"
    ];

    public static string ResolveTitle(
        AlienRaceDefinition definition,
        long alignment,
        long experience)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!definition.ShowsRank)
        {
            return string.Empty;
        }

        var evil = alignment < 0;
        var titles = evil ? definition.EvilRankTitles : definition.GoodRankTitles;
        var fileStem = evil
            ? FirstNonEmpty(definition.EvilRankFile, definition.NameFile)
            : definition.GoodRankFile;

        if (titles is not { Count: > 0 } &&
            TryResolveBuiltInFile(fileStem, evil, out var builtInTitles))
        {
            titles = builtInTitles;
        }

        return titles is { Count: > 0 }
            ? ResolveFileTitle(titles, experience)
            : TraderRanks.GetTitle(experience, alignment);
    }

    public static bool TryResolveBuiltInFile(
        string? fileStem,
        bool evil,
        out IReadOnlyList<string> titles)
    {
        if (string.IsNullOrWhiteSpace(fileStem))
        {
            titles = [];
            return false;
        }

        var normalized = Path.GetFileNameWithoutExtension(fileStem.Trim());
        if (normalized.Equals("FERRENGI", StringComparison.OrdinalIgnoreCase))
        {
            titles = FerrengiTitles;
            return true;
        }

        if (normalized.Equals(evil ? "DEFEVIL" : "DEFGOOD", StringComparison.OrdinalIgnoreCase))
        {
            titles = evil ? DefaultEvilTitles : DefaultGoodTitles;
            return true;
        }

        titles = [];
        return false;
    }

    public static string ResolveFileTitle(IReadOnlyList<string> titles, long experience)
    {
        ArgumentNullException.ThrowIfNull(titles);
        if (titles.Count == 0)
        {
            return string.Empty;
        }

        if (titles.Count == 1)
        {
            return titles[0];
        }

        var boundedExperience = Math.Max(0, experience);
        var step = (double)MaximumRankExperience / (titles.Count - 1);
        var previousThreshold = 0L;
        for (var index = 1; index < titles.Count; index++)
        {
            var threshold = checked((long)Math.Round(index * step, MidpointRounding.ToEven));
            threshold = Math.Max(previousThreshold + 1, threshold);
            if (boundedExperience < threshold)
            {
                return titles[index - 1];
            }

            previousThreshold = threshold;
        }

        return titles[^1];
    }

    private static string FirstNonEmpty(string primary, string fallback) =>
        string.IsNullOrWhiteSpace(primary) ? fallback : primary;
}
