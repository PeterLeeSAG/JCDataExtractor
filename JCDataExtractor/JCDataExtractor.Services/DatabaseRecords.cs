namespace JCDataExtractor.Services;

public enum RacingEntityKind { Horse, Jockey, Trainer }

public record DatabaseEntity(RacingEntityKind Kind, string Id, string Name);
public record DatabaseHistoryRecord(string Dataset, string RecordKey, string Json);
public record DatabaseProfile(string Json, DateTimeOffset CapturedAt);
public record DatabaseRace(int RaceNo, string? CardJson, string? ResultJson);
public record DatabaseRunner(
    int RaceNo, int HorseNo, string? HorseId, string? JockeyId, string? TrainerId,
    string? CardJson, string? ResultJson);
public record DatabaseSnapshot(
    string Id, DateTime RaceDate, string RaceCourse, DateTimeOffset CapturedAt, string Status,
    int RaceCount, int EntryCount, int ResultCount, int OddsCount, int MissingCount, string Json);
public record DatabaseSnapshotSummary(
    string Id, DateTime RaceDate, string RaceCourse, DateTimeOffset CapturedAt, string Status,
    int RaceCount, int EntryCount, int ResultCount, int OddsCount, int MissingCount);
