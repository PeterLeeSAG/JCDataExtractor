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
    /// Persistence for imported snapshot versions. The application uses
    /// SqlSnapshotStore; JSON files remain available for migration and tests.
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
                     $"-{snapshot.CapturedAt:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
            var path = Path.Combine(_directory, id + ".json");
            var json = JsonSerializer.Serialize(snapshot, JsonOptions);
            // Write via a temp file so a crash cannot truncate a good snapshot.
            var tempPath = path + ".tmp";
            try
            {
                await File.WriteAllTextAsync(tempPath, json, cancellationToken);
                File.Move(tempPath, path);
            }
            finally
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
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
                    snapshot.RaceNumbers.Count(),
                    snapshot.RaceNumbers.Sum(number =>
                        snapshot.Cards.FirstOrDefault(card => card.raceNo == number)?.RaceCardEntries?.Count
                        ?? snapshot.RaceResults.FirstOrDefault(result => result.raceNo == number)?.entries.Count ?? 0),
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
