/* =====================================================================
   002 - Normalized core schema, replacing the old draft
   JCDataExtractor/CreateSystemTable.sql (which does not run as-is:
   multiple column-level PRIMARY KEYs, stakesWon SMALLINT overflow,
   Chinese names/URLs in VARCHAR(30), truncated HorseSire table).

   Design rules
   - NVARCHAR everywhere names may contain Chinese characters.
   - HKJC ids are the natural keys for Horse/Jockey/Trainer.
   - Every imported fact row carries ImportRunId (provenance); the
     latest run per meeting wins for "current" queries, older runs stay
     for audit. Odds are append-only (003).
   - Money/stakes: BIGINT (HK$ stakes exceed SMALLINT/INT comfort).
   - Ratings/weights that HKJC publishes as text stay NVARCHAR where
     parsing is lossy (e.g. rating change '+2'), INT where numeric.
   ===================================================================== */
SET XACT_ABORT ON;
GO

/* ---------- Dimensions ---------- */
IF OBJECT_ID(N'dbo.Horse', N'U') IS NULL
CREATE TABLE dbo.Horse
(
    HorseId       NVARCHAR(32)  NOT NULL PRIMARY KEY,  -- HKJC horse id
    Name          NVARCHAR(100) NOT NULL,
    BrandNo       NVARCHAR(16)  NULL,
    CountryOrigin NVARCHAR(50)  NULL,
    Colour        NVARCHAR(50)  NULL,
    Sex           NVARCHAR(20)  NULL,
    ImportType    NVARCHAR(50)  NULL,
    Sire          NVARCHAR(100) NULL,
    Dam           NVARCHAR(100) NULL,
    DamSire       NVARCHAR(100) NULL,
    Owner         NVARCHAR(200) NULL,
    IsRetired     BIT           NOT NULL CONSTRAINT DF_Horse_IsRetired DEFAULT 0,
    UpdatedAt     DATETIME2     NOT NULL CONSTRAINT DF_Horse_UpdatedAt DEFAULT SYSUTCDATETIME()
);
GO

IF OBJECT_ID(N'dbo.Jockey', N'U') IS NULL
CREATE TABLE dbo.Jockey
(
    JockeyId    NVARCHAR(32)  NOT NULL PRIMARY KEY,
    Name        NVARCHAR(100) NOT NULL,
    Nationality NVARCHAR(50)  NULL,
    UpdatedAt   DATETIME2     NOT NULL CONSTRAINT DF_Jockey_UpdatedAt DEFAULT SYSUTCDATETIME()
);
GO

IF OBJECT_ID(N'dbo.Trainer', N'U') IS NULL
CREATE TABLE dbo.Trainer
(
    TrainerId NVARCHAR(32)  NOT NULL PRIMARY KEY,
    Name      NVARCHAR(100) NOT NULL,
    UpdatedAt DATETIME2     NOT NULL CONSTRAINT DF_Trainer_UpdatedAt DEFAULT SYSUTCDATETIME()
);
GO

/* ---------- Meeting / Race ---------- */
IF OBJECT_ID(N'dbo.Meeting', N'U') IS NULL
CREATE TABLE dbo.Meeting
(
    RaceDate   DATE         NOT NULL,
    RaceCourse NVARCHAR(8)  NOT NULL,  -- ST | HV
    CONSTRAINT PK_Meeting PRIMARY KEY (RaceDate, RaceCourse),
    CONSTRAINT CK_Meeting_RaceCourse CHECK (RaceCourse IN (N'ST', N'HV'))
);
GO

