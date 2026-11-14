using System.Text.RegularExpressions;
using PeriPulse.Devices;
using PeriPulse.Devices.AttackShark;
using PeriPulse.Devices.Logitech;
using PeriPulse.Hid;

return await RunAsync(args);

static async Task<int> RunAsync(string[] args)
{
    if (args is ["--help"] or ["-h"])
    {
        Console.WriteLine("PeriPulse [--inspect | --inspect-g435 | --probe-battery | --probe-g435]");
        Console.WriteLine("Без аргументов: статус. --inspect и --inspect-g435: метаданные HID. --probe-battery: разовый запрос R5 Ultra.");
        Console.WriteLine("--probe-g435: один служебный запрос G435 SE с временной паузой звука и микрофона.");
        Console.WriteLine("--probe-g435 --allow-remote-mode: разрешить переход в режим 1 на один сеанс. После пробы может потребоваться переподключить приёмник.");
        return 0;
    }

    bool allowG435ModeChange = args is ["--probe-g435", "--allow-remote-mode"];
    if (!allowG435ModeChange && (args.Length > 1 || args is [not ("--inspect" or "--inspect-g435" or "--probe-battery" or "--probe-g435")]))
    {
        Console.Error.WriteLine("Неизвестные аргументы. Используйте --help.");
        return 2;
    }

    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("Для диагностики HID требуется Windows 11.");
        return 1;
    }

    var transport = new WindowsHidTransport();
    if (args is ["--probe-g435"] || allowG435ModeChange)
    {
        try
        {
            var result = LogitechG435BatteryProvider.ProbeWindows(CancellationToken.None, allowG435ModeChange);
            Console.WriteLine($"G435 SE: {result.Status}. {result.Detail}");
            if (result.Millivolts is int millivolts)
                Console.WriteLine($"Напряжение: {millivolts} мВ");
            return result.Status == BatteryStatus.Available ? 0 : 1;
        }
        catch (IOException ex)
        {
            Console.Error.WriteLine($"G435 SE: {ex.Message}");
            return 1;
        }
    }

    var mouse = new AttackSharkBatteryProvider(transport);
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
    CancellationToken cancellationToken = deadline.Token;
    try
    {
        if (args is ["--inspect" or "--inspect-g435"])
        {
            bool inspectHeadset = args[0] == "--inspect-g435";
            var headsetReceiver = LogitechG435BatteryProvider.ReceiverId;
            if (inspectHeadset)
            {
                Console.WriteLine($"Приёмник Logitech G435 SE ({headsetReceiver}, USB LIGHTSPEED)");
            }
            else
            {
                PrintReceiver(mouse);
            }

            var collections = await Task.Run(() => inspectHeadset
                ? transport.Discover(headsetReceiver, cancellationToken)
                : mouse.Inspect(cancellationToken), cancellationToken).WaitAsync(cancellationToken);
            Console.WriteLine($"Коллекций HID: {collections.Count}");
            foreach (var collection in collections)
            {
                string interfaceNumber = Regex.Match(collection.Path, @"\bmi_([0-9a-f]{2})\b", RegexOptions.IgnoreCase).Value;
                Console.WriteLine($"  {interfaceNumber.ToUpperInvariant(),-5} usage={collection.UsagePage:X4}:{collection.Usage:X4} "
                    + $"input={collection.InputLength} output={collection.OutputLength} feature={collection.FeatureLength}");
            }

            return 0;
        }

        if (args is ["--probe-battery"])
        {
            PrintReceiver(mouse);
            var result = await Task.Run(() => mouse.ProbeBattery(cancellationToken), cancellationToken).WaitAsync(cancellationToken);
            if (result.Candidate is byte candidate)
            {
                Console.WriteLine($"Диагностический байт report[8] = 0x{candidate:X2}. Требуется сверка с показанием производителя.");
            }

            PrintStatus(result.Snapshot);
            return result.Candidate.HasValue ? 0 : 1;
        }

        IBatteryProvider[] providers = [mouse];
        foreach (var provider in providers)
        {
            Console.WriteLine(provider.Name);
            var snapshot = await Task.Run(() => provider.GetStatus(cancellationToken), cancellationToken).WaitAsync(cancellationToken);
            PrintStatus(snapshot);
            if (snapshot.Status == BatteryStatus.Error)
            {
                return 1;
            }
        }

        return 0;
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        // HidD_* are synchronous. The one-shot CLI exits so Windows closes its handles.
        Console.Error.WriteLine("Нет данных. Истекло время диагностики.");
        return 1;
    }
    catch (IOException ex)
    {
        Console.Error.WriteLine($"Нет данных. {ex.Message}");
        return 1;
    }
}

static void PrintReceiver(AttackSharkBatteryProvider mouse) =>
    Console.WriteLine($"{mouse.Name} ({AttackSharkBatteryProvider.ReceiverId}, USB 2,4 ГГц)");

static void PrintStatus(BatterySnapshot snapshot)
{
    Console.WriteLine(snapshot.CurrentMeasurement is { } measurement ? $"{measurement.Percent}%" : "Нет данных.");
    if (snapshot.Detail is { } detail)
    {
        Console.WriteLine(detail);
    }
}
