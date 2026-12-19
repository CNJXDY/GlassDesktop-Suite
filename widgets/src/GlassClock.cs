using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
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

[assembly: System.Reflection.AssemblyTitle("GlassClock")]
[assembly: System.Reflection.AssemblyProduct("GlassDesktop Suite")]
[assembly: System.Reflection.AssemblyVersion("3.2.0.0")]

namespace GlassDesktop
{
    public static class GlassClockApp
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string LayoutPath = Path.Combine(BaseDir, "clock-layout.json");
        private static readonly string TimezonePath = Path.Combine(BaseDir, "display-timezone.txt");
        private static readonly string IslandStatePath = Path.Combine(BaseDir, "island-state.txt");
        private static readonly string VisibilityPath = Path.Combine(BaseDir, "widget-visibility.json");
        private static readonly string DesktopModePath = Path.Combine(BaseDir, "desktop-mode.json");
        private static readonly string LauncherExe = Path.Combine(BaseDir, "GlassLauncher.exe");

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int n);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int n, int v);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        private static Window _window;
        private static TextBlock _clockTime, _clockSeconds, _clockDate, _clockGreet, _clockGreetEn, _gripGlyph;
        private static StackPanel _clockSecondsPanel;
        private static Border _clockShell, _grip;
        private static Grid _clockInner;
        private static ScaleTransform _clockScale;
        private static MenuItem _miLock, _miShowSeconds, _miShowLunar, _miPoeticMode, _miThemeBorderless, _miThemeLight, _miThemeClassic, _miThemeDeep;
        private static int _poeticOffset = 0;
        private static TimeZoneInfo _cachedTz = null;
        private static DispatcherTimer _clockTimer;
        private static FileSystemWatcher _watcher;
        private static readonly ChineseLunisolarCalendar _lunarCal = new ChineseLunisolarCalendar();

        private static bool _locked = false;
        private static bool _showSeconds = true;
        private static bool _showLunar = true;
        private static bool _poeticMode = true;
        private static string _glassTheme = "borderless";
        private static bool _layoutDirty = false;
        private static bool _resizing = false;
        private static double _resizeStartW, _resizeStartH;
        private static int _resizeStartX, _resizeStartY;
        private static bool? _clockVisibleState = null;
        private static bool _clockEntered = false;
        private static DateTime _lastStateWriteUtc = DateTime.MinValue;
        private static DateTime _lastVisWriteUtc = DateTime.MinValue;
        private static string _cachedIslandState = "collapsed";
        private static bool _cachedGuardHidden = false;
        private static bool _zenMode = false;
        private static int _lastArrangeSeq = -1;
        private static int _lastLockSeq = -1;
        private static DateTime _lastTrimUtc = DateTime.MinValue;

        private static LinearGradientBrush MakeBg(byte a1, byte r1, byte g1, byte b1, byte a2, byte r2, byte g2, byte b2, byte a3, byte r3, byte g3, byte b3)
        {
            var br = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            br.GradientStops.Add(new GradientStop(Color.FromArgb(a1, r1, g1, b1), 0));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(a2, r2, g2, b2), 0.5));
            br.GradientStops.Add(new GradientStop(Color.FromArgb(a3, r3, g3, b3), 1));
            br.Freeze();
            return br;
        }

        private static readonly SolidColorBrush BgBorderless  = FreezeBrush(0x01, 0x00, 0x00, 0x00);
        private static readonly SolidColorBrush BorderNone    = FreezeBrush(0x00, 0x00, 0x00, 0x00);
        private static readonly LinearGradientBrush BgLight   = MakeBg(0x28, 0x0B, 0x20, 0x30, 0x20, 0x0F, 0x2A, 0x3C, 0x26, 0x12, 0x28, 0x40);
        private static readonly LinearGradientBrush BgClassic = MakeBg(0x42, 0x0B, 0x20, 0x30, 0x36, 0x0F, 0x2A, 0x3C, 0x3C, 0x12, 0x28, 0x40);
        private static readonly LinearGradientBrush BgDeep    = MakeBg(0x78, 0x08, 0x18, 0x26, 0x6A, 0x0B, 0x1F, 0x30, 0x72, 0x0D, 0x1D, 0x32);
        private static readonly SolidColorBrush BorderLight   = FreezeBrush(0x66, 0xD3, 0xEE, 0xFF);
        private static readonly SolidColorBrush BorderClassic = FreezeBrush(0x78, 0xD3, 0xEE, 0xFF);
        private static readonly SolidColorBrush BorderDeep    = FreezeBrush(0x8A, 0xD3, 0xEE, 0xFF);

        private static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
        {
            var sb = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            sb.Freeze();
            return sb;
        }

        private static void TrimWorkingSet(bool force = false)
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

        private const string Xaml = @"
