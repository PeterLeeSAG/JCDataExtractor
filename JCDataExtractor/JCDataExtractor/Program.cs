using JCDataExtractor.Models;
using JCDataExtractor.Services;
using System.Globalization;
using System.Text.Json;

// Exit codes: 0 = complete snapshot, 2 = partial snapshot written
// (missingData non-empty), 1 = failure / no race cards, 64 = bad arguments.
Dictionary<string, string> options;
try
{
    options = ParseArguments(args);
}
catch (ArgumentException exception)
{
    Console.Error.WriteLine(exception.Message);
    PrintUsage();
    return 64;
}

if (options.ContainsKey("--help"))
{
    PrintUsage();
    return 0;
}

var raceDate = DateTime.Today;
if (options.TryGetValue("--date", out var dateValue))
{
    if (!DateTime.TryParseExact(dateValue,
            new[] { "yyyy-MM-dd", "yyyy/MM/dd" },
            CultureInfo.InvariantCulture, DateTimeStyles.None, out raceDate))
    {
        Console.Error.WriteLine(
            $"Invalid --date '{dateValue}': expected yyyy-MM-dd or yyyy/MM/dd.");
        PrintUsage();
        return 64;
    }
}

var course = options.TryGetValue("--course", out var courseValue)
    ? courseValue.Trim().ToUpperInvariant()
    : "HV";
if (course is not ("ST" or "HV"))
{
    Console.Error.WriteLine($"Invalid --course '{courseValue}': expected ST or HV.");
    PrintUsage();
    return 64;
}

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
    var missingData = new List<string>();
    var raceResults = new List<RaceResult>();
    var raceOdds = new List<RaceOdds>();
    var cards = new List<RaceCard>();
    var jockeyRanking = new List<JockeyRaceRow>();
    var trainerRanking = new List<TrainerRaceRow>();
    var drawStats = new List<DrawStats>();

    // Some datasets only exist for the current/upcoming meeting (current-season
    // rankings and favourite/challenge stats, next-meeting draw stats, latest
    // barrier trials and horse updates). Including them in a past meeting's
    // snapshot would mislabel current data as that meeting's, so skip and
    // record them instead.
    var isPastMeeting = raceDate.Date < DateTime.Today;
    if (isPastMeeting)
    {
        missingData.Add("current-only data (rankings, draw stats, favourite/challenge statistics, barrier trials, latest horse updates): not included for a past meeting");
    }

    // Every fetch uses the partial-snapshot pattern: one failure records a
    // missingData entry instead of aborting the whole run (review #30).
    async Task<T?> TryFetch<T>(string name, Func<Task<T>> fetch) where T : class
    {
        try
        {
            return await fetch();
        }
        catch (Exception exception) when (
            exception is HkjcNoInformationException || exception is HttpRequestException)
        {
            missingData.Add($"{name}: {exception.Message}");
            return null;
        }
    }

    cards = await TryFetch("race cards",
        () => WebDataService.GetRaceCardsForMeeting(raceDate, course)) ?? cards;

    if (!isPastMeeting)
    {
        jockeyRanking = await TryFetch("jockey ranking",
            () => WebDataService.GetJockeyRankingTable("Current")) ?? jockeyRanking;
        trainerRanking = await TryFetch("trainer ranking",
            () => WebDataService.GetTrainerRankingTable("Current")) ?? trainerRanking;
        drawStats = await TryFetch("draw stats",
            () => WebDataService.GetDrawStatsList()) ?? drawStats;
    }

    var raceEntries = await TryFetch("race entries",
        () => WebDataService.GetRaceEntryMeeting(raceDate, course));
    var jockeyRideSchedule = await TryFetch("jockey rides",
        () => WebDataService.GetJockeyRideSchedule(raceDate, course));
    var trainerEntrySchedule = await TryFetch("trainer entries",
        () => WebDataService.GetTrainerEntrySchedule(raceDate, course));
    var trackworkMeeting = await TryFetch("trackwork",
        () => WebDataService.GetTrackworkMeeting(raceDate, course, 1));
    var veterinaryRecords = await TryFetch("veterinary records",
        () => WebDataService.GetVeterinaryRecords(raceDate, course, 1));
    var exceptionalFactors = await TryFetch("exceptional factors",
        () => WebDataService.GetExceptionalFactors(raceDate, course, 1));
    var formLineReport = await TryFetch("form line",
        () => WebDataService.GetFormLineReport(raceDate, course, 1));
    var raceFixture = await TryFetch("fixture",
        () => WebDataService.GetRaceFixture(raceDate.Year, raceDate.Month));

    BarrierTrialMeeting? barrierTrialMeeting = null;
    List<FavouriteStatistics>? jockeyFavouriteStats = null;
    List<FavouriteStatistics>? trainerFavouriteStats = null;
    List<HorseLatestUpdate>? latestHorseUpdates = null;
    List<ChallengePersonStatistics>? jockeyChallengeStats = null;
    List<ChallengePersonStatistics>? trainerChallengeStats = null;
    if (!isPastMeeting)
    {
        barrierTrialMeeting = await TryFetch("barrier trials",
            () => WebDataService.GetBarrierTrialMeeting());
        // Paired fetches are separate so one failure cannot mask the other
        // dataset as missing while it is present, or vice versa (#30).
        jockeyFavouriteStats = await TryFetch("jockey favourite statistics",
            () => WebDataService.GetJockeyFavouriteStatistics("Current"));
        trainerFavouriteStats = await TryFetch("trainer favourite statistics",
            () => WebDataService.GetTrainerFavouriteStatistics("Current"));
        latestHorseUpdates = await TryFetch("latest horse updates",
            () => WebDataService.GetLatestHorseUpdates("List/dstr"));
        jockeyChallengeStats = await TryFetch("jockey challenge statistics",
            () => WebDataService.GetJockeyChallengeStatistics(raceDate));
        trainerChallengeStats = await TryFetch("trainer challenge statistics",
            () => WebDataService.GetTrainerChallengeStatistics(raceDate));
    }

    var declaredStarterVeterinaryRecords = await TryFetch(
        "declared starter veterinary records",
        () => WebDataService.GetDeclaredStarterVeterinaryRecords(raceDate, course));

    foreach (var card in cards)
    {
        var odds = await TryFetch($"race {card.raceNo} odds",
            () => WebDataService.GetRaceOdds(raceDate, course, card.raceNo));
        if (odds != null)
        {
            raceOdds.Add(odds);
        }
    }

    RaceReportFull? raceReportFull = null;
    if (raceDate.Date <= DateTime.Today)
    {
        foreach (var card in cards)
        {
            var result = await TryFetch($"race {card.raceNo} result",
                () => WebDataService.GetRaceResult(raceDate, course, card.raceNo));
            if (result != null)
            {
                raceResults.Add(result);
            }
        }

        raceReportFull = await TryFetch("race report",
            () => WebDataService.GetRaceReportFull(raceDate, course));
    }

    var snapshot = new
    {
        capturedAt = DateTimeOffset.Now,
        raceDate,
        raceCourse = course,
        isPastMeeting,
        currentOnlyDataIncluded = !isPastMeeting,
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
    if (missingData.Count > 0)
    {
        Console.Error.WriteLine($"Missing data ({missingData.Count}): {string.Join("; ", missingData)}");
    }

    if (cards.Count == 0)
    {
        return 1;
    }

    // A partial snapshot must not look like complete success to scripts.
    return missingData.Count > 0 ? 2 : 0;
}
catch (Exception exception) when (
    exception is HkjcNoInformationException ||
    exception is HttpRequestException)
{
    Console.Error.WriteLine($"HKJC scan failed: {exception.Message}");
    return 1;
}

