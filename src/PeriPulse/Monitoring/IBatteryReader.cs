using PeriPulse.Devices;

namespace PeriPulse.Monitoring;

internal interface IBatteryReader
{
    string Name { get; }
    Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken);
}
