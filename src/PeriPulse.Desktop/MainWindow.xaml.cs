using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using PeriPulse.Devices;

namespace PeriPulse.Desktop;

public partial class MainWindow : Window
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmCaptionColor = 35;
    private const int DwmTextColor = 36;

    internal MainWindow(bool automaticPolling, bool headsetAutomaticPolling)
    {
        InitializeComponent();
        AutomaticPollingBox.IsChecked = automaticPolling;
        AutomaticPollingBox.IsEnabled = automaticPolling;
        HeadsetAutomaticPollingBox.IsChecked = headsetAutomaticPolling;
        HeadsetAutomaticPollingBox.IsEnabled = automaticPolling;
    }

    internal event Action? RefreshRequested;
    internal event Action<bool>? AutomaticPollingChanged;
    internal event Action<bool>? HeadsetAutomaticPollingChanged;
    internal bool AutomaticPolling => AutomaticPollingBox.IsChecked == true;
    internal bool HeadsetAutomaticPolling => HeadsetAutomaticPollingBox.IsChecked == true;
    internal bool CanHideToTray { get; set; }
    internal bool CanRefresh { set => RefreshButton.IsEnabled = value; }

    internal void Render(IReadOnlyList<DeviceCard> cards, BatterySnapshot snapshot, BatterySnapshot headset)
    {
        Cards.ItemsSource = cards;
        DetailText.Text = snapshot.Detail ?? string.Empty;
        DetailText.Visibility = snapshot.Detail is null ? Visibility.Collapsed : Visibility.Visible;
        WarningText.Visibility = cards[0] is { HasCharge: true, Tone: ChargeTone.Warning } ? Visibility.Visible : Visibility.Collapsed;
        string time = snapshot.LastSuccessfulMeasurement?.MeasuredAt.ToLocalTime().ToString("dd.MM.yyyy HH:mm:ss") ?? "—";
        LastReadingText.Text = $"Последний замер R5 Ultra · {time}";
        HeadsetDetailText.Text = headset.Status == BatteryStatus.Error ? headset.Detail : string.Empty;
        HeadsetDetailText.Visibility = string.IsNullOrEmpty(HeadsetDetailText.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void ShowHeadsetSaveError(bool show) => HeadsetSaveError.Visibility = show ? Visibility.Visible : Visibility.Collapsed;

    internal void ShowFromTray()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        if (!IsActive)
            Activate();
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void AutomaticPolling_Changed(object sender, RoutedEventArgs e) => AutomaticPollingChanged?.Invoke(AutomaticPolling);
    private void HeadsetAutomaticPolling_Changed(object sender, RoutedEventArgs e) => HeadsetAutomaticPollingChanged?.Invoke(HeadsetAutomaticPolling);

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (CanHideToTray)
        {
            e.Cancel = true;
            Hide();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (SystemParameters.HighContrast)
            return;

        nint window = new WindowInteropHelper(this).Handle;
        int useDarkMode = 1;
        _ = DwmSetWindowAttribute(window, DwmUseImmersiveDarkMode, ref useDarkMode, sizeof(int));

        int caption = ToColorRef(((SolidColorBrush)Background).Color);
        int text = ToColorRef(((SolidColorBrush)Foreground).Color);
        _ = DwmSetWindowAttribute(window, DwmCaptionColor, ref caption, sizeof(int));
        _ = DwmSetWindowAttribute(window, DwmTextColor, ref text, sizeof(int));
    }

    private static int ToColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
