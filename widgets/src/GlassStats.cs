using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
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

[assembly: System.Reflection.AssemblyTitle("GlassStats")]
[assembly: System.Reflection.AssemblyProduct("GlassDesktop Suite")]
[assembly: System.Reflection.AssemblyVersion("3.2.0.0")]

namespace GlassDesktop
{
    public static class GlassStatsApp
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string LayoutPath = Path.Combine(BaseDir, "stats-layout.json");
        private static readonly string DesktopModePath = Path.Combine(BaseDir, "desktop-mode.json");
        private static readonly string LauncherExe = Path.Combine(BaseDir, "GlassLauncher.exe");

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int n);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int n, int v);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        // Direct native NVIDIA NVML P/Invoke (0 subprocesses, <0.1% CPU, auto-degrades on non-NVIDIA PCs)
        private static class Nvml
        {
            [StructLayout(LayoutKind.Sequential)]
            public struct Utilization { public uint gpu; public uint memory; }

            [StructLayout(LayoutKind.Sequential)]
            public struct MemoryInfo { public ulong total; public ulong free; public ulong used; }

            [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int nvmlInit_v2();
            [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int nvmlShutdown();
            [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
            [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);
            [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temp);
            [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out Utilization util);
            [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out MemoryInfo mem);
            [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)] private static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint powerMw);

            private static bool _ready = false;
            private static IntPtr _dev = IntPtr.Zero;
            public static string ShortName = "GPU";
            public static bool Available { get { return _ready; } }

            public static void Init()
            {
                try
                {
                    if (nvmlInit_v2() != 0) return;
                    if (nvmlDeviceGetHandleByIndex_v2(0, out _dev) != 0 || _dev == IntPtr.Zero) { try { nvmlShutdown(); } catch { } return; }
                    var sb = new StringBuilder(96);
                    if (nvmlDeviceGetName(_dev, sb, 96) == 0)
                    {
                        string n = sb.ToString().Trim();
                        n = n.Replace("NVIDIA GeForce ", "").Replace("NVIDIA ", "").Replace(" Laptop GPU", "").Trim();
                        if (!string.IsNullOrEmpty(n)) ShortName = n;
                    }
                    _ready = true;
                }
                catch { _ready = false; }
            }

            public static bool Poll(out int tempC, out int utilPct, out double vramUsedGb, out double vramTotalGb, out double watts)
            {
                tempC = 0; utilPct = 0; vramUsedGb = 0; vramTotalGb = 0; watts = 0;
                if (!_ready || _dev == IntPtr.Zero) return false;
                try
                {
                    uint t = 0;
                    if (nvmlDeviceGetTemperature(_dev, 0, out t) == 0) tempC = (int)t;
                    Utilization u;
                    if (nvmlDeviceGetUtilizationRates(_dev, out u) == 0) utilPct = (int)u.gpu;
                    MemoryInfo m;
                    if (nvmlDeviceGetMemoryInfo(_dev, out m) == 0)
                    {
                        vramUsedGb = m.used / (1024.0 * 1024.0 * 1024.0);
                        vramTotalGb = m.total / (1024.0 * 1024.0 * 1024.0);
                    }
                    uint mw = 0;
                    if (nvmlDeviceGetPowerUsage(_dev, out mw) == 0) watts = mw / 1000.0;
                    return true;
                }
                catch { return false; }
            }

            public static void Close()
            {
                if (!_ready) return;
                _ready = false;
                try { nvmlShutdown(); } catch { }
            }
        }

        private static Window _window;
        private static Border _shell;
        private static ScaleTransform _rootScale;
        private static TextBlock _netDown, _netUp, _cpuText, _ramText, _gpuText, _gpuDetailText;
        private static StackPanel _computeRow;
        private static MenuItem _miLock, _miModeDetailed, _miModeCompact, _miModeNet;

        private static bool _locked = false;
        private static bool _zenMode = false;
        private static int _lastArrangeSeq = -1;
        private static int _lastLockSeq = -1;
        private static FileSystemWatcher _watcher;
        private static double _scale = 1.0;
        private static string _mode = "detailed"; // detailed | compact | netonly
        private static double _rightAnchor = -1;
        private static bool _dragging = false;
        private static ulong _prevIdle, _prevKernel, _prevUser;
        private static long _prevRx = -1, _prevTx = -1;
        private static DateTime _prevNetUtc = DateTime.MinValue;
        private static DateTime _lastTrimUtc = DateTime.MinValue;

        private static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
        {
            var sb = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            sb.Freeze();
            return sb;
        }

        private static readonly SolidColorBrush BrushPearl = FreezeBrush(0xF5, 0xF0, 0xF6, 0xF5);
        private static readonly SolidColorBrush BrushGold  = FreezeBrush(0xEC, 0xFF, 0xD6, 0x8A);
        private static readonly SolidColorBrush BrushSoft  = FreezeBrush(0xC8, 0xD6, 0xE6, 0xE4);
        private static readonly SolidColorBrush BrushWarn  = FreezeBrush(0xFA, 0xFF, 0xB8, 0x6C);
        private static readonly SolidColorBrush BrushHot   = FreezeBrush(0xFF, 0xFF, 0x84, 0x74);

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
            <Grid>
              <Grid.ColumnDefinitions>
                <ColumnDefinition Width=""*""/>
                <ColumnDefinition Width=""Auto""/>
              </Grid.ColumnDefinitions>
              <ContentPresenter Grid.Column=""0"" ContentSource=""Header"" VerticalAlignment=""Center"" RecognizesAccessKey=""True""/>
              <TextBlock x:Name=""Arrow"" Grid.Column=""1"" Text=""▸"" Margin=""14,0,0,0"" VerticalAlignment=""Center"" Foreground=""#B8E6C999"" Visibility=""Collapsed""/>
              <Popup x:Name=""PART_Popup"" Placement=""Right"" HorizontalOffset=""2"" VerticalOffset=""-4"" IsOpen=""{TemplateBinding IsSubmenuOpen}"" AllowsTransparency=""True"" Focusable=""False"" PopupAnimation=""Fade"">
                <Border Background=""#EC0D161C"" BorderBrush=""#3CE6C999"" BorderThickness=""1"" CornerRadius=""11"" Padding=""4,6"" SnapsToDevicePixels=""True"">
                  <StackPanel IsItemsHost=""True"" KeyboardNavigation.DirectionalNavigation=""Cycle""/>
                </Border>
              </Popup>
            </Grid>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property=""Role"" Value=""SubmenuHeader"">
              <Setter TargetName=""Arrow"" Property=""Visibility"" Value=""Visible""/>
            </Trigger>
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
        Title=""Glass Stats"" SizeToContent=""WidthAndHeight""
        WindowStyle=""None"" AllowsTransparency=""True"" Background=""Transparent""
        ShowInTaskbar=""False"" Topmost=""False"" ResizeMode=""NoResize""
        ShowActivated=""False"" Focusable=""False"" WindowStartupLocation=""Manual""
        FontFamily=""Microsoft YaHei UI"" UseLayoutRounding=""True"" SnapsToDevicePixels=""True""
        TextOptions.TextFormattingMode=""Ideal"" TextOptions.TextRenderingMode=""ClearType"">
  <Window.Resources>
    <DropShadowEffect x:Key=""StatShadow"" Color=""#FF02060D"" BlurRadius=""9"" ShadowDepth=""1.5"" Opacity=""0.88"" RenderingBias=""Performance""/>
  </Window.Resources>
  <Border x:Name=""Shell"" Background=""#01000000"" Padding=""10,8,10,8"">
    <Border.LayoutTransform>
      <ScaleTransform x:Name=""RootScale"" ScaleX=""1"" ScaleY=""1""/>
    </Border.LayoutTransform>
    <StackPanel HorizontalAlignment=""Right"">
      <StackPanel Orientation=""Horizontal"" HorizontalAlignment=""Right"">
        <TextBlock x:Name=""NetDown"" Text=""↓ 0.0 KB/s"" FontFamily=""Segoe UI Variable, Consolas, Microsoft YaHei UI"" FontSize=""13.5"" FontWeight=""SemiBold"" Foreground=""#F5F0F6F5"" Effect=""{StaticResource StatShadow}""/>
        <TextBlock Text=""   "" FontSize=""12""/>
        <TextBlock x:Name=""NetUp"" Text=""↑ 0.0 KB/s"" FontFamily=""Segoe UI Variable, Consolas, Microsoft YaHei UI"" FontSize=""13.5"" Foreground=""#E8FFD68A"" Effect=""{StaticResource StatShadow}""/>
      </StackPanel>

      <StackPanel x:Name=""ComputeRow"" Orientation=""Horizontal"" HorizontalAlignment=""Right"" Margin=""0,4,0,0"">
        <TextBlock x:Name=""CpuText"" Text=""CPU --%"" FontFamily=""Segoe UI Variable, Microsoft YaHei UI"" FontSize=""12"" Foreground=""#E8EAF4F2"" Cursor=""Hand"" ToolTip=""点击打开任务管理器"" Effect=""{StaticResource StatShadow}""/>
        <TextBlock Text="" · "" FontSize=""12"" Foreground=""#88C8D8D4"" Effect=""{StaticResource StatShadow}""/>
        <TextBlock x:Name=""RamText"" Text=""RAM --G"" FontFamily=""Segoe UI Variable, Microsoft YaHei UI"" FontSize=""12"" Foreground=""#E8EAF4F2"" Cursor=""Hand"" ToolTip=""点击一键温和整理内存 (SmartRamGuard)"" Effect=""{StaticResource StatShadow}""/>
        <TextBlock x:Name=""GpuSep"" Text="" · "" FontSize=""12"" Foreground=""#88C8D8D4"" Effect=""{StaticResource StatShadow}""/>
        <TextBlock x:Name=""GpuText"" Text=""GPU --°C"" FontFamily=""Segoe UI Variable, Microsoft YaHei UI"" FontSize=""12"" Foreground=""#E8EAF4F2"" Cursor=""Hand"" ToolTip=""点击打开任务管理器"" Effect=""{StaticResource StatShadow}""/>
      </StackPanel>

      <TextBlock x:Name=""GpuDetailText"" Text="""" HorizontalAlignment=""Right"" Margin=""0,3,0,0""
                 FontFamily=""Segoe UI Variable, Microsoft YaHei UI"" FontSize=""11"" Foreground=""#C2D4E4E2"" Effect=""{StaticResource StatShadow}""/>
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

        private static string FormatSpeed(double bytesPerSec)
        {
            if (bytesPerSec >= 1024.0 * 1024.0)
                return string.Format(CultureInfo.InvariantCulture, "{0:0.00} MB/s", bytesPerSec / (1024.0 * 1024.0));
            return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB/s", Math.Max(0.0, bytesPerSec / 1024.0));
        }

        private static int PollCpuPercent()
        {
            ulong idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return 0;
            if (_prevKernel == 0 && _prevUser == 0)
            {
                _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
                return 0;
            }
            ulong dIdle = idle - _prevIdle;
            ulong dKernel = kernel - _prevKernel;
            ulong dUser = user - _prevUser;
            _prevIdle = idle; _prevKernel = kernel; _prevUser = user;
            ulong total = dKernel + dUser;
            if (total == 0) return 0;
            int pct = (int)Math.Round(((double)(total - dIdle) * 100.0) / total);
            return Math.Max(0, Math.Min(100, pct));
        }

        private static void PollNetwork(out double downBps, out double upBps)
        {
            downBps = 0; upBps = 0;
            long rx = 0, tx = 0;
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback || ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var st = ni.GetIPv4Statistics();
                    rx += st.BytesReceived;
                    tx += st.BytesSent;
                }
            }
            catch { }
            DateTime now = DateTime.UtcNow;
            if (_prevRx >= 0 && _prevNetUtc != DateTime.MinValue)
            {
                double dt = (now - _prevNetUtc).TotalSeconds;
                if (dt > 0.2)
                {
                    downBps = Math.Max(0, (rx - _prevRx) / dt);
                    upBps   = Math.Max(0, (tx - _prevTx) / dt);
                }
            }
            _prevRx = rx; _prevTx = tx; _prevNetUtc = now;
        }

        private static void UpdateMetrics()
        {
            double downBps, upBps;
            PollNetwork(out downBps, out upBps);
            _netDown.Text = "↓ " + FormatSpeed(downBps);
            _netUp.Text   = "↑ " + FormatSpeed(upBps);

            if (_mode == "netonly") return;

            int cpu = PollCpuPercent();
            _cpuText.Text = string.Format("CPU {0}%", cpu);
            _cpuText.Foreground = cpu >= 85 ? BrushHot : (cpu >= 65 ? BrushWarn : BrushPearl);

            var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (GlobalMemoryStatusEx(ref ms))
            {
                double totGb  = ms.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                double freeGb = ms.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                double usedGb = Math.Max(0, totGb - freeGb);
                _ramText.Text = string.Format(CultureInfo.InvariantCulture, "RAM {0:0.1}/{1:0.1}G", usedGb, totGb);
                _ramText.Foreground = freeGb < 1.8 ? BrushHot : (freeGb < 3.0 ? BrushWarn : BrushPearl);
                _ramText.ToolTip = string.Format(CultureInfo.InvariantCulture, "可用内存 {0:0.2} GB（点击触发 SmartRamGuard 温和整理）", freeGb);
            }

            if (Nvml.Available)
            {
                int tempC, utilPct;
                double vramUsed, vramTot, watts;
                if (Nvml.Poll(out tempC, out utilPct, out vramUsed, out vramTot, out watts))
                {
                    _gpuText.Text = string.Format("GPU {0}°C · {1}%", tempC, utilPct);
                    _gpuText.Foreground = tempC >= 80 ? BrushHot : (tempC >= 70 ? BrushWarn : BrushPearl);
                    _gpuDetailText.Text = string.Format(CultureInfo.InvariantCulture, "{0} · {1:0.1}/{2:0.0}G VRAM · {3:0.0}W",
                        Nvml.ShortName, vramUsed, vramTot, watts);
                }
            }
        }

        private static void ApplyModeAndUi()
        {
            var gpuSep = (TextBlock)_window.FindName("GpuSep");
            _computeRow.Visibility = (_mode == "netonly") ? Visibility.Collapsed : Visibility.Visible;
            bool showGpu = Nvml.Available && _mode != "netonly";
            if (gpuSep != null) gpuSep.Visibility = showGpu ? Visibility.Visible : Visibility.Collapsed;
            _gpuText.Visibility = showGpu ? Visibility.Visible : Visibility.Collapsed;
            _gpuDetailText.Visibility = (Nvml.Available && _mode == "detailed") ? Visibility.Visible : Visibility.Collapsed;

            if (_miLock != null) _miLock.Header = _locked ? "解锁位置 (允许拖动与缩放)" : "锁定位置 (防止误拖)";
            if (_miModeDetailed != null) _miModeDetailed.Header = (_mode == "detailed" ? "● " : "   ") + "详显模式（网速 + 硬件 + 显存功耗）";
            if (_miModeCompact  != null) _miModeCompact.Header  = (_mode == "compact"  ? "● " : "   ") + "极简两行（网速 + CPU/RAM/GPU）";
            if (_miModeNet      != null) _miModeNet.Header      = (_mode == "netonly"  ? "● " : "   ") + "纯网速模式（仅上下行实时速率）";
        }

        private static void ApplyZen(bool zen)
        {
            _zenMode = zen;
            if (_window == null) return;
            _window.IsHitTestVisible = !zen;
            try
            {
                var h = new WindowInteropHelper(_window).Handle;
                if (h != IntPtr.Zero)
                {
                    int ex = GetWindowLong(h, -20);
                    SetWindowLong(h, -20, zen ? (ex | 0x20) : (ex & ~0x20));
                }
            }
            catch { }
            _window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_window.Opacity, zen ? 0.0 : 1.0, new Duration(TimeSpan.FromMilliseconds(220))));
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
                var mZen = Regex.Match(raw, "\"zen\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                bool zen = mZen.Success && string.Equals(mZen.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
                var mArr = Regex.Match(raw, "\"arrangeSeq\"\\s*:\\s*([0-9]+)");
                int arrSeq = 0; if (mArr.Success) int.TryParse(mArr.Groups[1].Value, out arrSeq);
                var mLs = Regex.Match(raw, "\"lockSeq\"\\s*:\\s*([0-9]+)");
                int lockSeq = 0; if (mLs.Success) int.TryParse(mLs.Groups[1].Value, out lockSeq);
                var mLa = Regex.Match(raw, "\"lockAll\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                bool lockAll = mLa.Success && string.Equals(mLa.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);

                if (initOnly)
                {
                    _lastArrangeSeq = arrSeq;
                    _lastLockSeq = lockSeq;
                    if (zen) ApplyZen(true);
                    return;
                }
                if (zen != _zenMode) ApplyZen(zen);
                if (arrSeq != _lastArrangeSeq) { _lastArrangeSeq = arrSeq; ResetPosition(); SaveLayout(); }
                if (lockSeq != _lastLockSeq) { _lastLockSeq = lockSeq; _locked = lockAll; ApplyModeAndUi(); SaveLayout(); }
            }
            catch { }
        }

        private static void ResetPosition()
        {
            double waW = SystemParameters.WorkArea.Width;
            _scale = 1.0;
            ApplyScale();
            _window.UpdateLayout();
            double w = _window.ActualWidth > 40 ? _window.ActualWidth : 285;
            _window.Left = Math.Round(waW - w - 42, 1);
            _window.Top  = 46;
            _rightAnchor = Math.Round(_window.Left + w, 1);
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
                var mm = Regex.Match(raw, "\"Mode\"\\s*:\\s*\"([^\"]+)\"");
                if (mm.Success) _mode = mm.Groups[1].Value;
                var ml = Regex.Match(raw, "\"Locked\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                if (ml.Success) _locked = string.Equals(ml.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
                _scale = Math.Max(0.8, Math.Min(1.45, num("Scale", 1.0)));
                ApplyScale();
                double waW = SystemParameters.WorkArea.Width;
                double waH = SystemParameters.WorkArea.Height;
                _window.Left = Math.Max(0, Math.Min(waW - 120, num("Left", _window.Left)));
                _window.Top  = Math.Max(0, Math.Min(waH - 60,  num("Top", 46)));
                double savedRight = num("RightAnchor", -1);
                _rightAnchor = savedRight > 120 ? Math.Min(waW, savedRight) : -1;
            }
            catch { }
        }

        private static void SaveLayout()
        {
            try
            {
                double waW = SystemParameters.WorkArea.Width;
                double curW = _window.ActualWidth;
                if (curW > 40 && (_window.Left + curW * 0.5) > waW * 0.5)
                    _rightAnchor = Math.Round(_window.Left + curW, 1);
                else if (curW > 40)
                    _rightAnchor = -1;
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\"Left\":{0:0.0},\"Top\":{1:0.0},\"RightAnchor\":{2:0.0},\"Scale\":{3:0.00},\"Mode\":\"{4}\",\"Locked\":{5}}}",
                    _window.Left, _window.Top, _rightAnchor, _scale, _mode, _locked ? "true" : "false");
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

            var miMode = new MenuItem { Header = "显示模式", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miModeDetailed = new MenuItem { Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miModeDetailed.Click += (s, e) => { _mode = "detailed"; ApplyModeAndUi(); UpdateMetrics(); SaveLayout(); };
            _miModeCompact = new MenuItem { Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miModeCompact.Click += (s, e) => { _mode = "compact"; ApplyModeAndUi(); UpdateMetrics(); SaveLayout(); };
            _miModeNet = new MenuItem { Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miModeNet.Click += (s, e) => { _mode = "netonly"; ApplyModeAndUi(); UpdateMetrics(); SaveLayout(); };
            miMode.Items.Add(_miModeDetailed);
            miMode.Items.Add(_miModeCompact);
            miMode.Items.Add(_miModeNet);
            menu.Items.Add(miMode);

            var miTrim = new MenuItem { Header = "一键温和整理内存 (SmartRamGuard)", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            miTrim.Click += (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--trim-memory") { UseShellExecute = false, CreateNoWindow = true });
            };
            menu.Items.Add(miTrim);

            var miTm = new MenuItem { Header = "打开任务管理器", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            miTm.Click += (s, e) => { try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { } };
            menu.Items.Add(miTm);

            menu.Items.Add(new Separator());
            _miLock = new MenuItem { Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miLock.Click += (s, e) => { _locked = !_locked; ApplyModeAndUi(); SaveLayout(); };
            menu.Items.Add(_miLock);

            var miReset = new MenuItem { Header = "重置到右上角默认位置", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            miReset.Click += (s, e) => { ResetPosition(); SaveLayout(); };
            menu.Items.Add(miReset);

            menu.Items.Add(new Separator());
            var miReload = new MenuItem { Header = "重新载入浮标", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            miReload.Click += (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--restart stats") { UseShellExecute = false, CreateNoWindow = true });
            };
            menu.Items.Add(miReload);

            var miExit = new MenuItem { Header = "退出硬件浮标", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            miExit.Click += (s, e) => _window.Close();
            menu.Items.Add(miExit);
            return menu;
        }

        [STAThread]
        public static int Main()
        {
            EnablePerMonitorDpi();
            bool created;
            using (var mutex = new Mutex(false, @"Local\GlassDesktopStats", out created))
            {
                if (!created) return 0;

                Nvml.Init();
                try
                {
                    var app = new Application();
                    _window = (Window)XamlReader.Parse(Xaml);
                    _shell = (Border)_window.FindName("Shell");
                    _rootScale = (ScaleTransform)_window.FindName("RootScale");
                    _netDown = (TextBlock)_window.FindName("NetDown");
                    _netUp = (TextBlock)_window.FindName("NetUp");
                    _cpuText = (TextBlock)_window.FindName("CpuText");
                    _ramText = (TextBlock)_window.FindName("RamText");
                    _gpuText = (TextBlock)_window.FindName("GpuText");
                    _gpuDetailText = (TextBlock)_window.FindName("GpuDetailText");
                    _computeRow = (StackPanel)_window.FindName("ComputeRow");

                    _shell.ContextMenu = BuildContextMenu();
                    LoadLayout();
                    ApplyModeAndUi();
                    UpdateMetrics();

                    _ramText.MouseLeftButtonUp += (s, e) =>
                    {
                        if (File.Exists(LauncherExe))
                            Process.Start(new ProcessStartInfo(LauncherExe, "--trim-memory") { UseShellExecute = false, CreateNoWindow = true });
                        e.Handled = true;
                    };
                    MouseButtonEventHandler openTm = (s, e) =>
                    {
                        try { Process.Start(new ProcessStartInfo("taskmgr.exe") { UseShellExecute = true }); } catch { }
                        e.Handled = true;
                    };
                    _cpuText.MouseLeftButtonUp += openTm;
                    _gpuText.MouseLeftButtonUp += openTm;

                    _window.SizeChanged += (s, e) =>
                    {
                        if (_dragging || _rightAnchor <= 120 || e.NewSize.Width <= 40) return;
                        double waW = SystemParameters.WorkArea.Width;
                        double nextLeft = Math.Max(0, Math.Min(waW - e.NewSize.Width, Math.Round(_rightAnchor - e.NewSize.Width, 1)));
                        if (Math.Abs(_window.Left - nextLeft) >= 0.5) _window.Left = nextLeft;
                    };

                    _window.MouseLeftButtonDown += (s, e) =>
                    {
                        if (_locked) return;
                        if (ReferenceEquals(e.OriginalSource, _ramText) || ReferenceEquals(e.OriginalSource, _cpuText) || ReferenceEquals(e.OriginalSource, _gpuText)) return;
                        try
                        {
                            _dragging = true;
                            _window.DragMove();
                            _dragging = false;
                            SaveLayout();
                        }
                        catch { _dragging = false; }
                    };

                    _window.PreviewMouseWheel += (s, e) =>
                    {
                        if (_locked || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                        _scale = Math.Max(0.8, Math.Min(1.45, Math.Round(_scale + (e.Delta > 0 ? 0.06 : -0.06), 2)));
                        ApplyScale();
                        SaveLayout();
                        e.Handled = true;
                    };

                    var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                    timer.Tick += (s, e) =>
                    {
                        UpdateMetrics();
                        TrimWorkingSet(false);
                    };
                    timer.Start();

                    try
                    {
                        _watcher = new FileSystemWatcher(BaseDir, "desktop-mode.json")
                        {
                            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.FileName,
                            EnableRaisingEvents = true
                        };
                        FileSystemEventHandler onDm = (s, e) =>
                        {
                            try { _window.Dispatcher.BeginInvoke(new Action(() => SyncDesktopMode(false))); } catch { }
                        };
                        _watcher.Changed += onDm;
                        _watcher.Created += onDm;
                        _watcher.Renamed += (s, e) => onDm(s, e);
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
                        if (!File.Exists(LayoutPath)) { ResetPosition(); SaveLayout(); }
                        else if (_rightAnchor <= 0 && _window.ActualWidth > 40 && (_window.Left + _window.ActualWidth * 0.5) > SystemParameters.WorkArea.Width * 0.5)
                        {
                            _rightAnchor = Math.Round(_window.Left + _window.ActualWidth, 1);
                            SaveLayout();
                        }
                        SyncDesktopMode(true);
                        TrimWorkingSet(true);
                    };
                    _window.Closed += (s, e) => { try { if (_watcher != null) _watcher.Dispose(); } catch { } };

                    app.Run(_window);
                }
                finally
                {
                    Nvml.Close();
                }
            }
            return 0;
        }
    }
}
