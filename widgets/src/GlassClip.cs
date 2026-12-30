using System;
using System.Collections.Generic;
using System.Diagnostics;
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
using System.Windows.Threading;

[assembly: System.Reflection.AssemblyTitle("GlassClip")]
[assembly: System.Reflection.AssemblyProduct("GlassDesktop Suite")]
[assembly: System.Reflection.AssemblyVersion("3.3.0.0")]

namespace GlassDesktop
{
    public static class GlassClipApp
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string ClipsPath = Path.Combine(BaseDir, "clips.json");
        private static readonly string ClipsBakPath = Path.Combine(BaseDir, "clips.json.bak");
        private static readonly string NotesPath = Path.Combine(BaseDir, "notes.json");
        private static readonly string IslandMsgPath = Path.Combine(BaseDir, "island-message.txt");
        private const int MaxHistory = 60;
        private const int HotkeyId = 0x4743;
        private const uint MOD_ALT = 0x0001;
        private const uint MOD_SHIFT = 0x0004;
        private const uint MOD_NOREPEAT = 0x4000;
        private const uint VK_V = 0x56;
        private const int WM_HOTKEY = 0x0312;
        private const int WM_CLIPBOARDUPDATE = 0x031D;

        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr h, int n);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr h, int n, int v);
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormat(string lpszFormat);
        [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }

        private sealed class ClipEntry
        {
            public string Text;
            public bool Pinned;
            public string Time;
        }

        private static Window _window;
        private static TextBox _searchBox;
        private static TextBlock _searchHint, _countLabel, _btnFilter, _btnClearSearch;
        private static StackPanel _listPanel;
        private static bool _pinnedOnly = false;
        private static readonly List<ClipEntry> _clips = new List<ClipEntry>();
        private static readonly List<ClipEntry> _visibleClips = new List<ClipEntry>();
        private static int _selectedIdx = 0;
        private static IntPtr _prevFgHwnd = IntPtr.Zero;
        private static bool _suppressNextClip = false;
        private static uint _fmtExcludeMonitor = 0;
        private static uint _fmtCanHistory = 0;
        private static DateTime _lastTrimUtc = DateTime.MinValue;
        private static EventWaitHandle _showEvent;

        private static SolidColorBrush FreezeBrush(byte a, byte r, byte g, byte b)
        {
            var sb = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            sb.Freeze();
            return sb;
        }

        private static readonly SolidColorBrush BrushPearl  = FreezeBrush(0xF5, 0xF2, 0xF7, 0xF6);
        private static readonly SolidColorBrush BrushGold   = FreezeBrush(0xF4, 0xFF, 0xD6, 0x8A);
        private static readonly SolidColorBrush BrushMuted  = FreezeBrush(0x9C, 0xC2, 0xD2, 0xCE);
        private static readonly SolidColorBrush BrushDanger = FreezeBrush(0xD8, 0xFF, 0x9E, 0x8A);
        private static readonly SolidColorBrush BrushSelBg  = FreezeBrush(0x28, 0xE6, 0xC9, 0x99);
        private static readonly SolidColorBrush BrushRowBg  = FreezeBrush(0x01, 0x00, 0x00, 0x00);

        private const string Xaml = @"
