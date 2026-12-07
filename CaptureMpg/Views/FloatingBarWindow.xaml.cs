using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using CaptureMpg.Services;
using WpfCheckBox = System.Windows.Controls.CheckBox;

namespace CaptureMpg.Views;

public partial class FloatingBarWindow : Window
{
    private const int HotkeyAreaCaptureId = 9001;
    private const int HotkeyRecordToggleId = 9002;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const int WmHotkey = 0x0312;

    private readonly ScreenRecorderService _recorder = new();
    private readonly List<(WpfCheckBox CheckBox, MonitorInfo Monitor)> _monitorChecks = [];
    private readonly List<(WpfCheckBox CheckBox, AudioDeviceInfo Device)> _inputDeviceChecks = [];

    private HwndSource? _hwndSource;
    private System.Windows.Forms.NotifyIcon? _trayIcon;
    private DispatcherTimer? _recordTimer;
    private DispatcherTimer? _toastTimer;
    private DateTime _recordStartTime;
    private string? _lastSavedPath;
    private bool _allowClose;

    public FloatingBarWindow()
    {
        InitializeComponent();
        SetupTrayIcon();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        // Position floating bar cleanly near top-center of primary work area
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - ActualWidth) / 2;
        Top = workArea.Top + 18;

        var helper = new WindowInteropHelper(this);
        _hwndSource = HwndSource.FromHwnd(helper.Handle);
        _hwndSource?.AddHook(WndProc);

        RegisterHotKey(helper.Handle, HotkeyAreaCaptureId, ModControl | ModShift, (uint)System.Windows.Forms.Keys.A);
        RegisterHotKey(helper.Handle, HotkeyRecordToggleId, ModControl | ModShift, (uint)System.Windows.Forms.Keys.R);

