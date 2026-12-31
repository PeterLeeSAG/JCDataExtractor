using JCDataExtractor.Models;
using JCDataExtractor.Services;

namespace JCDataExtractor.Application
{
    /// <summary>
    /// Builds a meeting snapshot from HKJC. Extracted from the console
    /// Program.cs so the console and the web UI share one import pipeline.
    /// Every dataset fetch uses the partial-snapshot pattern: one failure
    /// records a MissingData entry instead of aborting the whole run.
    /// </summary>
    public class MeetingImportService
    {
        public async Task<MeetingSnapshot> ImportAsync(
            DateTime raceDate,
            string course,
            IProgress<ImportProgress>? progress = null,
            CancellationToken cancellationToken = default,
            ImportOptions? options = null)
        {
            options ??= ImportOptions.Default;
            options.Validate();
            course = course.Trim().ToUpperInvariant();
            var snapshot = new MeetingSnapshot
            {
                CapturedAt = DateTimeOffset.Now,
                RaceDate = raceDate.Date,
                RaceCourse = course,
                IsPastMeeting = raceDate.Date < DateTime.Today
            };
            snapshot.CurrentOnlyDataIncluded = !snapshot.IsPastMeeting;

            // Some datasets only exist for the current/upcoming meeting
            // (current-season rankings and favourite/challenge stats,
            // next-meeting draw stats, latest barrier trials and horse
            // updates). Including them in a past meeting's snapshot would
            // mislabel current data as that meeting's, so skip and record.
            if (snapshot.IsPastMeeting)
            {
                snapshot.MissingData.Add(
                    "current-only data (rankings, draw stats, favourite/challenge statistics, " +
                    "barrier trials, latest horse updates): not included for a past meeting");
            }

            async Task<T?> TryFetch<T>(string name, Func<Task<T>> fetch) where T : class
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
                    snapshot.MissingData.Add($"{name}: {exception.Message}");
                    progress?.Report(new ImportProgress(name, false, exception.Message));
                    return null;
                }
                finally
                {
                    // Stopper: pause after each batch so requests to the
                    // HKJC website are never fired back-to-back. The pause
                    // is cancellation-aware, so Stop interrupts it at once.
                    var pause = options.BatchDelay;
                    if (options.BatchDelayJitter > TimeSpan.Zero)
                    {
                        pause += TimeSpan.FromMilliseconds(
                            (Random.Shared.NextDouble() * 2 - 1) *
                            options.BatchDelayJitter.TotalMilliseconds);
                    }

                    if (pause > TimeSpan.Zero)
                    {
                        await Task.Delay(pause, cancellationToken);
                    }
                }
            }

            snapshot.Cards = await TryFetch("race cards",
                () => WebDataService.GetRaceCardsForMeeting(raceDate, course)) ?? snapshot.Cards;

            var lean = options.Profile == ImportProfile.Lean;
            if (lean)
            {
                snapshot.MissingData.Add(
                    "lean backfill profile: only race cards and results imported");
            }

            if (!lean && !snapshot.IsPastMeeting)
            {
                snapshot.JockeyRanking = await TryFetch("jockey ranking",
                    () => WebDataService.GetJockeyRankingTable("Current")) ?? snapshot.JockeyRanking;
                snapshot.TrainerRanking = await TryFetch("trainer ranking",
                    () => WebDataService.GetTrainerRankingTable("Current")) ?? snapshot.TrainerRanking;
                snapshot.DrawStats = await TryFetch("draw stats",
                    () => WebDataService.GetDrawStatsList()) ?? snapshot.DrawStats;
            }

