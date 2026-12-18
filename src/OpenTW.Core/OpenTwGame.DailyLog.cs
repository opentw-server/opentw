using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using OpenTW.Core.Output;

namespace OpenTW.Core;

public sealed partial class OpenTwGame
{
    private void RecordDailyLog(string text)
    {
        var normalized = text.TrimEnd();
        if (string.IsNullOrWhiteSpace(normalized) || !IsPublicJournalEntry(normalized))
        {
            return;
        }

        lock (_dailyLogLock)
        {
            _dailyLogEntries.Add(new DailyLogEntry(_timeProvider.GetUtcNow(), normalized));
            if (_dailyLogEntries.Count > _dailyLogLineLimit)
            {
                _dailyLogEntries.RemoveRange(0, _dailyLogEntries.Count - _dailyLogLineLimit);
            }
        }
    }

    // TWGS keeps these in TWGame/Extern operational logs, not TWOPENG news.
    // Apply the same boundary when reading older OpenTW saves, without deleting history.
    private static bool IsPublicJournalEntry(string text) => !OperationalJournalEntryRegex().IsMatch(text);

    [GeneratedRegex(@"^(?:.+ (?:began towing .+ in sector \d+\.|entered the game\.|left the game\.|was started with the planet .+\.|launched a Genesis Torpedo in sector \d+ and created the planet .+\.|advanced construction of Star Port .+ in sector \d+\.|deleted from game|tried to build a starport\.  No licenses are left|exterminated the Colonists on .+\.)|Regenerated amount was \d+ actual regen was \d+|Maintenance disbanded Corporation .+|Evil port busts are cleared!|The Underground posts a contract of [\d,]+ credits on .+\.)$", RegexOptions.CultureInvariant)]
    private static partial Regex OperationalJournalEntryRegex();

    public int DailyLogLineLimit => Volatile.Read(ref _dailyLogLineLimit);

    // Administration reads only the bounded journal tail, not a universe snapshot.
    public IReadOnlyList<OpenTwDailyLogEntrySnapshot> GetRecentJournalEvents(int limit = 5)
    {
        lock (_dailyLogLock)
        {
            return _dailyLogEntries.TakeLast(Math.Clamp(limit, 0, 100)).Reverse()
                .Select(entry => new OpenTwDailyLogEntrySnapshot(entry.OccurredAtUtc, entry.Text)).ToArray();
        }
    }

    public void ConfigureDailyLogLineLimit(int lineLimit)
    {
        if (lineLimit is < 1 or > MaximumDailyLogLineLimit)
        {
            throw new ArgumentOutOfRangeException(
                nameof(lineLimit),
                $"Daily log line limit must be between 1 and {MaximumDailyLogLineLimit:N0}.");
        }

        Volatile.Write(ref _dailyLogLineLimit, lineLimit);
        lock (_globalMessagesLock)
        {
            if (_globalMessages.Count > lineLimit)
            {
                _globalMessages.RemoveRange(0, _globalMessages.Count - lineLimit);
            }
        }

        lock (_dailyLogLock)
        {
            if (_dailyLogEntries.Count > lineLimit)
            {
                _dailyLogEntries.RemoveRange(0, _dailyLogEntries.Count - lineLimit);
            }
        }
    }

    private IReadOnlyList<DailyLogEntry> QueryDailyLog(
        string search,
        LogBlackoutMode blackoutMode,
        bool todayOnly)
    {
        DailyLogEntry[] entries;
        lock (_dailyLogLock)
        {
            entries = _dailyLogEntries.Where(entry => IsPublicJournalEntry(entry.Text)).ToArray();
        }

        var now = _timeProvider.GetUtcNow();
        entries = blackoutMode switch
        {
            LogBlackoutMode.OneMinute => entries
                .Where(entry => entry.OccurredAtUtc <= now - TimeSpan.FromMinutes(1))
                .ToArray(),
            LogBlackoutMode.OneHour => entries
                .Where(entry => entry.OccurredAtUtc <= now - TimeSpan.FromHours(1))
                .ToArray(),
            LogBlackoutMode.NoLog => [],
            _ => entries
        };

        if (string.IsNullOrWhiteSpace(search))
        {
            var today = GetDailyLogLocalDate(now);
            return todayOnly
                ? entries.Where(entry => GetDailyLogLocalDate(entry.OccurredAtUtc) == today).ToArray()
                : entries;
        }

        if (TryParseDailyLogDate(search, out var beginningDate))
        {
            return entries
                .Where(entry => GetDailyLogLocalDate(entry.OccurredAtUtc) >= beginningDate)
                .ToArray();
        }

        var firstMatch = Array.FindIndex(
            entries,
            entry => entry.Text.Contains(search, StringComparison.OrdinalIgnoreCase));
        return firstMatch < 0 ? [] : entries[firstMatch..];
    }

    public string RenderEntryDailyLog()
    {
        return RenderDailyLog(string.Empty, includeStamp: false, _gameplayRules.EntryLogBlackout, todayOnly: true);
    }

    private string RenderComputerDailyLog(string search, bool includeStamp)
    {
        return RenderDailyLog(search, includeStamp, _gameplayRules.GameLogBlackout);
    }

