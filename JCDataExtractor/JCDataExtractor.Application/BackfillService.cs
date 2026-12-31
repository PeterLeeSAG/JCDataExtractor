using System.Text.Json;

namespace JCDataExtractor.Application
{
    public enum BackfillStatus
    {
        Pending,
        Done,
        NotMeeting,
        Quarantined,
        Failed
    }

    public class BackfillItem
    {
        public DateTime Date { get; set; }
        public string Course { get; set; } = string.Empty;
        public BackfillStatus Status { get; set; } = BackfillStatus.Pending;
        public int Attempts { get; set; }
        public string? LastError { get; set; }
    }

    public class BackfillOptions
    {
        public DateTime From { get; set; }
        public DateTime To { get; set; }
        public string[] Courses { get; set; } = { "ST", "HV" };
        public int MaxMeetingsPerRun { get; set; } = 60;
        public TimeSpan BatchDelay { get; set; } = TimeSpan.FromMilliseconds(1000);
        public TimeSpan BatchDelayJitter { get; set; } = TimeSpan.FromMilliseconds(250);
        public int MaxConsecutiveFailures { get; set; } = 3;
        public bool DryRun { get; set; }
    }

    public record BackfillReport(
        int Planned, int Imported, int SkippedExisting, int NotMeetings,
        int Quarantined, int Failed, bool StoppedEarly, string? StopReason);

    /// <summary>
    /// Resumable historical backfill for ML training. Candidate dates are
    /// typical HKJC race days (Wed/Sun, plus Sat) in the range, newest
    /// first; a date/course with no published cards is marked NotMeeting.
    /// Queue state is a JSON file next to the snapshot store, saved after
    /// every meeting, so any stop (Ctrl-C, failure cap, run cap) resumes
    /// cleanly. Meetings already in the store are skipped. Lean profile
    /// only (cards + results). Validation failures are quarantined, not
    /// saved into training data.
    /// </summary>
    public class BackfillService
    {
        private readonly MeetingImportService _importer;
        private readonly ISnapshotStore _store;
        private readonly string _queuePath;

        public BackfillService(MeetingImportService importer, ISnapshotStore store,
            string queuePath)
        {
            _importer = importer;
            _store = store;
            _queuePath = queuePath;
        }

        public static List<BackfillItem> PlanCandidates(BackfillOptions options)
        {
            var items = new List<BackfillItem>();
            for (var date = options.To.Date; date >= options.From.Date;
                 date = date.AddDays(-1))
            {
                if (date.DayOfWeek is not (DayOfWeek.Wednesday or DayOfWeek.Sunday
                        or DayOfWeek.Saturday))
                {
                    continue;
                }

                foreach (var course in options.Courses)
                {
                    items.Add(new BackfillItem { Date = date, Course = course });
                }
            }

            return items;
        }

