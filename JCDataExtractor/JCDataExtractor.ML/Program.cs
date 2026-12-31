using System.Globalization;
using JCDataExtractor.Application;
using JCDataExtractor.ML;

// Phase 5 prototype: ML.NET training + walk-forward backtest.
// Usage:
//   JCDataExtractor.ML [--data <snapshot-dir>] [--margin 0.10]
//                      [--kelly 0.25] [--folds 4] [--export-csv features.csv]
//   JCDataExtractor.ML --synthetic 200   (demo data, NOT real racing data)

var dataDir = GetArg("--data") ?? Path.Combine(
    AppContext.BaseDirectory, "..", "..", "..", "..",
    "JCDataExtractor.Web", "data", "snapshots");
var margin = ParseDouble(GetArg("--margin"), 0.10);
var kelly = ParseDouble(GetArg("--kelly"), 0.25);
var folds = (int)ParseDouble(GetArg("--folds"), 4);

List<RunnerRow> rows;
if (GetArg("--synthetic") is { } syntheticValue)
{
    var meetings = (int)ParseDouble(syntheticValue, 200);
    Console.WriteLine($"SYNTHETIC demo data ({meetings} meetings) — pipeline check only, " +
                      "results say nothing about real racing.");
    rows = SyntheticData.Generate(meetings);
}
else
{
    var store = new JsonSnapshotStore(Path.GetFullPath(dataDir));
    var snapshots = new List<MeetingSnapshot>();
    foreach (var run in await store.ListAsync())
    {
        var snapshot = await store.LoadAsync(run.Id);
        if (snapshot != null)
        {
            snapshots.Add(snapshot);
        }
    }

    Console.WriteLine($"Loaded {snapshots.Count} snapshots from {Path.GetFullPath(dataDir)}");
    rows = FeatureBuilder.Build(snapshots);
}

var raceCount = rows.Select(r => r.RaceKey).Distinct().Count();
Console.WriteLine($"Runner rows: {rows.Count} across {raceCount} races with results.");
if (rows.Count > 0)
{
    Console.WriteLine($"Date range: {rows.Min(r => r.RaceDate):yyyy-MM-dd} .. " +
                      $"{rows.Max(r => r.RaceDate):yyyy-MM-dd}");
}

if (GetArg("--export-csv") is { } csvPath)
{
    await File.WriteAllTextAsync(csvPath, ToCsv(rows));
    Console.WriteLine($"Features exported to {csvPath}");
}

try
{
    var results = Backtester.Run(rows, margin, kelly, folds);
    Console.WriteLine();
    Console.WriteLine($"Walk-forward backtest ({folds} folds, margin {margin:0.00}, " +
                      $"Kelly x{kelly:0.00}, bets priced at final odds)");
    Console.WriteLine(
        $"{"Model",-26} {"LogLoss",8} {"MarketLL",8} {"Brier",7} {"Bets",6} " +
        $"{"Strike%",8} {"ROI%",8} {"MaxDD",7}");
    foreach (var result in results)
    {
        Console.WriteLine(
            $"{result.Model,-26} {result.LogLoss,8:0.000} {result.MarketLogLoss,8:0.000} " +
            $"{result.Brier,7:0.000} {result.Bets,6} {result.StrikeRatePercent,7:0.0}% " +
            $"{result.RoiPercent,7:+0.0;-0.0;0.0}% {result.MaxDrawdownUnits,7:0.0}");
    }

    Console.WriteLine();
    Console.WriteLine("Read: LogLoss below MarketLL = model adds information beyond odds. " +
                      "ROI on small bet counts is noise; seasons of data are needed " +
                      "before trusting any edge.");
    return 0;
}
catch (InvalidOperationException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 1;
}

string? GetArg(string name)
{
    var index = Array.IndexOf(args, name);
    return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
}

static double ParseDouble(string? value, double fallback) =>
    double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
        ? parsed : fallback;

