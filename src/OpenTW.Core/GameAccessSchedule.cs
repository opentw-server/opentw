using System.Globalization;
using System.Text.Json.Serialization;

namespace OpenTW.Core;

public enum GameAccessMode
{
    Multiplayer,
    SinglePlayer,
    SingleCorporation,
    Closed
}

public sealed record DailyAccessScheduleEntry(
    int StartMinute,
    GameAccessMode Mode)
{
    [JsonIgnore]
    public string StartTime =>
        TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(StartMinute))
            .ToString("hh:mm tt", CultureInfo.InvariantCulture);
}

public sealed record GameAccessScheduleState(
    GameAccessMode CurrentMode,
    DailyAccessScheduleEntry CurrentEntry,
    DailyAccessScheduleEntry? NextEntry,
    TimeSpan? TimeUntilNextEntry);

public static class GameAccessSchedule
{
    public const int MaximumEntries = 10;

    public static DailyAccessScheduleEntry[] Default { get; } =
        [new(0, GameAccessMode.Multiplayer)];

    public static void Validate(IReadOnlyList<DailyAccessScheduleEntry>? entries)
    {
        if (entries is null || entries.Count is < 1 or > MaximumEntries)
        {
            throw new ArgumentOutOfRangeException(
                nameof(entries),
                entries?.Count,
                $"The daily access schedule must contain 1 through {MaximumEntries} entries.");
        }

        var previousMinute = -1;
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index]
                ?? throw new ArgumentException(
                    "The daily access schedule cannot contain null entries.",
                    nameof(entries));
            if (entry.StartMinute is < 0 or >= 24 * 60)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(entries),
                    entry.StartMinute,
                    "Access-mode start minutes must be between 0 and 1,439.");
            }

            if (!Enum.IsDefined(entry.Mode))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(entries),
                    entry.Mode,
                    "The access mode is not supported.");
            }

            if (entry.StartMinute <= previousMinute)
            {
                throw new ArgumentException(
                    "Access-mode start minutes must be unique and in ascending order.",
                    nameof(entries));
            }

            previousMinute = entry.StartMinute;
        }

        if (entries.Count == 1)
        {
            return;
        }

        for (var index = 0; index < entries.Count; index++)
        {
            var nextIndex = (index + 1) % entries.Count;
            if (entries[index].Mode == entries[nextIndex].Mode)
            {
                throw new ArgumentException(
                    "Adjacent access schedule entries must use different modes.",
                    nameof(entries));
            }
        }
    }

    public static GameAccessScheduleState Resolve(
        IReadOnlyList<DailyAccessScheduleEntry> entries,
        DateTimeOffset localNow)
    {
        Validate(entries);
        var minuteOfDay = localNow.Hour * 60 + localNow.Minute;
        var minuteOfDayWithFraction = localNow.TimeOfDay.TotalMinutes;
        var currentIndex = entries.Count - 1;
        for (var index = 0; index < entries.Count; index++)
        {
            if (entries[index].StartMinute > minuteOfDay)
            {
                break;
            }

            currentIndex = index;
        }

        var current = entries[currentIndex];
        if (entries.Count == 1)
        {
            return new GameAccessScheduleState(current.Mode, current, null, null);
        }

        var next = entries[(currentIndex + 1) % entries.Count];
        var minutesUntilNext = next.StartMinute - minuteOfDayWithFraction;
        if (minutesUntilNext <= 0)
        {
            minutesUntilNext += 24 * 60;
        }

        return new GameAccessScheduleState(
            current.Mode,
            current,
            next,
            TimeSpan.FromMinutes(minutesUntilNext));
    }

    public static string GetModeName(GameAccessMode mode) => mode switch
    {
        GameAccessMode.Multiplayer => "Multiplayer Access",
        GameAccessMode.SinglePlayer => "Single Player Access",
        GameAccessMode.SingleCorporation => "Single Corp Access",
        GameAccessMode.Closed => "Game Closed",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
    };
}
