using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using AyaneoAir1SToolkit.Core;

namespace AyaneoAir1SToolkit.App;

public static class Program
{
    public static void Main(string[] args)
    {
        App.LaunchOptions = StartupOptions.Parse(args);
        AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    }
}

public sealed class App : Application
{
    internal static StartupOptions LaunchOptions { get; set; } = new(false);

    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var launch = LaunchOptions;
            var window = new MainWindow();
            TrayIcon? trayIcon = null;
            List<PosixSignalRegistration>? signalRegistrations = null;
            var shutdownState = new AppShutdownState();

            void CleanupOnce()
            {
                shutdownState.TryCleanup(() =>
                {
                    window.StopMetricsPolling();
                    trayIcon?.Dispose();
                    trayIcon = null;
                });
            }

            void TryShutdownLifetime()
            {
                try
                {
                    if (desktop.ShutdownMode == ShutdownMode.OnExplicitShutdown)
                        desktop.ShutdownMode = ShutdownMode.OnLastWindowClose;
                }
                catch
                {
                    // The lifetime may already be shutting down.
                }
                try
                {
                    desktop.Shutdown();
                }
                catch
                {
                    // The lifetime may already have completed shutdown.
                }
            }

            void ArmFallbackExit()
            {
                // Last-resort exit if the UI thread cannot complete shutdown promptly
                // (for example during desktop session logout or a stuck dispatcher).
                _ = new System.Threading.Timer(
                    _ => Environment.Exit(0),
                    null,
                    TimeSpan.FromMilliseconds(1500),
                    Timeout.InfiniteTimeSpan);
            }