IF OBJECT_ID(N'dbo.Race', N'U') IS NULL
CREATE TABLE dbo.Race
(
    RaceDate     DATE          NOT NULL,
    RaceCourse   NVARCHAR(8)   NOT NULL,
    RaceNo       INT           NOT NULL,
    RaceIndex    INT           NULL,   -- season race index, when published
    RaceName     NVARCHAR(200) NULL,
    RaceClass    NVARCHAR(50)  NULL,
    Distance     INT           NULL,   -- metres
    CourseType   NVARCHAR(100) NULL,   -- e.g. Turf - "C+3" Course
    Going        NVARCHAR(50)  NULL,
    RatingRange  NVARCHAR(50)  NULL,   -- e.g. 85-60
    PrizeMoney   BIGINT        NULL,   -- HK$
    RaceStartTime NVARCHAR(16) NULL,
    ImportRunId  NVARCHAR(64)  NOT NULL
        REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_Race PRIMARY KEY (RaceDate, RaceCourse, RaceNo),
    CONSTRAINT FK_Race_Meeting FOREIGN KEY (RaceDate, RaceCourse)
        REFERENCES dbo.Meeting (RaceDate, RaceCourse)
);
GO

/* ---------- Entries (race card) ---------- */
IF OBJECT_ID(N'dbo.RaceEntry', N'U') IS NULL
CREATE TABLE dbo.RaceEntry
(
    RaceDate        DATE          NOT NULL,
    RaceCourse      NVARCHAR(8)   NOT NULL,
    RaceNo          INT           NOT NULL,
    HorseNo         INT           NOT NULL,
    HorseId         NVARCHAR(32)  NULL REFERENCES dbo.Horse (HorseId),
    HorseName       NVARCHAR(100) NOT NULL,
    BrandNo         NVARCHAR(16)  NULL,
    JockeyId        NVARCHAR(32)  NULL REFERENCES dbo.Jockey (JockeyId),
    JockeyName      NVARCHAR(100) NULL,
    TrainerId       NVARCHAR(32)  NULL REFERENCES dbo.Trainer (TrainerId),
    TrainerName     NVARCHAR(100) NULL,
    Draw            INT           NULL,
    TakeWeight      INT           NULL,   -- lb
    OverWeight      INT           NULL,
    IntlRating      INT           NULL,
    Rating          INT           NULL,
    RatingChange    NVARCHAR(16)  NULL,
    HorseWeightDecl INT           NULL,
    HorseWeightDiff INT           NULL,
    BestTime        NVARCHAR(32)  NULL,
    Age             INT           NULL,
    Sex             NVARCHAR(20)  NULL,
    SeasonStakes    BIGINT        NULL,
    Gear            NVARCHAR(50)  NULL,
    Owner           NVARCHAR(200) NULL,
    Sire            NVARCHAR(100) NULL,
    Dam             NVARCHAR(100) NULL,
    ImportCat       NVARCHAR(50)  NULL,
    Last6Runs       NVARCHAR(50)  NULL,
    IsStandby       BIT           NOT NULL CONSTRAINT DF_RaceEntry_IsStandby DEFAULT 0,
    ImportRunId     NVARCHAR(64)  NOT NULL REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_RaceEntry PRIMARY KEY (RaceDate, RaceCourse, RaceNo, HorseNo),
    CONSTRAINT FK_RaceEntry_Race FOREIGN KEY (RaceDate, RaceCourse, RaceNo)
        REFERENCES dbo.Race (RaceDate, RaceCourse, RaceNo)
);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'IX_RaceEntry_Horse' AND object_id = OBJECT_ID(N'dbo.RaceEntry'))
    CREATE INDEX IX_RaceEntry_Horse ON dbo.RaceEntry (HorseId, RaceDate DESC);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'IX_RaceEntry_Jockey' AND object_id = OBJECT_ID(N'dbo.RaceEntry'))
    CREATE INDEX IX_RaceEntry_Jockey ON dbo.RaceEntry (JockeyId, RaceDate DESC);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE name = N'IX_RaceEntry_Trainer' AND object_id = OBJECT_ID(N'dbo.RaceEntry'))
    CREATE INDEX IX_RaceEntry_Trainer ON dbo.RaceEntry (TrainerId, RaceDate DESC);
GO

