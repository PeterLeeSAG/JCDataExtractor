using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using JCDataExtractor.Models;
using JCDataExtractor.Services;

namespace JCDataExtractor.Application;

public record ProfileImportContext(DateTime RaceDate, DateTimeOffset CapturedAt);

public interface IEntityProfileStore
{
    Task<T?> LoadAsync<T>(RacingEntityKind kind, string id, CancellationToken cancellationToken = default)
        where T : class;
    Task<T> GetOrFetchAsync<T>(RacingEntityKind kind, string id, Func<Task<T>> fetch,
        bool refresh, CancellationToken cancellationToken, ProfileImportContext? context = null) where T : class;
}

public sealed class SqlEntityProfileStore(DBDataService database) : IEntityProfileStore
{
    public async Task<T?> LoadAsync<T>(RacingEntityKind kind, string id, CancellationToken cancellationToken = default)
        where T : class
    {
        var stored = await database.LoadProfileAsync(kind, id, cancellationToken);
        return stored == null ? null : JsonSerializer.Deserialize<T>(stored.Json, JsonSnapshotStore.JsonOptions)
            ?? throw new InvalidDataException($"Invalid stored {kind} profile: {id}.");
    }

    public Task<T> GetOrFetchAsync<T>(RacingEntityKind kind, string id, Func<Task<T>> fetch,
        bool refresh, CancellationToken cancellationToken, ProfileImportContext? context = null) where T : class =>
        database.WithEntityLockAsync(kind, id, async () =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            var stored = await database.LoadProfileAsync(kind, id, cancellationToken);
            var previous = stored == null ? null : JsonSerializer.Deserialize<T>(stored.Json, JsonSnapshotStore.JsonOptions)
                ?? throw new InvalidDataException($"Invalid stored {kind} profile: {id}.");
            var fresh = stored != null && (context == null ||
                context.RaceDate.Date < stored.CapturedAt.ToLocalTime().Date ||
                (context.RaceDate.Date == stored.CapturedAt.ToLocalTime().Date && stored.CapturedAt >= context.CapturedAt));
            if (!refresh && previous != null && fresh)
            {
                return previous;
            }
            var fetched = await fetch();
            var profile = previous == null ? fetched : Merge(previous, fetched);
            var name = profile switch
            {
                HorseProfile horse => horse.Record?.name ?? "",
                JockeyProfileData jockey => jockey.Profile?.jockeyName ?? "",
                TrainerProfileData trainer => trainer.Profile?.trainerName ?? "",
                _ => throw new InvalidOperationException("Unsupported entity profile type.")
            };
            await database.SaveProfileAsync(new DatabaseEntity(kind, id, name),
                JsonSerializer.Serialize(profile, JsonSnapshotStore.JsonOptions),
                ProfileHistoryRecords.Create(profile), cancellationToken);
            return profile;
        }, cancellationToken);

    private static T Merge<T>(T previous, T fetched) where T : class
    {
        static bool Failed(IReadOnlyList<string> missing, string dataset) =>
            missing.Any(item => item.StartsWith(dataset + ":", StringComparison.Ordinal));

        object merged = (previous, fetched) switch
        {
            (HorseProfile old, HorseProfile current) => current with
            {
                Record = current.Record ?? old.Record,
                RatingRecords = Failed(current.MissingData, "rating records") ? old.RatingRecords : current.RatingRecords,
                PerformanceRecords = Failed(current.MissingData, "performance records") ? old.PerformanceRecords : current.PerformanceRecords,
                TrackworkRecords = Failed(current.MissingData, "trackwork records") ? old.TrackworkRecords : current.TrackworkRecords,
                VeterinaryRecords = Failed(current.MissingData, "veterinary records") ? old.VeterinaryRecords : current.VeterinaryRecords,
                MovementRecords = Failed(current.MissingData, "movement records") ? old.MovementRecords : current.MovementRecords
            },
            (JockeyProfileData old, JockeyProfileData current) => current with
            {
                Profile = current.Profile ?? old.Profile,
                WinStatistics = current.WinStatistics ?? old.WinStatistics,
                RidingRecords = Failed(current.MissingData, "riding records") ? old.RidingRecords : current.RidingRecords,
                PreviousWinStatistics = current.PreviousWinStatistics ?? old.PreviousWinStatistics,
                PreviousRidingRecords = Failed(current.MissingData, "previous riding records")
                    ? old.PreviousRidingRecords : current.PreviousRidingRecords
            },
            (TrainerProfileData old, TrainerProfileData current) => current with
            {
                Profile = current.Profile ?? old.Profile,
                WinStatistics = current.WinStatistics ?? old.WinStatistics,
                RunnerRecords = Failed(current.MissingData, "runner records") ? old.RunnerRecords : current.RunnerRecords,
                PreviousWinStatistics = current.PreviousWinStatistics ?? old.PreviousWinStatistics,
                PreviousRunnerRecords = Failed(current.MissingData, "previous runner records")
                    ? old.PreviousRunnerRecords : current.PreviousRunnerRecords
            },
            _ => throw new InvalidOperationException("Unsupported entity profile type.")
        };
        return (T)merged;
    }
}

