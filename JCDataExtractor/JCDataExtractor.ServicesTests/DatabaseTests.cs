using System.Text.Json;
using Dapper;
using JCDataExtractor.Application;
using JCDataExtractor.Models;
using JCDataExtractor.Services;
using Microsoft.Data.SqlClient;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace JCDataExtractor.Services.Tests;

[TestClass]
[TestCategory("Integration")]
[TestCategory("Database")]
public class DatabaseTests
{
    private string? _databaseName;
    private string _master = "";
    private string _connectionString = "";
    private DBDataService _database = null!;
    private const string RaceUrl =
        "https://racing.hkjc.com/en-us/local/information/localresults?RaceDate=2025/01/05&Racecourse=ST&RaceNo=1";

    [TestInitialize]
    public async Task Initialize()
    {
        var configured = Environment.GetEnvironmentVariable("JCDATAEXTRACTOR_TEST_SQLSERVER");
        if (string.IsNullOrWhiteSpace(configured))
        {
            Assert.Inconclusive("Set JCDATAEXTRACTOR_TEST_SQLSERVER to a test SQL Server. Each test creates and removes its own database.");
        }
        var builder = new SqlConnectionStringBuilder(configured) { InitialCatalog = "master" };
        _master = builder.ConnectionString;
        var name = "JCDataExtractor_Test_" + Guid.NewGuid().ToString("N");
        await using var master = new SqlConnection(_master);
        await master.OpenAsync();
        await master.ExecuteAsync($"CREATE DATABASE [{name}]");
        _databaseName = name;
        builder.InitialCatalog = name;
        _connectionString = builder.ConnectionString;
        _database = new DBDataService(_connectionString);
        await _database.InitializeAsync();
        await _database.InitializeAsync();
    }

    [TestCleanup]
    public async Task Cleanup()
    {
        if (_databaseName == null) return;
        using var pool = new SqlConnection(_connectionString);
        SqlConnection.ClearPool(pool);
        await using var master = new SqlConnection(_master);
        await master.OpenAsync();
        await master.ExecuteAsync($"""
            ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
            DROP DATABASE [{_databaseName}];
            """);
    }