            if (!lean)
            {
            snapshot.RaceEntries = await TryFetch("race entries",
                () => WebDataService.GetRaceEntryMeeting(raceDate, course));
            snapshot.JockeyRideSchedule = await TryFetch("jockey rides",
                () => WebDataService.GetJockeyRideSchedule(raceDate, course));
            snapshot.TrainerEntrySchedule = await TryFetch("trainer entries",
                () => WebDataService.GetTrainerEntrySchedule(raceDate, course));
            snapshot.TrackworkMeeting = await TryFetch("trackwork",
                () => WebDataService.GetTrackworkMeeting(raceDate, course, 1));
            snapshot.VeterinaryRecords = await TryFetch("veterinary records",
                () => WebDataService.GetVeterinaryRecords(raceDate, course, 1));
            snapshot.ExceptionalFactors = await TryFetch("exceptional factors",
                () => WebDataService.GetExceptionalFactors(raceDate, course, 1));
            snapshot.FormLineReport = await TryFetch("form line",
                () => WebDataService.GetFormLineReport(raceDate, course, 1));
            snapshot.RaceFixture = await TryFetch("fixture",
                () => WebDataService.GetRaceFixture(raceDate.Year, raceDate.Month));

            if (!lean && !snapshot.IsPastMeeting)
            {
                snapshot.BarrierTrialMeeting = await TryFetch("barrier trials",
                    () => WebDataService.GetBarrierTrialMeeting());
                // Paired fetches are separate so one failure cannot mask the
                // other dataset as missing while it is present, or vice versa.
                snapshot.JockeyFavouriteStats = await TryFetch("jockey favourite statistics",
                    () => WebDataService.GetJockeyFavouriteStatistics("Current"));
                snapshot.TrainerFavouriteStats = await TryFetch("trainer favourite statistics",
                    () => WebDataService.GetTrainerFavouriteStatistics("Current"));
                snapshot.LatestHorseUpdates = await TryFetch("latest horse updates",
                    () => WebDataService.GetLatestHorseUpdates("List/dstr"));
                snapshot.JockeyChallengeStats = await TryFetch("jockey challenge statistics",
                    () => WebDataService.GetJockeyChallengeStatistics(raceDate));
                snapshot.TrainerChallengeStats = await TryFetch("trainer challenge statistics",
                    () => WebDataService.GetTrainerChallengeStatistics(raceDate));
            }

            snapshot.DeclaredStarterVeterinaryRecords = await TryFetch(
                "declared starter veterinary records",
                () => WebDataService.GetDeclaredStarterVeterinaryRecords(raceDate, course));
            }

            foreach (var card in lean ? Enumerable.Empty<JCDataExtractor.Models.RaceCard>() : snapshot.Cards)
            {
                var odds = await TryFetch($"race {card.raceNo} odds",
                    () => WebDataService.GetRaceOdds(raceDate, course, card.raceNo));
                if (odds != null)
                {
                    snapshot.RaceOdds.Add(odds);
                }
            }

            if (raceDate.Date <= DateTime.Today)
            {
                foreach (var card in snapshot.Cards)
                {
                    var result = await TryFetch($"race {card.raceNo} result",
                        () => WebDataService.GetRaceResult(raceDate, course, card.raceNo));
                    if (result != null)
                    {
                        snapshot.RaceResults.Add(result);
                    }
                }

                if (!lean)
                {
                    snapshot.RaceReportFull = await TryFetch("race report",
                        () => WebDataService.GetRaceReportFull(raceDate, course));
                }
            }

            return snapshot;
        }

        /// <summary>Search forward for the next published race meeting.</summary>
        public async Task<(DateTime Date, string Course)?> FindNextRaceMeetingAsync(
            DateTime fromDate, string preferredCourse,
            ImportOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            options ??= ImportOptions.Default;
            options.Validate();
            var courses = preferredCourse is "ST" or "HV"
                ? new[] { preferredCourse }
                : new[] { "ST", "HV" };

            for (var offset = 0; offset <= 14; offset++)
            {
                var candidate = fromDate.Date.AddDays(offset);
                foreach (var course in courses.Concat(new[] { "ST", "HV" })
                             .Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        await WebDataService.GetRaceCard(candidate, course, 1);
                        return (candidate, course);
                    }
                    catch (Exception exception) when (
                        exception is HkjcNoInformationException || exception is HttpRequestException)
                    {
                        // Keep searching for the next published race card.
                    }

                    // Stopper between probe batches, same as the import.
                    var pause = options.BatchDelay;
                    if (options.BatchDelayJitter > TimeSpan.Zero)
                    {
                        pause += TimeSpan.FromMilliseconds(
                            (Random.Shared.NextDouble() * 2 - 1) *
                            options.BatchDelayJitter.TotalMilliseconds);
                    }

                    if (pause > TimeSpan.Zero)
                    {
                        await Task.Delay(pause, cancellationToken);
                    }
                }
            }

            return null;
        }
    }
}
