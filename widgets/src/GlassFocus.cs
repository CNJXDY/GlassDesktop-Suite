using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

[assembly: System.Reflection.AssemblyTitle("GlassFocus")]
[assembly: System.Reflection.AssemblyProduct("GlassDesktop Suite")]
[assembly: System.Reflection.AssemblyVersion("3.0.0.0")]

namespace GlassDesktop
{
    public static class GlassFocusApp
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string LayoutPath = Path.Combine(BaseDir, "focus-layout.json");
        private static readonly string IslandMsgPath = Path.Combine(BaseDir, "island-message.txt");
        private static readonly string LauncherExe = Path.Combine(BaseDir, "GlassLauncher.exe");

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int n);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int n, int v);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        private static Window _window;
        private static Border _shell, _progFill;
        private static ScaleTransform _rootScale;
        private static TextBlock _timeText, _labelText, _btnToggle;
        private static StackPanel _controlsPanel;
        private static MenuItem _miLock;

        private static int _totalSeconds = 25 * 60;
        private static int _remainSeconds = 25 * 60;
        private static string _modeLabel = "专注";
        private static bool _running = false;
        private static bool _locked = false;
        private static double _scale = 1.0;
        private static DateTime _lastTrimUtc = DateTime.MinValue;

        private static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
        {
            var sb = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            sb.Freeze();
            return sb;
        }

        private static readonly SolidColorBrush BrushPearl = FreezeBrush(0xF6, 0xF2, 0xF7, 0xF6);
        private static readonly SolidColorBrush BrushGold  = FreezeBrush(0xF4, 0xFF, 0xD6, 0x8A);
        private static readonly SolidColorBrush BrushMint  = FreezeBrush(0xE8, 0x98, 0xE6, 0xC8);

        private const string DarkMenuResXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
  <Style TargetType=""ContextMenu"">
    <Setter Property=""Background"" Value=""#E80D161C""/>
    <Setter Property=""BorderBrush"" Value=""#38E6C999""/>
    <Setter Property=""BorderThickness"" Value=""1""/>
    <Setter Property=""Foreground"" Value=""#F4F2F7F6""/>
    <Setter Property=""HasDropShadow"" Value=""True""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ContextMenu"">
          <Border Background=""{TemplateBinding Background}"" BorderBrush=""{TemplateBinding BorderBrush}"" BorderThickness=""1"" CornerRadius=""11"" Padding=""4,6"" SnapsToDevicePixels=""True"">
            <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""Separator"">
    <Setter Property=""Height"" Value=""1""/>
    <Setter Property=""Margin"" Value=""10,4,10,4""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Separator"">
          <Border Height=""1"" Background=""#24E6C999""/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""MenuItem"">
    <Setter Property=""Foreground"" Value=""#F0EDF5F3""/>
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""FontFamily"" Value=""Microsoft YaHei UI""/>
    <Setter Property=""FontSize"" Value=""12.5""/>
    <Setter Property=""Padding"" Value=""12,6,12,6""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""MenuItem"">
          <Border x:Name=""Bd"" Background=""Transparent"" CornerRadius=""6"" Margin=""2,1"" Padding=""{TemplateBinding Padding}"" SnapsToDevicePixels=""True"">
            <ContentPresenter ContentSource=""Header"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""IsHighlighted"" Value=""True"">
              <Setter TargetName=""Bd"" Property=""Background"" Value=""#28E6C999""/>
              <Setter Property=""Foreground"" Value=""#FFFFE6B3""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

        private const string Xaml = @"
