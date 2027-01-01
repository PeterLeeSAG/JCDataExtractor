# JCDataExtractor

Data extractor / crawler for Hong Kong Jockey Club (HKJC) racing data,
written in C# on .NET 10. It reads the current HKJC website's
server-rendered HTML (HtmlAgilityPack) and GraphQL endpoints over plain
HTTP — no browser automation — and maps everything to typed models.

## Run it

Requires the .NET 10 SDK (see `global.json`) and a SQL Server database.
Set the connection string outside source control before importing:

```powershell
$env:ConnectionStrings__Racing = '<your SQL Server connection string>'
cd JCDataExtractor
dotnet run --project JCDataExtractor -- --date 2026-12-23 --course HV
```

This saves the meeting, its runners and their horse/jockey/trainer histories
to SQL Server, and exports a JSON meeting snapshot (`hkjc-YYYYMMDD-<course>.json` in the
current directory, or `--output <path>`) containing race cards, results,
odds, jockey/trainer rankings, draw stats, entries, ride/entry schedules,
trackwork, veterinary records, exceptional factors, form line, race
report, barrier trials, fixture, favourite/challenge statistics and
latest-horse updates. Datasets HKJC has not published yet are listed
under `missingData` instead of failing the run. Without `--date`, it
searches forward for the next published race meeting. Arguments are
strict (`--date yyyy-MM-dd`, `--course ST|HV`, `--output <path>`,
`--delay-ms 500`, `--reimport`, `--migrate-json <directory>`, `--help`);
unknown options or invalid values are errors. Already imported meetings
are skipped unless `--reimport` is supplied. Exit codes:
`0` complete snapshot, `2` partial snapshot written (`missingData`
non-empty or archived results without cards), `1` failure/no cards or
results, `64` bad arguments.

## Projects

| Project | Purpose |
| --- | --- |
| `JCDataExtractor.Models` | Typed models for meetings, entries, results, odds, profiles, records and statistics |
| `JCDataExtractor.Services` | HKJC extractors and Dapper/SQL Server database service |
| `JCDataExtractor.Application` | Import pipeline, SQL snapshot/profile stores, entity history, data-quality validation |
| `JCDataExtractor` | Console database import, JSON export and legacy migration |
| `JCDataExtractor.Web` | Blazor web UI: dashboard, import, check imported meetings/races, data quality |
| `JCDataExtractor.ServicesTests` | Offline unit tests + live integration tests |

## Extractors

`WebDataService` covers, among others: race cards and full meetings,
draw statistics, jockey/trainer rankings, profiles, win/favourite/
challenge statistics, horse records and analysis (ratings, performance,
trackwork, movement, veterinary), riding/runner records, race results,
entries, schedules, race reports, running comments, exceptional factors,
form lines, trackwork, veterinary and declared-starter records, barrier
trials, fixtures, latest-horse updates, and race odds.

## Build and test

```bash
cd JCDataExtractor
dotnet build
dotnet test --filter "TestCategory!=Integration"   # offline unit tests (what CI runs)
```

The HKJC integration tests use live endpoints with fixed race dates:

```bash
dotnet test --filter "TestCategory=Integration&TestCategory!=Database"
```

Database integration tests use a separate server setting. Each test creates
and drops its own uniquely named `JCDataExtractor_Test_*` database; it never
uses the application database. The test login needs database-creation permission:

```powershell
$env:JCDATAEXTRACTOR_TEST_SQLSERVER = '<test SQL Server connection string>'
dotnet test --filter "TestCategory=Database"
```

## Database persistence and duplicate prevention

Both CLI and web imports require SQL Server; there is no silent JSON fallback.
Configure `ConnectionStrings:Racing` through environment variable
`ConnectionStrings__Racing`, or development user secrets for the web project:

```powershell
dotnet user-secrets set "ConnectionStrings:Racing" "<connection string>" --project .\JCDataExtractor\JCDataExtractor.Web
```

The database must already exist. On startup the embedded, idempotent
`JCDataExtractor/CreateSystemTable.sql` creates the `racing` schema and tables,
without modifying legacy tables outside that schema. The initial setup login
needs permission to create tables; ordinary imports need read/write access.
Use encrypted connections and a trusted server certificate in production.
For local development only, a Windows-authenticated SQL Express connection can
use `Server=.\SQLEXPRESS;Database=JCDataExtractor;Integrated Security=True;Encrypt=True;TrustServerCertificate=True`.
Keep credentials out of tracked settings files.

Database-enforced identities:

- Meeting: **race date + location**.
- Race: meeting key + race number.
- Runner: race key + horse number, with a unique horse-ID index where known.
- Horse, jockey and trainer: each entity's HKJC ID, in separate tables.
- Independent entity history: entity ID + dataset + a stable source-event key.
  Race history keys include date, location and race number, never just a
  season's repeating race index. Trainer runner history also includes the horse,
  so multiple runners in the same race are retained.

