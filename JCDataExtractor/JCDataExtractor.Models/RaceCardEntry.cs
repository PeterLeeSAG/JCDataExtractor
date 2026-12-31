namespace JCDataExtractor.Models
{
    public class RaceCardEntry
    {
        /*
        Horse No.
        Last 6 Runs
        Colour
        Horse
        Brand No.
        Wt.
        Jockey
        Over Wt.
        Draw
        Trainer
        Int'l Rtg.
        Rtg.
        Rtg.+/-
        Horse Wt. (Declaration)
        Wt.+/- (vs Declaration)
        Best Time
        Age
        WFA
        Sex
        Season Stakes
        Priority

        Gear
        Owner
        Sire
        Dam
        Import Cat.
        */

        /// <summary>
        /// 馬匹編號
        /// </summary>
        public int horseNo { get; set; }

        /// <summary>
        /// 6次近績
        /// </summary>
        public string last6Runs { get; set; } = string.Empty;

        /// <summary>
        /// 綵衣, Link of image
        /// </summary>
        public string colour { get; set; } = string.Empty;

        /// <summary>
        /// 馬名
        /// </summary>
        public string horseName { get; set; } = string.Empty;
        public string horseId { get; set; } = string.Empty;

        /// <summary>
        /// 烙號
        /// </summary>
        public string brandNo { get; set; } = string.Empty;

        /// <summary>
        /// 負磅
        /// </summary>
        public string takeWeight { get; set; } = string.Empty;

        /// <summary>
        /// 騎師
        /// </summary>
        public string jockey { get; set; } = string.Empty;
        public string jockeyId { get; set; } = string.Empty;

        /// <summary>
        /// 可能超磅
        /// </summary>
        public string probableOverWeight { get; set; } = string.Empty;

        /// <summary>
        /// 檔位
        /// </summary>
        public string draw { get; set; } = string.Empty;

        /// <summary>
        /// 練馬師
        /// </summary>
        public string trainer { get; set; } = string.Empty;
        public string trainerId { get; set; } = string.Empty;

        /// <summary>
        /// 國際評分
        /// </summary>
        public string intlRating { get; set; } = string.Empty;

        /// <summary>
        /// 評分
        /// </summary>
        public string rating { get; set; } = string.Empty;

        /// <summary>
        /// 評分+/-
        /// </summary>
        public string ratingChange { get; set; } = string.Empty;

        /// <summary>
        /// 排位體重
        /// </summary>
        public string horseWeightDeclare { get; set; } = string.Empty;

        /// <summary>
        /// 排位體重+/-
        /// </summary>
        public string horseWeightDiff { get; set; } = string.Empty;

        /// <summary>
        /// 最佳時間
        /// </summary>
        public string bestTime { get; set; } = string.Empty;

        /// <summary>
        /// 馬齡
        /// </summary>
        public string age { get; set; } = string.Empty;

        /// <summary>
        /// 分齡讓磅
        /// </summary>
        public string handicapWeight { get; set; } = string.Empty;

        /// <summary>
        /// 性別
        /// </summary>
        public string sex { get; set; } = string.Empty;

        /// <summary>
        /// 今季獎金
        /// </summary>
        public string seasonStakes { get; set; } = string.Empty;

        /// <summary>
        ///  優先參賽次序
        /// </summary>
        public string priority { get; set; } = string.Empty;

        /// <summary>
        /// 配備
        /// </summary>
        public string gear { get; set; } = string.Empty;

        /// <summary>
        /// 馬主
        /// </summary>
        public string owner { get; set; } = string.Empty;

        /// <summary>
        /// 父系
        /// </summary>
        public string sire { get; set; } = string.Empty;

        /// <summary>
        /// 母系
        /// </summary>
        public string dam { get; set; } = string.Empty;

        /// <summary>
        /// 進口類別
        /// </summary>
        public string importCat { get; set; } = string.Empty;
        public bool isStandby { get; set; }
    }
}