<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Title=""Glass Focus"" SizeToContent=""WidthAndHeight""
        WindowStyle=""None"" AllowsTransparency=""True"" Background=""Transparent""
        ShowInTaskbar=""False"" Topmost=""False"" ResizeMode=""NoResize""
        ShowActivated=""False"" Focusable=""False"" WindowStartupLocation=""Manual""
        FontFamily=""Microsoft YaHei UI"" UseLayoutRounding=""True"" SnapsToDevicePixels=""True""
        TextOptions.TextFormattingMode=""Ideal"" TextOptions.TextRenderingMode=""ClearType"">
  <Window.Resources>
    <DropShadowEffect x:Key=""FocShadow"" Color=""#FF02060D"" BlurRadius=""11"" ShadowDepth=""2"" Opacity=""0.88"" RenderingBias=""Performance""/>
    <DropShadowEffect x:Key=""SubShadow"" Color=""#FF02060D"" BlurRadius=""7"" ShadowDepth=""1"" Opacity=""0.84"" RenderingBias=""Performance""/>
  </Window.Resources>
  <Border x:Name=""Shell"" Background=""#01000000"" Padding=""12,8,12,8"">
    <Border.LayoutTransform>
      <ScaleTransform x:Name=""RootScale"" ScaleX=""1"" ScaleY=""1""/>
    </Border.LayoutTransform>
    <StackPanel HorizontalAlignment=""Right"" Width=""212"">
      <TextBlock x:Name=""LabelText"" Text=""专注 · 25 分钟"" HorizontalAlignment=""Right"" FontSize=""11.5"" Foreground=""#E8FFD68A"" Effect=""{StaticResource SubShadow}""/>
      <TextBlock x:Name=""TimeText"" Text=""25:00"" HorizontalAlignment=""Right"" FontFamily=""Segoe UI Variable, Segoe UI Light, Microsoft YaHei UI""
                 FontSize=""42"" FontWeight=""Light"" Foreground=""#F6F2F7F6"" Margin=""0,-2,0,4"" Cursor=""Hand""
                 ToolTip=""点击数字开始 / 暂停专注"" Effect=""{StaticResource FocShadow}""/>

      <Grid Height=""2"" Margin=""0,0,0,6"">
        <Border Background=""#28E6F2F0"" CornerRadius=""1""/>
        <Border x:Name=""ProgFill"" HorizontalAlignment=""Right"" Width=""212"" Background=""#E8FFD68A"" CornerRadius=""1""/>
      </Grid>

      <StackPanel x:Name=""ControlsPanel"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" Opacity=""0"">
        <TextBlock x:Name=""BtnToggle"" Text=""开始"" FontSize=""11.5"" Foreground=""#F4FFD68A"" Cursor=""Hand"" Margin=""0,0,10,0"" Effect=""{StaticResource SubShadow}""/>
        <TextBlock x:Name=""BtnReset""  Text=""重置"" FontSize=""11.5"" Foreground=""#D8DCEAE8"" Cursor=""Hand"" Margin=""0,0,10,0"" Effect=""{StaticResource SubShadow}""/>
        <TextBlock x:Name=""Btn25""     Text=""25m"" FontSize=""11.5"" Foreground=""#C8DCEAE8"" Cursor=""Hand"" Margin=""0,0,8,0""  Effect=""{StaticResource SubShadow}""/>
        <TextBlock x:Name=""Btn45""     Text=""45m"" FontSize=""11.5"" Foreground=""#C8DCEAE8"" Cursor=""Hand"" Margin=""0,0,8,0""  Effect=""{StaticResource SubShadow}""/>
        <TextBlock x:Name=""Btn5""      Text=""5m""  FontSize=""11.5"" Foreground=""#C8DCEAE8"" Cursor=""Hand"" Margin=""0,0,10,0"" Effect=""{StaticResource SubShadow}""/>
        <TextBlock x:Name=""BtnClose""  Text=""×""   FontSize=""13""   Foreground=""#D0FF9E8A"" Cursor=""Hand"" Margin=""0,-1,0,0"" ToolTip=""关闭番茄钟"" Effect=""{StaticResource SubShadow}""/>
      </StackPanel>
    </StackPanel>
  </Border>
