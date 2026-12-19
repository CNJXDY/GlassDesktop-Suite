using System;
using System.Collections.Generic;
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
[assembly: System.Reflection.AssemblyVersion("3.2.0.0")]

namespace GlassDesktop
{
    public static class GlassFocusApp
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string LayoutPath = Path.Combine(BaseDir, "focus-layout.json");
        private static readonly string StatePath = Path.Combine(BaseDir, "focus-state.json");
        private static readonly string RequestPath = Path.Combine(BaseDir, "focus-request.json");
        private static readonly string DesktopModePath = Path.Combine(BaseDir, "desktop-mode.json");
        private static readonly string NotesPath = Path.Combine(BaseDir, "notes.json");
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
        private static TextBlock _timeText, _labelText, _taskText, _doneText, _btnToggle;
        private static StackPanel _controlsPanel;
        private static MenuItem _miLock, _miPickTask;
        private static FileSystemWatcher _watcher;

        private static int _totalSeconds = 25 * 60;
        private static int _remainSeconds = 25 * 60;
        private static DateTime _endUtc = DateTime.MinValue;
        private static string _modeLabel = "专注";
        private static string _task = "";
        private static string _completedTask = "";
        private static bool _running = false;
        private static bool _locked = false;
        private static bool _zenMode = false;
        private static int _lastArrangeSeq = -1;
        private static int _lastLockSeq = -1;
        private static double _scale = 1.0;
        private static DateTime _lastTrimUtc = DateTime.MinValue;

        private static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
        {
            var sb = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            sb.Freeze();
            return sb;
        }

        private static readonly SolidColorBrush BrushPearl  = FreezeBrush(0xF6, 0xF2, 0xF7, 0xF6);
        private static readonly SolidColorBrush BrushPaused = FreezeBrush(0xD8, 0xDF, 0xEC, 0xEA);
        private static readonly SolidColorBrush BrushGold   = FreezeBrush(0xF4, 0xFF, 0xD6, 0x8A);
        private static readonly SolidColorBrush BrushMint   = FreezeBrush(0xE8, 0x98, 0xE6, 0xC8);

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
      <TextBlock x:Name=""TaskText"" Text="""" HorizontalAlignment=""Right"" FontSize=""12.2"" Foreground=""#F2F2F7F6"" Margin=""0,1,0,0""
                 TextTrimming=""CharacterEllipsis"" MaxWidth=""212"" Visibility=""Collapsed"" Effect=""{StaticResource SubShadow}""/>
      <TextBlock x:Name=""TimeText"" Text=""25:00"" HorizontalAlignment=""Right"" FontFamily=""Segoe UI Variable, Segoe UI Light, Microsoft YaHei UI""
                 FontSize=""42"" FontWeight=""Light"" Foreground=""#F6F2F7F6"" Margin=""0,-2,0,4"" Cursor=""Hand""
                 ToolTip=""点击数字开始 / 暂停专注"" Effect=""{StaticResource FocShadow}""/>

      <Grid Height=""2"" Margin=""0,0,0,6"">
        <Border Background=""#28E6F2F0"" CornerRadius=""1""/>
        <Border x:Name=""ProgFill"" HorizontalAlignment=""Right"" Width=""212"" Background=""#E8FFD68A"" CornerRadius=""1""/>
      </Grid>

      <TextBlock x:Name=""DoneText"" Text="""" HorizontalAlignment=""Right"" FontSize=""11.5"" Foreground=""#F4FFD68A"" Cursor=""Hand""
                 Margin=""0,0,0,4"" TextTrimming=""CharacterEllipsis"" MaxWidth=""212"" Visibility=""Collapsed""
                 ToolTip=""点击将该条墨笺待办标记为已完成"" Effect=""{StaticResource SubShadow}""/>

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

