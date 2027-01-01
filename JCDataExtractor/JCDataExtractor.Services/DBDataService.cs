using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace JCDataExtractor.Services;

public sealed class DBDataService(string connectionString)
{
    private const string WriteLock = """
        DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource = 'JCDataExtractor:write',
            @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
        IF @result < 0 THROW 51000, 'Could not acquire racing write lock.', 1;
        """;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        using var resource = typeof(DBDataService).Assembly
            .GetManifestResourceStream("JCDataExtractor.DatabaseSchema.sql")
            ?? throw new InvalidOperationException("The embedded database schema is missing.");
        using var reader = new StreamReader(resource);
        await connection.ExecuteAsync(new CommandDefinition(
            await reader.ReadToEndAsync(cancellationToken), cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<DatabaseSnapshotSummary>> ListSnapshotsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        return (await connection.QueryAsync<DatabaseSnapshotSummary>(new CommandDefinition("""
            SELECT Id, RaceDate, RaceCourse, CapturedAt, Status, RaceCount, EntryCount,
                ResultCount, OddsCount, MissingCount
            FROM racing.ImportSnapshot ORDER BY RaceDate DESC, CapturedAt DESC
            """, cancellationToken: cancellationToken))).ToList();
    }

    public async Task<string?> LoadSnapshotAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<string>(new CommandDefinition(
            "SELECT Payload FROM racing.ImportSnapshot WHERE Id = @id",
            new { id }, cancellationToken: cancellationToken));
    }

