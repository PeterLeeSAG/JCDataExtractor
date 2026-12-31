using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.Metrics;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace JCDataExtractor.Models
{
    public class Horse
    {
        public string id { get; set; } = string.Empty;
        public string name { get; set; } = string.Empty;
        public string brandNo { get; set; } = string.Empty;
        public string imageUrl { get; set; } = string.Empty;
        public bool isRetired { get; set; }
        public HorseInfo info { get; set; } = new HorseInfo();
        public List<JockeyRaceStats> JockeyRaceStatsList { get; set; } = new List<JockeyRaceStats>();
        public List<HorseFormRecord> horseFormRecords { get; set; } = new List<HorseFormRecord>();
        public List<HorseRatingRecord> ratingRecords { get; set; } = new List<HorseRatingRecord>();
        public List<HorsePerformanceRecord> performanceRecords { get; set; } = new List<HorsePerformanceRecord>();
        public List<HorseTrackworkRecord> trackworkRecords { get; set; } = new List<HorseTrackworkRecord>();
        public List<HorseMovementRecord> movementRecords { get; set; } = new List<HorseMovementRecord>();
        public List<HorseVeterinaryRecord> veterinaryRecords { get; set; } = new List<HorseVeterinaryRecord>();
    }

    public class HorseItem
    {
        public string horseName { get; set; } = string.Empty;
        public string horseID { get; set; } = string.Empty;
    }

    /*
        出生地 / 馬齡	:	澳洲 / 6
        毛色 / 性別	:	棗 / 閹
        進口類別	:	自購新馬
        今季獎金*	:	$2,850,000
        總獎金*	:	$42,906,190
        冠-亞-季-總出賽次數*	:	11-1-0-17
        最近十個賽馬日
        出賽場數	:	1
        現在位置 :	香港
        (到達日期)	(09/09/2019)
        練馬師	:	高伯新
        馬主	:	鄭永安先生及夫人與鄭文昌
        現時評分	:	128
        季初評分	:	123
        父系	:	All Too Hard
        母系	:	Mihiri
        外祖父	:	More Than Ready
        同父系馬	:	美麗滿滿

        Country of Origin / Age	:	AUS / 6
        Colour / Sex	:	Bay / Gelding
        Import Type	:	PPG
        Season Stakes*	:	$2,850,000
        Total Stakes*	:	$42,906,190
        No. of 1-2-3-Starts*	:	11-1-0-17
        No. of starts in past 10
        race meetings	:	1
        Current Stable Location :	Hong Kong
        (Arrival Date)	(09/09/2019)
        Trainer	:	R Gibson
        Owner	:	Mr & Mrs Michael Cheng Wing On and Jeffrey Cheng Man Cheong
        Current Rating	:	128
        Start of
        Season Rating	:	123
        Sire	:	All Too Hard
        Dam	:	Mihiri
        Dam's Sire	:	More Than Ready
        Same Sire	:	ALL BEAUTY
    */
    public class HorseInfoTable
    {                                         
        public string countryOrigin            { get; set; } = string.Empty;
        public string age                      { get; set; } = string.Empty;
        public string colour                   { get; set; } = string.Empty;
        public string sex	                   { get; set; } = string.Empty;
        public string importType	           { get; set; } = string.Empty;
        public string seasonStakes             { get; set; } = string.Empty;
        public string totalStakes              { get; set; } = string.Empty;
        public string countFirstThreeAndStarts { get; set; } = string.Empty;
        public string countStartsInPast10Races { get; set; } = string.Empty;
        public string currentStableLocation    { get; set; } = string.Empty;
        public string arrivalDate              { get; set; } = string.Empty;
        public string trainer                  { get; set; } = string.Empty;
        public string owner                    { get; set; } = string.Empty;
        public string currentRating	           { get; set; } = string.Empty;
        public string startofSeasonRating	   { get; set; } = string.Empty;
        public string sire                     { get; set; } = string.Empty;
        public string dam	                   { get; set; } = string.Empty;
        public string damSire	               { get; set; } = string.Empty;
        public List<HorseItem> sameSire           { get; set; } = new List<HorseItem>();
    }

    public class HorseInfo
    {
        public string countryOrigin { get; set; } = string.Empty;
        public int age { get; set; }
        public string colour { get; set; } = string.Empty;
        public string sex { get; set; } = string.Empty;
        public string importType { get; set; } = string.Empty;
        public int seasonStakes { get; set; }
        public int totalStakes { get; set; }
        public int[] countFirstThreeAndStarts { get; set; } = Array.Empty<int>();
        public int countStartsInPast10Races { get; set; }
        public string currentStableLocation { get; set; } = string.Empty;
        public DateTime arrivalDate { get; set; }
        public DateTime importDate { get; set; }
        public string trainer { get; set; } = string.Empty;
        public string owner { get; set; } = string.Empty;
        public int currentRating { get; set; }
        public int startofSeasonRating { get; set; }
        public string sire { get; set; } = string.Empty;
        public string dam { get; set; } = string.Empty;
        public string damSire { get; set; } = string.Empty;
        public List<HorseItem> sameSire { get; set; } = new List<HorseItem>();
    }

    public class HorseRatingRecord
    {
        public DateTime raceDate { get; set; }
        public int rating { get; set; }
        public string placing { get; set; } = string.Empty;
        public int bodyWeight { get; set; }
        public string raceCourse { get; set; } = string.Empty;
        public string track { get; set; } = string.Empty;
        public int distance { get; set; }
        public string course { get; set; } = string.Empty;
        public string going { get; set; } = string.Empty;
        public string raceClass { get; set; } = string.Empty;
    }

    public class HorsePerformanceRecord
    {
        public string performanceCategory { get; set; } = string.Empty;
        public string surface { get; set; } = string.Empty;
        public string distance { get; set; } = string.Empty;
        public int runs { get; set; }
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int unplaced { get; set; }
    }

    public class HorseTrackworkRecord
    {
        public DateTime workDate { get; set; }
        public string workType { get; set; } = string.Empty;
        public string raceCourse { get; set; } = string.Empty;
        public string track { get; set; } = string.Empty;
        public string workout { get; set; } = string.Empty;
        public string gear { get; set; } = string.Empty;
        public string jockey { get; set; } = string.Empty;
        public string videoUrl { get; set; } = string.Empty;
    }

    public class HorseMovementRecord
    {
        public string fromLocation { get; set; } = string.Empty;
        public string toLocation { get; set; } = string.Empty;
        public DateTime arrivalDate { get; set; }
    }

    public class HorseVeterinaryRecord
    {
        public DateTime recordDate { get; set; }
        public string details { get; set; } = string.Empty;
        public DateTime passedOnDate { get; set; }
    }
}
