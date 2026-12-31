using HtmlAgilityPack;
using JCDataExtractor.Models;
using JCDataExtractor.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Text.Json;

namespace JCDataExtractor.Services.Tests
{
    /// <summary>
    /// Offline unit tests for the Medium-severity code-review fixes
    /// (#13-#34, 2026-12-29). None of these touch the network: validation
    /// throws before any HTTP call and parsers run on inline fixtures.
    /// </summary>
    [TestClass()]
    public class MediumReviewTests
    {
        private static HtmlDocument Doc(string html)
        {
            var document = new HtmlDocument();
            document.LoadHtml(html);
            return document;
        }

        // #15: season typo must not silently become Current.
        [TestMethod()]
        public void NormalizeSeasonRejectsTypos()
        {
            Assert.AreEqual("Current", WebDataService.NormalizeSeason(null));
            Assert.AreEqual("Current", WebDataService.NormalizeSeason(" current "));
            Assert.AreEqual("Previous", WebDataService.NormalizeSeason("PREVIOUS"));
            Assert.ThrowsExactly<ArgumentException>(
                () => WebDataService.NormalizeSeason("Prevoius"));
        }

        // #32: course/race/page validation.
        [TestMethod()]
        public void CourseAndRaceValidation()
        {
            Assert.AreEqual("ST", WebDataService.NormalizeCourse(null));
            Assert.AreEqual("ST", WebDataService.NormalizeCourse(""));
            Assert.AreEqual("HV", WebDataService.NormalizeCourse(" hv "));
            Assert.ThrowsExactly<ArgumentException>(
                () => WebDataService.NormalizeCourse("ST&RaceNo=1"));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(
                () => WebDataService.ValidateRaceNo(0));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(
                () => WebDataService.ValidateRaceNo(13));
            Assert.ThrowsExactly<ArgumentOutOfRangeException>(
                () => WebDataService.ValidatePageId(0));
        }

        [TestMethod()]
        public async Task InvalidInputsThrowBeforeNetwork()
        {
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => WebDataService.GetRaceCard(DateTime.Today, "XX", 1));
            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(
                () => WebDataService.GetRaceResult(DateTime.Today, "ST", 99));
            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(
                () => WebDataService.GetRaceFixture(2026, 13));
            await Assert.ThrowsExactlyAsync<ArgumentException>(
                () => WebDataService.GetRunnerRecordsByRace("https://example.com/wp/2026-12-20/ST/1"));
            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(
                () => WebDataService.GetHorseIDNameList(0));
        }

        // #16: no ALL/ALL row means no stats, not first-venue stats.
        [TestMethod()]
        public void FindAllVenueStatsRequiresAllRow()
        {
            using var document = JsonDocument.Parse(
                """[{"trk":"TURF","ven":"ST","numFirst":3},{"trk":"ALL","ven":"ALL","numFirst":9}]""");
            var all = WebDataService.FindAllVenueStats(document.RootElement);
            Assert.AreEqual(9, all.GetProperty("numFirst").GetInt32());

            using var venueOnly = JsonDocument.Parse(
                """[{"trk":"TURF","ven":"ST","numFirst":3}]""");
            Assert.AreEqual(JsonValueKind.Undefined,
                WebDataService.FindAllVenueStats(venueOnly.RootElement).ValueKind);
        }

        // #19: phrase in a footer of a data page is not a no-information page.
        [TestMethod()]
        public void NoInformationDetection()
        {
            var dataPage = Doc("""
                <html><head><title>Race Card</title></head><body>
                <table><tr><th>Horse</th></tr>
                <tr><td><a href="/horse?horseid=HK_2022_H447">HORSE</a></td></tr></table>
                <footer>No information is available for some pools.</footer>
                </body></html>
                """);
            Assert.IsFalse(WebDataService.IsNoInformationDocument(dataPage));

            var emptyPage = Doc("""
                <html><head><title>No information</title></head>
                <body><p>No information</p></body></html>
                """);
            Assert.IsTrue(WebDataService.IsNoInformationDocument(emptyPage));
        }

