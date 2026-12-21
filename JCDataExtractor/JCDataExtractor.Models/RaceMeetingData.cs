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
        public string raceCourse { get; set; }
        public string raceType { get; set; }
        public bool hasRaceCard { get; set; }
        public bool hasResults { get; set; }
        public List<RaceFixtureRace> races { get; set; } = new();
    }

    public class RaceFixtureRace
    {
        public int raceNumber { get; set; }
        public int numberOfRaces { get; set; }
        public int distance { get; set; }
        public string raceClass { get; set; }
        public string ratingRange { get; set; }
        public string track { get; set; }
        public string course { get; set; }
    }

    public class RaceEntryMeeting
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public string raceCourseDescription { get; set; }
        public List<RaceEntrySection> sections { get; set; } = new();
        public List<RaceEntryRow> trainerRows { get; set; } = new();
    }

    public class RaceEntrySection
    {
        public int sectionNo { get; set; }
        public int raceNo { get; set; }
        public int distance { get; set; }
        public string track { get; set; }
        public string raceClass { get; set; }
        public string ratingRange { get; set; }
    }

    public class RaceEntryRow
    {
        public string trainerId { get; set; }
        public string trainerName { get; set; }
        public List<RaceEntryHorse> horses { get; set; } = new();
    }

    public class RaceEntryHorse
    {
        public string horseId { get; set; }
        public string horseName { get; set; }
        public int raceNo { get; set; }
        public string priorityMark { get; set; }
        public string importOrReturnMark { get; set; }
    }

    public class JockeyRideSchedule
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public List<ScheduledRaceHeader> raceHeaders { get; set; } = new();
        public List<JockeyRideRow> jockeyRows { get; set; } = new();
    }

    public class TrainerEntrySchedule
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public List<ScheduledRaceHeader> raceHeaders { get; set; } = new();
        public List<TrainerEntryRow> trainerRows { get; set; } = new();
    }

    public class ScheduledRaceHeader
    {
        public int raceNo { get; set; }
        public string raceClass { get; set; }
        public int distance { get; set; }
        public string track { get; set; }
    }

    public class JockeyRideRow
    {
        public string jockeyId { get; set; }
        public string jockeyName { get; set; }
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int totalRides { get; set; }
        public List<ScheduledHorse> rides { get; set; } = new();
    }

    public class TrainerEntryRow
    {
        public string trainerId { get; set; }
        public string trainerName { get; set; }
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int totalRuns { get; set; }
        public List<ScheduledHorse> entries { get; set; } = new();
    }

    public class ScheduledHorse
    {
        public int raceNo { get; set; }
        public string horseId { get; set; }
        public string horseName { get; set; }
    }

    public class RaceReportFull
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public int raceCount { get; set; }
        public string meetingStartTime { get; set; }
        public string turfGoing { get; set; }
        public string awtGoing { get; set; }
        public string penetrometerReading { get; set; }
        public string cleggHammerReading { get; set; }
        public List<string> meetingStewards { get; set; } = new();
        public List<RaceIncidentReport> raceIncidents { get; set; } = new();
    }

    public class RaceIncidentReport
    {
        public int raceNo { get; set; }
        public int raceIndex { get; set; }
        public string raceName { get; set; }
        public int distance { get; set; }
        public string section { get; set; }
        public string raceClass { get; set; }
        public List<RaceIncidentHorse> incidents { get; set; } = new();
    }

    public class RaceIncidentHorse
    {
        public int placing { get; set; }
        public int horseNo { get; set; }
        public string horseId { get; set; }
        public string horseName { get; set; }
        public int draw { get; set; }
        public string jockeyId { get; set; }
        public string jockeyName { get; set; }
        public string incident { get; set; }
        public string colourImageUrl { get; set; }
    }

    public class RunningComment
    {
        public int raceNo { get; set; }
        public int placing { get; set; }
        public int horseNo { get; set; }
        public string horseId { get; set; }
        public string horseName { get; set; }
        public string jockeyId { get; set; }
        public string jockeyName { get; set; }
        public string gear { get; set; }
        public string comment { get; set; }
    }

    public class ExceptionalFactorEntry
    {
        public int horseNo { get; set; }
        public string horseId { get; set; }
        public string horseName { get; set; }
        public bool outOfHandicap { get; set; }
        public string wfa { get; set; }
        public string gear { get; set; }
        public string tongueTie { get; set; }
        public string bitChangeFrom { get; set; }
        public string bitChangeTo { get; set; }
        public int rating { get; set; }
        public int distance { get; set; }
        public int daysSinceLastRun { get; set; }
        public string newTrainer { get; set; }
        public DateTime returnedFromConghuaDate { get; set; }
    }

    public class FormLineReport
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public int raceNo { get; set; }
        public List<FormLineRace> races { get; set; } = new();
    }

    public class FormLineRace
    {
        public DateTime raceDate { get; set; }
        public int raceIndex { get; set; }
        public string raceCourse { get; set; }
        public int distance { get; set; }
        public string raceClass { get; set; }
        public string course { get; set; }
        public string going { get; set; }
        public List<FormLineEntry> entries { get; set; } = new();
    }

    public class FormLineEntry
    {
        public string horseId { get; set; }
        public string horseName { get; set; }
        public int bodyWeight { get; set; }
        public int rating { get; set; }
        public int draw { get; set; }
        public string jockeyId { get; set; }
        public string jockeyName { get; set; }
        public string lastJockeyName { get; set; }
        public string placing { get; set; }
        public string finishTime { get; set; }
        public string margin { get; set; }
        public double winOdds { get; set; }
        public int weightChange { get; set; }
        public int ratingChange { get; set; }
    }

    public class BarrierTrialMeeting
    {
        public DateTime trialDate { get; set; }
        public string venue { get; set; }
        public List<BarrierTrialBatch> batches { get; set; } = new();
    }

    public class BarrierTrialBatch
    {
        public int batchNo { get; set; }
        public string venue { get; set; }
        public string surface { get; set; }
        public int distance { get; set; }
        public string going { get; set; }
        public string finishTime { get; set; }
        public string sectionalTime { get; set; }
        public string videoUrl { get; set; }
        public List<BarrierTrialEntry> entries { get; set; } = new();
    }

    public class BarrierTrialEntry
    {
        public string horseId { get; set; }
        public string horseName { get; set; }
        public string brandNo { get; set; }
        public string jockeyId { get; set; }
        public string jockeyName { get; set; }
        public string trainerId { get; set; }
        public string trainerName { get; set; }
        public int draw { get; set; }
        public string gear { get; set; }
        public string lengthBehind { get; set; }
        public string runningPosition { get; set; }
        public string finishTime { get; set; }
        public string result { get; set; }
        public string comment { get; set; }
    }

    public class TrackworkMeeting
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public int raceNo { get; set; }
        public List<TrackworkMeetingHorse> horses { get; set; } = new();
    }

    public class TrackworkMeetingHorse
    {
        public int horseNo { get; set; }
        public string horseId { get; set; }
        public string horseName { get; set; }
        public string trainerId { get; set; }
        public string trainerName { get; set; }
        public string last6Runs { get; set; }
        public bool isStandby { get; set; }
        public string barrierTrial { get; set; }
        public string gallop { get; set; }
        public string trotting { get; set; }
        public string swimming { get; set; }
        public string equineTreadmill { get; set; }
        public string aquaWalker { get; set; }
        public string spelling { get; set; }
        public string trackworkDetailUrl { get; set; }
    }

    public class VeterinaryRecord
    {
        public int horseNo { get; set; }
        public string horseId { get; set; }
        public string horseName { get; set; }
        public DateTime recordDate { get; set; }
        public string details { get; set; }
        public DateTime passedOnDate { get; set; }
        public bool isStandby { get; set; }
    }

    public class DeclaredStarterVeterinaryRecord
    {
        public int raceNo { get; set; }
        public int horseNo { get; set; }
        public string horseId { get; set; }
        public string horseName { get; set; }
        public string brandNo { get; set; }
        public DateTime recordDate { get; set; }
        public string details { get; set; }
        public DateTime passedOnDate { get; set; }
    }

    public class FavouriteStatistics
    {
        public string personId { get; set; }
        public string personName { get; set; }
        public int totalRidesOrRuns { get; set; }
        public int wins { get; set; }
        public int favouriteCount { get; set; }
        public int favouriteWins { get; set; }
        public int favouriteWinPercent { get; set; }
        public int favouritePlacings { get; set; }
        public int favouritePlacePercent { get; set; }
    }

    public class HorseLatestUpdate
    {
        public string category { get; set; }
        public string viewCode { get; set; }
        public string horseId { get; set; }
        public string horseName { get; set; }
        public DateTime recordDate { get; set; }
        public string details { get; set; }
        public DateTime passedOnDate { get; set; }
        public string fileUrl { get; set; }
    }
}
