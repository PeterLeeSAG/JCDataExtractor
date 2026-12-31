# JCDataExtractor.ML (Phase 5 prototype)

ML.NET training + walk-forward backtest for win-probability modelling.
Design and caveats: see the ML study notes in the PR description.

```bash
cd JCDataExtractor
# Demo the pipeline on seeded synthetic data (not real racing):
dotnet run --project JCDataExtractor.ML -- --synthetic 200

# Real imported snapshots (default: JCDataExtractor.Web/data/snapshots):
dotnet run --project JCDataExtractor.ML -- --margin 0.10 --kelly 0.25 --folds 4

# Export the feature table for inspection:
dotnet run --project JCDataExtractor.ML -- --export-csv features.csv
```

Models compared: logistic regression (odds-only baseline), logistic
(all features), FastTree, LightGBM. Probabilities are renormalized
within each race. Backtest is walk-forward by race date (expanding
train window, test next block) — never a random split. Value bets need
`modelProb * odds > 1 + margin`, staked fractional-Kelly capped at 2%
of bankroll. Bets are priced at final win odds (approximation).

Features are built with an as-of join (history strictly before the
race; same-meeting races cannot leak into each other). Trustworthy
conclusions need seasons of imported meetings; a handful of meetings
only proves the pipeline runs.
