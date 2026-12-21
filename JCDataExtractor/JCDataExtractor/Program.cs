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
    var raceOdds = new List<RaceOdds>();
    var missingData = new List<string>();
    RaceEntryMeeting? raceEntries = null;
    JockeyRideSchedule? jockeyRideSchedule = null;
    TrainerEntrySchedule? trainerEntrySchedule = null;
    TrackworkMeeting? trackworkMeeting = null;
    List<VeterinaryRecord>? veterinaryRecords = null;
    List<ExceptionalFactorEntry>? exceptionalFactors = null;
    FormLineReport? formLineReport = null;
    RaceReportFull? raceReportFull = null;
    BarrierTrialMeeting? barrierTrialMeeting = null;
    RaceFixture? raceFixture = null;
    List<FavouriteStatistics>? jockeyFavouriteStats = null;
    List<FavouriteStatistics>? trainerFavouriteStats = null;
    List<HorseLatestUpdate>? latestHorseUpdates = null;
    List<ChallengePersonStatistics>? jockeyChallengeStats = null;
    List<ChallengePersonStatistics>? trainerChallengeStats = null;
    List<DeclaredStarterVeterinaryRecord>? declaredStarterVeterinaryRecords = null;

    try
    {
        raceEntries = await WebDataService.GetRaceEntryMeeting(raceDate, course);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"race entries: {exception.Message}");
    }

    try
    {
        jockeyRideSchedule = await WebDataService.GetJockeyRideSchedule(raceDate, course);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"jockey rides: {exception.Message}");
    }

    try
    {
        trainerEntrySchedule = await WebDataService.GetTrainerEntrySchedule(raceDate, course);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"trainer entries: {exception.Message}");
    }

    try
    {
        trackworkMeeting = await WebDataService.GetTrackworkMeeting(raceDate, course, 1);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"trackwork: {exception.Message}");
    }

    try
    {
        veterinaryRecords = await WebDataService.GetVeterinaryRecords(raceDate, course, 1);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"veterinary records: {exception.Message}");
    }

    try
    {
        exceptionalFactors = await WebDataService.GetExceptionalFactors(raceDate, course, 1);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"exceptional factors: {exception.Message}");
    }

    try
    {
        formLineReport = await WebDataService.GetFormLineReport(raceDate, course, 1);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"form line: {exception.Message}");
    }

    try
    {
        raceFixture = await WebDataService.GetRaceFixture(raceDate.Year, raceDate.Month);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"fixture: {exception.Message}");
    }

    try
    {
        barrierTrialMeeting = await WebDataService.GetBarrierTrialMeeting();
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"barrier trials: {exception.Message}");
    }

    try
    {
        jockeyFavouriteStats = await WebDataService.GetJockeyFavouriteStatistics("Current");
        trainerFavouriteStats = await WebDataService.GetTrainerFavouriteStatistics("Current");
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"favourite statistics: {exception.Message}");
    }

    try
    {
        latestHorseUpdates = await WebDataService.GetLatestHorseUpdates("List/dstr");
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"latest horse updates: {exception.Message}");
    }

    try
    {
        jockeyChallengeStats = await WebDataService.GetJockeyChallengeStatistics(raceDate);
        trainerChallengeStats = await WebDataService.GetTrainerChallengeStatistics(raceDate);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"challenge statistics: {exception.Message}");
    }

    try
    {
        declaredStarterVeterinaryRecords =
            await WebDataService.GetDeclaredStarterVeterinaryRecords(raceDate, course);
    }
    catch (HkjcNoInformationException exception)
    {
        missingData.Add($"declared starter veterinary records: {exception.Message}");
    }

    foreach (var card in cards)
    {
        try
        {
            raceOdds.Add(await WebDataService.GetRaceOdds(raceDate, course, card.raceNo));
        }
        catch (HkjcNoInformationException exception)
        {
            missingData.Add($"race {card.raceNo} odds: {exception.Message}");
        }
        catch (HttpRequestException exception)
        {
            missingData.Add($"race {card.raceNo} odds: {exception.Message}");
        }
    }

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

        try
        {
            raceReportFull = await WebDataService.GetRaceReportFull(raceDate, course);
        }
        catch (HkjcNoInformationException exception)
        {
            missingData.Add($"race report: {exception.Message}");
        }
    }

    var snapshot = new
    {
        capturedAt = DateTimeOffset.Now,
        raceDate,
        raceCourse = course,
        cards,
        raceResults,
        raceOdds,
        jockeyRanking,
        trainerRanking,
        drawStats,
        raceEntries,
        jockeyRideSchedule,
        trainerEntrySchedule,
        trackworkMeeting,
        veterinaryRecords,
        exceptionalFactors,
        formLineReport,
        raceReportFull,
        barrierTrialMeeting,
        raceFixture,
        jockeyFavouriteStats,
        trainerFavouriteStats,
        latestHorseUpdates,
        jockeyChallengeStats,
        trainerChallengeStats,
        declaredStarterVeterinaryRecords,
        missingData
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
    Console.WriteLine($"Race cards: {cards.Count}; results: {raceResults.Count}; odds: {raceOdds.Count}; jockeys: {jockeyRanking.Count}; trainers: {trainerRanking.Count}");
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
