# JCDataExtractor

Data extractor / crawler for Hong Kong Jockey Club (HKJC) racing data,
written in C# on .NET 10. It reads the current HKJC website's
server-rendered HTML (HtmlAgilityPack) and GraphQL endpoints over plain
HTTP — no browser automation — and maps everything to typed models.

## Run it

Requires the .NET 10 SDK (see `global.json`).

```bash
cd JCDataExtractor
dotnet run --project JCDataExtractor -- --date 2026-12-23 --course HV
```

This writes a JSON meeting snapshot (`hkjc-YYYYMMDD-<course>.json` in the
current directory, or `--output <path>`) containing race cards, results,
odds, jockey/trainer rankings, draw stats, entries, ride/entry schedules,
trackwork, veterinary records, exceptional factors, form line, race
report, barrier trials, fixture, favourite/challenge statistics and
latest-horse updates. Datasets HKJC has not published yet are listed
under `missingData` instead of failing the run. Without `--date`, it
searches forward for the next published race meeting. Arguments are
strict (`--date yyyy-MM-dd`, `--course ST|HV`, `--output <path>`,
`--help`); unknown options or invalid values are errors. Exit codes:
`0` complete snapshot, `2` partial snapshot written (`missingData`
non-empty), `1` failure/no race cards, `64` bad arguments.

## Projects

| Project | Purpose |
| --- | --- |
| `JCDataExtractor.Models` | Typed models for meetings, entries, results, odds, profiles, records and statistics |
| `JCDataExtractor.Services` | `WebDataService` — all HKJC extractors |
| `JCDataExtractor.Application` | Import pipeline (`MeetingImportService`), snapshot store, data-quality validation |
| `JCDataExtractor` | Console app that builds the JSON meeting snapshot |
| `JCDataExtractor.Web` | Blazor web UI: dashboard, import, check imported meetings/races, data quality |
| `JCDataExtractor.ML` | ML.NET win-probability training + walk-forward backtest prototype (Phase 5) |
| `JCDataExtractor.Backfill` | Lean historical backfill (cards + results) for ML training (Phase 6) |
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

The remaining tests are **live integration tests** against hkjc.com with
fixed race dates; run them explicitly:

```bash
dotnet test --filter "TestCategory=Integration"
```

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
same per-batch stopper and Stop button as the import. Phase 3 adds
Analysis over imported snapshots: draw bias, jockey/trainer combos,
favourite performance, rating movement and odds movement (first vs
last capture of a meeting), with course/distance filters, sample
sizes, ROI at final odds, and CSV export. Phase 4 adds automation and
SQL Server storage: set `ConnectionStrings:JCDataExtractor` to store
import runs in SQL Server via Dapper (`dbo.ImportRun`, created
automatically; see `JCDataExtractor.Data/CreateImportRunTable.sql`),
otherwise JSON files are used. Scheduled imports are off by default;
set `ScheduledImport:Enabled=true` for a daily next-meeting import
(07:00) and post-race results refresh (23:30), with the same per-batch
stopper. The Settings page shows storage mode and schedule status. Imported snapshots are stored
as JSON files under `JCDataExtractor.Web/data/snapshots/` (configurable
via `SnapshotDirectory` in `appsettings.json`) behind an
`ISnapshotStore` interface, so a Dapper/SQL Server store can replace the
file store later without UI changes.

## Status / roadmap

- `DBDataService` is still a stub. The planned persistence layer is
  Dapper + SQL Server; `CreateSystemTable.sql` is a draft schema that
  needs fixing (composite keys, column sizes/types) before use.

Please scrape responsibly: keep request rates low and respect HKJC's terms.