        // ------------------------------------------------------------------
        // Shared desktop bus helpers (notes.json / focus-state.json / island)
        // ------------------------------------------------------------------
        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ");
        }

        private static string UnescapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Regex.Unescape(s); } catch { return s; }
        }

        private static string ReadAllTextRetry(string path)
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
                catch { Thread.Sleep(40); }
            }
            return null;
        }

        private static void AtomicWrite(string path, string content)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        private static void NotifyIsland(string message)
        {
            try { File.WriteAllText(IslandMsgPath, message, new UTF8Encoding(false)); } catch { }
        }

        private static List<KeyValuePair<string, bool>> ReadNotes()
        {
            var list = new List<KeyValuePair<string, bool>>();
            string raw = File.Exists(NotesPath) ? ReadAllTextRetry(NotesPath) : null;
            if (string.IsNullOrEmpty(raw)) return list;
            foreach (Match m in Regex.Matches(raw, "\\{\\s*\"text\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"\\s*,\\s*\"done\"\\s*:\\s*(true|false)\\s*\\}", RegexOptions.IgnoreCase))
            {
                string t = UnescapeJson(m.Groups[1].Value).Trim();
                if (!string.IsNullOrEmpty(t))
                    list.Add(new KeyValuePair<string, bool>(t, string.Equals(m.Groups[2].Value, "true", StringComparison.OrdinalIgnoreCase)));
            }
            return list;
        }

        private static bool MarkNoteDone(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            try
            {
                var notes = ReadNotes();
                bool changed = false;
                for (int i = 0; i < notes.Count; i++)
                {
                    if (!notes[i].Value && string.Equals(notes[i].Key, text, StringComparison.Ordinal))
                    {
                        notes[i] = new KeyValuePair<string, bool>(notes[i].Key, true);
                        changed = true;
                        break;
                    }
                }
                if (!changed) return false;
                var sb = new StringBuilder();
                sb.AppendLine("[");
                for (int i = 0; i < notes.Count; i++)
                {
                    sb.AppendFormat("  {{\"text\":\"{0}\",\"done\":{1}}}{2}\r\n",
                        EscapeJson(notes[i].Key), notes[i].Value ? "true" : "false", i < notes.Count - 1 ? "," : "");
                }
                sb.AppendLine("]");
                AtomicWrite(NotesPath, sb.ToString());
                return true;
            }
            catch { return false; }
        }

        private static void WriteFocusState(bool active)
        {
            try
            {
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\"active\":{0},\"running\":{1},\"label\":\"{2}\",\"task\":\"{3}\",\"totalSec\":{4},\"remainSec\":{5},\"endUtc\":\"{6}\"}}",
                    active ? "true" : "false",
                    (active && _running) ? "true" : "false",
                    EscapeJson(_modeLabel),
                    EscapeJson(_task),
                    _totalSeconds,
                    Math.Max(0, _remainSeconds),
                    (active && _running) ? _endUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) : "");
                AtomicWrite(StatePath, json);
            }
            catch { }
        }

        private static bool IsBreakLabel(string label)
        {
            return label == "小憩" || label == "休整";
        }

        // ------------------------------------------------------------------
        // Timer state machine (wall-clock anchored: zero drift, perfectly synced with DynamicIsland)
        // ------------------------------------------------------------------
        private static void SetPreset(int minutes, string label, bool autoStart, string task)
        {
            minutes = Math.Max(1, Math.Min(180, minutes));
            _totalSeconds = minutes * 60;
            _remainSeconds = _totalSeconds;
            _modeLabel = string.IsNullOrEmpty(label) ? "专注" : label;
            _task = task ?? "";
            _completedTask = "";
            _running = autoStart;
            if (_running) _endUtc = DateTime.UtcNow.AddSeconds(_remainSeconds);
            UpdateUi();
            WriteFocusState(true);
            if (autoStart)
            {
                NotifyIsland(string.IsNullOrEmpty(_task)
                    ? string.Format("番茄钟 · {0} {1} 分钟已开启", _modeLabel, minutes)
                    : string.Format("番茄钟 · {0} {1} 分钟：{2}", _modeLabel, minutes, _task));
            }
        }

        private static void ToggleStartPause()
        {
            if (_remainSeconds <= 0) _remainSeconds = _totalSeconds;
            if (_running)
            {
                _remainSeconds = Math.Max(0, (int)Math.Ceiling((_endUtc - DateTime.UtcNow).TotalSeconds));
                _running = false;
            }
            else
            {
                _running = true;
                _completedTask = "";
                _endUtc = DateTime.UtcNow.AddSeconds(_remainSeconds);
                NotifyIsland(string.Format("番茄钟 · {0}计时中 ({1:00}:{2:00})", _modeLabel, _remainSeconds / 60, _remainSeconds % 60));
            }
            UpdateUi();
            WriteFocusState(true);
        }

        private static void ResetTimer()
        {
            _running = false;
            _remainSeconds = _totalSeconds;
            UpdateUi();
            WriteFocusState(true);
        }

        private static void CompleteSession()
        {
            _running = false;
            _remainSeconds = 0;
            try { SystemSounds.Asterisk.Play(); } catch { }
            if (!string.IsNullOrEmpty(_task) && !IsBreakLabel(_modeLabel))
            {
                _completedTask = _task;
                NotifyIsland(string.Format("番茄钟 · {0}完成：{1}", _modeLabel, _task));
            }
            else
            {
                NotifyIsland(string.Format("番茄钟 · {0}已完成，歇息片刻", _modeLabel));
            }
            UpdateUi();
            WriteFocusState(true);
        }

        private static void ApplyPendingRequest()
        {
            try
            {
                if (!File.Exists(RequestPath)) return;
                string raw = ReadAllTextRetry(RequestPath);
                try { File.Delete(RequestPath); } catch { }
                if (string.IsNullOrEmpty(raw)) return;
                var mMin = Regex.Match(raw, "\"minutes\"\\s*:\\s*([0-9]+)");
                var mLabel = Regex.Match(raw, "\"label\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
                var mTask = Regex.Match(raw, "\"task\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
                int minutes = 25;
                if (mMin.Success) int.TryParse(mMin.Groups[1].Value, out minutes);
                string label = mLabel.Success ? UnescapeJson(mLabel.Groups[1].Value) : "专注";
                string task = mTask.Success ? UnescapeJson(mTask.Groups[1].Value) : "";
                SetPreset(minutes, label, true, task);
            }
            catch { }
        }

        private static void UpdateUi()
        {
            int mm = _remainSeconds / 60;
            int ss = _remainSeconds % 60;
            _timeText.Text = string.Format("{0:00}:{1:00}", mm, ss);
            string suffix = _running ? "（进行中）" : (_remainSeconds > 0 && _remainSeconds < _totalSeconds ? "（已暂停）" : (_remainSeconds == 0 ? "（已完成）" : ""));
            _labelText.Text = string.Format("{0} · {1} 分钟{2}", _modeLabel, _totalSeconds / 60, suffix);
            _taskText.Text = string.IsNullOrEmpty(_task) ? "" : "▸ " + _task;
            _taskText.Visibility = string.IsNullOrEmpty(_task) ? Visibility.Collapsed : Visibility.Visible;
            _doneText.Text = string.IsNullOrEmpty(_completedTask) ? "" : "✓ 标记墨笺「" + _completedTask + "」已完成";
            _doneText.Visibility = string.IsNullOrEmpty(_completedTask) ? Visibility.Collapsed : Visibility.Visible;
            _btnToggle.Text = _running ? "暂停" : "开始";
            _timeText.Foreground = _running ? BrushPearl : BrushPaused;
            _progFill.Background = IsBreakLabel(_modeLabel) ? BrushMint : BrushGold;
            double ratio = _totalSeconds > 0 ? Math.Max(0.0, Math.Min(1.0, (double)_remainSeconds / _totalSeconds)) : 0.0;
            _progFill.Width = Math.Round(212.0 * ratio, 1);
            if (_miLock != null) _miLock.Header = _locked ? "解锁位置 (允许拖动与缩放)" : "锁定位置 (防止误拖)";
        }

        // ------------------------------------------------------------------
        // Layout persistence
        // ------------------------------------------------------------------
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
                _window.Left = Math.Max(0, Math.Min(waW - 120, num("Left", _window.Left)));
                _window.Top  = Math.Max(0, Math.Min(waH - 80,  num("Top", 148)));
            }
            catch { }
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
                string raw = ReadAllTextRetry(DesktopModePath);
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
                if (lockSeq != _lastLockSeq) { _lastLockSeq = lockSeq; _locked = lockAll; SaveLayout(); UpdateUi(); }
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

            Func<string, RoutedEventHandler, MenuItem> add = (hdr, click) =>
            {
                var mi = new MenuItem { Header = hdr, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                if (click != null) mi.Click += click;
                menu.Items.Add(mi);
                return mi;
            };

            _miPickTask = new MenuItem { Header = "从墨笺选择专注任务", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            menu.Items.Add(_miPickTask);
            add("清除当前任务（仅计时）", (s, e) => { _task = ""; _completedTask = ""; UpdateUi(); WriteFocusState(true); });
            menu.Items.Add(new Separator());

            add("25 分钟 · 标准专注", (s, e) => SetPreset(25, "专注", true, _task));
            add("45 分钟 · 深度心流", (s, e) => SetPreset(45, "深度专注", true, _task));
            add("5 分钟 · 闭目小憩", (s, e) => SetPreset(5, "小憩", true, ""));
            add("15 分钟 · 舒展休整", (s, e) => SetPreset(15, "休整", true, ""));
            menu.Items.Add(new Separator());

            _miLock = new MenuItem { Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miLock.Click += (s, e) => { _locked = !_locked; SaveLayout(); UpdateUi(); };
            menu.Items.Add(_miLock);

            add("重置到默认位置", (s, e) => { ResetPosition(); SaveLayout(); });
            menu.Items.Add(new Separator());
            add("退出番茄钟", (s, e) => _window.Close());

            menu.Opened += (s, e) =>
            {
                _miPickTask.Items.Clear();
                var pending = new List<string>();
                foreach (var kv in ReadNotes()) if (!kv.Value) pending.Add(kv.Key);
                if (pending.Count == 0)
                {
                    _miPickTask.Items.Add(new MenuItem { Header = "墨笺暂无待办", Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6), IsEnabled = false });
                    return;
                }
                foreach (string t in pending)
                {
                    string taskText = t;
                    string hdr = taskText.Length > 26 ? taskText.Substring(0, 26) + "…" : taskText;
                    bool cur = string.Equals(taskText, _task, StringComparison.Ordinal);
                    var mi = new MenuItem { Header = (cur ? "● " : "   ") + hdr, Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
                    mi.Click += (cs, ce) => SetPreset(25, "专注", true, taskText);
                    _miPickTask.Items.Add(mi);
                }
            };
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
                _taskText = (TextBlock)_window.FindName("TaskText");
                _doneText = (TextBlock)_window.FindName("DoneText");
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
                btnReset.MouseLeftButtonUp += (s, e) => { ResetTimer(); e.Handled = true; };
                btn25.MouseLeftButtonUp += (s, e) => { SetPreset(25, "专注", false, _task); e.Handled = true; };
                btn45.MouseLeftButtonUp += (s, e) => { SetPreset(45, "深度专注", false, _task); e.Handled = true; };
                btn5.MouseLeftButtonUp += (s, e) => { SetPreset(5, "小憩", false, ""); e.Handled = true; };
                btnClose.MouseLeftButtonUp += (s, e) => { _window.Close(); e.Handled = true; };
                _doneText.MouseLeftButtonUp += (s, e) =>
                {
                    string t = _completedTask;
                    bool ok = MarkNoteDone(t);
                    _completedTask = "";
                    _task = "";
                    UpdateUi();
                    WriteFocusState(true);
                    NotifyIsland(ok ? "墨笺 · 已完成「" + t + "」" : "墨笺 · 未找到对应待办（可能已完成或被删除）");
                    e.Handled = true;
                };

                _window.MouseLeftButtonDown += (s, e) =>
                {
                    if (_locked) return;
                    if (ReferenceEquals(e.OriginalSource, _timeText) || ReferenceEquals(e.OriginalSource, _btnToggle) ||
                        ReferenceEquals(e.OriginalSource, btnReset) || ReferenceEquals(e.OriginalSource, btn25) ||
                        ReferenceEquals(e.OriginalSource, btn45) || ReferenceEquals(e.OriginalSource, btn5) ||
                        ReferenceEquals(e.OriginalSource, btnClose) || ReferenceEquals(e.OriginalSource, _doneText)) return;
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
                        _remainSeconds = Math.Max(0, (int)Math.Ceiling((_endUtc - DateTime.UtcNow).TotalSeconds));
                        if (_remainSeconds <= 0) CompleteSession();
                        else UpdateUi();
                    }
                    TrimWorkingSet(false);
                };
                timer.Start();

                // Event-driven request + desktop-mode channel: zero polling overhead
                try
                {
                    _watcher = new FileSystemWatcher(BaseDir)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.CreationTime,
                        IncludeSubdirectories = false,
                        EnableRaisingEvents = true
                    };
                    FileSystemEventHandler onFs = (s, e) =>
                    {
                        string fn = e.Name ?? "";
                        try
                        {
                            if (string.Equals(fn, "focus-request.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(ApplyPendingRequest), DispatcherPriority.Background);
                            else if (string.Equals(fn, "desktop-mode.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(() => SyncDesktopMode(false)), DispatcherPriority.Background);
                        }
                        catch { }
                    };
                    _watcher.Created += onFs;
                    _watcher.Changed += onFs;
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
                    bool fresh = false;
                    try { fresh = File.Exists(RequestPath) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(RequestPath)).TotalSeconds < 20; } catch { }
                    if (fresh) ApplyPendingRequest();
                    else
                    {
                        try { if (File.Exists(RequestPath)) File.Delete(RequestPath); } catch { }
                        WriteFocusState(true);
                    }
                    SyncDesktopMode(true);
                    TrimWorkingSet(true);
                };
                _window.Closed += (s, e) => { _running = false; WriteFocusState(false); };

                app.Run(_window);
            }
            return 0;
        }
    }
}
