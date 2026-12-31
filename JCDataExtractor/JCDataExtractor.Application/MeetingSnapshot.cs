using JCDataExtractor.Models;

namespace JCDataExtractor.Application
{
    /// <summary>
    /// Typed meeting snapshot shared by the console app and the web UI.
    /// Serialized with camelCase property names, matching the JSON the
    /// console has always written.
    /// </summary>
    public class MeetingSnapshot
    {
        public DateTimeOffset CapturedAt { get; set; }
        public DateTime RaceDate { get; set; }
        public string RaceCourse { get; set; } = string.Empty;
        public bool IsPastMeeting { get; set; }
        public bool CurrentOnlyDataIncluded { get; set; }
        public List<RaceCard> Cards { get; set; } = new();
        public List<RaceResult> RaceResults { get; set; } = new();
        public List<RaceOdds> RaceOdds { get; set; } = new();
        public List<JockeyRaceRow> JockeyRanking { get; set; } = new();
        public List<TrainerRaceRow> TrainerRanking { get; set; } = new();
        public List<DrawStats> DrawStats { get; set; } = new();
        public RaceEntryMeeting? RaceEntries { get; set; }
        public JockeyRideSchedule? JockeyRideSchedule { get; set; }
        public TrainerEntrySchedule? TrainerEntrySchedule { get; set; }
        public TrackworkMeeting? TrackworkMeeting { get; set; }
        public List<VeterinaryRecord>? VeterinaryRecords { get; set; }
        public List<ExceptionalFactorEntry>? ExceptionalFactors { get; set; }
        public FormLineReport? FormLineReport { get; set; }
        public RaceReportFull? RaceReportFull { get; set; }
        public BarrierTrialMeeting? BarrierTrialMeeting { get; set; }
        public RaceFixture? RaceFixture { get; set; }
        public List<FavouriteStatistics>? JockeyFavouriteStats { get; set; }
        public List<FavouriteStatistics>? TrainerFavouriteStats { get; set; }
        public List<HorseLatestUpdate>? LatestHorseUpdates { get; set; }
        public List<ChallengePersonStatistics>? JockeyChallengeStats { get; set; }
        public List<ChallengePersonStatistics>? TrainerChallengeStats { get; set; }
        public List<DeclaredStarterVeterinaryRecord>? DeclaredStarterVeterinaryRecords { get; set; }
        public List<string> MissingData { get; set; } = new();

        public string Status => Cards.Count == 0 ? "Failed"
            : MissingData.Count > 0 ? "Partial" : "Complete";
    }

    /// <summary>Options for an import run.</summary>
    public enum ImportProfile
    {
        /// <summary>All datasets (normal import).</summary>
        Full,

        /// <summary>
        /// Race cards + results only, for historical ML backfill: about
        /// 11 batches per meeting instead of ~37, so far less HKJC traffic.
        /// </summary>
        Lean
    }

    public class ImportOptions
    {
        public ImportProfile Profile { get; set; } = ImportProfile.Full;

        /// <summary>Random +/- jitter added to the stopper pause.</summary>
        public TimeSpan BatchDelayJitter { get; set; } = TimeSpan.Zero;

        /// <summary>
        /// Stopper (pause) applied after each dataset batch fetched from the
        /// HKJC website, so an import does not fire requests back-to-back.
        /// Set to <see cref="TimeSpan.Zero"/> to disable.
        /// </summary>
        public TimeSpan BatchDelay { get; set; } = TimeSpan.FromMilliseconds(500);

        public static ImportOptions Default => new();

        internal void Validate()
        {
            if (BatchDelayJitter < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(BatchDelayJitter), BatchDelayJitter, "Jitter cannot be negative.");
            }

            if (BatchDelay < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(BatchDelay), BatchDelay, "Batch delay cannot be negative.");
            }
        }
    }

    /// <summary>One dataset step reported while an import runs.</summary>
    public record ImportProgress(string Dataset, bool Succeeded, string? Detail = null);
}
