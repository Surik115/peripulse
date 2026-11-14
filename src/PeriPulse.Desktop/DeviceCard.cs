using System.Collections.Generic;
using PeriPulse.Devices;
using PeriPulse.Monitoring;

namespace PeriPulse.Desktop;

internal enum DeviceKind { Mouse, Headset, Keyboard }
internal enum ChargeTone { Muted, Accent, Warning }

internal sealed record DeviceCard(string Name, DeviceKind Kind, string Status, int? Percent = null, ChargeTone Tone = ChargeTone.Muted)
{
    public bool HasCharge => Percent.HasValue;
    public string Charge => Percent is int percent ? $"{percent}%" : "—";

    private static readonly DeviceCard Headset = new("Logitech G435", DeviceKind.Headset, "Не поддерживается");
    private static readonly DeviceCard Keyboard = new("AJAZZ AK832", DeviceKind.Keyboard, "Не поддерживается");

    public static IReadOnlyList<DeviceCard> FromSnapshot(string mouseName, BatterySnapshot snapshot)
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
        return [new DeviceCard(mouseName, DeviceKind.Mouse, status, percent, tone), Headset, Keyboard];
    }
}
