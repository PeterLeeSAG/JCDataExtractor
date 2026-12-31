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
        IReadOnlyList<string> MissingData);

    public record TrainerProfileData(
        TrainerProfile? Profile,
        TrainerWinStatistics? WinStatistics,
        IReadOnlyList<RunnerRecord> RunnerRecords,
        IReadOnlyList<string> MissingData);

    /// <summary>
    /// Live profile refresh from HKJC, using the same partial-fetch pattern
    /// and per-batch stopper as the meeting import: one failed dataset is
    /// recorded in MissingData, and requests are never fired back-to-back.
    /// </summary>
    public class ProfileService
    {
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

        public async Task<HorseProfile> GetHorseProfileAsync(
            string horseId, IProgress<ImportProgress>? progress = null,
            CancellationToken cancellationToken = default, ImportOptions? options = null)
        {
            options ??= ImportOptions.Default;
            options.Validate();
            var missing = new List<string>();

            var record = await TryFetch("horse record",
                async () => (await WebDataService.GetHorseRecord(horseId)).Item1,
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

        public async Task<JockeyProfileData> GetJockeyProfileAsync(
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
                () => WebDataService.GetFullRidingRecords(jockeyId, "Current"),
                missing, progress, options, cancellationToken);

            return new JockeyProfileData(
                profile, winStats, riding ?? new List<RidingRecord>(), missing);
        }

        public async Task<TrainerProfileData> GetTrainerProfileAsync(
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
                () => WebDataService.GetFullRunnerRecords(trainerId, "Current"),
                missing, progress, options, cancellationToken);

            return new TrainerProfileData(
                profile, winStats, runners ?? new List<RunnerRecord>(), missing);
        }
    }
}
