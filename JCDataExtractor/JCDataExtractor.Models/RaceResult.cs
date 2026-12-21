namespace JCDataExtractor.Models
{
    public class RaceResult
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public int raceNo { get; set; }
        public string raceName { get; set; }
        public string raceClass { get; set; }
        public string distance { get; set; }
        public string courseType { get; set; }
        public string going { get; set; }
        public string prizeMoney { get; set; }
        public string raceTime { get; set; }
        public List<RaceResultEntry> entries { get; set; } = new();
        public List<RaceResultPayout> payouts { get; set; } = new();
        public List<RaceResultIncident> incidents { get; set; } = new();
    }

    public class RaceResultEntry
    {
        public int placing { get; set; }
        public int horseNo { get; set; }
        public string horseName { get; set; }
        public string horseId { get; set; }
        public string jockey { get; set; }
        public string jockeyId { get; set; }
        public string trainer { get; set; }
        public string trainerId { get; set; }
        public int actualWeight { get; set; }
        public int horseWeight { get; set; }
        public int draw { get; set; }
        public string lengthBehind { get; set; }
        public string runningPosition { get; set; }
        public string finishTime { get; set; }
        public double winOdds { get; set; }
    }

    public class RaceResultPayout
    {
        public string poolName { get; set; }
        public string winningCombination { get; set; }
        public string payout { get; set; }
    }

    public class RaceResultIncident
    {
        public int placing { get; set; }
        public int horseNo { get; set; }
        public string horseName { get; set; }
        public string horseId { get; set; }
        public string incident { get; set; }
    }
}
