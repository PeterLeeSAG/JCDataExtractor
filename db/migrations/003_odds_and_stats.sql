/* =====================================================================
   003 - Odds snapshots (append-only) and per-season statistics.
   Odds rows are never updated: each import capture adds rows, which is
   what makes odds-movement analysis possible in SQL later.
   ===================================================================== */
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'dbo.OddsSnapshot', N'U') IS NULL
CREATE TABLE dbo.OddsSnapshot
(
    RaceDate    DATE          NOT NULL,
    RaceCourse  NVARCHAR(8)   NOT NULL,
    RaceNo      INT           NOT NULL,
    PoolId      NVARCHAR(32)  NOT NULL,
    OddsType    NVARCHAR(32)  NOT NULL,  -- WIN, PLA, QIN, ...
    Combination NVARCHAR(100) NOT NULL,  -- horse no(s), e.g. '1' or '1,2'
    OddsValue   DECIMAL(10,2) NULL,
    HotFavourite BIT          NOT NULL CONSTRAINT DF_OddsSnapshot_Hot DEFAULT 0,
    BankerCombination NVARCHAR(100) NULL,
    BankerOddsValue   DECIMAL(10,2) NULL,
    PoolStatus  NVARCHAR(50)  NULL,
    LastUpdateTime NVARCHAR(32) NULL,
    CapturedAt  DATETIME2     NOT NULL,  -- UTC, from the import run
    ImportRunId NVARCHAR(64)  NOT NULL REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_OddsSnapshot PRIMARY KEY
        (RaceDate, RaceCourse, RaceNo, PoolId, Combination, CapturedAt),
    CONSTRAINT FK_OddsSnapshot_Race FOREIGN KEY (RaceDate, RaceCourse, RaceNo)
        REFERENCES dbo.Race (RaceDate, RaceCourse, RaceNo)
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'IX_OddsSnapshot_Movement'
                 AND object_id = OBJECT_ID(N'dbo.OddsSnapshot'))
    CREATE INDEX IX_OddsSnapshot_Movement
        ON dbo.OddsSnapshot (RaceDate, RaceCourse, RaceNo, OddsType, Combination, CapturedAt);
GO

/* ---------- Per-season person statistics ---------- */
IF OBJECT_ID(N'dbo.JockeySeasonStats', N'U') IS NULL
CREATE TABLE dbo.JockeySeasonStats
(
    JockeyId      NVARCHAR(32) NOT NULL REFERENCES dbo.Jockey (JockeyId),
    Season        NVARCHAR(16) NOT NULL,  -- e.g. 2026/27 or 'Current'
    Wins          INT NOT NULL CONSTRAINT DF_JSS_Wins DEFAULT 0,
    Seconds       INT NOT NULL CONSTRAINT DF_JSS_Seconds DEFAULT 0,
    Thirds        INT NOT NULL CONSTRAINT DF_JSS_Thirds DEFAULT 0,
    Fourths       INT NOT NULL CONSTRAINT DF_JSS_Fourths DEFAULT 0,
    TotalRides    INT NOT NULL CONSTRAINT DF_JSS_Rides DEFAULT 0,
    StakesWon     BIGINT NOT NULL CONSTRAINT DF_JSS_Stakes DEFAULT 0,
    WinPercent    DECIMAL(6,2) NULL,
    CapturedAt    DATETIME2 NOT NULL,
    ImportRunId   NVARCHAR(64) NOT NULL REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_JockeySeasonStats PRIMARY KEY (JockeyId, Season, CapturedAt)
);
GO

IF OBJECT_ID(N'dbo.TrainerSeasonStats', N'U') IS NULL
CREATE TABLE dbo.TrainerSeasonStats
(
    TrainerId     NVARCHAR(32) NOT NULL REFERENCES dbo.Trainer (TrainerId),
    Season        NVARCHAR(16) NOT NULL,
    Wins          INT NOT NULL CONSTRAINT DF_TSS_Wins DEFAULT 0,
    Seconds       INT NOT NULL CONSTRAINT DF_TSS_Seconds DEFAULT 0,
    Thirds        INT NOT NULL CONSTRAINT DF_TSS_Thirds DEFAULT 0,
    Fourths       INT NOT NULL CONSTRAINT DF_TSS_Fourths DEFAULT 0,
    TotalRunners  INT NOT NULL CONSTRAINT DF_TSS_Runners DEFAULT 0,
    StakesWon     BIGINT NOT NULL CONSTRAINT DF_TSS_Stakes DEFAULT 0,
    WinPercent    DECIMAL(6,2) NULL,
    CapturedAt    DATETIME2 NOT NULL,
    ImportRunId   NVARCHAR(64) NOT NULL REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_TrainerSeasonStats PRIMARY KEY (TrainerId, Season, CapturedAt)
);
GO

/* ---------- Draw statistics (per meeting capture) ---------- */
IF OBJECT_ID(N'dbo.DrawStat', N'U') IS NULL
CREATE TABLE dbo.DrawStat
(
    CourseInfo  NVARCHAR(100) NOT NULL,  -- course/track/distance label from HKJC
    Draw        INT           NOT NULL,
    Runners     INT           NULL,
    Wins        INT           NULL,
    Seconds     INT           NULL,
    Thirds      INT           NULL,
    Fourths     INT           NULL,
    WinPercent  DECIMAL(6,2)  NULL,
    PlacePercent DECIMAL(6,2) NULL,
    CapturedAt  DATETIME2     NOT NULL,
    ImportRunId NVARCHAR(64)  NOT NULL REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_DrawStat PRIMARY KEY (CourseInfo, Draw, CapturedAt)
);
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaMigration WHERE Version = 3)
    INSERT INTO dbo.SchemaMigration (Version, Name)
    VALUES (3, N'003_odds_and_stats');
GO