    public async Task QuarantineSnapshotAsync(string sourceFile, string reason, string json,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition("""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE racing.QuarantinedSnapshot WITH (UPDLOCK, SERIALIZABLE)
                SET Reason=@reason, Payload=@json WHERE SourceFile=@sourceFile;
            IF @@ROWCOUNT=0 INSERT racing.QuarantinedSnapshot (SourceFile, Reason, Payload)
                VALUES (@sourceFile, @reason, @json);
            COMMIT TRANSACTION;
            """, new { sourceFile, reason, json }, cancellationToken: cancellationToken));
    }

    public async Task SaveMeetingAsync(DatabaseSnapshot snapshot,
        IReadOnlyList<DatabaseEntity> entities, IReadOnlyList<DatabaseRace> races,
        IReadOnlyList<DatabaseRunner> runners, CancellationToken cancellationToken = default)
    {
        snapshot = snapshot with { RaceDate = snapshot.RaceDate.Date };
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(WriteLock, transaction: transaction,
            cancellationToken: cancellationToken));
        var current = await connection.QuerySingleOrDefaultAsync<DateTimeOffset?>(new CommandDefinition(
            "SELECT CapturedAt FROM racing.Meeting WHERE RaceDate=@RaceDate AND RaceCourse=@RaceCourse",
            snapshot, transaction, cancellationToken: cancellationToken));
        await connection.ExecuteAsync(new CommandDefinition("""
            IF NOT EXISTS (SELECT 1 FROM racing.Meeting WHERE RaceDate=@RaceDate AND RaceCourse=@RaceCourse)
                INSERT racing.Meeting (RaceDate, RaceCourse, CapturedAt) VALUES (@RaceDate, @RaceCourse, @CapturedAt);
            IF NOT EXISTS (SELECT 1 FROM racing.ImportSnapshot WHERE Id=@Id)
                INSERT racing.ImportSnapshot (Id, RaceDate, RaceCourse, CapturedAt, Status, RaceCount,
                    EntryCount, ResultCount, OddsCount, MissingCount, Payload)
                VALUES (@Id, @RaceDate, @RaceCourse, @CapturedAt, @Status, @RaceCount,
                    @EntryCount, @ResultCount, @OddsCount, @MissingCount, @Json);
            """, snapshot, transaction, cancellationToken: cancellationToken));

        if (current == null || snapshot.CapturedAt >= current)
        {
            foreach (var entity in entities.OrderBy(entity => entity.Kind).ThenBy(entity => entity.Id))
            {
                await UpsertEntityAsync(connection, transaction, entity, cancellationToken);
            }
            foreach (var race in races)
            {
                await connection.ExecuteAsync(new CommandDefinition("""
                    UPDATE racing.Race SET CardJson=COALESCE(@CardJson, CardJson),
                        ResultJson=COALESCE(@ResultJson, ResultJson)
                    WHERE RaceDate=@RaceDate AND RaceCourse=@RaceCourse AND RaceNo=@RaceNo;
                    IF @@ROWCOUNT=0 INSERT racing.Race (RaceDate, RaceCourse, RaceNo, CardJson, ResultJson)
                        VALUES (@RaceDate, @RaceCourse, @RaceNo, @CardJson, @ResultJson);
                    """, new { snapshot.RaceDate, snapshot.RaceCourse, race.RaceNo, race.CardJson, race.ResultJson },
                    transaction, cancellationToken: cancellationToken));
            }
            foreach (var runner in runners)
            {
                await connection.ExecuteAsync(new CommandDefinition("""
                    UPDATE racing.RaceRunner SET HorseId=COALESCE(@HorseId, HorseId),
                        JockeyId=COALESCE(@JockeyId, JockeyId), TrainerId=COALESCE(@TrainerId, TrainerId),
                        CardJson=COALESCE(@CardJson, CardJson), ResultJson=COALESCE(@ResultJson, ResultJson)
                    WHERE RaceDate=@RaceDate AND RaceCourse=@RaceCourse AND RaceNo=@RaceNo AND HorseNo=@HorseNo;
                    IF @@ROWCOUNT=0 INSERT racing.RaceRunner
                        (RaceDate, RaceCourse, RaceNo, HorseNo, HorseId, JockeyId, TrainerId, CardJson, ResultJson)
                        VALUES (@RaceDate, @RaceCourse, @RaceNo, @HorseNo, @HorseId, @JockeyId,
                            @TrainerId, @CardJson, @ResultJson);
                    """, new
                    {
                        snapshot.RaceDate, snapshot.RaceCourse, runner.RaceNo, runner.HorseNo,
                        runner.HorseId, runner.JockeyId, runner.TrainerId, runner.CardJson, runner.ResultJson
                    }, transaction, cancellationToken: cancellationToken));
            }
            await connection.ExecuteAsync(new CommandDefinition("""
                UPDATE racing.Meeting SET CapturedAt=@CapturedAt
                WHERE RaceDate=@RaceDate AND RaceCourse=@RaceCourse
                """, snapshot, transaction, cancellationToken: cancellationToken));
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<T> WithEntityLockAsync<T>(RacingEntityKind kind, string id,
        Func<Task<T>> action, CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(cancellationToken);
        var resource = $"JCDataExtractor:profile:{kind}:{id}";
        await connection.ExecuteAsync(new CommandDefinition("""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource=@resource,
                @LockMode='Exclusive', @LockOwner='Session', @LockTimeout=30000;
            IF @result < 0 THROW 51000, 'Could not acquire entity profile lock.', 1;
            """, new { resource }, cancellationToken: cancellationToken));
        try { return await action(); }
        finally
        {
            await connection.ExecuteAsync(new CommandDefinition("""
                EXEC sys.sp_releaseapplock @Resource=@resource, @LockOwner='Session'
                """, new { resource }));
        }
    }

    public async Task<DatabaseProfile?> LoadProfileAsync(RacingEntityKind kind, string id,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<DatabaseProfile>(new CommandDefinition(
            $"SELECT ProfileJson AS Json, ProfileCapturedAt AS CapturedAt FROM racing.{Table(kind)} WHERE Id=@id AND ProfileJson IS NOT NULL",
            new { id }, cancellationToken: cancellationToken));
    }

    public async Task SaveProfileAsync(DatabaseEntity entity, string json,
        IReadOnlyList<DatabaseHistoryRecord> history, CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(WriteLock, transaction: transaction,
            cancellationToken: cancellationToken));
        await UpsertEntityAsync(connection, transaction, entity, cancellationToken);
        var table = Table(entity.Kind);
        await connection.ExecuteAsync(new CommandDefinition($"""
            UPDATE racing.{table} SET ProfileJson=@json, ProfileCapturedAt=SYSUTCDATETIME() WHERE Id=@Id
            """, new { entity.Id, json }, transaction, cancellationToken: cancellationToken));
        foreach (var row in history)
        {
            await connection.ExecuteAsync(new CommandDefinition($"""
                UPDATE racing.{table}History SET Payload=@Json
                WHERE EntityId=@Id AND Dataset=@Dataset AND RecordKey=@RecordKey;
                IF @@ROWCOUNT=0 INSERT racing.{table}History (EntityId, Dataset, RecordKey, Payload)
                    VALUES (@Id, @Dataset, @RecordKey, @Json);
                """, new { entity.Id, row.Dataset, row.RecordKey, row.Json },
                transaction, cancellationToken: cancellationToken));
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private static Task UpsertEntityAsync(SqlConnection connection, IDbTransaction transaction,
        DatabaseEntity entity, CancellationToken cancellationToken) =>
        connection.ExecuteAsync(new CommandDefinition($"""
            UPDATE racing.{Table(entity.Kind)} SET Name=CASE WHEN @Name<>'' THEN @Name ELSE Name END WHERE Id=@Id;
            IF @@ROWCOUNT=0 INSERT racing.{Table(entity.Kind)} (Id, Name) VALUES (@Id, @Name);
            """, entity, transaction, cancellationToken: cancellationToken));

    private static string Table(RacingEntityKind kind) => kind switch
    {
        RacingEntityKind.Horse => "Horse",
        RacingEntityKind.Jockey => "Jockey",
        RacingEntityKind.Trainer => "Trainer",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
