using PeriPulse.Devices;

namespace PeriPulse.Monitoring;

internal sealed class BatteryMonitor(IBatteryReader reader, TimeProvider timeProvider, TimeSpan? interval = null)
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);
    public const int LowBatteryThreshold = 20;

    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private long? _lastPollFinished;
    private bool _lowBatteryNotified;

    public BatterySnapshot Snapshot { get; private set; } = new(BatteryStatus.Unknown);

    public void ScheduleNextAutomaticPoll() => _lastPollFinished = timeProvider.GetTimestamp();

    public async Task<BatteryUpdate?> RefreshAsync(bool manual, CancellationToken cancellationToken)
    {
        if (!await _pollGate.WaitAsync(0, cancellationToken))
        {
            return null;
        }

        try
        {
            if (!manual && _lastPollFinished is { } lastPoll && timeProvider.GetElapsedTime(lastPoll) < (interval ?? PollInterval))
            {
                return null;
            }

            try
            {
                var reading = await reader.ReadAsync(cancellationToken);
                Snapshot = reading.CurrentMeasurement is not null
                    ? reading
                    : reading with { LastSuccessfulMeasurement = Snapshot.LastSuccessfulMeasurement };

                bool notify = false;
                if (Snapshot.CurrentMeasurement is { } measurement)
                {
                    bool isLow = measurement.Percent < LowBatteryThreshold;
                    notify = isLow && !_lowBatteryNotified;
                    _lowBatteryNotified = isLow;
                }

                return new BatteryUpdate(Snapshot, notify);
            }
            finally
            {
                _lastPollFinished = timeProvider.GetTimestamp();
            }
        }
        finally
        {
            _pollGate.Release();
        }
    }
}

internal sealed record BatteryUpdate(BatterySnapshot Snapshot, bool NotifyLowBattery);
