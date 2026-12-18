namespace OpenTW.Core;

public readonly record struct TraderRank(
    int Level,
    long ExperienceRequired,
    string GoodTitle,
    string EvilTitle);

public static class TraderRanks
{
    public static readonly IReadOnlyList<TraderRank> Ladder =
    [
        new(0, 0, "Civilian", "Annoyance"),
        new(1, 2, "Private", "Nuisance 3rd Class"),
        new(2, 4, "Private 1st Class", "Nuisance 2nd Class"),
        new(3, 8, "Lance Corporal", "Nuisance 1st Class"),
        new(4, 16, "Corporal", "Menace 3rd Class"),
        new(5, 32, "Sergeant", "Menace 2nd Class"),
        new(6, 64, "Staff Sergeant", "Menace 1st Class"),
        new(7, 128, "Gunnery Sergeant", "Smuggler 3rd Class"),
        new(8, 256, "1st Sergeant", "Smuggler 2nd Class"),
        new(9, 512, "Sergeant Major", "Smuggler 1st Class"),
        new(10, 1_024, "Warrant Officer", "Smuggler Savant"),
        new(11, 2_048, "Chief Warrant Officer", "Robber"),
        new(12, 4_096, "Ensign", "Terrorist"),
        new(13, 8_192, "Lieutenant J.G.", "Pirate"),
        new(14, 16_384, "Lieutenant", "Infamous Pirate"),
        new(15, 32_768, "Lieutenant Commander", "Notorious Pirate"),
        new(16, 65_536, "Commander", "Dread Pirate"),
        new(17, 131_072, "Captain", "Galactic Scourge"),
        new(18, 262_144, "Commodore", "Enemy of the State"),
        new(19, 524_288, "Rear Admiral", "Enemy of the People"),
        new(20, 1_048_576, "Vice Admiral", "Enemy of Humankind"),
        new(21, 2_097_152, "Admiral", "Heinous Overlord"),
        new(22, 4_194_304, "Fleet Admiral", "Prime Evil")
    ];

    public static TraderRank Resolve(long experience)
    {
        var boundedExperience = Math.Max(0, experience);
        for (var index = Ladder.Count - 1; index >= 0; index--)
        {
            if (boundedExperience >= Ladder[index].ExperienceRequired)
            {
                return Ladder[index];
            }
        }

        return Ladder[0];
    }

    public static string GetTitle(long experience, long alignment)
    {
        var rank = Resolve(experience);
        return alignment < 0 ? rank.EvilTitle : rank.GoodTitle;
    }

    public static string GetAlignmentDescription(long alignment)
    {
        if (alignment == 0) return "Neutral";
        if (alignment is < -4_500_000 or > 4_500_000) return "Off the scale";

        var titles = Math.Abs(alignment) switch
        {
            <= 100 => (Good: "Tolerant", Evil: "Rude"),
            <= 300 => (Good: "Polite", Evil: "Crass"),
            <= 900 => (Good: "Nice", Evil: "Harsh"),
            <= 2_700 => (Good: "Unselfish", Evil: "Mean"),
            <= 8_100 => (Good: "Giving", Evil: "Dastardly"),
            <= 24_300 => (Good: "Forgiving", Evil: "Conniving"),
            <= 72_900 => (Good: "Gallant", Evil: "Loathsome"),
            <= 218_700 => (Good: "Knightly", Evil: "Brutal"),
            <= 656_100 => (Good: "Princely", Evil: "Evil"),
            _ => (Good: "Saintly", Evil: "Demonic")
        };
        return alignment < 0 ? titles.Evil : titles.Good;
    }
}