</Window>";

        private static void EnablePerMonitorDpi()
        {
            try { SetProcessDpiAwarenessContext((IntPtr)(-4)); }
            catch { try { SetProcessDPIAware(); } catch { } }
        }

        private static void TrimWorkingSet(bool force)
        {
            if (!force && (DateTime.UtcNow - _lastTrimUtc).TotalMinutes < 10) return;
            _lastTrimUtc = DateTime.UtcNow;
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized, false);
                SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        private static void NotifyIsland(string message)
        {
            try { File.WriteAllText(IslandMsgPath, message, new UTF8Encoding(false)); } catch { }
        }

        private static void SetPreset(int minutes, string label, bool autoStart)
        {
            _totalSeconds = minutes * 60;
            _remainSeconds = _totalSeconds;
            _modeLabel = label;
            _running = autoStart;
            UpdateUi();
            if (autoStart) NotifyIsland(string.Format("番茄钟 · {0} {1} 分钟已开启", label, minutes));
        }

        private static void ToggleStartPause()
        {
            if (_remainSeconds <= 0) _remainSeconds = _totalSeconds;
            _running = !_running;
            UpdateUi();
            if (_running) NotifyIsland(string.Format("番茄钟 · {0}计时中 ({1:00}:{2:00})", _modeLabel, _remainSeconds / 60, _remainSeconds % 60));
        }

        private static void UpdateUi()
        {
            int mm = _remainSeconds / 60;
            int ss = _remainSeconds % 60;
            _timeText.Text = string.Format("{0:00}:{1:00}", mm, ss);
            _labelText.Text = string.Format("{0} · {1} 分钟{2}", _modeLabel, _totalSeconds / 60, _running ? "（进行中）" : (_remainSeconds < _totalSeconds ? "（已暂停）" : ""));
            _btnToggle.Text = _running ? "暂停" : "开始";
            _timeText.Foreground = _running ? BrushPearl : FreezeBrush(0xD8, 0xDF, 0xEC, 0xEA);
            _progFill.Background = (_modeLabel == "小憩" || _modeLabel == "休整") ? BrushMint : BrushGold;
            double ratio = _totalSeconds > 0 ? Math.Max(0.0, Math.Min(1.0, (double)_remainSeconds / _totalSeconds)) : 0.0;
            _progFill.Width = Math.Round(212.0 * ratio, 1);
            if (_miLock != null) _miLock.Header = _locked ? "解锁位置 (允许拖动与缩放)" : "锁定位置 (防止误拖)";
        }

        private static void ResetPosition()
        {
            double waW = SystemParameters.WorkArea.Width;
            _scale = 1.0;
            ApplyScale();
            _window.Left = Math.Round(waW - 236 - 42, 1);
            _window.Top  = 148;
        }

        private static void ApplyScale()
        {
            if (_rootScale != null) { _rootScale.ScaleX = _scale; _rootScale.ScaleY = _scale; }
        }

        private static void LoadLayout()
        {
            ResetPosition();
            try
            {
                if (!File.Exists(LayoutPath)) return;
                string raw = File.ReadAllText(LayoutPath, Encoding.UTF8);
                Func<string, double, double> num = (k, def) =>
                {
                    var m = Regex.Match(raw, "\"" + k + "\"\\s*:\\s*(-?[0-9.]+)");
                    double v;
                    return (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) ? v : def;
                };
                var ml = Regex.Match(raw, "\"Locked\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                if (ml.Success) _locked = string.Equals(ml.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
                _scale = Math.Max(0.8, Math.Min(1.45, num("Scale", 1.0)));
                ApplyScale();
                double waW = SystemParameters.WorkArea.Width;
                double waH = SystemParameters.WorkArea.Height;
                _window.Left = Math.Max(8, Math.Min(waW - 120, num("Left", _window.Left)));
                _window.Top  = Math.Max(8, Math.Min(waH - 80,  num("Top", 148)));
            }
            catch { }
        }

        private static void SaveLayout()
        {
            try
            {
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\"Left\":{0:0.0},\"Top\":{1:0.0},\"Scale\":{2:0.00},\"Locked\":{3}}}",
                    _window.Left, _window.Top, _scale, _locked ? "true" : "false");
                File.WriteAllText(LayoutPath, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static ContextMenu BuildContextMenu()
        {
            var menu = new ContextMenu
            {
                Foreground = BrushPearl,
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12.5
            };
            try { menu.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(DarkMenuResXaml)); } catch { }

            Action<string, RoutedEventHandler> add = (hdr, click) =>
            {
                var mi = new MenuItem { Header = hdr, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                if (click != null) mi.Click += click;
                menu.Items.Add(mi);
            };

            add("25 分钟 · 标准专注", (s, e) => SetPreset(25, "专注", true));
            add("45 分钟 · 深度心流", (s, e) => SetPreset(45, "深度专注", true));
            add("5 分钟 · 闭目小憩", (s, e) => SetPreset(5, "小憩", true));
            add("15 分钟 · 舒展休整", (s, e) => SetPreset(15, "休整", true));
            menu.Items.Add(new Separator());

            _miLock = new MenuItem { Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miLock.Click += (s, e) => { _locked = !_locked; SaveLayout(); UpdateUi(); };
            menu.Items.Add(_miLock);

            add("重置到默认位置", (s, e) => { ResetPosition(); SaveLayout(); });
            menu.Items.Add(new Separator());
            add("退出番茄钟", (s, e) => _window.Close());
            return menu;
        }

        [STAThread]
        public static int Main()
        {
            EnablePerMonitorDpi();
            bool created;
            using (var mutex = new Mutex(false, @"Local\GlassDesktopFocus", out created))
            {
                if (!created) return 0;

                var app = new Application();
                _window = (Window)XamlReader.Parse(Xaml);
                _shell = (Border)_window.FindName("Shell");
                _rootScale = (ScaleTransform)_window.FindName("RootScale");
                _timeText = (TextBlock)_window.FindName("TimeText");
                _labelText = (TextBlock)_window.FindName("LabelText");
                _progFill = (Border)_window.FindName("ProgFill");
                _controlsPanel = (StackPanel)_window.FindName("ControlsPanel");
                _btnToggle = (TextBlock)_window.FindName("BtnToggle");
                var btnReset = (TextBlock)_window.FindName("BtnReset");
                var btn25 = (TextBlock)_window.FindName("Btn25");
                var btn45 = (TextBlock)_window.FindName("Btn45");
                var btn5 = (TextBlock)_window.FindName("Btn5");
                var btnClose = (TextBlock)_window.FindName("BtnClose");

                _shell.ContextMenu = BuildContextMenu();
                LoadLayout();
                UpdateUi();

                _shell.MouseEnter += (s, e) => _controlsPanel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_controlsPanel.Opacity, 0.96, new Duration(TimeSpan.FromMilliseconds(150))));
                _shell.MouseLeave += (s, e) => _controlsPanel.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_controlsPanel.Opacity, 0.0, new Duration(TimeSpan.FromMilliseconds(220))));

                _timeText.MouseLeftButtonUp += (s, e) => { ToggleStartPause(); e.Handled = true; };
                _btnToggle.MouseLeftButtonUp += (s, e) => { ToggleStartPause(); e.Handled = true; };
                btnReset.MouseLeftButtonUp += (s, e) => { _running = false; _remainSeconds = _totalSeconds; UpdateUi(); e.Handled = true; };
                btn25.MouseLeftButtonUp += (s, e) => { SetPreset(25, "专注", false); e.Handled = true; };
                btn45.MouseLeftButtonUp += (s, e) => { SetPreset(45, "深度专注", false); e.Handled = true; };
                btn5.MouseLeftButtonUp += (s, e) => { SetPreset(5, "小憩", false); e.Handled = true; };
                btnClose.MouseLeftButtonUp += (s, e) => { _window.Close(); e.Handled = true; };

                _window.MouseLeftButtonDown += (s, e) =>
                {
                    if (_locked) return;
                    if (ReferenceEquals(e.OriginalSource, _timeText) || ReferenceEquals(e.OriginalSource, _btnToggle) ||
                        ReferenceEquals(e.OriginalSource, btnReset) || ReferenceEquals(e.OriginalSource, btn25) ||
                        ReferenceEquals(e.OriginalSource, btn45) || ReferenceEquals(e.OriginalSource, btn5) ||
                        ReferenceEquals(e.OriginalSource, btnClose)) return;
                    try { _window.DragMove(); SaveLayout(); } catch { }
                };

                _window.PreviewMouseWheel += (s, e) =>
                {
                    if (_locked || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                    _scale = Math.Max(0.8, Math.Min(1.45, Math.Round(_scale + (e.Delta > 0 ? 0.06 : -0.06), 2)));
                    ApplyScale();
                    SaveLayout();
                    e.Handled = true;
                };

                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                timer.Tick += (s, e) =>
                {
                    if (_running)
                    {
                        if (_remainSeconds > 0) _remainSeconds--;
                        if (_remainSeconds <= 0)
                        {
                            _running = false;
                            try { SystemSounds.Asterisk.Play(); } catch { }
                            NotifyIsland(string.Format("番茄钟 · {0}已完成，歇息片刻", _modeLabel));
                        }
                        UpdateUi();
                    }
                    TrimWorkingSet(false);
                };
                timer.Start();

                _window.SourceInitialized += (s, e) =>
                {
                    try
                    {
                        var helper = new WindowInteropHelper(_window);
                        SetWindowLong(helper.Handle, -20, GetWindowLong(helper.Handle, -20) | 0x80);
                    }
                    catch { }
                };
                _window.ContentRendered += (s, e) => TrimWorkingSet(true);

                app.Run(_window);
            }
            return 0;
        }
    }
}
