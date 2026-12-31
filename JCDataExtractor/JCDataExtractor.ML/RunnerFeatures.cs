using JCDataExtractor.Application;
using Microsoft.ML.Data;

namespace JCDataExtractor.ML
{
    /// <summary>One runner row: features known before the race, label after.</summary>
    public class RunnerRow
    {
        // Identity / grouping (not features)
        public DateTime RaceDate { get; set; }
        public string RaceKey { get; set; } = string.Empty;
        public string HorseName { get; set; } = string.Empty;
        public double WinOdds { get; set; }

        [ColumnName("Label")]
        public bool Won { get; set; }

        // Market
        public float ImpliedProb { get; set; }        // 1/odds, normalized in race
        public float OddsRank { get; set; }           // 1 = favourite
        public float IsFavourite { get; set; }

        // Horse / race card
        public float Rating { get; set; }
        public float RatingVsTop { get; set; }        // rating - top rating in race
        public float RatingVsAvg { get; set; }
        public float Draw { get; set; }
        public float DrawPercentile { get; set; }     // draw / field size
        public float FieldSize { get; set; }
        public float Age { get; set; }
        public float TakeWeight { get; set; }
        public float WeightVsTop { get; set; }
        public float Distance { get; set; }
        public float IsShaTin { get; set; }

        // As-of history (strictly before this race)
        public float HorsePriorStarts { get; set; }
        public float HorsePriorWinRate { get; set; }
        public float HorsePriorPlaceRate { get; set; }
        public float DaysSinceLastRun { get; set; }   // 999 if first seen
        public float JockeyPriorWinRate { get; set; }
        public float TrainerPriorWinRate { get; set; }
        public float ComboPriorWinRate { get; set; }
    }

    public class RunnerPrediction
    {
        [ColumnName("PredictedLabel")]
        public bool PredictedLabel { get; set; }

        public float Probability { get; set; }
        public float Score { get; set; }
    }

