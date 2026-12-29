using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JCDataExtractor.Models
{
    public class Trainer
    {
        public string id { get; set; } = string.Empty;
        public string name { get; set; } = string.Empty;
        public int age { get; set; }
        public string imageUrl { get; set; } = string.Empty;
        public TrainerProfile profile { get; set; }
        public TrainerWinStatistics winStatistics { get; set; }
        public List<TrainerRaceStats> TrainerRaceStatsList { get; set; } = new List<TrainerRaceStats>();
        public List<RunnerRecord> RunnerRecords { get; set; } = new List<RunnerRecord>();
    }
}
