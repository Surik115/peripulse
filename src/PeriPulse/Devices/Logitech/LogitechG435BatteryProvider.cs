using System.Buffers.Binary;
using PeriPulse.Hid;

namespace PeriPulse.Devices.Logitech;

internal interface IG435ReportSession : IDisposable
{
    void WriteOutput(byte[] report);
    byte[] ReadInput(TimeSpan timeout);
    byte[] ReadFeature();
}

internal sealed class LogitechG435BatteryProvider(
    IHidTransport discovery, Func<HidCollection, IG435ReportSession> open)
{
    public const string DeviceName = "Logitech G435 SE";
    public static readonly HidDeviceId ReceiverId = new(0x046d, 0x0acb);
    public const ushort ReceiverRevision = 0x0009;

    internal static (BatteryStatus Status, int? Millivolts, string Detail) ProbeWindows(
        CancellationToken cancellationToken, bool allowRemoteModeChange)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Serialize the desktop and CLI probes until the USB bridge has been released.
        using var gate = new Mutex(false, "Local\\PeriPulse.LogitechG435.046D_0ACB");
        try
        {
            if (!gate.WaitOne(0))
                throw new IOException("Другой процесс уже проверяет заряд G435 SE.");
        }
        catch (AbandonedMutexException)
        {
            gate.ReleaseMutex();
            throw new IOException("Предыдущий сеанс G435 SE был прерван. Проверьте работу приёмника.");
        }

        try
        {
            var transport = new WindowsHidTransport();
            var provider = new LogitechG435BatteryProvider(transport, collection => new WindowsG435ReportSession(
                transport.OpenOverlappedCollection(collection, ReceiverRevision)));
            return provider.Probe(cancellationToken, allowRemoteModeChange);
        }
        finally
        {
            gate.ReleaseMutex();
        }
    }

    public (BatteryStatus Status, int? Millivolts, string Detail) Probe(CancellationToken cancellationToken,
        bool allowRemoteModeChange = false)
    {
        var collections = discovery.Discover(ReceiverId, cancellationToken);
        var candidates = collections.Where(collection =>
            collection.DeviceId == ReceiverId && collection.UsagePage == 0xffc0 && collection.Usage == 1
            && collection.Path.Contains("&mi_03&", StringComparison.OrdinalIgnoreCase)
            && collection is { InputLength: 8, OutputLength: 515, FeatureLength: 64 }).Take(2).ToArray();
        if (candidates.Length != 1)
        {
            return (collections.Count == 0 ? BatteryStatus.Disconnected : BatteryStatus.Unknown, null,
                "Для пробы требуется одна коллекция G435 SE MI_03 / FFC0:0001 с длинами 8/515/64.");
        }

        using var session = open(candidates[0]);
        cancellationToken.ThrowIfCancellationRequested();
        string stage = "вход в служебный режим";
        bool remoteModeRequested = false;
        bool remoteModeAcknowledged = false;
        (BatteryStatus Status, int? Millivolts, string Detail) result =
            (BatteryStatus.Error, null, "Сеанс чтения не завершён.");
        try
        {
            if (Exchange(session, 1) != 0x5a)
                throw new IOException("Мост не подтвердил вход в новый сеанс.");

            stage = "очистка входного буфера";
            for (int i = 0; ; i++)
            {
                if (IsEmpty(session.ReadFeature()))
                    break;
                if (i == 7)
                    throw new IOException("Буфер ответов не опустел.");
            }

            stage = "проверка связи E3";
            int connected = Query(session, [0x50, 0x41, 0x0e, 1, 1, 0xe3], report => ReadRemoteValue(report, 0xe3));
            if (connected == 0)
            {
                result = (BatteryStatus.Disconnected, null, "Приёмник подтвердил отсутствие связи с гарнитурой.");
            }
            else
            {
                stage = "чтение маршрутизации E0";
                int mode = Query(session, [0x50, 0x41, 0x0e, 2, 1, 0xe0], report => ReadRemoteValue(report, 0xe0));
                if (mode == 0 && !allowRemoteModeChange)
                {
                    result = (BatteryStatus.Unknown, null, "Связь подтверждена. Маршрутизация в режиме 0, запрос напряжения пропущен.");
                }
                else
                {
                    byte sequence = 3;
                    if (mode == 0)
                    {
                        stage = "переключение маршрутизации E1 01";
                        remoteModeRequested = true;
                        byte modeSequence = sequence++;
                        _ = Query(session, [0x50, 0x41, 0x0e, modeSequence, 2, 0xe1, 1],
                            report => ReadCommandStatus(report, modeSequence));
                        remoteModeAcknowledged = true;
                    }

                    stage = "чтение напряжения 0031";
                    int voltage = Query(session, [0x50, 0x41, 0x06, sequence, 1, 0x00, 0x31],
                        report => ReadVoltage(report, sequence), maxReads: 1, delayMilliseconds: 60);
                    result = (BatteryStatus.Available, voltage, "Получено напряжение аккумулятора.");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or TimeoutException)
        {
            result = (BatteryStatus.Error, null, $"Ошибка на этапе «{stage}». {ex.Message}");
        }
        finally
        {
            try
            {
                // Attempt exit even if the entry report was sent but its acknowledgment was lost.
                if (Exchange(session, 8) != 0x5a)
                    throw new IOException("Мост не подтвердил выход.");
            }
            catch (Exception ex) when (ex is IOException or TimeoutException)
            {
                string voltage = result.Millivolts is int value ? $" Полученный ответ `0031`: {value} мВ." : "";
                throw new IOException($"Выход из служебного режима не подтверждён. {result.Detail}{voltage} {ex.Message}", ex);
            }
        }

        string routing = remoteModeAcknowledged ? " Команда E1 01 подтверждена."
            : remoteModeRequested ? " Команда E1 01 отправлялась, её результат неизвестен." : "";
        return (result.Status, result.Millivolts, result.Detail + routing + " Получена квитанция после команды выхода.");
    }

    private static byte Exchange(IG435ReportSession session, byte operation, byte[]? command = null)
    {
        var report = new byte[515];
        report[0] = 6;
        report[1] = operation;
        report[2] = 3;
        if (command is not null)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(report.AsSpan(3), (ushort)command.Length);
            command.CopyTo(report, 5);
        }

        session.WriteOutput(report);
        var ack = session.ReadInput(TimeSpan.FromMilliseconds(800));
        if (ack.Length < 2 || ack[0] != 6)
            throw new IOException("Получен неподходящий ответ USB-моста.");
        return ack[1];
    }

    private static int Query(IG435ReportSession session, byte[] command, Func<byte[], int?> parse,
        int maxReads = 10, int delayMilliseconds = 30)
    {
        if (Exchange(session, 4, command) != 0x5a)
            throw new IOException("Мост не подтвердил передачу команды.");

        for (int read = 0; read < maxReads; read++)
        {
            Thread.Sleep(delayMilliseconds);
            var report = session.ReadFeature();
            if (report.Length == 64 && report[0] == 6 && parse(report) is int value)
                return value;
        }

        throw new TimeoutException("Ожидаемый ответ не получен.");
    }

    private static bool IsEmpty(byte[] report) => report is [6, 0xff, ..];

    private static int? ReadRemoteValue(byte[] report, byte command)
    {
        int index = report.AsSpan(1).IndexOf(new byte[] { 2, 0, command });
        return index >= 0 && index + 4 < report.Length && report[index + 4] <= 1 ? report[index + 4] : null;
    }

    private static int? ReadCommandStatus(byte[] report, byte sequence)
    {
        int index = report.AsSpan(1).IndexOf(new byte[] { 3, 0, 0x0e, (byte)(sequence | 0x80) });
        if (index < 0 || index + 5 >= report.Length)
            return null;
        if (report[index + 5] != 0)
            throw new IOException($"Команда маршрутизации вернула статус 0x{report[index + 5]:X2}.");
        return 0;
    }

    private static int? ReadVoltage(byte[] report, byte sequence)
    {
        int index = report.AsSpan(1).IndexOf(new byte[] { 7, 0, 6, (byte)(sequence | 0x80), 0 });
        if (index < 0 || index + 7 >= report.Length)
            return null;

        int millivolts = BinaryPrimitives.ReadUInt16LittleEndian(report.AsSpan(index + 6));
        return millivolts is >= 2500 and <= 4600 ? millivolts : null;
    }
}