/* ---------- Results ---------- */
IF OBJECT_ID(N'dbo.RaceResultEntry', N'U') IS NULL
CREATE TABLE dbo.RaceResultEntry
(
    RaceDate        DATE          NOT NULL,
    RaceCourse      NVARCHAR(8)   NOT NULL,
    RaceNo          INT           NOT NULL,
    Placing         INT           NOT NULL,
    HorseNo         INT           NOT NULL,
    HorseId         NVARCHAR(32)  NULL REFERENCES dbo.Horse (HorseId),
    HorseName       NVARCHAR(100) NOT NULL,
    JockeyId        NVARCHAR(32)  NULL REFERENCES dbo.Jockey (JockeyId),
    JockeyName      NVARCHAR(100) NULL,
    TrainerId       NVARCHAR(32)  NULL REFERENCES dbo.Trainer (TrainerId),
    TrainerName     NVARCHAR(100) NULL,
    ActualWeight    INT           NULL,
    HorseWeight     INT           NULL,
    Draw            INT           NULL,
    LengthBehind    NVARCHAR(32)  NULL,
    RunningPosition NVARCHAR(50)  NULL,
    FinishTime      NVARCHAR(32)  NULL,
    WinOdds         DECIMAL(8,2)  NULL,
    ImportRunId     NVARCHAR(64)  NOT NULL REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_RaceResultEntry PRIMARY KEY (RaceDate, RaceCourse, RaceNo, Placing),
    CONSTRAINT FK_RaceResultEntry_Race FOREIGN KEY (RaceDate, RaceCourse, RaceNo)
        REFERENCES dbo.Race (RaceDate, RaceCourse, RaceNo)
);
GO

IF OBJECT_ID(N'dbo.RacePayout', N'U') IS NULL
CREATE TABLE dbo.RacePayout
(
    RaceDate           DATE          NOT NULL,
    RaceCourse         NVARCHAR(8)   NOT NULL,
    RaceNo             INT           NOT NULL,
    PoolName           NVARCHAR(50)  NOT NULL,  -- WIN, PLACE, QUINELLA, ...
    WinningCombination NVARCHAR(100) NOT NULL,
    Dividend           DECIMAL(12,2) NULL,      -- HK$
    ImportRunId        NVARCHAR(64)  NOT NULL REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_RacePayout
        PRIMARY KEY (RaceDate, RaceCourse, RaceNo, PoolName, WinningCombination),
    CONSTRAINT FK_RacePayout_Race FOREIGN KEY (RaceDate, RaceCourse, RaceNo)
        REFERENCES dbo.Race (RaceDate, RaceCourse, RaceNo)
);
GO

IF OBJECT_ID(N'dbo.RaceIncident', N'U') IS NULL
CREATE TABLE dbo.RaceIncident
(
    RaceDate    DATE           NOT NULL,
    RaceCourse  NVARCHAR(8)    NOT NULL,
    RaceNo      INT            NOT NULL,
    HorseNo     INT            NOT NULL,
    Placing     INT            NULL,
    HorseId     NVARCHAR(32)   NULL REFERENCES dbo.Horse (HorseId),
    HorseName   NVARCHAR(100)  NULL,
    Incident    NVARCHAR(1000) NOT NULL,
    ImportRunId NVARCHAR(64)   NOT NULL REFERENCES dbo.ImportRun (Id),
    CONSTRAINT PK_RaceIncident PRIMARY KEY (RaceDate, RaceCourse, RaceNo, HorseNo, Incident),
    CONSTRAINT FK_RaceIncident_Race FOREIGN KEY (RaceDate, RaceCourse, RaceNo)
        REFERENCES dbo.Race (RaceDate, RaceCourse, RaceNo)
);
GO

IF NOT EXISTS (SELECT 1 FROM dbo.SchemaMigration WHERE Version = 2)
    INSERT INTO dbo.SchemaMigration (Version, Name)
    VALUES (2, N'002_normalized_core');
GO
