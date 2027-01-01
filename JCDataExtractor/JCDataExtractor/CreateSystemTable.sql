SET XACT_ABORT ON;
BEGIN TRANSACTION;
DECLARE @lockResult int;
EXEC @lockResult = sys.sp_getapplock @Resource = 'JCDataExtractor:schema',
    @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
IF @lockResult < 0 THROW 51000, 'Could not acquire racing schema lock.', 1;
IF SCHEMA_ID('racing') IS NULL EXEC('CREATE SCHEMA racing');

IF OBJECT_ID('racing.Horse', 'U') IS NULL
CREATE TABLE racing.Horse (
    Id varchar(64) NOT NULL PRIMARY KEY,
    Name nvarchar(256) NOT NULL,
    ProfileJson nvarchar(max) NULL CHECK (ProfileJson IS NULL OR ISJSON(ProfileJson) = 1),
    ProfileCapturedAt datetimeoffset NULL
);
IF OBJECT_ID('racing.Jockey', 'U') IS NULL
CREATE TABLE racing.Jockey (
    Id varchar(64) NOT NULL PRIMARY KEY,
    Name nvarchar(256) NOT NULL,
    ProfileJson nvarchar(max) NULL CHECK (ProfileJson IS NULL OR ISJSON(ProfileJson) = 1),
    ProfileCapturedAt datetimeoffset NULL
);
IF OBJECT_ID('racing.Trainer', 'U') IS NULL
CREATE TABLE racing.Trainer (
    Id varchar(64) NOT NULL PRIMARY KEY,
    Name nvarchar(256) NOT NULL,
    ProfileJson nvarchar(max) NULL CHECK (ProfileJson IS NULL OR ISJSON(ProfileJson) = 1),
    ProfileCapturedAt datetimeoffset NULL
);

IF OBJECT_ID('racing.Meeting', 'U') IS NULL
CREATE TABLE racing.Meeting (
    RaceDate date NOT NULL,
    RaceCourse varchar(2) NOT NULL CHECK (RaceCourse IN ('ST', 'HV')),
    CapturedAt datetimeoffset NOT NULL,
    CONSTRAINT PK_RacingMeeting PRIMARY KEY (RaceDate, RaceCourse)
);
IF OBJECT_ID('racing.QuarantinedSnapshot', 'U') IS NULL
CREATE TABLE racing.QuarantinedSnapshot (
    SourceFile nvarchar(260) NOT NULL PRIMARY KEY,
    Reason nvarchar(max) NOT NULL,
    Payload nvarchar(max) NOT NULL,
    QuarantinedAt datetimeoffset NOT NULL DEFAULT SYSUTCDATETIME()
);
IF OBJECT_ID('racing.ImportSnapshot', 'U') IS NULL
CREATE TABLE racing.ImportSnapshot (
    Id varchar(100) NOT NULL PRIMARY KEY,
    RaceDate date NOT NULL,
    RaceCourse varchar(2) NOT NULL,
    CapturedAt datetimeoffset NOT NULL,
    Status varchar(10) NOT NULL,
    RaceCount int NOT NULL,
    EntryCount int NOT NULL,
    ResultCount int NOT NULL,
    OddsCount int NOT NULL,
    MissingCount int NOT NULL,
    Payload nvarchar(max) NOT NULL CHECK (ISJSON(Payload) = 1),
    CONSTRAINT UQ_RacingSnapshotCapture UNIQUE (RaceDate, RaceCourse, CapturedAt),
    CONSTRAINT FK_RacingSnapshotMeeting FOREIGN KEY (RaceDate, RaceCourse)
        REFERENCES racing.Meeting (RaceDate, RaceCourse)
);
IF OBJECT_ID('racing.Race', 'U') IS NULL
CREATE TABLE racing.Race (
    RaceDate date NOT NULL,
    RaceCourse varchar(2) NOT NULL,
    RaceNo int NOT NULL CHECK (RaceNo BETWEEN 1 AND 12),
    CardJson nvarchar(max) NULL CHECK (CardJson IS NULL OR ISJSON(CardJson) = 1),
    ResultJson nvarchar(max) NULL CHECK (ResultJson IS NULL OR ISJSON(ResultJson) = 1),
    CONSTRAINT PK_RacingRace PRIMARY KEY (RaceDate, RaceCourse, RaceNo),
    CONSTRAINT FK_RacingRaceMeeting FOREIGN KEY (RaceDate, RaceCourse)
        REFERENCES racing.Meeting (RaceDate, RaceCourse)
);
IF OBJECT_ID('racing.RaceRunner', 'U') IS NULL
CREATE TABLE racing.RaceRunner (
    RaceDate date NOT NULL,
    RaceCourse varchar(2) NOT NULL,
    RaceNo int NOT NULL,
    HorseNo int NOT NULL CHECK (HorseNo > 0),
    HorseId varchar(64) NULL REFERENCES racing.Horse(Id),
    JockeyId varchar(64) NULL REFERENCES racing.Jockey(Id),
    TrainerId varchar(64) NULL REFERENCES racing.Trainer(Id),
    CardJson nvarchar(max) NULL CHECK (CardJson IS NULL OR ISJSON(CardJson) = 1),
    ResultJson nvarchar(max) NULL CHECK (ResultJson IS NULL OR ISJSON(ResultJson) = 1),
    CONSTRAINT PK_RacingRunner PRIMARY KEY (RaceDate, RaceCourse, RaceNo, HorseNo),
    CONSTRAINT FK_RacingRunnerRace FOREIGN KEY (RaceDate, RaceCourse, RaceNo)
        REFERENCES racing.Race (RaceDate, RaceCourse, RaceNo)
);

IF OBJECT_ID('racing.HorseHistory', 'U') IS NULL
CREATE TABLE racing.HorseHistory (
    EntityId varchar(64) NOT NULL REFERENCES racing.Horse(Id),
    Dataset varchar(64) NOT NULL,
    RecordKey varchar(64) NOT NULL,
    Payload nvarchar(max) NOT NULL CHECK (ISJSON(Payload) = 1),
    CONSTRAINT PK_RacingHorseHistory PRIMARY KEY (EntityId, Dataset, RecordKey)
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID('racing.RaceRunner') AND name='UQ_RacingRunnerHorse')
CREATE UNIQUE INDEX UQ_RacingRunnerHorse ON racing.RaceRunner (RaceDate, RaceCourse, RaceNo, HorseId)
    WHERE HorseId IS NOT NULL;
IF OBJECT_ID('racing.JockeyHistory', 'U') IS NULL
CREATE TABLE racing.JockeyHistory (
    EntityId varchar(64) NOT NULL REFERENCES racing.Jockey(Id),
    Dataset varchar(64) NOT NULL,
    RecordKey varchar(64) NOT NULL,
    Payload nvarchar(max) NOT NULL CHECK (ISJSON(Payload) = 1),
    CONSTRAINT PK_RacingJockeyHistory PRIMARY KEY (EntityId, Dataset, RecordKey)
);
IF OBJECT_ID('racing.TrainerHistory', 'U') IS NULL
CREATE TABLE racing.TrainerHistory (
    EntityId varchar(64) NOT NULL REFERENCES racing.Trainer(Id),
    Dataset varchar(64) NOT NULL,
    RecordKey varchar(64) NOT NULL,
    Payload nvarchar(max) NOT NULL CHECK (ISJSON(Payload) = 1),
    CONSTRAINT PK_RacingTrainerHistory PRIMARY KEY (EntityId, Dataset, RecordKey)
);
COMMIT TRANSACTION;
