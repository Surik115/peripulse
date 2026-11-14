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
        var cards = DeviceCard.FromSnapshots("Attack Shark R5 Ultra", snapshots, "Logitech G435 SE", new(BatteryStatus.Unknown));

        Assert.AreEqual(description, cards[0].Status);
        Assert.IsFalse(cards[0].HasCharge);
        Assert.AreEqual("—", cards[0].Charge);
    }

    [TestMethod]
    [DataRow(0, true)]
    [DataRow(19, true)]
    [DataRow(20, false)]
    [DataRow(100, false)]
    public void MouseChargeKeepsItsWarningThreshold(int percent, bool low)
    {
        var measurement = new BatteryMeasurement(percent, DateTimeOffset.UnixEpoch, BatteryAccuracy.Estimated);
        var cards = DeviceCard.FromSnapshots("Attack Shark R5 Ultra", new BatterySnapshot(BatteryStatus.Available, measurement),
            "Logitech G435 SE", new(BatteryStatus.Unknown));

        Assert.HasCount(3, cards);
        Assert.AreEqual($"{percent}%", cards[0].Charge);
        Assert.AreEqual(low ? ChargeTone.Warning : ChargeTone.Accent, cards[0].Tone);
        Assert.AreEqual("Logitech G435 SE", cards[1].Name);
        Assert.AreEqual("Нет данных", cards[1].Status);
        Assert.IsFalse(cards[1].HasCharge);
        Assert.AreEqual("AJAZZ AK832", cards[2].Name);
        Assert.AreEqual("Не поддерживается", cards[2].Status);
        Assert.IsFalse(cards[2].HasCharge);
    }

    [TestMethod]
    public void HeadsetEstimateShowsSampleTimeAndHidesCachedChargeWhenDisconnected()
    {
        var reading = new BatteryMeasurement(96, DateTimeOffset.UnixEpoch, BatteryAccuracy.Estimated);
        var mouse = new BatterySnapshot(BatteryStatus.Unknown);
        var connected = DeviceCard.FromSnapshots("Mouse", mouse, "Logitech G435 SE", new(BatteryStatus.Available, reading));
        Assert.AreEqual("≈96%", connected[1].Charge);
        Assert.AreEqual($"Замер в {reading.MeasuredAt.ToLocalTime():HH:mm}", connected[1].Status);

        var disconnected = DeviceCard.FromSnapshots("Mouse", mouse, "Logitech G435 SE", new(BatteryStatus.Disconnected, reading));
        Assert.AreEqual("Не подключено", disconnected[1].Status);
        Assert.AreEqual("—", disconnected[1].Charge);
    }
}
