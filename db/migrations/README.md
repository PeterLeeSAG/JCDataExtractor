# DB schema migrations

SQL Server schema for JCDataExtractor, replacing the old draft
`JCDataExtractor/JCDataExtractor/CreateSystemTable.sql` (kept for
reference; it does not run as-is).

| Script | Contents |
| --- | --- |
| `000_schema_migration.sql` | `dbo.SchemaMigration` tracking table |
| `001_import_run.sql` | `dbo.ImportRun` — one row per import run, metadata + snapshot JSON (used by the Phase 4 Dapper store; app also auto-creates it) |
| `002_normalized_core.sql` | `Horse`, `Jockey`, `Trainer`, `Meeting`, `Race`, `RaceEntry`, `RaceResultEntry`, `RacePayout`, `RaceIncident` |
| `003_odds_and_stats.sql` | `OddsSnapshot` (append-only), `JockeySeasonStats`, `TrainerSeasonStats`, `DrawStat` |
| `rollback.sql` | Drops 002/003 tables, keeps `ImportRun` data |

## Apply

Create the database first, then run scripts in numeric order:

```sql
CREATE DATABASE JCDataExtractor;
```

```powershell
sqlcmd -S localhost -d JCDataExtractor -E -i 000_schema_migration.sql
sqlcmd -S localhost -d JCDataExtractor -E -i 001_import_run.sql
sqlcmd -S localhost -d JCDataExtractor -E -i 002_normalized_core.sql
sqlcmd -S localhost -d JCDataExtractor -E -i 003_odds_and_stats.sql
```

Or open each file in SSMS/Azure Data Studio against the database.
Every script is idempotent (safe to re-run) and records itself in
`dbo.SchemaMigration`. Check what is applied with:

```sql
SELECT * FROM dbo.SchemaMigration ORDER BY Version;
```

## Design notes

- `ImportRun.SnapshotJson` is the source of truth/audit record; the
  normalized tables are populated from it by an ETL step (not yet
  built — the UI currently reads snapshots, file or SQL).
- Every normalized fact row carries `ImportRunId` for provenance;
  latest run per meeting wins for current queries.
- `OddsSnapshot` is append-only per capture, enabling odds-movement
  queries in SQL.
- `NVARCHAR` for names (Chinese), `BIGINT` for HK$ stakes, HKJC ids as
  natural keys for horse/jockey/trainer.
