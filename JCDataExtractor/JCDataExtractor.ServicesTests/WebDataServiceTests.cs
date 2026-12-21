using JCDataExtractor.Services;
using JCDataExtractor.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Polly;
using Newtonsoft.Json;
using System.Net.Sockets;

namespace JCDataExtractor.Services.Tests
{
    [TestClass()]
    public class WebDataServiceTests
    {
        [TestMethod()]
        public async Task GetRaceCardTest()
        {
            var polly = Policy
              .Handle<Exception>()
              .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () =>
                await WebDataService.GetRunnerRecordsByRace("https://bet.hkjc.com/en/racing/wp/2026-12-23/HV/1"));
            //SHOW json here:
            //Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));
            Assert.AreEqual(true, (results.Count != 0 ? true : false));
        }

        [TestMethod()]
        public async Task GetRaceCardEntriesTest()
        {
            var polly = Policy
              .Handle<Exception>()
              .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () => await WebDataService.GetRaceCardEntries(DateTime.Parse("2026/12/23"), "HV", 1));
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));
            Assert.AreEqual(true, (results.Count != 0 ? true : false));
        }

        [TestMethod()]
        public async Task GetRaceCardsForMeetingTest()
        {
            var polly = Policy
              .Handle<Exception>()
              .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () =>
                await WebDataService.GetRaceCardsForMeeting(DateTime.Parse("2026/12/23"), "HV"));

            Assert.IsTrue(results.Count >= 9);
        }

        [TestMethod()]
        public async Task GetRaceResultTest()
        {
            var polly = Policy
              .Handle<Exception>()
              .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var result = await polly.ExecuteAsync(async () =>
                await WebDataService.GetRaceResult(DateTime.Parse("2026/12/20"), "ST", 11));

            Assert.IsTrue(result.entries.Count == 14);
        }

        [TestMethod()]
        public void RaceInfoParsesCurrentUrl()
        {
            var info = new RaceInfo(
                "https://racing.hkjc.com/zh-hk/local/information/localresults?racedate=2026/12/20&Racecourse=ST&RaceNo=11");

            Assert.AreEqual(new DateTime(2026, 12, 20), info.date);
            Assert.AreEqual("ST", info.course);
            Assert.AreEqual(11, info.raceNo);
        }

        [TestMethod()]
        public async Task GetRaceEntryMeetingTest()
        {
            var result = await WebDataService.GetRaceEntryMeeting(
                DateTime.Parse("2026/12/23"), "HV");

            Assert.IsTrue(result.trainerRows.Count > 0);
            Assert.IsTrue(result.trainerRows.Any(row => row.horses.Count > 0));
        }

        [TestMethod()]
        public async Task GetJockeyRideScheduleTest()
        {
            var result = await WebDataService.GetJockeyRideSchedule(
                DateTime.Parse("2026/12/23"), "HV");

            Assert.IsTrue(result.jockeyRows.Count > 0);
            Assert.IsTrue(result.jockeyRows.Any(row => row.rides.Count > 0));
        }

        [TestMethod()]
        public async Task GetTrainerEntryScheduleTest()
        {
            var result = await WebDataService.GetTrainerEntrySchedule(
                DateTime.Parse("2026/12/23"), "HV");

            Assert.IsTrue(result.trainerRows.Count > 0);
            Assert.IsTrue(result.trainerRows.Any(row => row.entries.Count > 0));
        }

        [TestMethod()]
        public async Task GetRaceReportFullTest()
        {
            var result = await WebDataService.GetRaceReportFull(
                DateTime.Parse("2026/12/20"), "ST");

            Assert.IsTrue(result.raceIncidents.Count > 0);
            Assert.IsTrue(result.raceIncidents.Any(race => race.incidents.Count > 0));
        }

        [TestMethod()]
        public async Task GetExceptionalFactorsTest()
        {
            var result = await WebDataService.GetExceptionalFactors(
                DateTime.Parse("2026/12/23"), "HV", 1);

            Assert.IsTrue(result.Count > 0);
        }

        [TestMethod()]
        public async Task GetFormLineReportTest()
        {
            var result = await WebDataService.GetFormLineReport(
                DateTime.Parse("2026/12/23"), "HV", 1);

            Assert.IsTrue(result.races.Count > 0);
            Assert.IsTrue(result.races.Any(race => race.entries.Count > 0));
        }

        [TestMethod()]
        public async Task GetTrackworkMeetingTest()
        {
            var result = await WebDataService.GetTrackworkMeeting(
                DateTime.Parse("2026/12/23"), "HV", 1);

            Assert.IsTrue(result.horses.Count > 0);
        }

        [TestMethod()]
        public async Task GetVeterinaryRecordsTest()
        {
            var result = await WebDataService.GetVeterinaryRecords(
                DateTime.Parse("2026/12/23"), "HV", 1);

            Assert.IsTrue(result.Count > 0);
        }

        [TestMethod()]
        public async Task GetBarrierTrialMeetingTest()
        {
            var result = await WebDataService.GetBarrierTrialMeeting(
                DateTime.Parse("2026/12/21"));

            Assert.IsTrue(result.batches.Count > 0);
            Assert.IsTrue(result.batches.Any(batch => batch.entries.Count > 0));
        }

        [TestMethod()]
        public async Task GetJockeyProfileAndStatsTest()
        {
            var profile = await WebDataService.GetJockeyProfile("PZ", "Current");
            var stats = await WebDataService.GetJockeyWinStatistics("PZ", "Current");

            Assert.IsTrue(!string.IsNullOrWhiteSpace(profile.jockeyName) ||
                          profile.age > 0);
            Assert.IsTrue(stats.totalRides > 0);
        }

        [TestMethod()]
        public async Task GetTrainerProfileAndStatsTest()
        {
            var profile = await WebDataService.GetTrainerProfile("FC", "Current");
            var stats = await WebDataService.GetTrainerWinStatistics("FC", "Current");

            Assert.IsTrue(!string.IsNullOrWhiteSpace(profile.trainerName));
            Assert.IsTrue(stats.totalRunners > 0);
        }

        [TestMethod()]
        public async Task GetHorseAnalysisRecordsTest()
        {
            var performance = await WebDataService.GetHorsePerformanceRecords("HK_2022_H447");
            var trackwork = await WebDataService.GetHorseTrackworkRecords("HK_2022_H447");
            var movement = await WebDataService.GetHorseMovementRecords("HK_2022_H447");
            var ratings = await WebDataService.GetHorseRatingRecords("HK_2022_H447");

            Assert.IsTrue(performance.Count > 0);
            Assert.IsTrue(trackwork.Count > 0);
            Assert.IsTrue(movement.Count > 0);
            Assert.IsTrue(ratings.Count > 0);
        }

        [TestMethod()]
        public async Task GetRaceFixtureTest()
        {
            var result = await WebDataService.GetRaceFixture(2026, 12);

            Assert.IsTrue(result.days.Count > 0);
        }

        [TestMethod()]
        public async Task GetFavouriteStatisticsTest()
        {
            var jockeyStats = await WebDataService.GetJockeyFavouriteStatistics("Current");
            var trainerStats = await WebDataService.GetTrainerFavouriteStatistics("Current");

            Assert.IsTrue(jockeyStats.Count > 0);
            Assert.IsTrue(trainerStats.Count > 0);
        }

        [TestMethod()]
        public async Task GetLatestHorseUpdatesTest()
        {
            var result = await WebDataService.GetLatestHorseUpdates("List/dstr");

            Assert.IsTrue(result.Count > 0);
        }

        [TestMethod()]
        public async Task GetChallengeStatisticsTest()
        {
            var jockeyStats = await WebDataService.GetJockeyChallengeStatistics();
            var trainerStats = await WebDataService.GetTrainerChallengeStatistics();

            Assert.IsTrue(jockeyStats.Count > 0);
            Assert.IsTrue(trainerStats.Count > 0);
        }

        [TestMethod()]
        public async Task GetDeclaredStarterVeterinaryRecordsTest()
        {
            var result = await WebDataService.GetDeclaredStarterVeterinaryRecords(
                DateTime.Parse("2026/12/23"), "HV");

            Assert.IsTrue(result.Count > 0);
        }

        [TestMethod()]
        public async Task GetDrawStatsListTest()
        {
            var polly = Policy
              .Handle<Exception>()
              .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () => await WebDataService.GetDrawStatsList());
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));
            Assert.AreEqual(true, (results.Count != 0 ? true : false));
        }

        [TestMethod()]
        public async Task GetRidingRecordsTest()
        {
            var polly = Policy
            .Handle<Exception>()
            .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () => await WebDataService.GetRidingRecords("PZ", "Current"));
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));
            Assert.AreEqual(true, (results.Item1.Count != 0 ? true : false));
        }

        [TestMethod()]
        public async Task GetJockeyRankingTableTest()
        {
            var seasonType = "Current";
            var polly = Policy
           .Handle<Exception>()
           .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () => await WebDataService.GetJockeyRankingTable(seasonType));
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));

            seasonType = "Previous";
            results = await polly.ExecuteAsync(async () => await WebDataService.GetJockeyRankingTable(seasonType));
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));

            Assert.AreEqual(true, results.Count != 0 ? true : false);
        }

        [TestMethod()]
        public async Task GetMultipleJockeyTest()
        {
            var seasonType = "Current";
            var JockeyList = new List<Jockey>();

            var polly = Policy
           .Handle<Exception>()
           .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var jockeyRanks = await polly.ExecuteAsync(async () => await WebDataService.GetJockeyRankingTable(seasonType));

            //foreach (var jRank in jockeyRanks)
            for (int i = 0; i < 10; i++) //test only top 10 here
            {
                var jRank = jockeyRanks[i];
                var jockey = new Jockey();
                jockey.id = jRank.jockeyId;
                jockey.name = jRank.jockeyName;

                var fullRidingRecords = new List<RidingRecord>();

                //Check if jockey has ride before
                if (jRank.totalRide != 0)
                {
                    var ridingResults = await polly.ExecuteAsync(async () => await WebDataService.GetFullRidingRecords(jRank.jockeyId, seasonType));
                    fullRidingRecords.AddRange(ridingResults);
                }

                //Map ranking to yearly race stats
                var jStats = new JockeyRaceStats();
                jStats.year = (seasonType == "Current" ? DateTime.Now.Year : DateTime.Now.Year - 1);
                jStats.count1st = jRank.count1st;
                jStats.count2nd = jRank.count2nd;
                jStats.count3rd = jRank.count3rd;
                jStats.count4th = jRank.count4th;
                jStats.count5th = jRank.count5th;
                jStats.totalRide = jRank.totalRide;
                jStats.stakesWon = jRank.stakesWon;

                jockey.JockeyRaceStatsList = new List<JockeyRaceStats>();
                jockey.JockeyRaceStatsList.Add(jStats);
                jockey.RidingRecords = fullRidingRecords;

                JockeyList.Add(jockey);
                //SHOW json here:
                Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(jockey)));
            }

            Assert.AreEqual(true, JockeyList.Count != 0 ? true : false);
        }

        [TestMethod()]
        public async Task GetRunnerRecordsTest()
        {
            var polly = Policy
            .Handle<Exception>()
            .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () => await WebDataService.GetRunnerRecords("CAS", "Current"));
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));
            Assert.AreEqual(true, (results.Item1.Count != 0 ? true : false));
        }

        [TestMethod()]
        public async Task GetTrainerRankingTableTest()
        {
            var seasonType = "Current";
            var polly = Policy
           .Handle<Exception>()
           .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () => await WebDataService.GetTrainerRankingTable(seasonType));
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));
            Assert.AreEqual(true, results.Count != 0 ? true : false);
        }

        [TestMethod()]
        public async Task GetMultipleTrainerTest()
        {
            var seasonType = "Current";
            var trainerList = new List<Trainer>();

            var polly = Policy
           .Handle<Exception>()
           .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var trainerRanks = await polly.ExecuteAsync(async () => await WebDataService.GetTrainerRankingTable(seasonType));

            if (trainerRanks != null && trainerRanks.Count >= 3)
            {
                //foreach (var jRank in jockeyRanks)
                for (int i = 0; i < 10; i++) //test only top 10 here
                {
                    var tRank = trainerRanks[i];
                    var trainer = new Trainer();
                    trainer.id = tRank.trainerId;
                    trainer.name = tRank.trainerName;

                    var fullRunnerRecords = new List<RunnerRecord>();

                    //Check if jockey has ride before
                    if (tRank.totalRun != 0)
                    {
                        var ridingResults = await polly.ExecuteAsync(async () => await WebDataService.GetFullRunnerRecords(tRank.trainerId, seasonType));
                        fullRunnerRecords.AddRange(ridingResults);
                    }

                    //Map ranking to yearly race stats
                    var tStats = new TrainerRaceStats();
                    tStats.year = (seasonType == "Current" ? DateTime.Now.Year : DateTime.Now.Year - 1);
                    tStats.count1st = tRank.count1st;
                    tStats.count2nd = tRank.count2nd;
                    tStats.count3rd = tRank.count3rd;
                    tStats.count4th = tRank.count4th;
                    tStats.count5th = tRank.count5th;
                    tStats.totalRun = tRank.totalRun;
                    tStats.stakesWon = tRank.stakesWon;

                    trainer.TrainerRaceStatsList = new List<TrainerRaceStats>();
                    trainer.TrainerRaceStatsList.Add(tStats);
                    trainer.RunnerRecords = fullRunnerRecords;

                    trainerList.Add(trainer);
                    //SHOW json here:
                    Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(trainer)));
                }
            }

            Assert.AreEqual(true, trainerList.Count != 0 ? true : false);
        }

        [TestMethod()]
        public async Task GetHorseIDNameListTest()
        {
            var wordCount = 2;
            var polly = Policy
               .Handle<Exception>()
               .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var results = await polly.ExecuteAsync(async () => await WebDataService.GetHorseIDNameList(wordCount));
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(results)));
            Assert.AreEqual(true, results.Count != 0 ? true : false);
        }

        [TestMethod()]
        public async Task GetHorseRecordTest()
        {
            var horseID = "HK_2022_H447";
            var polly = Policy
               .Handle<Exception>()
               .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            var result = await polly.ExecuteAsync(async () => await WebDataService.GetHorseRecord(horseID));
            //SHOW json here:
            Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(result)));
            Assert.AreEqual(true, result != null ? true : false);
        }

        [TestMethod()]
        public async Task GetMultipleHorseRecordsTest()
        {
            var horses = new List<Horse>();
            var polly = Policy
               .Handle<Exception>()
               .RetryAsync(5, (exception, retryCount, context) => Console.WriteLine($"try: {retryCount}, Exception: {exception.Message}"));

            int[] wordCounts = { 2, 3, 4 };

            foreach (var wordCount in wordCounts)
            {
                var horseList = await polly.ExecuteAsync(async () => await WebDataService.GetHorseIDNameList(wordCount));
                var count = 0;

                foreach (var horse in horseList)
                {
                    if (count >= 10)
                    {
                        break;
                    }

                    Console.WriteLine("Testing: " + horse.id);
                    var horseResult = await polly.ExecuteAsync(async () => await WebDataService.GetHorseRecord(horse.id));
                    if (horseResult.Item2)
                    {
                        var horseData = horseResult.Item1;
                        horseData.name = horse.name;
                        horseData.id = horse.id;

                        horses.Add(horseData);
                        //SHOW json here:
                        Console.WriteLine(String.Format("DATA: {0}", JsonConvert.SerializeObject(horseResult.Item1)));
                    }
                    count++;
                }
            }

            Assert.AreEqual(true, horses != null && horses.Count != 0 ? true : false);
        }
    }
}