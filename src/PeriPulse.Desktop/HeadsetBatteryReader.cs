using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PeriPulse.Devices;
using PeriPulse.Devices.Logitech;
using PeriPulse.Monitoring;

namespace PeriPulse.Desktop;

internal sealed class HeadsetBatteryReader : IBatteryReader
{
    public string Name => LogitechG435BatteryProvider.DeviceName;

    public Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken) => Task.Run(() =>
    {
        try
        {
            // Once a session starts, let its finally block leave service mode before completing the task.
            var result = LogitechG435BatteryProvider.ProbeWindows(cancellationToken, allowRemoteModeChange: true);
            return result.Millivolts is int millivolts && result.Status == BatteryStatus.Available
                ? new BatterySnapshot(BatteryStatus.Available,
                    new BatteryMeasurement(G435VoltageCurve.EstimatePercent(millivolts), DateTimeOffset.UtcNow, BatteryAccuracy.Estimated))
                : new BatterySnapshot(result.Status, Detail: result.Detail);
        }
        catch (IOException ex)
        {
            return new BatterySnapshot(BatteryStatus.Error, Detail: ex.Message);
        }
    }, cancellationToken);
}
