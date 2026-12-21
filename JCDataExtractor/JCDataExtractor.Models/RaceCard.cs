namespace JCDataExtractor.Models
{
    public class RaceCard
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public int raceNo { get; set; }
        public string raceName { get; set; }
        public string courseType { get; set; }
        public string distance { get; set; }
        public string going { get; set; }
        public string raceClass { get; set; }
        public string ratingRange { get; set; }
        public string prizeMoney { get; set; }
        public string raceStartTime { get; set; }
        public int raceIndex { get; set; }
        public List<RaceCardEntry> RaceCardEntries { get; set; }
        public List<RaceCardEntry> StandbyRaceCardEntries { get; set; }
    }
}