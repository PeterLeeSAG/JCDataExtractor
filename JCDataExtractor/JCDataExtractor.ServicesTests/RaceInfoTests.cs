using JCDataExtractor.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace JCDataExtractor.Services.Tests
{
    /// <summary>Offline unit tests (no network), run by CI on every PR.</summary>
    [TestClass()]
    public class RaceInfoTests
    {
        [TestMethod()]
        public void RaceInfoParsesCurrentUrl()
        {
            var info = new RaceInfo(
                "https://racing.hkjc.com/zh-hk/local/information/localresults?racedate=2026/12/20&Racecourse=ST&RaceNo=11");

            Assert.AreEqual(new DateTime(2026, 12, 20), info.date);
            Assert.AreEqual("ST", info.course);
            Assert.AreEqual(11, info.raceNo);
        }

    }
}
