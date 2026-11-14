using PeriPulse.Devices.AttackShark;

namespace PeriPulse.Tests;

[TestClass]
public sealed class R5UltraProtocolTests
{
    [TestMethod]
    public void RequestContainsOnlyTheBatteryCommandAndZeroPadding()
    {
        var expected = new byte[65];
        Convert.FromHexString("00000002020083").CopyTo(expected, 0);
        CollectionAssert.AreEqual(expected, R5UltraProtocol.CreateBatteryRequest());
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(89)]
    [DataRow(100)]
    public void ReadsCandidateFromByteEight(int percent) =>
        Assert.AreEqual((byte?)percent, R5UltraProtocol.ReadCandidate(DataReport(percent)));

    [TestMethod]
    public void RejectsWrongLengthHeaderCommandFlagAndPercent()
    {
        Assert.IsNull(R5UltraProtocol.ReadCandidate(DataReport(89).AsSpan(0, 64)));
        Assert.IsNull(R5UltraProtocol.ReadCandidate(new byte[65]));
        Assert.IsNull(R5UltraProtocol.ReadCandidate(DataReport(101)));
        var report = DataReport(89);
        report[7] = 2;
        Assert.IsNull(R5UltraProtocol.ReadCandidate(report));
        report[7] = 0;
        report[6] = 0x85;
        Assert.IsNull(R5UltraProtocol.ReadCandidate(report));
    }

    [TestMethod]
    public void AcknowledgmentHasNoCandidate()
    {
        var acknowledgment = Acknowledgment();
        Assert.IsTrue(R5UltraProtocol.IsAcknowledgment(acknowledgment));
        Assert.IsNull(R5UltraProtocol.ReadCandidate(acknowledgment));
    }

    internal static byte[] DataReport(int percent)
    {
        var report = new byte[65];
        Convert.FromHexString("00A1000202008300").CopyTo(report, 0);
        report[8] = (byte)percent;
        return report;
    }

    internal static byte[] Acknowledgment()
    {
        var report = new byte[65];
        Convert.FromHexString("00A30202008300").CopyTo(report, 0);
        return report;
    }
}
