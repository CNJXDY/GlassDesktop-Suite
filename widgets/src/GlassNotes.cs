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
using System.Windows.Media.Effects;
using System.Windows.Threading;

[assembly: System.Reflection.AssemblyTitle("GlassNotes")]
[assembly: System.Reflection.AssemblyProduct("GlassDesktop Suite")]
[assembly: System.Reflection.AssemblyVersion("3.2.0.0")]

namespace GlassDesktop
{
    public static class GlassNotesApp
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string NotesPath = Path.Combine(BaseDir, "notes.json");
        private static readonly string LayoutPath = Path.Combine(BaseDir, "notes-layout.json");
        private static readonly string FocusStatePath = Path.Combine(BaseDir, "focus-state.json");
        private static readonly string DesktopModePath = Path.Combine(BaseDir, "desktop-mode.json");
        private static readonly string LauncherExe = Path.Combine(BaseDir, "GlassLauncher.exe");

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int n);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int n, int v);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        private sealed class NoteItem
        {
            public string Text;
            public bool Done;
        }

        private static Window _window;
        private static Border _shell;
        private static ScaleTransform _rootScale;
        private static TextBlock _headerCount, _btnCollapseGlyph;
        private static StackPanel _headerActions, _itemsPanel, _bodyPanel;
        private static Border _inputUnderline;
        private static TextBox _inputBox;
        private static TextBlock _inputPlaceholder;
        private static MenuItem _miLock, _miCollapse;

        private static readonly List<NoteItem> _items = new List<NoteItem>();
        private static bool _locked = false;
        private static bool _collapsed = false;
        private static bool _zenMode = false;
        private static int _lastArrangeSeq = -1;
        private static int _lastLockSeq = -1;
        private static string _activeFocusTask = "";
        private static string _lastNotesRaw = "";
        private static bool _editing = false;
        private static FileSystemWatcher _watcher;
        private static double _scale = 1.0;
        private static bool _hovering = false;
        private static DateTime _lastTrimUtc = DateTime.MinValue;

        private static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
        {
            var sb = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            sb.Freeze();
            return sb;
        }

        private static readonly SolidColorBrush BrushInkPearl = FreezeBrush(0xF5, 0xF2, 0xF7, 0xF6);
        private static readonly SolidColorBrush BrushGold     = FreezeBrush(0xF0, 0xFF, 0xD6, 0x8A);
        private static readonly SolidColorBrush BrushMuted    = FreezeBrush(0xA8, 0xC8, 0xD8, 0xD4);
        private static readonly SolidColorBrush BrushDone     = FreezeBrush(0x78, 0xB8, 0xC8, 0xC4);
        private static readonly SolidColorBrush BrushSubtle   = FreezeBrush(0xB8, 0xE2, 0xEC, 0xEA);
        private static readonly SolidColorBrush BrushDanger   = FreezeBrush(0xD8, 0xFF, 0x9E, 0x8A);
        private static readonly SolidColorBrush BrushHit      = FreezeBrush(0x01, 0x00, 0x00, 0x00);

        private static DropShadowEffect MakeShadow(double blur, double depth, double opacity)
        {
            var fx = new DropShadowEffect
            {
                Color = Color.FromArgb(0xFF, 0x02, 0x06, 0x0D),
                BlurRadius = blur,
                ShadowDepth = depth,
                Opacity = opacity,
                RenderingBias = RenderingBias.Performance
            };
            fx.Freeze();
            return fx;
        }

        private static readonly DropShadowEffect ShadowTitle = MakeShadow(10, 1.5, 0.88);
        private static readonly DropShadowEffect ShadowText  = MakeShadow(8, 1.2, 0.85);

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
        Title=""Glass Notes"" Width=""300"" SizeToContent=""Height""
        WindowStyle=""None"" AllowsTransparency=""True"" Background=""Transparent""
        ShowInTaskbar=""False"" Topmost=""False"" ResizeMode=""NoResize""
        ShowActivated=""False"" WindowStartupLocation=""Manual""
        FontFamily=""Microsoft YaHei UI"" UseLayoutRounding=""True"" SnapsToDevicePixels=""True""
        TextOptions.TextFormattingMode=""Ideal"" TextOptions.TextRenderingMode=""ClearType"">
  <Border x:Name=""Shell"" Background=""#01000000"" Padding=""10,8,10,10"">
    <Border.LayoutTransform>
      <ScaleTransform x:Name=""RootScale"" ScaleX=""1"" ScaleY=""1""/>
    </Border.LayoutTransform>
    <StackPanel>
      <Grid x:Name=""HeaderRow"" Margin=""0,0,0,6"" Background=""#01000000"" Cursor=""SizeAll"">
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width=""Auto""/>
          <ColumnDefinition Width=""*""/>
          <ColumnDefinition Width=""Auto""/>
        </Grid.ColumnDefinitions>
        <StackPanel Grid.Column=""0"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
          <TextBlock Text=""墨笺"" FontSize=""15"" FontWeight=""SemiBold"" Foreground=""#F6F2F7F6"">
            <TextBlock.Effect>
              <DropShadowEffect Color=""#FF02060D"" BlurRadius=""10"" ShadowDepth=""1.5"" Opacity=""0.88"" RenderingBias=""Performance""/>
            </TextBlock.Effect>
          </TextBlock>
          <TextBlock x:Name=""HeaderCount"" Text="" · 0 项"" FontSize=""11.5"" Foreground=""#E8FFD68A"" Margin=""4,2,0,0"" VerticalAlignment=""Center"">
            <TextBlock.Effect>
              <DropShadowEffect Color=""#FF02060D"" BlurRadius=""8"" ShadowDepth=""1"" Opacity=""0.85"" RenderingBias=""Performance""/>
            </TextBlock.Effect>
          </TextBlock>
        </StackPanel>
        <StackPanel x:Name=""HeaderActions"" Grid.Column=""2"" Orientation=""Horizontal"" Opacity=""0"" VerticalAlignment=""Center"">
          <TextBlock x:Name=""BtnAddGlyph"" Text=""＋"" FontSize=""13"" Foreground=""#F0FFD68A"" Cursor=""Hand"" Margin=""0,0,10,0"" ToolTip=""新建一条待办""/>
          <TextBlock x:Name=""BtnCollapseGlyph"" Text=""—"" FontSize=""12"" Foreground=""#D0DCE8E6"" Cursor=""Hand"" ToolTip=""折叠 / 展开""/>
        </StackPanel>
      </Grid>

      <StackPanel x:Name=""BodyPanel"">
        <ScrollViewer MaxHeight=""340"" VerticalScrollBarVisibility=""Hidden"" HorizontalScrollBarVisibility=""Disabled"">
          <StackPanel x:Name=""ItemsPanel""/>
        </ScrollViewer>

        <Border x:Name=""InputUnderline"" Margin=""0,6,0,0"" BorderBrush=""#36E6C999"" BorderThickness=""0,0,0,1"" Padding=""0,2,0,3"" Opacity=""0"">
          <Grid>
            <TextBlock x:Name=""InputPlaceholder"" Text=""+ 记一笔，按 Enter 添加…"" FontSize=""12"" Foreground=""#98C8D8D4"" IsHitTestVisible=""False"" VerticalAlignment=""Center"">
              <TextBlock.Effect>
                <DropShadowEffect Color=""#FF02060D"" BlurRadius=""6"" ShadowDepth=""1"" Opacity=""0.8"" RenderingBias=""Performance""/>
              </TextBlock.Effect>
            </TextBlock>
            <TextBox x:Name=""InputBox"" Background=""Transparent"" BorderThickness=""0"" Foreground=""#FFF4F9F8"" CaretBrush=""#FFFFD68A""
                     SelectionBrush=""#66FFD68A"" FontSize=""12.5"" Padding=""0"" VerticalContentAlignment=""Center"">
              <TextBox.Effect>
                <DropShadowEffect Color=""#FF02060D"" BlurRadius=""6"" ShadowDepth=""1"" Opacity=""0.8"" RenderingBias=""Performance""/>
              </TextBox.Effect>
            </TextBox>
          </Grid>
        </Border>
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

        private static void LoadNotes()
        {
            _items.Clear();
            try
            {
                if (File.Exists(NotesPath))
                {
                    string raw = ReadAllTextRetry(NotesPath);
                    if (raw != null)
                    {
                        _lastNotesRaw = raw;
                        foreach (Match m in Regex.Matches(raw, "\\{\\s*\"text\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"\\s*,\\s*\"done\"\\s*:\\s*(true|false)\\s*\\}", RegexOptions.IgnoreCase))
                        {
                            string t = UnescapeJson(m.Groups[1].Value).Trim();
                            bool d = string.Equals(m.Groups[2].Value, "true", StringComparison.OrdinalIgnoreCase);
                            if (!string.IsNullOrEmpty(t)) _items.Add(new NoteItem { Text = t, Done = d });
                        }
                        return;
                    }
                }
            }
            catch { }

            _items.Add(new NoteItem { Text = "点击圆点标记完成，双击文字可编辑", Done = false });
            _items.Add(new NoteItem { Text = "悬停条目点 ▶ 可发起 25 分钟专注", Done = false });
            SaveNotes();
        }

        private static void ReloadNotesIfChanged()
        {
            if (_editing) return;
            try
            {
                if (!File.Exists(NotesPath)) return;
                string raw = ReadAllTextRetry(NotesPath);
                if (string.IsNullOrEmpty(raw) || string.Equals(raw, _lastNotesRaw, StringComparison.Ordinal)) return;
                _lastNotesRaw = raw;
                _items.Clear();
                foreach (Match m in Regex.Matches(raw, "\\{\\s*\"text\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"\\s*,\\s*\"done\"\\s*:\\s*(true|false)\\s*\\}", RegexOptions.IgnoreCase))
                {
                    string t = UnescapeJson(m.Groups[1].Value).Trim();
                    bool d = string.Equals(m.Groups[2].Value, "true", StringComparison.OrdinalIgnoreCase);
                    if (!string.IsNullOrEmpty(t)) _items.Add(new NoteItem { Text = t, Done = d });
                }
                RefreshUi();
            }
            catch { }
        }

        private static void SyncFocusState()
        {
            string nextTask = "";
            try
            {
                if (File.Exists(FocusStatePath))
                {
                    string raw = ReadAllTextRetry(FocusStatePath);
                    if (!string.IsNullOrEmpty(raw))
                    {
                        bool active = Regex.IsMatch(raw, "\"active\"\\s*:\\s*true", RegexOptions.IgnoreCase);
                        bool running = Regex.IsMatch(raw, "\"running\"\\s*:\\s*true", RegexOptions.IgnoreCase);
                        if (active && running)
                        {
                            var mt = Regex.Match(raw, "\"task\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
                            if (mt.Success) nextTask = UnescapeJson(mt.Groups[1].Value).Trim();
                        }
                    }
                }
            }
            catch { }
            if (!string.Equals(nextTask, _activeFocusTask, StringComparison.Ordinal))
            {
                _activeFocusTask = nextTask;
                if (!_editing) RefreshUi();
            }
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
                if (lockSeq != _lastLockSeq) { _lastLockSeq = lockSeq; _locked = lockAll; SaveLayout(); RefreshUi(); }
            }
            catch { }
        }

        private static void StartFocusOnTask(string taskText)
        {
            if (string.IsNullOrEmpty(taskText) || !File.Exists(LauncherExe)) return;
            try
            {
                string safe = taskText.Replace("\"", "'");
                Process.Start(new ProcessStartInfo(LauncherExe, "--focus 25 \"" + safe + "\"") { UseShellExecute = false, CreateNoWindow = true });
            }
            catch { }
        }

        private static void SaveNotes()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("[");
                for (int i = 0; i < _items.Count; i++)
                {
                    sb.AppendFormat("  {{\"text\":\"{0}\",\"done\":{1}}}{2}\r\n",
                        EscapeJson(_items[i].Text),
                        _items[i].Done ? "true" : "false",
                        i < _items.Count - 1 ? "," : "");
                }
                sb.AppendLine("]");
                string json = sb.ToString();
                _lastNotesRaw = json;
                AtomicWrite(NotesPath, json);
            }
            catch { }
        }

        private static void ResetPosition()
        {
            _window.Left = 46;
            _window.Top = 52;
            _scale = 1.0;
            ApplyScale();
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
                Func<string, bool, bool> flag = (k, def) =>
                {
                    var m = Regex.Match(raw, "\"" + k + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                    return m.Success ? string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase) : def;
                };
                double waW = SystemParameters.WorkArea.Width;
                double waH = SystemParameters.WorkArea.Height;
                _window.Left = Math.Max(0, Math.Min(waW - 140, num("Left", 46)));
                _window.Top  = Math.Max(0, Math.Min(waH - 80,  num("Top", 52)));
                _scale       = Math.Max(0.8, Math.Min(1.45, num("Scale", 1.0)));
                _locked      = flag("Locked", false);
                _collapsed   = flag("Collapsed", false);
                ApplyScale();
            }
            catch { }
        }

        private static void SaveLayout()
        {
            try
            {
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\"Left\":{0:0.0},\"Top\":{1:0.0},\"Scale\":{2:0.00},\"Locked\":{3},\"Collapsed\":{4}}}",
                    _window.Left, _window.Top, _scale,
                    _locked ? "true" : "false",
                    _collapsed ? "true" : "false");
                File.WriteAllText(LayoutPath, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void ApplyScale()
        {
            if (_rootScale != null)
            {
                _rootScale.ScaleX = _scale;
                _rootScale.ScaleY = _scale;
            }
        }

        private static void UpdateHoverChrome()
        {
            bool showChrome = _hovering || (_inputBox != null && _inputBox.IsKeyboardFocusWithin) || (_inputBox != null && !string.IsNullOrEmpty(_inputBox.Text));
            double target = showChrome ? 1.0 : 0.0;
            if (_headerActions != null)
                _headerActions.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_headerActions.Opacity, target, new Duration(TimeSpan.FromMilliseconds(160))));
            if (_inputUnderline != null)
                _inputUnderline.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(_inputUnderline.Opacity, showChrome ? 0.95 : 0.0, new Duration(TimeSpan.FromMilliseconds(180))));
        }

        private static void RefreshUi()
        {
            int pending = 0;
            foreach (var it in _items) if (!it.Done) pending++;
            _headerCount.Text = pending > 0 ? string.Format(" · {0} 项待办", pending) : (_items.Count > 0 ? " · 全部完成" : " · 空笺");
            _bodyPanel.Visibility = _collapsed ? Visibility.Collapsed : Visibility.Visible;
            _btnCollapseGlyph.Text = _collapsed ? "＋" : "—";
            if (_miLock != null) _miLock.Header = _locked ? "解锁位置 (允许拖动与缩放)" : "锁定位置 (防止误拖)";
            if (_miCollapse != null) _miCollapse.Header = _collapsed ? "展开待办列表" : "折叠为单行标题";

            _itemsPanel.Children.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                int idx = i;
                NoteItem item = _items[idx];

                var row = new Grid { Margin = new Thickness(0, 3, 0, 3), Background = BrushHit };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                bool isFocusing = !item.Done && !string.IsNullOrEmpty(_activeFocusTask) && string.Equals(item.Text, _activeFocusTask, StringComparison.Ordinal);
                var bullet = new TextBlock
                {
                    Text = item.Done ? "✓" : (isFocusing ? "▸" : "○"),
                    FontSize = item.Done ? 12.5 : (isFocusing ? 12.5 : 11.5),
                    Foreground = (item.Done || isFocusing) ? BrushGold : BrushSubtle,
                    Margin = new Thickness(0, 1, 8, 0),
                    VerticalAlignment = VerticalAlignment.Top,
                    Cursor = Cursors.Hand,
                    ToolTip = item.Done ? "标记为未完成" : (isFocusing ? "正在番茄专注中 · 点击标记完成" : "点击标记完成"),
                    Effect = ShadowText
                };
                bullet.MouseLeftButtonUp += (s, e) =>
                {
                    item.Done = !item.Done;
                    SaveNotes();
                    RefreshUi();
                    e.Handled = true;
                };
                Grid.SetColumn(bullet, 0);
                row.Children.Add(bullet);

                var tb = new TextBlock
                {
                    Text = item.Text,
                    FontSize = 12.8,
                    Foreground = item.Done ? BrushDone : (isFocusing ? BrushGold : BrushInkPearl),
                    TextWrapping = TextWrapping.Wrap,
                    TextDecorations = item.Done ? TextDecorations.Strikethrough : null,
                    Cursor = Cursors.Hand,
                    ToolTip = "双击编辑 · 点左侧圆点完成 · 悬停 ▶ 发起专注",
                    Effect = ShadowText
                };
                tb.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.ClickCount == 2)
                    {
                        BeginInlineEdit(row, item);
                        e.Handled = true;
                    }
                };
                Grid.SetColumn(tb, 1);
                row.Children.Add(tb);

                var actPanel = new StackPanel { Orientation = Orientation.Horizontal, Opacity = 0, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                if (!item.Done)
                {
                    var btnFocus = new TextBlock { Text = "▶", FontSize = 10.5, Foreground = BrushGold, Cursor = Cursors.Hand, Margin = new Thickness(0, 2, 6, 0), ToolTip = "发起 25 分钟番茄钟专注" };
                    btnFocus.MouseLeftButtonUp += (s, e) =>
                    {
                        StartFocusOnTask(item.Text);
                        e.Handled = true;
                    };
                    actPanel.Children.Add(btnFocus);
                }
                if (idx > 0)
                {
                    var btnTop = new TextBlock { Text = "↑", FontSize = 11.5, Foreground = BrushMuted, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 6, 0), ToolTip = "置顶" };
                    btnTop.MouseLeftButtonUp += (s, e) =>
                    {
                        _items.RemoveAt(idx);
                        _items.Insert(0, item);
                        SaveNotes();
                        RefreshUi();
                        e.Handled = true;
                    };
                    actPanel.Children.Add(btnTop);
                }
                var btnDel = new TextBlock { Text = "×", FontSize = 13, Foreground = BrushDanger, Cursor = Cursors.Hand, ToolTip = "删除" };
                btnDel.MouseLeftButtonUp += (s, e) =>
                {
                    _items.RemoveAt(idx);
                    SaveNotes();
                    RefreshUi();
                    e.Handled = true;
                };
                actPanel.Children.Add(btnDel);
                Grid.SetColumn(actPanel, 2);
                row.Children.Add(actPanel);

                row.MouseEnter += (s, e) => actPanel.Opacity = 0.92;
                row.MouseLeave += (s, e) => actPanel.Opacity = 0.0;
                _itemsPanel.Children.Add(row);
            }
        }

        private static void BeginInlineEdit(Grid row, NoteItem item)
        {
            var editor = new TextBox
            {
                Text = item.Text,
                FontSize = 12.5,
                Foreground = BrushInkPearl,
                Background = FreezeBrush(0x38, 0x0A, 0x16, 0x1E),
                BorderBrush = BrushGold,
                BorderThickness = new Thickness(0, 0, 0, 1),
                CaretBrush = BrushGold,
                Padding = new Thickness(2, 0, 2, 1)
            };
            _editing = true;
            bool finished = false;
            Action<bool> commit = save =>
            {
                if (finished) return;
                finished = true;
                _editing = false;
                if (save)
                {
                    string v = (editor.Text ?? "").Trim();
                    if (!string.IsNullOrEmpty(v)) item.Text = v;
                    SaveNotes();
                }
                RefreshUi();
            };
            editor.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { commit(true); e.Handled = true; }
                else if (e.Key == Key.Escape) { commit(false); e.Handled = true; }
            };
            editor.LostKeyboardFocus += (s, e) => commit(true);
            for (int i = row.Children.Count - 1; i >= 0; i--)
            {
                if (Grid.GetColumn(row.Children[i]) == 1) row.Children.RemoveAt(i);
            }
            Grid.SetColumn(editor, 1);
            row.Children.Add(editor);
            _window.Activate();
            editor.Focus();
            editor.SelectAll();
        }

        private static void AddNewFromInput()
        {
            string txt = (_inputBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(txt)) return;
            _items.Add(new NoteItem { Text = txt, Done = false });
            _inputBox.Text = "";
            SaveNotes();
            RefreshUi();
        }

        private static ContextMenu BuildContextMenu()
        {
            var menu = new ContextMenu
            {
                Foreground = BrushInkPearl,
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

            add("新建一条待办", (s, e) =>
            {
                _collapsed = false;
                RefreshUi();
                _hovering = true;
                UpdateHoverChrome();
                _window.Activate();
                _inputBox.Focus();
            });
            _miCollapse = new MenuItem { Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miCollapse.Click += (s, e) => { _collapsed = !_collapsed; SaveLayout(); RefreshUi(); };
            menu.Items.Add(_miCollapse);

            add("清除已完成项", (s, e) =>
            {
                _items.RemoveAll(it => it.Done);
                SaveNotes();
                RefreshUi();
            });
            menu.Items.Add(new Separator());

            _miLock = new MenuItem { Foreground = menu.Foreground, Padding = new Thickness(12, 6, 12, 6) };
            _miLock.Click += (s, e) => { _locked = !_locked; SaveLayout(); RefreshUi(); };
            menu.Items.Add(_miLock);

            add("重置到左上角默认位置", (s, e) => { ResetPosition(); SaveLayout(); });
            menu.Items.Add(new Separator());

            add("重新载入墨笺", (s, e) =>
            {
                if (File.Exists(LauncherExe))
                    Process.Start(new ProcessStartInfo(LauncherExe, "--restart notes") { UseShellExecute = false, CreateNoWindow = true });
            });
            add("退出墨笺", (s, e) => _window.Close());
            return menu;
        }

        [STAThread]
        public static int Main()
        {
            EnablePerMonitorDpi();
            bool created;
            using (var mutex = new Mutex(false, @"Local\GlassDesktopNotes", out created))
            {
                if (!created) return 0;

                var app = new Application();
                _window = (Window)XamlReader.Parse(Xaml);
                _shell = (Border)_window.FindName("Shell");
                _rootScale = (ScaleTransform)_window.FindName("RootScale");
                _headerCount = (TextBlock)_window.FindName("HeaderCount");
                _headerActions = (StackPanel)_window.FindName("HeaderActions");
                _btnCollapseGlyph = (TextBlock)_window.FindName("BtnCollapseGlyph");
                _bodyPanel = (StackPanel)_window.FindName("BodyPanel");
                _itemsPanel = (StackPanel)_window.FindName("ItemsPanel");
                _inputUnderline = (Border)_window.FindName("InputUnderline");
                _inputBox = (TextBox)_window.FindName("InputBox");
                _inputPlaceholder = (TextBlock)_window.FindName("InputPlaceholder");
                var headerRow = (Grid)_window.FindName("HeaderRow");
                var btnAdd = (TextBlock)_window.FindName("BtnAddGlyph");

                _shell.ContextMenu = BuildContextMenu();
                LoadNotes();
                LoadLayout();
                RefreshUi();

                _shell.MouseEnter += (s, e) => { _hovering = true; UpdateHoverChrome(); };
                _shell.MouseLeave += (s, e) => { _hovering = false; UpdateHoverChrome(); };

                btnAdd.MouseLeftButtonUp += (s, e) =>
                {
                    _collapsed = false;
                    RefreshUi();
                    _window.Activate();
                    _inputBox.Focus();
                    UpdateHoverChrome();
                    e.Handled = true;
                };
                _btnCollapseGlyph.MouseLeftButtonUp += (s, e) =>
                {
                    _collapsed = !_collapsed;
                    SaveLayout();
                    RefreshUi();
                    e.Handled = true;
                };

                _inputBox.TextChanged += (s, e) =>
                {
                    _inputPlaceholder.Visibility = string.IsNullOrEmpty(_inputBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                };
                _inputBox.GotKeyboardFocus += (s, e) => UpdateHoverChrome();
                _inputBox.LostKeyboardFocus += (s, e) => UpdateHoverChrome();
                _inputBox.KeyDown += (s, e) =>
                {
                    if (e.Key == Key.Enter) { AddNewFromInput(); e.Handled = true; }
                    else if (e.Key == Key.Escape) { _inputBox.Text = ""; Keyboard.ClearFocus(); UpdateHoverChrome(); e.Handled = true; }
                };

                headerRow.MouseLeftButtonDown += (s, e) =>
                {
                    if (e.OriginalSource is TextBlock && (ReferenceEquals(e.OriginalSource, btnAdd) || ReferenceEquals(e.OriginalSource, _btnCollapseGlyph))) return;
                    if (e.ClickCount == 2)
                    {
                        _collapsed = !_collapsed;
                        SaveLayout();
                        RefreshUi();
                        e.Handled = true;
                        return;
                    }
                    if (_locked) return;
                    try
                    {
                        _window.DragMove();
                        double waW = SystemParameters.WorkArea.Width;
                        if (Math.Abs(_window.Left - 46) <= 16) _window.Left = 46;
                        else if (Math.Abs((_window.Left + _window.ActualWidth) - (waW - 46)) <= 16) _window.Left = Math.Round(waW - 46 - _window.ActualWidth, 1);
                        SaveLayout();
                    }
                    catch { }
                };

                _window.PreviewMouseWheel += (s, e) =>
                {
                    if (_locked || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
                    _scale = Math.Max(0.8, Math.Min(1.45, Math.Round(_scale + (e.Delta > 0 ? 0.06 : -0.06), 2)));
                    ApplyScale();
                    SaveLayout();
                    e.Handled = true;
                };

                var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
                timer.Tick += (s, e) => TrimWorkingSet(false);
                timer.Start();

                // Event-driven sync bus: notes.json (from GlassFocus/GlassClip), focus-state.json & desktop-mode.json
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
                            if (string.Equals(fn, "notes.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(ReloadNotesIfChanged), DispatcherPriority.Background);
                            else if (string.Equals(fn, "focus-state.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(SyncFocusState), DispatcherPriority.Background);
                            else if (string.Equals(fn, "desktop-mode.json", StringComparison.OrdinalIgnoreCase))
                                _window.Dispatcher.BeginInvoke(new Action(() => SyncDesktopMode(false)), DispatcherPriority.Background);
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
                _window.ContentRendered += (s, e) =>
                {
                    SyncFocusState();
                    SyncDesktopMode(true);
                    TrimWorkingSet(true);
                };
                _window.Closed += (s, e) => { try { if (_watcher != null) _watcher.Dispose(); } catch { } };

                app.Run(_window);
            }
            return 0;
        }
    }
}