    [TestMethod]
    public async Task RepeatedConcurrentMeetingsReuseEntitiesAndPersistAllHistoriesWithoutDuplicateRows()
    {
        var fixtures = new FixtureProfiles(new SqlEntityProfileStore(_database));
        var store = new SqlSnapshotStore(_database, new ProfileService(fixtures));
        var snapshot = Snapshot();
        await Task.WhenAll(store.SaveAsync(snapshot), store.SaveAsync(snapshot));
        var next = Snapshot();
        next.RaceDate = next.RaceDate.AddDays(1);
        next.CapturedAt = next.CapturedAt.AddDays(1);
        next.RaceResults[0].raceDate = next.RaceDate;
        await store.SaveAsync(next);

        await using var connection = new SqlConnection(_connectionString);
        Assert.AreEqual(2, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.Meeting"));
        Assert.AreEqual(2, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.ImportSnapshot"));
        Assert.AreEqual(2, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.Race"));
        Assert.AreEqual(2, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.RaceRunner"));
        Assert.AreEqual(1, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.Horse"));
        Assert.AreEqual(1, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.Jockey"));
        Assert.AreEqual(1, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.Trainer"));
        Assert.AreEqual(3, fixtures.Fetches);
        Assert.AreEqual(2, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.HorseHistory"));
        Assert.AreEqual(2, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.JockeyHistory"));
        Assert.AreEqual(3, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.TrainerHistory"));
        var restarted = new SqlSnapshotStore(new DBDataService(_connectionString), new ProfileService(fixtures));
        var runs = await restarted.ListAsync();
        Assert.AreEqual(2, runs.Count);
        var loaded = await restarted.LoadAsync(runs[0].Id);
        Assert.IsNotNull(loaded);
        Assert.AreEqual("ALPHA", loaded.RaceResults.Single().entries.Single().horseName);
        var runner = await connection.QuerySingleAsync<DatabaseRunner>("""
            SELECT RaceNo, HorseNo, HorseId, JockeyId, TrainerId, CardJson, ResultJson
            FROM racing.RaceRunner WHERE RaceDate='20250105'
            """);
        Assert.AreEqual("H1", runner.HorseId);
        Assert.AreEqual("J1", runner.JockeyId);
        Assert.AreEqual("T1", runner.TrainerId);
        Assert.IsNotNull(runner.ResultJson);
    }

    [TestMethod]
    public async Task ExplicitProfileRefreshUpdatesKeysAndFailedDatasetsRetainPreviouslySavedHistory()
    {
        var profiles = new SqlEntityProfileStore(_database);
        var calls = 0;
        Task<HorseProfile> Fetch()
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult(HorseProfile(70));
        }
        await Task.WhenAll(
            profiles.GetOrFetchAsync(RacingEntityKind.Horse, "H1", Fetch, false, default),
            profiles.GetOrFetchAsync(RacingEntityKind.Horse, "H1", Fetch, false, default));
        Assert.AreEqual(1, calls);
        await profiles.GetOrFetchAsync(RacingEntityKind.Horse, "H1",
            () => Task.FromResult(HorseProfile(80)), true, default);
        var partial = HorseProfile(0) with
        {
            RatingRecords = Array.Empty<HorseRatingRecord>(),
            MissingData = new[] { "rating records: temporarily unavailable" }
        };
        var saved = await profiles.GetOrFetchAsync(RacingEntityKind.Horse, "H1",
            () => Task.FromResult(partial), true, default);
        Assert.AreEqual(80, saved.RatingRecords.Single().rating);
        await using var connection = new SqlConnection(_connectionString);
        Assert.AreEqual(2, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.HorseHistory"));
        var json = await connection.QuerySingleAsync<string>(
            "SELECT Payload FROM racing.HorseHistory WHERE Dataset='rating'");
        Assert.AreEqual(80, JsonSerializer.Deserialize<HorseRatingRecord>(json,
            JsonSnapshotStore.JsonOptions)!.rating);
        Assert.AreEqual(1, saved.MissingData.Count);
        await profiles.GetOrFetchAsync(RacingEntityKind.Horse, "H1", Fetch, false, default,
            new ProfileImportContext(DateTime.Today, DateTimeOffset.UtcNow));
        Assert.AreEqual(2, calls, "A new same-day meeting must refresh a profile captured before that import.");
    }

    [TestMethod]
    public async Task InvalidRunnerRollsBackMeetingSnapshotRaceAndEntityWritesTogether()
    {
        var snapshot = new DatabaseSnapshot("invalid-import", new DateTime(2025, 1, 5), "ST",
            DateTimeOffset.UtcNow, "Partial", 1, 1, 1, 0, 0, "{}");
        await Assert.ThrowsAsync<SqlException>(() => _database.SaveMeetingAsync(snapshot,
            new[] { new DatabaseEntity(RacingEntityKind.Horse, "H1", "ALPHA") },
            new[] { new DatabaseRace(1, null, "{}") },
            new[] { new DatabaseRunner(1, 1, "H1", "NONEXISTENT", null, null, "{}") }));
        await using var connection = new SqlConnection(_connectionString);
        foreach (var table in new[] { "Meeting", "ImportSnapshot", "Race", "RaceRunner", "Horse" })
            Assert.AreEqual(0, await connection.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM racing.{table}"), table);
    }

    [TestMethod]
    public async Task QuarantineRetainsOriginalPayloadWithoutCreatingCanonicalRaceOrEntityRows()
    {
        const string original = "{\"cards\":[{\"raceNo\":1}],\"untrustedResults\":[\"wrong meeting\"]}";
        await _database.QuarantineSnapshotAsync("legacy.json", "Result/card mismatch", original);
        await _database.QuarantineSnapshotAsync("legacy.json", "Result/card mismatch", original);
        await using var connection = new SqlConnection(_connectionString);
        Assert.AreEqual(1, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.QuarantinedSnapshot"));
        Assert.AreEqual(original, await connection.QuerySingleAsync<string>("SELECT Payload FROM racing.QuarantinedSnapshot"));
        Assert.AreEqual(0, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.Meeting"));
        Assert.AreEqual(0, await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM racing.Horse"));
    }

    private static MeetingSnapshot Snapshot() => new()
    {
        RaceDate = new DateTime(2025, 1, 5), RaceCourse = "ST",
        CapturedAt = new DateTimeOffset(2025, 1, 6, 0, 0, 0, TimeSpan.Zero),
        RaceResults = new()
        {
            new()
            {
                raceNo = 1, raceDate = new DateTime(2025, 1, 5), raceCourse = "ST",
                entries = new()
                {
                    new()
                    {
                        horseNo = 1, horseId = "H1", horseName = "ALPHA", jockeyId = "J1",
                        jockey = "Test Jockey", trainerId = "T1", trainer = "Test Trainer", placing = 1
                    }
                }
            }
        }
    };

    private static HorseProfile HorseProfile(int rating) => new(
        new Horse { id = "H1", name = "ALPHA" },
        new[] { new HorseRatingRecord { raceDate = new DateTime(2025, 1, 5), raceCourse = "ST", rating = rating } },
        Array.Empty<HorsePerformanceRecord>(), Array.Empty<HorseTrackworkRecord>(),
        Array.Empty<HorseVeterinaryRecord>(), Array.Empty<HorseMovementRecord>(), Array.Empty<string>());

    private sealed class FixtureProfiles(SqlEntityProfileStore store) : IEntityProfileStore
    {
        private int _fetches;
        public int Fetches => _fetches;
        public Task<T?> LoadAsync<T>(RacingEntityKind kind, string id, CancellationToken token = default)
            where T : class => store.LoadAsync<T>(kind, id, token);

        public Task<T> GetOrFetchAsync<T>(RacingEntityKind kind, string id, Func<Task<T>> fetch,
            bool refresh, CancellationToken cancellationToken, ProfileImportContext? context = null) where T : class =>
            store.GetOrFetchAsync(kind, id, () =>
            {
                Interlocked.Increment(ref _fetches);
                object fixture = kind switch
                {
                    RacingEntityKind.Horse => HorseProfile(70),
                    RacingEntityKind.Jockey => new JockeyProfileData(
                        new JockeyProfile { jockeyId = id, jockeyName = "Test Jockey" }, null,
                        new[] { new RidingRecord { raceURL = RaceUrl, horse = "ALPHA" } }, Array.Empty<string>()),
                    RacingEntityKind.Trainer => new TrainerProfileData(
                        new TrainerProfile { trainerId = id, trainerName = "Test Trainer" }, null,
                        new[]
                        {
                            new RunnerRecord { raceURL = RaceUrl, horse = "ALPHA" },
                            new RunnerRecord { raceURL = RaceUrl, horse = "BETA" }
                        }, Array.Empty<string>()),
                    _ => throw new InvalidOperationException()
                };
                return fixture is T profile ? Task.FromResult(profile)
                    : throw new InvalidOperationException("Unexpected fixture profile type.");
            }, refresh, cancellationToken, context);
    }
}
