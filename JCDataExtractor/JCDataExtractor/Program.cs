using JCDataExtractor.Application;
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

// Stopper (pause) after each dataset batch fetched from the HKJC website.
var batchDelayMs = 500;
if (options.TryGetValue("--delay-ms", out var delayValue) &&
    (!int.TryParse(delayValue, out batchDelayMs) || batchDelayMs < 0))
{
    Console.Error.WriteLine($"Invalid --delay-ms '{delayValue}': expected a non-negative integer.");
    PrintUsage();
    return 64;
}

var importOptions = new ImportOptions
{
    BatchDelay = TimeSpan.FromMilliseconds(batchDelayMs)
};
var importService = new MeetingImportService();
if (!options.ContainsKey("--date"))
{
    var found = await importService.FindNextRaceMeetingAsync(raceDate, course, importOptions);
    if (found != null)
    {
        raceDate = found.Value.Date;
        course = found.Value.Course;
    }
}

try
{
    var snapshot = await importService.ImportAsync(raceDate, course, options: importOptions);

    var outputPath = options.TryGetValue("--output", out var explicitOutput)
        ? explicitOutput
        : Path.Combine(
            Environment.CurrentDirectory,
            $"hkjc-{raceDate:yyyyMMdd}-{course}.json");

    var json = JsonSerializer.Serialize(snapshot, JsonSnapshotStore.JsonOptions);
    await File.WriteAllTextAsync(outputPath, json);

    Console.WriteLine($"Saved HKJC racing data to {outputPath}");
    Console.WriteLine($"Race cards: {snapshot.Cards.Count}; results: {snapshot.RaceResults.Count}; odds: {snapshot.RaceOdds.Count}; jockeys: {snapshot.JockeyRanking.Count}; trainers: {snapshot.TrainerRanking.Count}");
    if (snapshot.MissingData.Count > 0)
    {
        Console.Error.WriteLine($"Missing data ({snapshot.MissingData.Count}): {string.Join("; ", snapshot.MissingData)}");
    }

    if (snapshot.Cards.Count == 0)
    {
        return 1;
    }

    // A partial snapshot must not look like complete success to scripts.
    return snapshot.MissingData.Count > 0 ? 2 : 0;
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
        "Usage: JCDataExtractor [--date yyyy-MM-dd] [--course ST|HV] [--output path] [--delay-ms 500] [--help]");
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
        "--date", "--course", "--output", "--delay-ms"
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