public static class ProfileHistoryRecords
{
    public static IReadOnlyList<DatabaseHistoryRecord> Create(object profile)
    {
        var records = new List<DatabaseHistoryRecord>();
        void Add<T>(string dataset, T value, object key)
        {
            var identity = JsonSerializer.Serialize(key, JsonSnapshotStore.JsonOptions);
            var recordKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
            records.Add(new DatabaseHistoryRecord(dataset, recordKey,
                JsonSerializer.Serialize(value, JsonSnapshotStore.JsonOptions)));
        }
        void HorseHistory(Horse horse)
        {
            foreach (var row in horse.horseFormRecords)
                Add("form", row, RaceKey(row.raceURL));
            foreach (var row in horse.ratingRecords)
                Add("rating", row, new { Date = row.raceDate.Date, row.raceCourse });
            foreach (var row in horse.performanceRecords)
                Add("performance", row, new { row.performanceCategory, row.surface, row.distance });
            foreach (var row in horse.trackworkRecords)
                Add("trackwork", row, new { Date = row.workDate, row.workType, row.raceCourse, row.track, row.workout });
            foreach (var row in horse.veterinaryRecords)
                Add("veterinary", row, new { Date = row.recordDate, row.details });
            foreach (var row in horse.movementRecords)
                Add("movement", row, new { row.arrivalDate, row.fromLocation, row.toLocation });
        }

        switch (profile)
        {
            case HorseProfile horse:
                if (horse.Record != null)
                {
                    Add("profile", horse.Record, "current");
                    HorseHistory(horse.Record);
                }
                HorseHistory(new Horse
                {
                    ratingRecords = horse.RatingRecords.ToList(),
                    performanceRecords = horse.PerformanceRecords.ToList(),
                    trackworkRecords = horse.TrackworkRecords.ToList(),
                    veterinaryRecords = horse.VeterinaryRecords.ToList(),
                    movementRecords = horse.MovementRecords.ToList()
                });
                break;
            case JockeyProfileData jockey:
                if (jockey.Profile != null) Add("profile", jockey.Profile, "current");
                if (jockey.WinStatistics != null)
                    Add("win-statistics", jockey.WinStatistics,
                        new { jockey.WinStatistics.season, jockey.WinStatistics.throughRaceDate });
                if (jockey.PreviousWinStatistics != null)
                    Add("win-statistics", jockey.PreviousWinStatistics,
                        new { jockey.PreviousWinStatistics.season, jockey.PreviousWinStatistics.throughRaceDate });
                foreach (var row in jockey.RidingRecords.Concat(jockey.PreviousRidingRecords))
                    Add("riding", row, new { Race = RaceKey(row.raceURL), Horse = row.horse.Trim().ToUpperInvariant() });
                break;
            case TrainerProfileData trainer:
                if (trainer.Profile != null) Add("profile", trainer.Profile, "current");
                if (trainer.WinStatistics != null)
                    Add("win-statistics", trainer.WinStatistics,
                        new { trainer.WinStatistics.season, trainer.WinStatistics.throughRaceDate });
                if (trainer.PreviousWinStatistics != null)
                    Add("win-statistics", trainer.PreviousWinStatistics,
                        new { trainer.PreviousWinStatistics.season, trainer.PreviousWinStatistics.throughRaceDate });
                foreach (var row in trainer.RunnerRecords.Concat(trainer.PreviousRunnerRecords))
                    Add("runner", row, new { Race = RaceKey(row.raceURL), Horse = row.horse.Trim().ToUpperInvariant() });
                break;
            default:
                throw new ArgumentException("Unsupported entity profile type.", nameof(profile));
        }
        return records.GroupBy(row => (row.Dataset, row.RecordKey)).Select(group => group.Last()).ToList();
    }

    private static string RaceKey(string url)
    {
        var race = new RaceInfo(url);
        if (race.date == default || race.course is not ("ST" or "HV") || race.raceNo is < 1 or > 12)
        {
            throw new InvalidDataException($"History record has no valid race identity: {url}");
        }
        return $"{race.date:yyyyMMdd}-{race.course}-{race.raceNo}";
    }
}