    private TerminalOutput RenderComputerDailyLogOutput(string search, bool includeStamp)
    {
        const string title = "  -=-=-=-=-=-=-=-=-=- OpenTW -=-=-=-=-=-=-=-=-=-  \r\n";
        var text = RenderComputerDailyLog(search, includeStamp);
        if (!text.StartsWith(title, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Daily log output must begin with its title.");
        }

        return new TerminalOutputBuilder()
            .AppendText(title)
            .AppendAbortableText(text[title.Length..])
            .ToOutput();
    }

    private string RenderDailyLog(
        string search,
        bool includeStamp,
        LogBlackoutMode blackoutMode,
        bool todayOnly = false)
    {
        var output = new StringBuilder();
        output.Append("  -=-=-=-=-=-=-=-=-=- OpenTW -=-=-=-=-=-=-=-=-=-  \r\n");

        if (blackoutMode == LogBlackoutMode.NoLog)
        {
            output.Append("The daily log is disabled.\r\n");
            return output.ToString();
        }

        var entries = QueryDailyLog(search, blackoutMode, todayOnly);
        if (entries.Count == 0)
        {
            output.Append("No log entries today.\r\n");
            AppendDailyLogBlackoutNotice(output, blackoutMode);
            return output.ToString();
        }

        DateOnly? currentJournalDate = null;
        string? lastStamp = null;
        foreach (var entry in entries)
        {
            var local = GetDailyLogLocalTime(entry.OccurredAtUtc);
            var journalDate = DateOnly.FromDateTime(local.DateTime);
            if (currentJournalDate != journalDate)
            {
                currentJournalDate = journalDate;
                output
                    .Append("   -=-=-=-=-=-=-=-=-=- Daily Journal S.D. ")
                    .Append(local.ToString("MM/dd/yy", CultureInfo.InvariantCulture))
                    .Append(" -=-=-=-=-=-=-=-=-=-   \r\n");
            }

            var stamp = local.ToString("MM/dd/yy -- hh:mm:ss tt", CultureInfo.InvariantCulture);
            if (includeStamp && stamp != lastStamp)
            {
                output
                    .Append("-- ")
                    .Append(local.ToString("MM/dd/yy", CultureInfo.InvariantCulture))
                    .Append(" -- ")
                    .Append(local.ToString("hh:mm:ss tt", CultureInfo.InvariantCulture))
                    .Append(" --\r\n");
                lastStamp = stamp;
            }

            output.Append(entry.Text).Append("\r\n");
        }

        output.Append("   -=-=-=-=-=-=-=-=-=-=-=-= End Daily Journal =-=-=-=-=-=-=-=-=-=-=-=-   \r\n");
        AppendDailyLogBlackoutNotice(output, blackoutMode);
        return InsertDisplayPauses(output.ToString());
    }

    private static void AppendDailyLogBlackoutNotice(
        StringBuilder output,
        LogBlackoutMode blackoutMode)
    {
        switch (blackoutMode)
        {
            case LogBlackoutMode.OneMinute:
                output.Append("The last minute of the daily log is blacked out.\r\n");
                break;
            case LogBlackoutMode.OneHour:
                output.Append("The last hour of the daily log is blacked out.\r\n");
                break;
        }
    }

    private static string InsertDisplayPauses(string text)
    {
        const int pageLines = 24;
        var lines = text.Split("\r\n", StringSplitOptions.None);
        if (lines.Length - 1 <= pageLines)
        {
            return text;
        }

        var output = new StringBuilder(text.Length + 32);
        var linesOnPage = 0;
        for (var index = 0; index < lines.Length - 1; index++)
        {
            output.Append(lines[index]).Append("\r\n");
            linesOnPage++;
            if (linesOnPage == pageLines && index < lines.Length - 2)
            {
                output.Append("[Pause]\r\n");
                linesOnPage = 0;
            }
        }

        return output.ToString();
    }

    private DateTimeOffset GetDailyLogLocalTime(DateTimeOffset utcTime)
    {
        return TimeZoneInfo.ConvertTime(utcTime, _timeProvider.LocalTimeZone)
            .AddYears(_stellarYearOffset);
    }

    private DateOnly GetDailyLogLocalDate(DateTimeOffset utcTime)
    {
        return DateOnly.FromDateTime(GetDailyLogLocalTime(utcTime).DateTime);
    }

    private static bool TryParseDailyLogDate(string value, out DateOnly date)
    {
        date = default;
        var components = value.Split('/');
        if (components.Length != 3 ||
            !int.TryParse(components[0], NumberStyles.None, CultureInfo.InvariantCulture, out var month) ||
            !int.TryParse(components[1], NumberStyles.None, CultureInfo.InvariantCulture, out var day) ||
            !int.TryParse(components[2], NumberStyles.None, CultureInfo.InvariantCulture, out var year))
        {
            return false;
        }

        if (components[2].Length == 2)
        {
            year += 2000;
        }

        return DateOnly.TryParseExact(
            $"{month:00}/{day:00}/{year:0000}",
            "MM/dd/yyyy",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }
}
