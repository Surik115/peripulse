using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using PeriPulse.Devices;
using PeriPulse.Devices.AttackShark;
using PeriPulse.Monitoring;

namespace PeriPulse.Desktop;

internal sealed class MouseProcessBatteryReader : IBatteryReader
{
    public string Name => AttackSharkBatteryProvider.DeviceName;

    public async Task<BatterySnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));

        string processPath = Environment.ProcessPath!;
        var startInfo = new ProcessStartInfo(processPath)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true
        };
        // Support both the desktop apphost and `dotnet PeriPulse.Desktop.dll`.
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(typeof(DesktopProgram).Assembly.Location);
        }

        startInfo.ArgumentList.Add(DesktopProgram.ReadMouseArgument);
        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return Error("Не удалось запустить процесс чтения.");
            }

            try
            {
                string json = await process.StandardOutput.ReadToEndAsync(deadline.Token).ConfigureAwait(false);
                await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                return process.ExitCode == 0
                    ? BatteryReadResult.FromJson(json, DateTimeOffset.UtcNow)
                    : Error("Процесс чтения завершился с ошибкой.");
            }
            finally
            {
                if (!process.HasExited)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (InvalidOperationException) when (process.HasExited)
                    {
                        // The process exited between HasExited and Kill.
                    }
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Error("Истекло время ожидания ответа мыши.");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            return Error("Не удалось выполнить чтение HID.");
        }
    }

    private static BatterySnapshot Error(string detail) => new(BatteryStatus.Error, Detail: detail);
}
