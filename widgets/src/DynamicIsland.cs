using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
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
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("DynamicIsland")]
[assembly: System.Reflection.AssemblyProduct("GlassDesktop Suite")]
[assembly: System.Reflection.AssemblyVersion("3.3.0.0")]

namespace GlassDesktop
{
    public static class DynamicIslandApp
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string WeatherCityPath = Path.Combine(BaseDir, "weather-city.json");
        private static readonly string FlagTaskbarShow = Path.Combine(BaseDir, "taskbar-show.flag");
        private static readonly string FlagHideIcons = Path.Combine(BaseDir, "hide-desktop-icons.flag");
        private static readonly string MsgPath = Path.Combine(BaseDir, "island-message.txt");
        private static readonly string CmdPath = Path.Combine(BaseDir, "island-command.txt");
        private static readonly string StatePath = Path.Combine(BaseDir, "island-state.txt");
        private static readonly string VisibilityPath = Path.Combine(BaseDir, "widget-visibility.json");
        private static readonly string FocusStatePath = Path.Combine(BaseDir, "focus-state.json");
        private static readonly string DesktopModePath = Path.Combine(BaseDir, "desktop-mode.json");
        private static readonly string TimezonePath = Path.Combine(BaseDir, "display-timezone.txt");
        private static readonly string LogPath = Path.Combine(BaseDir, "Island.log");
        private static readonly string LauncherExe = Path.Combine(BaseDir, "GlassLauncher.exe");