<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Title=""Glass Clock"" Width=""520"" Height=""250""
        WindowStyle=""None"" AllowsTransparency=""True"" Background=""Transparent""
        ShowInTaskbar=""False"" Topmost=""False"" ResizeMode=""NoResize""
        ShowActivated=""False"" Focusable=""False"" WindowStartupLocation=""Manual""
        FontFamily=""Microsoft YaHei UI"" UseLayoutRounding=""True"" SnapsToDevicePixels=""True""
        TextOptions.TextFormattingMode=""Ideal"" TextOptions.TextRenderingMode=""ClearType"">
  <Window.Resources>
    <DropShadowEffect x:Key=""TextGlowShadow"" Color=""#FF02060D"" BlurRadius=""12"" ShadowDepth=""2"" Opacity=""0.88"" RenderingBias=""Performance""/>
    <DropShadowEffect x:Key=""SecShadow"" Color=""#FF02060D"" BlurRadius=""6"" ShadowDepth=""1"" Opacity=""0.82"" RenderingBias=""Performance""/>
    <Style x:Key=""ClockShellStyle"" TargetType=""Border"">
      <Setter Property=""BorderThickness"" Value=""0""/>
      <Setter Property=""CornerRadius"" Value=""34""/>
      <Setter Property=""RenderTransformOrigin"" Value=""0.5,0.5""/>
    </Style>
  </Window.Resources>
  <Grid>
    <Viewbox Stretch=""Fill"" StretchDirection=""Both"">
      <Grid Width=""520"" Height=""250"" Margin=""18"">
        <Border x:Name=""ClockShell"" Style=""{StaticResource ClockShellStyle}"">
          <Border.RenderTransform>
            <ScaleTransform x:Name=""ClockScale"" ScaleX=""1"" ScaleY=""1""/>
          </Border.RenderTransform>
          <Grid x:Name=""ClockInner"">
            <Grid Margin=""34,22,34,20"">
              <Grid.RowDefinitions>
                <RowDefinition Height=""Auto""/>
                <RowDefinition Height=""*""/>
                <RowDefinition Height=""Auto""/>
              </Grid.RowDefinitions>
              <DockPanel Effect=""{StaticResource TextGlowShadow}"">
                <StackPanel Orientation=""Horizontal"">
                  <Ellipse Width=""5.5"" Height=""5.5"" Fill=""#F2D29B"" VerticalAlignment=""Center"" Margin=""0,0,8,0""/>
                  <TextBlock Text=""CHANGSHA"" FontFamily=""Bahnschrift"" FontSize=""10"" Foreground=""#D8EBF4"" FontWeight=""SemiBold""/>
                </StackPanel>
                <TextBlock x:Name=""ClockGreetEn"" Text=""GOOD EVENING"" DockPanel.Dock=""Right"" FontFamily=""Bahnschrift"" FontSize=""9"" Foreground=""#C6DFEC"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Margin=""0,0,2,0""/>
              </DockPanel>
              <StackPanel Grid.Row=""1"" VerticalAlignment=""Center"" HorizontalAlignment=""Center"">
                <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Center"">
                  <TextBlock x:Name=""ClockTime"" Text=""22:00"" FontFamily=""Bahnschrift"" FontSize=""96"" FontWeight=""SemiBold"" Foreground=""#F7FBFF"" LineHeight=""98"" Effect=""{StaticResource TextGlowShadow}""/>
                  <StackPanel x:Name=""ClockSecondsPanel"" VerticalAlignment=""Bottom"" Margin=""12,0,0,18"" Effect=""{StaticResource SecShadow}"">
                    <TextBlock x:Name=""ClockSeconds"" Text=""00"" FontFamily=""Bahnschrift"" FontSize=""26"" FontWeight=""SemiBold"" Foreground=""#F2D29B""/>
                    <TextBlock Text=""SEC"" FontFamily=""Bahnschrift"" FontSize=""8"" Foreground=""#C2DCE8"" Margin=""0,-2,0,0""/>
                  </StackPanel>
                </StackPanel>
                <TextBlock x:Name=""ClockDate"" Text=""12月8日 星期二"" FontSize=""16"" Foreground=""#F2FAFF"" HorizontalAlignment=""Center"" Margin=""0,4,0,0"" Effect=""{StaticResource TextGlowShadow}""/>
                <TextBlock x:Name=""ClockGreet"" Text=""今天也很有秩序"" FontSize=""11.5"" Foreground=""#D4E8F2"" HorizontalAlignment=""Center"" Margin=""0,8,0,0"" Effect=""{StaticResource TextGlowShadow}""/>
              </StackPanel>
            </Grid>
          </Grid>
        </Border>
      </Grid>
    </Viewbox>
    <Border x:Name=""ResizeGrip"" Width=""28"" Height=""28"" HorizontalAlignment=""Right"" VerticalAlignment=""Bottom""
            Background=""Transparent"" Cursor=""SizeNWSE"" ToolTip=""拖动右下角或 Ctrl+滚轮缩放 · 双击换雅句 · 右键菜单"">
      <TextBlock x:Name=""GripGlyph"" Text=""◢"" FontFamily=""Segoe UI Symbol"" FontSize=""13"" Foreground=""#F2D29B"" Opacity=""0""
                 HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
    </Border>
  </Grid>
