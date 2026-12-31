namespace JCDataExtractor.Application
{
    /// <summary>
    /// Scheduled-import settings (appsettings "ScheduledImport" section).
    /// Disabled by default: automation only runs when explicitly enabled.
    /// </summary>
    public class ScheduledImportOptions
    {
        public bool Enabled { get; set; }

        /// <summary>Daily time (local) to import the next published meeting.</summary>
        public string NextMeetingTime { get; set; } = "07:00";

        /// <summary>Daily time (local) to refresh today's meeting (results).</summary>
        public string ResultsRefreshTime { get; set; } = "23:30";

        /// <summary>Stopper between HKJC dataset batches, same as manual import.</summary>
        public int BatchDelayMs { get; set; } = 500;

        public ImportOptions ToImportOptions() => new()
        {
            BatchDelay = TimeSpan.FromMilliseconds(Math.Max(0, BatchDelayMs))
        };
    }

    public record ScheduledRun(string Kind, DateTimeOffset At);

    public static class ScheduleCalculator
    {
        /// <summary>Next daily run strictly after <paramref name="now"/>.</summary>
        public static DateTimeOffset NextDailyRun(DateTimeOffset now, string time)
        {
            if (!TimeOnly.TryParse(time, out var parsed))
            {
                throw new FormatException(
                    $"Invalid schedule time '{time}': expected HH:mm.");
            }

            var today = new DateTimeOffset(
                now.Date.Add(parsed.ToTimeSpan()), now.Offset);
            return today > now ? today : today.AddDays(1);
        }

        /// <summary>The sooner of the two daily jobs, with its kind.</summary>
        public static ScheduledRun NextRun(
            DateTimeOffset now, ScheduledImportOptions options)
        {
            var nextMeeting = NextDailyRun(now, options.NextMeetingTime);
            var results = NextDailyRun(now, options.ResultsRefreshTime);
            return nextMeeting <= results
                ? new ScheduledRun("next-meeting", nextMeeting)
                : new ScheduledRun("results-refresh", results);
        }
    }

    /// <summary>Last scheduled-run outcome, shown on the Settings page.</summary>
    public class ScheduledImportStatus
    {
        public DateTimeOffset? LastRunAt { get; set; }
        public string? LastRunKind { get; set; }
        public string? LastResult { get; set; }
        public ScheduledRun? NextRun { get; set; }
    }
}