Meeting/race/runner writes use a transaction and a database write lock, with
foreign keys and upserts rather than duplicate inserts. Replaying a captured
snapshot is idempotent; an explicit fresh re-import retains a separate audit
snapshot without duplicating canonical race/entity/history rows. Full meeting
and profile JSON is retained in SQL Server, including datasets without separate
relational projections. A partial re-import does not erase previously stored
canonical card/result data.

Before committing a meeting, the importer ensures that all identified runners
and standbys have saved profiles/history. Horse data includes form, ratings,
performance, trackwork, veterinary and movement records. Jockey/trainer data
includes profiles, win statistics and paginated riding/runner records for the
current and previous seasons supported by the extractors. These are the
available source views, not a guarantee of lifetime career coverage.
Unavailable datasets are stored and surfaced as warnings, not invented.
Unknown entity IDs retain their runner payload and produce warnings.

Past-day imports reuse stored profiles instead of fetching the same entity
again for every meeting. New race days refresh stale profiles. Concurrent
requests for the same entity share a SQL session lock and recheck the cache.
An explicit **Refresh from HKJC** updates matching history rows; failed refresh
datasets retain previously saved data and their failure warnings. Source
profiles are captured at import time, not falsely labelled as historical
as-of-race-day profiles. HTTP dataset/page pauses and cancellation are preserved.

### Migrating existing JSON snapshots

Set the connection environment variable above, then run:

```powershell
dotnet run --project .\JCDataExtractor\JCDataExtractor -- --migrate-json .\JCDataExtractor\JCDataExtractor.Web\data\snapshots
```

Migration imports snapshot versions and uncached entity histories. Original
files are retained; repeating migration does not duplicate canonical records.
Snapshots whose result horses do not match their race cards are preserved in
`racing.QuarantinedSnapshot` with their complete original JSON and diagnostics,
not applied to canonical races or entity histories. Exit code `2` means migration
finished with partial data or quarantined snapshots. This can take time while
uncached histories are fetched. `JsonSnapshotStore` remains for legacy migration
and offline tests, not as the application's primary persistence.

## Web UI

```bash
cd JCDataExtractor
dotnet run --project JCDataExtractor.Web
```

Then open the printed URL. Phase 1 screens: Dashboard, Import (live
per-dataset progress + history), Meetings → Race (check imported
entries/results/odds), and Data Quality. Phase 2 adds Horses, Jockeys
and Trainers: lists aggregated from imported meetings, detail pages
with imported appearances, and a Refresh-from-HKJC profile load
(rating/performance/trackwork/veterinary/movement for horses;
profile/win statistics/riding or runner records for people), using the
same per-batch stopper and Stop button as the import. Saved profiles load from
the database when opening entity detail pages. `ISnapshotStore` is backed by
`SqlSnapshotStore`; local JSON files are exports/legacy data only.

### Historical imports

Open **History Races** (`/history`), choose a past date range, and select
**Discover meetings**. The page reads HKJC's monthly fixtures and lists local
meetings, uniquely keyed by **race date + location** (`ST` or `HV`). The range
and location filter the list; **Import missing in range** queues meetings
without a saved snapshot. Unavailable fixture months are shown as warnings
and can be retried by discovering the range again.

A server background worker imports one meeting at a time, oldest first,
using the same snapshot pipeline and 500 ms per-dataset stopper as the current
import. You can leave the page while it runs, monitor status and dataset
progress on return, or **Stop queue** to cancel active and pending work.
Individual failed/cancelled imports can be retried; **Re-import** explicitly
queues an already imported meeting. Existing snapshots (including manual
imports) are skipped by default, and re-imports retain prior snapshot runs
while the history list links to the latest one. Archived results are imported
even when pre-race cards are no longer available; these snapshots are explicitly
partial, and meeting/race detail pages show results without inventing race cards.
Horse/jockey/trainer indexes also include runners from these archived results;
unavailable pre-race ratings and brand numbers are left blank.
Past imports probe results for races 1–12 independently, validating the returned
date, location and race number to reject HKJC fallback pages. A meeting with
neither cards nor results is marked failed and is not saved.

The catalog and queue are saved to `historical-imports.json` beside the
configured snapshot directory. Queued and interrupted imports resume when
the server restarts. This is a single-server queue, not a scheduled service;
keep only one application instance using the same data directory. Past-meeting
snapshots can be partial because current-only datasets are intentionally
excluded or historical datasets are unavailable.

Please scrape responsibly: keep request rates low and respect HKJC's terms.
