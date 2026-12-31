using Microsoft.ML;
using Microsoft.ML.Data;

namespace JCDataExtractor.ML
{
    public record ModelResult(
        string Model, int TestRaces, int TestRunners,
        double LogLoss, double Brier, double MarketLogLoss,
        int Bets, double RoiPercent, double StrikeRatePercent,
        double MaxDrawdownUnits);

    /// <summary>
    /// Walk-forward backtest: expanding training window by race date, test on
    /// the next block of races. Probabilities are renormalized within each
    /// race. Value bets: modelProb * odds &gt; 1 + margin, fractional-Kelly
    /// staking capped at 2% of bankroll per bet, bankroll in units.
    /// </summary>
    public static class Backtester
    {
        private static readonly string[] AllFeatures =
        {
            nameof(RunnerRow.ImpliedProb), nameof(RunnerRow.OddsRank),
            nameof(RunnerRow.IsFavourite), nameof(RunnerRow.Rating),
            nameof(RunnerRow.RatingVsTop), nameof(RunnerRow.RatingVsAvg),
            nameof(RunnerRow.Draw), nameof(RunnerRow.DrawPercentile),
            nameof(RunnerRow.FieldSize), nameof(RunnerRow.Age),
            nameof(RunnerRow.TakeWeight), nameof(RunnerRow.WeightVsTop),
            nameof(RunnerRow.Distance), nameof(RunnerRow.IsShaTin),
            nameof(RunnerRow.HorsePriorStarts), nameof(RunnerRow.HorsePriorWinRate),
            nameof(RunnerRow.HorsePriorPlaceRate), nameof(RunnerRow.DaysSinceLastRun),
            nameof(RunnerRow.JockeyPriorWinRate), nameof(RunnerRow.TrainerPriorWinRate),
            nameof(RunnerRow.ComboPriorWinRate)
        };

        private static readonly string[] OddsOnlyFeatures =
        {
            nameof(RunnerRow.ImpliedProb), nameof(RunnerRow.OddsRank),
            nameof(RunnerRow.IsFavourite), nameof(RunnerRow.FieldSize)
        };

        public static IReadOnlyList<ModelResult> Run(
            IReadOnlyList<RunnerRow> rows, double margin = 0.10,
            double kellyFraction = 0.25, int folds = 4)
        {
            var races = rows.GroupBy(r => r.RaceKey)
                .OrderBy(g => g.First().RaceDate).ToList();
            if (races.Count < folds + 1)
            {
                throw new InvalidOperationException(
                    $"Need at least {folds + 1} races with results to backtest; " +
                    $"found {races.Count}. Import more past meetings first " +
                    "(or use --synthetic to demo the pipeline).");
            }

            var models = new (string Name, string[] Features,
                Func<MLContext, IEstimator<ITransformer>> Trainer)[]
            {
                ("Logistic (odds only)", OddsOnlyFeatures,
                    ml => ml.BinaryClassification.Trainers.LbfgsLogisticRegression()),
                ("Logistic (all features)", AllFeatures,
                    ml => ml.BinaryClassification.Trainers.LbfgsLogisticRegression()),
                ("FastTree", AllFeatures,
                    ml => ml.BinaryClassification.Trainers.FastTree(
                        numberOfLeaves: 15, numberOfTrees: 200,
                        minimumExampleCountPerLeaf: 20, learningRate: 0.05)),
                ("LightGBM", AllFeatures,
                    ml => ml.BinaryClassification.Trainers.LightGbm(
                        new Microsoft.ML.Trainers.LightGbm.LightGbmBinaryTrainer.Options
                        {
                            NumberOfLeaves = 15,
                            NumberOfIterations = 300,
                            MinimumExampleCountPerLeaf = 20,
                            LearningRate = 0.05,
                            Deterministic = true,
                            ForceRowWise = true
                        }))
            };

            var results = new List<ModelResult>();
            foreach (var (name, features, trainerFactory) in models)
            {
                results.Add(RunModel(name, features, trainerFactory,
                    races, margin, kellyFraction, folds));
            }

            return results;
        }

