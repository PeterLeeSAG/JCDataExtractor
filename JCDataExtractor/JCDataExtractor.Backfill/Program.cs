using System.Globalization;
using JCDataExtractor.Application;

// Phase 6: lean historical backfill for ML training.
//   JCDataExtractor.Backfill --from 2023-09-01 --to 2026-07-15
//       [--course ST|HV|both] [--max-meetings 60] [--delay-ms 1000]
//       [--data <snapshot-dir>] [--dry-run]
// Resumable: queue state in backfill-queue.json inside the data dir's
// parent; meetings already stored are skipped. Ctrl-C stops cleanly.

var from = ParseDate(GetArg("--from"));
var to = ParseDate(GetArg("--to")) ?? DateTime.Today.AddDays(-1);
if (from == null)
{
    Console.Error.WriteLine(
        "Usage: JCDataExtractor.Backfill --from yyyy-MM-dd [--to yyyy-MM-dd] " +
        "[--course ST|HV|both] [--max-meetings 60] [--delay-ms 1000] " +
        "[--data <snapshot-dir>] [--dry-run]");
    return 64;
}

var courseArg = (GetArg("--course") ?? "both").ToUpperInvariant();
var courses = courseArg switch
{
    "ST" => new[] { "ST" },
    "HV" => new[] { "HV" },
    "BOTH" => new[] { "ST", "HV" },
    _ => null
};
if (courses == null || !TryParseInt(GetArg("--max-meetings"), 60, out var maxMeetings) ||
    !TryParseInt(GetArg("--delay-ms"), 1000, out var delayMs) || delayMs < 0)
{
    Console.Error.WriteLine("Invalid --course, --max-meetings or --delay-ms.");
    return 64;
}

var dataDir = Path.GetFullPath(GetArg("--data") ?? Path.Combine(
    AppContext.BaseDirectory, "..", "..", "..", "..",
    "JCDataExtractor.Web", "data", "snapshots"));
var queuePath = Path.Combine(
    Directory.GetParent(dataDir)?.FullName ?? dataDir, "backfill-queue.json");

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cancellation.Cancel();
    Console.WriteLine("Stopping after current meeting...");
};

var service = new BackfillService(
    new MeetingImportService(), new JsonSnapshotStore(dataDir), queuePath);
var options = new BackfillOptions
{
    From = from.Value,
    To = to,
    Courses = courses,
    MaxMeetingsPerRun = maxMeetings,
    BatchDelay = TimeSpan.FromMilliseconds(delayMs),
    DryRun = args.Contains("--dry-run")
};

Console.WriteLine(
    $"Backfill {options.From:yyyy-MM-dd}..{options.To:yyyy-MM-dd} " +
    $"({string.Join("/", courses)}), lean profile, stopper {delayMs}ms+jitter, " +
    $"max {maxMeetings} meetings this run{(options.DryRun ? ", DRY RUN" : "")}");
Console.WriteLine($"Snapshots: {dataDir}");
Console.WriteLine($"Queue:     {queuePath}");

var report = await service.RunAsync(options,
    new Progress<string>(Console.WriteLine), cancellation.Token);

Console.WriteLine();
Console.WriteLine(
    $"Candidates {report.Planned}: imported {report.Imported}, " +
    $"already stored {report.SkippedExisting}, not meetings {report.NotMeetings}, " +
    $"quarantined {report.Quarantined}, failed {report.Failed}.");
if (report.StoppedEarly)
{
    Console.WriteLine($"Stopped early: {report.StopReason}. Re-run to resume.");
}

return report.Failed > 0 && report.Imported == 0 ? 1 : 0;

string? GetArg(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static DateTime? ParseDate(string? value) =>
    DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
        DateTimeStyles.None, out var parsed) ? parsed : null;

static bool TryParseInt(string? value, int fallback, out int result)
{
    if (value == null)
    {
        result = fallback;
        return true;
    }

    return int.TryParse(value, out result);
}
