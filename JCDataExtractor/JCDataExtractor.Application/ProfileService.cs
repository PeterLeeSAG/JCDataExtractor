using JCDataExtractor.Models;
using JCDataExtractor.Services;

namespace JCDataExtractor.Application
{
    public record HorseProfile(
        Horse? Record,
        IReadOnlyList<HorseRatingRecord> RatingRecords,
        IReadOnlyList<HorsePerformanceRecord> PerformanceRecords,
        IReadOnlyList<HorseTrackworkRecord> TrackworkRecords,
        IReadOnlyList<HorseVeterinaryRecord> VeterinaryRecords,
        IReadOnlyList<HorseMovementRecord> MovementRecords,
        IReadOnlyList<string> MissingData);

    public record JockeyProfileData(
        JockeyProfile? Profile,
        JockeyWinStatistics? WinStatistics,
        IReadOnlyList<RidingRecord> RidingRecords,
        IReadOnlyList<string> MissingData)
    {
        public JockeyWinStatistics? PreviousWinStatistics { get; init; }
        public IReadOnlyList<RidingRecord> PreviousRidingRecords { get; init; } = Array.Empty<RidingRecord>();
    }

    public record TrainerProfileData(
        TrainerProfile? Profile,
        TrainerWinStatistics? WinStatistics,
        IReadOnlyList<RunnerRecord> RunnerRecords,
        IReadOnlyList<string> MissingData)
    {
        public TrainerWinStatistics? PreviousWinStatistics { get; init; }
        public IReadOnlyList<RunnerRecord> PreviousRunnerRecords { get; init; } = Array.Empty<RunnerRecord>();
    }

    /// <summary>
    /// Saved profiles and live refresh from HKJC, using the same partial-fetch pattern
    /// and per-batch stopper as the meeting import: one failed dataset is
    /// recorded in MissingData, and requests are never fired back-to-back.
    /// </summary>
    public class ProfileService
    {
        private readonly IEntityProfileStore? _store;

        public ProfileService(IEntityProfileStore? store = null) => _store = store;

        public Task<HorseProfile?> LoadHorseProfileAsync(string id) =>
            _store?.LoadAsync<HorseProfile>(RacingEntityKind.Horse, id) ?? Task.FromResult<HorseProfile?>(null);
        public Task<JockeyProfileData?> LoadJockeyProfileAsync(string id) =>
            _store?.LoadAsync<JockeyProfileData>(RacingEntityKind.Jockey, id) ?? Task.FromResult<JockeyProfileData?>(null);
        public Task<TrainerProfileData?> LoadTrainerProfileAsync(string id) =>
            _store?.LoadAsync<TrainerProfileData>(RacingEntityKind.Trainer, id) ?? Task.FromResult<TrainerProfileData?>(null);

        public Task<HorseProfile> GetHorseProfileAsync(
            string horseId, IProgress<ImportProgress>? progress = null,
            CancellationToken cancellationToken = default, ImportOptions? options = null, bool refresh = false,
            ProfileImportContext? context = null) =>
            GetOrFetchAsync(RacingEntityKind.Horse, horseId,
                () => FetchHorseProfileAsync(horseId, progress, cancellationToken, options), refresh, cancellationToken, context, options);

        public Task<JockeyProfileData> GetJockeyProfileAsync(
            string jockeyId, IProgress<ImportProgress>? progress = null,
            CancellationToken cancellationToken = default, ImportOptions? options = null, bool refresh = false,
            ProfileImportContext? context = null) =>
            GetOrFetchAsync(RacingEntityKind.Jockey, jockeyId,
                () => FetchJockeyProfileAsync(jockeyId, progress, cancellationToken, options), refresh, cancellationToken, context, options);

        public Task<TrainerProfileData> GetTrainerProfileAsync(
            string trainerId, IProgress<ImportProgress>? progress = null,
            CancellationToken cancellationToken = default, ImportOptions? options = null, bool refresh = false,
            ProfileImportContext? context = null) =>
            GetOrFetchAsync(RacingEntityKind.Trainer, trainerId,
                () => FetchTrainerProfileAsync(trainerId, progress, cancellationToken, options), refresh, cancellationToken, context, options);

        private Task<T> GetOrFetchAsync<T>(RacingEntityKind kind, string id, Func<Task<T>> fetch,
            bool refresh, CancellationToken cancellationToken, ProfileImportContext? context, ImportOptions? options) where T : class
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            options?.Validate();
            cancellationToken.ThrowIfCancellationRequested();
            return _store == null ? fetch() : _store.GetOrFetchAsync(kind, id, fetch, refresh, cancellationToken, context);
        }

