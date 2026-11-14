using PeriPulse.Devices;
using PeriPulse.Monitoring;

namespace PeriPulse.Tests;

[TestClass]
public sealed class BatteryReadResultTests
{
    [TestMethod]
    [DataRow(0)]
    [DataRow(88)]
    [DataRow(100)]
    public void ValidResponseProducesMeasurementWithTimestamp(int percent)
    {
        var measuredAt = DateTimeOffset.UnixEpoch.AddSeconds(12);
        string json = new BatteryReadResult(BatteryStatus.Available, percent).ToJson();
        var result = BatteryReadResult.FromJson(json, measuredAt);
        Assert.AreEqual(new BatteryMeasurement(percent, measuredAt, BatteryAccuracy.Estimated), result.CurrentMeasurement);
    }

    [TestMethod]
    [DataRow((int)BatteryStatus.Disconnected)]
    [DataRow((int)BatteryStatus.Unknown)]
    [DataRow((int)BatteryStatus.Error)]
    public void FailureResponsePreservesStatusWithoutCurrentPercent(int status)
    {
        string json = new BatteryReadResult((BatteryStatus)status, Detail: "Unavailable").ToJson();
        var snapshot = BatteryReadResult.FromJson(json, DateTimeOffset.UnixEpoch);
        Assert.AreEqual((BatteryStatus)status, snapshot.Status);
        Assert.AreEqual("Unavailable", snapshot.Detail);
        Assert.IsNull(snapshot.CurrentMeasurement);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("{}")]
    [DataRow("{\"Status\":99}")]
    [DataRow("{\"Status\":2}")]
    [DataRow("{\"Status\":2,\"Percent\":101}")]
    [DataRow("{\"Status\":1,\"Percent\":89}")]
    public void InvalidPayloadNeverShowsAPercent(string json)
    {
        var snapshot = BatteryReadResult.FromJson(json, DateTimeOffset.UnixEpoch);
        Assert.AreEqual(BatteryStatus.Error, snapshot.Status);
        Assert.IsNull(snapshot.CurrentMeasurement);
    }
}