        RefreshCaptureDevices();
    }

    private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (_hwndSource is not null)
        {
            UnregisterHotKey(_hwndSource.Handle, HotkeyAreaCaptureId);
            UnregisterHotKey(_hwndSource.Handle, HotkeyRecordToggleId);
            _hwndSource.RemoveHook(WndProc);
        }

        _recorder.Dispose();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyAreaCaptureId)
            {
                handled = true;
                Dispatcher.InvokeAsync(CaptureAreaFlow);
            }
            else if (id == HotkeyRecordToggleId)
            {
                handled = true;
                Dispatcher.InvokeAsync(ToggleRecordingHotkeyFlow);
            }
        }
        return IntPtr.Zero;
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new System.Windows.Forms.NotifyIcon
        {
            Text = "CaptureMpg — Captura y grabación local",
            Icon = CreateAppIcon(),
            Visible = true
        };

        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Capturar área (Ctrl+Shift+A)", null, (_, _) => Dispatcher.Invoke(CaptureAreaFlow));
        menu.Items.Add("Capturar pantalla completa", null, (_, _) => Dispatcher.Invoke(CaptureFullScreenFlow));
        menu.Items.Add("Configurar / Grabar MPG (Ctrl+Shift+R)", null, (_, _) => Dispatcher.Invoke(() =>
        {
            ShowBar();
            RecordingDrawer.Visibility = Visibility.Visible;
            RefreshCaptureDevices();
        }));
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Mostrar barra flotante", null, (_, _) => Dispatcher.Invoke(ShowBar));
        menu.Items.Add("Salir", null, (_, _) => Dispatcher.Invoke(ExitApplication));

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowBar);
    }

    private static System.Drawing.Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var bg = new SolidBrush(Color.FromArgb(255, 15, 23, 42));
        using var accent = new SolidBrush(Color.FromArgb(255, 56, 189, 248));
        using var rec = new SolidBrush(Color.FromArgb(255, 239, 68, 68));
        g.FillEllipse(bg, 1, 1, 30, 30);
        g.DrawRectangle(new Pen(accent, 2.5f), 7, 8, 18, 14);
        g.FillEllipse(rec, 19, 17, 7, 7);
        return System.Drawing.Icon.FromHandle(bmp.GetHicon());
    }

    private void ShowBar()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void Bar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void BtnCaptureArea_Click(object sender, RoutedEventArgs e) => CaptureAreaFlow();

    private void BtnCaptureScreen_Click(object sender, RoutedEventArgs e) => CaptureFullScreenFlow();

    private async void CaptureAreaFlow()
    {
        bool wasVisible = IsVisible;
        try
        {
            RecordingDrawer.Visibility = Visibility.Collapsed;
            Hide();
            await Task.Delay(180); // Let DWM finish hiding the floating bar before grabbing desktop

            var virtualBounds = ScreenCaptureService.GetVirtualScreenBounds();
            using var frozen = ScreenCaptureService.CaptureVirtualScreen();
            using var selector = new RegionSelectorForm(frozen, virtualBounds);

            if (selector.ShowDialog() == System.Windows.Forms.DialogResult.OK &&
                selector.SelectedPhysicalBounds is { } sel)
            {
                using var cropped = ScreenCaptureService.CropBitmap(frozen, sel);
                var editor = new AnnotationEditorWindow(cropped);
                editor.Show();
                editor.Activate();
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"No se pudo capturar el área de pantalla:\n{ex.Message}",
                "CaptureMpg",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            if (wasVisible) ShowBar();
        }
    }

    private async void CaptureFullScreenFlow()
    {
        bool wasVisible = IsVisible;
        try
        {
            RecordingDrawer.Visibility = Visibility.Collapsed;
            Hide();
            await Task.Delay(180);

            var monitors = ScreenCaptureService.GetMonitors();
            var target = monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
            using var fullBmp = ScreenCaptureService.CaptureMonitor(target);

            var editor = new AnnotationEditorWindow(fullBmp);
            editor.Show();
            editor.Activate();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"No se pudo capturar la pantalla:\n{ex.Message}",
                "CaptureMpg",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            if (wasVisible) ShowBar();
        }
    }

    private void BtnToggleRecordPanel_Click(object sender, RoutedEventArgs e)
    {
        if (RecordingDrawer.Visibility == Visibility.Visible)
        {
            RecordingDrawer.Visibility = Visibility.Collapsed;
        }
        else
        {
            RefreshCaptureDevices();
            RecordingDrawer.Visibility = Visibility.Visible;
        }
    }

    private void BtnRefreshDevices_Click(object sender, RoutedEventArgs e) => RefreshCaptureDevices();

    private void RefreshCaptureDevices()
    {
        // Monitors
        _monitorChecks.Clear();
        MonitorsListPanel.Children.Clear();
        var monitors = ScreenCaptureService.GetMonitors();
        foreach (var mon in monitors)
        {
            var cb = new WpfCheckBox
            {
                Content = mon.DisplayName,
                IsChecked = mon.IsPrimary || monitors.Count == 1,
                Foreground = System.Windows.Media.Brushes.White,
                FontSize = 12.5,
                Margin = new Thickness(0, 2, 0, 2)
            };
            _monitorChecks.Add((cb, mon));
            MonitorsListPanel.Children.Add(cb);
        }

        // Output devices (for system loopback)
        var outputs = WasapiAudioService.ListOutputDevices();
        CmbOutputDevices.Items.Clear();
        CmbOutputDevices.Items.Add(new AudioDeviceOption(null, "Dispositivo de salida predeterminado"));
        foreach (var o in outputs)
        {
            var label = o.IsDefault ? $"{o.FriendlyName} (Predeterminado)" : o.FriendlyName;
            CmbOutputDevices.Items.Add(new AudioDeviceOption(o.Id, label));
        }
        CmbOutputDevices.SelectedIndex = 0;

        // Input devices (microphones / line-in)
        _inputDeviceChecks.Clear();
        InputDevicesListPanel.Children.Clear();
        var inputs = WasapiAudioService.ListInputDevices();
        if (inputs.Count == 0)
        {
            InputDevicesListPanel.Children.Add(new TextBlock
            {
                Text = "No se detectaron micrófonos activos.",
                Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(148, 163, 184)),
                FontSize = 12
            });
        }
        else
        {
            foreach (var dev in inputs)
            {
                var cb = new WpfCheckBox
                {
                    Content = dev.IsDefault ? $"{dev.FriendlyName} (Predeterminado)" : dev.FriendlyName,
                    IsChecked = dev.IsDefault,
                    Foreground = System.Windows.Media.Brushes.White,
                    FontSize = 12.5,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                _inputDeviceChecks.Add((cb, dev));
                InputDevicesListPanel.Children.Add(cb);
            }
        }
    }

    private void BtnStartMpgRecording_Click(object sender, RoutedEventArgs e)
    {
        StartMpgRecording();
    }

    private async void ToggleRecordingHotkeyFlow()
    {
        if (_recorder.IsRecording)
        {
            await StopMpgRecordingAsync();
        }
        else
        {
            ShowBar();
            RefreshCaptureDevices();
            StartMpgRecording();
        }
    }

    private void StartMpgRecording()
    {
        var selectedMonitors = _monitorChecks
            .Where(x => x.CheckBox.IsChecked == true)
            .Select(x => x.Monitor)
            .ToList();

        if (selectedMonitors.Count == 0)
        {
            System.Windows.MessageBox.Show(
                "Selecciona al menos un monitor para grabar.",
                "CaptureMpg",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var selectedInputs = _inputDeviceChecks
            .Where(x => x.CheckBox.IsChecked == true)
            .Select(x => x.Device)
            .ToList();

        string? selectedOutputId = (CmbOutputDevices.SelectedItem as AudioDeviceOption)?.Id;
        bool captureSystem = ChkSystemAudio.IsChecked == true;

        string folder = ScreenCaptureService.GetDefaultRecordingsFolder();
        string outputMpg = Path.Combine(folder, $"CaptureMpg_{DateTime.Now:yyyyMMdd_HHmmss}.mpg");

        try
        {
            var options = new RecordingOptions(
                selectedMonitors,
                captureSystem,
                selectedOutputId,
                selectedInputs,
                outputMpg);

            _recorder.Start(options);

            RecordingDrawer.Visibility = Visibility.Collapsed;
            PanelIdleRecord.Visibility = Visibility.Collapsed;
            PanelActiveRecord.Visibility = Visibility.Visible;

            _recordStartTime = DateTime.UtcNow;
            TxtRecordTimer.Text = "00:00";
            _recordTimer?.Stop();
            _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _recordTimer.Tick += (_, _) =>
            {
                var elapsed = DateTime.UtcNow - _recordStartTime;
                TxtRecordTimer.Text = elapsed.ToString(@"mm\:ss");
            };
            _recordTimer.Start();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"No se pudo iniciar la grabación MPG:\n{ex.Message}",
                "CaptureMpg",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }

    private async void BtnStopRecord_Click(object sender, RoutedEventArgs e)
    {
        await StopMpgRecordingAsync();
    }

    private async Task StopMpgRecordingAsync()
    {
        if (!_recorder.IsRecording) return;

        BtnStopRecord.IsEnabled = false;
        BtnStopRecord.Content = "Guardando MPG…";
        _recordTimer?.Stop();

        try
        {
            string mpgPath = await _recorder.StopAsync();
            _lastSavedPath = mpgPath;
            ShowBarToast($"✓ Video MPG guardado: {Path.GetFileName(mpgPath)} (clic para abrir)");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Error al finalizar el video MPG:\n{ex.Message}",
                "CaptureMpg",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
        finally
        {
            BtnStopRecord.Content = "⏹ Detener MPG";
            BtnStopRecord.IsEnabled = true;
            PanelActiveRecord.Visibility = Visibility.Collapsed;
            PanelIdleRecord.Visibility = Visibility.Visible;
        }
    }

    private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
    {
        string target = !string.IsNullOrEmpty(_lastSavedPath) && File.Exists(_lastSavedPath)
            ? Path.GetDirectoryName(_lastSavedPath)!
            : ScreenCaptureService.GetDefaultRecordingsFolder();
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{target}\"") { UseShellExecute = true });
    }

    private void BarToast_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!string.IsNullOrEmpty(_lastSavedPath) && File.Exists(_lastSavedPath))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_lastSavedPath}\"") { UseShellExecute = true });
        }
    }

    private void ShowBarToast(string message)
    {
        BarToastText.Text = message;
        BarToast.Visibility = Visibility.Visible;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            BarToast.Visibility = Visibility.Collapsed;
        };
        _toastTimer.Start();
    }

    private void BtnMinimizeToTray_Click(object sender, RoutedEventArgs e)
    {
        RecordingDrawer.Visibility = Visibility.Collapsed;
        Hide();
    }

    private void BtnExit_Click(object sender, RoutedEventArgs e) => ExitApplication();

    private void ExitApplication()
    {
        _allowClose = true;
        Close();
        System.Windows.Application.Current.Shutdown();
    }

    private sealed record AudioDeviceOption(string? Id, string Label)
    {
        public override string ToString() => Label;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
