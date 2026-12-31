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
    /// Latest snapshot per meeting wins for entries; results add placings.
    /// </summary>
    public class EntityIndex
    {
        private readonly ISnapshotStore _store;

        public EntityIndex(ISnapshotStore store) => _store = store;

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

                foreach (var entry in snapshot.Cards.SelectMany(card => card.RaceCardEntries))
                {
                    if (string.IsNullOrWhiteSpace(entry.horseId))
                    {
                        continue;
                    }

                    horses.TryGetValue(entry.horseId, out var existing);
                    var lastSeen = existing == null || snapshot.RaceDate > existing.LastSeen
                        ? snapshot.RaceDate : existing.LastSeen;
                    horses[entry.horseId] = new HorseSummary(
                        entry.horseId,
                        entry.horseName,
                        entry.brandNo,
                        snapshot.RaceDate >= (existing?.LastSeen ?? DateTime.MinValue)
                            ? entry.trainer : existing!.Trainer,
                        (existing?.Appearances ?? 0) + 1,
                        (existing?.Wins ?? 0) + (wins.Contains(entry.horseId) ? 1 : 0),
                        lastSeen,
                        snapshot.RaceDate >= (existing?.LastSeen ?? DateTime.MinValue)
                            ? entry.rating : existing!.LastRating);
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
                foreach (var card in snapshot.Cards)
                {
                    var entry = card.RaceCardEntries.FirstOrDefault(e =>
                        string.Equals(e.horseId, horseId, StringComparison.OrdinalIgnoreCase));
                    if (entry == null)
                    {
                        continue;
                    }

                    var result = snapshot.RaceResults
                        .FirstOrDefault(r => r.raceNo == card.raceNo)?.entries
                        .FirstOrDefault(e => string.Equals(
                            e.horseId, horseId, StringComparison.OrdinalIgnoreCase));
                    appearances.Add(new HorseAppearance(
                        snapshot.RaceDate, snapshot.RaceCourse, card.raceNo, id,
                        entry.jockey, entry.trainer, entry.rating, entry.draw,
                        result?.placing, result?.winOdds));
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

                foreach (var entry in snapshot.Cards.SelectMany(card => card.RaceCardEntries))
                {
                    var id = isJockey ? entry.jockeyId : entry.trainerId;
                    var name = isJockey ? entry.jockey : entry.trainer;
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
