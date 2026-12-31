-- JCDataExtractor Phase 4: import-run store (Dapper/SQL Server).
-- The app also creates this table automatically on first use; this script
-- is for creating it ahead of time or reviewing the schema.
-- One row per import run: metadata columns for listing/filtering, plus the
-- full snapshot JSON (same shape the console writes) for detail/analysis.
IF OBJECT_ID(N'dbo.ImportRun', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ImportRun
    (
        Id           NVARCHAR(64)  NOT NULL PRIMARY KEY,
        RaceDate     DATE          NOT NULL,
        RaceCourse   NVARCHAR(8)   NOT NULL,
        CapturedAt   DATETIME2     NOT NULL,  -- UTC
        Status       NVARCHAR(16)  NOT NULL,  -- Complete | Partial | Failed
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
