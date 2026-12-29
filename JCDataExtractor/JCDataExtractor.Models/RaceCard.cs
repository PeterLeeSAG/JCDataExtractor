namespace JCDataExtractor.Models
{
    public class RaceCard
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public int raceNo { get; set; }
        public string raceName { get; set; } = string.Empty;
        public string courseType { get; set; } = string.Empty;
        public string distance { get; set; } = string.Empty;
        public string going { get; set; } = string.Empty;
        public string raceClass { get; set; } = string.Empty;
        public string ratingRange { get; set; } = string.Empty;
        public string prizeMoney { get; set; } = string.Empty;
        public string raceStartTime { get; set; } = string.Empty;
        public int raceIndex { get; set; }
        public List<RaceCardEntry> RaceCardEntries { get; set; } = new List<RaceCardEntry>();
        public List<RaceCardEntry> StandbyRaceCardEntries { get; set; } = new List<RaceCardEntry>();
    }
}