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
            if (ReadError is { } error)
            {
                throw error;
            }

            return Reports.Dequeue();
        }

        public void Dispose() => Disposed = true;
    }
}
