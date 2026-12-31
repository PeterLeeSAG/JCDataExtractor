using System.Text.Json;
using Dapper;
using JCDataExtractor.Application;
using Microsoft.Data.SqlClient;

namespace JCDataExtractor.Data
{
    /// <summary>
    /// Dapper/SQL Server snapshot store. One row per import run: queryable
    /// metadata columns plus the full snapshot JSON (same shape the console
    /// and file store write), so every screen works unchanged. Normalized
    /// Meeting/Race/Entry tables can be added later from the same JSON.
    /// The table is created if missing; see CreateImportRunTable.sql.
    /// </summary>
    public class SqlSnapshotStore : ISnapshotStore
    {
        private readonly string _connectionString;
        private bool _initialized;

        public SqlSnapshotStore(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new ArgumentException(
                    "A SQL Server connection string is required.", nameof(connectionString));
            }

            _connectionString = connectionString;
        }

        private async Task<SqlConnection> OpenAsync(CancellationToken cancellationToken)
        {
            var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);
            if (!_initialized)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    CreateTableSql, cancellationToken: cancellationToken));
                _initialized = true;
            }

            return connection;
        }

        public async Task<string> SaveAsync(
            MeetingSnapshot snapshot, CancellationToken cancellationToken = default)
        {
            var id = $"hkjc-{snapshot.RaceDate:yyyyMMdd}-{snapshot.RaceCourse}" +
                     $"-{snapshot.CapturedAt:yyyyMMddHHmmss}";
            await using var connection = await OpenAsync(cancellationToken);
            await connection.ExecuteAsync(new CommandDefinition(
                """
                MERGE dbo.ImportRun AS target
                USING (SELECT @Id AS Id) AS source ON target.Id = source.Id
                WHEN MATCHED THEN UPDATE SET
                    RaceDate = @RaceDate, RaceCourse = @RaceCourse,
                    CapturedAt = @CapturedAt, Status = @Status,
                    RaceCount = @RaceCount, EntryCount = @EntryCount,
                    ResultCount = @ResultCount, OddsCount = @OddsCount,
                    MissingCount = @MissingCount, SnapshotJson = @SnapshotJson
                WHEN NOT MATCHED THEN INSERT
                    (Id, RaceDate, RaceCourse, CapturedAt, Status, RaceCount,
                     EntryCount, ResultCount, OddsCount, MissingCount, SnapshotJson)
                    VALUES (@Id, @RaceDate, @RaceCourse, @CapturedAt, @Status,
                            @RaceCount, @EntryCount, @ResultCount, @OddsCount,
                            @MissingCount, @SnapshotJson);
                """,
                new
                {
                    Id = id,
                    snapshot.RaceDate,
                    snapshot.RaceCourse,
                    CapturedAt = snapshot.CapturedAt.UtcDateTime,
                    snapshot.Status,
                    RaceCount = snapshot.Cards.Count,
                    EntryCount = snapshot.Cards.Sum(c => c.RaceCardEntries?.Count ?? 0),
                    ResultCount = snapshot.RaceResults.Count,
                    OddsCount = snapshot.RaceOdds.Count,
                    MissingCount = snapshot.MissingData.Count,
                    SnapshotJson = JsonSerializer.Serialize(
                        snapshot, JsonSnapshotStore.JsonOptions)
                },
                cancellationToken: cancellationToken));
            return id;
        }

        public async Task<IReadOnlyList<ImportRunSummary>> ListAsync(
            CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenAsync(cancellationToken);
            var rows = await connection.QueryAsync<ImportRunRow>(new CommandDefinition(
                """
                SELECT Id, RaceDate, RaceCourse, CapturedAt, Status, RaceCount,
                       EntryCount, ResultCount, OddsCount, MissingCount
                FROM dbo.ImportRun
                ORDER BY RaceDate DESC, CapturedAt DESC;
                """,
                cancellationToken: cancellationToken));
            return rows.Select(row => new ImportRunSummary(
                row.Id, row.RaceDate, row.RaceCourse,
                new DateTimeOffset(DateTime.SpecifyKind(row.CapturedAt, DateTimeKind.Utc)),
                row.Status, row.RaceCount, row.EntryCount, row.ResultCount,
                row.OddsCount, row.MissingCount)).ToList();
        }

        public async Task<MeetingSnapshot?> LoadAsync(
            string id, CancellationToken cancellationToken = default)
        {
            await using var connection = await OpenAsync(cancellationToken);
            var json = await connection.QuerySingleOrDefaultAsync<string>(
                new CommandDefinition(
                    "SELECT SnapshotJson FROM dbo.ImportRun WHERE Id = @Id;",
                    new { Id = id },
                    cancellationToken: cancellationToken));
            return json == null
                ? null
                : JsonSerializer.Deserialize<MeetingSnapshot>(
                    json, JsonSnapshotStore.JsonOptions);
        }

        private sealed class ImportRunRow
        {
            public string Id { get; set; } = string.Empty;
            public DateTime RaceDate { get; set; }
            public string RaceCourse { get; set; } = string.Empty;
            public DateTime CapturedAt { get; set; }
            public string Status { get; set; } = string.Empty;
            public int RaceCount { get; set; }
            public int EntryCount { get; set; }
            public int ResultCount { get; set; }
            public int OddsCount { get; set; }
            public int MissingCount { get; set; }
        }

        internal const string CreateTableSql = """
            IF OBJECT_ID(N'dbo.ImportRun', N'U') IS NULL
            BEGIN
                CREATE TABLE dbo.ImportRun
                (
                    Id           NVARCHAR(64)  NOT NULL PRIMARY KEY,
                    RaceDate     DATE          NOT NULL,
                    RaceCourse   NVARCHAR(8)   NOT NULL,
                    CapturedAt   DATETIME2     NOT NULL,
                    Status       NVARCHAR(16)  NOT NULL,
                    RaceCount    INT           NOT NULL,
                    EntryCount   INT           NOT NULL,
                    ResultCount  INT           NOT NULL,
                    OddsCount    INT           NOT NULL,
                    MissingCount INT           NOT NULL,
                    SnapshotJson NVARCHAR(MAX) NOT NULL
                );
                CREATE INDEX IX_ImportRun_RaceDate
                    ON dbo.ImportRun (RaceDate DESC, CapturedAt DESC);
            END
            """;
    }
}
