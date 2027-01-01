using System.Text.Json;
using JCDataExtractor.Models;
using JCDataExtractor.Services;

namespace JCDataExtractor.Application;

public record HistoricalMeeting(DateTime RaceDate, string Course)
{
    public string Key => $"{RaceDate:yyyyMMdd}-{Course}";
    public string Status { get; init; } = "Discovered";
    public string? SnapshotId { get; init; }
    public string? Detail { get; init; }
    public bool Reimport { get; init; }
}

public interface IHistoricalRaceSource
{
    Task<RaceFixture> GetFixtureAsync(int year, int month);
    Task<MeetingSnapshot> ImportAsync(DateTime date, string course,
        IProgress<ImportProgress> progress, CancellationToken cancellationToken);
}

public class HistoricalRaceSource(MeetingImportService importer) : IHistoricalRaceSource
{
    public Task<RaceFixture> GetFixtureAsync(int year, int month) =>
        WebDataService.GetRaceFixture(year, month);

    public Task<MeetingSnapshot> ImportAsync(DateTime date, string course,
        IProgress<ImportProgress> progress, CancellationToken cancellationToken) =>
        importer.ImportAsync(date, course, progress, cancellationToken);
}

/// <summary>A durable meeting catalog and sequential queue, keyed by race date and course.</summary>
public sealed class HistoricalImportService(
    IHistoricalRaceSource source, ISnapshotStore snapshots, string catalogPath)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _operation = new(1, 1);
    private Dictionary<string, HistoricalMeeting>? _meetings;
    private CancellationTokenSource? _activeImport;
    private string? _currentDataset;

    public string? CurrentDataset => snapshots is SqlSnapshotStore sql && sql.CurrentEntity != null
        ? sql.CurrentEntity : Volatile.Read(ref _currentDataset);

    public async Task<IReadOnlyList<HistoricalMeeting>> ListAsync(
        CancellationToken cancellationToken = default, bool refreshSnapshots = true)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await InitializeAsync(cancellationToken);
            if (refreshSnapshots)
            {
                await ReconcileSnapshotsAsync(cancellationToken);
            }
            return _meetings!.Values.OrderByDescending(row => row.RaceDate)
                .ThenBy(row => row.Course).ToList();
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<string>> DiscoverAsync(DateTime from, DateTime to,
        CancellationToken cancellationToken = default)
    {
        from = from.Date;
        to = to.Date;
        if (from > to || from.Year < 1900 || to.Year > 2100 || to >= DateTime.Today)
        {
            throw new ArgumentException("Choose a date range from 1900 through yesterday.");
        }

        if (!await _operation.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException("An import or discovery is already running. Try again when it finishes.");
        }

        try
        {
            var warnings = new List<string>();
            var month = new DateTime(from.Year, from.Month, 1);
            while (month <= to)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var fixture = await source.GetFixtureAsync(month.Year, month.Month);
                    await _gate.WaitAsync(cancellationToken);
                    try
                    {
                        await InitializeAsync(cancellationToken);
                        foreach (var day in fixture.days.Where(day =>
                                     day.date.Date >= from && day.date.Date <= to &&
                                     day.date.Year == month.Year && day.date.Month == month.Month &&
                                     day.raceCourse.Trim().ToUpperInvariant() is "ST" or "HV"))
                        {
                            var meeting = new HistoricalMeeting(
                                day.date.Date, day.raceCourse.Trim().ToUpperInvariant());
                            _meetings!.TryAdd(meeting.Key, meeting);
                        }
                        await PersistAsync(cancellationToken);
                    }
                    finally { _gate.Release(); }
                }
                catch (Exception exception) when (
                    exception is HkjcNoInformationException or HttpRequestException)
                {
                    warnings.Add($"{month:yyyy-MM}: {exception.Message}");
                }

                await Task.Delay(ImportOptions.Default.BatchDelay, cancellationToken);
                month = month.AddMonths(1);
            }
            return warnings;
        }
        finally { _operation.Release(); }
    }

    public async Task QueueAsync(IEnumerable<string> keys, bool reimport = false,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await InitializeAsync(cancellationToken);
            await ReconcileSnapshotsAsync(cancellationToken);
            var selected = keys.Distinct().ToList();
            if (selected.Any(key => !_meetings!.ContainsKey(key)))
            {
                throw new ArgumentException("A selected meeting is not in the historical catalog.");
            }
            foreach (var key in selected)
            {
                var row = _meetings![key];
                if (row.Status is "Queued" or "Importing" || (!reimport && row.SnapshotId != null))
                {
                    continue;
                }
                _meetings[key] = row with { Status = "Queued", Detail = null, Reimport = reimport };
            }
            await PersistAsync(cancellationToken);
        }
        finally { _gate.Release(); }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await InitializeAsync(CancellationToken.None);
            _activeImport?.Cancel();
            foreach (var row in _meetings!.Values.Where(row => row.Status == "Queued").ToList())
            {
                _meetings[row.Key] = row with { Status = "Cancelled", Detail = "Stopped by user." };
            }
            await PersistAsync(CancellationToken.None);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Processes at most one queued meeting. Called only by the server worker.</summary>
    public async Task ProcessNextAsync(CancellationToken stoppingToken)
    {
        if (!await _operation.WaitAsync(0, stoppingToken))
        {
            return;
        }
        try
        {
            HistoricalMeeting? next;
            CancellationTokenSource cancellation;
            await _gate.WaitAsync(stoppingToken);
            try
            {
                await InitializeAsync(stoppingToken);
                if (!_meetings!.Values.Any(row => row.Status == "Queued"))
                {
                    return;
                }
                await ReconcileSnapshotsAsync(stoppingToken);
                next = _meetings!.Values.Where(row => row.Status == "Queued")
                    .OrderBy(row => row.RaceDate).ThenBy(row => row.Course).FirstOrDefault();
                if (next == null)
                {
                    return;
                }
                if (!next.Reimport && next.SnapshotId != null)
                {
                    var saved = await snapshots.LoadAsync(next.SnapshotId, stoppingToken);
                    _meetings[next.Key] = next with
                    {
                        Status = saved?.Status ?? "Failed",
                        Detail = saved == null ? "The imported snapshot is no longer available." : "Already imported; skipped."
                    };
                    await PersistAsync(stoppingToken);
                    return;
                }
                cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                _activeImport = cancellation;
                _meetings[next.Key] = next with { Status = "Importing", Detail = null };
                await PersistAsync(stoppingToken);
            }
            finally { _gate.Release(); }

            var finished = next;
            try
            {
                var progress = new DatasetProgress(step =>
                    Volatile.Write(ref _currentDataset,
                        $"{step.Dataset}: {(step.Succeeded ? "loaded" : step.Detail)}"));
                var snapshot = await source.ImportAsync(
                    next.RaceDate, next.Course, progress, cancellation.Token);
                cancellation.Token.ThrowIfCancellationRequested();
                if (snapshot.RaceDate.Date != next.RaceDate || snapshot.RaceCourse != next.Course)
                {
                    throw new InvalidOperationException("Import returned a different meeting.");
                }
                if (snapshot.Cards.Count == 0 && snapshot.RaceResults.Count == 0)
                {
                    throw new InvalidOperationException("No race cards or archived results returned; no snapshot was saved. " +
                        string.Join("; ", snapshot.MissingData));
                }
                var id = await snapshots.SaveAsync(snapshot, cancellation.Token);
                finished = next with
                {
                    Status = snapshot.Status, SnapshotId = id, Reimport = false,
                    Detail = snapshot.MissingData.Count > 0
                        ? $"{snapshot.MissingData.Count} missing datasets; review imported data." : null
                };
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                finished = next with
                {
                    Status = stoppingToken.IsCancellationRequested ? "Queued" : "Cancelled",
                    Detail = stoppingToken.IsCancellationRequested
                        ? "Interrupted by server shutdown; queued for restart." : "Stopped by user; unsaved data discarded."
                };
            }
            catch (Exception exception) when (
                exception is HttpRequestException or InvalidOperationException or IOException
                    or Microsoft.Data.SqlClient.SqlException)
            {
                finished = next with { Status = "Failed", Detail = exception.Message };
            }
            finally
            {
                await _gate.WaitAsync();
                try
                {
                    _activeImport = null;
                    cancellation.Dispose();
                    Volatile.Write(ref _currentDataset, null);
                    _meetings![next.Key] = finished;
                    await PersistAsync(CancellationToken.None);
                }
                finally { _gate.Release(); }
            }
        }
        finally { _operation.Release(); }
    }

    private async Task InitializeAsync(CancellationToken cancellationToken)
    {
        if (_meetings != null)
        {
            return;
        }
        var rows = File.Exists(catalogPath)
            ? JsonSerializer.Deserialize<List<HistoricalMeeting>>(
                await File.ReadAllTextAsync(catalogPath, cancellationToken), JsonSnapshotStore.JsonOptions)
                ?? throw new InvalidDataException("Historical catalog is empty or invalid.")
            : new List<HistoricalMeeting>();
        _meetings = rows.ToDictionary(row => row.Key, row => row.Status == "Importing"
            ? row with { Status = "Queued", Detail = "Resuming interrupted import." } : row);
    }

    private async Task ReconcileSnapshotsAsync(CancellationToken cancellationToken)
    {
        var runs = await snapshots.ListAsync(cancellationToken);
        foreach (var run in runs.Where(run => run.RaceDate.Date < DateTime.Today &&
                     run.RaceCourse is "ST" or "HV" && run.RaceCount > 0)
                     .GroupBy(run => (run.RaceDate.Date, run.RaceCourse))
                     .Select(group => group.OrderByDescending(run => run.CapturedAt)
                         .ThenByDescending(run => _meetings!.TryGetValue(
                             $"{run.RaceDate:yyyyMMdd}-{run.RaceCourse}", out var known) &&
                             known.SnapshotId == run.Id)
                         .First()))
        {
            var imported = new HistoricalMeeting(run.RaceDate.Date, run.RaceCourse)
            {
                Status = run.Status, SnapshotId = run.Id,
                Detail = run.MissingCount > 0 ? $"{run.MissingCount} missing datasets; review imported data." : null
            };
            if (_meetings!.TryGetValue(imported.Key, out var row))
            {
                _meetings[imported.Key] = row.Status is "Queued" or "Importing" or "Failed" or "Cancelled"
                    ? row with { SnapshotId = run.Id } : imported;
            }
            else
            {
                _meetings.Add(imported.Key, imported);
            }
        }
    }

    private async Task PersistAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(catalogPath))!);
        var tempPath = catalogPath + ".tmp";
        try
        {
            await File.WriteAllTextAsync(tempPath,
                JsonSerializer.Serialize(_meetings!.Values, JsonSnapshotStore.JsonOptions), cancellationToken);
            File.Move(tempPath, catalogPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
    }

    private sealed class DatasetProgress(Action<ImportProgress> report) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => report(value);
    }
}
