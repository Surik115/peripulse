using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PeriPulse.Devices;
using PeriPulse.Monitoring;
using Forms = System.Windows.Forms;

namespace PeriPulse.Desktop;

public partial class MainWindow : Window
{
    private readonly BatteryMonitor _monitor;
    private readonly bool _automaticPolling;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Forms.NotifyIcon _tray;
    private readonly Forms.ContextMenuStrip _trayMenu = new();
    private readonly Forms.ToolStripItem _trayRefresh;
    private Task<BatteryUpdate?>? _refresh;
    private bool _exiting;

    internal MainWindow(IBatteryReader reader, bool automaticPolling)
    {
        InitializeComponent();
        _automaticPolling = automaticPolling;
        _monitor = new BatteryMonitor(reader, TimeProvider.System);
        DeviceNameText.Text = reader.Name;
        if (!_automaticPolling)
        {
            UpdateModeText.Text = "Автообновление выключено";
        }

        _trayMenu.Items.Add("Открыть PeriPulse", null, (_, _) => ShowFromTray());
        _trayRefresh = _trayMenu.Items.Add("Обновить заряд", null, async (_, _) => await RefreshAsync(manual: true));
        _trayMenu.Items.Add(new Forms.ToolStripSeparator());
        _trayMenu.Items.Add("Выход", null, async (_, _) => await ExitApplicationAsync());
        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            ContextMenuStrip = _trayMenu,
            Text = "PeriPulse",
            Visible = true
        };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left)
            {
                ShowFromTray();
            }
        };

        Render(_monitor.Snapshot);
        ContentRendered += FirstRender;
        Application.Current.SessionEnding += (_, _) => _exiting = true;
        _timer.Tick += async (_, _) => await RefreshAsync(manual: false);
    }

    private async void FirstRender(object? sender, EventArgs e)
    {
        ContentRendered -= FirstRender;
        if (_automaticPolling)
        {
            _timer.Start();
        }

        await RefreshAsync(manual: false);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(manual: true);

    private async Task RefreshAsync(bool manual)
    {
        if (_exiting || _refresh is not null)
        {
            return;
        }

        try
        {
            _refresh = _monitor.RefreshAsync(manual, _shutdown.Token);
            if (!_refresh.IsCompleted)
            {
                RefreshButton.IsEnabled = false;
                _trayRefresh.Enabled = false;
            }

            var update = await _refresh;
            if (update is null || _exiting)
            {
                return;
            }

            Render(update.Snapshot);
            if (update.NotifyLowBattery && update.Snapshot.CurrentMeasurement is { } measurement)
            {
                _tray.ShowBalloonTip(5000, "Низкий заряд PeriPulse", $"{DeviceNameText.Text} · {measurement.Percent}%", Forms.ToolTipIcon.Warning);
            }
        }
        catch (OperationCanceledException) when (_exiting)
        {
        }
        finally
        {
            _refresh = null;
            if (!_exiting)
            {
                RefreshButton.IsEnabled = true;
                _trayRefresh.Enabled = true;
            }
        }
    }

    private void Render(BatterySnapshot snapshot)
    {
        var measurement = snapshot.CurrentMeasurement;
        bool low = measurement is not null && measurement.Percent < BatteryMonitor.LowBatteryThreshold;
        (string status, string brush) = snapshot.Status switch
        {
            BatteryStatus.Available => ("Подключено", "Accent"),
            BatteryStatus.Disconnected => ("Устройство недоступно", "Muted"),
            BatteryStatus.Error => ("Ошибка чтения", "Warning"),
            _ => ("Нет данных", "Muted")
        };

        PercentText.Text = measurement is null ? "—" : $"{measurement.Percent}%";
        BatteryBar.Value = measurement?.Percent ?? 0;
        BatteryBar.Foreground = (Brush)FindResource(low ? "Warning" : "Accent");
        BatteryBar.Visibility = measurement is null ? Visibility.Hidden : Visibility.Visible;
        StatusText.Text = status;
        StatusText.Foreground = (Brush)FindResource(brush);
        DetailText.Text = snapshot.Detail ?? string.Empty;
        DetailText.Visibility = snapshot.Detail is null ? Visibility.Collapsed : Visibility.Visible;
        WarningText.Visibility = low ? Visibility.Visible : Visibility.Collapsed;
        string time = snapshot.LastSuccessfulMeasurement?.MeasuredAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") ?? "—";
        LastReadingText.Text = $"Последний замер · {time}";
        _tray.Text = measurement is null ? $"PeriPulse · {status}" : $"PeriPulse · {DeviceNameText.Text} {measurement.Percent}%";
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private async Task ExitApplicationAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _timer.Stop();
        _shutdown.Cancel();
        try
        {
            if (_refresh is { } pending)
            {
                await pending;
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!_exiting)
        {
            e.Cancel = true;
            Hide();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _exiting = true;
        _timer.Stop();
        _shutdown.Cancel();
        _shutdown.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        _trayMenu.Dispose();
        base.OnClosed(e);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        int useDarkMode = 1;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref useDarkMode, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
