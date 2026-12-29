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
        private const int MaxRecordPages = 100;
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

            if (header.Contains("int'l") || header.Contains("intl") ||
                header.Contains("international") || header.Contains("國際評分"))
            {
                return "intlRating";
            }

            if (header.Contains("over wt") || header.Contains("超磅"))
            {
                return "probableOverWeight";
            }

            if ((header.Contains("wt") && header.Contains("+/-")) || header.Contains("體重+/-"))
            {
                return "horseWeightDiff";
            }

            if (header.Contains("horse wt") || header.Contains("排位體重") || header.Contains("馬匹體重"))
            {
                return "horseWeightDeclare";
            }

            if (header.Contains("actual wt") || header.Contains("act. wt") || header.Contains("實際負磅"))
            {
                return "actualWeight";
            }

            if (header.Contains("best time") || header.Contains("最佳時間"))
            {
                return "bestTime";
            }

            if (header == "wfa" || header.Contains("分齡讓磅"))
            {
                return "handicapWeight";
            }

            if (header == "sex" || header.Contains("性別"))
            {
                return "sex";
            }

            if (header.Contains("season stakes") || header.Contains("今季獎金"))
            {
                return "seasonStakes";
            }

            if (header.Contains("owner") || header.Contains("馬主"))
            {
                return "owner";
            }

            if (header.Contains("sire") || header.Contains("父系"))
            {
                return "sire";
            }

            if (header.Contains("dam") || header.Contains("母系"))
            {
                return "dam";
            }

            if (header.Contains("import cat") || header.Contains("進口類別"))
            {
                return "importCat";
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

            if (header.Contains("draw") || header == "dr." || header.Contains("檔位"))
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

            if (header.Contains("place") || header.StartsWith("pla") || header.Contains("名次"))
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

        private static readonly HashSet<string> KnownHeaderKeys = new(StringComparer.OrdinalIgnoreCase)
        {
            "ratingChange", "intlRating", "probableOverWeight", "horseWeightDiff",
            "horseWeightDeclare", "actualWeight", "bestTime", "handicapWeight", "sex",
            "seasonStakes", "owner", "sire", "dam", "importCat", "horseNo", "last6Runs",
            "colour", "horseName", "brandNo", "takeWeight", "jockey", "trainer", "draw",
            "priority", "gear", "rating", "placing", "lengthBehind", "finishTime",
            "runningPosition", "winOdds", "raceIndex", "trackCourse", "distance",
            "going", "raceClass", "age", "count1st", "count2nd", "count3rd", "count4th",
            "count5th", "total", "stakesWon"
        };

        /// <summary>
        /// Map columns from the table's header row (the first row whose cells mostly
        /// map to known header keys), never from a data row: cell values containing
        /// keywords like "class" or "draw" would otherwise hijack column indexes.
        /// </summary>
        private static Dictionary<string, int> FindHeaderRow(HtmlNode table)
        {
            foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
            {
                var mapped = MapHeaders(row);
                if (mapped.Keys.Count(key => KnownHeaderKeys.Contains(key)) >= 4)
                {
                    return mapped;
                }
            }

            return new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Drop later duplicates by key, but always keep items whose key is
        /// empty: an empty key means "unknown", not "same record".
        /// </summary>
        private static List<T> DedupeBy<T>(IEnumerable<T> items, Func<T, string?> keySelector)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<T>();
            foreach (var item in items)
            {
                var key = keySelector(item);
                if (string.IsNullOrWhiteSpace(key) || seen.Add(key))
                {
                    result.Add(item);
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
                        brandNo = Cell(cells, headers, "brandNo", 4),
                        takeWeight = Cell(cells, headers, "takeWeight", 5),
                        jockey = jockeyCellIndex >= 0 && jockeyCellIndex < cells.Length
                            ? LinkText(cells, headers, "jockey", -1)
                            : string.Empty,
                        jockeyId = jockeyCellIndex >= 0 && jockeyCellIndex < cells.Length
                            ? GetLinkId(cells[jockeyCellIndex], "jockeyid") ?? string.Empty
                            : string.Empty,
                        probableOverWeight = Cell(cells, headers, "probableOverWeight", 7),
                        draw = Cell(cells, headers, "draw", 8),
                        trainer = trainerCellIndex >= 0 && trainerCellIndex < cells.Length
                            ? LinkText(cells, headers, "trainer", -1)
                            : string.Empty,
                        trainerId = trainerCellIndex >= 0 && trainerCellIndex < cells.Length
                            ? GetLinkId(cells[trainerCellIndex], "trainerid") ?? string.Empty
                            : string.Empty,
                        intlRating = Cell(cells, headers, "intlRating", 10),
                        rating = Cell(cells, headers, "rating", 11),
                        ratingChange = Cell(cells, headers, "ratingChange", 12),
                        horseWeightDeclare = Cell(cells, headers, "horseWeightDeclare", 13),
                        horseWeightDiff = Cell(cells, headers, "horseWeightDiff", 14),
                        bestTime = Cell(cells, headers, "bestTime", 15),
                        age = Cell(cells, headers, "age", 16),
                        handicapWeight = Cell(cells, headers, "handicapWeight", 17),
                        sex = Cell(cells, headers, "sex", 18),
                        seasonStakes = Cell(cells, headers, "seasonStakes", 19),
                        priority = Cell(cells, headers, "priority", 20),
                        gear = Cell(cells, headers, "gear", 21),
                        owner = Cell(cells, headers, "owner", 22),
                        sire = Cell(cells, headers, "sire", 23),
                        dam = Cell(cells, headers, "dam", 24),
                        importCat = Cell(cells, headers, "importCat", 25),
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
                        // Standby table has a different layout; do not carry over
                        // main-table columns mapped above.
                        entry.probableOverWeight = string.Empty;
                        entry.intlRating = string.Empty;
                        entry.ratingChange = string.Empty;
                        entry.horseWeightDiff = string.Empty;
                        entry.bestTime = string.Empty;
                        entry.handicapWeight = string.Empty;
                        entry.sex = string.Empty;
                        entry.seasonStakes = string.Empty;
                        entry.owner = string.Empty;
                        entry.sire = string.Empty;
                        entry.dam = string.Empty;
                        entry.importCat = string.Empty;
                    }

                    if (!parsedRows.Any(existing =>
                            (!string.IsNullOrEmpty(existing.horseId) && existing.horseId == entry.horseId) ||
                            (string.IsNullOrEmpty(existing.horseId) && string.IsNullOrEmpty(entry.horseId) &&
                             existing.horseName.Equals(entry.horseName, StringComparison.OrdinalIgnoreCase))))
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

            entries = DedupeBy(entries, entry =>
                string.IsNullOrEmpty(entry.horseId) ? entry.horseName : entry.horseId);
            standbyEntries = DedupeBy(standbyEntries, entry =>
                string.IsNullOrEmpty(entry.horseId) ? entry.horseName : entry.horseId);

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
            var startTimeMatch = Regex.Match(bodyText, @"(?:,\s*)?(\d{1,2}:\d{2})(?=,|<|\s|$)");
            card.raceStartTime = startTimeMatch.Success ? startTimeMatch.Groups[1].Value : string.Empty;
            var raceIndexMatch = Regex.Match(bodyText, @"(?:Race\s+\d+\s*\(|第\s*\d+\s*場\s*\()(\d+)\)");
            card.raceIndex = raceIndexMatch.Success ? ParseInt(raceIndexMatch.Groups[1].Value) : 0;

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

                var headers = FindHeaderRow(table);
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 10)
                    {
                        continue;
                    }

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
            if (!TryGetJsonProperty(document.RootElement, "data", out var data) ||
                !TryGetJsonProperty(data, "jockeyStat", out var jockeys) ||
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
                    !TryGetJsonProperty(jockey, "ssnStat", out var stats) ||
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
            if (!TryGetJsonProperty(document.RootElement, "data", out var data) ||
                !TryGetJsonProperty(data, "trainerStat", out var trainers) ||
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
                    !TryGetJsonProperty(trainer, "ssnStat", out var stats) ||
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

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(responseText);
            }
            catch (JsonException exception)
            {
                throw new HttpRequestException(
                    "HKJC GraphQL returned a non-JSON response.", exception, response.StatusCode);
            }

            // A 200 response can still carry GraphQL errors. If there is no usable
            // data, surface the error instead of masking it as "no information".
            // Partial data alongside errors is returned to the caller as-is.
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                TryGetJsonProperty(document.RootElement, "errors", out var errors) &&
                errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0 &&
                (!TryGetJsonProperty(document.RootElement, "data", out var data) ||
                 data.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined))
            {
                var messages = errors.EnumerateArray()
                    .Select(error => GetJsonString(error, "message"))
                    .Where(message => !string.IsNullOrWhiteSpace(message));
                document.Dispose();
                throw new HttpRequestException(
                    $"HKJC GraphQL error: {string.Join("; ", messages)}");
            }

            return document;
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

            if (!TryGetJsonProperty(document.RootElement, "data", out var data) ||
                !TryGetJsonProperty(data, "racingSeasonPeriod", out var periods) ||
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

        /// <summary>TryGetProperty that returns false instead of throwing on non-object elements.</summary>
        private static bool TryGetJsonProperty(JsonElement element, string propertyName, out JsonElement value)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                value = default;
                return false;
            }

            return element.TryGetProperty(propertyName, out value);
        }

        private static string GetJsonString(JsonElement element, string propertyName)
        {
            // TryGetProperty throws on non-object elements (null/missing GraphQL
            // objects such as an undeclared jockey or absent banker odds).
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty(propertyName, out var property))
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
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty(propertyName, out var property))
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
                var headers = FindHeaderRow(table);
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 15)
                    {
                        continue;
                    }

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

            result.horseFormRecords = DedupeBy(
                result.horseFormRecords.Where(record => record.index > 0),
                record => string.IsNullOrEmpty(record.raceURL)
                    ? record.index.ToString(CultureInfo.InvariantCulture)
                    : record.raceURL);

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
            else if (label.Contains("Dam's Sire", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("外祖父", StringComparison.Ordinal))
            {
                info.damSire = value;
            }
            else if (label.Contains("Same Sire", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("同父", StringComparison.Ordinal))
            {
                // Handled via the same-sire option list; must not overwrite sire.
            }
            else if (label.Contains("Sire", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("父系", StringComparison.Ordinal))
            {
                info.sire = value;
            }
            else if (label.Contains("Dam", StringComparison.OrdinalIgnoreCase) ||
                     label.Contains("母系", StringComparison.Ordinal))
            {
                info.dam = value;
            }
        }

        private static void MapHorseInfoFallback(HorseInfo info, string bodyText)
        {
            if (string.IsNullOrEmpty(info.countryOrigin))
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

        /// <summary>
        /// True only when a pager link actually points at the next page, not when
        /// any link on the page happens to read "Next".
        /// </summary>
        private static bool HasNextPageLink(HtmlDocument document, int pageID)
        {
            return document.DocumentNode
                .SelectNodes("//a[@href]")
                ?.Any(link =>
                {
                    var text = NormalizeText(link.InnerText);
                    if (!text.Equals("Next", StringComparison.OrdinalIgnoreCase) &&
                        !text.Equals("下一頁", StringComparison.Ordinal))
                    {
                        return false;
                    }

                    var href = link.GetAttributeValue("href", string.Empty);
                    var pageValue = GetQueryValue(href, "PageNum", "pagenum", "page");
                    return pageValue == null ||
                           (int.TryParse(pageValue, out var nextPage) && nextPage > pageID);
                }) == true;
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
            var isNextPage = HasNextPageLink(document, pageID);

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var headers = FindHeaderRow(table);
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 13)
                    {
                        continue;
                    }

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

            result = DedupeBy(
                result.Where(record => record.index > 0),
                record => string.IsNullOrEmpty(record.raceURL)
                    ? record.index.ToString(CultureInfo.InvariantCulture)
                    : record.raceURL);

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
            } while (isNextPage && pageID <= MaxRecordPages);

            return DedupeBy(result, record =>
                string.IsNullOrEmpty(record.raceURL)
                    ? record.index.ToString(CultureInfo.InvariantCulture)
                    : record.raceURL);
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
            var isNextPage = HasNextPageLink(document, pageID);

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var headers = FindHeaderRow(table);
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

            result = DedupeBy(
                result.Where(record => record.index > 0),
                record => string.IsNullOrEmpty(record.raceURL)
                    ? record.index.ToString(CultureInfo.InvariantCulture)
                    : record.raceURL);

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
            } while (isNextPage && pageID <= MaxRecordPages);

            return DedupeBy(result, record =>
                string.IsNullOrEmpty(record.raceURL)
                    ? record.index.ToString(CultureInfo.InvariantCulture)
                    : record.raceURL);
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

            // Body text is whitespace-normalized, so regexes must terminate on
            // labels/known values, never on newlines.
            const string GoingValues =
                "GOOD TO FIRM|GOOD TO YIELDING|YIELDING TO SOFT|WET SLOW|WET FAST|GOOD|YIELDING|SOFT|HEAVY|FAST";
            var raceNameMatch = Regex.Match(bodyText,
                $@"(?:Going|場地狀況)\s*:\s*(?:{GoingValues})\s+(.+?)\s+(?:Course|賽道)\s*:",
                RegexOptions.IgnoreCase);
            if (!raceNameMatch.Success)
            {
                raceNameMatch = Regex.Match(bodyText,
                    @"(?:Race\s+\d+\s*(?:-\s*)?|第\s*\d+\s*場\s*(?:-\s*)?)(.+?)(?:HK\$|Prizemoney|獎金)",
                    RegexOptions.IgnoreCase);
            }
            result.raceName = raceNameMatch.Success
                ? NormalizeText(raceNameMatch.Groups[1].Value)
                : string.Empty;

            var distanceMatch = Regex.Match(bodyText, @"Class\s*\S+\s*-\s*(\d{3,4})\s*(?:M\b|米)", RegexOptions.IgnoreCase);
            if (!distanceMatch.Success)
            {
                distanceMatch = Regex.Match(bodyText, @"(\d{3,4})\s*(?:M\b|米)");
            }
            result.distance = distanceMatch.Success ? distanceMatch.Groups[1].Value : string.Empty;
            var prizeMatch = Regex.Match(bodyText, @"(?:HK\$|HK\\\$)\s*([\d,]+)|(?:獎金\s*:?\s*)\$([\d,]+)");
            result.prizeMoney = prizeMatch.Success
                ? "$" + NormalizeText(prizeMatch.Groups[1].Success ? prizeMatch.Groups[1].Value : prizeMatch.Groups[2].Value)
                : string.Empty;
            var raceIndexMatch = Regex.Match(bodyText, @"(?:Race\s+\d+\s*\(|第\s*\d+\s*場\s*\()(\d+)\)", RegexOptions.IgnoreCase);
            result.raceIndex = raceIndexMatch.Success ? ParseInt(raceIndexMatch.Groups[1].Value) : 0;
            var raceStartMatch = Regex.Match(bodyText, @"(?:Time|時間)\s*:\s*\(([^)]*)\)|(?:Start Time|開賽時間)\s*:?\s*(\d{1,2}:\d{2})", RegexOptions.IgnoreCase);
            result.raceTime = raceStartMatch.Success
                ? NormalizeText(raceStartMatch.Groups[1].Success ? raceStartMatch.Groups[1].Value : raceStartMatch.Groups[2].Value)
                : string.Empty;
            var sectionalMatch = Regex.Match(bodyText,
                @"(?:Sectional Time|分段時間)\s*:?\s*((?:\d{1,2}:\d{2}\.\d{2}|\d{1,2}\.\d{2})(?:\s+(?:\d{1,2}:\d{2}\.\d{2}|\d{1,2}\.\d{2}))*)");
            result.sectionalTime = sectionalMatch.Success ? NormalizeText(sectionalMatch.Groups[1].Value) : string.Empty;
            var goingMatch = Regex.Match(bodyText,
                $@"(?:Going|場地狀況)\s*:\s*({GoingValues})", RegexOptions.IgnoreCase);
            result.going = goingMatch.Success ? NormalizeText(goingMatch.Groups[1].Value) : string.Empty;
            var raceClassMatch = Regex.Match(bodyText, @"(?:Class\s*([^\s]+)|第([一二三四五六]+班))", RegexOptions.IgnoreCase);
            result.raceClass = raceClassMatch.Success
                ? NormalizeText(raceClassMatch.Groups[1].Success ? raceClassMatch.Groups[1].Value : raceClassMatch.Groups[2].Value)
                : string.Empty;
            var courseTypeMatch = Regex.Match(bodyText,
                @"(?:Course|賽道)\s*:\s*(.+?)(?=\s+HK\$|\s+Time\s*:|\s+Sectional|\s*$)",
                RegexOptions.IgnoreCase);
            result.raceCourseType = courseTypeMatch.Success ? NormalizeText(courseTypeMatch.Groups[1].Value) : string.Empty;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var headers = FindHeaderRow(table);
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 10)
                    {
                        continue;
                    }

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
                        lengthBehind = Cell(cells, headers, "lengthBehind", 8),
                        runningPosition = Cell(cells, headers, "runningPosition", 9),
                        finishTime = Cell(cells, headers, "finishTime", 10),
                        winOdds = ParseDouble(Cell(cells, headers, "winOdds", 11))
                    });
                }

                var tableText = NormalizeText(table.InnerText);
                var isPayoutTable = tableText.Contains("Winning Combination", StringComparison.OrdinalIgnoreCase) ||
                                    tableText.Contains("派彩", StringComparison.Ordinal);
                if (isPayoutTable)
                {
                    foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                    {
                        var cells = DirectCells(row);
                        if (cells.Length != 3)
                        {
                            continue;
                        }

                        var poolName = Text(cells[0]);
                        var payout = Text(cells[2]);
                        // Skip the "Dividend" title row and the column header row;
                        // a real payout row ends in a numeric dividend.
                        if (poolName.Equals("Pool", StringComparison.OrdinalIgnoreCase) ||
                            poolName.Equals("Dividend", StringComparison.OrdinalIgnoreCase) ||
                            !Regex.IsMatch(payout, @"^[\d,]+(\.\d+)?$"))
                        {
                            continue;
                        }

                        result.payouts.Add(new RaceResultPayout
                        {
                            poolName = poolName,
                            winningCombination = Text(cells[1]),
                            payout = payout
                        });
                    }
                }

                // Incident table is identified by its header row ("Pla. Horse No.
                // Horse Incident"), not by any mention of incidents in body text.
                var isIncidentTable = (table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                    .Cast<HtmlNode>()
                    .Any(row => DirectCells(row).Any(cell =>
                        Text(cell).Equals("Incident", StringComparison.OrdinalIgnoreCase) ||
                        Text(cell).Equals("競賽事件", StringComparison.Ordinal)));
                if (isIncidentTable)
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
            result.payouts = DedupeBy(result.payouts,
                payout => $"{payout.poolName}|{payout.winningCombination}|{payout.payout}");
            result.incidents = DedupeBy(result.incidents,
                incident => $"{incident.placing}|{incident.horseNo}|{incident.incident}");

            if (result.entries.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no race result entries for {date} race {raceNo}.");
            }

            return result;
        }

        public static async Task<RaceEntryMeeting> GetRaceEntryMeeting(DateTime raceDate, string raceCourse)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/entries?RaceDate={date}&Racecourse={course}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var result = new RaceEntryMeeting
            {
                raceDate = raceDate,
                raceCourse = course
            };

            var courseDescriptionMatch = Regex.Match(
                bodyText,
                @"Race Meeting:\s*(.+?)\s*-\s*(?:Worked Back|Entries)\b",
                RegexOptions.IgnoreCase);
            result.raceCourseDescription = courseDescriptionMatch.Success
                ? NormalizeText(courseDescriptionMatch.Groups[1].Value)
                : course switch
                {
                    "ST" => "Sha Tin",
                    "HV" => "Happy Valley",
                    _ => course
                };

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                var trainerHeader = tableText.Contains("Trainer", StringComparison.OrdinalIgnoreCase) &&
                                    tableText.Contains("Race", StringComparison.OrdinalIgnoreCase);
                if (!trainerHeader)
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 2)
                    {
                        continue;
                    }

                    var trainerLink = cells[0].SelectSingleNode(".//a[@href]");
                    var trainerId = trainerLink == null
                        ? string.Empty
                        : GetQueryValue(trainerLink.GetAttributeValue("href", string.Empty), "trainerid") ?? string.Empty;
                    var trainerName = trainerLink == null
                        ? string.Empty
                        : NormalizeText(trainerLink.InnerText);
                    if (string.IsNullOrWhiteSpace(trainerId) || string.IsNullOrWhiteSpace(trainerName))
                    {
                        continue;
                    }

                    var trainerRow = new RaceEntryRow
                    {
                        trainerId = trainerId,
                        trainerName = trainerName
                    };
                    for (var raceColumn = 1; raceColumn < cells.Length; raceColumn++)
                    {
                        foreach (var horseLink in cells[raceColumn].SelectNodes(".//a[@href]") ?? new HtmlNodeCollection(null))
                        {
                            var href = horseLink.GetAttributeValue("href", string.Empty);
                            if (!href.Contains("horse", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            var horseId = GetQueryValue(href, "horseid") ?? string.Empty;
                            var linkText = NormalizeText(horseLink.InnerText);
                            var priorityText = Regex.Match(linkText, @"(?:[#*+]|R\d+|\d+R\d+)(?:.*)?$");
                            trainerRow.horses.Add(new RaceEntryHorse
                            {
                                horseId = horseId,
                                horseName = Regex.Replace(linkText, @"\s*(?:[#*+]|\bR\d+\b|\d+R\d+)\s*$", string.Empty).Trim(),
                                raceNo = raceColumn,
                                priorityMark = priorityText.Success ? NormalizeText(priorityText.Value) : string.Empty
                            });
                        }
                    }

                    if (trainerRow.horses.Count > 0)
                    {
                        result.trainerRows.Add(trainerRow);
                    }
                }
            }

            var sectionMatches = Regex.Matches(bodyText,
                @"(?:Section|分組)\s*([0-9]+)[^0-9]*(\d{3,4})M?[^\d]*([0-9]+)",
                RegexOptions.IgnoreCase);
            foreach (Match sectionMatch in sectionMatches)
            {
                result.sections.Add(new RaceEntrySection
                {
                    sectionNo = ParseInt(sectionMatch.Groups[1].Value),
                    distance = ParseInt(sectionMatch.Groups[2].Value),
                    raceNo = ParseInt(sectionMatch.Groups[3].Value)
                });
            }

            if (result.trainerRows.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no race entries for {date} at {course}");
            }

            return result;
        }

        public static async Task<JockeyRideSchedule> GetJockeyRideSchedule(DateTime raceDate, string raceCourse)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/info/jockeys-rides?racedate={date}";
            var result = new JockeyRideSchedule
            {
                raceDate = raceDate,
                raceCourse = course
            };

            const string jockeyQuery = @"
