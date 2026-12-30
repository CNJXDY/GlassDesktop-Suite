using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

[assembly: System.Reflection.AssemblyTitle("GlassPulse")]
[assembly: System.Reflection.AssemblyProduct("GlassDesktop Suite")]
[assembly: System.Reflection.AssemblyVersion("3.3.0.0")]

namespace GlassDesktop
{
    public static class GlassPulseApp
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string LayoutPath = Path.Combine(BaseDir, "pulse-layout.json");
        private static readonly string VisibilityPath = Path.Combine(BaseDir, "widget-visibility.json");
        private static readonly string DesktopModePath = Path.Combine(BaseDir, "desktop-mode.json");
        private static readonly string LogPath = Path.Combine(BaseDir, "FoliaPulse.log");
        private static readonly string LauncherExe = Path.Combine(BaseDir, "GlassLauncher.exe");

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int n);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int n, int v);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        // Pre-frozen brushes (zero per-tick heap allocations, harmonious moonlight-pearl & warm-gold palette!)
        private static readonly SolidColorBrush BrushPlaying  = Freeze(new SolidColorBrush(Color.FromRgb(0xF2, 0xD2, 0x9B)));
        private static readonly SolidColorBrush BrushPaused   = Freeze(new SolidColorBrush(Color.FromRgb(0xB2, 0xCF, 0xDF)));
        private static readonly SolidColorBrush BrushIdle     = Freeze(new SolidColorBrush(Color.FromRgb(0xC8, 0xE2, 0xEE)));
        private static readonly SolidColorBrush BrushVolRest  = Freeze(new SolidColorBrush(Color.FromRgb(0xE2, 0xF2, 0xFA)));
        private static DispatcherTimer _volPulseTimer;

        private static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

        private static Window _window;
        private static Border _pulseShell, _pulseArt, _pulseImage, _pulseProgressTrack, _pulseProgressFill, _volTrack, _volFill;
        private static bool _volDragging = false;
        private static Grid _pulseInner;
        private static ScaleTransform _pulseScale;
        private static System.Windows.Shapes.Ellipse _pulseAura;
        private static TextBlock _pulseTag, _pulseTitle, _pulseArtist, _pulseState, _pulseTime, _pulseVol, _pulseGlyph;
        private static Button _pulsePrev, _pulsePlay, _pulseNext;
        private static readonly System.Windows.Shapes.Rectangle[] _bars = new System.Windows.Shapes.Rectangle[14];
        private static ContextMenu _contextMenu;
        private static MenuItem _miLock, _miAutoHide;

        private static bool _locked = false;
        private static bool _autoHideIdle = false;
        private static bool _pulseMoved = false;
        private static bool _currentlyShown = false;
        private static string _lastCoverKey = "";
        private static string _lastTitle = "";
        private static DateTime _lastVisWriteUtc = DateTime.MinValue;
        private static bool _cachedGuardHidden = false;
        private static bool _zenMode = false;
        private static int _lastArrangeSeq = -1;
        private static int _lastLockSeq = -1;
        private static readonly Random _rng = new Random();
        private static DispatcherTimer _vizTimer, _pollTimer;
        private static FileSystemWatcher _watcher;
        private static double _dpiX = 1.0, _dpiY = 1.0;
        private static DateTime _lastTrimUtc = DateTime.MinValue;

        private static void TrimIfIdle(bool force = false)
        {
            if (!force && (DateTime.UtcNow - _lastTrimUtc).TotalMinutes < 10) return;
            _lastTrimUtc = DateTime.UtcNow;
            MediaHub.TrimWorkingSet();
        }

        private const string Xaml = @"
