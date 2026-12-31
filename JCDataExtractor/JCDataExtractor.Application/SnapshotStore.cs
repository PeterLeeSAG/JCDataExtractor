using System.Text.Json;

namespace JCDataExtractor.Application
{
    /// <summary>Summary of one stored import, for list/dashboard screens.</summary>
    public record ImportRunSummary(
        string Id,
        DateTime RaceDate,
        string RaceCourse,
        DateTimeOffset CapturedAt,
        string Status,
        int RaceCount,
        int EntryCount,
        int ResultCount,
        int OddsCount,
        int MissingCount);

    /// <summary>
    /// Persistence for imported snapshots. Phase 1 ships a JSON-file store
    /// (one file per import run, the same format the console writes) so the
    /// UI works before the SQL Server decision; a Dapper/SQL Server store
    /// can implement this interface later without UI changes.
    /// </summary>
    public interface ISnapshotStore
    {
        Task<string> SaveAsync(MeetingSnapshot snapshot, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<ImportRunSummary>> ListAsync(CancellationToken cancellationToken = default);
        Task<MeetingSnapshot?> LoadAsync(string id, CancellationToken cancellationToken = default);
    }

    public class JsonSnapshotStore : ISnapshotStore
    {
        public static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true
        };

        private readonly string _directory;

        public JsonSnapshotStore(string directory)
        {
            _directory = directory;
        }

        public async Task<string> SaveAsync(
            MeetingSnapshot snapshot, CancellationToken cancellationToken = default)
        {
            Directory.CreateDirectory(_directory);
            var id = $"hkjc-{snapshot.RaceDate:yyyyMMdd}-{snapshot.RaceCourse}" +
                     $"-{snapshot.CapturedAt:yyyyMMddHHmmss}";
            var path = Path.Combine(_directory, id + ".json");
            var json = JsonSerializer.Serialize(snapshot, JsonOptions);
            // Write via a temp file so a crash cannot truncate a good snapshot.
            var tempPath = path + ".tmp";
            await File.WriteAllTextAsync(tempPath, json, cancellationToken);
            File.Move(tempPath, path, overwrite: true);
            return id;
        }

        public async Task<IReadOnlyList<ImportRunSummary>> ListAsync(
            CancellationToken cancellationToken = default)
        {
            if (!Directory.Exists(_directory))
            {
                return Array.Empty<ImportRunSummary>();
            }

            var summaries = new List<ImportRunSummary>();
            foreach (var path in Directory.EnumerateFiles(_directory, "*.json"))
            {
                var snapshot = await LoadFileAsync(path, cancellationToken);
                if (snapshot == null)
                {
                    continue;
                }

                summaries.Add(new ImportRunSummary(
                    Path.GetFileNameWithoutExtension(path),
                    snapshot.RaceDate,
                    snapshot.RaceCourse,
                    snapshot.CapturedAt,
                    snapshot.Status,
                    snapshot.Cards.Count,
                    snapshot.Cards.Sum(card => card.RaceCardEntries?.Count ?? 0),
                    snapshot.RaceResults.Count,
                    snapshot.RaceOdds.Count,
                    snapshot.MissingData.Count));
            }

            return summaries
                .OrderByDescending(summary => summary.RaceDate)
                .ThenByDescending(summary => summary.CapturedAt)
                .ToList();
        }

        public async Task<MeetingSnapshot?> LoadAsync(
            string id, CancellationToken cancellationToken = default)
        {
            // Ids are file names we generated; reject anything path-like.
            if (string.IsNullOrWhiteSpace(id) ||
                id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                id.Contains("..", StringComparison.Ordinal))
            {
                return null;
            }

            return await LoadFileAsync(
                Path.Combine(_directory, id + ".json"), cancellationToken);
        }

        private static async Task<MeetingSnapshot?> LoadFileAsync(
            string path, CancellationToken cancellationToken)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var json = await File.ReadAllTextAsync(path, cancellationToken);
                return JsonSerializer.Deserialize<MeetingSnapshot>(json, JsonOptions);
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
