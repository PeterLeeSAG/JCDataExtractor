using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JCDataExtractor.Models
{
    public class Jockey
    {
        public string id { get; set; } = string.Empty;
        public string name { get; set; } = string.Empty;
        public int age { get; set; }
        public string nationality { get; set; } = string.Empty;
        public string imageUrl { get; set; } = string.Empty;
        public JockeyProfile profile { get; set; }
        public JockeyWinStatistics winStatistics { get; set; }
        public List<JockeyRaceStats> JockeyRaceStatsList { get; set; } = new List<JockeyRaceStats>();
        public List<RidingRecord> RidingRecords { get; set; } = new List<RidingRecord>();
    }
}
