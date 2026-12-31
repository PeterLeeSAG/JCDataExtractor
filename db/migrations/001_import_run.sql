/* =====================================================================
   001 - ImportRun: one row per import run (metadata + snapshot JSON).
   This is the table SqlSnapshotStore (Phase 4) reads/writes; the app
   also creates it automatically. Normalized tables in 002/003 are
   populated from SnapshotJson by a future ETL step; ImportRun stays the
   audit/source-of-truth record for every run.
   ===================================================================== */
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.ImportRun', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ImportRun
    (
        Id           NVARCHAR(64)  NOT NULL PRIMARY KEY,
        RaceDate     DATE          NOT NULL,
        RaceCourse   NVARCHAR(8)   NOT NULL,   -- ST | HV
        CapturedAt   DATETIME2     NOT NULL,   -- UTC
        Status       NVARCHAR(16)  NOT NULL,   -- Complete | Partial | Failed
        RaceCount    INT           NOT NULL,
        EntryCount   INT           NOT NULL,
        ResultCount  INT           NOT NULL,
        OddsCount    INT           NOT NULL,
        MissingCount INT           NOT NULL,
        SnapshotJson NVARCHAR(MAX) NOT NULL,
        CONSTRAINT CK_ImportRun_RaceCourse CHECK (RaceCourse IN (N'ST', N'HV')),
        CONSTRAINT CK_ImportRun_Status
            CHECK (Status IN (N'Complete', N'Partial', N'Failed'))
    );
    CREATE INDEX IX_ImportRun_RaceDate
        ON dbo.ImportRun (RaceDate DESC, CapturedAt DESC);
END
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaMigration WHERE Version = 1)
    INSERT INTO dbo.SchemaMigration (Version, Name)
    VALUES (1, N'001_import_run');
GO
