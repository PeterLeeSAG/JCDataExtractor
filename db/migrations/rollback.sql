/* =====================================================================
   Rollback: drops normalized tables (003, then 002) but KEEPS
   dbo.ImportRun and dbo.SchemaMigration, so no imported snapshot data
   is lost and migrations can be re-applied afterwards.
   To remove everything including ImportRun, uncomment the last block.
   ===================================================================== */
SET XACT_ABORT ON;
GO

DROP TABLE IF EXISTS dbo.DrawStat;
DROP TABLE IF EXISTS dbo.TrainerSeasonStats;
DROP TABLE IF EXISTS dbo.JockeySeasonStats;
DROP TABLE IF EXISTS dbo.OddsSnapshot;
DROP TABLE IF EXISTS dbo.RaceIncident;
DROP TABLE IF EXISTS dbo.RacePayout;
DROP TABLE IF EXISTS dbo.RaceResultEntry;
DROP TABLE IF EXISTS dbo.RaceEntry;
DROP TABLE IF EXISTS dbo.Race;
DROP TABLE IF EXISTS dbo.Meeting;
DROP TABLE IF EXISTS dbo.Trainer;
DROP TABLE IF EXISTS dbo.Jockey;
DROP TABLE IF EXISTS dbo.Horse;
GO

DELETE FROM dbo.SchemaMigration WHERE Version IN (2, 3);
GO

/* Full removal (destroys imported snapshots) - uncomment deliberately:
DROP TABLE IF EXISTS dbo.ImportRun;
DROP TABLE IF EXISTS dbo.SchemaMigration;
*/
