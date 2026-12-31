using JCDataExtractor.Application;
using JCDataExtractor.Models;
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
        public async Task AnalysisComputesDrawFavouriteAndRatingMovement()
        {
            var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            try
            {
                var store = new JsonSnapshotStore(directory);
                foreach (var (date, rating) in new[]
                         { (new DateTime(2026, 12, 24), "80"), (new DateTime(2026, 12, 31), "84") })
                {
                    var snapshot = SampleSnapshot();
                    snapshot.RaceDate = date;
                    snapshot.CapturedAt = new DateTimeOffset(date.AddHours(9), TimeSpan.FromHours(8));
                    snapshot.Cards[0].distance = "1650";
                    snapshot.Cards[0].RaceCardEntries[0].draw = "1";
                    snapshot.Cards[0].RaceCardEntries[0].rating = rating;
                    snapshot.Cards[0].RaceCardEntries[1].draw = "2";
                    snapshot.RaceResults.Add(new RaceResult
                    {
                        raceNo = 5,
                        distance = "1650",
                        entries = new List<RaceResultEntry>
                        {
                            new() { placing = 1, horseId = "H1", horseName = "ALPHA",
                                    jockey = "Z Purton", trainer = "A S Cruz", draw = 1, winOdds = 2.5 },
                            new() { placing = 2, horseId = "H2", horseName = "BETA",
                                    jockey = "H Bowman", trainer = "D J Hall", draw = 2, winOdds = 5.0 }
                        }
                    });
                    await store.SaveAsync(snapshot);
                }

                var analysis = new AnalysisService(store);
                var draw = await analysis.DrawBiasAsync(new AnalysisFilter());
                Assert.AreEqual(100.0, draw.Single(r => r.Draw == 1).WinPercent);
                Assert.AreEqual(150.0, draw.Single(r => r.Draw == 1).RoiPercent);

                var favourite = await analysis.FavouritePerformanceAsync(new AnalysisFilter());
                Assert.AreEqual(2, favourite[0].Races);
                Assert.AreEqual(100.0, favourite[0].WinPercent);

                var movement = await analysis.RatingMovementAsync();
                Assert.AreEqual(4, movement.Single(r => r.HorseId == "H1").Change);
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
        public void ScheduleCalculatorPicksNextDailyRun()
        {
            var now = new DateTimeOffset(2026, 12, 31, 8, 0, 0, TimeSpan.FromHours(8));
            var options = new ScheduledImportOptions();
            var next = ScheduleCalculator.NextRun(now, options);
            Assert.AreEqual("results-refresh", next.Kind);
            Assert.AreEqual(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.FromHours(8)), next.At);

            var afterMidnight = new DateTimeOffset(2027, 1, 1, 0, 30, 0, TimeSpan.FromHours(8));
            next = ScheduleCalculator.NextRun(afterMidnight, options);
            Assert.AreEqual("next-meeting", next.Kind);
            Assert.AreEqual(new DateTimeOffset(2027, 1, 1, 7, 0, 0, TimeSpan.FromHours(8)), next.At);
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
    }
}
