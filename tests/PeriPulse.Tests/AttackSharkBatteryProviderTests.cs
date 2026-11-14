using System.Diagnostics;
using PeriPulse.Devices;
using PeriPulse.Devices.AttackShark;
using PeriPulse.Hid;
using static PeriPulse.Tests.R5UltraProtocolTests;

namespace PeriPulse.Tests;

[TestClass]
public sealed class AttackSharkBatteryProviderTests
{
    private static readonly HidCollection BatteryCollection =
        new("mock receiver", AttackSharkBatteryProvider.ReceiverId, 0xffff, 0, 0, 0, 65);

    [TestMethod]
    public void StatusTracksReceiverDisconnectAndReconnectWithoutSendingReports()
    {
        var transport = new FakeTransport();
        var provider = new AttackSharkBatteryProvider(transport);
        Assert.AreEqual(BatteryStatus.Disconnected, provider.GetStatus(CancellationToken.None).Status);
        transport.Collections = [BatteryCollection];
        Assert.AreEqual(BatteryStatus.Unknown, provider.GetStatus(CancellationToken.None).Status);
        transport.Collections = [];
        Assert.AreEqual(BatteryStatus.Disconnected, provider.GetStatus(CancellationToken.None).Status);
        transport.Collections = [BatteryCollection];
        Assert.AreEqual(BatteryStatus.Unknown, provider.GetStatus(CancellationToken.None).Status);
        Assert.AreEqual(0, transport.OpenCount);
    }

    [TestMethod]
    public void ProbeRejectsWrongOrAmbiguousCollectionsBeforeOpening()
    {
        var transport = new FakeTransport();
        var provider = new AttackSharkBatteryProvider(transport);
        transport.Collections = [BatteryCollection with { DeviceId = new HidDeviceId(0x373e, 0x0046) }];
        Assert.AreEqual(BatteryStatus.Disconnected, provider.ProbeBattery(CancellationToken.None).Snapshot.Status);
        transport.Collections = [BatteryCollection with { UsagePage = 0xff00 }, BatteryCollection with { FeatureLength = 64 }];
        Assert.AreEqual(BatteryStatus.Unknown, provider.ProbeBattery(CancellationToken.None).Snapshot.Status);
        transport.Collections = [BatteryCollection, BatteryCollection with { Path = "another mock receiver" }];
        Assert.IsNull(provider.ProbeBattery(CancellationToken.None).Candidate);
        Assert.AreEqual(0, transport.OpenCount);
    }

    [TestMethod]
    public void ProbeReadsAfterAcknowledgmentWithoutResendingAndKeepsCandidateOutOfStatus()
    {
        var transport = new FakeTransport { Collections = [BatteryCollection] };
        transport.Session.Reports.Enqueue(Acknowledgment());
        transport.Session.Reports.Enqueue(DataReport(89));
        var result = new AttackSharkBatteryProvider(transport).ProbeBattery(CancellationToken.None);
        Assert.AreEqual(1, transport.Session.SendCount);
        Assert.AreEqual(2, transport.Session.ReadCount);
        Assert.AreEqual((byte?)89, result.Candidate);
        Assert.AreEqual(BatteryStatus.Unknown, result.Snapshot.Status);
        Assert.IsNull(result.Snapshot.CurrentMeasurement);
        Assert.IsNull(result.Snapshot.LastSuccessfulMeasurement);
        Assert.IsTrue(transport.Session.Disposed);
    }

    [TestMethod]
    public void ProbeStopsAfterThreeAcknowledgments()
    {
        var transport = new FakeTransport { Collections = [BatteryCollection] };
        transport.Session.Reports.Enqueue(Acknowledgment());
        transport.Session.Reports.Enqueue(Acknowledgment());
        transport.Session.Reports.Enqueue(Acknowledgment());
        var result = new AttackSharkBatteryProvider(transport).ProbeBattery(CancellationToken.None);
        Assert.IsNull(result.Candidate);
        Assert.AreEqual(1, transport.Session.SendCount);
        Assert.AreEqual(3, transport.Session.ReadCount);
        Assert.IsTrue(transport.Session.Disposed);
    }

