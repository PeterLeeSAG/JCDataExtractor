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
        public int raceIndex { get; set; }
        public string sectionalTime { get; set; }
        public string raceCourseType { get; set; }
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

    public class RaceOdds
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; }
        public int raceNo { get; set; }
        public List<RaceOddsPool> pools { get; set; } = new();
    }

    public class RaceOddsPool
    {
        public string poolId { get; set; }
        public string oddsType { get; set; }
        public string status { get; set; }
        public string sellStatus { get; set; }
        public string lastUpdateTime { get; set; }
        public double guarantee { get; set; }
        public double minTicketCost { get; set; }
        public List<RaceOddsNode> odds { get; set; } = new();
    }

    public class RaceOddsNode
    {
        public string combination { get; set; }
        public string oddsValue { get; set; }
        public bool hotFavourite { get; set; }
        public string oddsDropValue { get; set; }
        public string bankerCombination { get; set; }
        public string bankerOddsValue { get; set; }
    }
}
