using System;
using System.Threading;
using System.Windows;
using PeriPulse.Devices;
using PeriPulse.Devices.AttackShark;
using PeriPulse.Hid;
using PeriPulse.Monitoring;

namespace PeriPulse.Desktop;

internal static class DesktopProgram
{
    internal const string ReadMouseArgument = "--read-r5-ultra";

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is [ReadMouseArgument])
        {
            var provider = new AttackSharkBatteryProvider(new WindowsHidTransport());
            var result = provider.ProbeBattery(CancellationToken.None);
            var response = result.Candidate is byte value
                ? new BatteryReadResult(BatteryStatus.Available, value)
                : new BatteryReadResult(result.Snapshot.Status, Detail: result.Snapshot.Detail);
            Console.WriteLine(response.ToJson());
            return 0;
        }

        bool preview = args is ["--preview"];
        bool singleReading = args is ["--once"];
        if (args.Length != 0 && !preview && !singleReading)
        {
            return 2;
        }

        using var instance = new Mutex(true, preview ? "Local\\PeriPulse.Preview" : "Local\\PeriPulse.Desktop", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            MessageBox.Show("PeriPulse уже запущен. Откройте окно из системного трея.", "PeriPulse");
            return 0;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        IBatteryReader reader = preview ? new PreviewBatteryReader() : new MouseProcessBatteryReader();
        using var tray = new TrayApplication(app, reader, automaticPolling: !singleReading);
        return app.Run();
    }

    private sealed class PreviewBatteryReader : IBatteryReader
    {
        public string Name => AttackSharkBatteryProvider.DeviceName;

        public System.Threading.Tasks.Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken) =>
            System.Threading.Tasks.Task.FromResult(new BatterySnapshot(BatteryStatus.Unknown, Detail: "Предпросмотр без обращения к устройству."));
    }
}
