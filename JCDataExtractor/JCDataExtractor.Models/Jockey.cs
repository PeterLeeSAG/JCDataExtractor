using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JCDataExtractor.Models
{
    public class Jockey
    {
        public string id { get; set; }
        public string name { get; set; }
        public int age { get; set; }
        public string nationality { get; set; }
        public string imageUrl { get; set; }
        public JockeyProfile profile { get; set; }
        public JockeyWinStatistics winStatistics { get; set; }
        public List<JockeyRaceStats> JockeyRaceStatsList { get; set; }
        public List<RidingRecord> RidingRecords { get; set; }
    }
}
