using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JCDataExtractor.Models
{
    public class DrawStats
    {
        public int raceNo { get; set; }
        public string courseInfo { get; set; } = string.Empty;
        public List<DrawDetail> DrawDetails { get; set; } = new List<DrawDetail>();
        public string hotPercentW { get; set; } = string.Empty;
        public string hotPercentP { get; set; } = string.Empty;
        public string hotPercentF { get; set; } = string.Empty;
    }
}
