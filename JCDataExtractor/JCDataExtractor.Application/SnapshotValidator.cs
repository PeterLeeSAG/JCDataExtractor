namespace JCDataExtractor.Application
{
    public record QualityIssue(string Rule, string Severity, string Scope, string Detail);

    /// <summary>
    /// Data-quality rules over an imported snapshot. These make silent
    /// wrong/missing data visible in the UI instead of hiding in JSON.
    /// </summary>
    public static class SnapshotValidator
    {
        public static IReadOnlyList<QualityIssue> Validate(MeetingSnapshot snapshot)
        {
            var issues = new List<QualityIssue>();
            var meeting = $"{snapshot.RaceDate:yyyy-MM-dd} {snapshot.RaceCourse}";

            if (snapshot.Cards.Count == 0)
            {
                issues.Add(new QualityIssue(
                    "No race cards", snapshot.RaceResults.Count > 0 ? "Warning" : "Error", meeting,
                    snapshot.RaceResults.Count > 0
                        ? "Archived results imported without pre-race cards."
                        : "Import produced no race cards."));
            }

            foreach (var card in snapshot.Cards)
            {
                var scope = $"{meeting} R{card.raceNo}";
                var entries = card.RaceCardEntries ?? new();

                foreach (var entry in entries)
                {
                    if (string.IsNullOrWhiteSpace(entry.jockey))
                    {
                        issues.Add(new QualityIssue(
                            "Entry without jockey", "Warning", scope,
                            $"#{entry.horseNo} {entry.horseName} has no jockey."));
                    }

                    if (string.IsNullOrWhiteSpace(entry.trainer))
                    {
                        issues.Add(new QualityIssue(
                            "Entry without trainer", "Warning", scope,
                            $"#{entry.horseNo} {entry.horseName} has no trainer."));
                    }

                    if (entry.rating is "0" or "")
                    {
                        issues.Add(new QualityIssue(
                            "Rating missing/zero", "Error", scope,
                            $"#{entry.horseNo} {entry.horseName} rating is '{entry.rating}'."));
                    }

                    if (string.IsNullOrWhiteSpace(entry.horseId))
                    {
                        issues.Add(new QualityIssue(
                            "Entry without horse ID", "Warning", scope,
                            $"#{entry.horseNo} {entry.horseName} has no HKJC horse ID."));
                    }
                }

                var duplicates = entries
                    .Where(entry => !string.IsNullOrWhiteSpace(entry.horseId))
                    .GroupBy(entry => entry.horseId)
                    .Where(group => group.Count() > 1);
                foreach (var duplicate in duplicates)
                {
                    issues.Add(new QualityIssue(
                        "Duplicate entry", "Error", scope,
                        $"Horse ID {duplicate.Key} appears {duplicate.Count()} times."));
                }

                if (snapshot.RaceDate.Date < DateTime.Today &&
                    !snapshot.RaceResults.Any(result => result.raceNo == card.raceNo))
                {
                    issues.Add(new QualityIssue(
                        "Race without result", "Warning", scope,
                        "Past race has no imported result."));
                }
            }

            foreach (var result in snapshot.RaceResults)
            {
                var card = snapshot.Cards.FirstOrDefault(c => c.raceNo == result.raceNo);
                if (card == null)
                {
                    continue;
                }

                var entryIds = (card.RaceCardEntries ?? new())
                    .Concat(card.StandbyRaceCardEntries ?? new())
                    .Select(entry => entry.horseId)
                    .Where(id => !string.IsNullOrWhiteSpace(id))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var resultEntry in result.entries)
                {
                    if (!string.IsNullOrWhiteSpace(resultEntry.horseId) &&
                        entryIds.Count > 0 &&
                        !entryIds.Contains(resultEntry.horseId))
                    {
                        issues.Add(new QualityIssue(
                            "Result horse not in entries", "Error",
                            $"{meeting} R{result.raceNo}",
                            $"{resultEntry.horseName} ({resultEntry.horseId}) was not on the race card."));
                    }
                }
            }

            return issues;
        }
    }
}