    [TestMethod]
    public void InvalidReportStopsExchangeWithoutProducingMeasurement()
    {
        var transport = new FakeTransport { Collections = [BatteryCollection] };
        transport.Session.Reports.Enqueue(new byte[65]);
        var result = new AttackSharkBatteryProvider(transport).ProbeBattery(CancellationToken.None);
        Assert.AreEqual(BatteryStatus.Unknown, result.Snapshot.Status);
        Assert.IsNull(result.Candidate);
        Assert.AreEqual(1, transport.Session.ReadCount);
    }

    [TestMethod]
    public void ReadFailureDisposesSessionAndSurfacesError()
    {
        var transport = new FakeTransport { Collections = [BatteryCollection] };
        transport.Session.ReadError = new IOException("Device removed");
        var result = new AttackSharkBatteryProvider(transport).ProbeBattery(CancellationToken.None);
        Assert.AreEqual(BatteryStatus.Error, result.Snapshot.Status);
        Assert.AreEqual("Device removed", result.Snapshot.Detail);
        Assert.IsNull(result.Snapshot.CurrentMeasurement);
        Assert.IsTrue(transport.Session.Disposed);
    }

    [TestMethod]
    public void CancellationAfterSendSkipsGetAndClosesSession()
    {
        using var canceled = new CancellationTokenSource();
        var transport = new FakeTransport { Collections = [BatteryCollection] };
        transport.Session.AfterSend = canceled.Cancel;
        var provider = new AttackSharkBatteryProvider(transport);
        Assert.ThrowsExactly<OperationCanceledException>(() => provider.ProbeBattery(canceled.Token));
        Assert.AreEqual(1, transport.Session.SendCount);
        Assert.AreEqual(0, transport.Session.ReadCount);
        Assert.IsTrue(transport.Session.Disposed);
    }

    [TestMethod]
    public async Task ConcurrentProbeTimesOutBeforeOpeningReceiverWhileFirstProbeIsReading()
    {
        string mutexName = $@"Local\PeriPulse.Tests.{Guid.NewGuid():N}";
        using var reading = new ManualResetEventSlim();
        using var finishReading = new ManualResetEventSlim();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var first = new FakeTransport { Collections = [BatteryCollection] };
        first.Session.Reports.Enqueue(Acknowledgment());
        first.Session.Reports.Enqueue(DataReport(88));
        first.Session.BeforeRead = count =>
        {
            if (count == 2)
            {
                reading.Set();
                finishReading.Wait(deadline.Token);
            }
        };
        var second = new FakeTransport { Collections = [BatteryCollection] };
        second.Session.Reports.Enqueue(DataReport(89));
        var contender = new AttackSharkBatteryProvider(second, mutexName);
        var pending = Task.Run(() => new AttackSharkBatteryProvider(first, mutexName).ProbeBattery(deadline.Token));

        try
        {
            reading.Wait(deadline.Token);
            var busy = contender.ProbeBattery(deadline.Token);
            Assert.AreEqual(BatteryStatus.Error, busy.Snapshot.Status);
            Assert.IsNull(busy.Candidate);
            Assert.IsNull(busy.Snapshot.CurrentMeasurement);
            Assert.AreEqual(0, second.OpenCount);
        }
        finally
        {
            finishReading.Set();
            await pending;
        }

        Assert.AreEqual((byte?)88, (await pending).Candidate);
        Assert.AreEqual((byte?)89, contender.ProbeBattery(deadline.Token).Candidate);
    }

    [TestMethod]
    public async Task ProbeRespectsMutexHeldByAnotherProcess()
    {
        string mutexName = $@"Global\PeriPulse.Tests.{Guid.NewGuid():N}";
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true
        };
        foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-Command" })
            start.ArgumentList.Add(argument);
        start.ArgumentList.Add($$"""
            $ErrorActionPreference = 'Stop'
            $mutex = [Threading.Mutex]::new($false, '{{mutexName}}')
            if (!$mutex.WaitOne(1000)) { exit 1 }
            try {
                [Console]::WriteLine('locked')
                $null = [Console]::ReadLine()
            } finally {
                $mutex.ReleaseMutex()
                $mutex.Dispose()
            }
            """);