        private static async Task<T?> TryFetch<T>(
            string name, Func<Task<T>> fetch, List<string> missingData,
            IProgress<ImportProgress>? progress, ImportOptions options,
            CancellationToken cancellationToken) where T : class
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var result = await fetch();
                progress?.Report(new ImportProgress(name, true));
                return result;
            }
            catch (Exception exception) when (
                exception is HkjcNoInformationException || exception is HttpRequestException)
            {
                missingData.Add($"{name}: {exception.Message}");
                progress?.Report(new ImportProgress(name, false, exception.Message));
                return null;
            }
            finally
            {
                if (options.BatchDelay > TimeSpan.Zero)
                {
                    await Task.Delay(options.BatchDelay, cancellationToken);
                }
            }
        }

        private async Task<HorseProfile> FetchHorseProfileAsync(
            string horseId, IProgress<ImportProgress>? progress = null,
            CancellationToken cancellationToken = default, ImportOptions? options = null)
        {
            options ??= ImportOptions.Default;
            options.Validate();
            var missing = new List<string>();

            var record = await TryFetch("horse record",
                async () =>
                {
                    var horse = await WebDataService.GetHorseRecord(horseId);
                    return horse.Item2 ? horse.Item1
                        : throw new HkjcNoInformationException($"HKJC returned no horse record for {horseId}.");
                },
                missing, progress, options, cancellationToken);
            var ratings = await TryFetch("rating records",
                () => WebDataService.GetHorseRatingRecords(horseId),
                missing, progress, options, cancellationToken);
            var performance = await TryFetch("performance records",
                () => WebDataService.GetHorsePerformanceRecords(horseId),
                missing, progress, options, cancellationToken);
            var trackwork = await TryFetch("trackwork records",
                () => WebDataService.GetHorseTrackworkRecords(horseId),
                missing, progress, options, cancellationToken);
            var veterinary = await TryFetch("veterinary records",
                () => WebDataService.GetHorseVeterinaryRecords(horseId),
                missing, progress, options, cancellationToken);
            var movement = await TryFetch("movement records",
                () => WebDataService.GetHorseMovementRecords(horseId),
                missing, progress, options, cancellationToken);

            return new HorseProfile(
                record,
                ratings ?? new List<HorseRatingRecord>(),
                performance ?? new List<HorsePerformanceRecord>(),
                trackwork ?? new List<HorseTrackworkRecord>(),
                veterinary ?? new List<HorseVeterinaryRecord>(),
                movement ?? new List<HorseMovementRecord>(),
                missing);
        }

        private async Task<JockeyProfileData> FetchJockeyProfileAsync(
            string jockeyId, IProgress<ImportProgress>? progress = null,
            CancellationToken cancellationToken = default, ImportOptions? options = null)
        {
            options ??= ImportOptions.Default;
            options.Validate();
            var missing = new List<string>();

            var profile = await TryFetch("jockey profile",
                () => WebDataService.GetJockeyProfile(jockeyId),
                missing, progress, options, cancellationToken);
            var winStats = await TryFetch("win statistics",
                () => WebDataService.GetJockeyWinStatistics(jockeyId),
                missing, progress, options, cancellationToken);
            var riding = await TryFetch("riding records",
                () => WebDataService.GetFullRidingRecords(jockeyId, "Current", options.BatchDelay, cancellationToken),
                missing, progress, options, cancellationToken);
            var previousStats = await TryFetch("previous win statistics",
                () => WebDataService.GetJockeyWinStatistics(jockeyId, "Previous"),
                missing, progress, options, cancellationToken);
            var previousRiding = await TryFetch("previous riding records",
                () => WebDataService.GetFullRidingRecords(jockeyId, "Previous", options.BatchDelay, cancellationToken),
                missing, progress, options, cancellationToken);

            return new JockeyProfileData(
                profile, winStats, riding ?? new List<RidingRecord>(), missing)
            {
                PreviousWinStatistics = previousStats,
                PreviousRidingRecords = previousRiding ?? new List<RidingRecord>()
            };
        }

        private async Task<TrainerProfileData> FetchTrainerProfileAsync(
            string trainerId, IProgress<ImportProgress>? progress = null,
            CancellationToken cancellationToken = default, ImportOptions? options = null)
        {
            options ??= ImportOptions.Default;
            options.Validate();
            var missing = new List<string>();

            var profile = await TryFetch("trainer profile",
                () => WebDataService.GetTrainerProfile(trainerId),
                missing, progress, options, cancellationToken);
            var winStats = await TryFetch("win statistics",
                () => WebDataService.GetTrainerWinStatistics(trainerId),
                missing, progress, options, cancellationToken);
            var runners = await TryFetch("runner records",
                () => WebDataService.GetFullRunnerRecords(trainerId, "Current", options.BatchDelay, cancellationToken),
                missing, progress, options, cancellationToken);
            var previousStats = await TryFetch("previous win statistics",
                () => WebDataService.GetTrainerWinStatistics(trainerId, "Previous"),
                missing, progress, options, cancellationToken);
            var previousRunners = await TryFetch("previous runner records",
                () => WebDataService.GetFullRunnerRecords(trainerId, "Previous", options.BatchDelay, cancellationToken),
                missing, progress, options, cancellationToken);

            return new TrainerProfileData(
                profile, winStats, runners ?? new List<RunnerRecord>(), missing)
            {
                PreviousWinStatistics = previousStats,
                PreviousRunnerRecords = previousRunners ?? new List<RunnerRecord>()
            };
        }
    }
}