        public async Task<BackfillReport> RunAsync(
            BackfillOptions options,
            IProgress<string>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var queue = await LoadQueueAsync();
            foreach (var candidate in PlanCandidates(options))
            {
                if (!queue.Any(q => q.Date == candidate.Date &&
                                     q.Course == candidate.Course))
                {
                    queue.Add(candidate);
                }
            }

            var existing = (await _store.ListAsync())
                .Select(r => (r.RaceDate.Date, r.RaceCourse))
                .ToHashSet();

            var imported = 0;
            var skipped = 0;
            var notMeetings = 0;
            var quarantined = 0;
            var failed = 0;
            var consecutiveFailures = 0;
            var processed = 0;
            string? stopReason = null;

            foreach (var item in queue
                         .Where(q => q.Status is BackfillStatus.Pending
                                     or BackfillStatus.Failed)
                         .Where(q => q.Date >= options.From.Date &&
                                     q.Date <= options.To.Date)
                         .OrderByDescending(q => q.Date))
            {
                if (processed >= options.MaxMeetingsPerRun)
                {
                    stopReason = $"run cap of {options.MaxMeetingsPerRun} meetings reached";
                    break;
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    stopReason = "cancelled";
                    break;
                }

                if (existing.Contains((item.Date, item.Course)))
                {
                    item.Status = BackfillStatus.Done;
                    skipped++;
                    continue;
                }

                processed++;
                item.Attempts++;
                progress?.Report(
                    $"[{processed}] {item.Date:yyyy-MM-dd} {item.Course} " +
                    $"(attempt {item.Attempts})");

                if (options.DryRun)
                {
                    continue;
                }

                try
                {
                    var snapshot = await _importer.ImportAsync(
                        item.Date, item.Course,
                        options: new ImportOptions
                        {
                            Profile = ImportProfile.Lean,
                            BatchDelay = options.BatchDelay,
                            BatchDelayJitter = options.BatchDelayJitter
                        },
                        cancellationToken: cancellationToken);

                    if (snapshot.Cards.Count == 0)
                    {
                        item.Status = BackfillStatus.NotMeeting;
                        notMeetings++;
                        consecutiveFailures = 0;
                    }
                    else if (snapshot.RaceResults.Count == 0 ||
                             SnapshotValidator.Validate(snapshot)
                                 .Any(w => w.Severity == "Error"))
                    {
                        item.Status = BackfillStatus.Quarantined;
                        item.LastError = snapshot.RaceResults.Count == 0
                            ? "no race results"
                            : string.Join("; ", SnapshotValidator.Validate(snapshot)
                                .Where(w => w.Severity == "Error")
                                .Select(w => w.Rule + ": " + w.Detail).Take(3));
                        quarantined++;
                        progress?.Report($"  quarantined: {item.LastError}");
                    }
                    else
                    {
                        await _store.SaveAsync(snapshot);
                        item.Status = BackfillStatus.Done;
                        item.LastError = null;
                        imported++;
                        consecutiveFailures = 0;
                        progress?.Report(
                            $"  saved {snapshot.Cards.Count} races, " +
                            $"{snapshot.RaceResults.Sum(r => r.entries.Count)} runners");
                    }
                }
                catch (OperationCanceledException)
                {
                    stopReason = "cancelled";
                    await SaveQueueAsync(queue);
                    break;
                }
                catch (Exception exception)
                {
                    item.Status = BackfillStatus.Failed;
                    item.LastError = exception.Message;
                    failed++;
                    consecutiveFailures++;
                    progress?.Report($"  failed: {exception.Message}");

                    if (consecutiveFailures >= options.MaxConsecutiveFailures)
                    {
                        stopReason =
                            $"{consecutiveFailures} consecutive failures " +
                            "(possible HKJC rate-limit/block) - stopping; " +
                            "resume later, consider a larger --delay-ms";
                        await SaveQueueAsync(queue);
                        break;
                    }

                    // Backoff between failed meetings on top of the stopper.
                    await Task.Delay(
                        TimeSpan.FromSeconds(5 * consecutiveFailures),
                        cancellationToken);
                }

                await SaveQueueAsync(queue);
            }

            await SaveQueueAsync(queue);
            return new BackfillReport(
                queue.Count(q => q.Date >= options.From.Date &&
                                 q.Date <= options.To.Date),
                imported, skipped, notMeetings, quarantined, failed,
                stopReason != null, stopReason);
        }

        private async Task<List<BackfillItem>> LoadQueueAsync()
        {
            if (!File.Exists(_queuePath))
            {
                return new List<BackfillItem>();
            }

            var json = await File.ReadAllTextAsync(_queuePath);
            return JsonSerializer.Deserialize<List<BackfillItem>>(json)
                   ?? new List<BackfillItem>();
        }

        private async Task SaveQueueAsync(List<BackfillItem> queue)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(_queuePath));
            Directory.CreateDirectory(directory!);
            var tempPath = _queuePath + ".tmp";
            await File.WriteAllTextAsync(tempPath,
                JsonSerializer.Serialize(queue,
                    new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tempPath, _queuePath, overwrite: true);
        }
    }
}
