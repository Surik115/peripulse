using PeriPulse.Devices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PeriPulse.Monitoring;

internal sealed record BatteryReadResult([property: JsonRequired] BatteryStatus Status, int? Percent = null, string? Detail = null)
{
    public string ToJson() => JsonSerializer.Serialize(this);

    public static BatterySnapshot FromJson(string json, DateTimeOffset measuredAt)
    {
        try
        {
            var result = JsonSerializer.Deserialize<BatteryReadResult>(json);
            return result switch
            {
                { Status: BatteryStatus.Available, Percent: >= 0 and <= 100 } =>
                    new BatterySnapshot(BatteryStatus.Available,
                        new BatteryMeasurement(result.Percent.Value, measuredAt, BatteryAccuracy.Estimated)),
                { Status: BatteryStatus.Disconnected or BatteryStatus.Unknown or BatteryStatus.Error, Percent: null } =>
                    new BatterySnapshot(result.Status, Detail: result.Detail),
                _ => InvalidResponse()
            };
        }
        catch (JsonException)
        {
            return InvalidResponse();
        }
    }

    private static BatterySnapshot InvalidResponse() =>
        new(BatteryStatus.Error, Detail: "Процесс чтения вернул некорректный ответ.");
}