        private static ModelResult RunModel(
            string name, string[] features,
            Func<MLContext, IEstimator<ITransformer>> trainerFactory,
            List<IGrouping<string, RunnerRow>> races,
            double margin, double kellyFraction, int folds)
        {
            var ml = new MLContext(seed: 42);
            var blockSize = races.Count / (folds + 1);
            var predictions = new List<(RunnerRow Row, double Prob)>();

            for (var fold = 0; fold < folds; fold++)
            {
                var trainRaces = races.Take(blockSize * (fold + 1)).ToList();
                var testRaces = fold == folds - 1
                    ? races.Skip(blockSize * (fold + 1)).ToList()
                    : races.Skip(blockSize * (fold + 1)).Take(blockSize).ToList();
                if (testRaces.Count == 0)
                {
                    continue;
                }

                var trainRows = trainRaces.SelectMany(g => g).ToList();
                var pipeline = ml.Transforms.Concatenate("Features", features)
                    .Append(trainerFactory(ml));
                var model = pipeline.Fit(ml.Data.LoadFromEnumerable(trainRows));
                var engine = ml.Model.CreatePredictionEngine<RunnerRow, RunnerPrediction>(model);

                foreach (var race in testRaces)
                {
                    var scored = race
                        .Select(row => (Row: row,
                            Raw: Math.Max(1e-6, (double)engine.Predict(row).Probability)))
                        .ToList();
                    var total = scored.Sum(s => s.Raw);
                    predictions.AddRange(scored.Select(s => (s.Row, s.Raw / total)));
                }
            }

            return Evaluate(name, predictions, margin, kellyFraction);
        }

        internal static ModelResult Evaluate(
            string name, List<(RunnerRow Row, double Prob)> predictions,
            double margin, double kellyFraction)
        {
            double LogLoss(IEnumerable<(RunnerRow Row, double Prob)> items) =>
                -items.Average(p =>
                {
                    var prob = Math.Clamp(p.Prob, 1e-9, 1 - 1e-9);
                    return p.Row.Won ? Math.Log(prob) : Math.Log(1 - prob);
                });

            var bankroll = 100.0;
            var peak = bankroll;
            var maxDrawdown = 0.0;
            var bets = 0;
            var betWins = 0;
            var staked = 0.0;
            var returned = 0.0;

            foreach (var (row, prob) in predictions.OrderBy(p => p.Row.RaceDate))
            {
                var edge = prob * row.WinOdds;
                if (edge <= 1 + margin)
                {
                    continue;
                }

                // Fractional Kelly for decimal odds, capped at 2% of bankroll.
                var kelly = (edge - 1) / (row.WinOdds - 1);
                var stake = Math.Min(bankroll * 0.02, bankroll * kelly * kellyFraction);
                if (stake <= 0)
                {
                    continue;
                }

                bets++;
                staked += stake;
                bankroll -= stake;
                if (row.Won)
                {
                    betWins++;
                    var payout = stake * row.WinOdds;
                    returned += payout;
                    bankroll += payout;
                }

                peak = Math.Max(peak, bankroll);
                maxDrawdown = Math.Max(maxDrawdown, peak - bankroll);
            }

            return new ModelResult(
                name,
                predictions.Select(p => p.Row.RaceKey).Distinct().Count(),
                predictions.Count,
                LogLoss(predictions),
                predictions.Average(p => Math.Pow(p.Prob - (p.Row.Won ? 1 : 0), 2)),
                LogLoss(predictions.Select(p => (p.Row, (double)p.Row.ImpliedProb))),
                bets,
                staked == 0 ? 0 : (returned - staked) / staked * 100,
                bets == 0 ? 0 : (double)betWins / bets * 100,
                maxDrawdown);
        }
    }
}
