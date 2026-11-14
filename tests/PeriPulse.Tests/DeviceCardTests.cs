using PeriPulse.Desktop;
using PeriPulse.Devices;

namespace PeriPulse.Tests;

[TestClass]
public sealed class DeviceCardTests
{
    [TestMethod]
    [DataRow((int)BatteryStatus.Disconnected, "Устройство недоступно")]
    [DataRow((int)BatteryStatus.Unknown, "Нет данных")]
    [DataRow((int)BatteryStatus.Error, "Ошибка чтения")]
    public void OnlyCurrentMeasurementsAppearOnCards(int status, string description)
    {
        var last = new BatteryMeasurement(89, DateTimeOffset.UnixEpoch, BatteryAccuracy.Estimated);
        var snapshots = new BatterySnapshot((BatteryStatus)status, last);
        var cards = DeviceCard.FromSnapshot("Attack Shark R5 Ultra", snapshots);

        Assert.AreEqual(description, cards[0].Status);
        Assert.IsFalse(cards[0].HasCharge);
        Assert.AreEqual("—", cards[0].Charge);
    }

    [TestMethod]
    [DataRow(0, true)]
    [DataRow(19, true)]
    [DataRow(20, false)]
    [DataRow(100, false)]
    public void MeasuredChargeUsesTheWarningThresholdAndFutureDevicesHaveNoValues(int percent, bool low)
    {
        var measurement = new BatteryMeasurement(percent, DateTimeOffset.UnixEpoch, BatteryAccuracy.Estimated);
        var cards = DeviceCard.FromSnapshot("Attack Shark R5 Ultra", new BatterySnapshot(BatteryStatus.Available, measurement));

        Assert.HasCount(3, cards);
        Assert.AreEqual($"{percent}%", cards[0].Charge);
        Assert.AreEqual(low ? ChargeTone.Warning : ChargeTone.Accent, cards[0].Tone);
        Assert.AreEqual("Logitech G435", cards[1].Name);
        Assert.AreEqual("AJAZZ AK832", cards[2].Name);
        foreach (var future in cards.Skip(1))
        {
            Assert.AreEqual("Не поддерживается", future.Status);
            Assert.IsFalse(future.HasCharge);
        }
    }
}
