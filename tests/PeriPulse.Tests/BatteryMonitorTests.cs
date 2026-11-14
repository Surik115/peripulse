using PeriPulse.Devices;
using PeriPulse.Monitoring;

namespace PeriPulse.Tests;

[TestClass]
public sealed class BatteryMonitorTests
{
    [TestMethod]
    public async Task AutomaticPollingWaitsSixtySecondsAfterAnyRefresh()
    {
        var clock = new ManualClock();
        var reader = new StubReader(_ => Task.FromResult(Reading(88)));
        var monitor = new BatteryMonitor(reader, clock);
        var token = TestContext.CancellationToken;

        Assert.IsNotNull(await monitor.RefreshAsync(manual: false, token));
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.IsNull(await monitor.RefreshAsync(manual: false, token));
        Assert.IsNotNull(await monitor.RefreshAsync(manual: true, token));
        clock.Advance(TimeSpan.FromSeconds(59));
        Assert.IsNull(await monitor.RefreshAsync(manual: false, token));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.IsNotNull(await monitor.RefreshAsync(manual: false, token));
        Assert.AreEqual(3, reader.Calls);
    }

    [TestMethod]
    public async Task HeadsetScheduleWaitsFifteenMinutesAndAllowsAnImmediateManualRead()
    {
        var clock = new ManualClock();
        var reader = new StubReader(_ => Task.FromResult(Reading(96)));
        var monitor = new BatteryMonitor(reader, clock, TimeSpan.FromMinutes(15));
        var token = TestContext.CancellationToken;

        monitor.ScheduleNextAutomaticPoll();
        Assert.IsNull(await monitor.RefreshAsync(manual: false, token));
        clock.Advance(TimeSpan.FromMinutes(14));
        Assert.IsNull(await monitor.RefreshAsync(manual: false, token));
        Assert.IsNotNull(await monitor.RefreshAsync(manual: true, token));
        clock.Advance(TimeSpan.FromSeconds(899));
        Assert.IsNull(await monitor.RefreshAsync(manual: false, token));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.IsNotNull(await monitor.RefreshAsync(manual: false, token));
        Assert.AreEqual(2, reader.Calls);
    }

    [TestMethod]
    public async Task SlowRequestPreventsConcurrentAutomaticAndManualReads()
    {
        var clock = new ManualClock();
        var pending = new TaskCompletionSource<BatterySnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = new StubReader(token => pending.Task.WaitAsync(token));
        var monitor = new BatteryMonitor(reader, clock);
        var token = TestContext.CancellationToken;

        var first = monitor.RefreshAsync(manual: false, token);
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.IsNull(await monitor.RefreshAsync(manual: false, token));
        Assert.IsNull(await monitor.RefreshAsync(manual: true, token));
        pending.SetResult(Reading(88));
        Assert.IsNotNull(await first);
        Assert.IsNull(await monitor.RefreshAsync(manual: false, token));
        Assert.AreEqual(1, reader.Calls);
    }

    [TestMethod]
    [DataRow((int)BatteryStatus.Disconnected)]
    [DataRow((int)BatteryStatus.Unknown)]
    [DataRow((int)BatteryStatus.Error)]
    public async Task FailedReadingClearsCurrentPercentButKeepsLastMeasurement(int status)
    {
        var reading = Reading(89);
        var responses = new Queue<BatterySnapshot>([reading, new BatterySnapshot((BatteryStatus)status), Reading(88)]);
        var monitor = new BatteryMonitor(new StubReader(_ => Task.FromResult(responses.Dequeue())), new ManualClock());
        var token = TestContext.CancellationToken;

        await monitor.RefreshAsync(manual: true, token);
        var unavailable = await monitor.RefreshAsync(manual: true, token);
        Assert.IsNotNull(unavailable);
        Assert.AreEqual((BatteryStatus)status, unavailable.Snapshot.Status);
        Assert.IsNull(unavailable.Snapshot.CurrentMeasurement);
        Assert.AreEqual(reading.CurrentMeasurement, unavailable.Snapshot.LastSuccessfulMeasurement);

        var restored = await monitor.RefreshAsync(manual: true, token);
        Assert.IsNotNull(restored);
        Assert.AreEqual(88, restored.Snapshot.CurrentMeasurement?.Percent);
    }

    [TestMethod]
    public async Task LowBatteryWarnsOnceUntilAReadingReachesTwentyPercent()
    {
        var responses = new Queue<BatterySnapshot>([Reading(20), Reading(19), Reading(18),
            new BatterySnapshot(BatteryStatus.Unknown), Reading(18), Reading(20), Reading(19)]);
        var monitor = new BatteryMonitor(new StubReader(_ => Task.FromResult(responses.Dequeue())), new ManualClock());

        foreach (bool expected in new[] { false, true, false, false, false, false, true })
        {
            var update = await monitor.RefreshAsync(manual: true, TestContext.CancellationToken);
            Assert.IsNotNull(update);
            Assert.AreEqual(expected, update.NotifyLowBattery);
        }
    }

    public TestContext TestContext { get; set; } = null!;

    private static BatterySnapshot Reading(int percent) =>
        new(BatteryStatus.Available, new BatteryMeasurement(percent, DateTimeOffset.UnixEpoch, BatteryAccuracy.Estimated));

    private sealed class ManualClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        public void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;
    }

    private sealed class StubReader(Func<CancellationToken, Task<BatterySnapshot>> read) : IBatteryReader
    {
        public string Name => "Test mouse";
        public int Calls { get; private set; }

        public Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return read(cancellationToken);
        }
    }
}
