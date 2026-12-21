using HtmlAgilityPack;
using JCDataExtractor.Models;
using System.Text;
using System.Text.Json;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;

namespace JCDataExtractor.Services
{
    public class HkjcNoInformationException : InvalidOperationException
    {
        public HkjcNoInformationException(string message) : base(message)
        {
        }
    }

    public class WebDataService
    {
        private const string BaseUrl = "https://racing.hkjc.com";
        private static readonly HttpClient HttpClient;
        private static readonly object HorseListLock = new();
        private static List<Horse>? horseListCache;

        static WebDataService()
        {
            HttpClient = new HttpClient(new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip |
                                         DecompressionMethods.Deflate |
                                         DecompressionMethods.Brotli
            })
            {
                Timeout = TimeSpan.FromSeconds(30)
            };
            HttpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
            HttpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("JCDataExtractor/2.0 (+https://github.com/PeterLeeSAG/JCDataExtractor)");
            HttpClient.DefaultRequestHeaders.Referrer = new Uri(BaseUrl + "/");
            HttpClient.DefaultRequestHeaders.TryAddWithoutValidation("Origin", BaseUrl);
        }

        private static async Task<HtmlDocument> GetDocumentAsync(string url)
        {
            using var response = await HttpClient.GetAsync(url);
            var html = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"HKJC returned {(int)response.StatusCode} ({response.ReasonPhrase}) for {url}",
                    null,
                    response.StatusCode);
            }

            if (string.IsNullOrWhiteSpace(html))
            {
                throw new HkjcNoInformationException($"HKJC returned an empty page for {url}");
            }

            var document = new HtmlDocument();
            document.LoadHtml(html);
            var text = NormalizeText(document.DocumentNode.InnerText);
            if (text.Contains("沒有相關資料", StringComparison.Ordinal) ||
                text.Contains("No information", StringComparison.OrdinalIgnoreCase))
            {
                throw new HkjcNoInformationException($"HKJC has no information for {url}");
            }

            return document;
        }

        private static string NormalizeText(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            value = HtmlEntity.DeEntitize(value);
            value = value.Replace('\u00a0', ' ');
            return Regex.Replace(value, @"\s+", " ").Trim();
        }

        private static string Text(HtmlNode? node)
        {
            return NormalizeText(node?.InnerText);
        }

        private static Uri ResolveUrl(string href)
        {
            if (Uri.TryCreate(href, UriKind.Absolute, out var absolute))
            {
                return absolute;
            }

            return new Uri(new Uri(BaseUrl), href);
        }

        private static string? GetQueryValue(string href, params string[] names)
        {
            Uri uri;
            try
            {
                uri = ResolveUrl(href);
            }
            catch
            {
                return null;
            }

            foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var pieces = part.Split(new[] { '=' }, 2);
                if (pieces.Length != 2)
                {
                    continue;
                }

                var key = Uri.UnescapeDataString(pieces[0]);
                if (names.Any(name => key.Equals(name, StringComparison.OrdinalIgnoreCase)))
                {
                    return Uri.UnescapeDataString(pieces[1]);
                }
            }

            return null;
        }

        private static string? GetLinkId(HtmlNode? cell, params string[] idNames)
        {
            var link = cell?.SelectSingleNode(".//a[@href]");
            return link == null ? null : GetQueryValue(link.GetAttributeValue("href", string.Empty), idNames);
        }

        private static int ParseInt(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return 0;
            }

            var match = Regex.Match(value, @"-?\d[\d,]*");
            if (!match.Success)
            {
                return 0;
            }

            return int.TryParse(match.Value.Replace(",", string.Empty), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                ? number
                : 0;
        }

        private static double ParseDouble(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return 0;
            }

            var match = Regex.Match(value, @"-?\d+(?:\.\d+)?");
            return match.Success &&
                   double.TryParse(match.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? number
                : 0;
        }

        private static DateTime ParseDate(string value)
        {
            foreach (var format in new[] { "dd/MM/yyyy", "dd/MM/yy", "yyyy/MM/dd", "yyyy-MM-dd" })
            {
                if (DateTime.TryParseExact(value, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    return date;
                }
            }

            return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var fallback)
                ? fallback
                : default;
        }

        private static HtmlNode[] DirectCells(HtmlNode row)
        {
            var cells = row.SelectNodes("./td");
            if (cells == null || cells.Count == 0)
            {
                cells = row.SelectNodes("./th");
            }

            return cells?.ToArray() ?? Array.Empty<HtmlNode>();
        }

        private static string HeaderKey(string header)
        {
            header = NormalizeText(header).ToLowerInvariant();
            if (header.Contains("+/-") &&
                (header.Contains("rtg") || header.Contains("rating") || header.Contains("評分")))
            {
                return "ratingChange";
            }

            if (header.Contains("rating+/-") || header.Contains("評分+/-"))
            {
                return "ratingChange";
            }

            if (header.Contains("horse wt") || header.Contains("排位體重") || header.Contains("馬匹體重"))
            {
                return "horseWeightDeclare";
            }

            if (header.Contains("actual wt") || header.Contains("實際負磅"))
            {
                return "actualWeight";
            }

            if (header.Contains("horse no") || header.Contains("馬匹編號") || header.Contains("馬號") || header.Contains("no.") || header == "編號")
            {
                return "horseNo";
            }

            if (header.Contains("last 6") || header.Contains("6次近績"))
            {
                return "last6Runs";
            }

            if (header.Contains("colour") || header.Contains("綵衣"))
            {
                return "colour";
            }

            if (header.Contains("horse") || header.Contains("馬名"))
            {
                return "horseName";
            }

            if (header.Contains("brand") || header.Contains("烙號"))
            {
                return "brandNo";
            }

            if (header.Contains("wt") || header.Contains("負磅") || header.Contains("weight"))
            {
                return "takeWeight";
            }

            if (header.Contains("jockey") || header.Contains("騎師"))
            {
                return "jockey";
            }

            if (header.Contains("trainer") || header.Contains("練馬師"))
            {
                return "trainer";
            }

            if (header.Contains("draw") || header.Contains("檔位"))
            {
                return "draw";
            }

            if (header.Contains("priority") || header.Contains("優先參賽次序"))
            {
                return "priority";
            }

            if (header.Contains("gear") || header.Contains("配備"))
            {
                return "gear";
            }

            if (header.Contains("rtg") || header.Contains("rating") || header.Contains("評分"))
            {
                return "rating";
            }

            if (header.Contains("place") || header.Contains("名次"))
            {
                return "placing";
            }

            if (header.Contains("lbw") || header.Contains("length") || header.Contains("頭馬距離"))
            {
                return "lengthBehind";
            }

            if (header.Contains("finish time") || header.Contains("完成時間"))
            {
                return "finishTime";
            }

            if (header.Contains("running position") || header.Contains("沿途走位"))
            {
                return "runningPosition";
            }

            if (header.Contains("win odds") || header.Contains("獨贏賠率") || header == "賠率")
            {
                return "winOdds";
            }

            if (header.Contains("actual wt") || header.Contains("實際負磅"))
            {
                return "actualWeight";
            }

            if (header.Contains("race") || header.Contains("場次"))
            {
                return "raceIndex";
            }

            if (header.Contains("track") || header.Contains("跑道") || header.Contains("賽道"))
            {
                return "trackCourse";
            }

            if (header.Contains("dist") || header.Contains("途程"))
            {
                return "distance";
            }

            if (header.Contains("going") || header.Contains("場地"))
            {
                return "going";
            }

            if (header.Contains("class") || header.Contains("班次"))
            {
                return "raceClass";
            }

            if (header.Contains("age") || header.Contains("馬齡"))
            {
                return "age";
            }

            if (header.Contains("1st") || header.Contains("冠"))
            {
                return "count1st";
            }

            if (header.Contains("2nd") || header.Contains("亞"))
            {
                return "count2nd";
            }

            if (header.Contains("3rd") || header.Contains("季"))
            {
                return "count3rd";
            }

            if (header.Contains("4th") || header.Contains("殿"))
            {
                return "count4th";
            }

            if (header.Contains("5th") || header.Contains("第五"))
            {
                return "count5th";
            }

            if (header.Contains("total") || header.Contains("總出賽") || header.Contains("出馬總數"))
            {
                return "total";
            }

            if (header.Contains("stakes") || header.Contains("獎金"))
            {
                return "stakesWon";
            }

            return header;
        }

        private static Dictionary<string, int> MapHeaders(HtmlNode row)
        {
            var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var cells = DirectCells(row);
            for (var i = 0; i < cells.Length; i++)
            {
                var key = HeaderKey(Text(cells[i]));
                if (!result.ContainsKey(key))
                {
                    result.Add(key, i);
                }
            }

            return result;
        }

        private static string Cell(HtmlNode[] cells, Dictionary<string, int> headers, string key, int fallback = -1)
        {
            var index = headers.TryGetValue(key, out var mapped) ? mapped : fallback;
            return index >= 0 && index < cells.Length ? Text(cells[index]) : string.Empty;
        }

        private static string LinkText(HtmlNode[] cells, Dictionary<string, int> headers, string key, int fallback = -1)
        {
            var index = headers.TryGetValue(key, out var mapped) ? mapped : fallback;
            if (index < 0 || index >= cells.Length)
            {
                return string.Empty;
            }

            var link = cells[index].SelectSingleNode(".//a");
            return NormalizeText(link?.InnerText ?? cells[index].InnerText);
        }

        public static async Task<List<RaceCardEntry>> GetRaceCardEntries(DateTime raceDate, string raceCourse, int raceNo)
        {
            var card = await GetRaceCard(raceDate, raceCourse, raceNo);
            return card.RaceCardEntries ?? new List<RaceCardEntry>();
        }

        public static async Task<RaceCard> GetRaceCard(DateTime raceDate, string raceCourse, int raceNo)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/racecard?RaceDate={date}&Racecourse={course}&RaceNo={raceNo}";
            var document = await GetDocumentAsync(url);
            var entries = new List<RaceCardEntry>();
            var standbyEntries = new List<RaceCardEntry>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var isStandbyTable = table.InnerText.Contains("Stand-by Starter", StringComparison.OrdinalIgnoreCase) ||
                                     table.InnerText.Contains("後備馬匹", StringComparison.Ordinal);
                var parsedRows = new List<RaceCardEntry>();
                var tableHeaders = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var headerRow in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var mappedHeaders = MapHeaders(headerRow);
                    if (mappedHeaders.ContainsKey("horseName"))
                    {
                        tableHeaders = mappedHeaders;
                        break;
                    }
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 10)
                    {
                        continue;
                    }

                    var headers = tableHeaders;
                    var horseCellIndex = headers.TryGetValue("horseName", out var mappedHorse) ? mappedHorse : -1;
                    if (horseCellIndex < 0)
                    {
                        continue;
                    }

                    var horseCell = horseCellIndex < cells.Length ? cells[horseCellIndex] : null;
                    var horseLink = horseCell?.SelectSingleNode(".//a[@href]");
                    var horseName = NormalizeText(horseLink?.InnerText ?? horseCell?.InnerText);
                    if (string.IsNullOrWhiteSpace(horseName))
                    {
                        continue;
                    }

                    var horseNoText = Cell(cells, headers, "horseNo", 0);
                    if (!int.TryParse(Regex.Match(horseNoText, @"\d+")?.Value, out var horseNo))
                    {
                        continue;
                    }

                    var jockeyCellIndex = headers.TryGetValue("jockey", out var mappedJockey) ? mappedJockey : -1;
                    var trainerCellIndex = headers.TryGetValue("trainer", out var mappedTrainer) ? mappedTrainer : -1;
                    var horseId = horseLink == null
                        ? string.Empty
                        : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty;

                    var entry = new RaceCardEntry
                    {
                        horseNo = horseNo,
                        last6Runs = Cell(cells, headers, "last6Runs", 1),
                        colour = GetRaceCardColour(horseCell),
                        horseName = horseName,
                        horseId = horseId,
                        brandNo = Cell(cells, headers, "brandNo", -1),
                        takeWeight = Cell(cells, headers, "takeWeight", 4),
                        jockey = jockeyCellIndex >= 0 && jockeyCellIndex < cells.Length
                            ? LinkText(cells, headers, "jockey", -1)
                            : string.Empty,
                        jockeyId = jockeyCellIndex >= 0 && jockeyCellIndex < cells.Length
                            ? GetLinkId(cells[jockeyCellIndex], "jockeyid") ?? string.Empty
                            : string.Empty,
                        draw = Cell(cells, headers, "draw", 6),
                        trainer = trainerCellIndex >= 0 && trainerCellIndex < cells.Length
                            ? LinkText(cells, headers, "trainer", -1)
                            : string.Empty,
                        trainerId = trainerCellIndex >= 0 && trainerCellIndex < cells.Length
                            ? GetLinkId(cells[trainerCellIndex], "trainerid") ?? string.Empty
                            : string.Empty,
                        rating = Cell(cells, headers, "rating", 8),
                        ratingChange = Cell(cells, headers, "ratingChange", 9),
                        horseWeightDeclare = Cell(cells, headers, "horseWeightDeclare", 10),
                        priority = Cell(cells, headers, "priority", 11),
                        gear = Cell(cells, headers, "gear", 12),
                        isStandby = isStandbyTable
                    };
                    if (isStandbyTable)
                    {
                        entry.takeWeight = cells.Length > 3 ? Text(cells[3]) : string.Empty;
                        entry.rating = cells.Length > 4 ? Text(cells[4]) : string.Empty;
                        entry.age = cells.Length > 5 ? Text(cells[5]) : string.Empty;
                        entry.last6Runs = cells.Length > 6 ? Text(cells[6]) : string.Empty;
                        entry.trainer = cells.Length > 7 ? Text(cells[7]) : string.Empty;
                        entry.priority = cells.Length > 8 ? Text(cells[8]) : string.Empty;
                        entry.gear = cells.Length > 9 ? Text(cells[9]) : string.Empty;
                        entry.horseWeightDeclare = cells.Length > 2 ? Text(cells[2]) : string.Empty;
                        entry.jockey = string.Empty;
                        entry.jockeyId = string.Empty;
                        entry.draw = string.Empty;
                    }

                    if (!parsedRows.Any(existing =>
                            (!string.IsNullOrEmpty(existing.horseId) && existing.horseId == entry.horseId) ||
                            existing.horseName.Equals(entry.horseName, StringComparison.OrdinalIgnoreCase)))
                    {
                        parsedRows.Add(entry);
                    }
                }

                if (isStandbyTable)
                {
                    standbyEntries.AddRange(parsedRows);
                }
                else
                {
                    entries.AddRange(parsedRows);
                }
            }

            entries = entries
                .GroupBy(entry => entry.horseId ?? entry.horseName)
                .Select(group => group.First())
                .ToList();
            standbyEntries = standbyEntries
                .GroupBy(entry => entry.horseId ?? entry.horseName)
                .Select(group => group.First())
                .ToList();

            if (entries.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no race card entries for {date} race {raceNo}.");
            }

            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var card = new RaceCard
            {
                raceDate = raceDate,
                raceCourse = course,
                raceNo = raceNo,
                RaceCardEntries = entries,
                StandbyRaceCardEntries = standbyEntries
            };

            var raceNameMatch = Regex.Match(bodyText, @"(?:Race\s+\d+\s*-\s*|第\s*\d+\s*場\s*-\s*)(.+?)((?:Wednesday|Tuesday|Monday|Thursday|Friday|Saturday|Sunday)|(?:202\d|19\d\d)年)");
            if (raceNameMatch.Success)
            {
                card.raceName = NormalizeText(raceNameMatch.Groups[1].Value);
            }
            else
            {
                var fallbackName = Regex.Match(bodyText, @"(?:Race\s+\d+\s*-\s*)([^0-9]+)");
                card.raceName = fallbackName.Success ? NormalizeText(fallbackName.Groups[1].Value) : string.Empty;
            }

            var distanceMatches = Regex.Matches(
                bodyText + " " + document.DocumentNode.InnerHtml,
                @"(\d{3,4})\s*(?:M\b|米)",
                RegexOptions.IgnoreCase);
            card.distance = distanceMatches
                .Cast<Match>()
                .Select(match => match.Groups[1].Value)
                .FirstOrDefault(value =>
                    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var distance) &&
                    distance >= 500) ?? string.Empty;
            var courseTypeMatch = Regex.Match(
                bodyText + " " + document.DocumentNode.InnerHtml,
                @"(Turf|All Weather|全天候|草地)[^,]*?""([^""]+)""\s*(?:賽道|Course)",
                RegexOptions.IgnoreCase);
            card.courseType = courseTypeMatch.Success
                ? $"{NormalizeText(courseTypeMatch.Groups[1].Value)}, \"{NormalizeText(courseTypeMatch.Groups[2].Value)}\""
                : string.Empty;
            if (string.IsNullOrWhiteSpace(card.courseType))
            {
                var surfaceMatch = Regex.Match(bodyText + " " + document.DocumentNode.InnerHtml,
                    @"(Turf|All Weather|AWT|全天候|草地)",
                    RegexOptions.IgnoreCase);
                card.courseType = surfaceMatch.Success ? NormalizeText(surfaceMatch.Groups[1].Value) : string.Empty;
            }
            var goingMatch = Regex.Match(bodyText, @"(?:Going:\s*)([^,]+)|(?:場地狀況:\s*)([^,]+)", RegexOptions.IgnoreCase);
            card.going = goingMatch.Success
                ? NormalizeText(goingMatch.Groups[1].Success ? goingMatch.Groups[1].Value : goingMatch.Groups[2].Value)
                : string.Empty;
            var classMatch = Regex.Match(bodyText, @"(?:Class\s*([0-9A-Za-z-]+)|第([一二三四五六]+\s*班))", RegexOptions.IgnoreCase);
            card.raceClass = classMatch.Success
                ? NormalizeText(classMatch.Groups[1].Success ? classMatch.Groups[1].Value : classMatch.Groups[2].Value)
                : string.Empty;
            var ratingMatch = Regex.Match(bodyText, @"Rating:\s*([0-9-]+)|評分:\s*([0-9-]+)");
            card.ratingRange = ratingMatch.Success
                ? NormalizeText(ratingMatch.Groups[1].Success ? ratingMatch.Groups[1].Value : ratingMatch.Groups[2].Value)
                : string.Empty;
            var prizeMatch = Regex.Match(bodyText, @"(?:Prize Money:\s*)(\$[\d,]+)|(?:獎金:\s*)(\$[\d,]+)");
            card.prizeMoney = prizeMatch.Success
                ? NormalizeText(prizeMatch.Groups[1].Success ? prizeMatch.Groups[1].Value : prizeMatch.Groups[2].Value).TrimEnd(',', ' ')
                : string.Empty;

            return card;
        }

        private static string GetRaceCardColour(HtmlNode? horseCell)
        {
            var tableImage = horseCell?.SelectSingleNode(".//img[@src]");
            if (tableImage != null)
            {
                return ResolveUrl(tableImage.GetAttributeValue("src", string.Empty)).AbsoluteUri;
            }

            return string.Empty;
        }

        public static async Task<List<RaceCard>> GetRaceCardsForMeeting(DateTime raceDate, string raceCourse)
        {
            var cards = new List<RaceCard>();
            for (var raceNo = 1; raceNo <= 12; raceNo++)
            {
                try
                {
                    cards.Add(await GetRaceCard(raceDate, raceCourse, raceNo));
                }
                catch (HkjcNoInformationException)
                {
                    break;
                }
            }

            if (cards.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no race cards for {raceDate:yyyy/MM/dd} at {raceCourse}");
            }

            return cards;
        }

        public static async Task<List<DrawStats>> GetDrawStatsList()
        {
            var url = $"{BaseUrl}/en-us/local/information/draw";
            var document = await GetDocumentAsync(url);
            var result = new List<DrawStats>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                var raceMatch = Regex.Match(tableText, @"(?:Race\s*|第\s*)(\d+)(?:\s*場)?");
                var raceNo = raceMatch.Success ? ParseInt(raceMatch.Groups[1].Value) : 0;
                if (raceNo == 0)
                {
                    continue;
                }

                var draw = new DrawStats
                {
                    raceNo = raceNo,
                    courseInfo = tableText,
                    DrawDetails = new List<DrawDetail>()
                };

                var hotPercents = Regex.Matches(tableText, @"(\d+)%").Cast<Match>().Select(match => match.Value).ToList();
                draw.hotPercentW = hotPercents.ElementAtOrDefault(0) ?? string.Empty;
                draw.hotPercentP = hotPercents.ElementAtOrDefault(1) ?? string.Empty;
                draw.hotPercentF = hotPercents.ElementAtOrDefault(2) ?? string.Empty;

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 10)
                    {
                        continue;
                    }

                    var headers = MapHeaders(row);
                    var drawText = Cell(cells, headers, "draw", 0);
                    if (!int.TryParse(Regex.Match(drawText, @"\d+")?.Value, out var drawNumber))
                    {
                        continue;
                    }

                    draw.DrawDetails.Add(new DrawDetail
                    {
                        draw = drawNumber,
                        runners = ParseInt(Text(cells[1]))
                    });

                    var detail = draw.DrawDetails.Last();
                    detail.win = ParseInt(Text(cells.ElementAtOrDefault(2)));
                    detail.second = ParseInt(Text(cells.ElementAtOrDefault(3)));
                    detail.third = ParseInt(Text(cells.ElementAtOrDefault(4)));
                    detail.forth = ParseInt(Text(cells.ElementAtOrDefault(5)));
                    detail.percentW = ParseInt(Text(cells.ElementAtOrDefault(6)));
                    detail.percentQ = ParseInt(Text(cells.ElementAtOrDefault(7)));
                    detail.percentP = ParseInt(Text(cells.ElementAtOrDefault(8)));
                    detail.percentF = ParseInt(Text(cells.ElementAtOrDefault(9)));
                }

                if (draw.DrawDetails.Count > 0 &&
                    !result.Any(existing => existing.raceNo == draw.raceNo))
                {
                    result.Add(draw);
                }
            }

            if (result.Count == 0)
            {
                throw new HkjcNoInformationException("HKJC returned no draw statistics.");
            }

            return result;
        }

        public static async Task<List<JockeyRaceRow>> GetJockeyRankingTable(string seasonType)
        {
            var season = NormalizeSeason(seasonType);
            var seasonCode = await GetSeasonCodeAsync(season);
            const string query = @"
query rw_GetJockeyRanking($season: String) {
  jockeyStat(season: $season) {
    code
    name_ch
    name_en
    status
    id
    isCurSsn
    season
    ssnStat {
      numFirst
      numSecond
      numThird
      numFourth
      numFifth
      numStarts
      stakeWon
      trk
      ven
    }
      dhStat {
        numFirst
        numSecond
        numThird
        numFourth
        numFifth
        numStarts
        stakeWon
        trk
        ven
      }
  }
}";

            using var document = await PostGraphQlAsync(new
            {
                variables = new { season = seasonCode },
                query
            });
            var result = new List<JockeyRaceRow>();
            if (!document.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("jockeyStat", out var jockeys) ||
                jockeys.ValueKind != JsonValueKind.Array)
            {
                throw new HkjcNoInformationException($"HKJC returned no jockey ranking for season {seasonCode}.");
            }

            foreach (var jockey in jockeys.EnumerateArray())
            {
                var jockeyId = GetJsonString(jockey, "id");
                var jockeyName = GetJsonString(jockey, "name_en");
                if (string.IsNullOrWhiteSpace(jockeyId) ||
                    string.IsNullOrWhiteSpace(jockeyName) ||
                    !jockey.TryGetProperty("ssnStat", out var stats) ||
                    stats.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var allStats = FindAllVenueStats(stats);
                if (allStats.ValueKind == JsonValueKind.Undefined)
                {
                    continue;
                }

                result.Add(new JockeyRaceRow
                {
                    jockeyName = jockeyName,
                    jockeyId = jockeyId,
                    count1st = GetJsonInt(allStats, "numFirst"),
                    count2nd = GetJsonInt(allStats, "numSecond"),
                    count3rd = GetJsonInt(allStats, "numThird"),
                    count4th = GetJsonInt(allStats, "numFourth"),
                    count5th = GetJsonInt(allStats, "numFifth"),
                    totalRide = GetJsonInt(allStats, "numStarts"),
                    stakesWon = GetJsonInt(allStats, "stakeWon")
                });
            }

            if (result.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no jockey ranking for season {seasonCode}.");
            }

            return result;
        }

        public static async Task<List<TrainerRaceRow>> GetTrainerRankingTable(string seasonType)
        {
            var season = NormalizeSeason(seasonType);
            var seasonCode = await GetSeasonCodeAsync(season);
            const string query = @"
query rw_GetTrainerRanking($season: String) {
  trainerStat(season: $season) {
    code
    name_ch
    name_en
    status
    id
    isCurSsn
    season
    visitingIndex
    ssnStat {
      numFirst
      numSecond
      numThird
      numFourth
      numFifth
      numStarts
      stakeWon
      trk
      ven
    }
    dhStat {
      numFirst
      numSecond
      numThird
      numFourth
      numFifth
      numStarts
      stakeWon
      trk
      ven
    }
  }
}";

            using var document = await PostGraphQlAsync(new
            {
                variables = new { season = seasonCode },
                query
            });
            var result = new List<TrainerRaceRow>();
            if (!document.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("trainerStat", out var trainers) ||
                trainers.ValueKind != JsonValueKind.Array)
            {
                throw new HkjcNoInformationException($"HKJC returned no trainer ranking for season {seasonCode}.");
            }

            foreach (var trainer in trainers.EnumerateArray())
            {
                var trainerId = GetJsonString(trainer, "id");
                var trainerName = GetJsonString(trainer, "name_en");
                if (string.IsNullOrWhiteSpace(trainerId) ||
                    string.IsNullOrWhiteSpace(trainerName) ||
                    !trainer.TryGetProperty("ssnStat", out var stats) ||
                    stats.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var allStats = FindAllVenueStats(stats);
                if (allStats.ValueKind == JsonValueKind.Undefined)
                {
                    continue;
                }

                result.Add(new TrainerRaceRow
                {
                    trainerName = trainerName,
                    trainerId = trainerId,
                    count1st = GetJsonInt(allStats, "numFirst"),
                    count2nd = GetJsonInt(allStats, "numSecond"),
                    count3rd = GetJsonInt(allStats, "numThird"),
                    count4th = GetJsonInt(allStats, "numFourth"),
                    count5th = GetJsonInt(allStats, "numFifth"),
                    totalRun = GetJsonInt(allStats, "numStarts"),
                    stakesWon = GetJsonInt(allStats, "stakeWon")
                });
            }

            if (result.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no trainer ranking for season {seasonCode}.");
            }

            return result;
        }

        private static bool cellsTextContains(string text, params string[] values)
        {
            return values.All(value => text.Contains(value, StringComparison.OrdinalIgnoreCase));
        }

        private static async Task<JsonDocument> PostGraphQlAsync(object payload)
        {
            const string GraphQlUrl = "https://info.cld.hkjc.com/graphql/base/";
            var json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, GraphQlUrl)
            {
                Content = content
            };
            request.Headers.Referrer = new Uri(BaseUrl + "/");
            request.Headers.TryAddWithoutValidation("Origin", BaseUrl);
            using var response = await HttpClient.SendAsync(request);
            var responseText = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"HKJC GraphQL returned {(int)response.StatusCode} ({response.ReasonPhrase}).",
                    null,
                    response.StatusCode);
            }

            if (string.IsNullOrWhiteSpace(responseText))
            {
                throw new HkjcNoInformationException("HKJC GraphQL returned an empty response.");
            }

            return JsonDocument.Parse(responseText);
        }

        private static async Task<string> GetSeasonCodeAsync(string season)
        {
            const string query = @"
query rw_RacingSeasonPeriod($locSim: LocalSim) {
  racingSeasonPeriod(locSim: $locSim) {
    code
    endDate
    startDate
  }
}";

            using var document = await PostGraphQlAsync(new
            {
                variables = new { locSim = "LOCAL" },
                query
            });

            if (!document.RootElement.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("racingSeasonPeriod", out var periods) ||
                periods.ValueKind != JsonValueKind.Array)
            {
                throw new HkjcNoInformationException("HKJC returned no racing season period.");
            }

            var periodList = periods.EnumerateArray().ToArray();
            if (periodList.Length == 0)
            {
                throw new HkjcNoInformationException("HKJC returned no racing season period.");
            }

            var index = season.Equals("Previous", StringComparison.OrdinalIgnoreCase) && periodList.Length > 1
                ? 1
                : 0;
            var code = GetJsonString(periodList[index], "code");
            if (string.IsNullOrWhiteSpace(code))
            {
                throw new HkjcNoInformationException($"HKJC returned no {season.ToLowerInvariant()} racing season code.");
            }

            return code;
        }

        private static JsonElement FindAllVenueStats(JsonElement stats)
        {
            JsonElement fallback = default;
            foreach (var stat in stats.EnumerateArray())
            {
                if (fallback.ValueKind == JsonValueKind.Undefined)
                {
                    fallback = stat;
                }

                var track = GetJsonString(stat, "trk");
                var venue = GetJsonString(stat, "ven");
                if (track.Equals("ALL", StringComparison.OrdinalIgnoreCase) &&
                    venue.Equals("ALL", StringComparison.OrdinalIgnoreCase))
                {
                    return stat;
                }
            }

            return fallback;
        }

        private static string GetJsonString(JsonElement element, string propertyName)
        {
            if (!element.TryGetProperty(propertyName, out var property))
            {
                return string.Empty;
            }

            return property.ValueKind switch
            {
                JsonValueKind.String => property.GetString() ?? string.Empty,
                JsonValueKind.Number => property.GetRawText(),
                _ => string.Empty
            };
        }

        private static int GetJsonInt(JsonElement element, string propertyName)
        {
            if (!element.TryGetProperty(propertyName, out var property))
            {
                return 0;
            }

            if (property.ValueKind == JsonValueKind.Number)
            {
                return property.TryGetInt32(out var number) ? number : ParseInt(property.GetRawText());
            }

            return ParseInt(property.ValueKind == JsonValueKind.String ? property.GetString() : string.Empty);
        }

        private static string NormalizeSeason(string seasonType)
        {
            return seasonType?.Trim().Equals("Previous", StringComparison.OrdinalIgnoreCase) == true
                ? "Previous"
                : "Current";
        }

        public static async Task<Tuple<Horse, bool>> GetHorseRecord(string horseID)
        {
            if (string.IsNullOrWhiteSpace(horseID))
            {
                throw new ArgumentException("Horse ID is required.", nameof(horseID));
            }

            var url = $"{BaseUrl}/en-us/local/information/horse?horseid={Uri.EscapeDataString(horseID)}";
            var document = await GetDocumentAsync(url);
            var result = new Horse
            {
                id = horseID,
                horseFormRecords = new List<HorseFormRecord>()
            };

            var title = document.DocumentNode.SelectSingleNode("//title");
            var titleText = NormalizeText(title?.InnerText);
            result.name = titleText.Split(" - ", StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;

            var info = new HorseInfo();
            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 2)
                    {
                        continue;
                    }

                    var label = NormalizeText(cells[0].InnerText);
                    var value = NormalizeText(cells[1].InnerText);
                    MapHorseInfoLabel(info, label, value);
                }
            }

            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            MapHorseInfoFallback(info, bodyText);

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 15)
                    {
                        continue;
                    }

                    var headers = MapHeaders(row);
                    var raceText = NormalizeText(row.InnerText);
                    var hasHorseFormHeader = cellsTextContains(raceText, "Index", "Win Odds") ||
                                             cellsTextContains(raceText, "場次", "獨贏");
                    if (hasHorseFormHeader)
                    {
                        continue;
                    }

                    var indexText = Cell(cells, headers, "raceIndex", 0);
                    var raceLink = cells[0].SelectSingleNode(".//a[@href]");
                    if (raceLink == null && cells.Length > 1)
                    {
                        raceLink = cells[1].SelectSingleNode(".//a[@href]");
                    }

                    if (!int.TryParse(Regex.Match(indexText, @"\d+")?.Value, out var index))
                    {
                        continue;
                    }

                    var record = new HorseFormRecord
                    {
                        index = index,
                        raceURL = raceLink == null ? string.Empty : ResolveUrl(raceLink.GetAttributeValue("href", string.Empty)).AbsoluteUri,
                        placing = Cell(cells, headers, "placing", 1),
                        raceDate = cells.Length > 2 ? Text(cells[2]) : string.Empty,
                        trackCourse = Cell(cells, headers, "trackCourse", 3),
                        distance = ParseInt(Cell(cells, headers, "distance", 4)),
                        going = Cell(cells, headers, "going", 5),
                        raceClass = Cell(cells, headers, "raceClass", 6),
                        draw = ParseInt(Cell(cells, headers, "draw", 7)),
                        rtg = ParseInt(Cell(cells, headers, "rating", 8)),
                        trainer = LinkText(cells, headers, "trainer", 9),
                        jockey = LinkText(cells, headers, "jockey", 10),
                        LBW = Cell(cells, headers, "lengthBehind", 11),
                        winOdds = ParseDouble(Cell(cells, headers, "winOdds", 12)),
                        actualWeight = ParseInt(Cell(cells, headers, "actualWeight", 13)),
                        runningPosition = Cell(cells, headers, "runningPosition", 14),
                        finishTime = Cell(cells, headers, "finishTime", 15),
                        bodyWeight = ParseInt(Cell(cells, headers, "horseWeightDeclare", 16)),
                        gear = Cell(cells, headers, "gear", 17)
                    };
                    result.horseFormRecords.Add(record);
                }
            }

            result.horseFormRecords = result.horseFormRecords
                .Where(record => record.index > 0)
                .GroupBy(record => record.raceURL ?? record.index.ToString(CultureInfo.InvariantCulture))
                .Select(group => group.First())
                .ToList();

            var sameSireLinks = document.DocumentNode.SelectNodes("//select//option[@value]");
            if (sameSireLinks != null)
            {
                info.sameSire = sameSireLinks
                    .Select(option => new HorseItem
                    {
                        horseID = option.GetAttributeValue("value", string.Empty),
                        horseName = NormalizeText(option.InnerText)
                    })
                    .Where(item => !string.IsNullOrWhiteSpace(item.horseID))
                    .ToList();
            }

            result.info = info;
            var found = !string.IsNullOrWhiteSpace(result.name) || info.currentRating > 0;
            return new Tuple<Horse, bool>(result, found);
        }

        private static void MapHorseInfoLabel(HorseInfo info, string label, string value)
        {
            if (label.Contains("Country of Origin", StringComparison.OrdinalIgnoreCase) ||
                label.Contains("出身地", StringComparison.Ordinal))
            {
                var parts = value.Split('/', StringSplitOptions.TrimEntries);
                info.countryOrigin = parts.ElementAtOrDefault(0) ?? string.Empty;
                info.age = ParseInt(parts.ElementAtOrDefault(1));
            }
            else if (label.Contains("Colour", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("毛色", StringComparison.Ordinal))
            {
                var parts = value.Split('/', StringSplitOptions.TrimEntries);
                info.colour = parts.ElementAtOrDefault(0) ?? string.Empty;
                info.sex = parts.ElementAtOrDefault(1) ?? string.Empty;
            }
            else if (label.Contains("Import Type", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("進口類別", StringComparison.Ordinal))
            {
                info.importType = value;
            }
            else if (label.Contains("Season Stakes", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("今季獎金", StringComparison.Ordinal))
            {
                info.seasonStakes = ParseInt(value);
            }
            else if (label.Contains("Total Stakes", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("總獎金", StringComparison.Ordinal))
            {
                info.totalStakes = ParseInt(value);
            }
            else if (label.Contains("1-2-3-Starts", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("冠-亞-季", StringComparison.Ordinal))
            {
                info.countFirstThreeAndStarts = value
                    .Split(new[] { '-', '/' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(part => ParseInt(part))
                    .Take(4)
                    .ToArray();
            }
            else if (label.Contains("past 10", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("最近十", StringComparison.Ordinal))
            {
                info.countStartsInPast10Races = ParseInt(value);
            }
            else if (label.Contains("Current Location", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("現在位置", StringComparison.Ordinal))
            {
                info.currentStableLocation = value;
                var dateMatch = Regex.Match(value, @"\d{1,2}/\d{1,2}/\d{4}");
                if (dateMatch.Success)
                {
                    info.arrivalDate = ParseDate(dateMatch.Value);
                }
            }
            else if (label.Contains("Arrival Date", StringComparison.OrdinalIgnoreCase))
            {
                info.arrivalDate = ParseDate(value);
            }
            else if (label.Contains("Import Date", StringComparison.OrdinalIgnoreCase))
            {
                info.importDate = ParseDate(value);
            }
            else if (label.Contains("Trainer", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("練馬師", StringComparison.Ordinal))
            {
                info.trainer = value;
            }
            else if (label.Contains("Owner", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("馬主", StringComparison.Ordinal))
            {
                info.owner = value;
            }
            else if (label.Contains("Current Rating", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("現時評分", StringComparison.Ordinal))
            {
                info.currentRating = ParseInt(value);
            }
            else if (label.Contains("Season Rating", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("季初評分", StringComparison.Ordinal))
            {
                info.startofSeasonRating = ParseInt(value);
            }
            else if (label.Contains("Sire", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("父系", StringComparison.Ordinal))
            {
                info.sire = value;
            }
            else if (label.Contains("Dam's Sire", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("外祖父", StringComparison.Ordinal))
            {
                info.damSire = value;
            }
            else if (label.Contains("Dam", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("母系", StringComparison.Ordinal))
            {
                info.dam = value;
            }
        }

        private static void MapHorseInfoFallback(HorseInfo info, string bodyText)
        {
            if (info.countryOrigin == null)
            {
                var match = Regex.Match(bodyText, @"Country of Origin\s*/\s*Age\s*:\s*(.*?)\s+Colour");
                if (match.Success)
                {
                    var parts = match.Groups[1].Value.Split('/', StringSplitOptions.TrimEntries);
                    info.countryOrigin = parts.ElementAtOrDefault(0) ?? string.Empty;
                    info.age = ParseInt(parts.ElementAtOrDefault(1));
                }
            }
        }

        public static async Task<List<Horse>> GetHorseIDNameList(int chineseCount = 2)
        {
            lock (HorseListLock)
            {
                if (horseListCache != null)
                {
                    return new List<Horse>(horseListCache);
                }
            }

            var horses = new List<Horse>();
            foreach (var index in Enumerable.Range(0, 26).Select(number => (char)('A' + number)))
            {
                var url = $"{BaseUrl}/en-us/local/information/selecthorsebychar?ordertype={index}";
                try
                {
                    var document = await GetDocumentAsync(url);
                    foreach (var link in document.DocumentNode.SelectNodes("//a[@href]") ?? new HtmlNodeCollection(null))
                    {
                        var href = link.GetAttributeValue("href", string.Empty);
                        if (!href.Contains("horse", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        var horseId = GetQueryValue(href, "horseid");
                        var name = NormalizeText(link.InnerText);
                        if (!string.IsNullOrWhiteSpace(horseId) &&
                            !string.IsNullOrWhiteSpace(name) &&
                            !horses.Any(horse => horse.id == horseId))
                        {
                            horses.Add(new Horse { id = horseId, name = name });
                        }
                    }
                }
                catch (HkjcNoInformationException)
                {
                    continue;
                }
            }

            if (horses.Count == 0)
            {
                throw new HkjcNoInformationException("HKJC returned no horse index entries.");
            }

            lock (HorseListLock)
            {
                horseListCache = new List<Horse>(horses);
            }

            return horses;
        }

        public static async Task<List<Horse>> GetAllHorseIDNameList()
        {
            return await GetHorseIDNameList();
        }

        public static async Task<Tuple<List<RidingRecord>, bool>> GetRidingRecords(string jockeyID, string seasonType, int pageID = 1)
        {
            if (string.IsNullOrWhiteSpace(jockeyID))
            {
                throw new ArgumentException("Jockey ID is required.", nameof(jockeyID));
            }

            var season = NormalizeSeason(seasonType);
            var url = $"{BaseUrl}/en-us/local/information/jockeypastrec?jockeyid={Uri.EscapeDataString(jockeyID)}&season={season}&PageNum={pageID}";
            var document = await GetDocumentAsync(url);
            var result = new List<RidingRecord>();
            var isNextPage = document.DocumentNode
                .SelectNodes("//a[@href]")
                ?.Any(link => NormalizeText(link.InnerText).Equals("Next", StringComparison.OrdinalIgnoreCase) ||
                              NormalizeText(link.InnerText).Equals("下一頁", StringComparison.Ordinal)) == true;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 13)
                    {
                        continue;
                    }

                    var headers = MapHeaders(row);
                    var raceLink = cells[0].SelectSingleNode(".//a[@href]");
                    var indexText = raceLink == null ? Text(cells[0]) : Text(raceLink);
                    if (!int.TryParse(Regex.Match(indexText, @"\d+")?.Value, out var index))
                    {
                        continue;
                    }

                    result.Add(new RidingRecord
                    {
                        index = index,
                        raceURL = raceLink == null ? string.Empty : ResolveUrl(raceLink.GetAttributeValue("href", string.Empty)).AbsoluteUri,
                        placing = Cell(cells, headers, "placing", 1),
                        trackCourse = Cell(cells, headers, "trackCourse", 2),
                        distance = ParseInt(Cell(cells, headers, "distance", 3)),
                        raceClass = Cell(cells, headers, "raceClass", 4),
                        going = Cell(cells, headers, "going", 5),
                        horse = LinkText(cells, headers, "horseName", 6),
                        draw = ParseInt(Cell(cells, headers, "draw", 7)),
                        rtg = ParseInt(Cell(cells, headers, "rating", 8)),
                        trainer = LinkText(cells, headers, "trainer", 9),
                        gear = Cell(cells, headers, "gear", 10),
                        bodyWeight = ParseInt(Cell(cells, headers, "horseWeightDeclare", 11)),
                        actualWeight = ParseInt(Cell(cells, headers, "actualWeight", 12))
                    });
                }
            }

            result = result
                .Where(record => record.index > 0)
                .GroupBy(record => record.raceURL ?? record.index.ToString(CultureInfo.InvariantCulture))
                .Select(group => group.First())
                .ToList();

            if (result.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no riding records for jockey {jockeyID}.");
            }

            return new Tuple<List<RidingRecord>, bool>(result, isNextPage);
        }

        public static async Task<List<RidingRecord>> GetFullRidingRecords(string jockeyID, string seasonType)
        {
            var result = new List<RidingRecord>();
            var pageID = 1;
            bool isNextPage;
            do
            {
                var page = await GetRidingRecords(jockeyID, seasonType, pageID);
                result.AddRange(page.Item1);
                isNextPage = page.Item2;
                pageID++;
            } while (isNextPage);

            return result;
        }

        public static async Task<Tuple<List<RunnerRecord>, bool>> GetRunnerRecords(string trainerID, string seasonType, int pageID = 1)
        {
            if (string.IsNullOrWhiteSpace(trainerID))
            {
                throw new ArgumentException("Trainer ID is required.", nameof(trainerID));
            }

            var season = NormalizeSeason(seasonType);
            var url = $"{BaseUrl}/en-us/local/information/trainerpastrec?trainerid={Uri.EscapeDataString(trainerID)}&season={season}&PageNum={pageID}";
            var document = await GetDocumentAsync(url);
            var result = new List<RunnerRecord>();
            var isNextPage = document.DocumentNode
                .SelectNodes("//a[@href]")
                ?.Any(link => NormalizeText(link.InnerText).Equals("Next", StringComparison.OrdinalIgnoreCase) ||
                              NormalizeText(link.InnerText).Equals("下一頁", StringComparison.Ordinal)) == true;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 16)
                    {
                        continue;
                    }

                    var raceLink = cells[0].SelectSingleNode(".//a[@href]");
                    var indexText = raceLink == null ? Text(cells[0]) : Text(raceLink);
                    if (!int.TryParse(Regex.Match(indexText, @"\d+")?.Value, out var index))
                    {
                        continue;
                    }

                    var headers = MapHeaders(row);
                    result.Add(new RunnerRecord
                    {
                        index = index,
                        raceURL = raceLink == null ? string.Empty : ResolveUrl(raceLink.GetAttributeValue("href", string.Empty)).AbsoluteUri,
                        horse = LinkText(cells, headers, "horseName", 1),
                        placing = Cell(cells, headers, "placing", 2),
                        trackCourse = Cell(cells, headers, "trackCourse", 3),
                        distance = ParseInt(Cell(cells, headers, "distance", 4)),
                        going = Cell(cells, headers, "going", 5),
                        draw = ParseInt(Cell(cells, headers, "draw", 6)),
                        rtg = ParseInt(Cell(cells, headers, "rating", 7)),
                        winOdds = ParseDouble(Cell(cells, headers, "winOdds", 8)),
                        jockey = LinkText(cells, headers, "jockey", 9),
                        gear = Cell(cells, headers, "gear", 10),
                        bodyWeight = ParseInt(Cell(cells, headers, "horseWeightDeclare", 11)),
                        actualWeight = ParseInt(Cell(cells, headers, "actualWeight", 12)),
                        horseFirst = Cell(cells, headers, "horseFirst", 13),
                        horseSecond = Cell(cells, headers, "horseSecond", 14),
                        horseThird = Cell(cells, headers, "horseThird", 15)
                    });
                }
            }

            result = result
                .Where(record => record.index > 0)
                .GroupBy(record => record.raceURL ?? record.index.ToString(CultureInfo.InvariantCulture))
                .Select(group => group.First())
                .ToList();

            if (result.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no runner records for trainer {trainerID}.");
            }

            return new Tuple<List<RunnerRecord>, bool>(result, isNextPage);
        }

        public static async Task<List<RunnerRecord>> GetFullRunnerRecords(string trainerID, string seasonType)
        {
            var result = new List<RunnerRecord>();
            var pageID = 1;
            bool isNextPage;
            do
            {
                var page = await GetRunnerRecords(trainerID, seasonType, pageID);
                result.AddRange(page.Item1);
                isNextPage = page.Item2;
                pageID++;
            } while (isNextPage);

            return result;
        }

        public static async Task<RaceResult> GetRaceResult(DateTime raceDate, string raceCourse, int raceNo)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/localresults?RaceDate={date}&Racecourse={course}&RaceNo={raceNo}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);

            var result = new RaceResult
            {
                raceDate = raceDate,
                raceCourse = course,
                raceNo = raceNo
            };

            var raceNameMatch = Regex.Match(bodyText, @"(?:Race\s+\d+\s*(?:-\s*)?|第\s*\d+\s*場\s*(?:-\s*)?)(.+?)(?:\n|HK\$|\$|Prizemoney|獎金)", RegexOptions.IgnoreCase);
            result.raceName = raceNameMatch.Success
                ? NormalizeText(raceNameMatch.Groups[1].Value)
                : string.Empty;

            var distanceMatch = Regex.Match(bodyText, @"(\d{3,4})\s*(?:M\b|米)");
            result.distance = distanceMatch.Success ? distanceMatch.Groups[1].Value : string.Empty;
            var prizeMatch = Regex.Match(bodyText, @"(?:HK\$|HK\\\$)\s*([\d,]+)|(?:獎金\s*:?\s*)\$([\d,]+)");
            result.prizeMoney = prizeMatch.Success
                ? "$" + NormalizeText(prizeMatch.Groups[1].Success ? prizeMatch.Groups[1].Value : prizeMatch.Groups[2].Value)
                : string.Empty;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 10)
                    {
                        continue;
                    }

                    var headers = MapHeaders(row);
                    var placingText = Cell(cells, headers, "placing", 0);
                    if (!int.TryParse(Regex.Match(placingText, @"\d+")?.Value, out var placing))
                    {
                        continue;
                    }

                    var horseNo = ParseInt(Cell(cells, headers, "horseNo", 1));
                    if (horseNo == 0)
                    {
                        continue;
                    }

                    var horseCellIndex = headers.TryGetValue("horseName", out var horseIndex) ? horseIndex : 2;
                    var jockeyIndex = headers.TryGetValue("jockey", out var jockeyCell) ? jockeyCell : 3;
                    var trainerIndex = headers.TryGetValue("trainer", out var trainerCell) ? trainerCell : 4;
                    var horseCell = horseCellIndex < cells.Length ? cells[horseCellIndex] : null;
                    var jockeyCellNode = jockeyIndex < cells.Length ? cells[jockeyIndex] : null;
                    var trainerCellNode = trainerIndex < cells.Length ? cells[trainerIndex] : null;
                    var horseLink = horseCell?.SelectSingleNode(".//a[@href]");

                    result.entries.Add(new RaceResultEntry
                    {
                        placing = placing,
                        horseNo = horseNo,
                        horseName = LinkText(cells, headers, "horseName", 2),
                        horseId = horseLink == null
                            ? string.Empty
                            : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        jockey = jockeyCellNode == null ? string.Empty : LinkText(cells, headers, "jockey", 3),
                        jockeyId = jockeyCellNode == null ? string.Empty : GetLinkId(jockeyCellNode, "jockeyid") ?? string.Empty,
                        trainer = trainerCellNode == null ? string.Empty : LinkText(cells, headers, "trainer", 4),
                        trainerId = trainerCellNode == null ? string.Empty : GetLinkId(trainerCellNode, "trainerid") ?? string.Empty,
                        actualWeight = ParseInt(Cell(cells, headers, "actualWeight", 5)),
                        horseWeight = ParseInt(Cell(cells, headers, "horseWeightDeclare", 6)),
                        draw = ParseInt(Cell(cells, headers, "draw", 7)),
                        lengthBehind = Cell(cells, headers, "lengthBehind", 9),
                        runningPosition = Cell(cells, headers, "runningPosition", 10),
                        finishTime = Cell(cells, headers, "finishTime", 11),
                        winOdds = ParseDouble(Cell(cells, headers, "winOdds", 12))
                    });
                }

                var tableText = NormalizeText(table.InnerText);
                if (tableText.Contains("Payout", StringComparison.OrdinalIgnoreCase) ||
                    tableText.Contains("派彩", StringComparison.Ordinal))
                {
                    foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                    {
                        var cells = DirectCells(row);
                        if (cells.Length == 3)
                        {
                            result.payouts.Add(new RaceResultPayout
                            {
                                poolName = Text(cells[0]),
                                winningCombination = Text(cells[1]),
                                payout = Text(cells[2])
                            });
                        }
                    }
                }

                if (tableText.Contains("Racecourse", StringComparison.OrdinalIgnoreCase) ||
                    tableText.Contains("競賽事件", StringComparison.Ordinal))
                {
                    foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                    {
                        var cells = DirectCells(row);
                        if (cells.Length < 4)
                        {
                            continue;
                        }

                        var placing = ParseInt(Text(cells[0]));
                        var horseNo = ParseInt(Text(cells[1]));
                        if (placing == 0 || horseNo == 0)
                        {
                            continue;
                        }

                        var horseLink = cells[2].SelectSingleNode(".//a[@href]");
                        result.incidents.Add(new RaceResultIncident
                        {
                            placing = placing,
                            horseNo = horseNo,
                            horseName = Text(cells[2]),
                            horseId = horseLink == null
                                ? string.Empty
                                : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                            incident = Text(cells[3])
                        });
                    }
                }
            }

            result.entries = result.entries
                .GroupBy(entry => entry.horseNo)
                .Select(group => group.First())
                .OrderBy(entry => entry.placing)
                .ToList();

            if (result.entries.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no race result entries for {date} race {raceNo}.");
            }

            return result;
        }

        public static async Task<List<string>> GetRunnerRecordsByRace(string url)
        {
            var document = await GetDocumentAsync(url);
            var horseRatios = new List<string>();

            foreach (var node in document.DocumentNode.SelectNodes("//*[@id]") ?? new HtmlNodeCollection(null))
            {
                var id = node.GetAttributeValue("id", string.Empty);
                var match = Regex.Match(id, @"(?:qb[_-])?[A-Za-z]+[_-](\d+)[_-](\d+)", RegexOptions.IgnoreCase);
                if (!match.Success)
                {
                    continue;
                }

                var text = Text(node);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    horseRatios.Add($"{match.Groups[1].Value}_{match.Groups[2].Value}: {text}");
                }
            }

            return horseRatios;
        }
    }
}
