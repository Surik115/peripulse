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
    private readonly BatteryMonitor _headsetMonitor;
    private readonly HeadsetPollingSettings? _headsetSettings;
    private readonly string _mouseName;
    private readonly string _headsetName;
    private readonly MainWindow _window;
    private readonly TrayIcon _tray;
    private readonly TrayPanel _panel = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _headsetTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Task<BatteryUpdate?>? _refresh;
    private Task<BatteryUpdate?>? _headsetRefresh;
    private bool _exiting;

    public TrayApplication(Application app, IBatteryReader reader, IBatteryReader headset, bool automaticPolling,
        HeadsetPollingSettings? headsetSettings)
    {
        _app = app;
        _monitor = new BatteryMonitor(reader, TimeProvider.System);
        _headsetMonitor = new BatteryMonitor(headset, TimeProvider.System, TimeSpan.FromMinutes(15));
        _headsetSettings = headsetSettings;
        _mouseName = reader.Name;
        _headsetName = headset.Name;
        _window = new MainWindow(automaticPolling, automaticPolling && headsetSettings?.LoadAutomatic() == true);
        _app.MainWindow = _window;
        _tray = new TrayIcon();
        _window.CanHideToTray = _tray.IsAvailable;
        _window.Closed += async (_, _) =>
        {
            if (!_exiting) // fallback if the Shell cannot add the icon
                await ExitAsync();
        };
        _window.RefreshRequested += async () => await RefreshDevicesAsync();
        _window.AutomaticPollingChanged += enabled => _timer.IsEnabled = enabled && !_exiting;
        _window.HeadsetAutomaticPollingChanged += SetHeadsetAutomaticPolling;
        _tray.OpenRequested += _window.ShowFromTray;
        _tray.RefreshRequested += async () => await RefreshDevicesAsync();
        _tray.ExitRequested += () => _app.Dispatcher.BeginInvoke(() => _ = ExitAsync());
        _tray.HoverStarted += ShowPanel;
        _tray.HoverEnded += _panel.Hide;
        _tray.AvailabilityChanged += OnTrayAvailabilityChanged;
        _timer.Tick += async (_, _) => await RefreshAsync(manual: false);
        _headsetTimer.Tick += async (_, _) => await RefreshHeadsetAsync(manual: false);
        _app.Startup += Start;
        _app.SessionEnding += (_, _) => Stop();
        _app.Exit += (_, _) => _tray.Dispose();
        Render();
    }

    private async void Start(object sender, StartupEventArgs e)
    {
        if (!_tray.IsAvailable)
            _window.ShowFromTray();
        if (_window.AutomaticPolling)
            _timer.Start();
        if (_window.HeadsetAutomaticPolling)
        {
            _headsetMonitor.ScheduleNextAutomaticPoll();
            _headsetTimer.Start();
        }
        await RefreshAsync(manual: false);
    }

    private void SetHeadsetAutomaticPolling(bool enabled)
    {
        _window.ShowHeadsetSaveError(_headsetSettings is not null && !_headsetSettings.TrySave(enabled));
        _headsetMonitor.ScheduleNextAutomaticPoll();
        _headsetTimer.IsEnabled = enabled && !_exiting;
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

    private Task RefreshDevicesAsync() => Task.WhenAll(RefreshAsync(manual: true), RefreshHeadsetAsync(manual: true));

    private async Task RefreshAsync(bool manual)
    {
        if (_exiting || _refresh is not null)
            return;

        try
        {
            _refresh = _monitor.RefreshAsync(manual, _shutdown.Token);
            if (!_refresh.IsCompleted)
                UpdateRefreshAvailability();

            var update = await _refresh;
            if (update is null || _exiting)
                return;

            Render();
            if (update.NotifyLowBattery && update.Snapshot.CurrentMeasurement is { } measurement)
                _tray.NotifyLowBattery($"{_mouseName} · {measurement.Percent}%");
        }
        catch (OperationCanceledException) when (_exiting)
        {
        }
        finally
        {
            _refresh = null;
            UpdateRefreshAvailability();
        }
    }

    private async Task RefreshHeadsetAsync(bool manual)
    {
        if (_exiting || _headsetRefresh is not null)
            return;

        try
        {
            _headsetRefresh = _headsetMonitor.RefreshAsync(manual, _shutdown.Token);
            if (!_headsetRefresh.IsCompleted)
                UpdateRefreshAvailability();
            if (await _headsetRefresh is not null && !_exiting)
                Render();
        }
        catch (OperationCanceledException) when (_exiting)
        {
        }
        finally
        {
            _headsetRefresh = null;
            UpdateRefreshAvailability();
        }
    }

    private void UpdateRefreshAvailability()
    {
        if (!_exiting)
            _window.CanRefresh = _tray.CanRefresh = _refresh is null && _headsetRefresh is null;
    }

    private void Render()
    {
        var snapshot = _monitor.Snapshot;
        var cards = DeviceCard.FromSnapshots(_mouseName, snapshot, _headsetName, _headsetMonitor.Snapshot);
        _window.Render(cards, snapshot, _headsetMonitor.Snapshot);
        _panel.Render(cards);
    }

    private async Task ExitAsync()
    {
        if (_exiting)
            return;
        Stop();
        try
        {
            await Task.WhenAll(_refresh ?? Task.CompletedTask, _headsetRefresh ?? Task.CompletedTask);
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
        _headsetTimer.Stop();
        _shutdown.Cancel();
    }

    public void Dispose()
    {
        if (!_exiting)
        {
            _exiting = true;
            _timer.Stop();
            _headsetTimer.Stop();
            _shutdown.Cancel();
        }
        _tray.Dispose();
        _shutdown.Dispose();
    }
}
