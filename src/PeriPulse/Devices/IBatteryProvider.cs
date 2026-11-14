namespace PeriPulse.Devices;

internal interface IBatteryProvider
{
    string Name { get; }
    BatterySnapshot GetStatus(CancellationToken cancellationToken);
}

internal enum BatteryStatus
{
    Disconnected,
    Unknown,
    Available,
    Error
}

internal enum BatteryAccuracy
{
    Exact,
    Estimated
}

internal sealed record BatteryMeasurement(int Percent, DateTimeOffset MeasuredAt, BatteryAccuracy Accuracy);

// The last verified measurement can be retained without showing it as a current reading.
internal sealed record BatterySnapshot(
    BatteryStatus Status, BatteryMeasurement? LastSuccessfulMeasurement = null, string? Detail = null)
{
    public BatteryMeasurement? CurrentMeasurement => Status == BatteryStatus.Available ? LastSuccessfulMeasurement : null;
}
