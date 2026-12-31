namespace JCDataExtractor.Models
{
    public class RaceFixture
    {
        public int year { get; set; }
        public int month { get; set; }
        public List<RaceFixtureDay> days { get; set; } = new();
    }

    public class RaceFixtureDay
    {
        public DateTime date { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public string raceType { get; set; } = string.Empty;
        public bool hasRaceCard { get; set; }
        public bool hasResults { get; set; }
        public List<RaceFixtureRace> races { get; set; } = new();
    }

    public class RaceFixtureRace
    {
        public int raceNumber { get; set; }
        public int numberOfRaces { get; set; }
        public int distance { get; set; }
        public string raceClass { get; set; } = string.Empty;
        public string ratingRange { get; set; } = string.Empty;
        public string track { get; set; } = string.Empty;
        public string course { get; set; } = string.Empty;
    }

    public class RaceEntryMeeting
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public string raceCourseDescription { get; set; } = string.Empty;
        public List<RaceEntrySection> sections { get; set; } = new();
        public List<RaceEntryRow> trainerRows { get; set; } = new();
    }

    public class RaceEntrySection
    {
        public int sectionNo { get; set; }
        public int raceNo { get; set; }
        public int distance { get; set; }
        public string track { get; set; } = string.Empty;
        public string raceClass { get; set; } = string.Empty;
        public string ratingRange { get; set; } = string.Empty;
    }

    public class RaceEntryRow
    {
        public string trainerId { get; set; } = string.Empty;
        public string trainerName { get; set; } = string.Empty;
        public List<RaceEntryHorse> horses { get; set; } = new();
    }

    public class RaceEntryHorse
    {
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public int raceNo { get; set; }
        public string priorityMark { get; set; } = string.Empty;
        public string importOrReturnMark { get; set; } = string.Empty;
    }

    public class JockeyRideSchedule
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public List<ScheduledRaceHeader> raceHeaders { get; set; } = new();
        public List<JockeyRideRow> jockeyRows { get; set; } = new();
    }

    public class TrainerEntrySchedule
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public List<ScheduledRaceHeader> raceHeaders { get; set; } = new();
        public List<TrainerEntryRow> trainerRows { get; set; } = new();
    }

    public class ScheduledRaceHeader
    {
        public int raceNo { get; set; }
        public string raceClass { get; set; } = string.Empty;
        public int distance { get; set; }
        public string track { get; set; } = string.Empty;
    }

    public class JockeyRideRow
    {
        public string jockeyId { get; set; } = string.Empty;
        public string jockeyName { get; set; } = string.Empty;
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int totalRides { get; set; }
        public List<ScheduledHorse> rides { get; set; } = new();
    }

    public class TrainerEntryRow
    {
        public string trainerId { get; set; } = string.Empty;
        public string trainerName { get; set; } = string.Empty;
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int totalRuns { get; set; }
        public List<ScheduledHorse> entries { get; set; } = new();
    }

    public class ScheduledHorse
    {
        public int raceNo { get; set; }
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
    }

    public class RaceReportFull
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public int raceCount { get; set; }
        public string meetingStartTime { get; set; } = string.Empty;
        public string turfGoing { get; set; } = string.Empty;
        public string awtGoing { get; set; } = string.Empty;
        public string penetrometerReading { get; set; } = string.Empty;
        public string cleggHammerReading { get; set; } = string.Empty;
        public List<string> meetingStewards { get; set; } = new();
        public List<RaceIncidentReport> raceIncidents { get; set; } = new();
    }

    public class RaceIncidentReport
    {
        public int raceNo { get; set; }
        public int raceIndex { get; set; }
        public string raceName { get; set; } = string.Empty;
        public int distance { get; set; }
        public string section { get; set; } = string.Empty;
        public string raceClass { get; set; } = string.Empty;
        public List<RaceIncidentHorse> incidents { get; set; } = new();
    }

    public class RaceIncidentHorse
    {
        public int placing { get; set; }
        public int horseNo { get; set; }
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public int draw { get; set; }
        public string jockeyId { get; set; } = string.Empty;
        public string jockeyName { get; set; } = string.Empty;
        public string incident { get; set; } = string.Empty;
        public string colourImageUrl { get; set; } = string.Empty;
    }

    public class RunningComment
    {
        public int raceNo { get; set; }
        public int placing { get; set; }
        public int horseNo { get; set; }
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public string jockeyId { get; set; } = string.Empty;
        public string jockeyName { get; set; } = string.Empty;
        public string gear { get; set; } = string.Empty;
        public string comment { get; set; } = string.Empty;
    }

    public class ExceptionalFactorEntry
    {
        public int horseNo { get; set; }
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public bool outOfHandicap { get; set; }
        public string wfa { get; set; } = string.Empty;
        public string gear { get; set; } = string.Empty;
        public string tongueTie { get; set; } = string.Empty;
        public string bitChangeFrom { get; set; } = string.Empty;
        public string bitChangeTo { get; set; } = string.Empty;
        public int rating { get; set; }
        public int distance { get; set; }
        public int daysSinceLastRun { get; set; }
        public string newTrainer { get; set; } = string.Empty;
        public DateTime? returnedFromConghuaDate { get; set; }
    }

    public class FormLineReport
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public int raceNo { get; set; }
        public List<FormLineRace> races { get; set; } = new();
    }

    public class FormLineRace
    {
        public DateTime raceDate { get; set; }
        public int raceIndex { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public int distance { get; set; }
        public string raceClass { get; set; } = string.Empty;
        public string course { get; set; } = string.Empty;
        public string going { get; set; } = string.Empty;
        public List<FormLineEntry> entries { get; set; } = new();
    }

    public class FormLineEntry
    {
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public int bodyWeight { get; set; }
        public int rating { get; set; }
        public int draw { get; set; }
        public string jockeyId { get; set; } = string.Empty;
        public string jockeyName { get; set; } = string.Empty;
        public string lastJockeyName { get; set; } = string.Empty;
        public string placing { get; set; } = string.Empty;
        public string finishTime { get; set; } = string.Empty;
        public string margin { get; set; } = string.Empty;
        public double winOdds { get; set; }
        public int weightChange { get; set; }
        public int ratingChange { get; set; }
    }

    public class BarrierTrialMeeting
    {
        public DateTime trialDate { get; set; }
        public string venue { get; set; } = string.Empty;
        public List<BarrierTrialBatch> batches { get; set; } = new();
    }

    public class BarrierTrialBatch
    {
        public int batchNo { get; set; }
        public string venue { get; set; } = string.Empty;
        public string surface { get; set; } = string.Empty;
        public int distance { get; set; }
        public string going { get; set; } = string.Empty;
        public string finishTime { get; set; } = string.Empty;
        public string sectionalTime { get; set; } = string.Empty;
        public string videoUrl { get; set; } = string.Empty;
        public List<BarrierTrialEntry> entries { get; set; } = new();
    }

    public class BarrierTrialEntry
    {
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public string brandNo { get; set; } = string.Empty;
        public string jockeyId { get; set; } = string.Empty;
        public string jockeyName { get; set; } = string.Empty;
        public string trainerId { get; set; } = string.Empty;
        public string trainerName { get; set; } = string.Empty;
        public int draw { get; set; }
        public string gear { get; set; } = string.Empty;
        public string lengthBehind { get; set; } = string.Empty;
        public string runningPosition { get; set; } = string.Empty;
        public string finishTime { get; set; } = string.Empty;
        public string result { get; set; } = string.Empty;
        public string comment { get; set; } = string.Empty;
    }

    public class TrackworkMeeting
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public int raceNo { get; set; }
        public List<TrackworkMeetingHorse> horses { get; set; } = new();
    }

    public class TrackworkMeetingHorse
    {
        public int horseNo { get; set; }
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public string trainerId { get; set; } = string.Empty;
        public string trainerName { get; set; } = string.Empty;
        public string last6Runs { get; set; } = string.Empty;
        public bool isStandby { get; set; }
        public string barrierTrial { get; set; } = string.Empty;
        public string gallop { get; set; } = string.Empty;
        public string trotting { get; set; } = string.Empty;
        public string swimming { get; set; } = string.Empty;
        public string equineTreadmill { get; set; } = string.Empty;
        public string aquaWalker { get; set; } = string.Empty;
        public string spelling { get; set; } = string.Empty;
        public string trackworkDetailUrl { get; set; } = string.Empty;
    }

    public class VeterinaryRecord
    {
        public int horseNo { get; set; }
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public DateTime recordDate { get; set; }
        public string details { get; set; } = string.Empty;
        public DateTime passedOnDate { get; set; }
        public bool isStandby { get; set; }
    }

    public class DeclaredStarterVeterinaryRecord
    {
        public int raceNo { get; set; }
        public int horseNo { get; set; }
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public string brandNo { get; set; } = string.Empty;
        public DateTime recordDate { get; set; }
        public string details { get; set; } = string.Empty;
        public DateTime passedOnDate { get; set; }
    }

    public class FavouriteStatistics
    {
        public string personId { get; set; } = string.Empty;
        public string personName { get; set; } = string.Empty;
        public int totalRidesOrRuns { get; set; }
        public int wins { get; set; }
        public int favouriteCount { get; set; }
        public int favouriteWins { get; set; }
        public double favouriteWinPercent { get; set; }
        public int favouritePlacings { get; set; }
        public double favouritePlacePercent { get; set; }
    }

    public class HorseLatestUpdate
    {
        public string category { get; set; } = string.Empty;
        public string viewCode { get; set; } = string.Empty;
        public string horseId { get; set; } = string.Empty;
        public string horseName { get; set; } = string.Empty;
        public DateTime recordDate { get; set; }
        public string details { get; set; } = string.Empty;
        public DateTime passedOnDate { get; set; }
        public string fileUrl { get; set; } = string.Empty;
    }
}
