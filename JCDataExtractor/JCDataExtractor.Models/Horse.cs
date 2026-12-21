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
        public string id { get; set; }
        public string name { get; set; }
        public string brandNo { get; set; }
        public string imageUrl { get; set; }
        public bool isRetired { get; set; }
        public HorseInfo info { get; set; }
        public List<JockeyRaceStats> JockeyRaceStatsList { get; set; }
        public List<HorseFormRecord> horseFormRecords { get; set; }
        public List<HorseRatingRecord> ratingRecords { get; set; }
        public List<HorsePerformanceRecord> performanceRecords { get; set; }
        public List<HorseTrackworkRecord> trackworkRecords { get; set; }
        public List<HorseMovementRecord> movementRecords { get; set; }
        public List<HorseVeterinaryRecord> veterinaryRecords { get; set; }
    }

    public class HorseItem
    {
        public string horseName { get; set; }
        public string horseID { get; set; }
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
        public string countryOrigin            { get; set; }
        public string age                      { get; set; }
        public string colour                   { get; set; }
        public string sex	                   { get; set; }
        public string importType	           { get; set; }
        public string seasonStakes             { get; set; }
        public string totalStakes              { get; set; }
        public string countFirstThreeAndStarts { get; set; }
        public string countStartsInPast10Races { get; set; }
        public string currentStableLocation    { get; set; }
        public string arrivalDate              { get; set; }
        public string trainer                  { get; set; }
        public string owner                    { get; set; }
        public string currentRating	           { get; set; }
        public string startofSeasonRating	   { get; set; }
        public string sire                     { get; set; }
        public string dam	                   { get; set; }
        public string damSire	               { get; set; }
        public List<HorseItem> sameSire           { get; set; }
    }

    public class HorseInfo
    {
        public string countryOrigin { get; set; }
        public int age { get; set; }
        public string colour { get; set; }
        public string sex { get; set; }
        public string importType { get; set; }
        public int seasonStakes { get; set; }
        public int totalStakes { get; set; }
        public int[] countFirstThreeAndStarts { get; set; }
        public int countStartsInPast10Races { get; set; }
        public string currentStableLocation { get; set; }
        public DateTime arrivalDate { get; set; }
        public DateTime importDate { get; set; }
        public string trainer { get; set; }
        public string owner { get; set; }
        public int currentRating { get; set; }
        public int startofSeasonRating { get; set; }
        public string sire { get; set; }
        public string dam { get; set; }
        public string damSire { get; set; }
        public List<HorseItem> sameSire { get; set; }
    }

    public class HorseRatingRecord
    {
        public DateTime raceDate { get; set; }
        public int rating { get; set; }
        public string placing { get; set; }
        public int bodyWeight { get; set; }
        public string raceCourse { get; set; }
        public string track { get; set; }
        public int distance { get; set; }
        public string course { get; set; }
        public string going { get; set; }
        public string raceClass { get; set; }
    }

    public class HorsePerformanceRecord
    {
        public string performanceCategory { get; set; }
        public string surface { get; set; }
        public string distance { get; set; }
        public int runs { get; set; }
        public int wins { get; set; }
        public int seconds { get; set; }
        public int thirds { get; set; }
        public int unplaced { get; set; }
    }

    public class HorseTrackworkRecord
    {
        public DateTime workDate { get; set; }
        public string workType { get; set; }
        public string raceCourse { get; set; }
        public string track { get; set; }
        public string workout { get; set; }
        public string gear { get; set; }
        public string jockey { get; set; }
        public string videoUrl { get; set; }
    }

    public class HorseMovementRecord
    {
        public string fromLocation { get; set; }
        public string toLocation { get; set; }
        public DateTime arrivalDate { get; set; }
    }

    public class HorseVeterinaryRecord
    {
        public DateTime recordDate { get; set; }
        public string details { get; set; }
        public DateTime passedOnDate { get; set; }
    }
}