    /// <summary>
    /// Builds runner rows from imported snapshots. Historical aggregates use
    /// an as-of join: only races strictly before the target race contribute,
    /// so there is no form leakage. Market feature uses final win odds from
    /// results (or the WIN odds snapshot when present) — backtest bets are
    /// therefore priced at final odds, an approximation to state plainly.
    /// </summary>
    public static class FeatureBuilder
    {
        public static List<RunnerRow> Build(IReadOnlyList<MeetingSnapshot> snapshots)
        {
            // Latest capture per meeting, chronological.
            var meetings = snapshots
                .GroupBy(s => (s.RaceDate, s.RaceCourse))
                .Select(g => g.OrderByDescending(s => s.CapturedAt).First())
                .OrderBy(s => s.RaceDate)
                .ToList();

            var horseHistory = new Dictionary<string, (int Starts, int Wins, int Places, DateTime Last)>();
            var jockeyHistory = new Dictionary<string, (int Starts, int Wins)>();
            var trainerHistory = new Dictionary<string, (int Starts, int Wins)>();
            var comboHistory = new Dictionary<string, (int Starts, int Wins)>();
            var rows = new List<RunnerRow>();

            foreach (var meeting in meetings)
            {
                var meetingRows = new List<(RunnerRow Row, string HorseId, string JockeyId,
                    string TrainerId, bool Placed)>();

                foreach (var result in meeting.RaceResults.OrderBy(r => r.raceNo))
                {
                    var card = meeting.Cards.FirstOrDefault(c => c.raceNo == result.raceNo);
                    if (card == null || result.entries.Count == 0)
                    {
                        continue;
                    }

                    var ratings = card.RaceCardEntries
                        .Select(e => ParseFloat(e.rating)).Where(r => r > 0).ToList();
                    var topRating = ratings.Count > 0 ? ratings.Max() : 0;
                    var avgRating = ratings.Count > 0 ? ratings.Average() : 0;
                    var weights = card.RaceCardEntries
                        .Select(e => ParseFloat(e.takeWeight)).Where(w => w > 0).ToList();
                    var topWeight = weights.Count > 0 ? weights.Max() : 0;
                    var implied = result.entries
                        .Where(e => e.winOdds > 0).Sum(e => 1.0 / e.winOdds);
                    var oddsRank = result.entries
                        .Where(e => e.winOdds > 0)
                        .OrderBy(e => e.winOdds)
                        .Select((e, i) => (e.horseId, Rank: i + 1))
                        .ToDictionary(x => x.horseId, x => x.Rank);

                    foreach (var entry in result.entries)
                    {
                        var cardEntry = card.RaceCardEntries.FirstOrDefault(e =>
                            string.Equals(e.horseId, entry.horseId,
                                StringComparison.OrdinalIgnoreCase));
                        if (cardEntry == null || entry.winOdds <= 0)
                        {
                            continue;
                        }

                        var rating = ParseFloat(cardEntry.rating);
                        var weight = ParseFloat(cardEntry.takeWeight);
                        horseHistory.TryGetValue(entry.horseId, out var horse);
                        jockeyHistory.TryGetValue(entry.jockeyId, out var jockey);
                        trainerHistory.TryGetValue(entry.trainerId, out var trainer);
                        comboHistory.TryGetValue(
                            entry.jockeyId + "|" + entry.trainerId, out var combo);

                        var row = new RunnerRow
                        {
                            RaceDate = meeting.RaceDate,
                            RaceKey = $"{meeting.RaceDate:yyyy-MM-dd}-{meeting.RaceCourse}-{result.raceNo}",
                            HorseName = entry.horseName,
                            WinOdds = entry.winOdds,
                            Won = entry.placing == 1,
                            ImpliedProb = implied > 0
                                ? (float)(1.0 / entry.winOdds / implied) : 0,
                            OddsRank = oddsRank.GetValueOrDefault(entry.horseId, 99),
                            IsFavourite = oddsRank.GetValueOrDefault(entry.horseId, 99) == 1 ? 1 : 0,
                            Rating = rating,
                            RatingVsTop = rating - topRating,
                            RatingVsAvg = rating - avgRating,
                            Draw = entry.draw,
                            DrawPercentile = result.entries.Count > 0
                                ? (float)entry.draw / result.entries.Count : 0,
                            FieldSize = result.entries.Count,
                            Age = ParseFloat(cardEntry.age),
                            TakeWeight = weight,
                            WeightVsTop = weight - topWeight,
                            Distance = ParseFloat(card.distance),
                            IsShaTin = meeting.RaceCourse == "ST" ? 1 : 0,
                            HorsePriorStarts = horse.Starts,
                            HorsePriorWinRate = Rate(horse.Wins, horse.Starts),
                            HorsePriorPlaceRate = Rate(horse.Places, horse.Starts),
                            DaysSinceLastRun = horse.Starts == 0
                                ? 999 : (float)(meeting.RaceDate - horse.Last).TotalDays,
                            JockeyPriorWinRate = Rate(jockey.Wins, jockey.Starts),
                            TrainerPriorWinRate = Rate(trainer.Wins, trainer.Starts),
                            ComboPriorWinRate = Rate(combo.Wins, combo.Starts)
                        };
                        meetingRows.Add((row, entry.horseId, entry.jockeyId,
                            entry.trainerId, entry.placing <= 3));
                    }
                }

                rows.AddRange(meetingRows.Select(m => m.Row));

                // History updates only after the whole meeting is featurized,
                // so same-day races cannot leak into each other.
                foreach (var (row, horseId, jockeyId, trainerId, placed) in meetingRows)
                {
                    horseHistory.TryGetValue(horseId, out var horse);
                    horseHistory[horseId] = (horse.Starts + 1,
                        horse.Wins + (row.Won ? 1 : 0),
                        horse.Places + (placed ? 1 : 0), row.RaceDate);
                    Bump(jockeyHistory, jockeyId, row.Won);
                    Bump(trainerHistory, trainerId, row.Won);
                    Bump(comboHistory, jockeyId + "|" + trainerId, row.Won);
                }
            }

            return rows;

            static float ParseFloat(string? value) =>
                float.TryParse(value, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                    ? parsed : 0;

            static float Rate(int wins, int starts) =>
                starts == 0 ? 0 : (float)wins / starts;

            static void Bump(Dictionary<string, (int Starts, int Wins)> history,
                string key, bool won)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    return;
                }

                history.TryGetValue(key, out var current);
                history[key] = (current.Starts + 1, current.Wins + (won ? 1 : 0));
            }
        }
    }
}