            void RequestShutdown(bool allowFallback)
            {
                if (!shutdownState.RequestShutdown())
                    return;
                if (allowFallback)
                    ArmFallbackExit();
                if (Dispatcher.UIThread.CheckAccess())
                {
                    CleanupOnce();
                    Dispatcher.UIThread.Post(TryShutdownLifetime);
                }
                else
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        CleanupOnce();
                        TryShutdownLifetime();
                    });
                }
            }

            void HandleSignal(PosixSignalContext context)
            {
                context.Cancel = true;
                RequestShutdown(allowFallback: true);
            }

            var tray = new TrayWindowController(
                showAndActivate: () =>
                {
                    if (shutdownState.IsShutdownRequested)
                        return;
                    if (desktop.MainWindow is null)
                        desktop.MainWindow = window;
                    if (!window.IsVisible)
                        window.Show();
                    if (window.WindowState == WindowState.Minimized)
                        window.WindowState = WindowState.Normal;
                    window.Activate();
                },
                hide: () => window.Hide(),
                quit: () => RequestShutdown(allowFallback: true));

            window.Closing += (_, args) =>
            {
                if (tray.HandleWindowClosing(args.CloseReason))
                    args.Cancel = true;
            };
            try
            {
                using var iconStream = AssetLoader.Open(new Uri("avares://AyaneoAir1SToolkit.App/Assets/tray-icon.png"));
                var showItem = new NativeMenuItem("Show");
                var quitItem = new NativeMenuItem("Quit");
                showItem.Click += (_, _) => tray.ShowFromTray();
                quitItem.Click += (_, _) => tray.Quit();
                var menu = new NativeMenu();
                menu.Items.Add(showItem);
                menu.Items.Add(quitItem);
                var candidate = new TrayIcon
                {
                    Icon = new WindowIcon(iconStream),
                    ToolTipText = "Ayaneo Air 1S Toolkit",
                    Menu = menu,
                    IsVisible = true,
                };
                candidate.Clicked += (_, _) => tray.ShowFromTray();
                TrayIcon.SetIcons(this, new TrayIcons { candidate });
                trayIcon = candidate;
                tray.SetTrayAvailable(true);
            }
            catch (Exception ex)
            {
                // Graceful fallback: without a tray, closing the window exits normally.
                trayIcon?.Dispose();
                trayIcon = null;
                tray.SetTrayAvailable(false);
                Console.Error.WriteLine($"tray unavailable: {ex.Message}");
            }
            desktop.ShutdownRequested += (_, args) =>
            {
                // Never cancel platform/OS shutdown; clean up and exit promptly.
                args.Cancel = false;
                tray.BeginShutdown();
            };
            desktop.Exit += (_, _) =>
            {
                CleanupOnce();
                shutdownState.MarkExitHandled();
                if (signalRegistrations is not null)
                {
                    foreach (var registration in signalRegistrations)
                    {
                        try
                        {
                            registration.Dispose();
                        }
                        catch
                        {
                        }
                    }
                    signalRegistrations = null;
                }
            };
            if (!OperatingSystem.IsWindows())
            {
                try
                {
                    signalRegistrations = new List<PosixSignalRegistration>
                    {
                        PosixSignalRegistration.Create(PosixSignal.SIGTERM, HandleSignal),
                        PosixSignalRegistration.Create(PosixSignal.SIGINT, HandleSignal),
                        PosixSignalRegistration.Create(PosixSignal.SIGHUP, HandleSignal),
                        PosixSignalRegistration.Create(PosixSignal.SIGQUIT, HandleSignal),
                    };
                }
                catch (Exception ex) when (ex is PlatformNotSupportedException or IOException)
                {
                    Console.Error.WriteLine($"signal handlers unavailable: {ex.Message}");
                }
            }
            if (tray.TrayAvailable)
            {
                // Tray exists: keep the process alive while the window is hidden/not yet shown.
                // Shutdown paths explicitly call desktop.Shutdown and never cancel Closing.
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            }
            if (launch.ShouldShowMainWindow(tray.TrayAvailable))
            {
                desktop.MainWindow = window;
            }
            else
            {
                Console.Error.WriteLine("starting minimized in tray (use Show/click tray icon to open)");
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public sealed class MainWindow : Window
{
    private readonly ToolkitViewModel _vm = ToolkitViewModel.CreateDefault();
    private readonly CheckBox _ledOnCheck = new() { Content = "LED" };
    private readonly Slider _brightnessSlider = new() { Minimum = 0, Maximum = 255, Value = 0, Width = 130 };
    private readonly TextBlock _brightnessValue = new() { Width = 32, VerticalAlignment = VerticalAlignment.Center };
    private readonly HsvColorWheel _colorWheel = new() { Width = 120, Height = 120 };
    private readonly TextBox _hexBox = new() { Width = 80, Text = "#000000", Watermark = "#RRGGBB" };
    private readonly Border _colorPreview = new() { Width = 80, Height = 18, Background = new SolidColorBrush(Colors.Black) };
    private readonly CheckBox _sleepOffCheck = new() { Content = "Turn off LED in sleep mode" };
    private readonly Button _applyLedButton = new() { Content = "Apply" };
    private readonly CheckBox _limitEnabledCheck = new() { Content = "Charge Limit" };
    private readonly TextBlock _limitDaemonWarningText = new()
    {
        Text = ToolkitViewModel.LimitInactiveWarning,
        FontSize = 11,
        TextWrapping = TextWrapping.Wrap,
        Foreground = new SolidColorBrush(Color.FromRgb(255, 200, 90)),
        IsVisible = false,
    };
    private readonly TextBox _limitMinBox = new() { Width = 50, Text = "70" };
    private readonly TextBox _limitMaxBox = new() { Width = 50, Text = "80" };
    private readonly Button _applyLimitButton = new() { Content = "Apply" };
    private readonly CheckBox _bypassCheck = new() { Content = "Bypass Charging", IsChecked = false, IsEnabled = false };
    private readonly Button _refreshButton = new() { Content = "Refresh" };
    private readonly TextBlock _messageText = new() { Text = "", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _batteryPercentText = new() { Text = "—" };
    private readonly TextBlock _batteryPowerText = new() { Text = "—" };
    private readonly TextBlock _batteryChargeRateText = new() { Text = "—" };
    private readonly DispatcherTimer _metricsTimer = new() { Interval = TimeSpan.FromSeconds(7) };
    private readonly LedColorSelection _colorSelection = new();
    private bool _updatingControls;
    private bool _metricsRefreshInFlight;

    public MainWindow()
    {
        Title = "Ayaneo Air 1S Toolkit";
        Width = 300;
        MinWidth = 280;
        Height = 500;

        _colorWheel.ColorChanged += (_, color) =>
        {
            if (_updatingControls)
                return;
            _colorSelection.SetColor(color.R, color.G, color.B);
            _hexBox.Text = _colorSelection.Hex;
            UpdateColorPreview();
            _messageText.Text = "";
        };
        _hexBox.TextChanged += (_, _) =>
        {
            if (_updatingControls)
                return;
            if (ColorHex.TryParse(_hexBox.Text, out var red, out var green, out var blue))
            {
                _colorSelection.SetColor(red, green, blue);
                _colorWheel.SetColor(Color.FromRgb((byte)red, (byte)green, (byte)blue));
                UpdateColorPreview();
                _messageText.Text = "";
            }
        };
        _hexBox.LostFocus += (_, _) => CommitHex();
        _hexBox.KeyDown += (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                CommitHex();
            }
        };

        _brightnessSlider.ValueChanged += (_, args) =>
        {
            if (_updatingControls)
                return;
            _brightnessValue.Text = ((int)Math.Round(args.NewValue)).ToString();
        };
        _refreshButton.Click += async (_, _) => await RefreshAsync();
        _applyLedButton.Click += async (_, _) => await ApplyLedAsync();
        _sleepOffCheck.Click += async (_, _) => await ApplySleepModeAsync();
        _applyLimitButton.Click += async (_, _) => await ApplyLimitAsync();
        _limitEnabledCheck.Click += async (_, _) =>
        {
            if (!_updatingControls)
                await ApplyLimitAsync();
        };
        _limitMinBox.KeyDown += async (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                await ApplyLimitAsync();
            }
        };
        _limitMaxBox.KeyDown += async (_, args) =>
        {
            if (args.Key == Key.Enter)
            {
                args.Handled = true;
                await ApplyLimitAsync();
            }
        };
        _bypassCheck.Click += async (_, _) =>
        {
            if (!_updatingControls)
                await ToggleManualChargeAsync();
        };
        _metricsTimer.Tick += async (_, _) => await PollMetricsAsync();

        var panel = new StackPanel { Margin = new Thickness(12), Spacing = 8 };

        // Compact non-focusable 3-column battery metrics header at the very top.
        panel.Children.Add(BuildMetricsHeader());
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { _limitEnabledCheck, _applyLimitButton }
        });
        panel.Children.Add(_limitDaemonWarningText);
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Min", VerticalAlignment = VerticalAlignment.Center },
                _limitMinBox,
                new TextBlock { Text = "Max", VerticalAlignment = VerticalAlignment.Center },
                _limitMaxBox
            }
        });

        panel.Children.Add(_bypassCheck);

        panel.Children.Add(_ledOnCheck);
        var brightnessRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Brightness", VerticalAlignment = VerticalAlignment.Center },
                _brightnessSlider,
                _brightnessValue
            }
        };
        panel.Children.Add(brightnessRow);
        var colorRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Color", VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 4, 0, 0) },
                _colorWheel,
                new StackPanel
                {
                    Spacing = 6,
                    Children = { _hexBox, _colorPreview }
                }
            }
        };
        panel.Children.Add(colorRow);
        panel.Children.Add(_sleepOffCheck);
        panel.Children.Add(_applyLedButton);

        panel.Children.Add(_refreshButton);
        panel.Children.Add(_messageText);

        Content = new ScrollViewer { Content = panel };
        Opened += async (_, _) =>
        {
            _metricsTimer.Start();
            await RefreshAsync();
        };
        Closed += (_, _) => _metricsTimer.Stop();
    }

    public void StopMetricsPolling() => _metricsTimer.Stop();

    private Border BuildMetricsHeader()
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
        };
        AddMetricColumn(grid, 0, "Battery", _batteryPercentText, BatteryMetrics.BatteryTooltip);
        AddMetricColumn(grid, 1, "BMS power", _batteryPowerText, BatteryMetrics.PowerTooltip);
        AddMetricColumn(grid, 2, "Charge rate", _batteryChargeRateText, BatteryMetrics.ChargeRateTooltip);
        var header = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(45, 0, 0, 0)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(4, 4, 4, 4),
            Child = grid,
        };
        ToolTip.SetTip(header, "BMS battery metrics — not wall input. Power is BMS battery power (power_now); charge rate is derived from BMS power/energy and kernel status (sign follows kernel status, can be misleading if adapter underpowered).");
        return header;
    }

    private static void AddMetricColumn(Grid grid, int column, string label, TextBlock value, string tooltip)
    {
        value.FontSize = 13;
        value.FontWeight = FontWeight.SemiBold;
        value.HorizontalAlignment = HorizontalAlignment.Center;
        value.TextAlignment = TextAlignment.Center;
        value.TextTrimming = TextTrimming.CharacterEllipsis;
        value.Margin = new Thickness(2, 0, 2, 0);
        var labelBlock = new TextBlock
        {
            Text = label,
            FontSize = 10,
            Opacity = 0.78,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var stack = new StackPanel
        {
            Spacing = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Children = { labelBlock, value },
        };
        ToolTip.SetTip(stack, tooltip);
        Grid.SetColumn(stack, column);
        grid.Children.Add(stack);
    }

    private async Task PollMetricsAsync()
    {
        if (_metricsRefreshInFlight)
            return;
        _metricsRefreshInFlight = true;
        try
        {
            var result = await _vm.RefreshMetricsAsync();
            if (result.Success)
                UpdatePollingUi();
        }
        finally
        {
            _metricsRefreshInFlight = false;
        }
    }

    private void UpdateMetricsUi()
    {
        _batteryPercentText.Text = _vm.BatteryPercentText;
        _batteryPowerText.Text = _vm.BatteryPowerText;
        _batteryChargeRateText.Text = _vm.BatteryChargeRateText;
        _limitDaemonWarningText.Text = _vm.LimitDaemonWarning;
        _limitDaemonWarningText.IsVisible = _vm.ShowLimitDaemonWarning;
    }

    private void UpdateColorPreview()
    {
        _colorPreview.Background = new SolidColorBrush(Color.FromRgb(
            (byte)_colorSelection.Red,
            (byte)_colorSelection.Green,
            (byte)_colorSelection.Blue));
    }

    private bool CommitHex()
    {
        if (!_colorSelection.SetFromHex(_hexBox.Text))
        {
            _messageText.Text = _colorSelection.Error ?? "invalid-color";
            return false;
        }
        _updatingControls = true;
        _hexBox.Text = _colorSelection.Hex;
        _colorWheel.SetColor(Color.FromRgb(
            (byte)_colorSelection.Red,
            (byte)_colorSelection.Green,
            (byte)_colorSelection.Blue));
        _updatingControls = false;
        UpdateColorPreview();
        _messageText.Text = "";
        return true;
    }

    private async Task RefreshAsync()
    {
        var result = await _vm.RefreshAsync();
        UpdateUi(UiSyncContext.InitialOrExplicitRefresh);
        if (!result.Success)
            _messageText.Text = FormatError(result);
        else if (_vm.StatusError == "")
            _messageText.Text = "";
    }

    private async Task ApplyLedAsync()
    {
        if (!CommitHex())
            return;
        var brightness = (int)Math.Round(_brightnessSlider.Value);
        var result = await _vm.ApplyLedAsync(_ledOnCheck.IsChecked == true, brightness, _colorSelection.Red, _colorSelection.Green, _colorSelection.Blue);
        UpdateUi(UiSyncContext.LedApply);
        _messageText.Text = result.Success ? _vm.LastOperationMessage : FormatError(result);
    }

    private async Task ApplySleepModeAsync()
    {
        var result = await _vm.SetLedSuspendModeAsync(_sleepOffCheck.IsChecked == true);
        UpdateUi(UiSyncContext.SleepModeToggle);
        _messageText.Text = result.Success ? _vm.LastOperationMessage : FormatError(result);
    }

    private async Task ApplyLimitAsync()
    {
        if (!int.TryParse(_limitMinBox.Text, out var min) || !int.TryParse(_limitMaxBox.Text, out var max))
        {
            UpdateUi(UiSyncContext.LimitApplyFailure);
            _messageText.Text = "invalid-thresholds: Min/Max must be integers";
            return;
        }
        var result = await _vm.ApplyLimitAsync(_limitEnabledCheck.IsChecked == true, max, min);
        // Success syncs persisted custom thresholds; errors preserve entered min/max.
        UpdateUi(result.Success ? UiSyncContext.LimitApplySuccess : UiSyncContext.LimitApplyFailure);
        _messageText.Text = result.Success ? _vm.LastOperationMessage : FormatError(result);
    }

    private async Task ToggleManualChargeAsync()
    {
        if (!_vm.CanChangeManualCharge)
        {
            UpdateUi(UiSyncContext.ManualChargeToggle);
            return;
        }
        var target = _bypassCheck.IsChecked == true ? ChargeMode.InhibitCharge : ChargeMode.Auto;
        var result = await _vm.SetManualChargeAsync(target);
        UpdateUi(UiSyncContext.ManualChargeToggle);
        _messageText.Text = result.Success ? _vm.LastOperationMessage : FormatError(result);
    }

    private static string FormatError(UiOperationResult result) =>
        result.ErrorCode is null ? result.Message ?? "error" : $"{result.ErrorCode}: {result.Message}";

    private void SyncLimitControlStates()
    {
        _limitEnabledCheck.IsEnabled = _vm.CanUseLimit;
        _limitEnabledCheck.IsChecked = _vm.LimitEnabled;
        _limitMinBox.IsEnabled = _vm.CanUseLimit;
        _limitMaxBox.IsEnabled = _vm.CanUseLimit;
        _applyLimitButton.IsEnabled = _vm.CanUseLimit;
        _bypassCheck.IsEnabled = _vm.CanChangeManualCharge;
        _bypassCheck.IsChecked = _vm.CurrentChargeMode == ChargeMode.InhibitCharge;
        ToolTip.SetTip(_bypassCheck, _vm.ManualBypassGateText);
    }

    private void UpdatePollingUi()
    {
        _updatingControls = true;
        UpdateMetricsUi();
        SyncLimitControlStates();
        _updatingControls = false;
    }

    private void UpdateUi(UiSyncContext context)
    {
        _updatingControls = true;
        UpdateMetricsUi();
        if (UiSyncPolicy.SyncLedFormValues(context) && _vm.LedAvailable)
        {
            _ledOnCheck.IsChecked = _vm.LedBrightness > 0;
            _brightnessSlider.Maximum = _vm.LedMaxBrightness;
            _brightnessSlider.Value = _vm.LedBrightness;
            _brightnessValue.Text = _vm.LedBrightness.ToString();
            _colorSelection.SetColor(_vm.LedColor.Red, _vm.LedColor.Green, _vm.LedColor.Blue);
            _hexBox.Text = _colorSelection.Hex;
            _colorWheel.SetColor(Color.FromRgb(
                (byte)_colorSelection.Red,
                (byte)_colorSelection.Green,
                (byte)_colorSelection.Blue));
            UpdateColorPreview();
            _sleepOffCheck.IsChecked = _vm.LedCurrentSuspendMode == "off";
        }
        _ledOnCheck.IsEnabled = _vm.CanUseLed;
        _brightnessSlider.IsEnabled = _vm.CanUseLed;
        _colorWheel.IsEnabled = _vm.CanUseLed;
        _hexBox.IsEnabled = _vm.CanUseLed;
        _applyLedButton.IsEnabled = _vm.CanUseLed;
        _sleepOffCheck.IsEnabled = _vm.CanUseLed && _vm.SuspendModeControlEnabled;
        ToolTip.SetTip(_sleepOffCheck, _vm.SuspendModeControlEnabled
            ? "Checked: off; unchecked: oem"
            : _vm.LedSuspendModesText);

        SyncLimitControlStates();
        if (UiSyncPolicy.SyncLimitThresholds(context))
        {
            _limitMinBox.Text = _vm.LimitLowerPercent.ToString();
            _limitMaxBox.Text = _vm.LimitUpperPercent.ToString();
        }
        _messageText.Text = _vm.StatusError == "" ? _messageText.Text : _vm.StatusError;
        _updatingControls = false;
    }
}