        // Win32 Native APIs
        private delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string win);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr p, IntPtr c, string cls, string win);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("shell32.dll")] private static extern uint SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);
        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public int left, top, right, bottom;
            public int lParam;
        }
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int index, int value);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);
        [DllImport("kernel32.dll")] private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] private struct FILETIME { public uint dwLowDateTime; public uint dwHighDateTime; }
        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        // Pre-frozen brushes (zero per-tick allocations!)
        private static readonly SolidColorBrush BrushCyanActive = Freeze(new SolidColorBrush(Color.FromRgb(0x55, 0xD6, 0xFF)));
        private static readonly SolidColorBrush BrushCyanPaused = Freeze(new SolidColorBrush(Color.FromRgb(0x7F, 0xA9, 0xC5)));
        private static readonly SolidColorBrush BrushIdleDot    = Freeze(new SolidColorBrush(Color.FromRgb(0x3B, 0xC9, 0xB8)));
        private static readonly SolidColorBrush BrushFocusDot   = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0x8A)));
        private static readonly SolidColorBrush BrushIdleMusic  = Freeze(new SolidColorBrush(Color.FromRgb(0x6F, 0x8E, 0xA4)));
        private static readonly SolidColorBrush BrushPinOn      = Freeze(new SolidColorBrush(Color.FromRgb(0x58, 0xC8, 0xFF)));
        private static readonly SolidColorBrush BrushPinOff     = Freeze(new SolidColorBrush(Color.FromRgb(0x96, 0xC5, 0xDC)));
        private static readonly SolidColorBrush BrushRank       = Freeze(new SolidColorBrush(Color.FromRgb(0x7A, 0xCE, 0xF4)));
        private static readonly SolidColorBrush BrushProcName   = Freeze(new SolidColorBrush(Color.FromRgb(0xE4, 0xF6, 0xFF)));
        private static readonly SolidColorBrush BrushProcVal    = Freeze(new SolidColorBrush(Color.FromRgb(0xA6, 0xDB, 0xF5)));
        private static readonly SolidColorBrush BgCollapsed     = Freeze(new SolidColorBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00)));
        private static readonly SolidColorBrush BgExpanded      = Freeze(new SolidColorBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00)));

        private static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

        private static Window _window, _toastWindow;
        private static Border _island, _idleArt, _idleImage, _albumArt, _albumImage, _weatherTile, _sysTile;
        private static Grid _islandInner, _idlePanel, _expandedPanel;
        private static StackPanel _idleClockPanel;
        private static ScaleTransform _islandScale, _dashScale;
        private static System.Windows.Shapes.Ellipse _idleDot, _musicDot;
        private static TextBlock _pinText, _batteryText, _volumeText, _idleClock, _idleClockSub, _idleGlyph, _idleTopLine, _idleBottomLine;
        private static TextBlock _bigTime, _bigSeconds, _bigDate, _bigGreet, _bigUptime;
        private static TextBlock _weatherBig, _weatherSub, _weatherDetail, _windText;
        private static TextBlock _procText, _cpuText, _ramText, _netText;
        private static ProgressBar _cpuBar, _ramBar, _musicProgress;
        private static StackPanel _sysTopList;
        private static TextBlock _musicStateText, _musicTitle, _musicArtist, _musicAlbum, _musicTime, _musicMode, _musicLyric, _albumGlyph;
        private static Button _btnPrev, _btnPlay, _btnNext, _btnVolume, _btnBrightness, _btnNetwork, _btnTaskbar, _btnIcons, _btnWallpaper, _btnTrim, _btnSearch, _btnMessage, _btnFolia, _btnPin;
        private static TextBlock _toastTitle, _toastText, _toastTime;
        private static Canvas _idleVizCanvas;
        private static readonly System.Windows.Shapes.Rectangle[] _vizBars = new System.Windows.Shapes.Rectangle[12];
        private static readonly System.Windows.Shapes.Rectangle[] _idleBars = new System.Windows.Shapes.Rectangle[5];

        private static DispatcherTimer _collapseTimer, _toastTimer, _vizTimer, _hoverExpandTimer, _leaveGraceTimer;
        private static int _guofengCycleIdx = 0;
        private static FileSystemWatcher _watcher;
        private static double _dpiX = 1.0, _dpiY = 1.0;
        private static DateTime _lastTrimUtc = DateTime.MinValue;
        private static readonly StringBuilder _winTextSb = new StringBuilder(160);
        private static TimeZoneInfo _cachedTz = null;

        private static void TrimWorkingSet(bool force = false)
        {
            if (!force && (DateTime.UtcNow - _lastTrimUtc).TotalMinutes < 10) return;
            _lastTrimUtc = DateTime.UtcNow;
            MediaHub.TrimWorkingSet();
        }

        private static void SetText(TextBlock tb, string val)
        {
            if (tb != null && tb.Text != val) tb.Text = val;
        }

        private static void SetVis(UIElement el, Visibility vis)
        {
            if (el != null && el.Visibility != vis) el.Visibility = vis;
        }
        private static bool _expanded = false;
        private static bool _pinned = false;
        private static bool _islandHidden = false;
        private static bool _guardHidden = false;
        private static bool _zenMode = false;
        private static bool _focusActive = false;
        private static bool _focusRunning = false;
        private static string _focusLabel = "专注";
        private static string _focusTask = "";
        private static DateTime _focusEndUtc = DateTime.MinValue;
        private static DateTime _lastExpand = DateTime.MinValue;
        private static DateTime _lastIslandUse = DateTime.Now;
        private static readonly DateTime _startupTime = DateTime.Now;
        private static DateTime _lastWeather = DateTime.MinValue;
        private static bool _weatherFetching = false;
        private static string _currentCityName = "长沙";
        private static string _weatherShortSummary = "天气同步中";
        private static int _lastCpuPct = 0;
        private static string _lastRamSummary = "--";
        private static string _lastCoverKey = "";
        private static ulong _prevIdle, _prevKernel, _prevUser;
        private static double _lastNetRx = 0, _lastNetTx = 0;
        private static DateTime? _lastNetTime = null;
        private static DateTime _lastMsgWrite = DateTime.MinValue;
        private static DateTime _lastVisWriteUtc = DateTime.MinValue;
        private static readonly HashSet<IntPtr> _seenChatHwnds = new HashSet<IntPtr>();
        private static int _tick = 0;
        private static readonly Random _rng = new Random();
        private static readonly Regex _chatRegex = new Regex(@"^(微信|WeChat|Weixin|QQ|飞书|Feishu|钉钉|DingTalk|Telegram|WhatsApp|Outlook|Discord)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private const string IslandXaml = @"
<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Title=""Dynamic Island"" Width=""440"" Height=""64""
        WindowStyle=""None"" AllowsTransparency=""True"" Background=""Transparent""
        ShowInTaskbar=""False"" Topmost=""False"" ResizeMode=""NoResize""
        ShowActivated=""False"" Focusable=""False"" WindowStartupLocation=""Manual""
        FontFamily=""Segoe UI Variable Display, Microsoft YaHei UI"" UseLayoutRounding=""True"" SnapsToDevicePixels=""True""
        TextOptions.TextFormattingMode=""Ideal"" TextOptions.TextRenderingMode=""ClearType"">
  <Window.Resources>
    <DropShadowEffect x:Key=""IslandTextShadow"" Color=""#FF000000"" BlurRadius=""8"" ShadowDepth=""1.5"" Opacity=""0.88"" RenderingBias=""Performance""/>
    <Style x:Key=""HubButton"" TargetType=""Button"">
      <Setter Property=""Foreground"" Value=""#ECF8FF""/>
      <Setter Property=""FontSize"" Value=""10""/>
      <Setter Property=""Padding"" Value=""10,5""/>
      <Setter Property=""Margin"" Value=""0,0,6,0""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""bg"" Background=""Transparent"" BorderThickness=""0"" CornerRadius=""10"" Padding=""{TemplateBinding Padding}"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""bg"" Property=""Background"" Value=""#34E6F4FF""/></Trigger>
              <Trigger Property=""IsPressed"" Value=""True""><Setter TargetName=""bg"" Property=""Background"" Value=""#55C8E4F4""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key=""Tile"" TargetType=""Border"">
      <Setter Property=""Background"" Value=""Transparent""/>
      <Setter Property=""BorderBrush"" Value=""Transparent""/>
      <Setter Property=""BorderThickness"" Value=""0""/>
      <Setter Property=""CornerRadius"" Value=""18""/>
      <Setter Property=""Padding"" Value=""14""/>
      <Setter Property=""Margin"" Value=""5""/>
      <Setter Property=""RenderTransformOrigin"" Value=""0.5,0.5""/>
      <Setter Property=""RenderTransform"">
        <Setter.Value><ScaleTransform ScaleX=""1"" ScaleY=""1""/></Setter.Value>
      </Setter>
      <Style.Triggers>
        <Trigger Property=""IsMouseOver"" Value=""True"">
          <Setter Property=""Background"" Value=""#20143248""/>
          <Setter Property=""RenderTransform"">
            <Setter.Value><ScaleTransform ScaleX=""1.008"" ScaleY=""1.008""/></Setter.Value>
          </Setter>
        </Trigger>
      </Style.Triggers>
    </Style>
    <Style x:Key=""Bar"" TargetType=""ProgressBar"">
      <Setter Property=""Height"" Value=""5""/>
      <Setter Property=""Background"" Value=""#30CDEBFF""/>
      <Setter Property=""Foreground"" Value=""#FF58C8FF""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""ProgressBar"">
            <Grid>
              <Border x:Name=""PART_Track"" Background=""{TemplateBinding Background}"" CornerRadius=""2.5""/>
              <Border x:Name=""PART_Indicator"" HorizontalAlignment=""Left"" Background=""{TemplateBinding Foreground}"" CornerRadius=""2.5""/>
            </Grid>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
    <Style x:Key=""MediaButton"" TargetType=""Button"">
      <Setter Property=""Foreground"" Value=""#ECF8FF""/>
      <Setter Property=""FontFamily"" Value=""Segoe UI Symbol""/>
      <Setter Property=""FontSize"" Value=""13""/>
      <Setter Property=""Width"" Value=""30""/>
      <Setter Property=""Height"" Value=""26""/>
      <Setter Property=""Margin"" Value=""0,0,4,0""/>
      <Setter Property=""Cursor"" Value=""Hand""/>
      <Setter Property=""FocusVisualStyle"" Value=""{x:Null}""/>
      <Setter Property=""Template"">
        <Setter.Value>
          <ControlTemplate TargetType=""Button"">
            <Border x:Name=""b"" Background=""Transparent"" BorderThickness=""0"" CornerRadius=""9"">
              <ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
            </Border>
            <ControlTemplate.Triggers>
              <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""b"" Property=""Background"" Value=""#36E6F4FF""/></Trigger>
              <Trigger Property=""IsPressed"" Value=""True""><Setter TargetName=""b"" Property=""Background"" Value=""#55C8E4F4""/></Trigger>
            </ControlTemplate.Triggers>
          </ControlTemplate>
        </Setter.Value>
      </Setter>
    </Style>
  </Window.Resources>
  <Grid>
    <!-- Pure borderless Dynamic Island (zero frame border, fully transparent when collapsed!) -->
    <Border x:Name=""Island"" Width=""388"" Height=""44""
            HorizontalAlignment=""Center"" VerticalAlignment=""Top""
            Margin=""0,6,0,0"" CornerRadius=""22""
            Background=""#01000000""
            BorderBrush=""Transparent"" BorderThickness=""0"">
      <Border.RenderTransform>
        <ScaleTransform x:Name=""IslandScale"" ScaleX=""1"" ScaleY=""1""/>
      </Border.RenderTransform>
      <Grid x:Name=""IslandInner"">
        <!-- Crisp 2-line Collapsed Floating Bar (zero border!) -->
        <Grid x:Name=""IdlePanel"" Margin=""14,0,14,0"" Effect=""{StaticResource IslandTextShadow}"">
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width=""Auto""/>
            <ColumnDefinition Width=""*""/>
            <ColumnDefinition Width=""Auto""/>
            <ColumnDefinition Width=""18""/>
          </Grid.ColumnDefinitions>
          <StackPanel x:Name=""IdleClockPanel"" Grid.Column=""0"" Orientation=""Horizontal"" VerticalAlignment=""Center"" Margin=""2,0,10,0"">
            <TextBlock x:Name=""IdleClock"" Text=""22:00"" FontSize=""15.5"" FontWeight=""SemiBold"" Foreground=""#ECF8FF"" VerticalAlignment=""Center""/>
            <TextBlock x:Name=""IdleClockSub"" Text=""周二"" FontSize=""9.5"" Foreground=""#98CBE2"" VerticalAlignment=""Center"" Margin=""5,1,0,0""/>
          </StackPanel>
          <Border x:Name=""IdleArt"" Visibility=""Collapsed"" Grid.Column=""0"" Width=""28"" Height=""28"" CornerRadius=""8"" VerticalAlignment=""Center"" Margin=""0,0,10,0"" ClipToBounds=""True"" Background=""Transparent"" BorderThickness=""0"">
            <Grid>
              <TextBlock x:Name=""IdleGlyph"" Text=""♪"" FontFamily=""Segoe UI Symbol"" FontSize=""15"" Foreground=""#F2D29B"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
              <Border x:Name=""IdleImage"" Background=""Transparent"" CornerRadius=""8""/>
            </Grid>
          </Border>
          <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"" Margin=""0,0,8,0"">
            <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
              <Ellipse x:Name=""IdleDot"" Width=""5"" Height=""5"" Fill=""#3BC9B8"" Margin=""0,0,6,0"" VerticalAlignment=""Center""/>
              <TextBlock x:Name=""IdleTopLine"" Text=""天气同步中"" FontSize=""11.5"" FontWeight=""SemiBold"" Foreground=""#ECF8FF"" TextTrimming=""CharacterEllipsis"" MaxWidth=""200""/>
            </StackPanel>
            <TextBlock x:Name=""IdleBottomLine"" Text=""CPU --% · RAM --"" FontSize=""9"" Foreground=""#9FD0E6"" TextTrimming=""CharacterEllipsis"" Margin=""11,0.5,0,0""/>
          </StackPanel>
          <Canvas x:Name=""IdleVizCanvas"" Grid.Column=""2"" Width=""34"" Height=""18"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"" Visibility=""Collapsed"" Margin=""0,0,4,0"">
            <Rectangle x:Name=""IB1"" Width=""3"" Height=""4"" Fill=""#55D6FF"" Opacity=""0.65"" Canvas.Left=""0"" Canvas.Bottom=""0"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""IB2"" Width=""3"" Height=""8"" Fill=""#55D6FF"" Opacity=""0.75"" Canvas.Left=""7"" Canvas.Bottom=""0"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""IB3"" Width=""3"" Height=""5"" Fill=""#55D6FF"" Opacity=""0.65"" Canvas.Left=""14"" Canvas.Bottom=""0"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""IB4"" Width=""3"" Height=""10"" Fill=""#55D6FF"" Opacity=""0.80"" Canvas.Left=""21"" Canvas.Bottom=""0"" RadiusX=""1.5"" RadiusY=""1.5""/>
            <Rectangle x:Name=""IB5"" Width=""3"" Height=""6"" Fill=""#55D6FF"" Opacity=""0.70"" Canvas.Left=""28"" Canvas.Bottom=""0"" RadiusX=""1.5"" RadiusY=""1.5""/>
          </Canvas>
          <Grid Grid.Column=""3"" Width=""8"" Height=""8"" VerticalAlignment=""Center"" HorizontalAlignment=""Right"">
            <Ellipse Width=""5"" Height=""5"" Fill=""#F2D29B"" Opacity=""0.88""/>
          </Grid>
        </Grid>
        <!-- Expanded 3-Column Pure Borderless Floating Dashboard -->
        <Grid x:Name=""ExpandedPanel"" Visibility=""Collapsed"" Margin=""24,14,24,14"" Effect=""{StaticResource IslandTextShadow}"">
          <Grid.RowDefinitions>
            <RowDefinition Height=""40""/>
            <RowDefinition Height=""1""/>
            <RowDefinition Height=""*""/>
            <RowDefinition Height=""46""/>
          </Grid.RowDefinitions>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width=""1.08*""/>
            <ColumnDefinition Width=""1.08*""/>
            <ColumnDefinition Width=""1.2*""/>
          </Grid.ColumnDefinitions>
          <Grid Grid.Row=""0"" Grid.ColumnSpan=""3"">
            <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
              <Ellipse Width=""6"" Height=""6"" Fill=""#2BC7B5"" Margin=""0,0,8,0""/>
              <TextBlock Text=""DYNAMIC ISLAND"" FontSize=""10"" FontWeight=""SemiBold"" Foreground=""#ECF8FF"" VerticalAlignment=""Center""/>
              <TextBlock Text=""· 灵动中枢"" FontSize=""10"" Foreground=""#B9DDED"" Margin=""8,0,0,0"" VerticalAlignment=""Center""/>
            </StackPanel>
            <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"" VerticalAlignment=""Center"">
              <Ellipse Width=""5"" Height=""5"" Fill=""#19B3A7"" Margin=""0,0,6,0""/>
              <TextBlock Text=""LIVE"" FontSize=""9"" Foreground=""#9CC9DC""/>
              <TextBlock x:Name=""VolumeText"" Text=""🔊 --%"" FontSize=""9"" Foreground=""#7ADFFF"" Margin=""12,0,0,0"" Cursor=""Hand"" ToolTip=""点击一键静音/取消静音""/>
              <TextBlock x:Name=""BatteryText"" Text=""⚡ --%"" FontSize=""9"" Foreground=""#88E2D4"" Margin=""12,0,0,0""/>
              <TextBlock x:Name=""PinText"" Text=""CLICK TO PIN"" FontSize=""8.5"" Foreground=""#96C5DC"" Margin=""12,0,0,0""/>
              <TextBlock x:Name=""BigUptime"" Text=""已运行 0m"" FontSize=""9"" Foreground=""#A9D4E7"" Margin=""12,0,0,0""/>
            </StackPanel>
          </Grid>
          <Border Grid.Row=""1"" Grid.ColumnSpan=""3"" Background=""Transparent"" Margin=""4,0,4,4""/>
          <Border x:Name=""WeatherTile"" Grid.Row=""2"" Grid.Column=""0"" Style=""{StaticResource Tile}"" Cursor=""Hand"" ToolTip=""点击立即刷新长沙实时天气"">
            <StackPanel>
              <TextBlock Text=""CHANGSHA"" FontSize=""9"" FontWeight=""SemiBold"" Foreground=""#F2D29B""/>
              <StackPanel Orientation=""Horizontal"" Margin=""0,2,0,0"">
                <TextBlock x:Name=""BigTime"" Text=""22:00"" FontSize=""40"" FontWeight=""SemiBold"" Foreground=""#ECF8FF""/>
                <TextBlock x:Name=""BigSeconds"" Text=""00"" FontSize=""14"" FontWeight=""SemiBold"" Foreground=""#55D6FF"" VerticalAlignment=""Bottom"" Margin=""7,0,0,7""/>
              </StackPanel>
              <TextBlock x:Name=""BigDate"" Text=""12月8日 星期二"" FontSize=""12"" Foreground=""#ECF8FF"" Margin=""0,1,0,0""/>
              <TextBlock x:Name=""BigGreet"" Text=""晚上好，今天也很有秩序"" FontSize=""10"" Foreground=""#C2E3F2"" Margin=""0,5,0,0""/>
              <StackPanel Orientation=""Horizontal"" Margin=""0,9,0,0"">
                <TextBlock x:Name=""WeatherBig"" Text=""--°"" FontSize=""28"" FontWeight=""SemiBold"" Foreground=""#ECF8FF""/>
                <TextBlock x:Name=""WeatherSub"" Text=""获取中"" FontSize=""11"" Foreground=""#B5DCEF"" VerticalAlignment=""Center"" Margin=""8,0,0,0""/>
              </StackPanel>
              <TextBlock x:Name=""WeatherDetail"" Text=""体感 --° · 湿度 --%"" FontSize=""9"" Foreground=""#C2E3F2"" Margin=""0,3,0,0""/>
              <TextBlock x:Name=""WindText"" Text=""风速 --"" FontSize=""9"" Foreground=""#B5DCEF"" Margin=""0,3,0,0""/>
            </StackPanel>
          </Border>
          <Border x:Name=""SysTile"" Grid.Row=""2"" Grid.Column=""1"" Style=""{StaticResource Tile}"" Cursor=""Hand"" ToolTip=""点击打开任务管理器"">
            <StackPanel>
              <DockPanel>
                <TextBlock Text=""SYSTEM"" FontSize=""9"" FontWeight=""SemiBold"" Foreground=""#68D2FF""/>
                <TextBlock x:Name=""ProcText"" Text=""PROC --"" DockPanel.Dock=""Right"" FontSize=""9"" Foreground=""#C2E3F2"" HorizontalAlignment=""Right""/>
              </DockPanel>
              <Grid Margin=""0,10,0,0"">
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width=""34""/>
                  <ColumnDefinition Width=""*""/>
                  <ColumnDefinition Width=""64""/>
                </Grid.ColumnDefinitions>
                <Grid.RowDefinitions>
                  <RowDefinition Height=""Auto""/>
                  <RowDefinition Height=""Auto""/>
                </Grid.RowDefinitions>
                <TextBlock Text=""CPU"" FontSize=""10"" Foreground=""#B5DCEF""/>
                <ProgressBar x:Name=""CpuBar"" Grid.Column=""1"" Style=""{StaticResource Bar}"" VerticalAlignment=""Center"" Margin=""0,0,6,0""/>
                <TextBlock x:Name=""CpuText"" Grid.Column=""2"" Text=""--%"" FontSize=""10"" Foreground=""#ECF8FF"" HorizontalAlignment=""Right""/>
                <TextBlock Text=""RAM"" Grid.Row=""1"" FontSize=""10"" Foreground=""#B5DCEF"" Margin=""0,9,0,0""/>
                <ProgressBar x:Name=""RamBar"" Grid.Row=""1"" Grid.Column=""1"" Style=""{StaticResource Bar}"" Foreground=""#5AA7FF"" VerticalAlignment=""Center"" Margin=""0,9,6,0""/>
                <TextBlock x:Name=""RamText"" Grid.Row=""1"" Grid.Column=""2"" Text=""--"" FontSize=""10"" Foreground=""#ECF8FF"" HorizontalAlignment=""Right"" Margin=""0,9,0,0""/>
              </Grid>
              <TextBlock x:Name=""NetText"" Text=""NET ↓ 0 B/s  ↑ 0 B/s"" FontSize=""8.5"" Foreground=""#4EE2D0"" Margin=""0,9,0,0""/>
              <TextBlock Text=""TOP APPS (GROUPED RAM)"" FontSize=""8"" FontWeight=""SemiBold"" Foreground=""#88C8E8"" Margin=""0,10,0,5""/>
              <StackPanel x:Name=""SysTopList"">
                <TextBlock Text=""读取中…"" FontSize=""10"" Foreground=""#D6F0FF""/>
              </StackPanel>
            </StackPanel>
          </Border>
          <Border Grid.Row=""2"" Grid.Column=""2"" Style=""{StaticResource Tile}"">
            <StackPanel>
              <DockPanel>
                <TextBlock Text=""NOW PLAYING"" FontSize=""9"" FontWeight=""SemiBold"" Foreground=""#68D2FF""/>
                <StackPanel DockPanel.Dock=""Right"" Orientation=""Horizontal"" HorizontalAlignment=""Right"">
                  <Ellipse x:Name=""MusicDot"" Width=""6"" Height=""6"" Fill=""#B9DDED"" VerticalAlignment=""Center"" Margin=""0,0,5,0""/>
                  <TextBlock x:Name=""MusicStateText"" Text=""双通道待命"" FontSize=""9"" Foreground=""#C2E3F2""/>
                </StackPanel>
              </DockPanel>
              <Grid Margin=""0,9,0,0"">
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width=""46""/>
                  <ColumnDefinition Width=""*""/>
                </Grid.ColumnDefinitions>
                <Border x:Name=""AlbumArt"" Width=""42"" Height=""42"" CornerRadius=""12"" HorizontalAlignment=""Left"" ClipToBounds=""True"" Cursor=""Hand"" Background=""Transparent"" BorderThickness=""0"">
                  <Grid>
                    <TextBlock x:Name=""AlbumGlyph"" Text=""♪"" FontFamily=""Segoe UI Symbol"" FontSize=""23"" Foreground=""#F2D29B"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""/>
                    <Border x:Name=""AlbumImage"" Background=""Transparent"" CornerRadius=""12""/>
                  </Grid>
                </Border>
                <StackPanel Grid.Column=""1"" VerticalAlignment=""Center"" Margin=""8,0,0,0"">
                  <TextBlock x:Name=""MusicTitle"" Text=""等待媒体播放"" FontSize=""12"" FontWeight=""SemiBold"" Foreground=""#ECF8FF"" TextTrimming=""CharacterEllipsis"" Cursor=""Hand""/>
                  <TextBlock x:Name=""MusicArtist"" Text=""Folia · 汽水 · 酷狗 · 浏览器"" FontSize=""9"" Foreground=""#B5DCEF"" Margin=""0,3,0,0"" TextTrimming=""CharacterEllipsis""/>
                  <TextBlock x:Name=""MusicAlbum"" Text="""" FontSize=""8"" Foreground=""#9CC9DC"" Margin=""0,2,0,0"" TextTrimming=""CharacterEllipsis""/>
                </StackPanel>
              </Grid>
              <ProgressBar x:Name=""MusicProgress"" Style=""{StaticResource Bar}"" Foreground=""#55D6FF"" Height=""4"" Margin=""0,8,0,0"" Value=""0""/>
              <DockPanel Margin=""0,3,0,0"">
                <TextBlock x:Name=""MusicTime"" Text=""00:00 / 00:00"" FontSize=""8"" Foreground=""#B9DDED""/>
                <TextBlock x:Name=""MusicMode"" Text=""Folia / SMTC"" DockPanel.Dock=""Right"" FontSize=""8"" Foreground=""#55D6FF"" HorizontalAlignment=""Right""/>
              </DockPanel>
              <Grid Margin=""0,6,0,0"">
                <Grid.ColumnDefinitions>
                  <ColumnDefinition Width=""Auto""/>
                  <ColumnDefinition Width=""*""/>
                </Grid.ColumnDefinitions>
                <StackPanel Orientation=""Horizontal"">
                  <Button x:Name=""BtnPrev"" Style=""{StaticResource MediaButton}"" Content=""⏮"" ToolTip=""上一首""/>
                  <Button x:Name=""BtnPlay"" Style=""{StaticResource MediaButton}"" Content=""▶"" ToolTip=""播放 / 暂停""/>
                  <Button x:Name=""BtnNext"" Style=""{StaticResource MediaButton}"" Content=""⏭"" ToolTip=""下一首""/>
                </StackPanel>
                <Canvas Grid.Column=""1"" Width=""96"" Height=""24"" HorizontalAlignment=""Right"" Margin=""4,0,0,0"">
                  <Rectangle x:Name=""Viz1"" Canvas.Left=""0"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz2"" Canvas.Left=""8"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz3"" Canvas.Left=""16"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz4"" Canvas.Left=""24"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz5"" Canvas.Left=""32"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz6"" Canvas.Left=""40"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz7"" Canvas.Left=""48"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz8"" Canvas.Left=""56"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz9"" Canvas.Left=""64"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz10"" Canvas.Left=""72"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz11"" Canvas.Left=""80"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                  <Rectangle x:Name=""Viz12"" Canvas.Left=""88"" Canvas.Bottom=""0"" Width=""3"" Height=""3"" Fill=""#55D6FF"" Opacity=""0.4""/>
                </Canvas>
              </Grid>
              <TextBlock x:Name=""MusicLyric"" Text=""支持全局播放器封面、进度与滚轮调音量"" FontSize=""8"" Foreground=""#B9DDED"" Margin=""0,4,0,0"" TextTrimming=""CharacterEllipsis""/>
            </StackPanel>
          </Border>
          <Grid Grid.Row=""3"" Grid.ColumnSpan=""3"" Margin=""0,4,0,0"">
            <StackPanel Orientation=""Horizontal"" VerticalAlignment=""Center"">
              <TextBlock Text=""CONTROL CENTER"" FontSize=""8"" Foreground=""#9CC9DC"" VerticalAlignment=""Center"" Margin=""0,0,10,0""/>
              <Button x:Name=""BtnVolume"" Content=""音量"" Style=""{StaticResource HubButton}""/>
              <Button x:Name=""BtnBrightness"" Content=""亮度"" Style=""{StaticResource HubButton}""/>
              <Button x:Name=""BtnNetwork"" Content=""网络"" Style=""{StaticResource HubButton}""/>
              <Button x:Name=""BtnTaskbar"" Content=""任务栏"" Style=""{StaticResource HubButton}""/>
              <Button x:Name=""BtnIcons"" Content=""图标"" Style=""{StaticResource HubButton}"" ToolTip=""一键切换桌面图标显示/隐藏""/>
              <Button x:Name=""BtnWallpaper"" Content=""壁纸"" Style=""{StaticResource HubButton}"" ToolTip=""一键切换下一张 Lively 壁纸""/>
              <Button x:Name=""BtnTrim"" Content=""瘦身"" Style=""{StaticResource HubButton}"" ToolTip=""一键整理小组件内存""/>
              <Button x:Name=""BtnSearch"" Content=""秒搜"" Style=""{StaticResource HubButton}"" ToolTip=""打开 Everything 全盘毫秒搜索 (Alt+Space)""/>
              <Button x:Name=""BtnMessage"" Content=""意境"" Style=""{StaticResource HubButton}"" ToolTip=""一键轮换国风画卷天气（自动/晴/雨/雪/雷/雾）""/>
              <Button x:Name=""BtnFolia"" Content=""播放器"" Style=""{StaticResource HubButton}""/>
              <Button x:Name=""BtnPin"" Content=""固定"" Style=""{StaticResource HubButton}""/>
            </StackPanel>
            <TextBlock Text=""NATIVE X64 · v3.3 · ZERO-BORDER"" FontSize=""8"" Foreground=""#98BDD0"" HorizontalAlignment=""Right"" VerticalAlignment=""Center""/>
          </Grid>
        </Grid>
      </Grid>
    </Border>
  </Grid>
</Window>";

        private const string ToastXaml = @"
<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Title=""Island Toast"" Width=""464"" Height=""80""
        WindowStyle=""None"" AllowsTransparency=""True"" Background=""Transparent""
        ShowInTaskbar=""False"" Topmost=""False"" ResizeMode=""NoResize""
        ShowActivated=""False"" Focusable=""False"" WindowStartupLocation=""Manual""
        FontFamily=""Segoe UI Variable Display, Microsoft YaHei UI"" UseLayoutRounding=""True"" SnapsToDevicePixels=""True""
        TextOptions.TextFormattingMode=""Ideal"" TextOptions.TextRenderingMode=""ClearType"">
  <Window.Resources>
    <DropShadowEffect x:Key=""ToastTextShadow"" Color=""#FF000000"" BlurRadius=""8"" ShadowDepth=""1.5"" Opacity=""0.88"" RenderingBias=""Performance""/>
  </Window.Resources>
  <Grid>
    <Border Width=""440"" Height=""56"" HorizontalAlignment=""Center"" VerticalAlignment=""Center""
            CornerRadius=""18"" Background=""Transparent"" BorderBrush=""Transparent"" BorderThickness=""0"">
      <Grid Margin=""15,0"" Effect=""{StaticResource ToastTextShadow}"">
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width=""Auto""/>
          <ColumnDefinition Width=""*""/>
          <ColumnDefinition Width=""Auto""/>
        </Grid.ColumnDefinitions>
        <Border Width=""2.5"" Height=""24"" Background=""#F2D29B"" CornerRadius=""1.25"" VerticalAlignment=""Center""/>
        <StackPanel Grid.Column=""1"" Margin=""12,0,8,0"" VerticalAlignment=""Center"">
          <TextBlock x:Name=""ToastTitle"" Text=""新消息"" FontSize=""9"" FontWeight=""SemiBold"" Foreground=""#F2D29B""/>
          <TextBlock x:Name=""ToastText"" Text=""消息弹窗已就绪"" FontSize=""12.5"" Foreground=""#ECF8FF""
                     TextTrimming=""CharacterEllipsis"" Margin=""0,1.5,0,0""/>
        </StackPanel>
        <TextBlock Grid.Column=""2"" x:Name=""ToastTime"" Text=""现在"" FontSize=""9"" Foreground=""#9CC9DC""
                   VerticalAlignment=""Center""/>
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

        private static void WriteIslandState(string state)
        {
            try { File.WriteAllText(StatePath, state, new UTF8Encoding(false)); }
            catch { }
        }

        private static EasingFunctionBase Ease(bool easeIn, bool quintic = false)
        {
            var mode = easeIn ? EasingMode.EaseIn : EasingMode.EaseOut;
            return quintic ? (EasingFunctionBase)new QuinticEase { EasingMode = mode } : new CubicEase { EasingMode = mode };
        }

        private static void UpdateIslandClip()
        {
            if (_islandInner == null) return;
            double w = _islandInner.ActualWidth;
            double h = _islandInner.ActualHeight;
            if (w > 0 && h > 0)
            {
                double r = Math.Max(0, _island.CornerRadius.TopLeft - 1);
                _islandInner.Clip = new RectangleGeometry(new Rect(0, 0, w, h), r, r);
            }
        }

        private static void CenterIsland()
        {
            _window.Left = Math.Floor((SystemParameters.PrimaryScreenWidth - _window.Width) / 2.0);
        }

        private static void AnimateOpacity(double target)
        {
            var a = new DoubleAnimation(_window.Opacity, target, new Duration(TimeSpan.FromMilliseconds(180))) { EasingFunction = Ease(false) };
            _window.BeginAnimation(UIElement.OpacityProperty, a);
        }

        private static void ShowIsland()
        {
            _islandHidden = false;
            _lastIslandUse = DateTime.Now;
            if (!_guardHidden)
            {
                _window.BeginAnimation(UIElement.OpacityProperty, null);
                _window.Opacity = 1.0;
                _window.Top = 4;
            }
        }

        private static void HideIsland()
        {
            if (_expanded || _pinned || _toastWindow.IsVisible || _window.IsMouseOver || _guardHidden) return;
            _islandHidden = true;
            AnimateOpacity(0.42);
        }

        private static void ExpandIsland()
        {
            if (_expanded) return;
            try
            {
                _collapseTimer.Stop();
                ShowIsland();
                _expanded = true;
                _lastExpand = DateTime.Now;
                _window.Width = 980;
                _window.Height = 416;
                CenterIsland();

                // Refresh expanded metrics immediately on expand!
                UpdateStatsAndNetwork(true);
                UpdateTopProcesses();
                UpdateMediaDisplay();

                _island.BeginAnimation(FrameworkElement.WidthProperty, null);
                _island.BeginAnimation(FrameworkElement.HeightProperty, null);
                _island.Width = 388;
                _island.Height = 44;

                var wa = new DoubleAnimation(388, 940, new Duration(TimeSpan.FromMilliseconds(300))) { EasingFunction = Ease(false, true), FillBehavior = FillBehavior.HoldEnd };
                var ha = new DoubleAnimation(44, 384, new Duration(TimeSpan.FromMilliseconds(300))) { EasingFunction = Ease(false, true), FillBehavior = FillBehavior.HoldEnd };
                _island.BeginAnimation(FrameworkElement.WidthProperty, wa);
                _island.BeginAnimation(FrameworkElement.HeightProperty, ha);
                _island.CornerRadius = new CornerRadius(26);
                _island.Background = BgExpanded;

                _idlePanel.Visibility = Visibility.Collapsed;
                _expandedPanel.Visibility = Visibility.Visible;
                _expandedPanel.Opacity = 0;
                _dashScale.ScaleX = 0.96;
                _dashScale.ScaleY = 0.96;

                var fade = new DoubleAnimation(0.0, 1.0, new Duration(TimeSpan.FromMilliseconds(260))) { EasingFunction = Ease(false) };
                var sx = new DoubleAnimation(0.96, 1.0, new Duration(TimeSpan.FromMilliseconds(260))) { EasingFunction = Ease(false) };
                var sy = new DoubleAnimation(0.96, 1.0, new Duration(TimeSpan.FromMilliseconds(260))) { EasingFunction = Ease(false) };
                _expandedPanel.BeginAnimation(UIElement.OpacityProperty, fade);
                _dashScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
                _dashScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);

                if (_toastWindow.IsVisible) _toastWindow.Top = 412;
                WriteIslandState("expanded");
            }
            catch (Exception ex) { WriteLog("expand err: " + ex.Message); }
        }

        private static void CollapseIsland()
        {
            if (!_expanded) return;
            if ((DateTime.Now - _lastExpand).TotalMilliseconds < 380) return;

            ShowIsland();
            _expanded = false;
            _collapseTimer.Stop();

            double curW = _island.ActualWidth > 0 ? _island.ActualWidth : 940;
            double curH = _island.ActualHeight > 0 ? _island.ActualHeight : 384;
            _island.BeginAnimation(FrameworkElement.WidthProperty, null);
            _island.BeginAnimation(FrameworkElement.HeightProperty, null);
            _island.Width = curW;
            _island.Height = curH;

            var wa = new DoubleAnimation(curW, 388, new Duration(TimeSpan.FromMilliseconds(230))) { EasingFunction = Ease(true), FillBehavior = FillBehavior.HoldEnd };
            var ha = new DoubleAnimation(curH, 44, new Duration(TimeSpan.FromMilliseconds(230))) { EasingFunction = Ease(true), FillBehavior = FillBehavior.HoldEnd };
            _island.BeginAnimation(FrameworkElement.WidthProperty, wa);
            _island.BeginAnimation(FrameworkElement.HeightProperty, ha);
            _island.CornerRadius = new CornerRadius(22);

            var fade = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(150))) { EasingFunction = Ease(true) };
            _expandedPanel.BeginAnimation(UIElement.OpacityProperty, fade);

            _idlePanel.Visibility = Visibility.Visible;
            _idlePanel.Opacity = 0;
            var idleFade = new DoubleAnimation(0.0, 1.0, new Duration(TimeSpan.FromMilliseconds(190))) { EasingFunction = Ease(false) };
            _idlePanel.BeginAnimation(UIElement.OpacityProperty, idleFade);

            if (_toastWindow.IsVisible) _toastWindow.Top = 58;
            _lastIslandUse = DateTime.Now;
            _collapseTimer.Start();
            WriteIslandState("collapsed");
        }

        private static void UpdatePinUi()
        {
            if (_pinned)
            {
                _pinText.Text = "PINNED";
                _pinText.Foreground = BrushPinOn;
                _btnPin.Content = "取消固定";
            }
            else
            {
                _pinText.Text = "CLICK TO PIN";
                _pinText.Foreground = BrushPinOff;
                _btnPin.Content = "固定";
            }
        }

        private static void TogglePin()
        {
            _pinned = !_pinned;
            UpdatePinUi();
            if (_pinned) ShowIsland();
            else
            {
                if (!_window.IsMouseOver) CollapseIsland();
                _lastIslandUse = DateTime.Now;
            }
        }

        private static void ShowToast(string title, string text)
        {
            ShowIsland();
            _lastIslandUse = DateTime.Now;
            _toastTitle.Text = title;
            _toastText.Text = text;
            _toastTime.Text = GetDisplayNow().ToString("HH:mm");
            _toastWindow.Top = _expanded ? 412 : 58;
            _toastWindow.Opacity = 1.0;
            _toastWindow.Show();
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        // Taskbar & Desktop Icon Native Controls
        private static void HideTaskbar()
        {
            IntPtr h = FindWindow("Shell_TrayWnd", null);
            if (h != IntPtr.Zero) ShowWindow(h, 0);
            IntPtr s = IntPtr.Zero;
            while ((s = FindWindowEx(IntPtr.Zero, s, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) ShowWindow(s, 0);
        }

        private static void ShowTaskbarWindow()
        {
            IntPtr h = FindWindow("Shell_TrayWnd", null);
            if (h != IntPtr.Zero)
            {
                try
                {
                    var abd = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)), hWnd = h, lParam = 0 };
                    SHAppBarMessage(0x0000000A /* ABM_SETSTATE */, ref abd);
                }
                catch { }
                ShowWindow(h, 5);
            }
            IntPtr s = IntPtr.Zero;
            while ((s = FindWindowEx(IntPtr.Zero, s, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero) ShowWindow(s, 5);
        }

        private static bool IsTaskbarVisible()
        {
            IntPtr h = FindWindow("Shell_TrayWnd", null);
            return h != IntPtr.Zero && IsWindowVisible(h);
        }

        private static void HideWindowByTitlePart(string part)
        {
            EnumWindows((h, l) =>
            {
                if (IsWindowVisible(h))
                {
                    var sb = new StringBuilder(256);
                    GetWindowText(h, sb, 256);
                    if (sb.ToString().IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) ShowWindow(h, 0);
                }
                return true;
            }, IntPtr.Zero);
        }

        private static IntPtr FindDefView()
        {
            IntPtr progman = FindWindow("Progman", null);
            IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView == IntPtr.Zero)
            {
                EnumWindows((h, l) =>
                {
                    IntPtr d = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (d != IntPtr.Zero) { defView = d; return false; }
                    return true;
                }, IntPtr.Zero);
            }
            return defView;
        }

        private static bool AreDesktopIconsVisible()
        {
            IntPtr defView = FindDefView();
            if (defView == IntPtr.Zero) return false;
            IntPtr lv = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
            return lv != IntPtr.Zero && IsWindowVisible(lv);
        }

        private static void SetDesktopIconsVisible(bool wantVisible)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", true))
                {
                    if (key != null) key.SetValue("HideIcons", wantVisible ? 0 : 1, RegistryValueKind.DWord);
                }
                if (AreDesktopIconsVisible() != wantVisible)
                {
                    IntPtr defView = FindDefView();
                    if (defView != IntPtr.Zero)
                        PostMessage(defView, 0x0111 /* WM_COMMAND */, (IntPtr)0x7402, IntPtr.Zero);
                }
            }
            catch { }
        }

        private static void ToggleDesktopIcons()
        {
            bool currentlyHidden = File.Exists(FlagHideIcons);
            if (currentlyHidden)
            {
                try { File.Delete(FlagHideIcons); } catch { }
                SetDesktopIconsVisible(true);
                ShowToast("桌面图标", "已显示桌面图标");
            }
            else
            {
                try { File.WriteAllText(FlagHideIcons, "1", Encoding.UTF8); } catch { }
                SetDesktopIconsVisible(false);
                ShowToast("桌面图标", "已隐藏桌面图标");
            }
        }

        // Keep Windows Taskbar visible by default (manual toggle only, never auto-hide!)
        private static void EnforceTaskbar()
        {
            // Intentionally no-op: user requested Windows Taskbar to remain visible.
        }

        private static void EnforceDesktopClean()
        {
            string[] bad = { "DesktopMgr64", "DesktopAITaskCenter", "Win11ContextMenu", "QQPCExternal" };
            foreach (var n in bad)
            {
                try
                {
                    foreach (var p in Process.GetProcessesByName(n)) { try { p.Kill(); } catch { } finally { p.Dispose(); } }
                }
                catch { }
            }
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
            if (_expanded) _bigSeconds.Text = now.ToString("ss");
            if (now.Minute == _lastMinute) return;
            _lastMinute = now.Minute;

            string[] shortWeeks = { "周日", "周一", "周二", "周三", "周四", "周五", "周六" };
            string[] fullWeeks = { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };
            string hm = now.ToString("HH:mm");
            _idleClock.Text = hm;
            _idleClockSub.Text = shortWeeks[(int)now.DayOfWeek];
            _bigTime.Text = hm;
            _bigDate.Text = now.ToString("MM月dd日") + " " + fullWeeks[(int)now.DayOfWeek];
            int h = now.Hour;
            if (h < 6) _bigGreet.Text = "夜深了，注意休息";
            else if (h < 11) _bigGreet.Text = "早上好，开始有序的一天";
            else if (h < 14) _bigGreet.Text = "中午好，记得补充能量";
            else if (h < 19) _bigGreet.Text = "下午好，保持专注";
            else _bigGreet.Text = "晚上好，今天也很有秩序";
        }

        private static ulong ToUInt64(FILETIME ft) { return ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime; }

        private static string FormatRate(double b)
        {
            if (b >= 1048576) return string.Format("{0:N1} MB/s", b / 1048576.0);
            if (b >= 1024) return string.Format("{0:N0} KB/s", b / 1024.0);
            return string.Format("{0:N0} B/s", b);
        }

        private static void UpdateStatsAndNetwork(bool includeNetwork)
        {
            FILETIME ftIdle, ftKernel, ftUser;
            if (GetSystemTimes(out ftIdle, out ftKernel, out ftUser))
            {
                ulong idle = ToUInt64(ftIdle);
                ulong kernel = ToUInt64(ftKernel);
                ulong user = ToUInt64(ftUser);
                if (_prevKernel != 0)
                {
                    ulong sysDiff = (kernel - _prevKernel) + (user - _prevUser);
                    ulong idleDiff = idle - _prevIdle;
                    if (sysDiff > 0)
                    {
                        _lastCpuPct = (int)Math.Max(0, Math.Min(100, (100.0 * (sysDiff - idleDiff)) / sysDiff));
                        _cpuBar.Value = _lastCpuPct;
                        _cpuText.Text = _lastCpuPct + "%";
                    }
                }
                _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
            }

            var mem = new MEMORYSTATUSEX();
            if (GlobalMemoryStatusEx(mem) && mem.ullTotalPhys > 0)
            {
                double totalGb = Math.Round(mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0), 1);
                double availGb = Math.Round(mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0), 1);
                double usedGb = Math.Round(totalGb - availGb, 1);
                _ramBar.Value = mem.dwMemoryLoad;
                _lastRamSummary = string.Format(CultureInfo.InvariantCulture, "{0:0.0}G", usedGb);
                _ramText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.0}/{1:0.0}G", usedGb, totalGb);
            }

            SYSTEM_POWER_STATUS sps;
            if (GetSystemPowerStatus(out sps) && sps.BatteryLifePercent <= 100)
            {
                SetText(_batteryText, (sps.ACLineStatus == 1 ? "⚡ " : "BAT ") + sps.BatteryLifePercent + "%");
            }
            int volPct; bool volMuted;
            if (MediaHub.GetMasterVolume(out volPct, out volMuted))
            {
                SetText(_volumeText, volMuted ? "🔇 静音" : ("🔊 " + volPct + "%"));
            }

            int mins = (int)Math.Floor((DateTime.Now - _startupTime).TotalMinutes);
            _bigUptime.Text = mins >= 60 ? string.Format("已运行 {0}h{1}m", mins / 60, mins % 60) : ("已运行 " + mins + "m");

            if (!includeNetwork) return;

            try
            {
                DateTime now = DateTime.Now;
                double rx = 0, tx = 0;
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var st = ni.GetIPv4Statistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
                if (_lastNetTime.HasValue)
                {
                    double dt = (now - _lastNetTime.Value).TotalSeconds;
                    if (dt >= 0.2)
                    {
                        _netText.Text = "NET ↓ " + FormatRate(Math.Max(0, (rx - _lastNetRx) / dt)) + "  ↑ " + FormatRate(Math.Max(0, (tx - _lastNetTx) / dt));
                    }
                }
                _lastNetRx = rx; _lastNetTx = tx; _lastNetTime = now;
            }
            catch { }
        }

        // Group multi-process apps (DeepSeek Harness / Edge / Antigravity / Weixin) by ProcessName!
        private static void UpdateTopProcesses()
        {
            try
            {
                Process[] all = Process.GetProcesses();
                _procText.Text = "PROC " + all.Length;
                var grouped = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in all)
                {
                    try
                    {
                        string name = p.ProcessName;
                        long ws = p.WorkingSet64;
                        long cur;
                        grouped.TryGetValue(name, out cur);
                        grouped[name] = cur + ws;
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }

                var top3 = grouped.OrderByDescending(kv => kv.Value).Take(3).ToList();
                _sysTopList.Children.Clear();
                int rank = 1;
                foreach (var kv in top3)
                {
                    double mb = kv.Value / (1024.0 * 1024.0);
                    string memStr = mb >= 1024 ? string.Format(CultureInfo.InvariantCulture, "{0:0.0} GB", mb / 1024.0) : (Math.Round(mb) + " MB");

                    var row = new Grid { Margin = new Thickness(0, 1.5, 0, 1.5) };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });

                    var tbRank = new TextBlock { Text = rank.ToString(), FontSize = 9.5, Foreground = BrushRank };
                    var tbName = new TextBlock { Text = kv.Key, FontSize = 9.5, Foreground = BrushProcName, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 6, 0) };
                    var tbVal  = new TextBlock { Text = memStr, FontSize = 9.5, Foreground = BrushProcVal, HorizontalAlignment = HorizontalAlignment.Right };
                    Grid.SetColumn(tbName, 1);
                    Grid.SetColumn(tbVal, 2);

                    row.Children.Add(tbRank);
                    row.Children.Add(tbName);
                    row.Children.Add(tbVal);
                    _sysTopList.Children.Add(row);
                    rank++;
                }
            }
            catch { }
        }

        private static string WeatherDesc(int code)
        {
            switch (code)
            {
                case 0: return "晴"; case 1: return "大部晴朗"; case 2: return "多云"; case 3: return "阴";
                case 45: return "有雾"; case 48: return "雾凇";
                case 51: return "小毛毛雨"; case 53: return "毛毛雨"; case 55: return "强毛毛雨";
                case 61: return "小雨"; case 63: return "中雨"; case 65: return "大雨";
                case 71: return "小雪"; case 73: return "中雪"; case 75: return "大雪";
                case 80: return "阵雨"; case 81: return "强阵雨"; case 82: return "暴雨";
                case 95: return "雷雨";
                default: return "多云";
            }
        }

        private static void UpdateWeatherAsync()
        {
            if (_weatherFetching) return;
            if ((DateTime.Now - _lastWeather).TotalMinutes < 15 && _weatherBig.Text != "--°") return;
            _weatherFetching = true;
            _lastWeather = DateTime.Now;

            Task.Run(() =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    string cityLabel = "长沙";
                    string lat = "28.2282", lon = "112.9388";
                    try
                    {
                        if (File.Exists(WeatherCityPath))
                        {
                            string cj = File.ReadAllText(WeatherCityPath, Encoding.UTF8);
                            var mc = Regex.Match(cj, "\"city\"\\s*:\\s*\"([^\"]+)\"");
                            var mla = Regex.Match(cj, "\"lat\"\\s*:\\s*(-?[0-9.]+)");
                            var mlo = Regex.Match(cj, "\"lon\"\\s*:\\s*(-?[0-9.]+)");
                            if (mc.Success) cityLabel = mc.Groups[1].Value;
                            if (mla.Success) lat = mla.Groups[1].Value;
                            if (mlo.Success) lon = mlo.Groups[1].Value;
                        }
                    }
                    catch { }
                    _currentCityName = cityLabel;
                    var req = (HttpWebRequest)WebRequest.Create(string.Format(
                        "https://api.open-meteo.com/v1/forecast?latitude={0}&longitude={1}&current=temperature_2m,relative_humidity_2m,apparent_temperature,weather_code,wind_speed_10m,wind_direction_10m&timezone=auto",
                        lat, lon));
                    req.Timeout = 6000;
                    using (var resp = req.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string raw = reader.ReadToEnd();
                        int curIdx = raw.IndexOf("\"current\"", StringComparison.OrdinalIgnoreCase);
                        string cur = curIdx >= 0 ? raw.Substring(curIdx) : raw;

                        Func<string, double> num = key =>
                        {
                            var m = Regex.Match(cur, "\"" + key + "\"\\s*:\\s*(-?[0-9.]+)");
                            double v;
                            return (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) ? v : 0;
                        };

                        int temp = (int)Math.Round(num("temperature_2m"));
                        int feels = (int)Math.Round(num("apparent_temperature"));
                        int hum = (int)Math.Round(num("relative_humidity_2m"));
                        int wind = (int)Math.Round(num("wind_speed_10m"));
                        double deg = num("wind_direction_10m");
                        int code = (int)Math.Round(num("weather_code"));
                        string[] dirs = { "北风", "东北风", "东风", "东南风", "南风", "西南风", "西风", "西北风" };
                        string dir = dirs[((int)((deg + 22.5) / 45.0)) % 8];
                        string desc = WeatherDesc(code);

                        _window.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            _weatherShortSummary = cityLabel + " " + temp + "° " + desc;
                            _weatherBig.Text = temp + "°";
                            _weatherSub.Text = desc;
                            _weatherDetail.Text = string.Format("体感 {0}° · 湿度 {1}%", feels, hum);
                            _windText.Text = string.Format("{0} {1} km/h", dir, wind);
                            UpdateMediaDisplay();
                        }));
                    }
                }
                catch
                {
                    _window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_weatherBig.Text == "--°")
                        {
                            _weatherShortSummary = "Glass Desktop";
                            _weatherSub.Text = "天气离线";
                            _weatherDetail.Text = "稍后自动重试";
                        }
                    }));
                }
                finally { _weatherFetching = false; }
            });
        }

        private static string FormatTime(double sec)
        {
            if (sec < 0 || double.IsNaN(sec) || double.IsInfinity(sec)) sec = 0;
            int total = (int)Math.Floor(sec);
            return string.Format("{0:00}:{1:00}", total / 60, total % 60);
        }

        private static void ApplyMediaCover(MediaSnapshot snap)
        {
            if (string.IsNullOrEmpty(snap.CoverKey) || snap.CoverKey == _lastCoverKey) return;
            _lastCoverKey = snap.CoverKey;
            BitmapImage bmp = MediaHub.LoadCoverBitmap(snap);
            if (bmp != null)
            {
                var brush = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill };
                if (brush.CanFreeze) brush.Freeze();
                _albumImage.Background = brush;
                _idleImage.Background = brush;
                _albumGlyph.Visibility = Visibility.Collapsed;
                _idleGlyph.Visibility = Visibility.Collapsed;
            }
            else
            {
                _albumImage.Background = Brushes.Transparent;
                _idleImage.Background = Brushes.Transparent;
                _albumGlyph.Visibility = Visibility.Visible;
                _idleGlyph.Visibility = Visibility.Visible;
            }
        }

        private static void UpdateMediaDisplay()
        {
            var snap = MediaHub.GetSnapshot();
            bool playing = snap.HasSession && snap.IsPlaying;

            // Only run equalizer animation when media is actually playing!
            if (playing && !_vizTimer.IsEnabled) _vizTimer.Start();
            else if (!playing && _vizTimer.IsEnabled) _vizTimer.Stop();

            if (snap.HasSession)
            {
                // Collapsed capsule: switch left side to 28x28 rounded Album Art!
                SetVis(_idleClockPanel, Visibility.Collapsed);
                SetVis(_idleArt, Visibility.Visible);
                SetVis(_idleVizCanvas, Visibility.Visible);
                var dotBr = playing ? BrushCyanActive : BrushCyanPaused;
                if (!ReferenceEquals(_idleDot.Fill, dotBr)) _idleDot.Fill = dotBr;
                SetText(_idleTopLine, snap.Title);
                SetText(_idleBottomLine, snap.Artist + " · " + snap.SourceTag);

                if (_expanded)
                {
                    // Expanded dashboard
                    SetText(_musicTitle, snap.Title);
                    SetText(_musicArtist, snap.Artist);
                    SetText(_musicAlbum, snap.Album);
                    SetText(_musicMode, snap.SourceTag);
                    if (!ReferenceEquals(_musicDot.Fill, dotBr)) _musicDot.Fill = dotBr;
                    SetText(_musicStateText, playing ? "正在播放" : "已暂停");
                    string playGlyph = playing ? "⏸" : "▶";
                    if (!Equals(_btnPlay.Content, playGlyph)) _btnPlay.Content = playGlyph;

                    if (snap.DurationSec > 0)
                    {
                        _musicProgress.Value = Math.Max(0, Math.Min(100, 100.0 * snap.PositionSec / snap.DurationSec));
                        SetText(_musicTime, FormatTime(snap.PositionSec) + " / " + FormatTime(snap.DurationSec));
                    }
                    else
                    {
                        _musicProgress.Value = playing ? 100 : 0;
                        SetText(_musicTime, playing ? "LIVE" : "00:00 / 00:00");
                    }
                    SetText(_musicLyric, snap.SourceTag + " · 封面与进度实时同步");
                }
                ApplyMediaCover(snap);
            }
            else if (_focusActive && _focusRunning)
            {
                int remSec = Math.Max(0, (int)Math.Ceiling((_focusEndUtc - DateTime.UtcNow).TotalSeconds));
                SetVis(_idleClockPanel, Visibility.Visible);
                SetVis(_idleArt, Visibility.Collapsed);
                SetVis(_idleVizCanvas, Visibility.Collapsed);
                if (!ReferenceEquals(_idleDot.Fill, BrushFocusDot)) _idleDot.Fill = BrushFocusDot;
                SetText(_idleTopLine, string.Format("{0} · {1:00}:{2:00}", _focusLabel, remSec / 60, remSec % 60));
                SetText(_idleBottomLine, string.IsNullOrEmpty(_focusTask) ? string.Format("番茄专注中 · CPU {0}%", _lastCpuPct) : _focusTask);

                if (_expanded)
                {
                    SetText(_musicTitle, string.Format("{0}进行中 · {1:00}:{2:00}", _focusLabel, remSec / 60, remSec % 60));
                    SetText(_musicArtist, string.IsNullOrEmpty(_focusTask) ? "无边框番茄钟实时同步" : _focusTask);
                    SetText(_musicAlbum, "");
                    SetText(_musicStateText, "专注计时");
                }
            }
            else
            {
                // Collapsed capsule: crisp glanceable Weather + CPU/RAM summary! (guarded: zero redundant redraws!)
                SetVis(_idleClockPanel, Visibility.Visible);
                SetVis(_idleArt, Visibility.Collapsed);
                SetVis(_idleVizCanvas, Visibility.Collapsed);
                if (!ReferenceEquals(_idleDot.Fill, BrushIdleDot)) _idleDot.Fill = BrushIdleDot;
                SetText(_idleTopLine, _zenMode ? "纯净赏画模式" : _weatherShortSummary);
                SetText(_idleBottomLine, _zenMode ? "右键灵动岛恢复组件" : string.Format("CPU {0}% · RAM {1}", _lastCpuPct, _lastRamSummary));

                if (_expanded)
                {
                    SetText(_musicTitle, "等待媒体播放");
                    SetText(_musicArtist, "Folia · 汽水 · 酷狗 · 浏览器");
                    SetText(_musicAlbum, "");
                    SetText(_musicStateText, "双通道待命");
                    if (!ReferenceEquals(_musicDot.Fill, BrushIdleMusic)) _musicDot.Fill = BrushIdleMusic;
                    if (!Equals(_btnPlay.Content, "▶")) _btnPlay.Content = "▶";
                    if (_musicProgress.Value != 0) _musicProgress.Value = 0;
                    SetText(_musicTime, "00:00 / 00:00");
                    SetText(_musicMode, MediaHub.GetDefaultOutputDeviceName());
                    SetText(_musicLyric, "输出：" + MediaHub.GetDefaultOutputDeviceName() + " · 滚轮精确调音量");
                }
            }
        }

        private static void AnimateEqualizer()
        {
            if (_expanded)
            {
                foreach (var bar in _vizBars)
                {
                    if (bar == null) continue;
                    bar.Height = _rng.Next(4, 22);
                    bar.Opacity = 0.55 + _rng.Next(0, 45) / 100.0;
                }
            }
            else
            {
                foreach (var bar in _idleBars)
                {
                    if (bar == null) continue;
                    bar.Height = _rng.Next(4, 17);
                    bar.Opacity = 0.6 + _rng.Next(0, 40) / 100.0;
                }
            }
        }

        // Ultra-lightweight Win32 EnumWindows chat scanner (reused StringBuilder + dead HWND pruning!)
        private static void ScanMessageWindows(bool initialSeed)
        {
            try
            {
                if (_seenChatHwnds.Count > 32)
                    _seenChatHwnds.RemoveWhere(h => !IsWindow(h));

                EnumWindows((h, l) =>
                {
                    if (!IsWindowVisible(h)) return true;
                    _winTextSb.Clear();
                    int len = GetWindowText(h, _winTextSb, _winTextSb.Capacity);
                    if (len > 0)
                    {
                        string title = _winTextSb.ToString();
                        if (_chatRegex.IsMatch(title))
                        {
                            if (_seenChatHwnds.Add(h) && !initialSeed)
                                ShowToast("消息提醒", title + " · 新窗口");
                        }
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
        }

        private static void CheckMessageFile()
        {
            try
            {
                if (!File.Exists(MsgPath)) return;
                DateTime wt = File.GetLastWriteTimeUtc(MsgPath);
                if (wt == _lastMsgWrite) return;
                _lastMsgWrite = wt;
                string txt = File.ReadAllText(MsgPath, Encoding.UTF8).Trim();
                if (!string.IsNullOrEmpty(txt)) ShowToast("新消息", txt);
            }
            catch { }
        }

        private static void CheckCommandFile()
        {
            try
            {
                if (!File.Exists(CmdPath)) return;
                string cmd = File.ReadAllText(CmdPath, Encoding.UTF8).Trim().ToLowerInvariant();
                try { File.Delete(CmdPath); } catch { }
                switch (cmd)
                {
                    case "expand": _pinned = true; UpdatePinUi(); ShowIsland(); ExpandIsland(); break;
                    case "collapse": _pinned = false; UpdatePinUi(); CollapseIsland(); break;
                    case "pin": _pinned = true; UpdatePinUi(); ShowIsland(); break;
                    case "unpin": _pinned = false; UpdatePinUi(); CollapseIsland(); break;
                    case "toast": ShowToast("桌面中枢", "灵动岛 v3.3 消息弹窗测试正常"); break;
                }
                WriteLog("command: " + cmd);
            }
            catch { }
        }

        private static string ReadFileSafe(string path)
        {
            for (int i = 0; i < 4; i++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var sr = new StreamReader(fs, Encoding.UTF8))
                        return sr.ReadToEnd();
                }
                catch (FileNotFoundException) { return null; }
                catch { Thread.Sleep(35); }
            }
            return null;
        }

        private static void SyncFocusState()
        {
            bool active = false, running = false;
            string label = "专注", task = "";
            DateTime endUtc = DateTime.MinValue;
            try
            {
                if (File.Exists(FocusStatePath))
                {
                    string raw = ReadFileSafe(FocusStatePath);
                    if (!string.IsNullOrEmpty(raw))
                    {
                        active = Regex.IsMatch(raw, "\"active\"\\s*:\\s*true", RegexOptions.IgnoreCase);
                        running = Regex.IsMatch(raw, "\"running\"\\s*:\\s*true", RegexOptions.IgnoreCase);
                        var ml = Regex.Match(raw, "\"label\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
                        if (ml.Success) try { label = Regex.Unescape(ml.Groups[1].Value); } catch { label = ml.Groups[1].Value; }
                        var mt = Regex.Match(raw, "\"task\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
                        if (mt.Success) try { task = Regex.Unescape(mt.Groups[1].Value); } catch { task = mt.Groups[1].Value; }
                        var me = Regex.Match(raw, "\"endUtc\"\\s*:\\s*\"([^\"]+)\"");
                        if (me.Success)
                        {
                            DateTime parsed;
                            if (DateTime.TryParse(me.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsed))
                                endUtc = parsed;
                        }
                    }
                }
            }
            catch { }
            _focusActive = active;
            _focusRunning = running && endUtc > DateTime.UtcNow;
            _focusLabel = string.IsNullOrEmpty(label) ? "专注" : label;
            _focusTask = task ?? "";
            _focusEndUtc = endUtc;
            UpdateMediaDisplay();
        }

        private static void SyncDesktopMode()
        {
            try
            {
                if (!File.Exists(DesktopModePath)) return;
                string raw = ReadFileSafe(DesktopModePath);
                if (string.IsNullOrEmpty(raw)) return;
                bool zen = Regex.IsMatch(raw, "\"zen\"\\s*:\\s*true", RegexOptions.IgnoreCase);
                if (zen != _zenMode)
                {
                    _zenMode = zen;
                    UpdateMediaDisplay();
                }
            }
            catch { }
        }

        private static void SyncGuard()
        {
            try
            {
                if (!File.Exists(VisibilityPath)) return;
                DateTime wt = File.GetLastWriteTimeUtc(VisibilityPath);
                if (wt == _lastVisWriteUtc) return;
                _lastVisWriteUtc = wt;
                string raw = File.ReadAllText(VisibilityPath, Encoding.UTF8);
                bool hidden = Regex.IsMatch(raw, "\"Dynamic Island\"\\s*:\\s*\"hidden\"", RegexOptions.IgnoreCase);
                if (hidden == _guardHidden) return;
                _guardHidden = hidden;
                AnimateOpacity(hidden ? 0.0 : (_islandHidden ? 0.42 : 1.0));
            }
            catch { }
        }

        private static void ToggleTaskbarTemp()
        {
            if (IsTaskbarVisible())
            {
                HideTaskbar();
                _btnTaskbar.Content = "显示栏";
                ShowToast("任务栏", "系统任务栏已手动隐藏（再次点击恢复）");
            }
            else
            {
                ShowTaskbarWindow();
                _btnTaskbar.Content = "任务栏";
                ShowToast("任务栏", "系统任务栏已恢复常驻显示");
            }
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

        private static string FindEverythingExe()
        {
            string[] candidates =
            {
                @"C:\Program Files\Everything\Everything.exe",
                @"C:\Program Files (x86)\Everything\Everything.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Everything\Everything.exe")
            };
            foreach (string c in candidates) { if (File.Exists(c)) return c; }
            return "";
        }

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
                string raw = File.ReadAllText(layout, Encoding.UTF8);
                var m = Regex.Match(raw, "\"LivelyInfoPath\"\\s*:\\s*\"([^\"]+)\"");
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
                    var mi = new MenuItem { Header = (isCur ? "● " : "   ") + title, Foreground = fg, Padding = new Thickness(12, 6, 12, 6) };
                    mi.Click += (s, e) =>
                    {
                        if (File.Exists(LauncherExe))
                            Process.Start(new ProcessStartInfo(LauncherExe, "--set-wallpaper \"" + folder + "\"") { UseShellExecute = false, CreateNoWindow = true });
                    };
                    parent.Items.Add(mi);
                }
                if (dirs.Count > 0) parent.Items.Add(new Separator());
            }
            var miNext = new MenuItem { Header = "切换下一张壁纸", Foreground = fg, Padding = new Thickness(12, 6, 12, 6) };
            miNext.Click += (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--next-wallpaper") { UseShellExecute = false, CreateNoWindow = true });
            };
            parent.Items.Add(miNext);
        }

        private static readonly string[][] PresetCities =
        {
            new[] { "长沙", "28.2282", "112.9388" },
            new[] { "北京", "39.9042", "116.4074" },
            new[] { "上海", "31.2304", "121.4737" },
            new[] { "广州", "23.1291", "113.2644" },
            new[] { "深圳", "22.5431", "114.0579" },
            new[] { "杭州", "30.2741", "120.1551" },
            new[] { "成都", "30.5728", "104.0668" },
            new[] { "武汉", "30.5928", "114.3055" },
            new[] { "西安", "34.3416", "108.9398" },
            new[] { "南京", "32.0603", "118.7969" },
            new[] { "重庆", "29.5630", "106.5516" },
            new[] { "苏州", "31.2989", "120.5853" },
            new[] { "厦门", "24.4798", "118.0894" },
            new[] { "青岛", "36.0671", "120.3826" }
        };

        private static void SwitchWeatherCity(string city, string lat, string lon)
        {
            try
            {
                string json = string.Format("{{\"city\":\"{0}\",\"lat\":{1},\"lon\":{2}}}", city, lat, lon);
                File.WriteAllText(WeatherCityPath, json, new UTF8Encoding(false));
            }
            catch { }
            _currentCityName = city;
            _lastWeather = DateTime.MinValue;
            UpdateWeatherAsync();
            ShowToast("气象城市已切换", city + " · 正在同步灵动岛与国风壁纸");
            if (File.Exists(LauncherExe))
            {
                try
                {
                    Process.Start(new ProcessStartInfo(LauncherExe, "--set-prop city=" + city + " \"气象城市 · " + city + "\"") { UseShellExecute = false, CreateNoWindow = true });
                }
                catch { }
            }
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

            Func<string, RoutedEventHandler, MenuItem> add = (txt, handler) =>
            {
                var mi = new MenuItem { Header = txt, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                if (handler != null) mi.Click += handler;
                menu.Items.Add(mi);
                return mi;
            };

            add("切换桌面图标 (显示 / 隐藏)", (s, e) => ToggleDesktopIcons());
            add("切换系统任务栏 (显示 / 隐藏)", (s, e) => ToggleTaskbarTemp());
            add("打开系统音量合成器", (s, e) => MediaHub.OpenVolumeMixer());
            add("打开 Windows 媒体播放器", (s, e) => MediaHub.OpenSystemMediaPlayer());
            add("打开 Senary 声卡音效 / 均衡器", (s, e) => MediaHub.OpenSenaryAudio());
            add("切换声音输出设备 (耳机 / 扬声器)", (s, e) => MediaHub.OpenSoundSettings());
            add("打开 Everything 全盘秒搜 (Alt+Space)", (s, e) =>
            {
                string ev = FindEverythingExe();
                if (!string.IsNullOrEmpty(ev)) Process.Start(new ProcessStartInfo(ev) { UseShellExecute = true });
                else ShowToast("秒搜", "未检测到 Everything，可安装后按 Alt+Space 呼出");
            });
            add("打开墨匣剪贴板 (Alt+Shift+V)", (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--clip") { UseShellExecute = false, CreateNoWindow = true });
            });
            var miGf = new MenuItem { Header = "国风画卷 · 切换天气/天色", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            Action<string, string, string> addGf = (hdr, prop, toast) =>
            {
                var item = new MenuItem { Header = hdr, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                item.Click += (s, e) =>
                {
                    if (File.Exists(LauncherExe))
                        Process.Start(new ProcessStartInfo(LauncherExe, "--set-prop " + prop + " \"" + toast + "\"") { UseShellExecute = false, CreateNoWindow = true });
                };
                miGf.Items.Add(item);
            };
            addGf("自动同步实时天气（默认）", "weatherMode=0", "已恢复实时天气同步");
            addGf("清风朗月 · 晴朗", "weatherMode=1", "清风朗月 · 晴");
            addGf("江南烟雨 · 细雨", "weatherMode=2", "江南烟雨 · 雨");
            addGf("踏雪寒亭 · 飞雪", "weatherMode=3", "踏雪寒亭 · 雪");
            addGf("惊蛰雷雨 · 雷暴", "weatherMode=4", "惊蛰雷雨 · 雷");
            addGf("云海仙雾 · 雾霭", "weatherMode=5", "云海仙雾 · 雾");
            miGf.Items.Add(new Separator());
            addGf("天色：自动跟随昼夜", "timeMode=0", "昼夜自动跟随系统时间");
            addGf("天色：墨夜灯火", "timeMode=1", "墨夜灯火");
            addGf("天色：落霞孤鹜", "timeMode=2", "落霞孤鹜");
            addGf("天色：青绿晨曦", "timeMode=3", "青绿晨曦");
            menu.Items.Add(miGf);

            var miCity = new MenuItem { Header = "实时气象城市（双端联动）", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            menu.Items.Add(miCity);

            var miWallpapers = new MenuItem { Header = "切换动态壁纸", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            menu.Items.Add(miWallpapers);

            var miTools = new MenuItem { Header = "桌面工具（开启 / 关闭）", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            menu.Items.Add(miTools);

            var miLayout = new MenuItem { Header = "桌面协调与模式", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            menu.Items.Add(miLayout);

            menu.Opened += (s, e) =>
            {
                PopulateWallpaperSubmenu(miWallpapers, menu.Foreground);
                miCity.Items.Clear();
                foreach (var c in PresetCities)
                {
                    string cName = c[0], cLat = c[1], cLon = c[2];
                    bool active = string.Equals(_currentCityName, cName, StringComparison.OrdinalIgnoreCase);
                    var ci = new MenuItem { Header = (active ? "● " : "   ") + cName, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                    ci.Click += (cs, ce) => SwitchWeatherCity(cName, cLat, cLon);
                    miCity.Items.Add(ci);
                }
                miTools.Items.Clear();
                string[][] tools =
                {
                    new[] { "notes", "GlassNotes", "墨笺便签（无边框桌面待办）" },
                    new[] { "stats", "GlassStats", "硬件与网速浮标（CPU/RAM/GPU）" },
                    new[] { "clip",  "GlassClip",  "墨匣剪贴板（Alt+Shift+V 历史与置顶）" },
                    new[] { "focus", "GlassFocus", "专注番茄钟（25m / 45m / 5m）" }
                };
                foreach (var t in tools)
                {
                    string key = t[0], procName = t[1], label = t[2];
                    bool on = false;
                    try
                    {
                        var ps = Process.GetProcessesByName(procName);
                        on = ps.Length > 0;
                        foreach (var p in ps) { try { p.Dispose(); } catch { } }
                    }
                    catch { }
                    var ti = new MenuItem { Header = (on ? "● " : "○ ") + label, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                    ti.Click += (ts, te) =>
                    {
                        if (File.Exists(LauncherExe))
                            Process.Start(new ProcessStartInfo(LauncherExe, "--toggle " + key) { UseShellExecute = false, CreateNoWindow = true });
                    };
                    miTools.Items.Add(ti);
                }
                miTools.Items.Add(new Separator());
                var miQuickFocus = new MenuItem { Header = "立即开启 25 分钟专注番茄钟", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                miQuickFocus.Click += (fs, fe) =>
                {
                    if (File.Exists(LauncherExe))
                        Process.Start(new ProcessStartInfo(LauncherExe, "--focus 25") { UseShellExecute = false, CreateNoWindow = true });
                };
                miTools.Items.Add(miQuickFocus);

                miLayout.Items.Clear();
                Action<string, string> addLayout = (hdr, arg) =>
                {
                    var li = new MenuItem { Header = hdr, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                    li.Click += (ls, le) =>
                    {
                        if (File.Exists(LauncherExe))
                            Process.Start(new ProcessStartInfo(LauncherExe, arg) { UseShellExecute = false, CreateNoWindow = true });
                    };
                    miLayout.Items.Add(li);
                };
                addLayout((_zenMode ? "● " : "○ ") + "纯净赏画模式（隐藏小组件 · 直点壁纸）", "--zen toggle");
                addLayout("一键整齐排布全部小组件", "--arrange");
                miLayout.Items.Add(new Separator());
                addLayout("锁定全部小组件位置", "--lock-all");
                addLayout("解锁全部小组件位置", "--unlock-all");
            };

            add("一键释放小组件内存", (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--trim-memory") { UseShellExecute = false, CreateNoWindow = true });
            });
            menu.Items.Add(new Separator());
            add("重新载入灵动中枢", (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--restart island") { UseShellExecute = false, CreateNoWindow = true });
            });
            add("重新载入全套玻璃桌面", (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--restart all") { UseShellExecute = false, CreateNoWindow = true });
            });
            menu.Items.Add(new Separator());
            add("退出灵动中枢", (s, e) => _window.Close());
            return menu;
        }

        [STAThread]
        public static int Main()
        {
            EnablePerMonitorDpi();
            bool created;
            using (var mutex = new Mutex(false, @"Local\DoubaoDynamicIsland", out created))
            {
                bool locked = false;
                try { locked = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) return 0;

                LoadTimezoneOnce();
                _window = (Window)XamlReader.Parse(IslandXaml);
                _toastWindow = (Window)XamlReader.Parse(ToastXaml);

                _island = (Border)_window.FindName("Island");
                _islandInner = (Grid)_window.FindName("IslandInner");
                _islandScale = (ScaleTransform)_window.FindName("IslandScale");
                _idlePanel = (Grid)_window.FindName("IdlePanel");
                _idleClockPanel = (StackPanel)_window.FindName("IdleClockPanel");
                _expandedPanel = (Grid)_window.FindName("ExpandedPanel");
                _pinText = (TextBlock)_window.FindName("PinText");
                _volumeText = (TextBlock)_window.FindName("VolumeText");
                _batteryText = (TextBlock)_window.FindName("BatteryText");
                _idleClock = (TextBlock)_window.FindName("IdleClock");
                _idleClockSub = (TextBlock)_window.FindName("IdleClockSub");
                _idleArt = (Border)_window.FindName("IdleArt");
                _idleImage = (Border)_window.FindName("IdleImage");
                _idleGlyph = (TextBlock)_window.FindName("IdleGlyph");
                _idleTopLine = (TextBlock)_window.FindName("IdleTopLine");
                _idleBottomLine = (TextBlock)_window.FindName("IdleBottomLine");
                _idleDot = (System.Windows.Shapes.Ellipse)_window.FindName("IdleDot");
                _idleVizCanvas = (Canvas)_window.FindName("IdleVizCanvas");

                _bigTime = (TextBlock)_window.FindName("BigTime");
                _bigSeconds = (TextBlock)_window.FindName("BigSeconds");
                _bigDate = (TextBlock)_window.FindName("BigDate");
                _bigGreet = (TextBlock)_window.FindName("BigGreet");
                _bigUptime = (TextBlock)_window.FindName("BigUptime");
                _weatherBig = (TextBlock)_window.FindName("WeatherBig");
                _weatherSub = (TextBlock)_window.FindName("WeatherSub");
                _weatherDetail = (TextBlock)_window.FindName("WeatherDetail");
                _windText = (TextBlock)_window.FindName("WindText");
                _procText = (TextBlock)_window.FindName("ProcText");
                _cpuBar = (ProgressBar)_window.FindName("CpuBar");
                _cpuText = (TextBlock)_window.FindName("CpuText");
                _ramBar = (ProgressBar)_window.FindName("RamBar");
                _ramText = (TextBlock)_window.FindName("RamText");
                _netText = (TextBlock)_window.FindName("NetText");
                _sysTopList = (StackPanel)_window.FindName("SysTopList");

                _musicDot = (System.Windows.Shapes.Ellipse)_window.FindName("MusicDot");
                _musicStateText = (TextBlock)_window.FindName("MusicStateText");
                _musicTitle = (TextBlock)_window.FindName("MusicTitle");
                _musicArtist = (TextBlock)_window.FindName("MusicArtist");
                _musicAlbum = (TextBlock)_window.FindName("MusicAlbum");
                _musicProgress = (ProgressBar)_window.FindName("MusicProgress");
                _musicTime = (TextBlock)_window.FindName("MusicTime");
                _musicMode = (TextBlock)_window.FindName("MusicMode");
                _musicLyric = (TextBlock)_window.FindName("MusicLyric");
                _albumArt = (Border)_window.FindName("AlbumArt");
                _albumImage = (Border)_window.FindName("AlbumImage");
                _albumGlyph = (TextBlock)_window.FindName("AlbumGlyph");

                _btnPrev = (Button)_window.FindName("BtnPrev");
                _btnPlay = (Button)_window.FindName("BtnPlay");
                _btnNext = (Button)_window.FindName("BtnNext");
                _btnVolume = (Button)_window.FindName("BtnVolume");
                _btnBrightness = (Button)_window.FindName("BtnBrightness");
                _btnNetwork = (Button)_window.FindName("BtnNetwork");
                _btnTaskbar = (Button)_window.FindName("BtnTaskbar");
                _btnIcons = (Button)_window.FindName("BtnIcons");
                _btnWallpaper = (Button)_window.FindName("BtnWallpaper");
                _btnTrim = (Button)_window.FindName("BtnTrim");
                _btnSearch = (Button)_window.FindName("BtnSearch");
                _btnMessage = (Button)_window.FindName("BtnMessage");
                _btnFolia = (Button)_window.FindName("BtnFolia");
                _btnPin = (Button)_window.FindName("BtnPin");
                _weatherTile = (Border)_window.FindName("WeatherTile");
                _sysTile = (Border)_window.FindName("SysTile");

                _toastTitle = (TextBlock)_toastWindow.FindName("ToastTitle");
                _toastText = (TextBlock)_toastWindow.FindName("ToastText");
                _toastTime = (TextBlock)_toastWindow.FindName("ToastTime");

                for (int i = 0; i < 12; i++) _vizBars[i] = (System.Windows.Shapes.Rectangle)_window.FindName("Viz" + (i + 1));
                for (int i = 0; i < 5; i++) _idleBars[i] = (System.Windows.Shapes.Rectangle)_window.FindName("IB" + (i + 1));

                // True rounded-corner clip updated dynamically during expand/collapse!
                _islandInner.SizeChanged += (s, e) => UpdateIslandClip();

                _dashScale = new ScaleTransform(1, 1);
                _expandedPanel.RenderTransformOrigin = new Point(0.5, 0.5);
                _expandedPanel.RenderTransform = _dashScale;

                _collapseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _collapseTimer.Tick += (s, e) =>
                {
                    if (!_expanded)
                    {
                        _window.Width = 440;
                        _window.Height = 64;
                        CenterIsland();
                        _window.Top = 4;
                        _expandedPanel.Visibility = Visibility.Collapsed;
                        _expandedPanel.Opacity = 1;
                        _idlePanel.Visibility = Visibility.Visible;
                        _idlePanel.Opacity = 1;
                        _island.Background = BgCollapsed;
                        UpdateIslandClip();
                        TrimWorkingSet(true);
                    }
                    _collapseTimer.Stop();
                };

                _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
                _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); _toastWindow.Hide(); };

                _vizTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
                _vizTimer.Tick += (s, e) => AnimateEqualizer();

                _island.ContextMenu = BuildContextMenu();

                // Apple-grade hover intent (145ms dwell prevents accidental top-edge explosions; 280ms leave grace prevents premature collapse!)
                _hoverExpandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(145) };
                _hoverExpandTimer.Tick += (s, e) => { _hoverExpandTimer.Stop(); if (_island.IsMouseOver) ExpandIsland(); };

                _leaveGraceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
                _leaveGraceTimer.Tick += (s, e) =>
                {
                    _leaveGraceTimer.Stop();
                    bool menuOpen = _island.ContextMenu != null && _island.ContextMenu.IsOpen;
                    if (!_pinned && !menuOpen && !_window.IsMouseOver) CollapseIsland();
                };

                _island.MouseEnter += (s, e) =>
                {
                    _lastIslandUse = DateTime.Now;
                    _leaveGraceTimer.Stop();
                    if (!_expanded) { _hoverExpandTimer.Stop(); _hoverExpandTimer.Start(); }
                };
                _window.MouseEnter += (s, e) =>
                {
                    ShowIsland();
                    _lastIslandUse = DateTime.Now;
                    _leaveGraceTimer.Stop();
                };
                _window.MouseLeave += (s, e) =>
                {
                    _hoverExpandTimer.Stop();
                    bool menuOpen = _island.ContextMenu != null && _island.ContextMenu.IsOpen;
                    if (!_pinned && !menuOpen) { _leaveGraceTimer.Stop(); _leaveGraceTimer.Start(); }
                };
                _window.MouseMove += (s, e) => { _lastIslandUse = DateTime.Now; };
                _island.PreviewMouseWheel += (s, e) =>
                {
                    MediaHub.AdjustSystemVolume(e.Delta > 0 ? 1 : -1);
                    int pct; bool muted;
                    if (MediaHub.GetMasterVolume(out pct, out muted))
                        ShowToast("系统音量", muted ? "已静音" : ("当前主音量 · " + pct + "%"));
                    e.Handled = true;
                };
                _island.MouseLeftButtonUp += (s, e) =>
                {
                    DependencyObject node = e.OriginalSource as DependencyObject;
                    while (node != null)
                    {
                        if (node is ButtonBase || ReferenceEquals(node, _volumeText) || ReferenceEquals(node, _weatherTile) || ReferenceEquals(node, _sysTile)) return;
                        node = VisualTreeHelper.GetParent(node);
                    }
                    _hoverExpandTimer.Stop();
                    if (!_expanded) ExpandIsland();
                    else TogglePin();
                };
                if (_volumeText != null)
                {
                    _volumeText.MouseLeftButtonUp += (s, e) =>
                    {
                        int p; bool m;
                        if (MediaHub.ToggleMute(out p, out m))
                        {
                            SetText(_volumeText, m ? "🔇 静音" : ("🔊 " + p + "%"));
                            ShowToast("系统音量", m ? "已静音" : ("已取消静音 · " + p + "%"));
                        }
                        e.Handled = true;
                    };
                }

                _btnPin.Click += (s, e) => TogglePin();
                _btnTaskbar.Click += (s, e) => ToggleTaskbarTemp();
                _btnIcons.Click += (s, e) => ToggleDesktopIcons();
                _btnWallpaper.Click += (s, e) =>
                {
                    if (File.Exists(LauncherExe))
                        Process.Start(new ProcessStartInfo(LauncherExe, "--next-wallpaper") { UseShellExecute = false, CreateNoWindow = true });
                };
                _btnTrim.Click += (s, e) =>
                {
                    if (File.Exists(LauncherExe))
                        Process.Start(new ProcessStartInfo(LauncherExe, "--trim-memory") { UseShellExecute = false, CreateNoWindow = true });
                };
                if (_weatherTile != null)
                {
                    _weatherTile.MouseLeftButtonUp += (s, e) =>
                    {
                        _lastWeather = DateTime.MinValue;
                        UpdateWeatherAsync();
                        ShowToast(_currentCityName + "实时天气", "正在同步最新气象数据…");
                        e.Handled = true;
                    };
                }
                if (_sysTile != null)
                {
                    _sysTile.MouseLeftButtonUp += (s, e) =>
                    {
                        try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { }
                        e.Handled = true;
                    };
                }
                if (_btnSearch != null)
                {
                    _btnSearch.Click += (s, e) =>
                    {
                        string ev = FindEverythingExe();
                        if (!string.IsNullOrEmpty(ev)) Process.Start(new ProcessStartInfo(ev) { UseShellExecute = true });
                        else ShowToast("秒搜", "未检测到 Everything，可安装后按 Alt+Space 呼出");
                    };
                }
                _btnMessage.Click += (s, e) =>
                {
                    string[] labels = { "已恢复实时天气同步", "清风朗月 · 晴", "江南烟雨 · 雨", "踏雪寒亭 · 雪", "惊蛰雷雨 · 雷", "云海仙雾 · 雾" };
                    _guofengCycleIdx = (_guofengCycleIdx + 1) % labels.Length;
                    if (File.Exists(LauncherExe))
                        Process.Start(new ProcessStartInfo(LauncherExe, "--set-prop weatherMode=" + _guofengCycleIdx + " \"" + labels[_guofengCycleIdx] + "\"") { UseShellExecute = false, CreateNoWindow = true });
                };
                _btnFolia.Click += (s, e) => { MediaHub.OpenSourcePlayer(); ShowToast("媒体", "已唤起媒体播放器"); };
                _btnVolume.Click += (s, e) => MediaHub.OpenVolumeMixer();
                _btnBrightness.Click += (s, e) => { try { Process.Start(new ProcessStartInfo("ms-settings:display") { UseShellExecute = true }); } catch { } };
                _btnNetwork.Click += (s, e) => { try { Process.Start(new ProcessStartInfo("ms-settings:network") { UseShellExecute = true }); } catch { } };

                _btnPrev.Click += (s, e) => MediaHub.Control("prev");
                _btnPlay.Click += (s, e) => MediaHub.Control("toggle");
                _btnNext.Click += (s, e) => MediaHub.Control("next");
                _musicTitle.MouseLeftButtonUp += (s, e) => MediaHub.OpenSourcePlayer();
                _albumArt.MouseLeftButtonUp += (s, e) => MediaHub.OpenSourcePlayer();

                if (File.Exists(MsgPath)) _lastMsgWrite = File.GetLastWriteTimeUtc(MsgPath);
                ScanMessageWindows(true);

                MediaHub.Start();

                SyncFocusState();
                SyncDesktopMode();
                // Event-driven FileSystemWatcher replaces 1s File.Exists polling (0 idle disk syscalls!)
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
                            if (string.Equals(fn, "island-message.txt", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(CheckMessageFile));
                            else if (string.Equals(fn, "island-command.txt", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(CheckCommandFile));
                            else if (string.Equals(fn, "widget-visibility.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(SyncGuard));
                            else if (string.Equals(fn, "focus-state.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(SyncFocusState));
                            else if (string.Equals(fn, "desktop-mode.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(SyncDesktopMode));
                        }
                        catch { }
                    };
                    _watcher.Changed += onFs;
                    _watcher.Created += onFs;
                    _watcher.Renamed += (s, e) => onFs(s, e);
                }
                catch { }

                var uiTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                uiTimer.Tick += (s, e) =>
                {
                    _tick++;
                    UpdateClock();

                    if (_expanded)
                    {
                        if ((_tick % 2) == 1) UpdateStatsAndNetwork(true);
                        if ((_tick % 5) == 1) UpdateTopProcesses();
                        UpdateMediaDisplay();
                    }
                    else
                    {
                        // Collapsed idle: ultra-lightweight 5s CPU/RAM & media refresh (1s tick while focus timer runs!)
                        if (_focusActive && _focusRunning)
                        {
                            if (DateTime.UtcNow >= _focusEndUtc) _focusRunning = false;
                            UpdateMediaDisplay();
                        }
                        if ((_tick % 5) == 1)
                        {
                            UpdateStatsAndNetwork(false);
                            UpdateMediaDisplay();
                        }
                        else if (_vizTimer.IsEnabled)
                        {
                            UpdateMediaDisplay();
                        }
                    }

                    if ((_tick % 30) == 1) UpdateWeatherAsync();
                    if ((_tick % 2) == 0) EnforceTaskbar();
                    if ((_tick % 20) == 0)
                    {
                        HideWindowByTitlePart("Folia Taskbar Lyrics Drawer");
                        HideWindowByTitlePart("GlassDesk 信息栏");
                    }
                    if ((_tick % 6) == 0) ScanMessageWindows(false);

                    if (!_expanded && !_pinned && !_toastWindow.IsVisible && !_window.IsMouseOver)
                    {
                        if ((DateTime.Now - _lastIslandUse).TotalSeconds >= 6) HideIsland();
                        TrimWorkingSet(false);
                    }
                };
                uiTimer.Start();

                // Top-edge wake-up check every 300ms using cached DPI (zero GetDpi calls!)
                var edgeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                edgeTimer.Tick += (s, e) =>
                {
                    if (_islandHidden && !_expanded)
                    {
                        POINT pt;
                        if (GetCursorPos(out pt))
                        {
                            double dipX = pt.X / _dpiX;
                            double dipY = pt.Y / _dpiY;
                            double center = SystemParameters.PrimaryScreenWidth / 2.0;
                            if (dipY <= 4 && Math.Abs(dipX - center) < 460) ShowIsland();
                        }
                    }
                };
                edgeTimer.Start();

                _window.DpiChanged += (s, e) => { _dpiX = e.NewDpi.DpiScaleX; _dpiY = e.NewDpi.DpiScaleY; };
                _window.ContentRendered += (s, e) =>
                {
                    var d = VisualTreeHelper.GetDpi(_window);
                    _dpiX = d.DpiScaleX > 0 ? d.DpiScaleX : 1.0;
                    _dpiY = d.DpiScaleY > 0 ? d.DpiScaleY : 1.0;
                    var initTrim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    initTrim.Tick += (ts, te) => { initTrim.Stop(); TrimWorkingSet(true); };
                    initTrim.Start();
                };

                _window.Dispatcher.UnhandledException += (s, e) =>
                {
                    WriteLog("unhandled: " + e.Exception.Message);
                    e.Handled = true;
                };

                _window.SourceInitialized += (s, e) =>
                {
                    try { SetWindowLong(new WindowInteropHelper(_window).Handle, -20, GetWindowLong(new WindowInteropHelper(_window).Handle, -20) | 0x80); }
                    catch { }
                };
                _toastWindow.SourceInitialized += (s, e) =>
                {
                    try { SetWindowLong(new WindowInteropHelper(_toastWindow).Handle, -20, GetWindowLong(new WindowInteropHelper(_toastWindow).Handle, -20) | 0x80); }
                    catch { }
                };

                UpdatePinUi();
                WriteLog("native DynamicIsland v3.3 zero-border start");
                ShowTaskbarWindow();
                EnforceDesktopClean();
                HideWindowByTitlePart("Folia Taskbar Lyrics Drawer");
                HideWindowByTitlePart("GlassDesk 信息栏");
                SetDesktopIconsVisible(!File.Exists(FlagHideIcons));
                SyncGuard();

                UpdateClock();
                UpdateStatsAndNetwork(true);
                UpdateTopProcesses();
                UpdateWeatherAsync();
                UpdateMediaDisplay();

                _window.Width = 440;
                _window.Height = 64;
                CenterIsland();
                _window.Top = 4;
                _toastWindow.Left = Math.Floor((SystemParameters.PrimaryScreenWidth - 464) / 2.0);
                _toastWindow.Top = 58;
                WriteIslandState("collapsed");

                _window.Closed += (s, e) =>
                {
                    try { if (_watcher != null) _watcher.Dispose(); } catch { }
                    _vizTimer.Stop();
                    MediaHub.Stop();
                    Dispatcher.ExitAllFrames();
                };

                _window.Opacity = 1.0;
                _window.Show();
                Dispatcher.Run();
                return 0;
            }
        }
    }
}