<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Title=""Folia Pulse"" Width=""676"" Height=""116""
        WindowStyle=""None"" AllowsTransparency=""True"" Background=""Transparent""
        ShowInTaskbar=""False"" Topmost=""False"" ResizeMode=""NoResize""
        ShowActivated=""False"" Focusable=""False"" WindowStartupLocation=""Manual""
        FontFamily=""Segoe UI Variable Display, Microsoft YaHei UI"" UseLayoutRounding=""True"" SnapsToDevicePixels=""True""
        TextOptions.TextFormattingMode=""Ideal"" TextOptions.TextRenderingMode=""ClearType"">
  <Window.Resources>
    <DropShadowEffect x:Key=""TextShadow"" Color=""#FF000000"" BlurRadius=""8"" ShadowDepth=""1.5"" Opacity=""0.88"" RenderingBias=""Performance""/>
    <Style x:Key=""PulseButton"" TargetType=""Button"">
      <Setter Property=""Foreground"" Value=""#F4FCFF""/>
      <Setter Property=""FontFamily"" Value=""Segoe UI Symbol""/>
      <Setter Property=""FontSize"" Value=""13.5""/>
      <Setter Property=""Width"" Value=""30""/>
      <Setter Property=""Height"" Value=""28""/>
      <Setter Property=""Margin"" Value=""0,0,4,0""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
      <Setter Property=""Effect"" Value=""{StaticResource TextShadow}""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""b"" Background=""Transparent"" CornerRadius=""10"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""b"" Property=""Background"" Value=""#3CCDEBFF""/></Trigger>
              <Trigger Property=""IsPressed"" Value=""True""><Setter TargetName=""b"" Property=""Background"" Value=""#55B8E2FF""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key=""PulsePlayButton"" TargetType=""Button"">
      <Setter Property=""Foreground"" Value=""#F4FCFF""/>
      <Setter Property=""FontFamily"" Value=""Segoe UI Symbol""/>
      <Setter Property=""FontSize"" Value=""14""/>
      <Setter Property=""Width"" Value=""32""/>
      <Setter Property=""Height"" Value=""32""/>
      <Setter Property=""Margin"" Value=""2,0,4,0""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
      <Setter Property=""Effect"" Value=""{StaticResource TextShadow}""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""pb"" CornerRadius=""16"" Background=""Transparent"" BorderThickness=""0"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""pb"" Property=""Background"" Value=""#36E8F6FF""/></Trigger>
              <Trigger Property=""IsPressed"" Value=""True""><Setter TargetName=""pb"" Property=""Background"" Value=""#55C8E4F4""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Window.Resources>
  <Grid>
    <!-- Pure borderless floating audio & media bar (#01000000 keeps full drag/scroll/right-click hit-testing!) -->
    <Border x:Name=""PulseShell"" Width=""648"" Height=""92""
            HorizontalAlignment=""Center"" VerticalAlignment=""Center""
            CornerRadius=""28"" Background=""#01000000""
            BorderBrush=""Transparent"" BorderThickness=""0""
            Cursor=""SizeAll"" ToolTip=""拖动移动 · 滚轮调音量 · 双击打开播放器 · 右键菜单""
            RenderTransformOrigin=""0.5,0.5"">
      <Border.RenderTransform>
        <ScaleTransform x:Name=""PulseScale"" ScaleX=""1"" ScaleY=""1""/>
      </Border.RenderTransform>
      <Grid x:Name=""PulseInner"">
        <Ellipse x:Name=""PulseAura"" Width=""1"" Height=""1"" Opacity=""0"" IsHitTestVisible=""False""/>
        <Grid Margin=""16,0,16,0"">
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width=""58""/>
            <ColumnDefinition Width=""*""/>
            <ColumnDefinition Width=""104""/>
            <ColumnDefinition Width=""118""/>
            <ColumnDefinition Width=""96""/>
          </Grid.ColumnDefinitions>
          <Border x:Name=""PulseArt"" Width=""54"" Height=""54"" CornerRadius=""14"" VerticalAlignment=""Center"" ClipToBounds=""True"" Background=""Transparent"" BorderThickness=""0"" Effect=""{StaticResource TextShadow}"">
            <Grid>
              <TextBlock x:Name=""PulseGlyph"" Text=""♪"" FontFamily=""Segoe UI Symbol"" FontSize=""26"" Foreground=""#F2D29B"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
              <Border x:Name=""PulseImage"" Background=""Transparent"" CornerRadius=""14""/>
            </Grid>
          </Border>
          <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"" Margin=""10,0,8,0"" Effect=""{StaticResource TextShadow}"">
            <TextBlock x:Name=""PulseTag"" Text=""AUDIO · FOLIA / SMTC"" FontSize=""8.5"" FontWeight=""SemiBold"" Foreground=""#F2D29B"" TextTrimming=""CharacterEllipsis""/>
            <TextBlock x:Name=""PulseTitle"" Text=""等待媒体播放"" FontSize=""14.5"" FontWeight=""SemiBold"" Foreground=""#F6FBFF"" TextTrimming=""CharacterEllipsis"" Margin=""0,2,0,0""/>
            <TextBlock x:Name=""PulseArtist"" Text=""支持 Folia · 媒体播放器 · 浏览器"" FontSize=""9.5"" Foreground=""#D4E8F2"" TextTrimming=""CharacterEllipsis"" Margin=""0,2,0,0""/>
          </StackPanel>
          <Canvas Grid.Column=""2"" Width=""104"" Height=""26"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"">
            <Rectangle x:Name=""PB1"" Canvas.Left=""0"" Canvas.Bottom=""0"" Width=""3"" Height=""4"" Fill=""#D8EEF8"" Opacity=""0.34"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB2"" Canvas.Left=""7"" Canvas.Bottom=""0"" Width=""3"" Height=""6"" Fill=""#D8EEF8"" Opacity=""0.38"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB3"" Canvas.Left=""14"" Canvas.Bottom=""0"" Width=""3"" Height=""4"" Fill=""#D8EEF8"" Opacity=""0.34"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB4"" Canvas.Left=""21"" Canvas.Bottom=""0"" Width=""3"" Height=""8"" Fill=""#D8EEF8"" Opacity=""0.40"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB5"" Canvas.Left=""28"" Canvas.Bottom=""0"" Width=""3"" Height=""5"" Fill=""#F2D29B"" Opacity=""0.42"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB6"" Canvas.Left=""35"" Canvas.Bottom=""0"" Width=""3"" Height=""10"" Fill=""#F2D29B"" Opacity=""0.48"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB7"" Canvas.Left=""42"" Canvas.Bottom=""0"" Width=""3"" Height=""6"" Fill=""#D8EEF8"" Opacity=""0.38"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB8"" Canvas.Left=""49"" Canvas.Bottom=""0"" Width=""3"" Height=""9"" Fill=""#D8EEF8"" Opacity=""0.42"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB9"" Canvas.Left=""56"" Canvas.Bottom=""0"" Width=""3"" Height=""5"" Fill=""#D8EEF8"" Opacity=""0.36"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB10"" Canvas.Left=""63"" Canvas.Bottom=""0"" Width=""3"" Height=""8"" Fill=""#F2D29B"" Opacity=""0.44"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB11"" Canvas.Left=""70"" Canvas.Bottom=""0"" Width=""3"" Height=""4"" Fill=""#D8EEF8"" Opacity=""0.34"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB12"" Canvas.Left=""77"" Canvas.Bottom=""0"" Width=""3"" Height=""7"" Fill=""#D8EEF8"" Opacity=""0.38"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB13"" Canvas.Left=""84"" Canvas.Bottom=""0"" Width=""3"" Height=""5"" Fill=""#D8EEF8"" Opacity=""0.36"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""PB14"" Canvas.Left=""91"" Canvas.Bottom=""0"" Width=""3"" Height=""4"" Fill=""#D8EEF8"" Opacity=""0.34"" RadiusX=""1.5"" RadiusY=""1.5""/>
          </Canvas>
          <StackPanel Grid.Column=""3"" Orientation=""Horizontal"" VerticalAlignment=""Center"" HorizontalAlignment=""Right"">
            <Button x:Name=""PulsePrev"" Content=""⏮"" Style=""{StaticResource PulseButton}"" ToolTip=""上一首""/>
            <Button x:Name=""PulsePlay"" Content=""▶"" Style=""{StaticResource PulsePlayButton}"" ToolTip=""播放 / 暂停""/>
            <Button x:Name=""PulseNext"" Content=""⏭"" Style=""{StaticResource PulseButton}"" ToolTip=""下一首"" Margin=""0""/>
          </StackPanel>
          <StackPanel Grid.Column=""4"" VerticalAlignment=""Center"" HorizontalAlignment=""Right"" Width=""90"" Effect=""{StaticResource TextShadow}"">
            <TextBlock x:Name=""PulseState"" Text=""扬声器"" FontSize=""8"" FontWeight=""SemiBold"" Foreground=""#C8E2EE"" HorizontalAlignment=""Right"" TextTrimming=""CharacterEllipsis""/>
            <TextBlock x:Name=""PulseTime"" Text=""00:00"" FontSize=""8"" Foreground=""#B2CFDF"" HorizontalAlignment=""Right"" Margin=""0,2,0,0""/>
            <TextBlock x:Name=""PulseVol"" Text=""🔊 --%"" FontSize=""8.5"" FontWeight=""SemiBold"" Foreground=""#F2D29B"" HorizontalAlignment=""Right"" Margin=""0,2,0,0"" Cursor=""Hand"" ToolTip=""点击静音/取消静音 · 滚轮调节系统音量""/>
            <Border x:Name=""VolTrack"" Width=""80"" Height=""3.5"" CornerRadius=""1.75"" Background=""#28E6F4FF"" HorizontalAlignment=""Right"" Margin=""0,4,0,0"" Cursor=""Hand"" ToolTip=""点击或拖动设置系统主音量"">
              <Border x:Name=""VolFill"" Width=""40"" Height=""3.5"" CornerRadius=""1.75"" Background=""#E2F2FA"" HorizontalAlignment=""Left""/>
            </Border>
          </StackPanel>
        </Grid>
        <Border x:Name=""PulseProgressTrack"" Height=""2"" VerticalAlignment=""Bottom"" Background=""#22E0F2FF"" Margin=""22,0,22,7"" CornerRadius=""1"" Visibility=""Collapsed""/>
        <Border x:Name=""PulseProgressFill"" Height=""2"" VerticalAlignment=""Bottom"" Background=""#F2D29B"" HorizontalAlignment=""Left"" Margin=""22,0,0,7"" Width=""0"" Opacity=""0.90"" CornerRadius=""1"" Visibility=""Collapsed""/>
      </Grid>
    </Border>
  </Grid>
</Window>";

        private static void EnablePerMonitorDpi()
        {
            try { if (!SetProcessDpiAwarenessContext((IntPtr)(-4))) SetProcessDPIAware(); }
            catch { try { SetProcessDPIAware(); } catch { } }
        }

        private static void WriteLog(string msg)
        {
            try
            {
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 32768)
                {
                    var lines = File.ReadAllLines(LogPath, Encoding.UTF8);
                    int keep = Math.Min(120, lines.Length);
                    var tail = new string[keep];
                    Array.Copy(lines, lines.Length - keep, tail, 0, keep);
                    File.WriteAllLines(LogPath, tail, new UTF8Encoding(false));
                }
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        private static CubicEase Ease(bool easeIn)
        {
            return new CubicEase { EasingMode = easeIn ? EasingMode.EaseIn : EasingMode.EaseOut };
        }

        private static double ParseNum(string json, string key, double fallback)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*(-?[0-9]+(?:\\.[0-9]+)?)");
            double v;
            return (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) ? v : fallback;
        }

        private static bool ParseBool(string json, string key, bool fallback)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
            return m.Success ? string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase) : fallback;
        }

        private static void LoadLayout()
        {
            double sw = SystemParameters.PrimaryScreenWidth;
            double sh = SystemParameters.PrimaryScreenHeight;
            bool loaded = false;
            if (File.Exists(LayoutPath))
            {
                try
                {
                    string raw = File.ReadAllText(LayoutPath, Encoding.UTF8);
                    double l = ParseNum(raw, "Left", double.NaN);
                    double t = ParseNum(raw, "Top", double.NaN);
                    if (!double.IsNaN(l) && !double.IsNaN(t) && l >= -40 && l <= sw - 80 && t >= -10 && t <= sh - 40)
                    {
                        _window.Left = l;
                        _window.Top = t;
                        loaded = true;
                    }
                    _locked = ParseBool(raw, "Locked", false);
                    _autoHideIdle = ParseBool(raw, "AutoHideIdle", false);
                }
                catch { }
            }
            if (!loaded)
            {
                _window.Left = Math.Floor((sw - _window.Width) / 2.0);
                _window.Top = Math.Floor(sh - 248);
            }
        }

        private static void SaveLayout()
        {
            try
            {
                string json = string.Format(
                    CultureInfo.InvariantCulture,
                    "{{\"Left\":{0:0.#},\"Top\":{1:0.#},\"Locked\":{2},\"AutoHideIdle\":{3}}}",
                    _window.Left, _window.Top,
                    _locked ? "true" : "false",
                    _autoHideIdle ? "true" : "false");
                File.WriteAllText(LayoutPath, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static string FormatTime(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) sec = 0;
            int total = (int)Math.Floor(sec);
            return string.Format("{0:00}:{1:00}", total / 60, total % 60);
        }

        private static bool IsDesktopForeground()
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return true;
            var clsSb = new StringBuilder(128);
            GetClassName(fg, clsSb, 128);
            string cls = clsSb.ToString();
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return true;

            var titleSb = new StringBuilder(256);
            GetWindowText(fg, titleSb, 256);
            string title = titleSb.ToString();
            return title == "Program Manager" || title.StartsWith("GlassDesk") || title == "Glass Clock" || title == "Dynamic Island" || title == "Folia Pulse";
        }

        private static bool IsCursorOverPulse()
        {
            try
            {
                POINT pt;
                if (!GetCursorPos(out pt)) return false;
                double dipX = pt.X / _dpiX;
                double dipY = pt.Y / _dpiY;
                return dipX >= _window.Left && dipX <= (_window.Left + _window.Width)
                    && dipY >= _window.Top && dipY <= (_window.Top + _window.Height);
            }
            catch { return false; }
        }

        private static void ReloadGuardHidden()
        {
            try
            {
                if (!File.Exists(VisibilityPath)) { _cachedGuardHidden = false; return; }
                DateTime wt = File.GetLastWriteTimeUtc(VisibilityPath);
                if (wt != _lastVisWriteUtc)
                {
                    _lastVisWriteUtc = wt;
                    string raw = File.ReadAllText(VisibilityPath, Encoding.UTF8);
                    _cachedGuardHidden = Regex.IsMatch(raw, "\"Folia Pulse\"\\s*:\\s*\"hidden\"", RegexOptions.IgnoreCase);
                }
            }
            catch { }
        }

        private static bool IsGuardHidden()
        {
            return _cachedGuardHidden;
        }

        private static void SyncDesktopMode(bool initOnly)
        {
            try
            {
                if (!File.Exists(DesktopModePath)) return;
                string raw = "";
                for (int i = 0; i < 4; i++)
                {
                    try
                    {
                        using (var fs = new FileStream(DesktopModePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var sr = new StreamReader(fs, Encoding.UTF8))
                            raw = sr.ReadToEnd();
                        break;
                    }
                    catch { Thread.Sleep(35); }
                }
                if (string.IsNullOrEmpty(raw)) return;
                bool zen = ParseBool(raw, "zen", false);
                int arrSeq = (int)ParseNum(raw, "arrangeSeq", 0);
                int lockSeq = (int)ParseNum(raw, "lockSeq", 0);
                bool lockAll = ParseBool(raw, "lockAll", false);

                if (initOnly)
                {
                    _lastArrangeSeq = arrSeq;
                    _lastLockSeq = lockSeq;
                    _zenMode = zen;
                    return;
                }
                if (zen != _zenMode)
                {
                    _zenMode = zen;
                    UpdatePulse();
                }
                if (arrSeq != _lastArrangeSeq)
                {
                    _lastArrangeSeq = arrSeq;
                    double sw = SystemParameters.PrimaryScreenWidth;
                    double sh = SystemParameters.PrimaryScreenHeight;
                    _window.Left = Math.Floor((sw - _window.Width) / 2.0);
                    _window.Top = Math.Floor(sh - 248);
                    SaveLayout();
                }
                if (lockSeq != _lastLockSeq)
                {
                    _lastLockSeq = lockSeq;
                    _locked = lockAll;
                    UpdateMenuHeaders();
                    SaveLayout();
                }
            }
            catch { }
        }

        private static void SetPulseVisibility(bool wantVisible)
        {
            if (_currentlyShown == wantVisible) return;
            _currentlyShown = wantVisible;
            _window.IsHitTestVisible = wantVisible;
            try
            {
                var h = new WindowInteropHelper(_window).Handle;
                if (h != IntPtr.Zero)
                {
                    int ex = GetWindowLong(h, -20);
                    SetWindowLong(h, -20, wantVisible ? (ex & ~0x20) : (ex | 0x20));
                }
            }
            catch { }
            var anim = new DoubleAnimation(_window.Opacity, wantVisible ? 1.0 : 0.0, new Duration(TimeSpan.FromMilliseconds(240)))
            {
                EasingFunction = Ease(!wantVisible)
            };
            _window.BeginAnimation(UIElement.OpacityProperty, anim);
            if (!wantVisible) TrimIfIdle(true);
        }

        private static void ApplyCover(MediaSnapshot snap)
        {
            if (string.IsNullOrEmpty(snap.CoverKey) || snap.CoverKey == _lastCoverKey) return;
            _lastCoverKey = snap.CoverKey;
            BitmapImage bmp = MediaHub.LoadCoverBitmap(snap);
            if (bmp != null)
            {
                var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                if (brush.CanFreeze) brush.Freeze();
                _pulseImage.Background = brush;
                _pulseGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                _pulseImage.Background = Brushes.Transparent;
                _pulseGlyph.Visibility = Visibility.Visible;
            }
        }

        private static void UpdateVolumeBadge()
        {
            if (_pulseVol == null) return;
            int pct; bool muted;
            if (MediaHub.GetMasterVolume(out pct, out muted))
            {
                string txt = muted ? "🔇 静音" : ("🔊 " + pct + "%");
                if (_pulseVol.Text != txt) _pulseVol.Text = txt;
                var br = muted ? BrushPaused : BrushPlaying;
                if (!ReferenceEquals(_pulseVol.Foreground, br)) _pulseVol.Foreground = br;
                if (_volFill != null && _volTrack != null)
                {
                    double w = muted ? 0 : Math.Round(_volTrack.Width * (pct / 100.0), 1);
                    if (Math.Abs(_volFill.Width - w) > 0.5) _volFill.Width = w;
                }
            }
        }

        private static void ApplyVolFromMouse(MouseEventArgs e)
        {
            if (_volTrack == null || _volTrack.ActualWidth <= 0) return;
            Point pt = e.GetPosition(_volTrack);
            int pct = (int)Math.Round(Math.Max(0.0, Math.Min(1.0, pt.X / _volTrack.ActualWidth)) * 100.0);
            MediaHub.SetMasterVolumePercent(pct);
            UpdateVolumeBadge();
        }

        private static void UpdatePulse()
        {
            var snap = MediaHub.GetSnapshot();
            bool menuOpen = _contextMenu != null && _contextMenu.IsOpen;
            bool guardHidden = IsGuardHidden();

            bool shouldShow;
            if (guardHidden || _zenMode) shouldShow = false;
            else if (!_autoHideIdle) shouldShow = true;
            else if (snap.HasSession || menuOpen) shouldShow = true;
            else shouldShow = IsDesktopForeground() && IsCursorOverPulse();

            SetPulseVisibility(shouldShow);

            // Adaptive poll rate: 1200ms when hidden & idle, 600ms when active!
            if (_pollTimer != null)
            {
                var desired = (shouldShow || snap.HasSession) ? TimeSpan.FromMilliseconds(600) : TimeSpan.FromMilliseconds(1200);
                if (_pollTimer.Interval != desired) _pollTimer.Interval = desired;
            }

            // Pause equalizer cleanly & settle bars gracefully to calm baseline when paused/idle
            bool playingAndVisible = shouldShow && snap.HasSession && snap.IsPlaying;
            if (playingAndVisible && !_vizTimer.IsEnabled) _vizTimer.Start();
            else if (!playingAndVisible && _vizTimer.IsEnabled)
            {
                _vizTimer.Stop();
                SettleEqualizer();
            }

            if (!shouldShow)
            {
                TrimIfIdle(false);
                return;
            }
            UpdateVolumeBadge();

            if (snap.HasSession)
            {
                if (_pulseTag.Text != snap.SourceTag) _pulseTag.Text = snap.SourceTag;
                if (_pulseTitle.Text != snap.Title)
                {
                    _pulseTitle.Text = snap.Title;
                    if (snap.Title != _lastTitle)
                    {
                        _lastTitle = snap.Title;
                        var fade = new DoubleAnimation(0.35, 1.0, new Duration(TimeSpan.FromMilliseconds(240))) { EasingFunction = Ease(false) };
                        _pulseTitle.BeginAnimation(UIElement.OpacityProperty, fade);
                        _pulseArt.BeginAnimation(UIElement.OpacityProperty, fade);
                    }
                }
                if (_pulseArtist.Text != snap.Artist) _pulseArtist.Text = snap.Artist;
                string st = snap.IsPlaying ? "PLAYING" : "PAUSED";
                if (_pulseState.Text != st)
                {
                    _pulseState.Text = st;
                    _pulseState.Foreground = snap.IsPlaying ? BrushPlaying : BrushPaused;
                    _pulsePlay.Content = snap.IsPlaying ? "⏸" : "▶";
                    _pulseAura.Opacity = snap.IsPlaying ? 0.16 : 0.08;
                }

                if (snap.DurationSec > 0)
                {
                    _pulseProgressTrack.Visibility = Visibility.Visible;
                    _pulseProgressFill.Visibility = Visibility.Visible;
                    _pulseTime.Text = FormatTime(snap.PositionSec) + " / " + FormatTime(snap.DurationSec);
                    double pct = Math.Max(0.0, Math.Min(1.0, snap.PositionSec / snap.DurationSec));
                    _pulseProgressFill.Width = Math.Max(0.0, _pulseProgressTrack.ActualWidth) * pct;
                }
                else
                {
                    _pulseProgressTrack.Visibility = Visibility.Collapsed;
                    _pulseProgressFill.Visibility = Visibility.Collapsed;
                    _pulseTime.Text = snap.IsPlaying ? "LIVE" : "00:00";
                    _pulseProgressFill.Width = 0;
                }
                ApplyCover(snap);
            }
            else
            {
                string dev = MediaHub.GetDefaultOutputDeviceName();
                string idleTag = "AUDIO · " + dev.ToUpperInvariant();
                if (_pulseTag.Text != idleTag) _pulseTag.Text = idleTag;
                if (_pulseTitle.Text != "系统声音与媒体中枢") _pulseTitle.Text = "系统声音与媒体中枢";
                if (_pulseArtist.Text != "支持 Folia · 媒体播放器 · 浏览器 · 滚轮/滑块调音量") _pulseArtist.Text = "支持 Folia · 媒体播放器 · 浏览器 · 滚轮/滑块调音量";
                if (_pulseState.Text != dev) _pulseState.Text = dev;
                if (!ReferenceEquals(_pulseState.Foreground, BrushIdle)) _pulseState.Foreground = BrushIdle;
                if (_pulseTime.Text != "READY") _pulseTime.Text = "READY";
                if (!Equals(_pulsePlay.Content, "▶")) _pulsePlay.Content = "▶";
                if (_pulseProgressTrack.Visibility != Visibility.Collapsed) _pulseProgressTrack.Visibility = Visibility.Collapsed;
                if (_pulseProgressFill.Visibility != Visibility.Collapsed) _pulseProgressFill.Visibility = Visibility.Collapsed;
                if (_pulseProgressFill.Width != 0) _pulseProgressFill.Width = 0;
                if (_lastCoverKey != "")
                {
                    _lastCoverKey = "";
                    _pulseImage.Background = Brushes.Transparent;
                    _pulseGlyph.Visibility = Visibility.Visible;
                }
                if (Math.Abs(_pulseAura.Opacity - 0.0) > 0.01) _pulseAura.Opacity = 0.0;
            }
        }

        private static void AnimateEqualizer()
        {
            for (int i = 0; i < _bars.Length; i++)
            {
                var bar = _bars[i];
                if (bar == null) continue;
                bar.Height = _rng.Next(4, 25);
                bar.Opacity = 0.52 + _rng.Next(0, 48) / 100.0;
            }
        }

        private static void SettleEqualizer()
        {
            double[] rest = { 4, 6, 4, 7, 5, 8, 6, 7, 5, 7, 4, 6, 5, 4 };
            for (int i = 0; i < _bars.Length; i++)
            {
                var bar = _bars[i];
                if (bar == null) continue;
                bar.Height = rest[i % rest.Length];
                bar.Opacity = 0.30;
            }
        }

        private static void FlashVolFeedback()
        {
            if (_volFill == null) return;
            _volFill.Background = BrushPlaying;
            if (_volPulseTimer == null)
            {
                _volPulseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(460) };
                _volPulseTimer.Tick += (s, e) => { _volPulseTimer.Stop(); if (_volFill != null) _volFill.Background = BrushVolRest; };
            }
            _volPulseTimer.Stop();
            _volPulseTimer.Start();
        }

        private static void AnimatePulseScale(double to)
        {
            var sx = new DoubleAnimation(_pulseScale.ScaleX, to, new Duration(TimeSpan.FromMilliseconds(180))) { EasingFunction = Ease(false) };
            var sy = new DoubleAnimation(_pulseScale.ScaleY, to, new Duration(TimeSpan.FromMilliseconds(180))) { EasingFunction = Ease(false) };
            _pulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
            _pulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
        }

        private static void UpdateMenuHeaders()
        {
            if (_miAutoHide != null)
                _miAutoHide.Header = _autoHideIdle ? "✓ 无播放时自动隐藏" : "无播放时自动隐藏";
            if (_miLock != null)
                _miLock.Header = _locked ? "✓ 已锁定位置（点击解锁）" : "锁定位置（防误拖）";
            if (_pulseShell != null)
                _pulseShell.Cursor = _locked ? Cursors.Arrow : Cursors.SizeAll;
        }

        private const string DarkMenuResXaml = @"
<ResourceDictionary xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                    xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"">
  <Style TargetType=""ContextMenu"">
    <Setter Property=""HasDropShadow"" Value=""False""/>
    <Setter Property=""Background"" Value=""Transparent""/>
    <Setter Property=""BorderThickness"" Value=""0""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""ContextMenu"">
          <Border Background=""#EC08111E"" CornerRadius=""12"" Padding=""5"" SnapsToDevicePixels=""True"">
            <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""Separator"">
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""Separator"">
          <Border Height=""1"" Background=""#22D8ECF8"" Margin=""10,4""/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType=""MenuItem"">
    <Setter Property=""Foreground"" Value=""#EDF6FC""/>
    <Setter Property=""FontFamily"" Value=""Microsoft YaHei UI""/>
    <Setter Property=""FontSize"" Value=""12.5""/>
    <Setter Property=""Padding"" Value=""12,6.5""/>
    <Setter Property=""Cursor"" Value=""Hand""/>
    <Setter Property=""Template"">
      <Setter.Value>
        <ControlTemplate TargetType=""MenuItem"">
          <Grid>
            <Border x:Name=""bd"" Background=""Transparent"" CornerRadius=""8"" Padding=""{TemplateBinding Padding}"">
              <Grid>
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width=""*""/>
                  <ColumnDefinition Width=""Auto""/>
                </Grid.ColumnDefinitions>
                <ContentPresenter ContentSource=""Header"" RecognizesAccessKey=""True"" VerticalAlignment=""Center""/>
                <TextBlock x:Name=""arr"" Grid.Column=""1"" Text=""›"" FontSize=""14"" Foreground=""#88C8E0F0"" Margin=""14,0,0,0"" VerticalAlignment=""Center"" Visibility=""Collapsed""/>
              </Grid>
            </Border>
            <Popup x:Name=""PART_Popup"" Placement=""Right"" HorizontalOffset=""4"" VerticalOffset=""-5""
                   IsOpen=""{TemplateBinding IsSubmenuOpen}"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
              <Border Background=""#F208111E"" CornerRadius=""12"" Padding=""5"" SnapsToDevicePixels=""True"">
                <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
              </Border>
            </Popup>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property=""Role"" Value=""SubmenuHeader"">
              <Setter TargetName=""arr"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
            <Trigger Property=""IsHighlighted"" Value=""True"">
              <Setter TargetName=""bd"" Property=""Background"" Value=""#32F2D29B""/>
              <Setter Property=""Foreground"" Value=""#FFFBF0""/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

        private static ContextMenu BuildContextMenu()
        {
            var menu = new ContextMenu
            {
                Foreground = new SolidColorBrush(Color.FromArgb(255, 240, 248, 252)),
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12.5
            };
            try { menu.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(DarkMenuResXaml)); } catch { }

            Func<string, RoutedEventHandler, MenuItem> add = (txt, handler) =>
            {
                var mi = new MenuItem { Header = txt, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                if (handler != null) mi.Click += handler;
                menu.Items.Add(mi);
                return mi;
            };

            add("打开播放器 (Folia / 当前来源)", (s, e) => MediaHub.OpenSourcePlayer());
            add("打开 Windows 媒体播放器", (s, e) => MediaHub.OpenSystemMediaPlayer());
            add("打开 Senary 声卡音效 / 均衡器", (s, e) => MediaHub.OpenSenaryAudio());
            add("打开系统音量合成器", (s, e) => MediaHub.OpenVolumeMixer());
            add("切换音频输出设备 (耳机 / 扬声器)", (s, e) => MediaHub.OpenSoundSettings());
            var miVol = new MenuItem { Header = "快速音量预设", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            Action<string, int> addVol = (lbl, pct) =>
            {
                var item = new MenuItem { Header = lbl, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                item.Click += (s, e) => { MediaHub.SetMasterVolumePercent(pct); UpdateVolumeBadge(); FlashVolFeedback(); };
                miVol.Items.Add(item);
            };
            addVol("静音 (0%)", 0);
            addVol("深夜轻音 (20%)", 20);
            addVol("日常办公 (45%)", 45);
            addVol("影音沉浸 (75%)", 75);
            addVol("满载音量 (100%)", 100);
            menu.Items.Add(miVol);
            menu.Items.Add(new Separator());
            add("上一首", (s, e) => MediaHub.Control("prev"));
            add("播放 / 暂停", (s, e) => MediaHub.Control("toggle"));
            add("下一首", (s, e) => MediaHub.Control("next"));
            menu.Items.Add(new Separator());

            _miAutoHide = add("", (s, e) => { _autoHideIdle = !_autoHideIdle; UpdateMenuHeaders(); SaveLayout(); UpdatePulse(); });
            _miLock = add("", (s, e) => { _locked = !_locked; UpdateMenuHeaders(); SaveLayout(); });

            add("重置到底部居中", (s, e) =>
            {
                _window.Left = Math.Floor((SystemParameters.PrimaryScreenWidth - _window.Width) / 2.0);
                _window.Top = Math.Floor(SystemParameters.PrimaryScreenHeight - 248);
                SaveLayout();
            });
            menu.Items.Add(new Separator());

            add("重新载入音乐条", (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--restart pulse") { UseShellExecute = false, CreateNoWindow = true });
            });
            add("退出音乐条", (s, e) => _window.Close());

            UpdateMenuHeaders();
            return menu;
        }

        [STAThread]
        public static int Main()
        {
            EnablePerMonitorDpi();
            bool created;
            using (var mutex = new Mutex(false, @"Local\DoubaoFoliaPulse", out created))
            {
                bool hasLock = false;
                try { hasLock = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { hasLock = true; }
                if (!hasLock) return 0;

                _window = (Window)XamlReader.Parse(Xaml);
                _pulseShell = (Border)_window.FindName("PulseShell");
                _pulseInner = (Grid)_window.FindName("PulseInner");
                _pulseScale = (ScaleTransform)_window.FindName("PulseScale");
                _pulseAura = (System.Windows.Shapes.Ellipse)_window.FindName("PulseAura");
                _pulseTag = (TextBlock)_window.FindName("PulseTag");
                _pulseTitle = (TextBlock)_window.FindName("PulseTitle");
                _pulseArtist = (TextBlock)_window.FindName("PulseArtist");
                _pulseState = (TextBlock)_window.FindName("PulseState");
                _pulseTime = (TextBlock)_window.FindName("PulseTime");
                _pulseVol = (TextBlock)_window.FindName("PulseVol");
                _pulseArt = (Border)_window.FindName("PulseArt");
                _pulseImage = (Border)_window.FindName("PulseImage");
                _pulseGlyph = (TextBlock)_window.FindName("PulseGlyph");
                _pulsePrev = (Button)_window.FindName("PulsePrev");
                _pulsePlay = (Button)_window.FindName("PulsePlay");
                _pulseNext = (Button)_window.FindName("PulseNext");
                _pulseProgressTrack = (Border)_window.FindName("PulseProgressTrack");
                _pulseProgressFill = (Border)_window.FindName("PulseProgressFill");
                _volTrack = (Border)_window.FindName("VolTrack");
                _volFill = (Border)_window.FindName("VolFill");
                for (int i = 0; i < 14; i++)
                    _bars[i] = (System.Windows.Shapes.Rectangle)_window.FindName("PB" + (i + 1));

                // True rounded-corner clip
                _pulseInner.SizeChanged += (s, e) =>
                {
                    if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
                        _pulseInner.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 27, 27);
                };

                LoadLayout();
                _contextMenu = BuildContextMenu();
                _pulseShell.ContextMenu = _contextMenu;

                _pulseShell.MouseEnter += (s, e) => AnimatePulseScale(1.018);
                _pulseShell.MouseLeave += (s, e) => AnimatePulseScale(1.0);
                _pulseShell.PreviewMouseWheel += (s, e) =>
                {
                    MediaHub.AdjustSystemVolume(e.Delta > 0 ? 1 : -1);
                    UpdateVolumeBadge();
                    FlashVolFeedback();
                    e.Handled = true;
                };
                if (_pulseState != null)
                {
                    _pulseState.Cursor = Cursors.Hand;
                    _pulseState.ToolTip = "点击快速切换输出设备 (扬声器 / 耳机)";
                    _pulseState.MouseLeftButtonUp += (s, e) => { MediaHub.OpenSoundSettings(); e.Handled = true; };
                }
                if (_pulseVol != null)
                {
                    _pulseVol.MouseLeftButtonUp += (s, e) =>
                    {
                        int pct; bool muted;
                        MediaHub.ToggleMute(out pct, out muted);
                        UpdateVolumeBadge();
                        e.Handled = true;
                    };
                }
                if (_volTrack != null)
                {
                    _volTrack.MouseEnter += (s, e) => { _volTrack.Height = 5.5; _volTrack.CornerRadius = new CornerRadius(2.75); if (_volFill != null) { _volFill.Height = 5.5; _volFill.CornerRadius = new CornerRadius(2.75); } };
                    _volTrack.MouseLeave += (s, e) => { if (!_volDragging) { _volTrack.Height = 3.5; _volTrack.CornerRadius = new CornerRadius(1.75); if (_volFill != null) { _volFill.Height = 3.5; _volFill.CornerRadius = new CornerRadius(1.75); } } };
                    _volTrack.MouseLeftButtonDown += (s, e) =>
                    {
                        _volDragging = true;
                        _volTrack.CaptureMouse();
                        ApplyVolFromMouse(e);
                        e.Handled = true;
                    };
                    _volTrack.MouseMove += (s, e) =>
                    {
                        if (_volDragging) { ApplyVolFromMouse(e); e.Handled = true; }
                    };
                    _volTrack.MouseLeftButtonUp += (s, e) =>
                    {
                        if (_volDragging)
                        {
                            _volDragging = false;
                            _volTrack.ReleaseMouseCapture();
                            e.Handled = true;
                        }
                    };
                }

                _pulseShell.MouseLeftButtonDown += (s, e) =>
                {
                    DependencyObject node = e.OriginalSource as DependencyObject;
                    while (node != null)
                    {
                        if (node is ButtonBase || ReferenceEquals(node, _volTrack) || ReferenceEquals(node, _pulseVol)) return;
                        node = VisualTreeHelper.GetParent(node);
                    }
                    if (e.ClickCount == 2)
                    {
                        MediaHub.OpenSourcePlayer();
                        return;
                    }
                    if (_locked) return;

                    double oldL = _window.Left, oldT = _window.Top;
                    _pulseMoved = false;
                    try { _window.DragMove(); } catch { }
                    double sw = SystemParameters.PrimaryScreenWidth;
                    double centerL = Math.Round((sw - _window.Width) / 2.0, 1);
                    if (Math.Abs(_window.Left - centerL) <= 18.0) _window.Left = centerL;
                    else if (_window.Left < 10) _window.Left = 0;
                    else if (_window.Left > sw - _window.Width - 10) _window.Left = sw - _window.Width;

                    if (Math.Abs(_window.Left - oldL) > 1 || Math.Abs(_window.Top - oldT) > 1)
                    {
                        _pulseMoved = true;
                        SaveLayout();
                    }
                };

                _pulsePrev.Click += (s, e) => MediaHub.Control("prev");
                _pulsePlay.Click += (s, e) => MediaHub.Control("toggle");
                _pulseNext.Click += (s, e) => MediaHub.Control("next");

                MouseButtonEventHandler openClick = (s, e) => { if (!_pulseMoved) MediaHub.OpenSourcePlayer(); };
                _pulseArt.Cursor = Cursors.Hand;
                _pulseTitle.Cursor = Cursors.Hand;
                _pulseArt.MouseLeftButtonUp += openClick;
                _pulseTitle.MouseLeftButtonUp += openClick;

                MediaHub.Start();

                _vizTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
                _vizTimer.Tick += (s, e) => AnimateEqualizer();

                // Adaptive state + desktop hover poll (1200ms when hidden idle, 600ms when active)
                _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
                _pollTimer.Tick += (s, e) => { try { UpdatePulse(); } catch { } };
                _pollTimer.Start();

                // Event-driven FileSystemWatcher for widget-visibility.json & desktop-mode.json (zero disk polling!)
                ReloadGuardHidden();
                SyncDesktopMode(true);
                try
                {
                    _watcher = new FileSystemWatcher(BaseDir)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.FileName,
                        IncludeSubdirectories = false,
                        EnableRaisingEvents = true
                    };
                    FileSystemEventHandler onFs = (s, e) =>
                    {
                        string fn = e.Name ?? "";
                        try
                        {
                            if (string.Equals(fn, "widget-visibility.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(() => { ReloadGuardHidden(); UpdatePulse(); }));
                            else if (string.Equals(fn, "desktop-mode.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(() => SyncDesktopMode(false)));
                        }
                        catch { }
                    };
                    _watcher.Changed += onFs;
                    _watcher.Created += onFs;
                    _watcher.Renamed += (s, e) => onFs(s, e);
                }
                catch { }

                _window.SourceInitialized += (s, e) =>
                {
                    try
                    {
                        var helper = new WindowInteropHelper(_window);
                        SetWindowLong(helper.Handle, -20, GetWindowLong(helper.Handle, -20) | 0x80);
                    }
                    catch { }
                };

                _window.DpiChanged += (s, e) => { _dpiX = e.NewDpi.DpiScaleX; _dpiY = e.NewDpi.DpiScaleY; };

                _window.ContentRendered += (s, e) =>
                {
                    var d = VisualTreeHelper.GetDpi(_window);
                    _dpiX = d.DpiScaleX > 0 ? d.DpiScaleX : 1.0;
                    _dpiY = d.DpiScaleY > 0 ? d.DpiScaleY : 1.0;
                    WriteLog("native GlassPulse v3.3 zero-border started at " + _window.Left + "," + _window.Top + " autoHide=" + _autoHideIdle);
                    UpdatePulse();
                    var initTrim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
                    initTrim.Tick += (ts, te) => { initTrim.Stop(); TrimIfIdle(true); };
                    initTrim.Start();
                };

                _window.Closed += (s, e) =>
                {
                    try { if (_watcher != null) _watcher.Dispose(); } catch { }
                    _vizTimer.Stop();
                    MediaHub.Stop();
                    Dispatcher.ExitAllFrames();
                };

                _window.Opacity = 0;
                _currentlyShown = false;
                _window.Show();
                Dispatcher.Run();
                return 0;
            }
        }
    }
}
