using System.Text.Json;
using JCDataExtractor.Application;
using JCDataExtractor.Models;
using JCDataExtractor.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace JCDataExtractor.Services.Tests;

[TestClass]
public class HistoricalImportTests
{
    private string _directory = null!;
    private string CatalogPath => Path.Combine(_directory, "historical-imports.json");
    private JsonSnapshotStore _snapshots = null!;
    private FakeSource _source = null!;
    private static readonly DateTime Date = new(2025, 1, 5);

    [TestInitialize]
    public void Initialize()
    {
        _directory = Path.Combine(Path.GetTempPath(), "hkjc-history-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        _snapshots = new JsonSnapshotStore(Path.Combine(_directory, "snapshots"));
        _source = new FakeSource();
    }

    [TestCleanup]
    public void Cleanup() => Directory.Delete(_directory, recursive: true);

    private HistoricalImportService Service() => new(_source, _snapshots, CatalogPath);

    [TestMethod]
    public async Task DiscoveryUsesDateAndCourseAsKeyAndPersistsAcrossReloads()
    {
        _source.Fixture = (_, _) => Task.FromResult(new RaceFixture
        {
            days = new()
            {
                new() { date = Date, raceCourse = "ST" },
                new() { date = Date.AddHours(12), raceCourse = " st " },
                new() { date = Date, raceCourse = "HV" },
                new() { date = Date, raceCourse = "OVERSEAS" },
                new() { date = Date.AddDays(-1), raceCourse = "ST" },
                new() { date = Date.AddMonths(1), raceCourse = "HV" }
            }
        });
        var service = Service();
        await service.DiscoverAsync(Date, Date);
        await service.DiscoverAsync(Date, Date);
        var rows = await Service().ListAsync();
        Assert.AreEqual(2, rows.Count);
        CollectionAssert.AreEquivalent(new[] { "20250105-ST", "20250105-HV" },
            rows.Select(row => row.Key).ToArray());
    }

    [TestMethod]
    public async Task UnavailableFixtureMonthIsReportedAndNextMonthStillDiscovered()
    {
        _source.Fixture = (_, month) => month == 1
            ? throw new HttpRequestException("Fixture unavailable")
            : Task.FromResult(new RaceFixture
            {
                days = new() { new() { date = Date.AddMonths(1), raceCourse = "HV" } }
            });
        var service = Service();
        var warnings = await service.DiscoverAsync(Date, Date.AddMonths(1));
        Assert.AreEqual(1, warnings.Count);
        StringAssert.Contains(warnings[0], "2025-01: Fixture unavailable");
        Assert.AreEqual("20250205-HV", (await service.ListAsync()).Single().Key);
    }

    [TestMethod]
    public async Task InvalidRangesMakeNoFixtureRequests()
    {
        var service = Service();
        await Assert.ThrowsAsync<ArgumentException>(() => service.DiscoverAsync(Date.AddDays(1), Date));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.DiscoverAsync(DateTime.Today, DateTime.Today));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.DiscoverAsync(new DateTime(1899, 1, 1), Date));
        Assert.AreEqual(0, _source.FixtureCalls);
    }

    [TestMethod]
    public async Task ExistingSnapshotIsSkippedUnlessExplicitlyReimportedAndPriorRunIsRetained()
    {
        var firstId = await _snapshots.SaveAsync(Snapshot(Date, "ST"));
        var service = Service();
        var row = (await service.ListAsync()).Single();
        await service.QueueAsync(new[] { row.Key });
        await service.ProcessNextAsync(CancellationToken.None);
        Assert.AreEqual(0, _source.Imports.Count);

        await service.QueueAsync(new[] { row.Key }, reimport: true);
        await Service().ProcessNextAsync(CancellationToken.None);
        var rows = await Service().ListAsync();
        Assert.AreEqual(1, rows.Count);
        Assert.AreEqual("Complete", rows[0].Status);
        Assert.AreNotEqual(firstId, rows[0].SnapshotId);
        Assert.AreEqual(2, (await _snapshots.ListAsync()).Count);
        Assert.IsNotNull(await _snapshots.LoadAsync(firstId));
        Assert.AreEqual(1, _source.Imports.Count);
    }

    [TestMethod]
    public async Task QueueIsDurableOrderedAndContinuesAfterFailedMeeting()
    {
        await SeedAsync(
            new HistoricalMeeting(Date.AddDays(1), "HV") { Status = "Queued" },
            new HistoricalMeeting(Date, "ST") { Status = "Importing" });
        _source.Import = (date, course, _, _) => date == Date
            ? throw new HttpRequestException("Temporarily unavailable")
            : Task.FromResult(Snapshot(date, course, partial: true));
        var service = Service();
        await service.ProcessNextAsync(CancellationToken.None);
        await service.ProcessNextAsync(CancellationToken.None);
        var rows = await Service().ListAsync();
        Assert.AreEqual("Failed", rows.Single(row => row.RaceDate == Date).Status);
        StringAssert.Contains(rows.Single(row => row.RaceDate == Date).Detail!, "Temporarily unavailable");
        Assert.AreEqual("Partial", rows.Single(row => row.RaceDate != Date).Status);
        CollectionAssert.AreEqual(new[] { Date, Date.AddDays(1) },
            _source.Imports.Select(item => item.Date).ToArray());
        Assert.AreEqual(1, (await _snapshots.ListAsync()).Count);
    }

    [TestMethod]
    public async Task EmptyOrWrongMeetingIsFailedWithoutSaving()
    {
        await SeedAsync(
            new HistoricalMeeting(Date, "ST") { Status = "Queued" },
            new HistoricalMeeting(Date, "HV") { Status = "Queued" });
        _source.Import = (date, course, _, _) => Task.FromResult(course == "ST"
            ? new MeetingSnapshot { RaceDate = date, RaceCourse = course }
            : Snapshot(date.AddDays(1), course));
        var service = Service();
        await service.ProcessNextAsync(CancellationToken.None);
        await service.ProcessNextAsync(CancellationToken.None);
        Assert.IsTrue((await Service().ListAsync()).All(row => row.Status == "Failed"));
        Assert.AreEqual(0, (await _snapshots.ListAsync()).Count);
    }

    [TestMethod]
    public async Task ArchivedResultsWithoutCardsAreSavedAsPartialAndSkippedOnSubsequentImports()
    {
        await SeedAsync(new HistoricalMeeting(Date, "ST") { Status = "Queued" });
        _source.Import = (date, course, _, _) => Task.FromResult(new MeetingSnapshot
        {
            RaceDate = date, RaceCourse = course, CapturedAt = DateTimeOffset.UtcNow,
            RaceResults = new()
            {
                new()
                {
                    raceDate = date, raceCourse = course, raceNo = 2,
                    entries = new()
                    {
                        new()
                        {
                            horseNo = 1, horseId = "H1", horseName = "ALPHA", placing = 1,
                            jockeyId = "J1", jockey = "Test Jockey", trainerId = "T1",
                            trainer = "Test Trainer", draw = 3, winOdds = 4.5
                        }
                    }
                }
            }
        });
        var service = Service();
        await service.ProcessNextAsync(CancellationToken.None);
        var row = (await Service().ListAsync()).Single();
        Assert.AreEqual("Partial", row.Status);
        var stored = (await _snapshots.ListAsync()).Single();
        Assert.AreEqual(1, stored.RaceCount);
        Assert.AreEqual(1, stored.EntryCount);
        var snapshot = await _snapshots.LoadAsync(row.SnapshotId!);
        Assert.IsNotNull(snapshot);
        Assert.AreEqual(0, snapshot.Cards.Count);
        Assert.AreEqual("Warning", SnapshotValidator.Validate(snapshot)
            .Single(issue => issue.Rule == "No race cards").Severity);
        var index = new EntityIndex(_snapshots);
        Assert.AreEqual("ALPHA", (await index.HorsesAsync()).Single().Name);
        var appearance = (await index.HorseAppearancesAsync("H1")).Single();
        Assert.AreEqual(2, appearance.RaceNo);
        Assert.AreEqual(1, appearance.Placing);
        Assert.AreEqual(4.5, appearance.WinOdds);
        Assert.AreEqual("", appearance.Rating);
        Assert.AreEqual(1, (await index.JockeysAsync()).Single().Wins);
        Assert.AreEqual(1, (await index.TrainersAsync()).Single().Wins);
        await service.QueueAsync(new[] { row.Key });
        await service.ProcessNextAsync(CancellationToken.None);
        Assert.AreEqual(1, _source.Imports.Count);
    }

    [TestMethod]
    [DataRow("Race Meeting: 05/01/2025 Sha Tin RACE 1 (123)", true)]
    [DataRow("Race Meeting: 05/01/2025 Sha Tin RACE 2 (124)", false)]
    [DataRow("Race Meeting: 06/01/2025 Sha Tin RACE 1 (123)", false)]
    [DataRow("Race Meeting: 05/01/2025 Happy Valley RACE 1 (123)", false)]
    [DataRow("Race Meeting: 32/01/2025 Sha Tin RACE 1 (123)", false)]
    [DataRow("RACE 1 (123)", false)]
    [DataRow("Race Meeting: 05/01/2025 Sha Tin", false)]
    public void ArchivedResultsMustMatchTheRequestedDateCourseAndRace(string page, bool valid)
    {
        if (valid)
        {
            WebDataService.ValidateRaceResultIdentity(page, Date, "ST", 1);
        }
        else
        {
            Assert.Throws<HkjcNoInformationException>(() =>
                WebDataService.ValidateRaceResultIdentity(page, Date, "ST", 1));
        }
    }

    [TestMethod]
    public async Task StopCancelsActiveAndPendingMeetingsAndWorkerNeverImportsConcurrently()
    {
        await SeedAsync(
            new HistoricalMeeting(Date, "ST") { Status = "Queued" },
            new HistoricalMeeting(Date.AddDays(1), "HV") { Status = "Queued" });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _source.Import = async (_, _, progress, token) =>
        {
            progress.Report(new ImportProgress("race cards", true));
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new AssertFailedException("Expected cancellation.");
        };
        var service = Service();
        var processing = service.ProcessNextAsync(CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        StringAssert.Contains(service.CurrentDataset!, "race cards");
        await service.ProcessNextAsync(CancellationToken.None);
        await service.StopAsync();
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual(1, _source.Imports.Count);
        Assert.IsTrue((await Service().ListAsync()).All(row => row.Status == "Cancelled"));
        Assert.IsNull(service.CurrentDataset);
        Assert.AreEqual(0, (await _snapshots.ListAsync()).Count);
    }

    [TestMethod]
    public async Task ServerShutdownRequeuesActiveMeetingForRestart()
    {
        await SeedAsync(new HistoricalMeeting(Date, "ST") { Status = "Queued" });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _source.Import = async (_, _, _, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new AssertFailedException("Expected cancellation.");
        };
        using var shutdown = new CancellationTokenSource();
        var processing = Service().ProcessNextAsync(shutdown.Token);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await shutdown.CancelAsync();
        await processing.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.AreEqual("Queued", (await Service().ListAsync()).Single().Status);
    }

    [TestMethod]
    public async Task QueuedMeetingImportedElsewhereIsSkippedByWorker()
    {
        await SeedAsync(new HistoricalMeeting(Date, "ST") { Status = "Queued" });
        var service = Service();
        await service.ListAsync();
        var id = await _snapshots.SaveAsync(Snapshot(Date, "ST"));
        await service.ProcessNextAsync(CancellationToken.None);
        var row = (await service.ListAsync()).Single();
        Assert.AreEqual("Complete", row.Status);
        Assert.AreEqual(id, row.SnapshotId);
        Assert.AreEqual(0, _source.Imports.Count);
    }

    private Task SeedAsync(params HistoricalMeeting[] rows) =>
        File.WriteAllTextAsync(CatalogPath, JsonSerializer.Serialize(rows, JsonSnapshotStore.JsonOptions));

    private static MeetingSnapshot Snapshot(DateTime date, string course, bool partial = false) => new()
    {
        RaceDate = date,
        RaceCourse = course,
        CapturedAt = new DateTimeOffset(2025, 2, 1, 0, 0, 0, TimeSpan.Zero),
        Cards = new() { new() { raceNo = 1 } },
        MissingData = partial ? new() { "Historical odds unavailable" } : new()
    };

    private sealed class FakeSource : IHistoricalRaceSource
    {
        public int FixtureCalls { get; private set; }
        public List<(DateTime Date, string Course)> Imports { get; } = new();
        public Func<int, int, Task<RaceFixture>> Fixture { get; set; } =
            (_, _) => Task.FromResult(new RaceFixture());
        public Func<DateTime, string, IProgress<ImportProgress>, CancellationToken, Task<MeetingSnapshot>>
            Import { get; set; } = (date, course, _, _) => Task.FromResult(Snapshot(date, course));

        public Task<RaceFixture> GetFixtureAsync(int year, int month)
        {
            FixtureCalls++;
            return Fixture(year, month);
        }

        public Task<MeetingSnapshot> ImportAsync(DateTime date, string course,
            IProgress<ImportProgress> progress, CancellationToken cancellationToken)
        {
            Imports.Add((date, course));
            return Import(date, course, progress, cancellationToken);
        }
    }
}
