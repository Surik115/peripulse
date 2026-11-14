namespace PeriPulse.Hid;

internal readonly record struct HidDeviceId(ushort VendorId, ushort ProductId)
{
    public override string ToString() => $"{VendorId:X4}:{ProductId:X4}";
}

internal sealed record HidCollection(
    string Path, HidDeviceId DeviceId, ushort UsagePage, ushort Usage,
    ushort InputLength, ushort OutputLength, ushort FeatureLength);

internal interface IHidTransport
{
    IReadOnlyList<HidCollection> Discover(HidDeviceId deviceId, CancellationToken cancellationToken);
    IHidFeatureSession OpenFeatureSession(HidCollection collection);
}

internal interface IHidFeatureSession : IDisposable
{
    void SendFeatureReport(byte[] report);
    byte[] GetFeatureReport(byte reportId);
}
