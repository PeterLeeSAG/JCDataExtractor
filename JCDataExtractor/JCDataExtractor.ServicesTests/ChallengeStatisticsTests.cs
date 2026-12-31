using JCDataExtractor.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace JCDataExtractor.Services.Tests
{
    /// <summary>
    /// Offline unit tests: challenge statistics only exist for the current
    /// meeting, so a past date must fail loudly instead of returning current
    /// standings mislabelled as that meeting's. These throw before any
    /// network access.
    /// </summary>
    [TestClass()]
    public class ChallengeStatisticsTests
    {
        [TestMethod()]
        public async Task JockeyChallengeStatisticsRejectsPastDate()
        {
            await Assert.ThrowsExactlyAsync<HkjcNoInformationException>(
                () => WebDataService.GetJockeyChallengeStatistics(DateTime.Today.AddDays(-1)));
        }

        [TestMethod()]
        public async Task TrainerChallengeStatisticsRejectsPastDate()
        {
            await Assert.ThrowsExactlyAsync<HkjcNoInformationException>(
                () => WebDataService.GetTrainerChallengeStatistics(DateTime.Today.AddDays(-1)));
        }
    }
}