        // #34: hot percents keep decimals and come from labelled text.
        [TestMethod()]
        public void ParseHotPercentsKeepsDecimals()
        {
            var percents = WebDataService.ParseHotPercents(
                "Hot draws W 12.5% P 40.25% F 55% other 99%");
            CollectionAssert.AreEqual(
                new[] { "12.5%", "40.25%", "55%" }, percents);
        }

        // #27: favourite stats extract id and decimal percents, dedupe,
        // and ignore non-favourite tables.
        [TestMethod()]
        public void ParseFavouriteStatistics()
        {
            var document = Doc("""
                <html><body>
                <table><tr><td>Unrelated</td><td>1</td><td>2</td><td>3</td>
                <td>4</td><td>5</td><td>6</td><td>7</td></tr></table>
                <table>
                <tr><th>Jockey</th><th>Rides</th><th>Wins</th><th>Favourite</th>
                <th>Fav Wins</th><th>Fav Win %</th><th>Fav Placings</th><th>Fav Place %</th></tr>
                <tr><td><a href="/jockeyprofile?jockeyid=ABC">A Jockey</a></td>
                <td>100</td><td>10</td><td>20</td><td>5</td><td>25.6%</td><td>12</td><td>60.5%</td></tr>
                <tr><td><a href="/jockeyprofile?jockeyid=ABC">A Jockey</a></td>
                <td>100</td><td>10</td><td>20</td><td>5</td><td>25.6%</td><td>12</td><td>60.5%</td></tr>
                </table></body></html>
                """);
            var result = WebDataService.ParseFavouriteStatistics(document, "jockeyid", "Jockey");
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("ABC", result[0].personId);
            Assert.AreEqual(25.6, result[0].favouriteWinPercent, 0.001);
            Assert.AreEqual(60.5, result[0].favouritePlacePercent, 0.001);
        }

        // #25: duplicate dates across columns/tables, Track/Course split.
        [TestMethod()]
        public void ParseHorseRatingRecords()
        {
            var document = Doc("""
                <html><body>
                <table>
                <tr><td></td><td>20/12/2026</td><td>20/12/2026</td></tr>
                <tr><td>Rating</td><td>80</td><td>82</td></tr>
                <tr><td>Racecourse</td><td>ST</td><td>HV</td></tr>
                <tr><td>Track/Course</td><td>Turf / A</td><td>AWT / -</td></tr>
                </table>
                <table>
                <tr><td></td><td>06/12/2026</td></tr>
                <tr><td>Rating</td><td>78</td></tr>
                <tr><td>Racecourse</td><td>ST</td></tr>
                <tr><td>Course</td><td>B</td></tr>
                </table>
                </body></html>
                """);
            var result = WebDataService.ParseHorseRatingRecords(document);
            Assert.AreEqual(3, result.Count);
            Assert.AreEqual(80, result[0].rating);
            Assert.AreEqual(82, result[1].rating);
            Assert.AreEqual("Turf", result[0].track);
            Assert.AreEqual("A", result[0].course);
            Assert.AreEqual(78, result[2].rating);
            Assert.AreEqual("B", result[2].course);
        }

        // #26: category/surface headings with few cells are honoured and
        // header rows are not emitted as zero records.
        [TestMethod()]
        public void ParseHorsePerformanceRecords()
        {
            var document = Doc("""
                <html><body><table>
                <tr><td>By Distance</td></tr>
                <tr><td>Surface</td><td>Distance</td><td>Runs</td><td>Wins</td>
                <td>Seconds</td><td>Thirds</td><td>Unplaced</td></tr>
                <tr><td>Turf</td><td>1200</td><td>10</td><td>2</td><td>1</td><td>1</td><td>6</td></tr>
                <tr><td>By Going</td></tr>
                <tr><td>GOOD</td><td>8</td><td>1</td><td>1</td><td>0</td><td>6</td></tr>
                </table></body></html>
                """);
            var result = WebDataService.ParseHorsePerformanceRecords(document);
            Assert.AreEqual(2, result.Count);
            Assert.AreEqual("By Distance", result[0].performanceCategory);
            Assert.AreEqual("Turf", result[0].surface);
            Assert.AreEqual(10, result[0].runs);
            Assert.AreEqual("By Going", result[1].performanceCategory);
            Assert.AreEqual(8, result[1].runs);
        }

