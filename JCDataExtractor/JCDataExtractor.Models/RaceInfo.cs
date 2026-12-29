namespace JCDataExtractor.Models
{
    public class RaceInfo
    {
        /// <summary>
        /// pass url to split and find the details of race
        /// </summary>
        /// <param name="url"></param>
        public RaceInfo(string url)
        {
            if (string.IsNullOrWhiteSpace(url) || !url.Contains("?"))
            {
                return;
            }

            // Example: https://racing.hkjc.com/zh-hk/local/information/localresults?racedate=2026/12/20&Racecourse=ST&RaceNo=11
            var parameterText = url.Split('?')[1];
            var parameters = parameterText.Split('&');
            foreach (var parameter in parameters)
            {
                var parts = parameter.Split(new[] { '=' }, 2);
                if (parts.Length != 2)
                {
                    continue;
                }

                var key = Uri.UnescapeDataString(parts[0]).Trim();
                var value = Uri.UnescapeDataString(parts[1]).Trim();
                if (key.Equals("RaceDate", StringComparison.OrdinalIgnoreCase) ||
                    key.Equals("racedate", StringComparison.OrdinalIgnoreCase))
                {
                    DateTime.TryParse(value, out var raceDate);
                    date = raceDate;
                }
                else if (key.Equals("Racecourse", StringComparison.OrdinalIgnoreCase))
                {
                    course = value;
                }
                else if (key.Equals("RaceNo", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(value, out var number);
                    raceNo = number;
                }
            }
        }

        public DateTime date { get; set; }
        public string course { get; set; } = string.Empty;
        public int raceNo { get; set; }
    }
}
