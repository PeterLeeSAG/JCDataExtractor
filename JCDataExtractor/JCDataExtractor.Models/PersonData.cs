namespace JCDataExtractor.Models
{
    public class JockeyProfile
    {
        public string jockeyId { get; set; }
        public string jockeyName { get; set; }
        public string imageUrl { get; set; }
        public int age { get; set; }
        public string nationality { get; set; }
        public string background { get; set; }
        public string honours { get; set; }
        public string internationalJockeyChallengeRecord { get; set; }
    }

    public class TrainerProfile
    {
        public string trainerId { get; set; }
        public string trainerName { get; set; }
        public string imageUrl { get; set; }
        public int age { get; set; }
        public string background { get; set; }
        public string achievements { get; set; }
        public string notableWins { get; set; }
        public string hongKongCareerWins { get; set; }
    }

    public class JockeyWinStatistics
    {
        public string season { get; set; }
        public DateTime throughRaceDate { get; set; }
        public string nationality { get; set; }
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int fourths { get; set; }
        public int totalRides { get; set; }
        public int winsInPast10RaceDays { get; set; }
        public int stakesWon { get; set; }
        public double winPercent { get; set; }
        public List<DistancePerformanceRecord> performanceByDistance { get; set; } = new();
    }

    public class TrainerWinStatistics
    {
        public string season { get; set; }
        public DateTime throughRaceDate { get; set; }
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int fourths { get; set; }
        public int totalRunners { get; set; }
        public int winsInPast10RaceDays { get; set; }
        public int stakesWon { get; set; }
        public double winPercent { get; set; }
        public List<DistancePerformanceRecord> performanceByDistance { get; set; } = new();
    }

    public class DistancePerformanceRecord
    {
        public string raceCourse { get; set; }
        public string track { get; set; }
        public int distance { get; set; }
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int totalRidesOrRunners { get; set; }
    }

    public class ChallengePersonStatistics
    {
        public string personId { get; set; }
        public string personName { get; set; }
        public List<int> racePoints { get; set; } = new();
        public double recent10Average { get; set; }
        public double seasonAverage { get; set; }
        public double previousMeetingAverage { get; set; }
    }
}
