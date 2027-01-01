namespace JCDataExtractor.Application
{
    public record HorseSummary(
        string Id, string Name, string BrandNo, string Trainer,
        int Appearances, int Wins, DateTime LastSeen, string LastRating);

    public record PersonSummary(
        string Id, string Name, int Appearances, int Wins, DateTime LastSeen);

    public record HorseAppearance(
        DateTime RaceDate, string RaceCourse, int RaceNo, string SnapshotId,
        string Jockey, string Trainer, string Rating, string Draw,
        int? Placing, double? WinOdds);

    /// <summary>
    /// Aggregates horses/jockeys/trainers across all imported snapshots, so
    /// entity screens work from imported data without touching HKJC.
    /// Latest snapshot per meeting wins. Archived results supply runners
    /// when a race's pre-race card is no longer available.
    /// </summary>
    public class EntityIndex
    {
        private readonly ISnapshotStore _store;

        public EntityIndex(ISnapshotStore store) => _store = store;

        private record IndexedRunner(
            int RaceNo, string HorseId, string HorseName, string BrandNo,
            string Jockey, string JockeyId, string Trainer, string TrainerId,
            string Rating, string Draw, int? Placing, double? WinOdds);

        private static IEnumerable<IndexedRunner> Runners(MeetingSnapshot snapshot)
        {
            foreach (var number in snapshot.RaceNumbers)
            {
                var card = snapshot.Cards.FirstOrDefault(card => card.raceNo == number);
                var result = snapshot.RaceResults.FirstOrDefault(result => result.raceNo == number);
                if (card != null)
                {
                    foreach (var entry in card.RaceCardEntries)
                    {
                        var placing = result?.entries.FirstOrDefault(item =>
                            string.Equals(item.horseId, entry.horseId, StringComparison.OrdinalIgnoreCase));
                        yield return new IndexedRunner(number, entry.horseId, entry.horseName, entry.brandNo,
                            entry.jockey, entry.jockeyId, entry.trainer, entry.trainerId, entry.rating,
                            entry.draw, placing?.placing, placing?.winOdds);
                    }
                }
                else if (result != null)
                {
                    foreach (var entry in result.entries)
                    {
                        yield return new IndexedRunner(number, entry.horseId, entry.horseName, "",
                            entry.jockey, entry.jockeyId, entry.trainer, entry.trainerId, "",
                            entry.draw.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            entry.placing, entry.winOdds);
                    }
                }
            }
        }

        private async Task<List<(string Id, MeetingSnapshot Snapshot)>> LoadAllAsync(
            CancellationToken cancellationToken)
        {
            var snapshots = new List<(string, MeetingSnapshot)>();
            foreach (var run in await _store.ListAsync(cancellationToken))
            {
                var snapshot = await _store.LoadAsync(run.Id, cancellationToken);
                if (snapshot != null)
                {
                    snapshots.Add((run.Id, snapshot));
                }
            }

            // ListAsync is newest-first; keep only the latest capture per meeting.
            return snapshots
                .GroupBy(item => (item.Item2.RaceDate, item.Item2.RaceCourse))
                .Select(group => group.First())
                .ToList();
        }

        public async Task<IReadOnlyList<HorseSummary>> HorsesAsync(
            CancellationToken cancellationToken = default)
        {
            var horses = new Dictionary<string, HorseSummary>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, snapshot) in await LoadAllAsync(cancellationToken))
            {
                var wins = snapshot.RaceResults
                    .SelectMany(result => result.entries)
                    .Where(entry => entry.placing == 1)
                    .Select(entry => entry.horseId)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var entry in Runners(snapshot))
                {
                    if (string.IsNullOrWhiteSpace(entry.HorseId))
                    {
                        continue;
                    }

                    horses.TryGetValue(entry.HorseId, out var existing);
                    var lastSeen = existing == null || snapshot.RaceDate > existing.LastSeen
                        ? snapshot.RaceDate : existing.LastSeen;
                    horses[entry.HorseId] = new HorseSummary(
                        entry.HorseId,
                        entry.HorseName,
                        entry.BrandNo,
                        snapshot.RaceDate >= (existing?.LastSeen ?? DateTime.MinValue)
                            ? entry.Trainer : existing!.Trainer,
                        (existing?.Appearances ?? 0) + 1,
                        (existing?.Wins ?? 0) + (wins.Contains(entry.HorseId) ? 1 : 0),
                        lastSeen,
                        snapshot.RaceDate >= (existing?.LastSeen ?? DateTime.MinValue)
                            ? entry.Rating : existing!.LastRating);
                }
            }

            return horses.Values.OrderBy(horse => horse.Name).ToList();
        }

        public async Task<IReadOnlyList<HorseAppearance>> HorseAppearancesAsync(
            string horseId, CancellationToken cancellationToken = default)
        {
            var appearances = new List<HorseAppearance>();
            foreach (var (id, snapshot) in await LoadAllAsync(cancellationToken))
            {
                foreach (var entry in Runners(snapshot).Where(entry =>
                             string.Equals(entry.HorseId, horseId, StringComparison.OrdinalIgnoreCase)))
                {
                    appearances.Add(new HorseAppearance(
                        snapshot.RaceDate, snapshot.RaceCourse, entry.RaceNo, id,
                        entry.Jockey, entry.Trainer, entry.Rating, entry.Draw,
                        entry.Placing, entry.WinOdds));
                }
            }

            return appearances.OrderByDescending(a => a.RaceDate).ToList();
        }

        public async Task<IReadOnlyList<PersonSummary>> JockeysAsync(
            CancellationToken cancellationToken = default) =>
            await PeopleAsync(isJockey: true, cancellationToken);

        public async Task<IReadOnlyList<PersonSummary>> TrainersAsync(
            CancellationToken cancellationToken = default) =>
            await PeopleAsync(isJockey: false, cancellationToken);

        private async Task<IReadOnlyList<PersonSummary>> PeopleAsync(
            bool isJockey, CancellationToken cancellationToken)
        {
            var people = new Dictionary<string, PersonSummary>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, snapshot) in await LoadAllAsync(cancellationToken))
            {
                var winnerIds = snapshot.RaceResults
                    .SelectMany(result => result.entries)
                    .Where(entry => entry.placing == 1)
                    .Select(entry => isJockey ? entry.jockeyId : entry.trainerId)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var entry in Runners(snapshot))
                {
                    var id = isJockey ? entry.JockeyId : entry.TrainerId;
                    var name = isJockey ? entry.Jockey : entry.Trainer;
                    if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name))
                    {
                        continue;
                    }

                    people.TryGetValue(id, out var existing);
                    people[id] = new PersonSummary(
                        id, name,
                        (existing?.Appearances ?? 0) + 1,
                        (existing?.Wins ?? 0) + (winnerIds.Contains(id) ? 1 : 0),
                        existing == null || snapshot.RaceDate > existing.LastSeen
                            ? snapshot.RaceDate : existing.LastSeen);
                }
            }

            return people.Values.OrderBy(person => person.Name).ToList();
        }
    }
}
