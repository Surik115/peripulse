using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using PeriPulse.Devices;
using PeriPulse.Monitoring;

namespace PeriPulse.Desktop;

internal sealed class TrayApplication : IDisposable
{
    private readonly Application _app;
    private readonly BatteryMonitor _monitor;
    private readonly string _mouseName;
    private readonly MainWindow _window;
    private readonly TrayIcon _tray;
    private readonly TrayPanel _panel = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Task<BatteryUpdate?>? _refresh;
    private bool _exiting;

    public TrayApplication(Application app, IBatteryReader reader, bool automaticPolling)
    {
        _app = app;
        _monitor = new BatteryMonitor(reader, TimeProvider.System);
        _mouseName = reader.Name;
        _window = new MainWindow(automaticPolling);
        _app.MainWindow = _window;
        _tray = new TrayIcon();
        _window.CanHideToTray = _tray.IsAvailable;
        _window.Closed += (_, _) =>
        {
            if (!_exiting) // fallback if the Shell cannot add the icon
            {
                Stop();
                _app.Shutdown();
            }
        };
        _window.RefreshRequested += async () => await RefreshAsync(manual: true);
        _window.AutomaticPollingChanged += enabled => _timer.IsEnabled = enabled && !_exiting;
        _tray.OpenRequested += _window.ShowFromTray;
        _tray.RefreshRequested += async () => await RefreshAsync(manual: true);
        _tray.ExitRequested += () => _app.Dispatcher.BeginInvoke(() => _ = ExitAsync());
        _tray.HoverStarted += ShowPanel;
        _tray.HoverEnded += _panel.Hide;
        _tray.AvailabilityChanged += OnTrayAvailabilityChanged;
        _timer.Tick += async (_, _) => await RefreshAsync(manual: false);
        _app.Startup += Start;
        _app.SessionEnding += (_, _) => Stop();
        _app.Exit += (_, _) => _tray.Dispose();
        Render(_monitor.Snapshot);
    }

    private async void Start(object sender, StartupEventArgs e)
    {
        if (!_tray.IsAvailable)
            _window.ShowFromTray();
        if (_window.AutomaticPolling)
            _timer.Start();
        await RefreshAsync(manual: false);
    }

    private void OnTrayAvailabilityChanged()
    {
        _window.CanHideToTray = !_exiting && _tray.IsAvailable;
        if (!_exiting && !_tray.IsAvailable)
            _window.ShowFromTray();
    }

    private void ShowPanel(Rectangle icon)
    {
        // Render only from the shared snapshot, delivered by startup and completed polls.
        if (!_exiting)
            _panel.ShowBy(icon);
    }

    private async Task RefreshAsync(bool manual)
    {
        if (_exiting || _refresh is not null)
            return;

        try
        {
            _refresh = _monitor.RefreshAsync(manual, _shutdown.Token);
            if (!_refresh.IsCompleted)
                _window.CanRefresh = _tray.CanRefresh = false;

            var update = await _refresh;
            if (update is null || _exiting)
                return;

            Render(update.Snapshot);
            if (update.NotifyLowBattery && update.Snapshot.CurrentMeasurement is { } measurement)
                _tray.NotifyLowBattery($"{_mouseName} · {measurement.Percent}%");
        }
        catch (OperationCanceledException) when (_exiting)
        {
        }
        finally
        {
            _refresh = null;
            if (!_exiting)
                _window.CanRefresh = _tray.CanRefresh = true;
        }
    }

    private void Render(BatterySnapshot snapshot)
    {
        var cards = DeviceCard.FromSnapshot(_mouseName, snapshot);
        _window.Render(cards, snapshot);
        _panel.Render(cards);
    }

    private async Task ExitAsync()
    {
        if (_exiting)
            return;
        Stop();
        try
        {
            if (_refresh is { } pending)
                await pending;
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _app.Shutdown();
        }
    }

    private void Stop()
    {
        if (_exiting)
            return;
        _exiting = true;
        _window.CanHideToTray = false;
        _panel.Hide();
        _timer.Stop();
        _shutdown.Cancel();
    }

    public void Dispose()
    {
        if (!_exiting)
        {
            _exiting = true;
            _timer.Stop();
            _shutdown.Cancel();
        }
        _tray.Dispose();
        _shutdown.Dispose();
    }
}
