namespace JCDataExtractor.Models
{
    public class RaceResult
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public int raceNo { get; set; }
        public string raceName { get; set; } = string.Empty;
        public string raceClass { get; set; } = string.Empty;
        public string distance { get; set; } = string.Empty;
        public string courseType { get; set; } = string.Empty;
        public string going { get; set; } = string.Empty;
        public string prizeMoney { get; set; } = string.Empty;
        public string raceTime { get; set; } = string.Empty;
        public int raceIndex { get; set; }
        public string sectionalTime { get; set; } = string.Empty;
        public string raceCourseType { get; set; } = string.Empty;
        public List<RaceResultEntry> entries { get; set; } = new();
        public List<RaceResultPayout> payouts { get; set; } = new();
        public List<RaceResultIncident> incidents { get; set; } = new();
    }

    public class RaceResultEntry
    {
        public int placing { get; set; }
        public int horseNo { get; set; }
        public string horseName { get; set; } = string.Empty;
        public string horseId { get; set; } = string.Empty;
        public string jockey { get; set; } = string.Empty;
        public string jockeyId { get; set; } = string.Empty;
        public string trainer { get; set; } = string.Empty;
        public string trainerId { get; set; } = string.Empty;
        public int actualWeight { get; set; }
        public int horseWeight { get; set; }
        public int draw { get; set; }
        public string lengthBehind { get; set; } = string.Empty;
        public string runningPosition { get; set; } = string.Empty;
        public string finishTime { get; set; } = string.Empty;
        public double winOdds { get; set; }
    }

    public class RaceResultPayout
    {
        public string poolName { get; set; } = string.Empty;
        public string winningCombination { get; set; } = string.Empty;
        public string payout { get; set; } = string.Empty;
    }

    public class RaceResultIncident
    {
        public int placing { get; set; }
        public int horseNo { get; set; }
        public string horseName { get; set; } = string.Empty;
        public string horseId { get; set; } = string.Empty;
        public string incident { get; set; } = string.Empty;
    }

    public class RaceOdds
    {
        public DateTime raceDate { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public int raceNo { get; set; }
        public List<RaceOddsPool> pools { get; set; } = new();
    }

    public class RaceOddsPool
    {
        public string poolId { get; set; } = string.Empty;
        public string oddsType { get; set; } = string.Empty;
        public string status { get; set; } = string.Empty;
        public string sellStatus { get; set; } = string.Empty;
        public string lastUpdateTime { get; set; } = string.Empty;
        public double guarantee { get; set; }
        public double minTicketCost { get; set; }
        public List<RaceOddsNode> odds { get; set; } = new();
    }

    public class RaceOddsNode
    {
        public string combination { get; set; } = string.Empty;
        public string oddsValue { get; set; } = string.Empty;
        public bool hotFavourite { get; set; }
        public string oddsDropValue { get; set; } = string.Empty;
        public string bankerCombination { get; set; } = string.Empty;
        public string bankerOddsValue { get; set; } = string.Empty;
    }
}