<Window xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
        xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml""
        Title=""Glass Clip"" Width=""390"" MaxHeight=""480"" SizeToContent=""Height""
        WindowStyle=""None"" AllowsTransparency=""True"" Background=""Transparent""
        ShowInTaskbar=""False"" Topmost=""True"" ResizeMode=""NoResize""
        WindowStartupLocation=""Manual"" FontFamily=""Microsoft YaHei UI""
        UseLayoutRounding=""True"" SnapsToDevicePixels=""True""
        TextOptions.TextFormattingMode=""Ideal"" TextOptions.TextRenderingMode=""ClearType"">
  <Border Margin=""10"" Background=""#E60D161C"" BorderBrush=""#3CE6C999"" BorderThickness=""1"" CornerRadius=""14"" Padding=""12,10,12,10"">
    <Border.Effect>
      <DropShadowEffect Color=""#FF000000"" BlurRadius=""18"" ShadowDepth=""4"" Opacity=""0.55"" RenderingBias=""Performance""/>
    </Border.Effect>
    <StackPanel>
      <Grid Margin=""0,0,0,8"">
        <Grid.ColumnDefinitions>
          <ColumnDefinition Width=""Auto""/>
          <ColumnDefinition Width=""*""/>
          <ColumnDefinition Width=""Auto""/>
        </Grid.ColumnDefinitions>
        <StackPanel Grid.Column=""0"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
          <TextBlock Text=""墨匣剪贴板"" FontSize=""13.5"" FontWeight=""SemiBold"" Foreground=""#F5F2F7F6""/>
          <TextBlock x:Name=""CountLabel"" Text="" · 0"" FontSize=""11.5"" Foreground=""#E0FFD68A"" Margin=""4,1,0,0"" VerticalAlignment=""Center""/>
        </StackPanel>
        <StackPanel Grid.Column=""2"" Orientation=""Horizontal"" VerticalAlignment=""Center"">
          <TextBlock x:Name=""BtnFilter"" Text=""全部"" FontSize=""11"" Foreground=""#E0FFD68A"" Cursor=""Hand"" Margin=""0,0,10,0"" ToolTip=""点击或按 Tab 切换：全部 / 仅置顶""/>
          <TextBlock x:Name=""BtnClear"" Text=""清空未置顶"" FontSize=""11"" Foreground=""#B0C8D8D4"" Cursor=""Hand"" Margin=""0,0,10,0""/>
          <TextBlock x:Name=""BtnClose"" Text=""Esc"" FontSize=""11"" Foreground=""#88C8D8D4"" Cursor=""Hand""/>
        </StackPanel>
      </Grid>

      <Border Background=""#16FFFFFF"" CornerRadius=""8"" Padding=""8,5,8,5"" Margin=""0,0,0,8"">
        <Grid>
          <Grid.ColumnDefinitions>
            <ColumnDefinition Width=""*""/>
            <ColumnDefinition Width=""Auto""/>
          </Grid.ColumnDefinitions>
          <TextBlock Grid.Column=""0"" x:Name=""SearchHint"" Text=""搜索 · Enter 粘贴 · Ctrl+Enter 仅复制 · Tab 切置顶"" FontSize=""11"" Foreground=""#88C4D4D0"" IsHitTestVisible=""False"" VerticalAlignment=""Center""/>
          <TextBox Grid.Column=""0"" x:Name=""SearchBox"" Background=""Transparent"" BorderThickness=""0"" Foreground=""#FFF4F9F8"" CaretBrush=""#FFFFD68A""
                   SelectionBrush=""#66FFD68A"" FontSize=""12.5"" Padding=""0"" VerticalContentAlignment=""Center""/>
          <TextBlock Grid.Column=""1"" x:Name=""BtnClearSearch"" Text=""×"" FontSize=""13"" Foreground=""#98C8D8D4"" Cursor=""Hand"" Margin=""6,0,0,0"" Visibility=""Collapsed"" VerticalAlignment=""Center"" ToolTip=""清除关键词""/>
        </Grid>
      </Border>

      <ScrollViewer MaxHeight=""345"" VerticalScrollBarVisibility=""Auto"" HorizontalScrollBarVisibility=""Disabled"">
        <StackPanel x:Name=""ListPanel""/>
      </ScrollViewer>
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
            var sb = new StringBuilder(s.Length + 16);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"':  sb.Append("\\\""); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        private static string UnescapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Regex.Unescape(s); } catch { return s; }
        }

        private static int ParseClipsFromFile(string path)
        {
            if (!File.Exists(path)) return 0;
            string raw = File.ReadAllText(path, Encoding.UTF8);
            int count = 0;
            foreach (Match m in Regex.Matches(raw, "\\{\\s*\"text\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"\\s*,\\s*\"pinned\"\\s*:\\s*(true|false)\\s*,\\s*\"time\"\\s*:\\s*\"([^\"]*)\"\\s*\\}", RegexOptions.IgnoreCase))
            {
                string t = UnescapeJson(m.Groups[1].Value);
                bool p = string.Equals(m.Groups[2].Value, "true", StringComparison.OrdinalIgnoreCase);
                string tm = m.Groups[3].Value;
                if (!string.IsNullOrWhiteSpace(t)) { _clips.Add(new ClipEntry { Text = t, Pinned = p, Time = tm }); count++; }
            }
            return count;
        }

        private static void LoadClips()
        {
            _clips.Clear();
            try
            {
                if (ParseClipsFromFile(ClipsPath) == 0 && File.Exists(ClipsBakPath))
                    ParseClipsFromFile(ClipsBakPath);
            }
            catch
            {
                try { _clips.Clear(); ParseClipsFromFile(ClipsBakPath); } catch { }
            }
        }

        private static void SaveClips()
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("[");
                for (int i = 0; i < _clips.Count; i++)
                {
                    sb.AppendFormat("  {{\"text\":\"{0}\",\"pinned\":{1},\"time\":\"{2}\"}}{3}\r\n",
                        EscapeJson(_clips[i].Text),
                        _clips[i].Pinned ? "true" : "false",
                        EscapeJson(_clips[i].Time ?? ""),
                        i < _clips.Count - 1 ? "," : "");
                }
                sb.AppendLine("]");
                string tmp = ClipsPath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(ClipsPath)) File.Replace(tmp, ClipsPath, ClipsBakPath);
                else File.Move(tmp, ClipsPath);
            }
            catch { }
        }

        private static void CaptureCurrentClipboard()
        {
            if (_suppressNextClip) { _suppressNextClip = false; return; }
            try
            {
                // Respect Windows 11 password manager / sensitive content exclusion contract
                if (_fmtExcludeMonitor != 0 && IsClipboardFormatAvailable(_fmtExcludeMonitor)) return;
                if (!Clipboard.ContainsText()) return;
                string txt = Clipboard.GetText();
                if (string.IsNullOrWhiteSpace(txt) || txt.Length > 16000) return;

                bool wasPinned = false;
                for (int i = _clips.Count - 1; i >= 0; i--)
                {
                    if (string.Equals(_clips[i].Text, txt, StringComparison.Ordinal))
                    {
                        wasPinned = _clips[i].Pinned;
                        _clips.RemoveAt(i);
                    }
                }
                _clips.Insert(0, new ClipEntry { Text = txt, Pinned = wasPinned, Time = DateTime.Now.ToString("HH:mm") });

                // Cap unpinned history while preserving all pinned snippets
                int unpinned = 0;
                for (int i = 0; i < _clips.Count; i++)
                {
                    if (!_clips[i].Pinned)
                    {
                        unpinned++;
                        if (unpinned > MaxHistory) { _clips.RemoveAt(i); i--; }
                    }
                }
                SaveClips();
                if (_window.IsVisible) RenderList();
            }
            catch { }
        }

        private static string PreviewOneLine(string text)
        {
            string s = Regex.Replace(text.Trim(), "\\s+", " ");
            return s.Length > 72 ? s.Substring(0, 72) + "…" : s;
        }

        private static void SaveToNotes(string text)
        {
            string oneLine = Regex.Replace((text ?? "").Trim(), "\\s+", " ");
            if (string.IsNullOrEmpty(oneLine)) return;
            if (oneLine.Length > 120) oneLine = oneLine.Substring(0, 120) + "…";
            try
            {
                var notes = new List<KeyValuePair<string, bool>>();
                if (File.Exists(NotesPath))
                {
                    string raw = "";
                    for (int i = 0; i < 4; i++)
                    {
                        try
                        {
                            using (var fs = new FileStream(NotesPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            using (var sr = new StreamReader(fs, Encoding.UTF8))
                                raw = sr.ReadToEnd();
                            break;
                        }
                        catch { Thread.Sleep(40); }
                    }
                    foreach (Match m in Regex.Matches(raw, "\\{\\s*\"text\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"\\s*,\\s*\"done\"\\s*:\\s*(true|false)\\s*\\}", RegexOptions.IgnoreCase))
                    {
                        string t = UnescapeJson(m.Groups[1].Value).Trim();
                        bool d = string.Equals(m.Groups[2].Value, "true", StringComparison.OrdinalIgnoreCase);
                        if (!string.IsNullOrEmpty(t)) notes.Add(new KeyValuePair<string, bool>(t, d));
                    }
                }
                notes.Add(new KeyValuePair<string, bool>(oneLine, false));
                var sb = new StringBuilder();
                sb.AppendLine("[");
                for (int i = 0; i < notes.Count; i++)
                {
                    sb.AppendFormat("  {{\"text\":\"{0}\",\"done\":{1}}}{2}\r\n",
                        EscapeJson(notes[i].Key), notes[i].Value ? "true" : "false", i < notes.Count - 1 ? "," : "");
                }
                sb.AppendLine("]");
                string tmp = NotesPath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(NotesPath)) File.Replace(tmp, NotesPath, null);
                else File.Move(tmp, NotesPath);

                string shortMsg = oneLine.Length > 24 ? oneLine.Substring(0, 24) + "…" : oneLine;
                File.WriteAllText(IslandMsgPath, "墨匣 → 墨笺 · 已存入待办「" + shortMsg + "」", new UTF8Encoding(false));
            }
            catch { }
        }

        private static void UpdateSelectionHighlight()
        {
            for (int i = 0; i < _listPanel.Children.Count; i++)
            {
                var card = _listPanel.Children[i] as Border;
                if (card == null) continue;
                bool sel = (i == _selectedIdx);
                card.Background = sel ? BrushSelBg : BrushRowBg;
                var row = card.Child as Grid;
                if (row != null && row.Children.Count > 1)
                {
                    var sp = row.Children[1] as StackPanel;
                    if (sp != null && sp.Children.Count > 0)
                    {
                        var title = sp.Children[0] as TextBlock;
                        if (title != null) title.Foreground = sel ? BrushGold : BrushPearl;
                    }
                }
            }
        }

        private static void RenderList()
        {
            string q = (_searchBox.Text ?? "").Trim();
            _visibleClips.Clear();
            foreach (var c in _clips) if (c.Pinned && (string.IsNullOrEmpty(q) || c.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)) _visibleClips.Add(c);
            if (!_pinnedOnly)
                foreach (var c in _clips) if (!c.Pinned && (string.IsNullOrEmpty(q) || c.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)) _visibleClips.Add(c);

            int pinnedCount = 0;
            foreach (var c in _clips) if (c.Pinned) pinnedCount++;
            if (_selectedIdx >= _visibleClips.Count) _selectedIdx = Math.Max(0, _visibleClips.Count - 1);
            _countLabel.Text = _pinnedOnly
                ? string.Format(" · ★ {0} 条", pinnedCount)
                : string.Format(" · {0}/{1}", _clips.Count, MaxHistory);
            if (_btnFilter != null)
            {
                _btnFilter.Text = _pinnedOnly ? "★ 置顶" : "全部";
                _btnFilter.Foreground = _pinnedOnly ? BrushGold : BrushMuted;
            }
            _listPanel.Children.Clear();

            if (_visibleClips.Count == 0)
            {
                _listPanel.Children.Add(new TextBlock
                {
                    Text = _pinnedOnly ? "暂无置顶片段，点击条目右侧 ☆ 可固定常用内容" : (string.IsNullOrEmpty(q) ? "剪贴板历史为空，复制任意文本即可自动收录" : "未找到匹配的剪贴内容"),
                    Foreground = BrushMuted,
                    FontSize = 12,
                    Margin = new Thickness(4, 14, 4, 14),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                return;
            }

            for (int i = 0; i < _visibleClips.Count; i++)
            {
                int idx = i;
                ClipEntry entry = _visibleClips[idx];
                bool sel = (idx == _selectedIdx);

                string tip = entry.Text.Length > 600 ? entry.Text.Substring(0, 600) + "\n…（共 " + entry.Text.Length + " 字）" : entry.Text;
                var card = new Border
                {
                    Background = sel ? BrushSelBg : BrushRowBg,
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(8, 6, 8, 6),
                    Margin = new Thickness(0, 1, 0, 1),
                    Cursor = Cursors.Hand,
                    ToolTip = tip
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var idxLbl = new TextBlock
                {
                    Text = entry.Pinned ? "★" : (idx < 9 ? (idx + 1).ToString() : "·"),
                    FontSize = 11,
                    Foreground = entry.Pinned ? BrushGold : BrushMuted,
                    Width = 18,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(idxLbl, 0);
                row.Children.Add(idxLbl);

                var textSp = new StackPanel();
                textSp.Children.Add(new TextBlock
                {
                    Text = PreviewOneLine(entry.Text),
                    FontSize = 12.2,
                    Foreground = sel ? BrushGold : BrushPearl,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                textSp.Children.Add(new TextBlock
                {
                    Text = string.Format("{0} · {1} 字", string.IsNullOrEmpty(entry.Time) ? "最近" : entry.Time, entry.Text.Length),
                    FontSize = 10,
                    Foreground = BrushMuted,
                    Margin = new Thickness(0, 1, 0, 0)
                });
                Grid.SetColumn(textSp, 1);
                row.Children.Add(textSp);

                var acts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                var noteBtn = new TextBlock
                {
                    Text = "箋",
                    FontSize = 11.5,
                    Foreground = BrushMuted,
                    Margin = new Thickness(0, 0, 8, 0),
                    ToolTip = "存入墨笺待办"
                };
                noteBtn.MouseEnter += (s, e) => noteBtn.Foreground = BrushGold;
                noteBtn.MouseLeave += (s, e) => noteBtn.Foreground = BrushMuted;
                noteBtn.MouseLeftButtonUp += (s, e) =>
                {
                    SaveToNotes(entry.Text);
                    _window.Hide();
                    e.Handled = true;
                };
                var pinBtn = new TextBlock
                {
                    Text = entry.Pinned ? "★" : "☆",
                    FontSize = 12.5,
                    Foreground = entry.Pinned ? BrushGold : BrushMuted,
                    Margin = new Thickness(0, 0, 8, 0),
                    ToolTip = entry.Pinned ? "取消置顶" : "置顶常用片段"
                };
                pinBtn.MouseLeftButtonUp += (s, e) =>
                {
                    entry.Pinned = !entry.Pinned;
                    SaveClips();
                    RenderList();
                    e.Handled = true;
                };
                var delBtn = new TextBlock
                {
                    Text = "×",
                    FontSize = 13.5,
                    Foreground = BrushDanger,
                    ToolTip = "删除"
                };
                delBtn.MouseLeftButtonUp += (s, e) =>
                {
                    _clips.Remove(entry);
                    SaveClips();
                    RenderList();
                    e.Handled = true;
                };
                acts.Children.Add(noteBtn);
                acts.Children.Add(pinBtn);
                acts.Children.Add(delBtn);
                Grid.SetColumn(acts, 2);
                row.Children.Add(acts);

                card.Child = row;
                card.MouseEnter += (s, e) => { _selectedIdx = idx; UpdateSelectionHighlight(); };
                card.MouseLeftButtonUp += (s, e) =>
                {
                    PasteEntry(entry);
                    e.Handled = true;
                };
                _listPanel.Children.Add(card);
            }
        }

        private static void PasteEntry(ClipEntry entry) { PasteEntry(entry, true); }

        private static void PasteEntry(ClipEntry entry, bool sendPaste)
        {
            if (entry == null) return;
            _window.Hide();
            try
            {
                _suppressNextClip = true;
                Clipboard.SetText(entry.Text);
                // Move entry to top for recency
                if (_clips.Remove(entry))
                {
                    entry.Time = DateTime.Now.ToString("HH:mm");
                    _clips.Insert(0, entry);
                    SaveClips();
                }
            }
            catch { _suppressNextClip = false; }

            if (!sendPaste)
            {
                try { File.WriteAllText(IslandMsgPath, "墨匣剪贴板 · 已复制到剪贴板（" + entry.Text.Length + " 字）", new UTF8Encoding(false)); } catch { }
                TrimWorkingSet(false);
                return;
            }

            IntPtr target = _prevFgHwnd;
            var t = new Thread(() =>
            {
                try
                {
                    if (target != IntPtr.Zero) SetForegroundWindow(target);
                    Thread.Sleep(75);
                    keybd_event(0x11 /* VK_CONTROL */, 0, 0, UIntPtr.Zero);
                    keybd_event(0x56 /* VK_V */, 0, 0, UIntPtr.Zero);
                    keybd_event(0x56 /* VK_V */, 0, 2 /* KEYEVENTF_KEYUP */, UIntPtr.Zero);
                    keybd_event(0x11 /* VK_CONTROL */, 0, 2 /* KEYEVENTF_KEYUP */, UIntPtr.Zero);
                }
                catch { }
            });
            t.IsBackground = true;
            t.Start();
            TrimWorkingSet(false);
        }

        private static void ShowPopup()
        {
            IntPtr myHwnd = new WindowInteropHelper(_window).Handle;
            IntPtr curFg = GetForegroundWindow();
            if (curFg != IntPtr.Zero && curFg != myHwnd) _prevFgHwnd = curFg;

            _searchBox.Text = "";
            _selectedIdx = 0;
            RenderList();

            // Position cleanly near cursor (clamped inside WorkArea)
            POINT pt;
            GetCursorPos(out pt);
            DpiScale dpi = VisualTreeHelper.GetDpi(_window);
            double cx = pt.X / dpi.DpiScaleX;
            double cy = pt.Y / dpi.DpiScaleY;
            var wa = SystemParameters.WorkArea;
            double w = 390.0;
            double h = Math.Min(460.0, Math.Max(180.0, 120.0 + _visibleClips.Count * 46.0));
            double left = Math.Max(wa.Left + 10, Math.Min(wa.Right - w - 10, cx - w * 0.5));
            double top  = Math.Max(wa.Top + 10,  Math.Min(wa.Bottom - h - 10, cy + 14));
            _window.Left = Math.Round(left, 1);
            _window.Top  = Math.Round(top, 1);

            _window.Show();
            _window.Activate();
            _searchBox.Focus();
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == HotkeyId)
            {
                if (_window.IsVisible) _window.Hide();
                else ShowPopup();
                handled = true;
            }
            else if (msg == WM_CLIPBOARDUPDATE)
            {
                CaptureCurrentClipboard();
                handled = true;
            }
            return IntPtr.Zero;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            EnablePerMonitorDpi();
            bool openNow = false;
            foreach (var a in args)
                if (string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase)) openNow = true;

            bool created;
            using (var mutex = new Mutex(false, @"Local\GlassDesktopClip", out created))
            {
                if (!created)
                {
                    try
                    {
                        using (var ev = EventWaitHandle.OpenExisting(@"Local\GlassDesktopClipShow"))
                            ev.Set();
                    }
                    catch { }
                    return 0;
                }

                _fmtExcludeMonitor = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
                _fmtCanHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\GlassDesktopClipShow");

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                _window = (Window)XamlReader.Parse(Xaml);
                _searchBox = (TextBox)_window.FindName("SearchBox");
                _searchHint = (TextBlock)_window.FindName("SearchHint");
                _countLabel = (TextBlock)_window.FindName("CountLabel");
                _btnFilter = (TextBlock)_window.FindName("BtnFilter");
                _btnClearSearch = (TextBlock)_window.FindName("BtnClearSearch");
                _listPanel = (StackPanel)_window.FindName("ListPanel");
                var btnClear = (TextBlock)_window.FindName("BtnClear");
                var btnClose = (TextBlock)_window.FindName("BtnClose");

                LoadClips();

                _searchBox.TextChanged += (s, e) =>
                {
                    bool empty = string.IsNullOrEmpty(_searchBox.Text);
                    _searchHint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
                    _btnClearSearch.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
                    _selectedIdx = 0;
                    RenderList();
                };
                _btnFilter.MouseLeftButtonUp += (s, e) =>
                {
                    _pinnedOnly = !_pinnedOnly;
                    _selectedIdx = 0;
                    RenderList();
                    e.Handled = true;
                };
                _btnClearSearch.MouseLeftButtonUp += (s, e) =>
                {
                    _searchBox.Text = "";
                    _searchBox.Focus();
                    e.Handled = true;
                };
                _window.PreviewKeyDown += (s, e) =>
                {
                    if (e.Key == Key.Escape) { _window.Hide(); e.Handled = true; }
                    else if (e.Key == Key.Tab) { _pinnedOnly = !_pinnedOnly; _selectedIdx = 0; RenderList(); e.Handled = true; }
                    else if (e.Key == Key.Down && _visibleClips.Count > 0) { _selectedIdx = (_selectedIdx + 1) % _visibleClips.Count; UpdateSelectionHighlight(); e.Handled = true; }
                    else if (e.Key == Key.Up && _visibleClips.Count > 0) { _selectedIdx = (_selectedIdx - 1 + _visibleClips.Count) % _visibleClips.Count; UpdateSelectionHighlight(); e.Handled = true; }
                    else if (e.Key == Key.Enter && _selectedIdx >= 0 && _selectedIdx < _visibleClips.Count)
                    {
                        bool copyOnly = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                        PasteEntry(_visibleClips[_selectedIdx], !copyOnly);
                        e.Handled = true;
                    }
                    else if (string.IsNullOrEmpty(_searchBox.Text) && e.Key >= Key.D1 && e.Key <= Key.D9)
                    {
                        int n = (int)(e.Key - Key.D1);
                        if (n < _visibleClips.Count) { PasteEntry(_visibleClips[n], true); e.Handled = true; }
                    }
                };
                btnClear.MouseLeftButtonUp += (s, e) =>
                {
                    _clips.RemoveAll(c => !c.Pinned);
                    SaveClips();
                    RenderList();
                    e.Handled = true;
                };
                btnClose.MouseLeftButtonUp += (s, e) => { _window.Hide(); e.Handled = true; };
                _window.Deactivated += (s, e) => { if (_window.IsVisible) _window.Hide(); };

                // Create hidden message-only HWND immediately so hotkey & clipboard listener work from second 0
                var helper = new WindowInteropHelper(_window);
                IntPtr hwnd = helper.EnsureHandle();
                SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x80);
                var src = HwndSource.FromHwnd(hwnd);
                src.AddHook(WndProc);
                bool hkOk = RegisterHotKey(hwnd, HotkeyId, MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, VK_V);
                AddClipboardFormatListener(hwnd);

                // Background waiter for --show signal from GlassLauncher / DynamicIsland
                var sigThread = new Thread(() =>
                {
                    while (true)
                    {
                        if (_showEvent.WaitOne())
                        {
                            try { _window.Dispatcher.BeginInvoke(new Action(ShowPopup)); } catch { break; }
                        }
                    }
                });
                sigThread.IsBackground = true;
                sigThread.Start();

                var trimTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
                trimTimer.Tick += (s, e) => TrimWorkingSet(false);
                trimTimer.Start();

                if (openNow) _window.Dispatcher.BeginInvoke(new Action(ShowPopup));
                else
                {
                    TrimWorkingSet(true);
                    if (!hkOk)
                    {
                        try { File.WriteAllText(IslandMsgPath, "墨匣剪贴板 · Alt+Shift+V 被占用，可从灵动岛右键呼出", new UTF8Encoding(false)); } catch { }
                    }
                }

                app.Exit += (s, e) =>
                {
                    try { RemoveClipboardFormatListener(hwnd); UnregisterHotKey(hwnd, HotkeyId); } catch { }
                };
                app.Run();
            }
            return 0;
        }
    }
}
