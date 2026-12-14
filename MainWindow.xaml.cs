using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ClickForge;

public partial class MainWindow : Window
{
    private const int HotkeyToggle = 0xC101;
    private const int HotkeyStop = 0xC102;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkF6 = 0x75;
    private const uint VkF7 = 0x76;

    private CancellationTokenSource? _runCts;
    private long _clickCount;
    private readonly Queue<DateTime> _recentClicks = new();
    private HwndSource? _source;
    private readonly string _settingsPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ClickForge", "settings.json");

    public MainWindow()
    {
        InitializeComponent();
        LoadSettings();
        SourceInitialized += (_, _) => RegisterHotkeys();
        Closed += (_, _) =>
        {
            _runCts?.Cancel();
            UnregisterHotkeys();
            SaveSettings();
        };
    }

    private void RegisterHotkeys()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(handle);
        _source?.AddHook(WndProc);

        bool toggleRegistered = RegisterHotKey(handle, HotkeyToggle, ModNoRepeat, VkF6);
        bool stopRegistered = RegisterHotKey(handle, HotkeyStop, ModNoRepeat, VkF7);
        if (!toggleRegistered || !stopRegistered)
            FooterMessage.Text = "A hotkey is already in use by another application";
    }

    private void UnregisterHotkeys()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        UnregisterHotKey(handle, HotkeyToggle);
        UnregisterHotKey(handle, HotkeyStop);
        _source?.RemoveHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WmHotkey = 0x0312;
        if (msg != WmHotkey) return IntPtr.Zero;

        switch (wParam.ToInt32())
        {
            case HotkeyToggle:
                if (_runCts is null) _ = StartClickingAsync();
                else StopClicking();
                handled = true;
                break;
            case HotkeyStop:
                StopClicking();
                FooterMessage.Text = "Emergency stop activated";
                handled = true;
                break;
        }
        return IntPtr.Zero;
    }

    private async void Start_Click(object sender, RoutedEventArgs e) => await StartClickingAsync();
    private void Stop_Click(object sender, RoutedEventArgs e) => StopClicking();

    private async Task StartClickingAsync()
    {
        if (_runCts is not null) return;

        if (!int.TryParse(IntervalBox.Text, out int interval) || interval < 1 || interval > 60000)
        {
            MessageBox.Show("Enter an interval between 1 and 60000 milliseconds.",
                "Invalid interval", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        long limit = long.MaxValue;
        if (LimitCheck.IsChecked == true &&
            (!long.TryParse(LimitBox.Text, out limit) || limit < 1))
        {
            MessageBox.Show("Enter a click limit greater than zero.",
                "Invalid click limit", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        bool fixedPosition = FixedPositionRadio.IsChecked == true;
        int x = 0, y = 0;
        if (fixedPosition &&
            (!int.TryParse(XBox.Text, out x) || !int.TryParse(YBox.Text, out y)))
        {
            MessageBox.Show("Enter valid X and Y screen coordinates.",
                "Invalid coordinates", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        MouseButton button = MouseButtonBox.SelectedIndex switch
        {
            1 => MouseButton.Right,
            2 => MouseButton.Middle,
            _ => MouseButton.Left
        };

        var cts = new CancellationTokenSource();
        _runCts = cts;
        SetRunningUi(true);
        FooterMessage.Text = "Clicking";

        try
        {
            await Task.Run(async () =>
            {
                while (!cts.Token.IsCancellationRequested &&
                       Interlocked.Read(ref _clickCount) < limit)
                {
                    if (fixedPosition) ClickAt(x, y, button);
                    else SendMouseClick(button);

                    Interlocked.Increment(ref _clickCount);
                    await Dispatcher.InvokeAsync(UpdateStats);
                    await Task.Delay(interval, cts.Token);
                }
            }, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Normal stop path.
        }
        finally
        {
            if (ReferenceEquals(_runCts, cts))
            {
                _runCts = null;
                SetRunningUi(false);
                FooterMessage.Text = Interlocked.Read(ref _clickCount) >= limit
                    ? "Click limit reached" : "Stopped";
            }
            cts.Dispose();
        }
    }

    private void StopClicking()
    {
        if (_runCts is null) return;
        _runCts.Cancel();
        FooterMessage.Text = "Stopping...";
    }

    private void SetRunningUi(bool running)
    {
        StartButton.IsEnabled = !running;
        StopButton.IsEnabled = running;
        StatusText.Text = running ? "RUNNING" : "IDLE";
        StatusText.Foreground = running
            ? new SolidColorBrush(Color.FromRgb(190, 255, 205))
            : new SolidColorBrush(Color.FromRgb(189, 180, 202));
        StatusDot.Fill = running
            ? new SolidColorBrush(Color.FromRgb(65, 210, 125))
            : new SolidColorBrush(Color.FromRgb(119, 112, 128));
    }

    private void UpdateStats()
    {
        ClickCountText.Text = Interlocked.Read(ref _clickCount).ToString("N0");
        DateTime now = DateTime.UtcNow;
        _recentClicks.Enqueue(now);
        while (_recentClicks.Count > 0 && (now - _recentClicks.Peek()).TotalSeconds > 1)
            _recentClicks.Dequeue();
        CpsText.Text = _recentClicks.Count.ToString("0.0");
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (_runCts is not null) return;
        Interlocked.Exchange(ref _clickCount, 0);
        _recentClicks.Clear();
        ClickCountText.Text = "0";
        CpsText.Text = "0.0";
        FooterMessage.Text = "Counter reset";
    }

    private void PositionChanged(object sender, RoutedEventArgs e)
    {
        if (CoordinatesPanel is not null)
            CoordinatesPanel.IsEnabled = FixedPositionRadio.IsChecked == true;
    }

    private void LimitChanged(object sender, RoutedEventArgs e)
    {
        if (LimitPanel is not null)
            LimitPanel.IsEnabled = LimitCheck.IsChecked == true;
    }

    private void CapturePosition_Click(object sender, RoutedEventArgs e)
    {
        if (GetCursorPos(out POINT point))
        {
            XBox.Text = point.X.ToString();
            YBox.Text = point.Y.ToString();
            FooterMessage.Text = $"Captured position: {point.X}, {point.Y}";
        }
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return;
            AppSettings? settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsPath));
            if (settings is null) return;

            MouseButtonBox.SelectedIndex = Math.Clamp(settings.MouseButton, 0, 2);
            IntervalBox.Text = settings.Interval.ToString();
            CurrentPositionRadio.IsChecked = !settings.FixedPosition;
            FixedPositionRadio.IsChecked = settings.FixedPosition;
            XBox.Text = settings.X.ToString();
            YBox.Text = settings.Y.ToString();
            LimitCheck.IsChecked = settings.UseLimit;
            LimitBox.Text = settings.Limit.ToString();
        }
        catch
        {
            FooterMessage.Text = "Previous settings could not be loaded";
        }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            var settings = new AppSettings
            {
                MouseButton = MouseButtonBox.SelectedIndex,
                Interval = int.TryParse(IntervalBox.Text, out int interval) ? interval : 100,
                FixedPosition = FixedPositionRadio.IsChecked == true,
                X = int.TryParse(XBox.Text, out int x) ? x : 0,
                Y = int.TryParse(YBox.Text, out int y) ? y : 0,
                UseLimit = LimitCheck.IsChecked == true,
                Limit = long.TryParse(LimitBox.Text, out long limit) ? limit : 1000
            };
            File.WriteAllText(_settingsPath,
                JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch
        {
            // Settings are non-critical; the application remains usable if saving fails.
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        SaveSettings();
        base.OnClosing(e);
    }

    private static void ClickAt(int x, int y, MouseButton button)
    {
        int width = GetSystemMetrics(0);
        int height = GetSystemMetrics(1);
        if (width <= 1 || height <= 1) return;

        var move = new INPUT
        {
            Type = InputMouse,
            Union = new INPUTUNION
            {
                Mouse = new MOUSEINPUT
                {
                    Dx = (int)Math.Round(x * 65535.0 / (width - 1)),
                    Dy = (int)Math.Round(y * 65535.0 / (height - 1)),
                    Flags = MouseEventMove | MouseEventAbsolute
                }
            }
        };
        SendInput(1, new[] { move }, Marshal.SizeOf<INPUT>());
        SendMouseClick(button);
    }

    private static void SendMouseClick(MouseButton button)
    {
        uint down = button switch
        {
            MouseButton.Right => MouseEventRightDown,
            MouseButton.Middle => MouseEventMiddleDown,
            _ => MouseEventLeftDown
        };
        uint up = button switch
        {
            MouseButton.Right => MouseEventRightUp,
            MouseButton.Middle => MouseEventMiddleUp,
            _ => MouseEventLeftUp
        };

        INPUT[] inputs =
        {
            new() { Type = InputMouse, Union = new INPUTUNION { Mouse = new MOUSEINPUT { Flags = down } } },
            new() { Type = InputMouse, Union = new INPUTUNION { Mouse = new MOUSEINPUT { Flags = up } } }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private enum MouseButton { Left, Right, Middle }

    private sealed class AppSettings
    {
        public int MouseButton { get; set; }
        public int Interval { get; set; } = 100;
        public bool FixedPosition { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public bool UseLimit { get; set; }
        public long Limit { get; set; } = 1000;
    }

    private const uint InputMouse = 0;
    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventRightDown = 0x0008;
    private const uint MouseEventRightUp = 0x0010;
    private const uint MouseEventMiddleDown = 0x0020;
    private const uint MouseEventMiddleUp = 0x0040;
    private const uint MouseEventAbsolute = 0x8000;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint Type;
        public INPUTUNION Union;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int Dx;
        public int Dy;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint inputCount, INPUT[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr windowHandle, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr windowHandle, int id);
}