</Window>";

        private static void EnablePerMonitorDpi()
        {
            try { if (!SetProcessDpiAwarenessContext((IntPtr)(-4))) SetProcessDPIAware(); }
            catch { try { SetProcessDPIAware(); } catch { } }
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

        private static string ParseString(string json, string key, string fallback)
        {
            var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : fallback;
        }

        private static string FormatLunarDate(DateTime dt)
        {
            try
            {
                int y = _lunarCal.GetYear(dt);
                int m = _lunarCal.GetMonth(dt);
                int d = _lunarCal.GetDayOfMonth(dt);
                int leap = _lunarCal.GetLeapMonth(y);
                bool isLeap = false;
                if (leap > 0)
                {
                    if (m == leap) { isLeap = true; m--; }
                    else if (m > leap) m--;
                }
                string[] mNames = { "", "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月" };
                string[] dNames = {
                    "", "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
                    "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
                    "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"
                };
                if (m >= 1 && m <= 12 && d >= 1 && d <= 30)
                    return (isLeap ? "闰" : "") + mNames[m] + dNames[d];
            }
            catch { }
            return "";
        }

        private static void ApplyAppearance()
        {
            if (_clockShell != null)
            {
                if (_glassTheme == "light") { _clockShell.Background = BgLight; _clockShell.BorderBrush = BorderLight; _clockShell.BorderThickness = new Thickness(1); }
                else if (_glassTheme == "classic") { _clockShell.Background = BgClassic; _clockShell.BorderBrush = BorderClassic; _clockShell.BorderThickness = new Thickness(1); }
                else if (_glassTheme == "deep") { _clockShell.Background = BgDeep; _clockShell.BorderBrush = BorderDeep; _clockShell.BorderThickness = new Thickness(1); }
                else { _clockShell.Background = BgBorderless; _clockShell.BorderBrush = BorderNone; _clockShell.BorderThickness = new Thickness(0); }
            }
            if (_clockSecondsPanel != null)
                _clockSecondsPanel.Visibility = _showSeconds ? Visibility.Visible : Visibility.Collapsed;
            if (_clockTimer != null)
                _clockTimer.Interval = _showSeconds ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(10);
            if (_miShowSeconds != null)
                _miShowSeconds.Header = _showSeconds ? "✓ 显示秒数（关闭更省电）" : "显示秒数";
            if (_miShowLunar != null)
                _miShowLunar.Header = _showLunar ? "✓ 显示农历" : "显示农历";
            if (_miPoeticMode != null)
                _miPoeticMode.Header = _poeticMode ? "✓ 国风雅句模式" : "国风雅句模式";
            if (_miThemeBorderless != null) _miThemeBorderless.Header = _glassTheme == "borderless" ? "✓ 无边框纯净悬浮" : "无边框纯净悬浮";
            if (_miThemeLight != null) _miThemeLight.Header = _glassTheme == "light" ? "✓ 清透玻璃" : "清透玻璃";
            if (_miThemeClassic != null) _miThemeClassic.Header = _glassTheme == "classic" ? "✓ 经典玻璃" : "经典玻璃";
            if (_miThemeDeep != null) _miThemeDeep.Header = _glassTheme == "deep" ? "✓ 深邃玻璃" : "深邃玻璃";
        }

        private static void CenterClock()
        {
            double sw = SystemParameters.PrimaryScreenWidth;
            _window.Left = Math.Round((sw - _window.Width) / 2.0, 1);
            _window.Top = 196;
        }

        private static void LoadLayout()
        {
            bool posLoaded = false;
            if (File.Exists(LayoutPath))
            {
                try
                {
                    string raw = File.ReadAllText(LayoutPath, Encoding.UTF8);
                    double w = ParseNum(raw, "Width", 520);
                    double h = ParseNum(raw, "Height", 250);
                    if (w >= 340 && w <= 900) _window.Width = w;
                    if (h >= 170 && h <= 520) _window.Height = h;

                    double l = ParseNum(raw, "Left", double.NaN);
                    double t = ParseNum(raw, "Top", double.NaN);
                    double sw = SystemParameters.PrimaryScreenWidth;
                    double sh = SystemParameters.PrimaryScreenHeight;
                    if (!double.IsNaN(l) && !double.IsNaN(t) && l >= -100 && l <= sw - 120 && t >= -40 && t <= sh - 80)
                    {
                        _window.Left = l;
                        _window.Top = t;
                        posLoaded = true;
                    }
                    _locked = ParseBool(raw, "Locked", false);
                    _showSeconds = ParseBool(raw, "ShowSeconds", true);
                    _showLunar = ParseBool(raw, "ShowLunar", true);
                    _poeticMode = ParseBool(raw, "PoeticMode", true);
                    _glassTheme = ParseString(raw, "GlassTheme", "borderless").ToLowerInvariant();
                }
                catch { }
            }
            if (!posLoaded) CenterClock();
        }

        private static void SaveLayout()
        {
            try
            {
                string json = string.Format(
                    CultureInfo.InvariantCulture,
                    "{{\"Left\":{0:0.#},\"Top\":{1:0.#},\"Width\":{2:0.#},\"Height\":{3:0.#},\"Locked\":{4},\"ShowSeconds\":{5},\"ShowLunar\":{6},\"PoeticMode\":{7},\"GlassTheme\":\"{8}\"}}",
                    _window.Left, _window.Top, _window.Width, _window.Height,
                    _locked ? "true" : "false",
                    _showSeconds ? "true" : "false",
                    _showLunar ? "true" : "false",
                    _poeticMode ? "true" : "false",
                    _glassTheme);
                File.WriteAllText(LayoutPath, json, new UTF8Encoding(false));
                _layoutDirty = false;
            }
            catch { }
        }

        private static void LoadTimezoneOnce()
        {
            try
            {
                if (File.Exists(TimezonePath))
                {
                    string tzId = File.ReadAllText(TimezonePath, Encoding.UTF8).Trim();
                    if (!string.IsNullOrEmpty(tzId)) _cachedTz = TimeZoneInfo.FindSystemTimeZoneById(tzId);
                }
            }
            catch { _cachedTz = null; }
        }

        private static DateTime GetDisplayNow()
        {
            return _cachedTz != null ? TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, _cachedTz) : DateTime.Now;
        }

        private static int _lastMinute = -1;
        private static void UpdateClock()
        {
            DateTime now = GetDisplayNow();
            if (_showSeconds)
            {
                string sec = now.ToString("ss");
                if (_clockSeconds.Text != sec) _clockSeconds.Text = sec;
            }
            if (now.Minute == _lastMinute) return;
            _lastMinute = now.Minute;

            string[] weeks = { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };
            _clockTime.Text = now.ToString("HH:mm");
            string dateStr = string.Format("{0}月{1}日 {2}", now.Month, now.Day, weeks[(int)now.DayOfWeek]);
            if (_showLunar)
            {
                string lunar = FormatLunarDate(now);
                if (!string.IsNullOrEmpty(lunar)) dateStr += " · " + lunar;
            }
            _clockDate.Text = dateStr;
            int h = now.Hour;
            if (_poeticMode)
            {
                string[] pool;
                if (h < 6) { pool = new[] { "万籁此都寂，但余钟磬音", "醉后不知天在水，满船清梦压星河", "月落乌啼霜满天，江枫渔火对愁眠", "夜阑卧听风吹雨，铁马冰河入梦来" }; _clockGreetEn.Text = "STILL NIGHT"; }
                else if (h < 9) { pool = new[] { "青青园中葵，朝露待日晞", "天街小雨润如酥，草色遥看近却无", "春眠不觉晓，处处闻啼鸟", "晨兴理荒秽，带月荷锄归" }; _clockGreetEn.Text = "MORNING MIST"; }
                else if (h < 12) { pool = new[] { "竹径通幽处，禅房花木深", "山光悦鸟性，潭影空人心", "清风两腋生，万里破长空", "水光潋滟晴方好，山色空蒙雨亦奇" }; _clockGreetEn.Text = "CLEAR MORNING"; }
                else if (h < 15) { pool = new[] { "淡烟流水画屏幽，清风徐来", "云淡风轻近午天，傍花随柳过前川", "偷得浮生半日闲，细品香茗", "深林人不知，明月来相照" }; _clockGreetEn.Text = "SERENE NOON"; }
                else if (h < 18) { pool = new[] { "行到水穷处，坐看云起时", "落霞与孤鹜齐飞，秋水共长天一色", "大漠孤烟直，长河落日圆", "采菊东篱下，悠然见南山" }; _clockGreetEn.Text = "GOLDEN DUSK"; }
                else { pool = new[] { "明月松间照，清泉石上流", "清风徐来，水波不兴", "星垂平野阔，月涌大江流", "晚来天欲雪，能饮一杯无", "海上生明月，天涯共此时" }; _clockGreetEn.Text = "MOONLIT NIGHT"; }
                _clockGreet.Text = pool[(now.Day + _poeticOffset) % pool.Length];
            }
            else
            {
                if (h < 6) { _clockGreet.Text = "夜深了，注意休息"; _clockGreetEn.Text = "LATE NIGHT"; }
                else if (h < 11) { _clockGreet.Text = "早上好，开始有序的一天"; _clockGreetEn.Text = "GOOD MORNING"; }
                else if (h < 14) { _clockGreet.Text = "中午好，记得补充能量"; _clockGreetEn.Text = "GOOD NOON"; }
                else if (h < 19) { _clockGreet.Text = "下午好，保持专注"; _clockGreetEn.Text = "GOOD AFTERNOON"; }
                else { _clockGreet.Text = "晚上好，今天也很有秩序"; _clockGreetEn.Text = "GOOD EVENING"; }
            }
        }

        private static void AnimateScale(double to, int ms)
        {
            if (_clockScale == null) return;
            var a = new DoubleAnimation(_clockScale.ScaleX, to, new Duration(TimeSpan.FromMilliseconds(ms))) { EasingFunction = Ease(false) };
            var b = new DoubleAnimation(_clockScale.ScaleY, to, new Duration(TimeSpan.FromMilliseconds(ms))) { EasingFunction = Ease(false) };
            _clockScale.BeginAnimation(ScaleTransform.ScaleXProperty, a);
            _clockScale.BeginAnimation(ScaleTransform.ScaleYProperty, b);
        }

        private static void SyncVisibility()
        {
            if (!_clockEntered) return;
            try
            {
                if (File.Exists(IslandStatePath))
                {
                    DateTime wt = File.GetLastWriteTimeUtc(IslandStatePath);
                    if (wt != _lastStateWriteUtc)
                    {
                        _lastStateWriteUtc = wt;
                        _cachedIslandState = File.ReadAllText(IslandStatePath, Encoding.UTF8).Trim();
                    }
                }
                if (File.Exists(VisibilityPath))
                {
                    DateTime wt = File.GetLastWriteTimeUtc(VisibilityPath);
                    if (wt != _lastVisWriteUtc)
                    {
                        _lastVisWriteUtc = wt;
                        string raw = File.ReadAllText(VisibilityPath, Encoding.UTF8);
                        _cachedGuardHidden = Regex.IsMatch(raw, "\"Glass Clock\"\\s*:\\s*\"hidden\"", RegexOptions.IgnoreCase);
                    }
                }

                bool visible = !string.Equals(_cachedIslandState, "expanded", StringComparison.OrdinalIgnoreCase) && !_cachedGuardHidden && !_zenMode;
                if (_clockVisibleState == visible) return;
                _clockVisibleState = visible;
                _window.IsHitTestVisible = visible;
                try
                {
                    var h = new WindowInteropHelper(_window).Handle;
                    if (h != IntPtr.Zero)
                    {
                        int ex = GetWindowLong(h, -20);
                        SetWindowLong(h, -20, visible ? (ex & ~0x20) : (ex | 0x20));
                    }
                }
                catch { }
                double target = visible ? 1.0 : 0.0;
                var a = new DoubleAnimation(_window.Opacity, target, new Duration(TimeSpan.FromMilliseconds(220))) { EasingFunction = Ease(false) };
                _window.BeginAnimation(UIElement.OpacityProperty, a);
                AnimateScale(visible ? 1.0 : 0.985, 220);
            }
            catch { }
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
                    SyncVisibility();
                }
                if (arrSeq != _lastArrangeSeq)
                {
                    _lastArrangeSeq = arrSeq;
                    _window.Width = 520;
                    _window.Height = 250;
                    CenterClock();
                    SaveLayout();
                }
                if (lockSeq != _lastLockSeq)
                {
                    _lastLockSeq = lockSeq;
                    _locked = lockAll;
                    UpdateLockUi();
                    SaveLayout();
                }
            }
            catch { }
        }

        private static void UpdateLockUi()
        {
            if (_miLock != null)
                _miLock.Header = _locked ? "✓ 已锁定位置（点击解锁）" : "锁定位置（防误拖）";
            if (_grip != null)
                _grip.Cursor = _locked ? Cursors.Arrow : Cursors.SizeNWSE;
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

        private static string FindWallpapersRoot()
        {
            string parentDir = Path.GetDirectoryName(BaseDir) ?? BaseDir;
            string[] candidates =
            {
                Environment.GetEnvironmentVariable("GLASSDESKTOP_WALLPAPERS_DIR"),
                Path.Combine(parentDir, "wallpapers"),
                Path.Combine(BaseDir, "wallpapers"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GlassDesktopSuite\wallpapers")
            };
            foreach (string c in candidates) { if (!string.IsNullOrEmpty(c) && Directory.Exists(c)) return c; }
            return "";
        }

        private static string GetActiveWallpaperDir()
        {
            try
            {
                string layout = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Lively Wallpaper\WallpaperLayout.json");
                if (!File.Exists(layout)) return "";
                var m = Regex.Match(File.ReadAllText(layout, Encoding.UTF8), "\"LivelyInfoPath\"\\s*:\\s*\"([^\"]+)\"");
                if (m.Success) return m.Groups[1].Value.Replace(@"\\", @"\").TrimEnd('\\');
            }
            catch { }
            return "";
        }

        private static string ReadWallpaperTitle(string dir)
        {
            try
            {
                string info = Path.Combine(dir, "LivelyInfo.json");
                if (File.Exists(info))
                {
                    var m = Regex.Match(File.ReadAllText(info, Encoding.UTF8), "\"Title\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success && !string.IsNullOrWhiteSpace(m.Groups[1].Value)) return m.Groups[1].Value.Trim();
                }
            }
            catch { }
            return Path.GetFileName(dir);
        }

        private static void PopulateWallpaperSubmenu(MenuItem parent, Brush fg)
        {
            parent.Items.Clear();
            string wpRoot = FindWallpapersRoot();
            string active = GetActiveWallpaperDir();
            if (!string.IsNullOrEmpty(wpRoot) && Directory.Exists(wpRoot))
            {
                var dirs = new List<string>();
                foreach (string d in Directory.GetDirectories(wpRoot))
                {
                    if (File.Exists(Path.Combine(d, "LivelyInfo.json"))) dirs.Add(d);
                }
                dirs.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string d in dirs)
                {
                    string folder = d;
                    bool isCur = string.Equals(folder.TrimEnd('\\'), active, StringComparison.OrdinalIgnoreCase);
                    string title = ReadWallpaperTitle(folder);
                    var mi = new MenuItem { Header = (isCur ? "● " : "   ") + title, Padding = new Thickness(12, 6, 12, 6), Foreground = fg };
                    mi.Click += (s, e) =>
                    {
                        if (File.Exists(LauncherExe))
                            Process.Start(new ProcessStartInfo(LauncherExe, "--set-wallpaper \"" + folder + "\"") { UseShellExecute = false, CreateNoWindow = true });
                    };
                    parent.Items.Add(mi);
                }
                if (dirs.Count > 0) parent.Items.Add(new Separator());
            }
            var miNext = new MenuItem { Header = "切换下一张壁纸", Padding = new Thickness(12, 6, 12, 6), Foreground = fg };
            miNext.Click += (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--next-wallpaper") { UseShellExecute = false, CreateNoWindow = true });
            };
            parent.Items.Add(miNext);
        }

        private static ContextMenu BuildContextMenu()
        {
            var menu = new ContextMenu
            {
                Foreground = new SolidColorBrush(Color.FromArgb(255, 240, 248, 252)),
                FontFamily = new FontFamily("Microsoft YaHei UI"),
                FontSize = 12.5
            };
            try { menu.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Parse(DarkMenuResXaml)); } catch { }

            _miLock = new MenuItem { Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miLock.Click += (s, e) => { _locked = !_locked; UpdateLockUi(); SaveLayout(); };
            menu.Items.Add(_miLock);

            _miShowSeconds = new MenuItem { Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miShowSeconds.Click += (s, e) => { _showSeconds = !_showSeconds; ApplyAppearance(); UpdateClock(); SaveLayout(); };
            menu.Items.Add(_miShowSeconds);

            _miShowLunar = new MenuItem { Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miShowLunar.Click += (s, e) => { _showLunar = !_showLunar; _lastMinute = -1; ApplyAppearance(); UpdateClock(); SaveLayout(); };
            menu.Items.Add(_miShowLunar);

            _miPoeticMode = new MenuItem { Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miPoeticMode.Click += (s, e) => { _poeticMode = !_poeticMode; _lastMinute = -1; ApplyAppearance(); UpdateClock(); SaveLayout(); };
            menu.Items.Add(_miPoeticMode);

            // Live Guofeng Wallpaper Weather & Time Quick Switcher (via Lively CLI setprop!)
            var miGuofeng = new MenuItem { Header = "国风画卷 · 切换天气/天色", Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            Action<string, string, string> addProp = (hdr, prop, toast) =>
            {
                var item = new MenuItem { Header = hdr, Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
                item.Click += (s, e) =>
                {
                    if (File.Exists(LauncherExe))
                        Process.Start(new ProcessStartInfo(LauncherExe, "--set-prop " + prop + " \"" + toast + "\"") { UseShellExecute = false, CreateNoWindow = true });
                };
                miGuofeng.Items.Add(item);
            };
            addProp("自动同步实时天气（默认）", "weatherMode=0", "已恢复实时天气同步");
            addProp("清风朗月 · 晴朗", "weatherMode=1", "清风朗月 · 晴");
            addProp("江南烟雨 · 细雨", "weatherMode=2", "江南烟雨 · 雨");
            addProp("踏雪寒亭 · 飞雪", "weatherMode=3", "踏雪寒亭 · 雪");
            addProp("惊蛰雷雨 · 雷暴", "weatherMode=4", "惊蛰雷雨 · 雷");
            addProp("云海仙雾 · 雾霭", "weatherMode=5", "云海仙雾 · 雾");
            miGuofeng.Items.Add(new Separator());
            addProp("天色：自动跟随昼夜", "timeMode=0", "昼夜自动跟随系统时间");
            addProp("天色：墨夜灯火", "timeMode=1", "墨夜灯火");
            addProp("天色：落霞孤鹜", "timeMode=2", "落霞孤鹜");
            addProp("天色：青绿晨曦", "timeMode=3", "青绿晨曦");
            menu.Items.Add(miGuofeng);

            var miTheme = new MenuItem { Header = "外观风格", Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miThemeBorderless = new MenuItem { Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miThemeBorderless.Click += (s, e) => { _glassTheme = "borderless"; ApplyAppearance(); SaveLayout(); };
            _miThemeLight = new MenuItem { Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miThemeLight.Click += (s, e) => { _glassTheme = "light"; ApplyAppearance(); SaveLayout(); };
            _miThemeClassic = new MenuItem { Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miThemeClassic.Click += (s, e) => { _glassTheme = "classic"; ApplyAppearance(); SaveLayout(); };
            _miThemeDeep = new MenuItem { Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            _miThemeDeep.Click += (s, e) => { _glassTheme = "deep"; ApplyAppearance(); SaveLayout(); };
            miTheme.Items.Add(_miThemeBorderless);
            miTheme.Items.Add(_miThemeLight);
            miTheme.Items.Add(_miThemeClassic);
            miTheme.Items.Add(_miThemeDeep);
            menu.Items.Add(miTheme);

            menu.Items.Add(new Separator());

            var miWallpapers = new MenuItem { Header = "切换动态壁纸", Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            menu.Items.Add(miWallpapers);
            menu.Opened += (s, e) => PopulateWallpaperSubmenu(miWallpapers, menu.Foreground);

            var miCenter = new MenuItem { Header = "重置到屏幕中央", Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            miCenter.Click += (s, e) => { CenterClock(); SaveLayout(); };
            menu.Items.Add(miCenter);

            var miResetSize = new MenuItem { Header = "恢复默认大小 (520×250)", Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            miResetSize.Click += (s, e) => { _window.Width = 520; _window.Height = 250; SaveLayout(); };
            menu.Items.Add(miResetSize);

            menu.Items.Add(new Separator());

            var miReload = new MenuItem { Header = "重新载入时钟", Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            miReload.Click += (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--restart clock") { UseShellExecute = false, CreateNoWindow = true });
            };
            menu.Items.Add(miReload);

            var miExit = new MenuItem { Header = "退出时钟", Padding = new Thickness(12, 6, 12, 6), Foreground = menu.Foreground };
            miExit.Click += (s, e) => _window.Close();
            menu.Items.Add(miExit);

            UpdateLockUi();
            return menu;
        }

        [STAThread]
        public static int Main()
        {
            EnablePerMonitorDpi();
            bool created;
            using (var mutex = new Mutex(false, @"Local\DoubaoGlassClock", out created))
            {
                bool locked = false;
                try { locked = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) return 0;

                LoadTimezoneOnce();
                _window = (Window)XamlReader.Parse(Xaml);
                _clockTime = (TextBlock)_window.FindName("ClockTime");
                _clockSeconds = (TextBlock)_window.FindName("ClockSeconds");
                _clockSecondsPanel = (StackPanel)_window.FindName("ClockSecondsPanel");
                _clockDate = (TextBlock)_window.FindName("ClockDate");
                _clockGreet = (TextBlock)_window.FindName("ClockGreet");
                _clockGreetEn = (TextBlock)_window.FindName("ClockGreetEn");
                _clockShell = (Border)_window.FindName("ClockShell");
                _clockInner = (Grid)_window.FindName("ClockInner");
                _clockScale = (ScaleTransform)_window.FindName("ClockScale");
                _grip = (Border)_window.FindName("ResizeGrip");
                _gripGlyph = (TextBlock)_window.FindName("GripGlyph");

                // True rounded-corner clip (prevents child rectangle corners from bleeding past CornerRadius=34)
                _clockInner.SizeChanged += (s, e) =>
                {
                    if (e.NewSize.Width > 0 && e.NewSize.Height > 0)
                        _clockInner.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, e.NewSize.Height), 33, 33);
                };

                LoadLayout();
                _clockShell.ContextMenu = BuildContextMenu();
                ApplyAppearance();

                _window.MouseLeftButtonDown += (s, e) =>
                {
                    if (_resizing) return;
                    if (e.ClickCount == 2)
                    {
                        if (_poeticMode)
                        {
                            _poeticOffset++;
                            _lastMinute = -1;
                            UpdateClock();
                            var fade = new DoubleAnimation(0.25, 1.0, new Duration(TimeSpan.FromMilliseconds(280))) { EasingFunction = Ease(false) };
                            _clockGreet.BeginAnimation(UIElement.OpacityProperty, fade);
                        }
                        e.Handled = true;
                        return;
                    }
                    if (_locked) return;
                    try
                    {
                        _window.DragMove();
                        // Magnetic horizontal center snap (±18px) for effortless symmetry
                        double sw = SystemParameters.PrimaryScreenWidth;
                        double centerL = Math.Round((sw - _window.Width) / 2.0, 1);
                        if (Math.Abs(_window.Left - centerL) <= 18.0) _window.Left = centerL;
                        _layoutDirty = true;
                        SaveLayout();
                    }
                    catch { }
                };
                _window.PreviewMouseWheel += (s, e) =>
                {
                    if (_locked || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                    double delta = e.Delta > 0 ? 24.0 : -24.0;
                    double newW = Math.Max(340.0, Math.Min(860.0, _window.Width + delta));
                    double newH = Math.Round(newW * (250.0 / 520.0), 1);
                    double cx = _window.Left + _window.Width * 0.5;
                    double cy = _window.Top + _window.Height * 0.5;
                    _window.Width = newW;
                    _window.Height = newH;
                    _window.Left = Math.Round(cx - newW * 0.5, 1);
                    _window.Top = Math.Round(cy - newH * 0.5, 1);
                    _layoutDirty = true;
                    SaveLayout();
                    e.Handled = true;
                };
                _grip.MouseEnter += (s, e) => { if (!_locked && _gripGlyph != null) _gripGlyph.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_gripGlyph.Opacity, 0.55, new Duration(TimeSpan.FromMilliseconds(160)))); };
                _grip.MouseLeave += (s, e) => { if (!_resizing && _gripGlyph != null) _gripGlyph.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_gripGlyph.Opacity, 0.0, new Duration(TimeSpan.FromMilliseconds(220)))); };
                _window.LocationChanged += (s, e) => { if (_clockEntered) _layoutDirty = true; };
                _window.SizeChanged += (s, e) => { if (_clockEntered) _layoutDirty = true; };

                _grip.MouseLeftButtonDown += (s, e) =>
                {
                    if (_locked) return;
                    _resizing = true;
                    _resizeStartW = _window.Width;
                    _resizeStartH = _window.Height;
                    POINT pt; GetCursorPos(out pt);
                    _resizeStartX = pt.X; _resizeStartY = pt.Y;
                    _grip.CaptureMouse();
                    e.Handled = true;
                };
                _grip.MouseMove += (s, e) =>
                {
                    if (!_resizing) return;
                    POINT pt; GetCursorPos(out pt);
                    DpiScale dpi = VisualTreeHelper.GetDpi(_window);
                    double dx = (pt.X - _resizeStartX) / dpi.DpiScaleX;
                    double dy = (pt.Y - _resizeStartY) / dpi.DpiScaleY;
                    _window.Width = Math.Max(340, Math.Min(900, _resizeStartW + dx));
                    _window.Height = Math.Max(170, Math.Min(520, _resizeStartH + dy));
                    e.Handled = true;
                };
                _grip.MouseLeftButtonUp += (s, e) =>
                {
                    if (_resizing)
                    {
                        _resizing = false;
                        _grip.ReleaseMouseCapture();
                        SaveLayout();
                    }
                    e.Handled = true;
                };

                _clockShell.MouseEnter += (s, e) => AnimateScale(1.008, 180);
                _clockShell.MouseLeave += (s, e) => AnimateScale(1.0, 180);

                _clockTimer = new DispatcherTimer { Interval = _showSeconds ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(10) };
                _clockTimer.Tick += (s, e) =>
                {
                    UpdateClock();
                    if (_layoutDirty) SaveLayout();
                    TrimWorkingSet(false);
                };
                _clockTimer.Start();
                UpdateClock();

                // Event-driven FileSystemWatcher replaces 350ms disk polling (0 idle disk syscalls!)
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
                        if (string.Equals(fn, "island-state.txt", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(fn, "widget-visibility.json", StringComparison.OrdinalIgnoreCase))
                        {
                            try { _window.Dispatcher.BeginInvoke(new Action(SyncVisibility)); } catch { }
                        }
                        else if (string.Equals(fn, "desktop-mode.json", StringComparison.OrdinalIgnoreCase))
                        {
                            try { _window.Dispatcher.BeginInvoke(new Action(() => SyncDesktopMode(false))); } catch { }
                        }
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

                _window.ContentRendered += (s, e) =>
                {
                    if (_clockEntered) return;
                    _clockEntered = true;
                    var fade = new DoubleAnimation(0.0, 1.0, new Duration(TimeSpan.FromMilliseconds(300))) { EasingFunction = Ease(false) };
                    _window.BeginAnimation(UIElement.OpacityProperty, fade);
                    if (_clockScale != null)
                    {
                        _clockScale.ScaleX = 0.975; _clockScale.ScaleY = 0.975;
                        AnimateScale(1.0, 300);
                    }
                    SyncDesktopMode(true);
                    SyncVisibility();
                    var initTrim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    initTrim.Tick += (ts, te) => { initTrim.Stop(); TrimWorkingSet(true); };
                    initTrim.Start();
                };

                _window.Closed += (s, e) =>
                {
                    try { if (_watcher != null) _watcher.Dispose(); } catch { }
                    SaveLayout();
                    Dispatcher.ExitAllFrames();
                };

                _window.Opacity = 0;
                _window.Show();
                Dispatcher.Run();
                return 0;
            }
        }
    }
}
