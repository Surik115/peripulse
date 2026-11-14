using PeriPulse.Devices;
using PeriPulse.Devices.Logitech;
using PeriPulse.Hid;

namespace PeriPulse.Tests;

[TestClass]
public sealed class LogitechG435BatteryProviderTests
{
    private static readonly HidCollection Target = new("mock&mi_03&col03", LogitechG435BatteryProvider.ReceiverId,
        0xffc0, 1, 8, 515, 64);

    [TestMethod]
    public void UsesOnlyKnownReadCommandsAndReturnsMillivolts()
    {
        using var session = new FakeSession("06FF", "060200E301", "060200E001", "0607000683003210");
        var result = MakeProvider(session).Probe(CancellationToken.None);
        Assert.AreEqual(BatteryStatus.Available, result.Status);
        Assert.AreEqual<int?>(4146, result.Millivolts);
        CollectionAssert.AreEqual(new[] { "060103", "060403060050410E0101E3", "060403060050410E0201E0",
            "060403070050410603010031", "060803" }, session.Commands);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SkipsVoltageWhenHeadsetIsOffOrRoutingIsLocal(bool connected)
    {
        using var session = new FakeSession("06FF", connected ? "060200E301" : "060200E300", "060200E000");
        var result = MakeProvider(session).Probe(CancellationToken.None);
        Assert.AreEqual(connected ? BatteryStatus.Unknown : BatteryStatus.Disconnected, result.Status);
        Assert.IsNull(result.Millivolts);
        Assert.HasCount(connected ? 4 : 3, session.Commands);
        Assert.AreEqual("060803", session.Commands[^1]);
        Assert.IsFalse(session.Commands.Any(command => command.EndsWith("0031", StringComparison.Ordinal)));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void AuthorizedProbeSwitchesOnceReadsOnceAndExits(bool validVoltage)
    {
        using var session = new FakeSession("06FF", "060200E301", "060200E000", "0603000E8300",
            validVoltage ? "0607000684003210" : "06FF");
        var result = MakeProvider(session).Probe(CancellationToken.None, allowRemoteModeChange: true);
        Assert.AreEqual(validVoltage ? BatteryStatus.Available : BatteryStatus.Error, result.Status);
        Assert.AreEqual(validVoltage ? (int?)4146 : null, result.Millivolts);
        CollectionAssert.AreEqual(new[] { "060103", "060403060050410E0101E3", "060403060050410E0201E0",
            "060403070050410E0302E101", "060403070050410604010031", "060803" }, session.Commands);
    }

    [TestMethod]
    public void RejectedModeChangeSkipsVoltageAndExits()
    {
        using var session = new FakeSession("06FF", "060200E301", "060200E000", "0603000E8301");
        var result = MakeProvider(session).Probe(CancellationToken.None, allowRemoteModeChange: true);
        Assert.AreEqual(BatteryStatus.Error, result.Status);
        Assert.IsNull(result.Millivolts);
        CollectionAssert.AreEqual(new[] { "060103", "060403060050410E0101E3", "060403060050410E0201E0",
            "060403070050410E0302E101", "060803" }, session.Commands);
    }

    [TestMethod]
    public void MissingEntryAckStillAttemptsToLeaveBridge()
    {
        using var session = new FakeSession { FailEntry = true };
        var result = MakeProvider(session).Probe(CancellationToken.None);
        Assert.AreEqual(BatteryStatus.Error, result.Status);
        Assert.IsNull(result.Millivolts);
        CollectionAssert.AreEqual(new[] { "060103", "060803" }, session.Commands);
    }

    [TestMethod]
    public void MissingExitAckFailsTheProbeEvenAfterReadingVoltage()
    {
        using var session = new FakeSession("06FF", "060200E301", "060200E001", "0607000683003210") { FailExit = true };
        var provider = MakeProvider(session);
        Assert.ThrowsExactly<IOException>(() => provider.Probe(CancellationToken.None));
        Assert.AreEqual("060803", session.Commands[^1]);
    }

    [TestMethod]
    public void AmbiguousOrIncompatibleCollectionsAreNeverOpened()
    {
        foreach (HidCollection[] collections in new[]
        {
            new[] { Target with { OutputLength = 64 } },
            new[] { Target, Target with { Path = "another&mi_03&col03" } }
        })
        {
            var provider = new LogitechG435BatteryProvider(new FakeDiscovery(collections),
                _ => throw new AssertFailedException("Unexpected HID open."));
            Assert.AreEqual(BatteryStatus.Unknown, provider.Probe(CancellationToken.None).Status);
        }
    }

    private static LogitechG435BatteryProvider MakeProvider(FakeSession session) =>
        new(new FakeDiscovery([Target]), _ => session);

    private sealed class FakeDiscovery(HidCollection[] collections) : IHidTransport
    {
        public IReadOnlyList<HidCollection> Discover(HidDeviceId deviceId, CancellationToken cancellationToken) => collections;
        public IHidFeatureSession OpenFeatureSession(HidCollection collection) => throw new NotSupportedException();
    }

    private sealed class FakeSession(params string[] replies) : IG435ReportSession
    {
        private readonly Queue<string> _replies = new(replies);
        public List<string> Commands { get; } = [];
        public bool FailEntry { get; init; }
        public bool FailExit { get; init; }

        public void WriteOutput(byte[] report)
        {
            Assert.HasCount(515, report);
            int length = report[1] == 4 ? 5 + report[3] : 3;
            Assert.AreEqual(-1, report.AsSpan(length).IndexOfAnyExcept((byte)0));
            Commands.Add(Convert.ToHexString(report.AsSpan(0, length)));
        }

        public byte[] ReadInput(TimeSpan timeout)
        {
            if ((FailEntry && Commands[^1] == "060103") || (FailExit && Commands[^1] == "060803"))
                throw new TimeoutException();
            return [6, 0x5a];
        }

        public byte[] ReadFeature()
        {
            var report = Convert.FromHexString(_replies.Dequeue());
            Array.Resize(ref report, 64);
            return report;
        }

        public void Dispose() { }
    }
}
