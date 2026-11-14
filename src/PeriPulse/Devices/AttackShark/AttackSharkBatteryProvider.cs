using PeriPulse.Hid;

namespace PeriPulse.Devices.AttackShark;

internal sealed record R5UltraProbeResult(BatterySnapshot Snapshot, byte? Candidate = null);

internal sealed class AttackSharkBatteryProvider(IHidTransport transport) : IBatteryProvider
{
    public const string DeviceName = "Attack Shark R5 Ultra";
    public static readonly HidDeviceId ReceiverId = new(0x373e, 0x0047);
    public string Name => DeviceName;

    public IReadOnlyList<HidCollection> Inspect(CancellationToken cancellationToken) =>
        transport.Discover(ReceiverId, cancellationToken);

    public BatterySnapshot GetStatus(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return DescribeReceiver(Inspect(cancellationToken));
        }
        catch (IOException ex)
        {
            return new BatterySnapshot(BatteryStatus.Error, Detail: ex.Message);
        }
    }

    public R5UltraProbeResult ProbeBattery(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var collections = Inspect(cancellationToken);
            var snapshot = DescribeReceiver(collections);
            var candidates = collections.Where(IsBatteryCollection).Take(2).ToArray();
            if (candidates.Length != 1)
            {
                return new R5UltraProbeResult(snapshot);
            }

            cancellationToken.ThrowIfCancellationRequested();
            using var session = transport.OpenFeatureSession(candidates[0]);
            cancellationToken.ThrowIfCancellationRequested();
            session.SendFeatureReport(R5UltraProtocol.CreateBatteryRequest());

            for (int read = 0; read <= R5UltraProtocol.MaxFollowUpReads; read++)
            {
                cancellationToken.WaitHandle.WaitOne(R5UltraProtocol.ResponseDelay);
                cancellationToken.ThrowIfCancellationRequested();
                var report = session.GetFeatureReport(R5UltraProtocol.ReportId);
                cancellationToken.ThrowIfCancellationRequested();
                if (!R5UltraProtocol.IsAcknowledgment(report))
                {
                    byte? candidate = R5UltraProtocol.ReadCandidate(report);
                    return new R5UltraProbeResult(snapshot with
                    {
                        Detail = candidate.HasValue ? null : "Формат ответа HID не совпал с протоколом R5 Ultra."
                    }, candidate);
                }
            }

            return new R5UltraProbeResult(snapshot with { Detail = "Приёмник вернул квитанцию без данных о заряде." });
        }
        catch (IOException ex)
        {
            return new R5UltraProbeResult(new BatterySnapshot(BatteryStatus.Error, Detail: ex.Message));
        }
    }

    private static BatterySnapshot DescribeReceiver(IReadOnlyList<HidCollection> collections)
    {
        int receiverCollections = collections.Count(collection => collection.DeviceId == ReceiverId);
        if (receiverCollections == 0)
        {
            return new BatterySnapshot(BatteryStatus.Disconnected, Detail: "USB-приёмник не обнаружен.");
        }

        string detail = collections.Count(IsBatteryCollection) switch
        {
            0 => "USB-приёмник найден, совместимая HID-коллекция отсутствует.",
            1 => "USB-приёмник и HID-коллекция найдены. Требуется сверка заряда на оборудовании.",
            _ => "Найдено несколько подходящих HID-коллекций. Для диагностики оставьте один приёмник."
        };
        return new BatterySnapshot(BatteryStatus.Unknown, Detail: detail);
    }

    private static bool IsBatteryCollection(HidCollection collection) =>
        collection.DeviceId == ReceiverId && collection.UsagePage == 0xffff && collection.Usage == 0
        && collection.InputLength == 0 && collection.OutputLength == 0
        && collection.FeatureLength == R5UltraProtocol.ReportLength;
}