static string ToCsv(IReadOnlyList<RunnerRow> rows)
{
    var header = "RaceDate,RaceKey,HorseName,WinOdds,Won,ImpliedProb,OddsRank,IsFavourite," +
                 "Rating,RatingVsTop,RatingVsAvg,Draw,DrawPercentile,FieldSize,Age,TakeWeight," +
                 "WeightVsTop,Distance,IsShaTin,HorsePriorStarts,HorsePriorWinRate," +
                 "HorsePriorPlaceRate,DaysSinceLastRun,JockeyPriorWinRate,TrainerPriorWinRate," +
                 "ComboPriorWinRate";
    var lines = rows.Select(r => string.Join(",",
        r.RaceDate.ToString("yyyy-MM-dd"), r.RaceKey, $"\"{r.HorseName}\"",
        r.WinOdds.ToString(CultureInfo.InvariantCulture), r.Won ? 1 : 0,
        r.ImpliedProb, r.OddsRank, r.IsFavourite, r.Rating, r.RatingVsTop,
        r.RatingVsAvg, r.Draw, r.DrawPercentile, r.FieldSize, r.Age, r.TakeWeight,
        r.WeightVsTop, r.Distance, r.IsShaTin, r.HorsePriorStarts, r.HorsePriorWinRate,
        r.HorsePriorPlaceRate, r.DaysSinceLastRun, r.JockeyPriorWinRate,
        r.TrainerPriorWinRate, r.ComboPriorWinRate));
    return header + "\n" + string.Join("\n", lines);
}

/// <summary>
/// Seeded synthetic races where rating/draw genuinely influence winning and
/// market odds are noisy — only to prove the pipeline end to end.
/// </summary>
internal static class SyntheticData
{
    public static List<RunnerRow> Generate(int meetings)
    {
        var random = new Random(42);
        var rows = new List<RunnerRow>();
        var start = new DateTime(2025, 9, 1);

        for (var meeting = 0; meeting < meetings; meeting++)
        {
            var date = start.AddDays(meeting * 3);
            for (var raceNo = 1; raceNo <= 10; raceNo++)
            {
                var fieldSize = random.Next(10, 15);
                var runners = new List<(float Rating, int Draw, double Strength)>();
                for (var i = 0; i < fieldSize; i++)
                {
                    var rating = 55 + (float)(random.NextDouble() * 40);
                    var draw = i + 1;
                    var strength = Math.Exp((rating - 75) / 12.0 - draw * 0.03);
                    runners.Add((rating, draw, strength));
                }

                var totalStrength = runners.Sum(r => r.Strength);
                var trueProbs = runners.Select(r => r.Strength / totalStrength).ToList();
                var winner = Pick(random, trueProbs);
                var topRating = runners.Max(r => r.Rating);
                var avgRating = runners.Average(r => r.Rating);

                // Market odds: true prob with noise and ~17% takeout.
                var marketProbs = trueProbs
                    .Select(p => p * Math.Exp((random.NextDouble() - 0.5) * 0.5))
                    .ToList();
                var marketTotal = marketProbs.Sum();
                marketProbs = marketProbs.Select(p => p / marketTotal).ToList();

                for (var i = 0; i < fieldSize; i++)
                {
                    var odds = Math.Round(0.83 / marketProbs[i], 1);
                    rows.Add(new RunnerRow
                    {
                        RaceDate = date,
                        RaceKey = $"{date:yyyy-MM-dd}-ST-{raceNo}",
                        HorseName = $"SYNTH {meeting}-{raceNo}-{i + 1}",
                        WinOdds = Math.Max(1.1, odds),
                        Won = i == winner,
                        ImpliedProb = (float)marketProbs[i],
                        OddsRank = marketProbs.Count(p => p > marketProbs[i]) + 1,
                        IsFavourite = marketProbs[i] == marketProbs.Max() ? 1 : 0,
                        Rating = runners[i].Rating,
                        RatingVsTop = runners[i].Rating - topRating,
                        RatingVsAvg = runners[i].Rating - avgRating,
                        Draw = runners[i].Draw,
                        DrawPercentile = (float)runners[i].Draw / fieldSize,
                        FieldSize = fieldSize,
                        Age = random.Next(3, 9),
                        TakeWeight = 113 + random.Next(0, 22),
                        Distance = new[] { 1000, 1200, 1400, 1600, 1800 }[random.Next(5)],
                        IsShaTin = 1
                    });
                }
            }
        }

        return rows;
    }

    private static int Pick(Random random, List<double> probs)
    {
        var roll = random.NextDouble();
        var cumulative = 0.0;
        for (var i = 0; i < probs.Count; i++)
        {
            cumulative += probs[i];
            if (roll <= cumulative)
            {
                return i;
            }
        }

        return probs.Count - 1;
    }
}
