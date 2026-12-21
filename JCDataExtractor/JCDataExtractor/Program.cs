using JCDataExtractor.Models;
using JCDataExtractor.Services;
using System.Text.Json;

var options = ParseArguments(args);
var raceDate = options.TryGetValue("--date", out var dateValue) &&
               DateTime.TryParse(dateValue, out var requestedDate)
    ? requestedDate
    : DateTime.Today;

var course = options.TryGetValue("--course", out var courseValue)
    ? courseValue.Trim().ToUpperInvariant()
    : "HV";

if (!options.ContainsKey("--date"))
{
    var found = await FindNextRaceMeeting(raceDate, course);
    if (found != null)
    {
        raceDate = found.Value.date;
        course = found.Value.course;
    }
}

try
{
    var cards = await WebDataService.GetRaceCardsForMeeting(raceDate, course);
    var jockeyRanking = await WebDataService.GetJockeyRankingTable("Current");
    var trainerRanking = await WebDataService.GetTrainerRankingTable("Current");
    var drawStats = await WebDataService.GetDrawStatsList();
    var raceResults = new List<RaceResult>();

    if (raceDate.Date <= DateTime.Today)
    {
        foreach (var card in cards)
        {
            try
            {
                raceResults.Add(await WebDataService.GetRaceResult(raceDate, course, card.raceNo));
            }
            catch (HkjcNoInformationException)
            {
                // A past fixture can have no published result or an incomplete card.
            }
        }
    }

    var snapshot = new
    {
        capturedAt = DateTimeOffset.Now,
        raceDate,
        raceCourse = course,
        cards,
        raceResults,
        jockeyRanking,
        trainerRanking,
        drawStats
    };

    var outputPath = options.TryGetValue("--output", out var explicitOutput)
        ? explicitOutput
        : Path.Combine(
            Environment.CurrentDirectory,
            $"hkjc-{raceDate:yyyyMMdd}-{course}.json");

    var json = JsonSerializer.Serialize(snapshot, new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    });
    await File.WriteAllTextAsync(outputPath, json);

    Console.WriteLine($"Saved HKJC racing data to {outputPath}");
    Console.WriteLine($"Race cards: {cards.Count}; results: {raceResults.Count}; jockeys: {jockeyRanking.Count}; trainers: {trainerRanking.Count}");
}
catch (Exception exception) when (
    exception is HkjcNoInformationException ||
    exception is HttpRequestException)
{
    Console.Error.WriteLine($"HKJC scan failed: {exception.Message}");
    Environment.ExitCode = 1;
}

static Dictionary<string, string> ParseArguments(string[] arguments)
{
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < arguments.Length - 1; i += 2)
    {
        result[arguments[i]] = arguments[i + 1];
    }

    return result;
}

static async Task<(DateTime date, string course)?> FindNextRaceMeeting(DateTime fromDate, string preferredCourse)
{
    var courses = preferredCourse is "ST" or "HV"
        ? new[] { preferredCourse }
        : new[] { "ST", "HV" };

    for (var offset = 0; offset <= 14; offset++)
    {
        var candidate = fromDate.Date.AddDays(offset);
        foreach (var course in courses.Concat(new[] { "ST", "HV" }).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                await WebDataService.GetRaceCard(candidate, course, 1);
                return (candidate, course);
            }
            catch (HkjcNoInformationException)
            {
                // Keep searching for the next published race card.
            }
        }
    }

    return null;
}