        using var process = Process.Start(start)!;
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var transport = new FakeTransport { Collections = [BatteryCollection] };
        transport.Session.Reports.Enqueue(DataReport(89));
        var provider = new AttackSharkBatteryProvider(transport, mutexName);
        try
        {
            Assert.AreEqual("locked", await process.StandardOutput.ReadLineAsync(deadline.Token));
            var busy = provider.ProbeBattery(deadline.Token);
            Assert.AreEqual(BatteryStatus.Error, busy.Snapshot.Status);
            Assert.IsNull(busy.Candidate);
            Assert.AreEqual(0, transport.OpenCount);
        }
        finally
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(3000))
                process.Kill();
        }

        Assert.AreEqual(0, process.ExitCode);
        Assert.AreEqual((byte?)89, provider.ProbeBattery(deadline.Token).Candidate);
    }

    [TestMethod]
    public void AbandonedTransactionSkipsExchangeAndReleasesTheMutexForTheNextProbe()
    {
        string mutexName = $@"Local\PeriPulse.Tests.{Guid.NewGuid():N}";
        using var mutex = new Mutex(false, mutexName);
        var owner = new Thread(() => mutex.WaitOne()) { IsBackground = true };
        owner.Start();
        Assert.IsTrue(owner.Join(TimeSpan.FromSeconds(5)));

        var transport = new FakeTransport { Collections = [BatteryCollection] };
        transport.Session.Reports.Enqueue(DataReport(89));
        var provider = new AttackSharkBatteryProvider(transport, mutexName);
        var abandoned = provider.ProbeBattery(CancellationToken.None);
        Assert.AreEqual(BatteryStatus.Error, abandoned.Snapshot.Status);
        Assert.IsNull(abandoned.Candidate);
        Assert.AreEqual(0, transport.OpenCount);

        // A different thread cannot reenter the mutex if the failed probe left it owned.
        R5UltraProbeResult? recovered = null;
        var next = new Thread(() => recovered = provider.ProbeBattery(CancellationToken.None)) { IsBackground = true };
        next.Start();
        Assert.IsTrue(next.Join(TimeSpan.FromSeconds(5)));
        Assert.AreEqual((byte?)89, recovered?.Candidate);
    }

    [TestMethod]
    public void PreviousMeasurementIsNotExposedAsCurrentAfterDisconnect()
    {
        var lastMeasurement = new BatteryMeasurement(89, DateTimeOffset.UnixEpoch, BatteryAccuracy.Estimated);
        var snapshot = new BatterySnapshot(BatteryStatus.Available, lastMeasurement);
        Assert.AreEqual(lastMeasurement, snapshot.CurrentMeasurement);
        var disconnected = snapshot with { Status = BatteryStatus.Disconnected };
        Assert.IsNull(disconnected.CurrentMeasurement);
        Assert.AreEqual(lastMeasurement, disconnected.LastSuccessfulMeasurement);
    }

    private sealed class FakeTransport : IHidTransport
    {
        public IReadOnlyList<HidCollection> Collections { get; set; } = [];
        public FakeFeatureSession Session { get; } = new();
        public int OpenCount { get; private set; }

        public IReadOnlyList<HidCollection> Discover(HidDeviceId deviceId, CancellationToken cancellationToken)
        {
            Assert.AreEqual(AttackSharkBatteryProvider.ReceiverId, deviceId);
            cancellationToken.ThrowIfCancellationRequested();
            return Collections;
        }

        public IHidFeatureSession OpenFeatureSession(HidCollection collection)
        {
            Assert.AreEqual(BatteryCollection, collection);
            OpenCount++;
            return Session;
        }
    }

    private sealed class FakeFeatureSession : IHidFeatureSession
    {
        public Queue<byte[]> Reports { get; } = new();
        public IOException? ReadError { get; set; }
        public Action? AfterSend { get; set; }
        public Action<int>? BeforeRead { get; set; }
        public int SendCount { get; private set; }
        public int ReadCount { get; private set; }
        public bool Disposed { get; private set; }

        public void SendFeatureReport(byte[] report)
        {
            CollectionAssert.AreEqual(R5UltraProtocol.CreateBatteryRequest(), report);
            SendCount++;
            AfterSend?.Invoke();
        }

        public byte[] GetFeatureReport(byte reportId)
        {
            Assert.AreEqual((byte)0, reportId);
            ReadCount++;
            BeforeRead?.Invoke(ReadCount);
            if (ReadError is { } error)
            {
                throw error;
            }

            return Reports.Dequeue();
        }

        public void Dispose() => Disposed = true;
    }
}
