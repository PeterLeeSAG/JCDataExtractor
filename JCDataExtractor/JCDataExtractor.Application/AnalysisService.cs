namespace JCDataExtractor.Application
{
    public record AnalysisFilter(string? Course = null, string? Distance = null);

    public record DrawBiasRow(
        int Draw, int Runners, int Wins, int Places,
        double WinPercent, double PlacePercent, double RoiPercent);

    public record ComboRow(
        string Jockey, string Trainer, int Rides, int Wins,
        double WinPercent, double RoiPercent);

    public record FavouriteRow(
        string OddsBand, int Races, int Wins, int Places,
        double WinPercent, double RoiPercent);

    public record RatingMovementRow(
        string HorseId, string HorseName, int Appearances,
        int FirstRating, int LastRating, int Change,
        DateTime FirstSeen, DateTime LastSeen);

    public record OddsMovementRow(
        DateTime RaceDate, string RaceCourse, int RaceNo, string Combination,
        double FirstOdds, double LastOdds, double ChangePercent,
        DateTimeOffset FirstCaptured, DateTimeOffset LastCaptured);

    public record AnalysisCoverage(
        int Meetings, int RacesWithResults, int Runners, DateTime? From, DateTime? To);

    /// <summary>
    /// Read-only analysis over imported snapshots (latest capture per
    /// meeting, except odds movement which compares captures). Sample sizes
    /// are always returned with the metrics; ROI is win-pool, $1 level stakes
    /// at final win odds: (sum of winning odds - runners) / runners.
    /// </summary>
    public class AnalysisService
    {
        private readonly ISnapshotStore _store;

        public AnalysisService(ISnapshotStore store) => _store = store;

        private sealed record Runner(
            DateTime RaceDate, string RaceCourse, string Distance, int RaceNo,
            string HorseId, string HorseName, string Jockey, string Trainer,
            int Draw, int Rating, int Placing, double WinOdds);

        private async Task<List<MeetingSnapshot>> LatestPerMeetingAsync(
            CancellationToken cancellationToken)
        {
            var snapshots = new List<MeetingSnapshot>();
            foreach (var run in await _store.ListAsync(cancellationToken))
            {
                var snapshot = await _store.LoadAsync(run.Id, cancellationToken);
                if (snapshot != null)
                {
                    snapshots.Add(snapshot);
                }
            }

            return snapshots
                .GroupBy(s => (s.RaceDate, s.RaceCourse))
                .Select(g => g.OrderByDescending(s => s.CapturedAt).First())
                .ToList();
        }

        private async Task<List<Runner>> RunnersAsync(
            AnalysisFilter filter, CancellationToken cancellationToken)
        {
            var runners = new List<Runner>();
            foreach (var snapshot in await LatestPerMeetingAsync(cancellationToken))
            {
                if (filter.Course != null &&
                    !string.Equals(snapshot.RaceCourse, filter.Course,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var result in snapshot.RaceResults)
                {
                    var card = snapshot.Cards.FirstOrDefault(c => c.raceNo == result.raceNo);
                    var distance = card?.distance ?? result.distance;
                    if (filter.Distance != null &&
                        !string.Equals(distance, filter.Distance,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    foreach (var entry in result.entries)
                    {
                        var cardEntry = card?.RaceCardEntries.FirstOrDefault(e =>
                            string.Equals(e.horseId, entry.horseId,
                                StringComparison.OrdinalIgnoreCase));
                        int.TryParse(cardEntry?.rating, out var rating);
                        runners.Add(new Runner(
                            snapshot.RaceDate, snapshot.RaceCourse, distance, result.raceNo,
                            entry.horseId, entry.horseName, entry.jockey, entry.trainer,
                            entry.draw, rating, entry.placing, entry.winOdds));
                    }
                }
            }

            return runners;
        }

        public async Task<AnalysisCoverage> CoverageAsync(
            CancellationToken cancellationToken = default)
        {
            var snapshots = await LatestPerMeetingAsync(cancellationToken);
            var runners = await RunnersAsync(new AnalysisFilter(), cancellationToken);
            return new AnalysisCoverage(
                snapshots.Count,
                snapshots.Sum(s => s.RaceResults.Count),
                runners.Count,
                snapshots.Count == 0 ? null : snapshots.Min(s => s.RaceDate),
                snapshots.Count == 0 ? null : snapshots.Max(s => s.RaceDate));
        }

        public async Task<IReadOnlyList<DrawBiasRow>> DrawBiasAsync(
            AnalysisFilter filter, CancellationToken cancellationToken = default)
        {
            var runners = await RunnersAsync(filter, cancellationToken);
            return runners
                .Where(r => r.Draw > 0)
                .GroupBy(r => r.Draw)
                .OrderBy(g => g.Key)
                .Select(g => new DrawBiasRow(
                    g.Key, g.Count(),
                    g.Count(r => r.Placing == 1),
                    g.Count(r => r.Placing <= 3),
                    Percent(g.Count(r => r.Placing == 1), g.Count()),
                    Percent(g.Count(r => r.Placing <= 3), g.Count()),
                    Roi(g)))
                .ToList();
        }

        public async Task<IReadOnlyList<ComboRow>> JockeyTrainerCombosAsync(
            AnalysisFilter filter, int minRides = 3,
            CancellationToken cancellationToken = default)
        {
            var runners = await RunnersAsync(filter, cancellationToken);
            return runners
                .Where(r => r.Jockey != string.Empty && r.Trainer != string.Empty)
                .GroupBy(r => (r.Jockey, r.Trainer))
                .Where(g => g.Count() >= minRides)
                .Select(g => new ComboRow(
                    g.Key.Jockey, g.Key.Trainer, g.Count(),
                    g.Count(r => r.Placing == 1),
                    Percent(g.Count(r => r.Placing == 1), g.Count()),
                    Roi(g)))
                .OrderByDescending(row => row.Wins)
                .ThenByDescending(row => row.WinPercent)
                .ToList();
        }

        public async Task<IReadOnlyList<FavouriteRow>> FavouritePerformanceAsync(
            AnalysisFilter filter, CancellationToken cancellationToken = default)
        {
            var runners = await RunnersAsync(filter, cancellationToken);
            var favourites = runners
                .Where(r => r.WinOdds > 0)
                .GroupBy(r => (r.RaceDate, r.RaceCourse, r.RaceNo))
                .Select(g => g.OrderBy(r => r.WinOdds).First())
                .ToList();

            string Band(double odds) => odds switch
            {
                < 2 => "Odds-on (<2.0)",
                < 3 => "2.0-2.9",
                < 5 => "3.0-4.9",
                _ => "5.0+"
            };

            var rows = new List<FavouriteRow>
            {
                new("All favourites", favourites.Count,
                    favourites.Count(r => r.Placing == 1),
                    favourites.Count(r => r.Placing <= 3),
                    Percent(favourites.Count(r => r.Placing == 1), favourites.Count),
                    Roi(favourites))
            };
            rows.AddRange(favourites
                .GroupBy(r => Band(r.WinOdds))
                .OrderBy(g => g.Min(r => r.WinOdds))
                .Select(g => new FavouriteRow(
                    g.Key, g.Count(),
                    g.Count(r => r.Placing == 1),
                    g.Count(r => r.Placing <= 3),
                    Percent(g.Count(r => r.Placing == 1), g.Count()),
                    Roi(g))));
            return rows;
        }

        public async Task<IReadOnlyList<RatingMovementRow>> RatingMovementAsync(
            CancellationToken cancellationToken = default)
        {
            var byHorse = new Dictionary<string, List<(DateTime Date, string Name, int Rating)>>();
            foreach (var snapshot in await LatestPerMeetingAsync(cancellationToken))
            {
                foreach (var entry in snapshot.Cards.SelectMany(c => c.RaceCardEntries))
                {
                    if (string.IsNullOrWhiteSpace(entry.horseId) ||
                        !int.TryParse(entry.rating, out var rating) || rating <= 0)
                    {
                        continue;
                    }

                    if (!byHorse.TryGetValue(entry.horseId, out var list))
                    {
                        byHorse[entry.horseId] = list = new();
                    }

                    list.Add((snapshot.RaceDate, entry.horseName, rating));
                }
            }

            return byHorse
                .Where(pair => pair.Value.Count >= 2)
                .Select(pair =>
                {
                    var ordered = pair.Value.OrderBy(v => v.Date).ToList();
                    return new RatingMovementRow(
                        pair.Key, ordered[^1].Name, ordered.Count,
                        ordered[0].Rating, ordered[^1].Rating,
                        ordered[^1].Rating - ordered[0].Rating,
                        ordered[0].Date, ordered[^1].Date);
                })
                .OrderByDescending(row => Math.Abs(row.Change))
                .ToList();
        }

        /// <summary>
        /// WIN-pool odds movement between the first and last capture of the
        /// same meeting. Needs the meeting imported at least twice.
        /// </summary>
        public async Task<IReadOnlyList<OddsMovementRow>> OddsMovementAsync(
            CancellationToken cancellationToken = default)
        {
            var snapshots = new List<MeetingSnapshot>();
            foreach (var run in await _store.ListAsync(cancellationToken))
            {
                var snapshot = await _store.LoadAsync(run.Id, cancellationToken);
                if (snapshot != null)
                {
                    snapshots.Add(snapshot);
                }
            }

            var rows = new List<OddsMovementRow>();
            foreach (var meeting in snapshots.GroupBy(s => (s.RaceDate, s.RaceCourse)))
            {
                var captures = meeting.OrderBy(s => s.CapturedAt).ToList();
                if (captures.Count < 2)
                {
                    continue;
                }

                var first = WinOdds(captures[0]);
                var last = WinOdds(captures[^1]);
                foreach (var (key, firstOdds) in first)
                {
                    if (!last.TryGetValue(key, out var lastOdds) ||
                        firstOdds <= 0 || lastOdds <= 0)
                    {
                        continue;
                    }

                    rows.Add(new OddsMovementRow(
                        meeting.Key.RaceDate, meeting.Key.RaceCourse, key.RaceNo,
                        key.Combination, firstOdds, lastOdds,
                        (lastOdds - firstOdds) / firstOdds * 100,
                        captures[0].CapturedAt, captures[^1].CapturedAt));
                }
            }

            return rows.OrderByDescending(r => Math.Abs(r.ChangePercent)).ToList();

            static Dictionary<(int RaceNo, string Combination), double> WinOdds(
                MeetingSnapshot snapshot)
            {
                var odds = new Dictionary<(int, string), double>();
                foreach (var raceOdds in snapshot.RaceOdds)
                {
                    var pool = raceOdds.pools.FirstOrDefault(p =>
                        string.Equals(p.oddsType, "WIN", StringComparison.OrdinalIgnoreCase));
                    if (pool == null)
                    {
                        continue;
                    }

                    foreach (var node in pool.odds)
                    {
                        if (double.TryParse(node.oddsValue,
                                System.Globalization.NumberStyles.Any,
                                System.Globalization.CultureInfo.InvariantCulture,
                                out var value))
                        {
                            odds[(raceOdds.raceNo, node.combination)] = value;
                        }
                    }
                }

                return odds;
            }
        }

        private static double Percent(int part, int total) =>
            total == 0 ? 0 : (double)part / total * 100;

        private static double Roi(IEnumerable<Runner> runners)
        {
            var list = runners.ToList();
            if (list.Count == 0)
            {
                return 0;
            }

            var returned = list.Where(r => r.Placing == 1).Sum(r => r.WinOdds);
            return (returned - list.Count) / list.Count * 100;
        }
    }
}
