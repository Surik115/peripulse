namespace PeriPulse.Devices.AttackShark;

internal static class R5UltraProtocol
{
    public const int ReportLength = 65;
    public const byte ReportId = 0;
    public const int MaxFollowUpReads = 2;
    public static readonly TimeSpan ResponseDelay = TimeSpan.FromMilliseconds(20);

    private static ReadOnlySpan<byte> RequestPrefix => [ReportId, 0, 0, 2, 2, 0, 0x83];
    private static ReadOnlySpan<byte> DataPrefix => [ReportId, 0xa1, 0, 2, 2, 0, 0x83];
    private static ReadOnlySpan<byte> AcknowledgmentPrefix => [ReportId, 0xa3, 2, 2, 0, 0x83, 0];

    public static byte[] CreateBatteryRequest()
    {
        var request = new byte[ReportLength];
        RequestPrefix.CopyTo(request);
        return request;
    }

    public static bool IsAcknowledgment(ReadOnlySpan<byte> report) =>
        report.Length == ReportLength && report.StartsWith(AcknowledgmentPrefix);

    public static byte? ReadCandidate(ReadOnlySpan<byte> report)
    {
        if (report.Length != ReportLength || !report.StartsWith(DataPrefix) || report[7] > 1 || report[8] > 100)
        {
            return null;
        }

        return report[8];
    }
}