query rw_JockeysRides ($dates: [String!]) {
  commonMeetings(dates: $dates, venueCodes: [""ST"", ""HV""], active: true) {
    date
    venueCode
    status
    races {
      no
      claCode
      distance
      status
      raceTrack {
        code
        description_ch
        description_en
      }
      runners {
        horse {
          code
          name_ch
          name_en
          id
        }
        jockey {
          name_en
          name_ch
          code
        }
        id
        no
        winOdds
        status
        trumpCard
      }
    }
    pmPools(oddsTypes: [WIN]) {
      status
      sellStatus
      id
      leg {
        number
        races
      }
      oddsNodes {
        oddsValue
        combString
        hotFavourite
      }
    }
    changeHistories {
      type
      time
      raceNo
      runnerNo
      horseName_ch
      horseName_en
      jockeyName_ch
      jockeyName_en
      scratchHorseName_ch
      scratchHorseName_en
      handicapWeight
      scrResvIndicator
      horseCode
      dueToPromotion
    }
    isActive
  }
  jockeyStat {
    code
    name_en
    name_ch
    ssnStat {
      numStarts
      numFirst
      numSecond
      numThird
      numFourth
      numFifth
      ven
      trk
      dist
      stakeWon
    }
    dhStat {
      numStarts
      numFirst
      numSecond
      numThird
      numFourth
      numFifth
      ven
      trk
      dist
      stakeWon
    }
  }
}";
            using var graph = await PostGraphQlAsync(new
            {
                variables = new { dates = new[] { raceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } },
                query = jockeyQuery
            });
            if (TryGetJsonProperty(graph.RootElement, "data", out var graphData) &&
                TryGetJsonProperty(graphData, "commonMeetings", out var meetings) &&
                meetings.ValueKind == JsonValueKind.Array)
            {
                foreach (var meeting in meetings.EnumerateArray())
                {
                    var venue = GetJsonString(meeting, "venueCode");
                    if (!venue.Equals(course, StringComparison.OrdinalIgnoreCase) ||
                        !TryGetJsonProperty(meeting, "races", out var races) ||
                        races.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    var rows = new Dictionary<string, JockeyRideRow>(StringComparer.OrdinalIgnoreCase);
                    foreach (var race in races.EnumerateArray())
                    {
                        var raceNo = GetJsonInt(race, "no");
                        result.raceHeaders.Add(new ScheduledRaceHeader
                        {
                            raceNo = raceNo,
                            raceClass = GetJsonString(race, "claCode"),
                            distance = GetJsonInt(race, "distance"),
                            track = TryGetJsonProperty(race, "raceTrack", out var raceTrack)
                                ? GetJsonString(raceTrack, "description_en")
                                : string.Empty
                        });

                        if (!TryGetJsonProperty(race, "runners", out var runners) ||
                            runners.ValueKind != JsonValueKind.Array)
                        {
                            continue;
                        }

                        foreach (var runner in runners.EnumerateArray())
                        {
                            var jockey = TryGetJsonProperty(runner, "jockey", out var jockeyElement)
                                ? jockeyElement
                                : default;
                            var horse = TryGetJsonProperty(runner, "horse", out var horseElement)
                                ? horseElement
                                : default;
                            var jockeyId = GetJsonString(jockey, "code");
                            var jockeyName = GetJsonString(jockey, "name_en");
                            if (string.IsNullOrWhiteSpace(jockeyId) || jockeyId == "AAA")
                            {
                                continue;
                            }

                            if (!rows.TryGetValue(jockeyId, out var row))
                            {
                                row = new JockeyRideRow
                                {
                                    jockeyId = jockeyId,
                                    jockeyName = jockeyName
                                };
                                rows.Add(jockeyId, row);
                            }

                            row.rides.Add(new ScheduledHorse
                            {
                                raceNo = raceNo,
                                horseId = GetJsonString(horse, "id"),
                                horseName = GetJsonString(horse, "name_en")
                            });
                        }
                    }

                    if (TryGetJsonProperty(graphData, "jockeyStat", out var jockeyStats) &&
                        jockeyStats.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var jockeyStat in jockeyStats.EnumerateArray())
                        {
                            var jockeyId = GetJsonString(jockeyStat, "code");
                            if (!rows.TryGetValue(jockeyId, out var row) ||
                                !TryGetJsonProperty(jockeyStat, "ssnStat", out var stats) ||
                                stats.ValueKind != JsonValueKind.Array)
                            {
                                continue;
                            }

                            var allStats = FindAllVenueStats(stats);
                            if (allStats.ValueKind != JsonValueKind.Undefined)
                            {
                                row.wins = GetJsonInt(allStats, "numFirst");
                                row.seconds = GetJsonInt(allStats, "numSecond");
                                row.thirds = GetJsonInt(allStats, "numThird");
                                row.totalRides = GetJsonInt(allStats, "numStarts");
                            }
                        }
                    }

                    result.jockeyRows.AddRange(rows.Values);
                }
            }

            if (result.jockeyRows.Count > 0)
            {
                return result;
            }

            var document = await GetDocumentAsync(url);

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Jockey", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("Race 1", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                for (var raceNo = 1; raceNo <= 12; raceNo++)
                {
                    if (tableText.Contains($"Race {raceNo}", StringComparison.OrdinalIgnoreCase))
                    {
                        result.raceHeaders.Add(new ScheduledRaceHeader { raceNo = raceNo });
                    }
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 6)
                    {
                        continue;
                    }

                    var jockeyLink = cells[0].SelectSingleNode(".//a[@href]");
                    var jockeyId = jockeyLink == null
                        ? string.Empty
                        : GetQueryValue(jockeyLink.GetAttributeValue("href", string.Empty), "jockeyid") ?? string.Empty;
                    var jockeyName = jockeyLink == null
                        ? NormalizeText(cells[0].InnerText)
                        : NormalizeText(jockeyLink.InnerText);
                    if (string.IsNullOrWhiteSpace(jockeyId) && string.IsNullOrWhiteSpace(jockeyName))
                    {
                        continue;
                    }
                    if (jockeyName.Equals("Jockey", StringComparison.OrdinalIgnoreCase) ||
                        jockeyName.Equals("騎師", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var rowResult = new JockeyRideRow
                    {
                        jockeyId = jockeyId,
                        jockeyName = jockeyName,
                        wins = ParseInt(Text(cells.ElementAtOrDefault(1))),
                        seconds = ParseInt(Text(cells.ElementAtOrDefault(2))),
                        thirds = ParseInt(Text(cells.ElementAtOrDefault(3))),
                        totalRides = ParseInt(Text(cells.ElementAtOrDefault(4)))
                    };

                    for (var horseColumn = 5; horseColumn < cells.Length; horseColumn++)
                    {
                        foreach (var horseLink in cells[horseColumn].SelectNodes(".//a[@href]") ?? new HtmlNodeCollection(null))
                        {
                            var horseHref = horseLink.GetAttributeValue("href", string.Empty);
                            if (!horseHref.Contains("horse", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            rowResult.rides.Add(new ScheduledHorse
                            {
                                raceNo = horseColumn - 4,
                                horseId = GetQueryValue(horseHref, "horseid") ?? string.Empty,
                                horseName = NormalizeText(horseLink.InnerText)
                            });
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(rowResult.jockeyName))
                    {
                        result.jockeyRows.Add(rowResult);
                    }
                }
            }

            if (result.jockeyRows.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no jockey rides for {date} at {course}");
            }

            return result;
        }

        public static async Task<TrainerEntrySchedule> GetTrainerEntrySchedule(DateTime raceDate, string raceCourse)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/info/trainers-entries?racedate={date}";
            var result = new TrainerEntrySchedule
            {
                raceDate = raceDate,
                raceCourse = course
            };

            const string trainerQuery = @"
query rw_TrainersEntries ($dates: [String!]) {
  commonMeetings(dates: $dates, venueCodes: [""ST"", ""HV""], active: true) {
    date
    venueCode
    status
    totalNumberOfRace
    raNoPlCount
    races {
      no
      status
      claCode
      distance
      raceTrack {
        code
        description_ch
        description_en
      }
      runners {
        horse {
          code
          name_ch
          name_en
          id
        }
        trainer {
          name_en
          name_ch
          code
        }
        trainerPreference
        id
        no
        winOdds
        status
        trumpCard
        priority
      }
    }
    pmPools(oddsTypes: [WIN]) {
      status
      sellStatus
      id
      leg {
        number
        races
      }
      oddsNodes {
        oddsValue
        combString
        hotFavourite
      }
    }
    isActive
  }
  trainerStat {
    code
    name_en
    name_ch
    ssnStat {
      numStarts
      numFirst
      numSecond
      numThird
      numFourth
      numFifth
      ven
      trk
      dist
      stakeWon
    }
    dhStat {
      numStarts
      numFirst
      numSecond
      numThird
      numFourth
      numFifth
      ven
      trk
      dist
      stakeWon
    }
  }
}";
            using var graph = await PostGraphQlAsync(new
            {
                variables = new { dates = new[] { raceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) } },
                query = trainerQuery
            });
            if (TryGetJsonProperty(graph.RootElement, "data", out var graphData) &&
                TryGetJsonProperty(graphData, "commonMeetings", out var meetings) &&
                meetings.ValueKind == JsonValueKind.Array)
            {
                foreach (var meeting in meetings.EnumerateArray())
                {
                    var venue = GetJsonString(meeting, "venueCode");
                    if (!venue.Equals(course, StringComparison.OrdinalIgnoreCase) ||
                        !TryGetJsonProperty(meeting, "races", out var races) ||
                        races.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    var rows = new Dictionary<string, TrainerEntryRow>(StringComparer.OrdinalIgnoreCase);
                    foreach (var race in races.EnumerateArray())
                    {
                        var raceNo = GetJsonInt(race, "no");
                        result.raceHeaders.Add(new ScheduledRaceHeader
                        {
                            raceNo = raceNo,
                            raceClass = GetJsonString(race, "claCode"),
                            distance = GetJsonInt(race, "distance"),
                            track = TryGetJsonProperty(race, "raceTrack", out var raceTrack)
                                ? GetJsonString(raceTrack, "description_en")
                                : string.Empty
                        });

                        if (!TryGetJsonProperty(race, "runners", out var runners) ||
                            runners.ValueKind != JsonValueKind.Array)
                        {
                            continue;
                        }

                        foreach (var runner in runners.EnumerateArray())
                        {
                            var trainer = TryGetJsonProperty(runner, "trainer", out var trainerElement)
                                ? trainerElement
                                : default;
                            var horse = TryGetJsonProperty(runner, "horse", out var horseElement)
                                ? horseElement
                                : default;
                            var trainerId = GetJsonString(trainer, "code");
                            var trainerName = GetJsonString(trainer, "name_en");
                            if (string.IsNullOrWhiteSpace(trainerId))
                            {
                                continue;
                            }

                            if (!rows.TryGetValue(trainerId, out var row))
                            {
                                row = new TrainerEntryRow
                                {
                                    trainerId = trainerId,
                                    trainerName = trainerName
                                };
                                rows.Add(trainerId, row);
                            }

                            row.entries.Add(new ScheduledHorse
                            {
                                raceNo = raceNo,
                                horseId = GetJsonString(horse, "id"),
                                horseName = GetJsonString(horse, "name_en")
                            });
                        }
                    }

                    if (TryGetJsonProperty(graphData, "trainerStat", out var trainerStats) &&
                        trainerStats.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var trainerStat in trainerStats.EnumerateArray())
                        {
                            var trainerId = GetJsonString(trainerStat, "code");
                            if (!rows.TryGetValue(trainerId, out var row) ||
                                !TryGetJsonProperty(trainerStat, "ssnStat", out var stats) ||
                                stats.ValueKind != JsonValueKind.Array)
                            {
                                continue;
                            }

                            var allStats = FindAllVenueStats(stats);
                            if (allStats.ValueKind != JsonValueKind.Undefined)
                            {
                                row.wins = GetJsonInt(allStats, "numFirst");
                                row.seconds = GetJsonInt(allStats, "numSecond");
                                row.thirds = GetJsonInt(allStats, "numThird");
                                row.totalRuns = GetJsonInt(allStats, "numStarts");
                            }
                        }
                    }

                    result.trainerRows.AddRange(rows.Values);
                }
            }

            if (result.trainerRows.Count > 0)
            {
                return result;
            }

            var document = await GetDocumentAsync(url);

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Trainer", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("Race 1", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                for (var raceNo = 1; raceNo <= 12; raceNo++)
                {
                    if (tableText.Contains($"Race {raceNo}", StringComparison.OrdinalIgnoreCase))
                    {
                        result.raceHeaders.Add(new ScheduledRaceHeader { raceNo = raceNo });
                    }
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 6)
                    {
                        continue;
                    }

                    var trainerLink = cells[0].SelectSingleNode(".//a[@href]");
                    var trainerId = trainerLink == null
                        ? string.Empty
                        : GetQueryValue(trainerLink.GetAttributeValue("href", string.Empty), "trainerid") ?? string.Empty;
                    var trainerName = trainerLink == null
                        ? NormalizeText(cells[0].InnerText)
                        : NormalizeText(trainerLink.InnerText);
                    if (string.IsNullOrWhiteSpace(trainerName) ||
                        trainerName.Equals("Trainer", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var rowResult = new TrainerEntryRow
                    {
                        trainerId = trainerId,
                        trainerName = trainerName,
                        wins = ParseInt(Text(cells.ElementAtOrDefault(1))),
                        seconds = ParseInt(Text(cells.ElementAtOrDefault(2))),
                        thirds = ParseInt(Text(cells.ElementAtOrDefault(3))),
                        totalRuns = ParseInt(Text(cells.ElementAtOrDefault(4)))
                    };

                    for (var horseColumn = 5; horseColumn < cells.Length; horseColumn++)
                    {
                        foreach (var horseLink in cells[horseColumn].SelectNodes(".//a[@href]") ?? new HtmlNodeCollection(null))
                        {
                            var horseHref = horseLink.GetAttributeValue("href", string.Empty);
                            if (!horseHref.Contains("horse", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            rowResult.entries.Add(new ScheduledHorse
                            {
                                raceNo = horseColumn - 4,
                                horseId = GetQueryValue(horseHref, "horseid") ?? string.Empty,
                                horseName = NormalizeText(horseLink.InnerText)
                            });
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(rowResult.trainerName))
                    {
                        result.trainerRows.Add(rowResult);
                    }
                }
            }

            if (result.trainerRows.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no trainer entries for {date} at {course}");
            }

            return result;
        }

        public static async Task<RaceReportFull> GetRaceReportFull(DateTime raceDate, string raceCourse)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/racereportfull?RaceDate={date}&Racecourse={course}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var result = new RaceReportFull
            {
                raceDate = raceDate,
                raceCourse = course
            };

            var raceCountMatch = Regex.Match(bodyText, @"(\d+)\s+races", RegexOptions.IgnoreCase);
            result.raceCount = raceCountMatch.Success ? ParseInt(raceCountMatch.Groups[1].Value) : 0;
            var startMatch = Regex.Match(bodyText, @"Meeting Start Time:\s*(\d{1,2}:\d{2})", RegexOptions.IgnoreCase);
            result.meetingStartTime = startMatch.Success ? startMatch.Groups[1].Value : string.Empty;
            var turfMatch = Regex.Match(bodyText, @"Turf\s*GOOD\s*\(([^)]*)\)", RegexOptions.IgnoreCase);
            result.turfGoing = turfMatch.Success ? $"GOOD({turfMatch.Groups[1].Value})" : string.Empty;
            var awtMatch = Regex.Match(bodyText, @"All Weather Track\s*GOOD\s*\(([^)]*)\)", RegexOptions.IgnoreCase);
            result.awtGoing = awtMatch.Success ? $"GOOD({awtMatch.Groups[1].Value})" : string.Empty;
            var penMatch = Regex.Match(bodyText, @"Penetrometer Reading\s*([0-9.]+)", RegexOptions.IgnoreCase);
            result.penetrometerReading = penMatch.Success ? penMatch.Groups[1].Value : string.Empty;
            var cleggMatch = Regex.Match(bodyText, @"Clegg Hammer Reading\s*([0-9.]+)", RegexOptions.IgnoreCase);
            result.cleggHammerReading = cleggMatch.Success ? cleggMatch.Groups[1].Value : string.Empty;

            var stewardsSegment = Regex.Match(bodyText, @"Meeting Stewards(.+?)View By Horse", RegexOptions.IgnoreCase);
            if (stewardsSegment.Success)
            {
                var stewardMatches = Regex.Matches(stewardsSegment.Groups[1].Value,
                    @"(?:Mr|Mrs|Ms|Dr)[^.]+");
                foreach (Match stewardMatch in stewardMatches)
                {
                    var steward = NormalizeText(stewardMatch.Value);
                    if (!string.IsNullOrWhiteSpace(steward))
                    {
                        result.meetingStewards.Add(steward);
                    }
                }
            }

            var headingMatches = Regex.Matches(bodyText,
                @"Race:(\d+)\s*\((\d+)\)\s*(.+?)\s*\((Sec\d+)\)\s*([^.]+)");
            var raceTables = document.DocumentNode
                .SelectNodes("//table")
                ?.Where(table =>
                {
                    var text = NormalizeText(table.InnerText);
                    return (text.Contains("Horse", StringComparison.OrdinalIgnoreCase) &&
                            text.Contains("Incident", StringComparison.OrdinalIgnoreCase) &&
                            text.Contains("Jockey", StringComparison.OrdinalIgnoreCase)) ||
                           (text.Contains("Horse No", StringComparison.OrdinalIgnoreCase) &&
                            text.Contains("Jockey", StringComparison.OrdinalIgnoreCase));
                })
                .ToList() ?? new List<HtmlNode>();

            for (var tableIndex = 0; tableIndex < raceTables.Count; tableIndex++)
            {
                var raceIncident = new RaceIncidentReport();
                if (tableIndex < headingMatches.Count)
                {
                    var heading = headingMatches[tableIndex];
                    raceIncident.raceNo = ParseInt(heading.Groups[1].Value);
                    raceIncident.raceIndex = ParseInt(heading.Groups[2].Value);
                    raceIncident.raceName = NormalizeText(heading.Groups[3].Value);
                    raceIncident.section = heading.Groups[4].Value;
                    raceIncident.raceClass = NormalizeText(heading.Groups[5].Value);
                    var distanceMatch = Regex.Match(heading.Groups[3].Value, @"(\d{3,4})");
                    raceIncident.distance = distanceMatch.Success ? ParseInt(distanceMatch.Groups[1].Value) : 0;
                }

                foreach (var row in raceTables[tableIndex].SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 6)
                    {
                        continue;
                    }

                    var placingText = Text(cells[0]);
                    var horseNoText = Text(cells[1]);
                    if (!int.TryParse(Regex.Match(placingText, @"\d+")?.Value, out var placing) ||
                        !int.TryParse(Regex.Match(horseNoText, @"\d+")?.Value, out var horseNo))
                    {
                        continue;
                    }

                    var horseLink = cells[2].SelectSingleNode(".//a[@href]");
                    var jockeyLink = cells[4].SelectSingleNode(".//a[@href]");
                    raceIncident.incidents.Add(new RaceIncidentHorse
                    {
                        placing = placing,
                        horseNo = horseNo,
                        horseId = horseLink == null
                            ? string.Empty
                            : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        horseName = horseLink == null ? Text(cells[2]) : NormalizeText(horseLink.InnerText),
                        draw = ParseInt(Text(cells[3])),
                        jockeyId = jockeyLink == null
                            ? string.Empty
                            : GetQueryValue(jockeyLink.GetAttributeValue("href", string.Empty), "jockeyid") ?? string.Empty,
                        jockeyName = jockeyLink == null ? Text(cells[4]) : NormalizeText(jockeyLink.InnerText),
                        incident = Text(cells[5]),
                        colourImageUrl = ResolveUrl(cells[2].SelectSingleNode(".//img[@src]")?.GetAttributeValue("src", string.Empty) ?? string.Empty).AbsoluteUri
                    });
                }

                if (raceIncident.incidents.Count > 0)
                {
                    result.raceIncidents.Add(raceIncident);
                }
            }

            if (result.raceIncidents.Count == 0)
            {
                var fallbackRaceIncidents = new RaceIncidentReport
                {
                    raceNo = 0,
                    raceIndex = 0
                };
                foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
                {
                    foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                    {
                        var cells = DirectCells(row);
                        if (cells.Length < 6)
                        {
                            continue;
                        }

                        var horseLink = cells[2].SelectSingleNode(".//a[@href]");
                        var horseNo = ParseInt(Text(cells.ElementAtOrDefault(1)));
                        var placing = ParseInt(Text(cells.ElementAtOrDefault(0)));
                        if (horseLink == null || horseNo == 0)
                        {
                            continue;
                        }

                        fallbackRaceIncidents.incidents.Add(new RaceIncidentHorse
                        {
                            placing = placing,
                            horseNo = horseNo,
                            horseId = GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                            horseName = NormalizeText(horseLink.InnerText),
                            draw = ParseInt(Text(cells.ElementAtOrDefault(3))),
                            incident = Text(cells.ElementAtOrDefault(5))
                        });
                    }
                }

                if (fallbackRaceIncidents.incidents.Count > 0)
                {
                    result.raceIncidents.Add(fallbackRaceIncidents);
                }
            }

            if (result.raceIncidents.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no race incident report for {date} at {course}");
            }

            return result;
        }

        public static async Task<List<RunningComment>> GetRunningComments(DateTime raceDate, string raceCourse, int raceNo)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/corunning?date={date}&raceno={raceNo}";
            var document = await GetDocumentAsync(url);
            var result = new List<RunningComment>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Horse Name", StringComparison.OrdinalIgnoreCase) &&
                    !tableText.Contains("馬名", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 6)
                    {
                        continue;
                    }

                    var placingText = Text(cells[0]);
                    var horseNoText = Text(cells[1]);
                    if (!int.TryParse(Regex.Match(placingText, @"\d+")?.Value, out var placing) ||
                        !int.TryParse(Regex.Match(horseNoText, @"\d+")?.Value, out var horseNo))
                    {
                        continue;
                    }

                    var horseLink = cells[2].SelectSingleNode(".//a[@href]");
                    var jockeyLink = cells[3].SelectSingleNode(".//a[@href]");
                    result.Add(new RunningComment
                    {
                        raceNo = raceNo,
                        placing = placing,
                        horseNo = horseNo,
                        horseId = horseLink == null
                            ? string.Empty
                            : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        horseName = horseLink == null ? Text(cells[2]) : NormalizeText(horseLink.InnerText),
                        jockeyId = jockeyLink == null
                            ? string.Empty
                            : GetQueryValue(jockeyLink.GetAttributeValue("href", string.Empty), "jockeyid") ?? string.Empty,
                        jockeyName = jockeyLink == null ? Text(cells[3]) : NormalizeText(jockeyLink.InnerText),
                        gear = Text(cells[4]),
                        comment = Text(cells[5])
                    });
                }
            }

            if (result.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no running comments for race {raceNo}");
            }

            return result;
        }

        public static async Task<List<ExceptionalFactorEntry>> GetExceptionalFactors(DateTime raceDate, string raceCourse, int raceNo)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/exceptionalfactors?racedate={date}&Racecourse={course}&RaceNo={raceNo}";
            var document = await GetDocumentAsync(url);
            var result = new List<ExceptionalFactorEntry>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Out of the Handicap", StringComparison.OrdinalIgnoreCase) &&
                    !tableText.Contains("不符讓磅", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 8)
                    {
                        continue;
                    }

                    var horseNoText = Text(cells[0]);
                    if (!int.TryParse(Regex.Match(horseNoText, @"\d+")?.Value, out var horseNo))
                    {
                        continue;
                    }

                    var horseLink = cells[1].SelectSingleNode(".//a[@href]");
                    result.Add(new ExceptionalFactorEntry
                    {
                        horseNo = horseNo,
                        horseId = horseLink == null
                            ? string.Empty
                            : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        horseName = horseLink == null ? Text(cells[1]) : NormalizeText(horseLink.InnerText),
                        outOfHandicap = Text(cells.ElementAtOrDefault(2)).Contains("YES", StringComparison.OrdinalIgnoreCase),
                        wfa = Text(cells.ElementAtOrDefault(3)),
                        gear = Text(cells.ElementAtOrDefault(4)),
                        tongueTie = Text(cells.ElementAtOrDefault(5)),
                        bitChangeFrom = Text(cells.ElementAtOrDefault(6)),
                        bitChangeTo = Text(cells.ElementAtOrDefault(7)),
                        rating = ParseInt(Text(cells.ElementAtOrDefault(8))),
                        distance = ParseInt(Text(cells.ElementAtOrDefault(9))),
                        daysSinceLastRun = ParseInt(Text(cells.ElementAtOrDefault(10))),
                        newTrainer = Text(cells.ElementAtOrDefault(11)),
                        returnedFromConghuaDate = ParseDate(Text(cells.ElementAtOrDefault(12)))
                    });
                }
            }

            return result;
        }

        public static async Task<FormLineReport> GetFormLineReport(DateTime raceDate, string raceCourse, int raceNo)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/formline?racedate={date}&Racecourse={course}&RaceNo={raceNo}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var result = new FormLineReport
            {
                raceDate = raceDate,
                raceCourse = course,
                raceNo = raceNo
            };

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Horse", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("Wt.", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var formRace = new FormLineRace();
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 10)
                    {
                        continue;
                    }

                    var horseLink = cells[0].SelectSingleNode(".//a[@href]");
                    if (horseLink == null)
                    {
                        continue;
                    }

                    var jockeyLink = cells[4].SelectSingleNode(".//a[@href]");
                    var entry = new FormLineEntry
                    {
                        horseId = GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        horseName = NormalizeText(horseLink.InnerText),
                        bodyWeight = ParseInt(Text(cells[1]).Split('(').FirstOrDefault()),
                        rating = ParseInt(Text(cells[2]).Split('(').FirstOrDefault()),
                        draw = ParseInt(Text(cells[3]).Split('(').FirstOrDefault()),
                        jockeyId = jockeyLink == null
                            ? string.Empty
                            : GetQueryValue(jockeyLink.GetAttributeValue("href", string.Empty), "jockeyid") ?? string.Empty,
                        jockeyName = jockeyLink == null ? Text(cells[4]) : NormalizeText(jockeyLink.InnerText),
                        lastJockeyName = Text(cells[5]),
                        placing = Text(cells[6]),
                        finishTime = Text(cells[7]),
                        margin = Text(cells[8]),
                        winOdds = ParseDouble(Text(cells[9]))
                    };
                    if (cells.Length > 10)
                    {
                        entry.weightChange = ParseInt(Text(cells[10]));
                    }
                    if (cells.Length > 11)
                    {
                        entry.ratingChange = ParseInt(Text(cells[11]));
                    }
                    formRace.entries.Add(entry);
                }

                if (formRace.entries.Count > 0)
                {
                    result.races.Add(formRace);
                }
            }

            if (result.races.Count == 0)
            {
                var fallbackRace = new FormLineRace
                {
                    raceDate = raceDate,
                    raceCourse = course,
                    raceIndex = raceNo
                };
                var uniqueHorseLinks = document.DocumentNode
                    .SelectNodes("//a[@href]")
                    ?.Where(link =>
                    {
                        var href = link.GetAttributeValue("href", string.Empty);
                        return href.Contains("/horse?", StringComparison.OrdinalIgnoreCase) ||
                               href.Contains("/Horse/Horse.aspx", StringComparison.OrdinalIgnoreCase);
                    })
                    .GroupBy(link => GetQueryValue(link.GetAttributeValue("href", string.Empty), "horseid") ?? NormalizeText(link.InnerText))
                    .Select(group => group.First())
                    .ToList() ?? new List<HtmlNode>();

                foreach (var horseLink in uniqueHorseLinks)
                {
                    var horseId = GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty;
                    fallbackRace.entries.Add(new FormLineEntry
                    {
                        horseId = horseId,
                        horseName = NormalizeText(horseLink.InnerText)
                    });
                }

                if (fallbackRace.entries.Count > 0)
                {
                    result.races.Add(fallbackRace);
                }
            }

            if (result.races.Count == 0)
            {
                var cardEntries = await GetRaceCardEntries(raceDate, course, raceNo);
                var cardRace = new FormLineRace
                {
                    raceDate = raceDate,
                    raceCourse = course,
                    raceIndex = raceNo
                };
                foreach (var cardEntry in cardEntries)
                {
                    cardRace.entries.Add(new FormLineEntry
                    {
                        horseId = cardEntry.horseId,
                        horseName = cardEntry.horseName,
                        bodyWeight = ParseInt(cardEntry.horseWeightDeclare),
                        rating = ParseInt(cardEntry.rating),
                        draw = ParseInt(cardEntry.draw),
                        jockeyId = cardEntry.jockeyId,
                        jockeyName = cardEntry.jockey
                    });
                }
                if (cardRace.entries.Count > 0)
                {
                    result.races.Add(cardRace);
                }
            }

            if (result.races.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no form line data for race {raceNo}");
            }

            return result;
        }

        public static async Task<TrackworkMeeting> GetTrackworkMeeting(DateTime raceDate, string raceCourse, int raceNo)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/localtrackwork?racedate={date}&Racecourse={course}&RaceNo={raceNo}";
            var document = await GetDocumentAsync(url);
            var result = new TrackworkMeeting
            {
                raceDate = raceDate,
                raceCourse = course,
                raceNo = raceNo
            };

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Horse No", StringComparison.OrdinalIgnoreCase) &&
                    !tableText.Contains("馬匹編號", StringComparison.Ordinal))
                {
                    continue;
                }

                var isStandby = tableText.Contains("Stand-by Starter", StringComparison.OrdinalIgnoreCase) ||
                                tableText.Contains("後備馬匹", StringComparison.Ordinal);
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 11)
                    {
                        continue;
                    }

                    var horseNoText = Text(cells[0]);
                    if (!int.TryParse(Regex.Match(horseNoText, @"\d+")?.Value, out var horseNo))
                    {
                        continue;
                    }

                    var horseLink = cells[1].SelectNodes(".//a[@href]")
                        ?.FirstOrDefault(link => link.GetAttributeValue("href", string.Empty).Contains("horse", StringComparison.OrdinalIgnoreCase));
                    var trainerLink = cells[1].SelectNodes(".//a[@href]")
                        ?.FirstOrDefault(link => link.GetAttributeValue("href", string.Empty).Contains("trainerprofile", StringComparison.OrdinalIgnoreCase));
                    var detailsLink = cells[cells.Length - 1].SelectSingleNode(".//a[@href]");
                    var nameText = NormalizeText(cells[1].InnerText);
                    result.horses.Add(new TrackworkMeetingHorse
                    {
                        horseNo = horseNo,
                        horseId = horseLink == null
                            ? string.Empty
                            : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        horseName = horseLink == null ? nameText : NormalizeText(horseLink.InnerText),
                        trainerId = trainerLink == null
                            ? string.Empty
                            : GetQueryValue(trainerLink.GetAttributeValue("href", string.Empty), "trainerid") ?? string.Empty,
                        trainerName = trainerLink == null ? string.Empty : NormalizeText(trainerLink.InnerText),
                        last6Runs = Regex.Match(nameText, @"(?:^|\s)(\d+(?:/\d+)+)(?:\s|$)")?.Groups[1]?.Value ?? string.Empty,
                        isStandby = isStandby,
                        barrierTrial = Text(cells.ElementAtOrDefault(2)),
                        gallop = Text(cells.ElementAtOrDefault(3)),
                        trotting = Text(cells.ElementAtOrDefault(4)),
                        swimming = Text(cells.ElementAtOrDefault(5)),
                        equineTreadmill = Text(cells.ElementAtOrDefault(6)),
                        aquaWalker = Text(cells.ElementAtOrDefault(7)),
                        spelling = Text(cells.ElementAtOrDefault(8)),
                        trackworkDetailUrl = detailsLink == null
                            ? string.Empty
                            : ResolveUrl(detailsLink.GetAttributeValue("href", string.Empty)).AbsoluteUri
                    });
                }
            }

            if (result.horses.Count == 0)
            {
                var uniqueHorseLinks = document.DocumentNode
                    .SelectNodes("//a[@href]")
                    ?.Where(link =>
                    {
                        var href = link.GetAttributeValue("href", string.Empty);
                        return href.Contains("/horse?", StringComparison.OrdinalIgnoreCase);
                    })
                    .GroupBy(link => GetQueryValue(link.GetAttributeValue("href", string.Empty), "horseid") ?? NormalizeText(link.InnerText))
                    .Select(group => group.First())
                    .ToList() ?? new List<HtmlNode>();
                for (var i = 0; i < uniqueHorseLinks.Count; i++)
                {
                    var horseLink = uniqueHorseLinks[i];
                    result.horses.Add(new TrackworkMeetingHorse
                    {
                        horseNo = i + 1,
                        horseId = GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        horseName = NormalizeText(horseLink.InnerText)
                    });
                }
            }

            if (result.horses.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no trackwork for race {raceNo}");
            }

            return result;
        }

        public static async Task<List<VeterinaryRecord>> GetVeterinaryRecords(DateTime raceDate, string raceCourse, int raceNo)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/veterinaryrecord?racedate={date}&Racecourse={course}&RaceNo={raceNo}";
            var document = await GetDocumentAsync(url);
            var result = new List<VeterinaryRecord>();
            var previousHorseNo = 0;
            var previousHorseId = string.Empty;
            var previousHorseName = string.Empty;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                var isStandby = tableText.Contains("Stand-by Starter", StringComparison.OrdinalIgnoreCase) ||
                                tableText.Contains("後備馬匹", StringComparison.Ordinal);
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 5)
                    {
                        continue;
                    }

                    var horseNoMatch = Regex.Match(Text(cells[0]), @"\d+");
                    var horseLink = cells[1].SelectSingleNode(".//a[@href]");
                    if (horseNoMatch.Success)
                    {
                        previousHorseNo = ParseInt(horseNoMatch.Value);
                        previousHorseName = horseLink == null ? Text(cells[1]) : NormalizeText(horseLink.InnerText);
                        previousHorseId = horseLink == null
                            ? string.Empty
                            : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty;
                    }
                    else if (horseLink != null)
                    {
                        previousHorseName = NormalizeText(horseLink.InnerText);
                        previousHorseId = GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty;
                    }

                    if (previousHorseNo == 0)
                    {
                        continue;
                    }

                    var recordDate = ParseDate(Text(cells[2]));
                    if (recordDate == default)
                    {
                        continue;
                    }

                    result.Add(new VeterinaryRecord
                    {
                        horseNo = previousHorseNo,
                        horseId = previousHorseId,
                        horseName = previousHorseName,
                        recordDate = recordDate,
                        details = Text(cells[3]),
                        passedOnDate = ParseDate(Text(cells[4])),
                        isStandby = isStandby
                    });
                }
            }

            if (result.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no veterinary records for race {raceNo}");
            }

            return result;
        }

        public static async Task<BarrierTrialMeeting> GetBarrierTrialMeeting(DateTime? trialDate = null)
        {
            var date = trialDate?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = string.IsNullOrWhiteSpace(date)
                ? $"{BaseUrl}/en-us/local/information/btresult"
                : $"{BaseUrl}/en-us/local/information/btresult?Date={date}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var result = new BarrierTrialMeeting();

            var dateMatch = Regex.Match(bodyText, @"Barrier Trial Date:\s*(\d{1,2}/\d{1,2}/\d{4})");
            result.trialDate = dateMatch.Success ? ParseDate(dateMatch.Groups[1].Value) : trialDate ?? default;

            var batchHeadings = Regex.Matches(bodyText,
                @"Batch\s*(\d+)\s*-\s*([^-]+)\s*-?\s*(\d{3,4})m",
                RegexOptions.IgnoreCase);
            var trialTables = document.DocumentNode
                .SelectNodes("//table")
                ?.Where(table => NormalizeText(table.InnerText).Contains("Running Position") ||
                                 NormalizeText(table.InnerText).Contains("沿途走位"))
                .ToList() ?? new List<HtmlNode>();

            for (var tableIndex = 0; tableIndex < trialTables.Count; tableIndex++)
            {
                var batch = new BarrierTrialBatch { batchNo = tableIndex + 1 };
                if (tableIndex < batchHeadings.Count)
                {
                    var heading = batchHeadings[tableIndex];
                    batch.batchNo = ParseInt(heading.Groups[1].Value);
                    batch.venue = NormalizeText(heading.Groups[2].Value);
                    batch.distance = ParseInt(heading.Groups[3].Value);
                }

                var tableText = NormalizeText(trialTables[tableIndex].InnerText);
                var goingMatch = Regex.Match(tableText, @"Going:\s*([A-Z ]+)", RegexOptions.IgnoreCase);
                batch.going = goingMatch.Success ? NormalizeText(goingMatch.Groups[1].Value) : string.Empty;
                var timeMatch = Regex.Match(tableText, @"Time:\s*([0-9.:]+)");
                batch.finishTime = timeMatch.Success ? timeMatch.Groups[1].Value : string.Empty;
                var sectionalMatch = Regex.Match(tableText, @"Sectional Time:\s*([0-9.\s]+)");
                batch.sectionalTime = sectionalMatch.Success ? NormalizeText(sectionalMatch.Groups[1].Value) : string.Empty;

                foreach (var row in trialTables[tableIndex].SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 10)
                    {
                        continue;
                    }

                    var horseLink = cells[0].SelectSingleNode(".//a[@href]");
                    var jockeyLink = cells[1].SelectSingleNode(".//a[@href]");
                    var trainerLink = cells[2].SelectSingleNode(".//a[@href]");
                    if (horseLink == null)
                    {
                        continue;
                    }

                    batch.entries.Add(new BarrierTrialEntry
                    {
                        horseId = GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        horseName = Regex.Replace(NormalizeText(horseLink.InnerText), @"\s*\([A-Z]\d+\)\s*$", string.Empty).Trim(),
                        brandNo = Regex.Match(NormalizeText(horseLink.InnerText), @"\(([A-Z]\d+)\)")?.Groups[1]?.Value ?? string.Empty,
                        jockeyId = jockeyLink == null
                            ? string.Empty
                            : GetQueryValue(jockeyLink.GetAttributeValue("href", string.Empty), "jockeyid") ?? string.Empty,
                        jockeyName = jockeyLink == null ? Text(cells[1]) : NormalizeText(jockeyLink.InnerText),
                        trainerId = trainerLink == null
                            ? string.Empty
                            : GetQueryValue(trainerLink.GetAttributeValue("href", string.Empty), "trainerid") ?? string.Empty,
                        trainerName = trainerLink == null ? Text(cells[2]) : NormalizeText(trainerLink.InnerText),
                        draw = ParseInt(Text(cells[3])),
                        gear = Text(cells[4]),
                        lengthBehind = Text(cells[5]),
                        runningPosition = Text(cells[6]),
                        finishTime = Text(cells[7]),
                        result = Text(cells[8]),
                        comment = Text(cells[9])
                    });
                }

                if (batch.entries.Count > 0)
                {
                    result.batches.Add(batch);
                }
            }

            if (result.batches.Count == 0)
            {
                throw new HkjcNoInformationException("HKJC returned no barrier trial results");
            }

            return result;
        }

        public static async Task<JockeyProfile> GetJockeyProfile(string jockeyId, string seasonType = "Current")
        {
            if (string.IsNullOrWhiteSpace(jockeyId))
            {
                throw new ArgumentException("Jockey ID is required.", nameof(jockeyId));
            }

            var season = NormalizeSeason(seasonType);
            var url = $"{BaseUrl}/en-us/local/information/jockeyprofile?jockeyid={Uri.EscapeDataString(jockeyId)}&season={season}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var title = NormalizeText(document.DocumentNode.SelectSingleNode("//title")?.InnerText);
            var name = title.Equals("The Hong Kong Jockey Club", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : title.Split(" - ", 2)[0].Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                var heading = document.DocumentNode.SelectNodes("//h1|//h2")
                    ?.Select(node => NormalizeText(node.InnerText))
                    .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
                name = heading ?? string.Empty;
            }

            var ageMatch = Regex.Match(bodyText, @"Age:\s*(\d+)", RegexOptions.IgnoreCase);
            var nationalityMatch = Regex.Match(bodyText, @"Nationality:\s*([A-Z]+)", RegexOptions.IgnoreCase);
            var backgroundMatch = Regex.Match(bodyText, @"Background:\s*(.+?)(?:Honours:|IJC record:|International Jockeys' Championship)",
                RegexOptions.IgnoreCase);
            var honoursMatch = Regex.Match(bodyText, @"Honours:\s*(.+?)(?:IJC record:|International Jockeys' Championship)",
                RegexOptions.IgnoreCase);
            var ijcMatch = Regex.Match(bodyText, @"IJC record:\s*(.+?)(?:$|Current)", RegexOptions.IgnoreCase);
            var image = document.DocumentNode.SelectNodes("//img[@src]")
                ?.Select(node => node.GetAttributeValue("src", string.Empty))
                .FirstOrDefault(src => src.Contains(jockeyId, StringComparison.OrdinalIgnoreCase) ||
                                       src.Contains("JockeyProfile", StringComparison.OrdinalIgnoreCase));

            return new JockeyProfile
            {
                jockeyId = jockeyId,
                jockeyName = name,
                imageUrl = string.IsNullOrWhiteSpace(image) ? string.Empty : ResolveUrl(image).AbsoluteUri,
                age = ageMatch.Success ? ParseInt(ageMatch.Groups[1].Value) : 0,
                nationality = nationalityMatch.Success ? nationalityMatch.Groups[1].Value : string.Empty,
                background = backgroundMatch.Success ? NormalizeText(backgroundMatch.Groups[1].Value) : string.Empty,
                honours = honoursMatch.Success ? NormalizeText(honoursMatch.Groups[1].Value) : string.Empty,
                internationalJockeyChallengeRecord = ijcMatch.Success ? NormalizeText(ijcMatch.Groups[1].Value) : string.Empty
            };
        }

        public static async Task<TrainerProfile> GetTrainerProfile(string trainerId, string seasonType = "Current")
        {
            if (string.IsNullOrWhiteSpace(trainerId))
            {
                throw new ArgumentException("Trainer ID is required.", nameof(trainerId));
            }

            var season = NormalizeSeason(seasonType);
            var url = $"{BaseUrl}/en-us/local/information/trainerprofile?trainerid={Uri.EscapeDataString(trainerId)}&season={season}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var title = NormalizeText(document.DocumentNode.SelectSingleNode("//title")?.InnerText);
            var name = title.Split(new[] { " - " }, 2, StringSplitOptions.None)[0].Trim();
            var ageMatch = Regex.Match(bodyText, @"Age:\s*(\d+)", RegexOptions.IgnoreCase);
            var backgroundMatch = Regex.Match(bodyText, @"Background:\s*(.+?)(?:Achievements:|Notable Wins Include:)",
                RegexOptions.IgnoreCase);
            var achievementsMatch = Regex.Match(bodyText, @"Achievements:\s*(.+?)(?:Notable Wins Include:)",
                RegexOptions.IgnoreCase);
            var notableWinsMatch = Regex.Match(bodyText, @"Notable Wins Include:\s*(.+?)(?:Hong Kong Career Wins)",
                RegexOptions.IgnoreCase);
            var careerWinsMatch = Regex.Match(bodyText, @"Hong Kong Career Wins[^:]*:\s*(.+)$",
                RegexOptions.IgnoreCase);
            var image = document.DocumentNode.SelectNodes("//img[@src]")
                ?.Select(node => node.GetAttributeValue("src", string.Empty))
                .FirstOrDefault(src => src.Contains(trainerId, StringComparison.OrdinalIgnoreCase) ||
                                       src.Contains("TrainerProfile", StringComparison.OrdinalIgnoreCase));

            return new TrainerProfile
            {
                trainerId = trainerId,
                trainerName = name,
                imageUrl = string.IsNullOrWhiteSpace(image) ? string.Empty : ResolveUrl(image).AbsoluteUri,
                age = ageMatch.Success ? ParseInt(ageMatch.Groups[1].Value) : 0,
                background = backgroundMatch.Success ? NormalizeText(backgroundMatch.Groups[1].Value) : string.Empty,
                achievements = achievementsMatch.Success ? NormalizeText(achievementsMatch.Groups[1].Value) : string.Empty,
                notableWins = notableWinsMatch.Success ? NormalizeText(notableWinsMatch.Groups[1].Value) : string.Empty,
                hongKongCareerWins = careerWinsMatch.Success ? NormalizeText(careerWinsMatch.Groups[1].Value) : string.Empty
            };
        }

        public static async Task<JockeyWinStatistics> GetJockeyWinStatistics(string jockeyId, string seasonType = "Current")
        {
            if (string.IsNullOrWhiteSpace(jockeyId))
            {
                throw new ArgumentException("Jockey ID is required.", nameof(jockeyId));
            }

            var season = NormalizeSeason(seasonType);
            var url = $"{BaseUrl}/en-us/local/information/jockeywinstat?jockeyid={Uri.EscapeDataString(jockeyId)}&season={season}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var result = new JockeyWinStatistics
            {
                season = season
            };

            var seasonMatch = Regex.Match(bodyText, @"(\d{2}/\d{2})\s*Season", RegexOptions.IgnoreCase);
            result.season = seasonMatch.Success ? seasonMatch.Groups[1].Value : season;
            var dateMatch = Regex.Match(bodyText, @"Up to Race Meeting of\s*(\d{1,2}/\d{1,2}/\d{4})");
            result.throughRaceDate = dateMatch.Success ? ParseDate(dateMatch.Groups[1].Value) : default;
            var nationalityMatch = Regex.Match(bodyText, @"Nationality\s*:\s*([A-Z]+)", RegexOptions.IgnoreCase);
            result.nationality = nationalityMatch.Success ? nationalityMatch.Groups[1].Value : string.Empty;
            result.wins = Regex.Match(bodyText, @"No\. of Wins\s*:\s*(\d+)") is Match winsMatch && winsMatch.Success
                ? ParseInt(winsMatch.Groups[1].Value)
                : 0;
            var secondsMatch = Regex.Match(bodyText, @"No\. of 2nds\s*:\s*(\d+)");
            result.seconds = secondsMatch.Success ? ParseInt(secondsMatch.Groups[1].Value) : 0;
            var thirdsMatch = Regex.Match(bodyText, @"No\. of 3rds\s*:\s*(\d+)");
            result.thirds = thirdsMatch.Success ? ParseInt(thirdsMatch.Groups[1].Value) : 0;
            var fourthsMatch = Regex.Match(bodyText, @"No\. of 4ths\s*:\s*(\d+)");
            result.fourths = fourthsMatch.Success ? ParseInt(fourthsMatch.Groups[1].Value) : 0;
            var ridesMatch = Regex.Match(bodyText, @"Total Rides\s*:\s*(\d+)");
            result.totalRides = ridesMatch.Success ? ParseInt(ridesMatch.Groups[1].Value) : 0;
            var pastWinsMatch = Regex.Match(bodyText, @"No\. of Wins in past 10 race days\s*:\s*(\d+)");
            result.winsInPast10RaceDays = pastWinsMatch.Success ? ParseInt(pastWinsMatch.Groups[1].Value) : 0;
            var winPercentMatch = Regex.Match(bodyText, @"Win\s*%\s*:\s*([0-9.]+)");
            result.winPercent = winPercentMatch.Success ? ParseDouble(winPercentMatch.Groups[1].Value) : 0;
            var stakesMatch = Regex.Match(bodyText, @"Stakes won\s*:\s*\$?\s*([\d,]+)");
            result.stakesWon = stakesMatch.Success ? ParseInt(stakesMatch.Groups[1].Value) : 0;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Distance", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("Total Rides", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 6)
                    {
                        continue;
                    }

                    var distance = ParseInt(Text(cells.ElementAtOrDefault(1)));
                    if (distance == 0)
                    {
                        continue;
                    }

                    result.performanceByDistance.Add(new DistancePerformanceRecord
                    {
                        distance = distance,
                        wins = ParseInt(Text(cells.ElementAtOrDefault(2))),
                        seconds = ParseInt(Text(cells.ElementAtOrDefault(3))),
                        thirds = ParseInt(Text(cells.ElementAtOrDefault(4))),
                        totalRidesOrRunners = ParseInt(Text(cells.ElementAtOrDefault(5)))
                    });
                }
            }

            return result;
        }

        public static async Task<TrainerWinStatistics> GetTrainerWinStatistics(string trainerId, string seasonType = "Current")
        {
            if (string.IsNullOrWhiteSpace(trainerId))
            {
                throw new ArgumentException("Trainer ID is required.", nameof(trainerId));
            }

            var season = NormalizeSeason(seasonType);
            var url = $"{BaseUrl}/en-us/local/information/trainerwinstat?trainerid={Uri.EscapeDataString(trainerId)}&season={season}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var result = new TrainerWinStatistics
            {
                season = season
            };

            var seasonMatch = Regex.Match(bodyText, @"(\d{2}/\d{2})\s*Season", RegexOptions.IgnoreCase);
            result.season = seasonMatch.Success ? seasonMatch.Groups[1].Value : season;
            var dateMatch = Regex.Match(bodyText, @"Up to Race Meeting of\s*(\d{1,2}/\d{1,2}/\d{4})");
            result.throughRaceDate = dateMatch.Success ? ParseDate(dateMatch.Groups[1].Value) : default;
            result.wins = Regex.Match(bodyText, @"No\. of Wins\s*:\s*(\d+)") is Match winsMatch && winsMatch.Success
                ? ParseInt(winsMatch.Groups[1].Value)
                : 0;
            var secondsMatch = Regex.Match(bodyText, @"No\. of 2nds\s*:\s*(\d+)");
            result.seconds = secondsMatch.Success ? ParseInt(secondsMatch.Groups[1].Value) : 0;
            var thirdsMatch = Regex.Match(bodyText, @"No\. of 3rds\s*:\s*(\d+)");
            result.thirds = thirdsMatch.Success ? ParseInt(thirdsMatch.Groups[1].Value) : 0;
            var fourthsMatch = Regex.Match(bodyText, @"No\. of 4ths\s*:\s*(\d+)");
            result.fourths = fourthsMatch.Success ? ParseInt(fourthsMatch.Groups[1].Value) : 0;
            var runnersMatch = Regex.Match(bodyText, @"Total Runners\s*:\s*(\d+)");
            result.totalRunners = runnersMatch.Success ? ParseInt(runnersMatch.Groups[1].Value) : 0;
            var pastWinsMatch = Regex.Match(bodyText, @"No\. of Wins in past 10 race days\s*:\s*(\d+)");
            result.winsInPast10RaceDays = pastWinsMatch.Success ? ParseInt(pastWinsMatch.Groups[1].Value) : 0;
            var winPercentMatch = Regex.Match(bodyText, @"Win\s*%\s*:\s*([0-9.]+)");
            result.winPercent = winPercentMatch.Success ? ParseDouble(winPercentMatch.Groups[1].Value) : 0;
            var stakesMatch = Regex.Match(bodyText, @"Stakes won\s*:\s*\$?\s*([\d,]+)");
            result.stakesWon = stakesMatch.Success ? ParseInt(stakesMatch.Groups[1].Value) : 0;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Distance", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("Total Runners", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 6)
                    {
                        continue;
                    }

                    var distance = ParseInt(Text(cells.ElementAtOrDefault(1)));
                    if (distance == 0)
                    {
                        continue;
                    }

                    result.performanceByDistance.Add(new DistancePerformanceRecord
                    {
                        distance = distance,
                        wins = ParseInt(Text(cells.ElementAtOrDefault(2))),
                        seconds = ParseInt(Text(cells.ElementAtOrDefault(3))),
                        thirds = ParseInt(Text(cells.ElementAtOrDefault(4))),
                        totalRidesOrRunners = ParseInt(Text(cells.ElementAtOrDefault(5)))
                    });
                }
            }

            return result;
        }

        public static async Task<List<FavouriteStatistics>> GetJockeyFavouriteStatistics(string seasonType = "Current")
        {
            var season = NormalizeSeason(seasonType);
            var url = $"{BaseUrl}/en-us/local/information/jockeyfavourite?season={season}";
            var document = await GetDocumentAsync(url);
            var result = new List<FavouriteStatistics>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 4)
                    {
                        continue;
                    }

                    var nameLink = cells[0].SelectSingleNode(".//a[@href]");
                    var name = nameLink == null ? Text(cells[0]) : NormalizeText(nameLink.InnerText);
                    if (string.IsNullOrWhiteSpace(name) ||
                        name.Equals("Others", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Jockey", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var numbers = cells.Skip(1).Select(cell => ParseInt(Text(cell))).ToArray();
                    if (numbers.Length < 2)
                    {
                        continue;
                    }

                    result.Add(new FavouriteStatistics
                    {
                        personName = name,
                        totalRidesOrRuns = numbers.ElementAtOrDefault(0),
                        wins = numbers.ElementAtOrDefault(1),
                        favouriteCount = numbers.ElementAtOrDefault(2),
                        favouriteWins = numbers.ElementAtOrDefault(3),
                        favouriteWinPercent = numbers.ElementAtOrDefault(4),
                        favouritePlacings = numbers.ElementAtOrDefault(5),
                        favouritePlacePercent = numbers.ElementAtOrDefault(6)
                    });
                }
            }

            return result;
        }

        public static async Task<List<FavouriteStatistics>> GetTrainerFavouriteStatistics(string seasonType = "Current")
        {
            var season = NormalizeSeason(seasonType);
            var url = $"{BaseUrl}/en-us/local/information/trainerfavourite?season={season}";
            var document = await GetDocumentAsync(url);
            var result = new List<FavouriteStatistics>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 4)
                    {
                        continue;
                    }

                    var nameLink = cells[0].SelectSingleNode(".//a[@href]");
                    var name = nameLink == null ? Text(cells[0]) : NormalizeText(nameLink.InnerText);
                    if (string.IsNullOrWhiteSpace(name) ||
                        name.Equals("Others", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("Trainer", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var numbers = cells.Skip(1).Select(cell => ParseInt(Text(cell))).ToArray();
                    if (numbers.Length < 2)
                    {
                        continue;
                    }

                    result.Add(new FavouriteStatistics
                    {
                        personName = name,
                        totalRidesOrRuns = numbers.ElementAtOrDefault(0),
                        wins = numbers.ElementAtOrDefault(1),
                        favouriteCount = numbers.ElementAtOrDefault(2),
                        favouriteWins = numbers.ElementAtOrDefault(3),
                        favouriteWinPercent = numbers.ElementAtOrDefault(4),
                        favouritePlacings = numbers.ElementAtOrDefault(5),
                        favouritePlacePercent = numbers.ElementAtOrDefault(6)
                    });
                }
            }

            return result;
        }

        public static async Task<List<HorseRatingRecord>> GetHorseRatingRecords(string horseId)
        {
            if (string.IsNullOrWhiteSpace(horseId))
            {
                throw new ArgumentException("Horse ID is required.", nameof(horseId));
            }

            var url = $"{BaseUrl}/en-us/local/information/ratingresultweight?horseid={Uri.EscapeDataString(horseId)}";
            var document = await GetDocumentAsync(url);
            var result = new List<HorseRatingRecord>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Rating", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("Racecourse", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                HtmlNode[]? dateCells = null;
                var dateIndexMap = new Dictionary<int, DateTime>();
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (dateCells == null)
                    {
                        var dateCandidates = cells
                            .Select((cell, index) => new
                            {
                                index,
                                date = ParseDate(Text(cell))
                            })
                            .Where(item => item.date != default)
                            .ToList();
                        if (dateCandidates.Count > 0)
                        {
                            dateCells = cells;
                            foreach (var candidate in dateCandidates)
                            {
                                dateIndexMap[candidate.index] = candidate.date;
                            }
                            foreach (var dateEntry in dateIndexMap)
                            {
                                result.Add(new HorseRatingRecord
                                {
                                    raceDate = dateEntry.Value
                                });
                            }
                            continue;
                        }
                    }

                    if (dateIndexMap.Count == 0)
                    {
                        continue;
                    }

                    var label = NormalizeText(cells.FirstOrDefault()?.InnerText);
                    foreach (var dateEntry in dateIndexMap)
                    {
                        var record = result.FirstOrDefault(item =>
                            item.raceDate == dateEntry.Value);
                        if (record == null)
                        {
                            continue;
                        }

                        var value = dateEntry.Key < cells.Length ? Text(cells[dateEntry.Key]) : string.Empty;
                        if (label.Contains("Rating", StringComparison.OrdinalIgnoreCase))
                        {
                            record.rating = ParseInt(value);
                        }
                        else if (label.Contains("Placing", StringComparison.OrdinalIgnoreCase))
                        {
                            record.placing = value;
                        }
                        else if (label.Contains("Body Wt", StringComparison.OrdinalIgnoreCase))
                        {
                            record.bodyWeight = ParseInt(value);
                        }
                        else if (label.Contains("Racecourse", StringComparison.OrdinalIgnoreCase))
                        {
                            record.raceCourse = value;
                        }
                        else if (label.Contains("Track", StringComparison.OrdinalIgnoreCase))
                        {
                            record.track = value;
                        }
                        else if (label.Contains("Distance", StringComparison.OrdinalIgnoreCase))
                        {
                            record.distance = ParseInt(value);
                        }
                        else if (label.Contains("Course", StringComparison.OrdinalIgnoreCase))
                        {
                            record.course = value;
                        }
                        else if (label.Contains("Going", StringComparison.OrdinalIgnoreCase))
                        {
                            record.going = value;
                        }
                        else if (label.Contains("Race Class", StringComparison.OrdinalIgnoreCase))
                        {
                            record.raceClass = value;
                        }
                    }
                }
            }

            return result;
        }

        public static async Task<List<HorsePerformanceRecord>> GetHorsePerformanceRecords(string horseId)
        {
            if (string.IsNullOrWhiteSpace(horseId))
            {
                throw new ArgumentException("Horse ID is required.", nameof(horseId));
            }

            var url = $"{BaseUrl}/en-us/local/information/performance?horseid={Uri.EscapeDataString(horseId)}";
            var document = await GetDocumentAsync(url);
            var result = new List<HorsePerformanceRecord>();
            var category = string.Empty;
            var surface = string.Empty;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Run", StringComparison.OrdinalIgnoreCase) &&
                    !tableText.Contains("Unplaced", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 6)
                    {
                        continue;
                    }

                    var first = Text(cells[0]);
                    var second = Text(cells.ElementAtOrDefault(1));
                    if (first.Contains("By Going", StringComparison.OrdinalIgnoreCase) ||
                        first.Contains("By Distance", StringComparison.OrdinalIgnoreCase) ||
                        first.Contains("By Season", StringComparison.OrdinalIgnoreCase))
                    {
                        category = first;
                        surface = string.Empty;
                        continue;
                    }

                    if (first.Equals("Turf", StringComparison.OrdinalIgnoreCase) ||
                        first.Equals("AWT", StringComparison.OrdinalIgnoreCase) ||
                        first.Contains("Sha Tin", StringComparison.OrdinalIgnoreCase) ||
                        first.Contains("Happy Valley", StringComparison.OrdinalIgnoreCase))
                    {
                        surface = first;
                    }

                    var runsIndex = 2;
                    if (cells.Length >= 7 &&
                        int.TryParse(Regex.Match(Text(cells[2]), @"\d+")?.Value, out var _))
                    {
                        runsIndex = 2;
                    }

                    result.Add(new HorsePerformanceRecord
                    {
                        performanceCategory = category,
                        surface = surface,
                        distance = second,
                        runs = ParseInt(Text(cells.ElementAtOrDefault(runsIndex))),
                        wins = ParseInt(Text(cells.ElementAtOrDefault(runsIndex + 1))),
                        seconds = ParseInt(Text(cells.ElementAtOrDefault(runsIndex + 2))),
                        thirds = ParseInt(Text(cells.ElementAtOrDefault(runsIndex + 3))),
                        unplaced = ParseInt(Text(cells.ElementAtOrDefault(runsIndex + 4)))
                    });
                }
            }

            return result;
        }

        public static async Task<List<HorseTrackworkRecord>> GetHorseTrackworkRecords(string horseId)
        {
            if (string.IsNullOrWhiteSpace(horseId))
            {
                throw new ArgumentException("Horse ID is required.", nameof(horseId));
            }

            var url = $"{BaseUrl}/en-us/local/information/trackworkresult?horseid={Uri.EscapeDataString(horseId)}";
            var document = await GetDocumentAsync(url);
            var result = new List<HorseTrackworkRecord>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Date", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("Workouts", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 5)
                    {
                        continue;
                    }

                    var workDate = ParseDate(Text(cells[0]));
                    if (workDate == default)
                    {
                        continue;
                    }

                    var link = cells[3].SelectSingleNode(".//a[@href]");
                    result.Add(new HorseTrackworkRecord
                    {
                        workDate = workDate,
                        workType = Text(cells[1]),
                        raceCourse = Text(cells[2]),
                        track = Text(cells[2]),
                        workout = Text(cells[3]),
                        gear = Text(cells[4]),
                        videoUrl = link == null
                            ? string.Empty
                            : ResolveUrl(link.GetAttributeValue("href", string.Empty)).AbsoluteUri
                    });
                }
            }

            return result;
        }

        public static async Task<List<HorseMovementRecord>> GetHorseMovementRecords(string horseId)
        {
            if (string.IsNullOrWhiteSpace(horseId))
            {
                throw new ArgumentException("Horse ID is required.", nameof(horseId));
            }

            var url = $"{BaseUrl}/en-us/local/information/movementrecords?horseid={Uri.EscapeDataString(horseId)}";
            var document = await GetDocumentAsync(url);
            var result = new List<HorseMovementRecord>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("From", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("To", StringComparison.OrdinalIgnoreCase) ||
                    !tableText.Contains("Arrival Date", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 3)
                    {
                        continue;
                    }

                    var arrivalDate = ParseDate(Text(cells[2]));
                    if (arrivalDate == default)
                    {
                        continue;
                    }

                    result.Add(new HorseMovementRecord
                    {
                        fromLocation = Text(cells[0]),
                        toLocation = Text(cells[1]),
                        arrivalDate = arrivalDate
                    });
                }
            }

            return result;
        }

        public static async Task<List<HorseVeterinaryRecord>> GetHorseVeterinaryRecords(string horseId)
        {
            if (string.IsNullOrWhiteSpace(horseId))
            {
                throw new ArgumentException("Horse ID is required.", nameof(horseId));
            }

            var url = $"{BaseUrl}/en-us/local/information/ovehorse?horseid={Uri.EscapeDataString(horseId)}";
            var document = await GetDocumentAsync(url);
            var result = new List<HorseVeterinaryRecord>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Date", StringComparison.OrdinalIgnoreCase) &&
                    !tableText.Contains("Details", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 3)
                    {
                        continue;
                    }

                    var recordDate = ParseDate(Text(cells[0]));
                    if (recordDate == default)
                    {
                        continue;
                    }

                    result.Add(new HorseVeterinaryRecord
                    {
                        recordDate = recordDate,
                        details = Text(cells[1]),
                        passedOnDate = ParseDate(Text(cells.ElementAtOrDefault(2)))
                    });
                }
            }

            return result;
        }

        public static async Task<RaceFixture> GetRaceFixture(int year, int month)
        {
            var url = $"{BaseUrl}/en-us/local/information/fixture?calyear={year}&calmonth={month:00}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var result = new RaceFixture
            {
                year = year,
                month = month
            };

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                var tableText = NormalizeText(table.InnerText);
                if (!tableText.Contains("Sunday", StringComparison.OrdinalIgnoreCase) &&
                    !tableText.Contains("Monday", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var cell in table.SelectNodes(".//td") ?? new HtmlNodeCollection(null))
                {
                    var cellText = NormalizeText(cell.InnerText);
                    var dayMatch = Regex.Match(cellText, @"^\s*(\d{1,2})");
                    if (!dayMatch.Success)
                    {
                        continue;
                    }

                    var day = ParseInt(dayMatch.Groups[1].Value);
                    if (day == 0)
                    {
                        continue;
                    }

                    var raceCourse = string.Empty;
                    var courseImage = cell.SelectSingleNode(".//img[@src]");
                    var imageSource = courseImage?.GetAttributeValue("src", string.Empty) ?? string.Empty;
                    if (imageSource.Contains("/hv.", StringComparison.OrdinalIgnoreCase))
                    {
                        raceCourse = "HV";
                    }
                    else if (imageSource.Contains("/st.", StringComparison.OrdinalIgnoreCase))
                    {
                        raceCourse = "ST";
                    }

                    var raceCardLink = cell.SelectNodes(".//a[@href]")
                        ?.FirstOrDefault(link => link.GetAttributeValue("href", string.Empty).Contains("racecard", StringComparison.OrdinalIgnoreCase));
                    var resultLink = cell.SelectNodes(".//a[@href]")
                        ?.FirstOrDefault(link => link.GetAttributeValue("href", string.Empty).Contains("localresults", StringComparison.OrdinalIgnoreCase));

                    result.days.Add(new RaceFixtureDay
                    {
                        date = new DateTime(year, month, day),
                        raceCourse = raceCourse,
                        hasRaceCard = raceCardLink != null,
                        hasResults = resultLink != null,
                        raceType = NormalizeText(cellText)
                    });
                }
            }

            result.days = result.days
                .GroupBy(day => day.date)
                .Select(group => group.First())
                .OrderBy(day => day.date)
                .ToList();

            if (result.days.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no fixture data for {year}-{month:00}");
            }

            return result;
        }

        public static async Task<List<HorseLatestUpdate>> GetLatestHorseUpdates(string viewCode)
        {
            if (string.IsNullOrWhiteSpace(viewCode))
            {
                throw new ArgumentException("View code is required.", nameof(viewCode));
            }

            if (viewCode.Contains("dstr", StringComparison.OrdinalIgnoreCase))
            {
                var listUrl = $"{BaseUrl}/racing/info/mcs/English/List/dstr";
                var listDocument = await GetDocumentAsync(listUrl);
                var declaredStarters = new List<HorseLatestUpdate>();
                foreach (var link in listDocument.DocumentNode.SelectNodes("//a[@href]") ?? new HtmlNodeCollection(null))
                {
                    var href = link.GetAttributeValue("href", string.Empty);
                    if (!href.Contains(".xml.zip", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var title = NormalizeText(link.InnerText);
                    var dateMatch = Regex.Match(title, @"(\d{4}/\d{1,2}/\d{1,2})");
                    declaredStarters.Add(new HorseLatestUpdate
                    {
                        category = "Declared Starters",
                        viewCode = viewCode,
                        recordDate = dateMatch.Success ? ParseDate(dateMatch.Groups[1].Value) : default,
                        details = title,
                        fileUrl = ResolveUrl(href).AbsoluteUri
                    });
                }

                if (declaredStarters.Count == 0)
                {
                    throw new HkjcNoInformationException("HKJC returned no declared starters updates");
                }

                return declaredStarters;
            }

            var url = $"{BaseUrl}/en-us/local/information/latestonhorse?View={Uri.EscapeDataString(viewCode)}";
            var document = await GetDocumentAsync(url);
            var bodyText = NormalizeText(document.DocumentNode.InnerText);
            var result = new List<HorseLatestUpdate>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 2)
                    {
                        continue;
                    }

                    var horseLink = row.SelectSingleNode(".//a[@href]");
                    var horseId = horseLink == null
                        ? string.Empty
                        : GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty;
                    var horseName = horseLink == null ? Text(cells[0]) : NormalizeText(horseLink.InnerText);
                    if (string.IsNullOrWhiteSpace(horseName) ||
                        horseName.Equals("Horse", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var dateText = cells
                        .Select(cell => Text(cell))
                        .FirstOrDefault(text => Regex.IsMatch(text, @"\d{1,2}/\d{1,2}/\d{4}"));
                    result.Add(new HorseLatestUpdate
                    {
                        category = viewCode,
                        viewCode = viewCode,
                        horseId = horseId,
                        horseName = horseName,
                        recordDate = string.IsNullOrWhiteSpace(dateText) ? default : ParseDate(dateText),
                        details = NormalizeText(row.InnerText)
                    });
                }
            }

            if (result.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no latest horse updates for view {viewCode}");
            }

            return result;
        }

        public static async Task<List<ChallengePersonStatistics>> GetJockeyChallengeStatistics(DateTime? raceDate = null)
        {
            // The HKJC challenge page only publishes current standings; it has no
            // date parameter. Refuse past dates instead of silently returning
            // current statistics labelled as that meeting's.
            if (raceDate.HasValue && raceDate.Value.Date < DateTime.Today)
            {
                throw new HkjcNoInformationException(
                    "HKJC challenge statistics are only available for the current meeting.");
            }

            var url = $"{BaseUrl}/en-us/local/information/jkcstat";
            var document = await GetDocumentAsync(url);
            var result = new List<ChallengePersonStatistics>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 12)
                    {
                        continue;
                    }

                    var link = cells[0].SelectSingleNode(".//a[@href]");
                    var name = link == null ? Text(cells[0]) : NormalizeText(link.InnerText);
                    var jockeyId = link == null
                        ? string.Empty
                        : GetQueryValue(link.GetAttributeValue("href", string.Empty), "jockeyid") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name) ||
                        name.Equals("Jockey", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var stats = new ChallengePersonStatistics
                    {
                        personId = jockeyId,
                        personName = name,
                        recent10Average = ParseDouble(Text(cells.ElementAtOrDefault(cells.Length - 3))),
                        seasonAverage = ParseDouble(Text(cells.ElementAtOrDefault(cells.Length - 2))),
                        previousMeetingAverage = ParseDouble(Text(cells.ElementAtOrDefault(cells.Length - 1)))
                    };
                    for (var i = 1; i <= 10 && i < cells.Length - 3; i++)
                    {
                        stats.racePoints.Add(ParseInt(Text(cells[i])));
                    }
                    result.Add(stats);
                }
            }

            return result;
        }

        public static async Task<List<ChallengePersonStatistics>> GetTrainerChallengeStatistics(DateTime? raceDate = null)
        {
            // The HKJC challenge page only publishes current standings; it has no
            // date parameter. Refuse past dates instead of silently returning
            // current statistics labelled as that meeting's.
            if (raceDate.HasValue && raceDate.Value.Date < DateTime.Today)
            {
                throw new HkjcNoInformationException(
                    "HKJC challenge statistics are only available for the current meeting.");
            }

            var url = $"{BaseUrl}/en-us/local/information/tncstat";
            var document = await GetDocumentAsync(url);
            var result = new List<ChallengePersonStatistics>();

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var cells = DirectCells(row);
                    if (cells.Length < 12)
                    {
                        continue;
                    }

                    var link = cells[0].SelectSingleNode(".//a[@href]");
                    var name = link == null ? Text(cells[0]) : NormalizeText(link.InnerText);
                    var trainerId = link == null
                        ? string.Empty
                        : GetQueryValue(link.GetAttributeValue("href", string.Empty), "trainerid") ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(name) ||
                        name.Equals("Trainer", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var stats = new ChallengePersonStatistics
                    {
                        personId = trainerId,
                        personName = name,
                        recent10Average = ParseDouble(Text(cells.ElementAtOrDefault(cells.Length - 3))),
                        seasonAverage = ParseDouble(Text(cells.ElementAtOrDefault(cells.Length - 2))),
                        previousMeetingAverage = ParseDouble(Text(cells.ElementAtOrDefault(cells.Length - 1)))
                    };
                    for (var i = 1; i <= 10 && i < cells.Length - 3; i++)
                    {
                        stats.racePoints.Add(ParseInt(Text(cells[i])));
                    }
                    result.Add(stats);
                }
            }

            return result;
        }

        public static async Task<List<DeclaredStarterVeterinaryRecord>> GetDeclaredStarterVeterinaryRecords(DateTime raceDate, string raceCourse)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            var date = raceDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
            var url = $"{BaseUrl}/en-us/local/information/overecord?racedate={date}&Racecourse={course}";
            var document = await GetDocumentAsync(url);
            var result = new List<DeclaredStarterVeterinaryRecord>();
            var currentRaceNo = 0;

            foreach (var table in document.DocumentNode.SelectNodes("//table") ?? new HtmlNodeCollection(null))
            {
                foreach (var row in table.SelectNodes(".//tr") ?? new HtmlNodeCollection(null))
                {
                    var rowText = NormalizeText(row.InnerText);
                    var raceMatch = Regex.Match(rowText, @"Race\s*(\d+)", RegexOptions.IgnoreCase);
                    if (raceMatch.Success)
                    {
                        currentRaceNo = ParseInt(raceMatch.Groups[1].Value);
                    }

                    var cells = DirectCells(row);
                    if (cells.Length < 6)
                    {
                        continue;
                    }

                    var horseLink = row.SelectSingleNode(".//a[@href]");
                    if (horseLink == null)
                    {
                        continue;
                    }

                    var recordDate = ParseDate(Text(cells.ElementAtOrDefault(cells.Length - 3)));
                    if (recordDate == default)
                    {
                        var dateMatch = Regex.Match(rowText, @"\d{1,2}/\d{1,2}/\d{4}");
                        recordDate = dateMatch.Success ? ParseDate(dateMatch.Value) : default;
                    }

                    var passedIndex = cells.Length - 1;
                    result.Add(new DeclaredStarterVeterinaryRecord
                    {
                        raceNo = currentRaceNo,
                        horseNo = ParseInt(Text(cells.ElementAtOrDefault(1))),
                        horseId = GetQueryValue(horseLink.GetAttributeValue("href", string.Empty), "horseid") ?? string.Empty,
                        horseName = NormalizeText(horseLink.InnerText),
                        brandNo = Text(cells.ElementAtOrDefault(3)),
                        recordDate = recordDate,
                        details = Text(cells.ElementAtOrDefault(cells.Length - 2)),
                        passedOnDate = ParseDate(Text(cells.ElementAtOrDefault(passedIndex)))
                    });
                }
            }

            if (result.Count == 0)
            {
                var bodyText = NormalizeText(document.DocumentNode.InnerText);
                var rowMatches = Regex.Matches(
                    bodyText,
                    @"Race\s*(\d+)\s*(\d+)\s+([A-Z][A-Z0-9 &'\-]+?)\s+([A-Z]\d+)\s+(\d{1,2}/\d{1,2}/\d{4})\s+(.+?)\s+(\d{1,2}/\d{1,2}/\d{4}|N/A)",
                    RegexOptions.IgnoreCase);
                foreach (Match rowMatch in rowMatches)
                {
                    result.Add(new DeclaredStarterVeterinaryRecord
                    {
                        raceNo = ParseInt(rowMatch.Groups[1].Value),
                        horseNo = ParseInt(rowMatch.Groups[2].Value),
                        horseName = NormalizeText(rowMatch.Groups[3].Value),
                        brandNo = rowMatch.Groups[4].Value,
                        recordDate = ParseDate(rowMatch.Groups[5].Value),
                        details = NormalizeText(rowMatch.Groups[6].Value),
                        passedOnDate = rowMatch.Groups[7].Value.Equals("N/A", StringComparison.OrdinalIgnoreCase)
                            ? default
                            : ParseDate(rowMatch.Groups[7].Value)
                    });
                }
            }

            return result;
        }

        public static async Task<RaceOdds> GetRaceOdds(DateTime raceDate, string raceCourse, int raceNo)
        {
            var course = raceCourse?.Trim().ToUpperInvariant() ?? "ST";
            if (course.Equals("S1", StringComparison.OrdinalIgnoreCase) ||
                course.Equals("STT", StringComparison.OrdinalIgnoreCase))
            {
                course = "ST";
            }
            else if (course.Equals("V", StringComparison.OrdinalIgnoreCase) ||
                     course.Equals("HV1", StringComparison.OrdinalIgnoreCase))
            {
                course = "HV";
            }

            const string oddsQuery = @"
query sp4e_racing_pmPool($date:String$venueCode:String$oddsTypes:[OddsType]$raceNo:Int) {
  raceMeetings(date:$date venueCode:$venueCode) {
    pmPools(oddsTypes:$oddsTypes raceNo:$raceNo) {
      id
      status
      sellStatus
      oddsType
      lastUpdateTime
      oddsLastUpdateTime
      guarantee
      minTicketCost
      name_en
      name_ch
      leg {
        number
        races
      }
      cWinSelections {
        composite
        name_ch
        name_en
        starters
      }
      oddsNodes {
        combString
        oddsValue
        hotFavourite
        oddsDropValue
        bankerOdds {
          combString
          oddsValue
        }
      }
    }
  }
}";

            var payload = new
            {
                operationName = "sp4e_racing_pmPool",
                variables = new
                {
                    date = raceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    venueCode = course,
                    raceNo,
                    oddsTypes = new[] { "WIN", "PLA" }
                },
                query = oddsQuery
            };
            var json = JsonSerializer.Serialize(payload);
            using var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://info.cld.hkjc.com/graphql/base/")
            {
                Content = content
            };
            request.Headers.Referrer = new Uri(BaseUrl + "/");
            request.Headers.TryAddWithoutValidation("Origin", "https://bet.hkjc.com");
            using var response = await HttpClient.SendAsync(request);
            var responseText = await response.Content.ReadAsStringAsync();
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"HKJC odds GraphQL returned {(int)response.StatusCode} ({response.ReasonPhrase}).",
                    null,
                    response.StatusCode);
            }

            JsonDocument document;
            try
            {
                document = JsonDocument.Parse(responseText);
            }
            catch (JsonException exception)
            {
                throw new HttpRequestException(
                    "HKJC odds GraphQL returned a non-JSON response.", exception, response.StatusCode);
            }

            using var documentScope = document;
            if (TryGetJsonProperty(document.RootElement, "errors", out var oddsErrors) &&
                oddsErrors.ValueKind == JsonValueKind.Array && oddsErrors.GetArrayLength() > 0 &&
                (!TryGetJsonProperty(document.RootElement, "data", out var oddsData) ||
                 oddsData.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined))
            {
                var messages = oddsErrors.EnumerateArray()
                    .Select(error => GetJsonString(error, "message"))
                    .Where(message => !string.IsNullOrWhiteSpace(message));
                throw new HttpRequestException(
                    $"HKJC odds GraphQL error: {string.Join("; ", messages)}");
            }

            var result = new RaceOdds
            {
                raceDate = raceDate,
                raceCourse = course,
                raceNo = raceNo
            };

            if (!TryGetJsonProperty(document.RootElement, "data", out var data) ||
                !TryGetJsonProperty(data, "raceMeetings", out var meetings) ||
                meetings.ValueKind != JsonValueKind.Array)
            {
                throw new HkjcNoInformationException("HKJC returned no race odds meeting.");
            }

            foreach (var meeting in meetings.EnumerateArray())
            {
                if (!TryGetJsonProperty(meeting, "pmPools", out var pools) ||
                    pools.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var pool in pools.EnumerateArray())
                {
                    var oddsPool = new RaceOddsPool
                    {
                        poolId = GetJsonString(pool, "id"),
                        oddsType = GetJsonString(pool, "oddsType"),
                        status = GetJsonString(pool, "status"),
                        sellStatus = GetJsonString(pool, "sellStatus"),
                        lastUpdateTime = GetJsonString(pool, "lastUpdateTime"),
                        guarantee = ParseDouble(GetJsonString(pool, "guarantee")),
                        minTicketCost = ParseDouble(GetJsonString(pool, "minTicketCost"))
                    };

                    if (TryGetJsonProperty(pool, "oddsNodes", out var oddsNodes) &&
                        oddsNodes.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var oddsNode in oddsNodes.EnumerateArray())
                        {
                            var banker = TryGetJsonProperty(oddsNode, "bankerOdds", out var bankerElement)
                                ? bankerElement
                                : default;
                            oddsPool.odds.Add(new RaceOddsNode
                            {
                                combination = GetJsonString(oddsNode, "combString"),
                                oddsValue = GetJsonString(oddsNode, "oddsValue"),
                                hotFavourite = TryGetJsonProperty(oddsNode, "hotFavourite", out var hot) &&
                                               hot.ValueKind == JsonValueKind.True,
                                oddsDropValue = GetJsonString(oddsNode, "oddsDropValue"),
                                bankerCombination = GetJsonString(banker, "combString"),
                                bankerOddsValue = GetJsonString(banker, "oddsValue")
                            });
                        }
                    }

                    result.pools.Add(oddsPool);
                }
            }

            if (result.pools.Count == 0)
            {
                throw new HkjcNoInformationException($"HKJC returned no odds pools for race {raceNo}");
            }

            return result;
        }

        public static async Task<List<string>> GetRunnerRecordsByRace(string url)
        {
            var horseRatios = new List<string>();
            var currentUrlMatch = Regex.Match(
                url,
                @"(?:/wpq?/?|/wp/)(\d{4}-\d{2}-\d{2})/([^/]+)/(\d+)",
                RegexOptions.IgnoreCase);
            if (currentUrlMatch.Success)
            {
                var raceDate = ParseDate(currentUrlMatch.Groups[1].Value);
                var course = currentUrlMatch.Groups[2].Value;
                var raceNo = ParseInt(currentUrlMatch.Groups[3].Value);
                var odds = await GetRaceOdds(raceDate, course, raceNo);
                foreach (var pool in odds.pools)
                {
                    if (pool.odds.Count == 0)
                    {
                        horseRatios.Add($"{pool.oddsType}: {pool.sellStatus}");
                        continue;
                    }

                    foreach (var node in pool.odds)
                    {
                        horseRatios.Add($"{pool.oddsType}_{node.combination}: {node.oddsValue}");
                    }
                }
                return horseRatios;
            }

            var document = await GetDocumentAsync(url);
            foreach (var node in document.DocumentNode.SelectNodes("//*[@id]") ?? new HtmlNodeCollection(null))
            {
                var id = node.GetAttributeValue("id", string.Empty);
                var match = Regex.Match(id, @"(?:qb[_-])?[A-Za-z]+[_-](\d+)[_-](\d+)", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    var text = Text(node);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        horseRatios.Add($"{match.Groups[1].Value}_{match.Groups[2].Value}: {text}");
                    }
                }
            }

            return horseRatios;
        }
    }
}