        // #28: adjacent-month calendar cells and invalid days.
        [TestMethod()]
        public void FixtureCellDate()
        {
            // December 2026 starts on a Tuesday; grid position 0 is Sun 29 Nov.
            Assert.IsNull(WebDataService.FixtureCellDate(2026, 12, 0, 29));
            Assert.AreEqual(new DateTime(2026, 12, 1),
                WebDataService.FixtureCellDate(2026, 12, 2, 1));
            Assert.IsNull(WebDataService.FixtureCellDate(2026, 12, 2, 2));
            Assert.IsNull(WebDataService.FixtureCellDate(2026, 2, 30, 30));
        }

        // #29: embedded dates and exact view codes.
        [TestMethod()]
        public void LatestUpdateHelpers()
        {
            Assert.AreEqual(new DateTime(2026, 12, 20),
                WebDataService.ExtractDate("Updated 20/12/2026 (Monday)"));
            Assert.AreEqual(new DateTime(2026, 12, 20),
                WebDataService.ExtractDate("2026-12-20"));
            Assert.AreEqual(default, WebDataService.ExtractDate("no date here"));
            Assert.IsTrue(WebDataService.IsDeclaredStartersView("List/dstr"));
            Assert.IsTrue(WebDataService.IsDeclaredStartersView("dstr"));
            Assert.IsFalse(WebDataService.IsDeclaredStartersView("dstrExtra"));
            Assert.IsFalse(WebDataService.IsDeclaredStartersView("List/dstr2"));
        }

        // #31: scratched status and horse-id normalization.
        [TestMethod()]
        public void ScheduleHelpers()
        {
            Assert.IsTrue(WebDataService.IsScratchedStatus("Scratched"));
            Assert.IsTrue(WebDataService.IsScratchedStatus("Withdrawn"));
            Assert.IsFalse(WebDataService.IsScratchedStatus("Declared"));
            Assert.AreEqual("HK_2022_H447",
                WebDataService.NormalizeHorseId("12345", "HK_2022_H447"));
            Assert.AreEqual("HK_2022_H447",
                WebDataService.NormalizeHorseId("HK_2022_H447", "H447"));
        }

        // #33: only same-sire selects contribute options.
        [TestMethod()]
        public void ParseSameSireOptions()
        {
            var document = Doc("""
                <html><body>
                <select name="season"><option value="2026">2026</option></select>
                <div>Same Sire</div>
                <select name="sameSire">
                <option value="HK_2020_A001">ONE</option>
                <option value="HK_2022_H447">SELF</option>
                <option value="HK_2020_A001">ONE AGAIN</option>
                </select>
                </body></html>
                """);
            var result = WebDataService.ParseSameSireOptions(document, "HK_2022_H447");
            Assert.AreEqual(1, result.Count);
            Assert.AreEqual("HK_2020_A001", result[0].horseID);
        }

        // #17: Chinese-count filter.
        [TestMethod()]
        public void FilterByChineseCount()
        {
            var horses = new List<Horse>
            {
                new() { id = "1", name = "ENGLISH NAME" },
                new() { id = "2", name = "兩字" },
                new() { id = "3", name = "三個字" }
            };
            var result = WebDataService.FilterByChineseCount(horses, 2);
            CollectionAssert.AreEqual(
                new[] { "1", "2" }, result.Select(horse => horse.id).ToArray());
        }

        // #21: heading pairing by document position.
        [TestMethod()]
        public void FindPrecedingHeadingPairsByPosition()
        {
            var document = Doc("""
                <html><body>
                <div>Race:1 (101) FIRST (Sec1) Class 4</div>
                <table><tr><td>a</td></tr></table>
                <div>Race:2 (102) SECOND (Sec2) Class 3</div>
                <table><tr><td>b</td></tr></table>
                </body></html>
                """);
            var tables = document.DocumentNode.SelectNodes("//table");
            var first = WebDataService.FindPrecedingHeading(
                tables[0], @"Race:(\d+)\s*\((\d+)\)");
            var second = WebDataService.FindPrecedingHeading(
                tables[1], @"Race:(\d+)\s*\((\d+)\)");
            Assert.AreEqual("1", first?.Groups[1].Value);
            Assert.AreEqual("2", second?.Groups[1].Value);
        }
    }
}
