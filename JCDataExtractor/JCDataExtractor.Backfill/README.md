# JCDataExtractor.Backfill (Phase 6)

Lean historical backfill for ML training: race cards + results only
(~11 HKJC batches/meeting instead of ~37), newest first, resumable.

```bash
cd JCDataExtractor
# Trial first: one month, small cap, watch for any HKJC pushback
dotnet run --project JCDataExtractor.Backfill -- \
  --from 2026-11-01 --to 2026-11-30 --max-meetings 10

# Three seasons in capped runs (re-run to resume; stored meetings skip)
dotnet run --project JCDataExtractor.Backfill -- \
  --from 2023-09-01 --to 2026-07-15 --max-meetings 60 --delay-ms 1000
```

Options: `--course ST|HV|both`, `--data <snapshot-dir>` (default the web
app's `data/snapshots`), `--dry-run` (plan only, no HKJC requests).

Safety: stopper 1000 ms + jitter by default; 3 consecutive failures stop
the run (possible rate-limit/block) with backoff between failures;
Ctrl-C stops cleanly; queue state in `backfill-queue.json` beside the
snapshot dir, saved after every meeting. Meetings failing validation
(no results / validator errors) are quarantined in the queue, not saved.
Candidate dates are Wed/Sat/Sun; dates with no cards are marked
NotMeeting (one probe request each).
