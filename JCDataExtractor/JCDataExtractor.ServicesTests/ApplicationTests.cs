using JCDataExtractor.Application;
using JCDataExtractor.Models;
using JCDataExtractor.Services;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace JCDataExtractor.Services.Tests
{
    /// <summary>Offline tests for the Phase 1 UI foundation (store + validator).</summary>
    [TestClass()]
    public class ApplicationTests
    {
        private static MeetingSnapshot SampleSnapshot() => new()
        {
            CapturedAt = new DateTimeOffset(2026, 12, 31, 9, 15, 0, TimeSpan.FromHours(8)),
            RaceDate = new DateTime(2026, 12, 31),
            RaceCourse = "HV",
            Cards = new List<RaceCard>
            {
                new()
                {
                    raceNo = 5,
                    raceName = "Test Handicap",
                    RaceCardEntries = new List<RaceCardEntry>
                    {
                        new() { horseNo = 1, horseName = "ALPHA", horseId = "H1",
                                jockey = "Z Purton", trainer = "A S Cruz", rating = "82" },
                        new() { horseNo = 2, horseName = "BETA", horseId = "H2",
                                jockey = "", trainer = "D J Hall", rating = "0" }
                    }
                }
            },
            MissingData = new List<string> { "race 9 odds: not published" }
        };

        [TestMethod()]
        public async Task JsonSnapshotStoreRoundTrips()
        {
            var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonSnapshotStore(directory);
                var id = await store.SaveAsync(SampleSnapshot());

                var runs = await store.ListAsync();
                Assert.AreEqual(1, runs.Count);
                Assert.AreEqual("Partial", runs[0].Status);
                Assert.AreEqual(2, runs[0].EntryCount);

                var loaded = await store.LoadAsync(id);
                Assert.IsNotNull(loaded);
                Assert.AreEqual("ALPHA", loaded.Cards[0].RaceCardEntries[0].horseName);
                Assert.AreEqual(1, loaded.MissingData.Count);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [TestMethod()]
        public async Task JsonSnapshotStoreRejectsPathLikeIds()
        {
            var store = new JsonSnapshotStore(Path.GetTempPath());
            Assert.IsNull(await store.LoadAsync("../secret"));
            Assert.IsNull(await store.LoadAsync("a/b"));
        }

        [TestMethod()]
        public void ValidatorFlagsMissingJockeyAndZeroRating()
        {
            var issues = SnapshotValidator.Validate(SampleSnapshot());
            Assert.IsTrue(issues.Any(i => i.Rule == "Entry without jockey"));
            Assert.IsTrue(issues.Any(i => i.Rule == "Rating missing/zero"));
            Assert.IsFalse(issues.Any(i => i.Rule == "Duplicate entry"));
        }

        [TestMethod()]
        public void ImportOptionsDefaultStopperIs500Ms()
        {
            Assert.AreEqual(TimeSpan.FromMilliseconds(500), ImportOptions.Default.BatchDelay);
        }

        [TestMethod()]
        public async Task ImportRejectsNegativeBatchDelay()
        {
            var service = new MeetingImportService();
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                service.ImportAsync(DateTime.Today, "HV",
                    options: new ImportOptions { BatchDelay = TimeSpan.FromMilliseconds(-1) }));
        }

        [TestMethod()]
        public async Task EntityIndexAggregatesImportedSnapshots()
        {
            var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonSnapshotStore(directory);
                var snapshot = SampleSnapshot();
                snapshot.RaceResults.Add(new RaceResult
                {
                    raceNo = 5,
                    entries = new List<RaceResultEntry>
                    {
                        new() { placing = 1, horseId = "H1", jockeyId = "PZ", trainerId = "CAS" }
                    }
                });
                snapshot.Cards[0].RaceCardEntries[0].jockeyId = "PZ";
                snapshot.Cards[0].RaceCardEntries[0].trainerId = "CAS";
                await store.SaveAsync(snapshot);

                var index = new EntityIndex(store);
                var horses = await index.HorsesAsync();
                Assert.AreEqual(2, horses.Count);
                Assert.AreEqual(1, horses.Single(h => h.Id == "H1").Wins);

                var appearances = await index.HorseAppearancesAsync("H1");
                Assert.AreEqual(1, appearances.Count);
                Assert.AreEqual(1, appearances[0].Placing);

                var jockeys = await index.JockeysAsync();
                Assert.AreEqual(1, jockeys.Single(j => j.Id == "PZ").Wins);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [TestMethod()]
        public void SnapshotStatusReflectsMissingData()
        {
            var snapshot = SampleSnapshot();
            Assert.AreEqual("Partial", snapshot.Status);
            snapshot.MissingData.Clear();
            Assert.AreEqual("Complete", snapshot.Status);
            snapshot.Cards.Clear();
            Assert.AreEqual("Failed", snapshot.Status);
        }

        [TestMethod]
        public void TrainerHistoryKeepsEveryHorseAndUpdatesTheSameRaceRegardlessOfUrlFormatting()
        {
            const string firstUrl = "https://racing.hkjc.com/en-us/local/information/localresults?RaceDate=2025/01/05&Racecourse=ST&RaceNo=1";
            const string reorderedUrl = "https://racing.hkjc.com/zh-hk/local/information/localresults?raceno=1&racecourse=ST&racedate=2025-01-05";
            var profile = new TrainerProfileData(null, null, new[]
            {
                new RunnerRecord { raceURL = firstUrl, horse = "ALPHA", placing = "1" },
                new RunnerRecord { raceURL = firstUrl, horse = "BETA", placing = "3" },
                new RunnerRecord { raceURL = reorderedUrl, horse = " alpha ", placing = "2" }
            }, Array.Empty<string>());
            var rows = ProfileHistoryRecords.Create(profile);
            Assert.AreEqual(2, rows.Count);
            Assert.IsTrue(rows.Any(row => JsonSerializer.Deserialize<RunnerRecord>(
                row.Json, JsonSnapshotStore.JsonOptions)!.placing == "2"));
            Assert.AreNotEqual(WebDataService.RunnerHistoryKey(profile.RunnerRecords[0]),
                WebDataService.RunnerHistoryKey(profile.RunnerRecords[1]));
        }

        [TestMethod]
        public void HistoryKeysIncludeRaceDateRatherThanRepeatingSeasonRaceIndex()
        {
            var profile = new JockeyProfileData(null, null, new[]
            {
                new RidingRecord
                {
                    index = 1, horse = "ALPHA",
                    raceURL = "https://racing.hkjc.com/localresults?RaceDate=2025/01/05&Racecourse=ST&RaceNo=1"
                },
                new RidingRecord
                {
                    index = 1, horse = "ALPHA",
                    raceURL = "https://racing.hkjc.com/localresults?RaceDate=2026/01/05&Racecourse=ST&RaceNo=1"
                }
            }, Array.Empty<string>());
            Assert.AreEqual(2, ProfileHistoryRecords.Create(profile).Count);
            Assert.Throws<InvalidDataException>(() => ProfileHistoryRecords.Create(profile with
            {
                RidingRecords = new[] { new RidingRecord { index = 1, horse = "ALPHA" } }
            }));
        }

        [TestMethod]
        public void ResultValidationAcceptsAPromotedStandbyButRejectsAnUnrelatedHorse()
        {
            var snapshot = SampleSnapshot();
            snapshot.Cards[0].StandbyRaceCardEntries.Add(new RaceCardEntry { horseId = "H3" });
            snapshot.RaceResults.Add(new RaceResult
            {
                raceNo = 5,
                entries = new()
                {
                    new() { horseId = "H3", horseNo = 3 },
                    new() { horseId = "WRONG_MEETING", horseNo = 4 }
                }
            });
            var issue = SnapshotValidator.Validate(snapshot).Single(item => item.Rule == "Result horse not in entries");
            StringAssert.Contains(issue.Detail, "WRONG_MEETING");
        }
    }
}
