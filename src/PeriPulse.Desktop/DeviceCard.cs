using System.Collections.Generic;
using PeriPulse.Devices;
using PeriPulse.Monitoring;

namespace PeriPulse.Desktop;

internal enum DeviceKind { Mouse, Headset, Keyboard }
internal enum ChargeTone { Muted, Accent, Warning }

internal sealed record DeviceCard(string Name, DeviceKind Kind, string Status, int? Percent = null,
    ChargeTone Tone = ChargeTone.Muted, bool Approximate = false)
{
    public bool HasCharge => Percent.HasValue;
    public string Charge => Percent is int percent ? $"{(Approximate ? "≈" : "")}{percent}%" : "—";

    private static readonly DeviceCard Keyboard = new("AJAZZ AK832", DeviceKind.Keyboard, "Не поддерживается");

    public static IReadOnlyList<DeviceCard> FromSnapshots(string mouseName, BatterySnapshot snapshot,
        string headsetName, BatterySnapshot headset)
    {
        int? percent = snapshot.CurrentMeasurement?.Percent;
        string status = snapshot.Status switch
        {
            BatteryStatus.Available when percent.HasValue => "Подключено",
            BatteryStatus.Disconnected => "Устройство недоступно",
            BatteryStatus.Error => "Ошибка чтения",
            _ => "Нет данных"
        };
        ChargeTone tone = percent switch
        {
            < BatteryMonitor.LowBatteryThreshold => ChargeTone.Warning,
            not null => ChargeTone.Accent,
            _ => snapshot.Status == BatteryStatus.Error ? ChargeTone.Warning : ChargeTone.Muted
        };
        return [new DeviceCard(mouseName, DeviceKind.Mouse, status, percent, tone), HeadsetCard(headsetName, headset), Keyboard];
    }

    private static DeviceCard HeadsetCard(string name, BatterySnapshot snapshot) => snapshot switch
    {
        { CurrentMeasurement: { } reading } => new(name, DeviceKind.Headset,
            $"Замер в {reading.MeasuredAt.ToLocalTime():HH:mm}", reading.Percent, ChargeTone.Accent,
            Approximate: reading.Accuracy == BatteryAccuracy.Estimated),
        { Status: BatteryStatus.Disconnected } => new(name, DeviceKind.Headset, "Не подключено"),
        { Status: BatteryStatus.Error } => new(name, DeviceKind.Headset, "Ошибка чтения", Tone: ChargeTone.Warning),
        _ => new(name, DeviceKind.Headset, "Нет данных")
    };
}
