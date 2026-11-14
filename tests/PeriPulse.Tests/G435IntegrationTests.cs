using PeriPulse.Desktop;
using PeriPulse.Devices.Logitech;

namespace PeriPulse.Tests;

[TestClass]
public sealed class G435IntegrationTests
{
    [TestMethod]
    [DataRow(3300, 0)]
    [DataRow(3700, 35)]
    [DataRow(4155, 96)]
    [DataRow(4300, 100)]
    public void ConvertsVoltageToAnEstimatedPercentage(int millivolts, int expected) =>
        Assert.AreEqual(expected, G435VoltageCurve.EstimatePercent(millivolts));

    [TestMethod]
    public void PollingModeDefaultsToManualAndPersistsBetweenInstances()
    {
        string path = Path.Combine(Path.GetTempPath(), $"peripulse-g435-{Guid.NewGuid():N}.txt");
        try
        {
            var settings = new HeadsetPollingSettings(path);
            Assert.IsFalse(settings.LoadAutomatic());
            Assert.IsTrue(settings.TrySave(automatic: true));
            Assert.IsTrue(new HeadsetPollingSettings(path).LoadAutomatic());
            Assert.IsTrue(settings.TrySave(automatic: false));
            Assert.IsFalse(new HeadsetPollingSettings(path).LoadAutomatic());
        }
        finally
        {
            File.Delete(path);
            File.Delete(path + ".tmp");
        }
    }
}
