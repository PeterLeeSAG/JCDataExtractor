using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using System.Text;
using System.Threading.Tasks;

namespace JCDataExtractor.Models
{
    public class RunnerRecord
    {        
        /// <summary>
        /// 場次
        /// </summary>
        public int index { get; set; }
        /// <summary>
        /// Race LINK
        /// </summary>
        public string raceURL { get; set; } = string.Empty;
        //private string _raceURL;
        //public string raceURL 
        //{ 
        //    get { return _raceURL; }           
        //    set { 
        //        raceURL = value; 
        //        raceInfo = new RaceInfo(value); 
        //    } 
        //}
        //public RaceInfo raceInfo { get; set; }
        /// <summary>
        /// 名次
        /// </summary>
        /// 
        public string placing { get; set; } = string.Empty;
        /// <summary>
        /// 跑道/賽道
        /// </summary>
        public string trackCourse { get; set; } = string.Empty;
        /// <summary>
        /// 途程
        /// </summary>
        public int distance { get; set; }
        /// <summary>
        /// 賽事班次
        /// </summary>
        public string raceClass { get; set; } = string.Empty;
        /// <summary>
        /// 場地狀況
        /// </summary>
        public string going { get; set; } = string.Empty;
        /// <summary>
        /// 馬名					 
        /// </summary>
        public string horse { get; set; } = string.Empty;
        /// <summary>
        /// 檔位
        /// </summary>
        public int draw { get; set; }
        /// <summary>
        /// 評分
        /// </summary>
        public int rtg { get; set; }
        /// <summary>
        /// 賠率
        /// </summary>
        public double winOdds { get; set; }
        /// <summary>
        /// 騎師
        /// </summary>
        public string jockey { get; set; } = string.Empty;
        /// <summary>
        /// 配備
        /// </summary>
        public string gear { get; set; } = string.Empty;
        /// <summary>
        /// 馬匹體重
        /// </summary>
        public int bodyWeight { get; set; }
        /// <summary>
        /// 實際負磅
        /// </summary>
        public int actualWeight { get; set; }

        public string horseFirst { get; set; } = string.Empty;
        public string horseSecond { get; set; } = string.Empty;
        public string horseThird { get; set; } = string.Empty;
        public RaceInfo GetRaceInfo()
        { 
            return new RaceInfo(this.raceURL);
        }
    }

    public class RunnerRecordExt : RunnerRecord
    { 
        public Jockey jockey { get; set; } = new Jockey();
        public Horse horse { get; set; } = new Horse();

        public RunnerRecordExt()
        {
            jockey = new Jockey();
            horse = new Horse();
        }
    }
}
