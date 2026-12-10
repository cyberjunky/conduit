using Conduit.Core.Storage;

namespace Conduit.Core.Tests;

[TestClass]
public sealed class DonatePromptTests
{
    private const double Day = 86400;

    [TestMethod]
    public void AsksAfterTwoWeeksThenBacksOff()
    {
        string dir = Path.Combine(Path.GetTempPath(), "conduit-donate-" + Guid.NewGuid().ToString("N"));
        try
        {
            var prompt = new DonatePrompt(Path.Combine(dir, "donate.json"));
            double t0 = 1_000_000;
            Assert.IsFalse(prompt.ShouldShow(t0));               // first start only sets the clock
            Assert.IsFalse(prompt.ShouldShow(t0 + 13 * Day));
            Assert.IsTrue(prompt.ShouldShow(t0 + 14 * Day));

            double t1 = t0 + 14 * Day;
            prompt.Answer(DonateAnswer.Later, t1);
            Assert.IsFalse(prompt.ShouldShow(t1 + 29 * Day));
            Assert.IsTrue(prompt.ShouldShow(t1 + 30 * Day));

            double t2 = t1 + 30 * Day;
            prompt.Answer(DonateAnswer.Later, t2);
            Assert.IsFalse(prompt.ShouldShow(t2 + 59 * Day));
            Assert.IsTrue(prompt.ShouldShow(t2 + 60 * Day));

            prompt.Answer(DonateAnswer.Never, t2 + 60 * Day);
            Assert.IsFalse(prompt.ShouldShow(t2 + 1000 * Day));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
