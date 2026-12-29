namespace JCDataExtractor.Models
{
    public class JockeyProfile
    {
        public string jockeyId { get; set; } = string.Empty;
        public string jockeyName { get; set; } = string.Empty;
        public string imageUrl { get; set; } = string.Empty;
        public int age { get; set; }
        public string nationality { get; set; } = string.Empty;
        public string background { get; set; } = string.Empty;
        public string honours { get; set; } = string.Empty;
        public string internationalJockeyChallengeRecord { get; set; } = string.Empty;
    }

    public class TrainerProfile
    {
        public string trainerId { get; set; } = string.Empty;
        public string trainerName { get; set; } = string.Empty;
        public string imageUrl { get; set; } = string.Empty;
        public int age { get; set; }
        public string background { get; set; } = string.Empty;
        public string achievements { get; set; } = string.Empty;
        public string notableWins { get; set; } = string.Empty;
        public string hongKongCareerWins { get; set; } = string.Empty;
    }

    public class JockeyWinStatistics
    {
        public string season { get; set; } = string.Empty;
        public DateTime throughRaceDate { get; set; }
        public string nationality { get; set; } = string.Empty;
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
        public string season { get; set; } = string.Empty;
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
        public string raceCourse { get; set; } = string.Empty;
        public string track { get; set; } = string.Empty;
        public int distance { get; set; }
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int totalRidesOrRunners { get; set; }
    }

    public class ChallengePersonStatistics
    {
        public string personId { get; set; } = string.Empty;
        public string personName { get; set; } = string.Empty;
        public List<int> racePoints { get; set; } = new();
        public double recent10Average { get; set; }
        public double seasonAverage { get; set; }
        public double previousMeetingAverage { get; set; }
    }
}
