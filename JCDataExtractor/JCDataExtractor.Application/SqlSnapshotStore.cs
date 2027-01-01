using System.Text.Json;
using JCDataExtractor.Services;

namespace JCDataExtractor.Application;

public sealed class SqlSnapshotStore(DBDataService database, ProfileService profiles,
    IProgress<ImportProgress>? progress = null) : ISnapshotStore
{
    private string? _currentEntity;
    public string? CurrentEntity => Volatile.Read(ref _currentEntity);

    public async Task<string> SaveAsync(MeetingSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        if (snapshot.Status == "Failed")
            throw new InvalidOperationException("A meeting without cards or results cannot be imported.");
        if (SnapshotValidator.Validate(snapshot).Any(issue => issue.Rule == "Result horse not in entries"))
            throw new InvalidDataException("Result runners do not match the meeting race cards; import rejected.");
        var (entities, races, runners) = Project(snapshot);
        var context = new ProfileImportContext(snapshot.RaceDate, snapshot.CapturedAt);
        try
        {
            foreach (var entity in entities)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Volatile.Write(ref _currentEntity, $"Importing saved/new {entity.Kind} history: {entity.Id}");
                IReadOnlyList<string> missing = entity.Kind switch
                {
                    RacingEntityKind.Horse => (await profiles.GetHorseProfileAsync(
                        entity.Id, cancellationToken: cancellationToken, context: context)).MissingData,
                    RacingEntityKind.Jockey => (await profiles.GetJockeyProfileAsync(
                        entity.Id, cancellationToken: cancellationToken, context: context)).MissingData,
                    RacingEntityKind.Trainer => (await profiles.GetTrainerProfileAsync(
                        entity.Id, cancellationToken: cancellationToken, context: context)).MissingData,
                    _ => throw new InvalidOperationException("Unsupported entity kind.")
                };
                foreach (var detail in missing)
                {
                    var message = $"{entity.Kind} {entity.Id} history: {detail}";
                    if (!snapshot.MissingData.Contains(message))
                        snapshot.MissingData.Add(message);
                }
                progress?.Report(new ImportProgress($"{entity.Kind} {entity.Id} history", missing.Count == 0,
                    missing.Count > 0 ? $"{missing.Count} datasets unavailable" : null));
            }
            var id = $"hkjc-{snapshot.RaceDate:yyyyMMdd}-{snapshot.RaceCourse}-{snapshot.CapturedAt.UtcDateTime:yyyyMMddHHmmssfffffff}";
            await database.SaveMeetingAsync(new DatabaseSnapshot(
                id, snapshot.RaceDate.Date, snapshot.RaceCourse, snapshot.CapturedAt, snapshot.Status,
                races.Count, runners.Count, snapshot.RaceResults.Count, snapshot.RaceOdds.Count,
                snapshot.MissingData.Count, JsonSerializer.Serialize(snapshot, JsonSnapshotStore.JsonOptions)),
                entities, races, runners, cancellationToken);
            return id;
        }
        finally { Volatile.Write(ref _currentEntity, null); }
    }

    public async Task<IReadOnlyList<ImportRunSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        (await database.ListSnapshotsAsync(cancellationToken)).Select(run => new ImportRunSummary(
            run.Id, run.RaceDate, run.RaceCourse, run.CapturedAt, run.Status, run.RaceCount,
            run.EntryCount, run.ResultCount, run.OddsCount, run.MissingCount)).ToList();

    public async Task<MeetingSnapshot?> LoadAsync(string id, CancellationToken cancellationToken = default)
    {
        var json = await database.LoadSnapshotAsync(id, cancellationToken);
        return json == null ? null : JsonSerializer.Deserialize<MeetingSnapshot>(json, JsonSnapshotStore.JsonOptions)
            ?? throw new InvalidDataException($"Invalid stored meeting snapshot: {id}.");
    }

    public static (IReadOnlyList<DatabaseEntity> Entities, IReadOnlyList<DatabaseRace> Races,
        IReadOnlyList<DatabaseRunner> Runners) Project(MeetingSnapshot snapshot)
    {
        if (snapshot.RaceCourse is not ("ST" or "HV"))
            throw new ArgumentException("Meeting location must be ST or HV.", nameof(snapshot));
        var entities = new Dictionary<(RacingEntityKind, string), DatabaseEntity>();
        var races = new List<DatabaseRace>();
        var runners = new List<DatabaseRunner>();
        string? Entity(RacingEntityKind kind, string? id, string? name)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            id = id.Trim();
            entities[(kind, id)] = new DatabaseEntity(kind, id, name ?? "");
            return id;
        }
        static string? Json<T>(T? value) where T : class =>
            value == null ? null : JsonSerializer.Serialize(value, JsonSnapshotStore.JsonOptions);

        foreach (var number in snapshot.RaceNumbers)
        {
            var card = snapshot.Cards.SingleOrDefault(card => card.raceNo == number);
            var result = snapshot.RaceResults.SingleOrDefault(result => result.raceNo == number);
            if ((card != null && (card.raceDate.Date != snapshot.RaceDate.Date || card.raceCourse != snapshot.RaceCourse)) ||
                (result != null && (result.raceDate.Date != snapshot.RaceDate.Date || result.raceCourse != snapshot.RaceCourse)))
                throw new InvalidDataException($"Race {number} does not match the meeting date/location.");
            races.Add(new DatabaseRace(number, Json(card), Json(result)));
            foreach (var standby in card?.StandbyRaceCardEntries ?? new())
            {
                Entity(RacingEntityKind.Horse, standby.horseId, standby.horseName);
                Entity(RacingEntityKind.Jockey, standby.jockeyId, standby.jockey);
                Entity(RacingEntityKind.Trainer, standby.trainerId, standby.trainer);
            }
            foreach (var horseNo in (card?.RaceCardEntries.Select(entry => entry.horseNo) ?? Enumerable.Empty<int>())
                         .Concat(result?.entries.Select(entry => entry.horseNo) ?? Enumerable.Empty<int>()).Distinct())
            {
                var entry = card?.RaceCardEntries.SingleOrDefault(entry => entry.horseNo == horseNo);
                var placing = result?.entries.SingleOrDefault(entry => entry.horseNo == horseNo);
                static string Prefer(string? result, string? card) =>
                    string.IsNullOrWhiteSpace(result) ? card ?? "" : result;
                var horse = Entity(RacingEntityKind.Horse,
                    Prefer(placing?.horseId, entry?.horseId), Prefer(placing?.horseName, entry?.horseName));
                var jockey = Entity(RacingEntityKind.Jockey,
                    Prefer(placing?.jockeyId, entry?.jockeyId), Prefer(placing?.jockey, entry?.jockey));
                var trainer = Entity(RacingEntityKind.Trainer,
                    Prefer(placing?.trainerId, entry?.trainerId), Prefer(placing?.trainer, entry?.trainer));
                if (horse == null || jockey == null || trainer == null)
                {
                    var warning = $"Race {number} runner {horseNo}: missing entity IDs; available runner data retained, unidentified profiles cannot be imported.";
                    if (!snapshot.MissingData.Contains(warning)) snapshot.MissingData.Add(warning);
                }
                runners.Add(new DatabaseRunner(number, horseNo, horse, jockey, trainer, Json(entry), Json(placing)));
            }
        }
        return (entities.Values.OrderBy(entity => entity.Kind).ThenBy(entity => entity.Id).ToList(), races, runners);
    }
}