static void PrintUsage()
{
    Console.Error.WriteLine(
        "Usage: JCDataExtractor [--date yyyy-MM-dd] [--course ST|HV] [--output path] [--help]");
    Console.Error.WriteLine(
        "Without --date, the next published race meeting is used. " +
        "Exit codes: 0 complete, 2 partial snapshot, 1 failure, 64 bad arguments.");
}

/// <summary>
/// Strict argument parsing (review #13): only known options, each requiring
/// a value (--option value or --option=value); unknown options, missing
/// values and stray positional arguments are errors, not silent shifts.
/// </summary>
static Dictionary<string, string> ParseArguments(string[] arguments)
{
    var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "--date", "--course", "--output"
    };
    var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (var i = 0; i < arguments.Length; i++)
    {
        var argument = arguments[i];
        if (argument is "--help" or "-h")
        {
            result["--help"] = "true";
            continue;
        }

        var equalsIndex = argument.IndexOf('=');
        var name = equalsIndex >= 0 ? argument[..equalsIndex] : argument;
        if (!known.Contains(name))
        {
            throw new ArgumentException($"Unknown option '{argument}'.");
        }

        string value;
        if (equalsIndex >= 0)
        {
            value = argument[(equalsIndex + 1)..];
        }
        else if (i + 1 < arguments.Length && !arguments[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            value = arguments[++i];
        }
        else
        {
            throw new ArgumentException($"Option '{name}' requires a value.");
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"Option '{name}' requires a non-empty value.");
        }

        if (!result.TryAdd(name, value))
        {
            throw new ArgumentException($"Option '{name}' was given more than once.");
        }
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
            catch (Exception exception) when (
                exception is HkjcNoInformationException || exception is HttpRequestException)
            {
                // Keep searching for the next published race card.
            }
        }
    }

    return null;
}
