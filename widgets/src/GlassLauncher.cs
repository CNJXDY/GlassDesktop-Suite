using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

[assembly: AssemblyTitle("GlassLauncher")]
[assembly: AssemblyProduct("GlassDesktop Suite")]
[assembly: AssemblyVersion("3.3.0.0")]

namespace GlassDesktop
{
    internal static class GlassLauncher
    {
        private static readonly string BaseDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string ParentDir = Path.GetDirectoryName(BaseDir) ?? BaseDir;
        private static readonly string DeskDir = FindFirstDir(
            Environment.GetEnvironmentVariable("GLASSDESKTOP_DOCK_DIR"),
            Path.Combine(ParentDir, "GlassDesk2"),
            Path.Combine(ParentDir, "GlassDesk"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlassDesk2"));
        private static readonly string LivelyDir = FindLivelyDir();
        private static readonly string FoliaExe = FindFirstFile(
            Environment.GetEnvironmentVariable("FOLIA_EXE"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Folia\Folia.exe"),
            @"C:\Program Files\Folia\Folia.exe");
        private static readonly string LogPath = Path.Combine(BaseDir, "StartupCheck.log");

        private static string FindLivelyDir()
        {
            string[] candidates =
            {
                Environment.GetEnvironmentVariable("LIVELY_DIR"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Lively Wallpaper"),
                @"C:\Program Files\Lively Wallpaper"
            };
            foreach (string c in candidates)
            {
                if (!string.IsNullOrEmpty(c) && File.Exists(Path.Combine(c, "Lively.exe"))) return c;
            }
            try
            {
                foreach (var p in Process.GetProcessesByName("Lively"))
                {
                    try
                    {
                        string exe = p.MainModule != null ? p.MainModule.FileName : "";
                        string dir = string.IsNullOrEmpty(exe) ? "" : Path.GetDirectoryName(exe);
                        if (!string.IsNullOrEmpty(dir) && File.Exists(Path.Combine(dir, "Lively.exe"))) return dir;
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                foreach (string sub in new[] { @"Software\Microsoft\Windows\CurrentVersion\Uninstall", @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                {
                    try
                    {
                        using (var k = root.OpenSubKey(sub))
                        {
                            if (k == null) continue;
                            foreach (string name in k.GetSubKeyNames())
                            {
                                using (var app = k.OpenSubKey(name))
                                {
                                    if (app == null) continue;
                                    string dn = app.GetValue("DisplayName") as string ?? "";
                                    if (dn.IndexOf("Lively Wallpaper", StringComparison.OrdinalIgnoreCase) < 0) continue;
                                    string loc = app.GetValue("InstallLocation") as string ?? "";
                                    if (!string.IsNullOrEmpty(loc) && File.Exists(Path.Combine(loc, "Lively.exe"))) return loc;
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Lively Wallpaper");
        }

        private static string FindFirstDir(params string[] candidates)
        {
            foreach (string c in candidates) { if (!string.IsNullOrEmpty(c) && Directory.Exists(c)) return c; }
            return candidates.Length > 0 ? candidates[0] : "";
        }

        private static string FindFirstFile(params string[] candidates)
        {
            foreach (string c in candidates) { if (!string.IsNullOrEmpty(c) && File.Exists(c)) return c; }
            return candidates.Length > 0 ? candidates[0] : "";
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string title);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string cls, string title);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumProc cb, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int maxCount);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        private delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private static void Log(string msg)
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

        public static bool LaunchViaExplorer(string filePath, string args, string workDir, int showCmd)
        {
            if (!File.Exists(filePath)) return false;
            try
            {
                Type swType = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"));
                object sw = Activator.CreateInstance(swType);
                object[] argsArr = new object[] { Missing.Value, Missing.Value, 8 /* SWC_DESKTOP */, 0, 1 /* SWFO_NEEDDISPATCH */ };
                var pm = new ParameterModifier(5);
                pm[0] = true; pm[1] = true; pm[3] = true;
                object desktopView = swType.InvokeMember(
                    "FindWindowSW",
                    BindingFlags.InvokeMethod,
                    null,
                    sw,
                    argsArr,
                    new ParameterModifier[] { pm },
                    null,
                    null);

                if (desktopView != null)
                {
                    object doc = desktopView.GetType().InvokeMember("Document", BindingFlags.GetProperty, null, desktopView, null);
                    object app = doc.GetType().InvokeMember("Application", BindingFlags.GetProperty, null, doc, null);
                    app.GetType().InvokeMember(
                        "ShellExecute",
                        BindingFlags.InvokeMethod,
                        null,
                        app,
                        new object[] { filePath, args ?? "", workDir ?? Path.GetDirectoryName(filePath), "open", showCmd });
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log("Explorer broker fallback (" + Path.GetFileName(filePath) + "): " + ex.Message);
            }

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = filePath,
                    Arguments = args ?? "",
                    WorkingDirectory = workDir ?? Path.GetDirectoryName(filePath),
                    UseShellExecute = true,
                    WindowStyle = showCmd == 0 ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal
                };
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                Log("Fallback launch failed (" + Path.GetFileName(filePath) + "): " + ex.Message);
                return false;
            }
        }

        private static void KillByNames(params string[] names)
        {
            int curPid = Process.GetCurrentProcess().Id;
            foreach (var name in names)
            {
                try
                {
                    foreach (var p in Process.GetProcessesByName(name))
                    {
                        try { if (p.Id != curPid) p.Kill(); } catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
                catch { }
            }
        }

        private static void KillLegacyGlassHostMatching(string scriptKeyword)
        {
            try
            {
                using (var searcher = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='GlassHost.exe'"))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        string cmd = Convert.ToString(mo["CommandLine"] ?? "");
                        if (string.IsNullOrEmpty(scriptKeyword) || cmd.IndexOf(scriptKeyword, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            int pid = Convert.ToInt32(mo["ProcessId"]);
                            try { Process.GetProcessById(pid).Kill(); } catch { }
                        }
                    }
                }
            }
            catch { }
        }

        private static bool IsRunning(string procName)
        {
            try
            {
                Process[] list = Process.GetProcessesByName(procName);
                bool found = list.Length > 0;
                foreach (var p in list) { try { p.Dispose(); } catch { } }
                return found;
            }
            catch { return false; }
        }

        private static string ReadWallpaperTitle(string folder)
        {
            try
            {
                string info = Path.Combine(folder, "LivelyInfo.json");
                if (File.Exists(info))
                {
                    string raw = File.ReadAllText(info, Encoding.UTF8);
                    var m = Regex.Match(raw, "\"Title\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return Path.GetFileName(folder);
        }

        private static void SetWallpaper(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath)) return;
            string livelyExe = Path.Combine(LivelyDir, "Lively.exe");
            if (!File.Exists(livelyExe)) return;

            if (!IsRunning("Lively"))
            {
                LaunchViaExplorer(livelyExe, "", LivelyDir, 1);
                Thread.Sleep(2500);
            }

            // Lively 2.x CLI: setwp --file <folder-or-file>
            string arg = "setwp --file \"" + folderPath + "\"";
            LaunchViaExplorer(livelyExe, arg, LivelyDir, 0);
            string title = ReadWallpaperTitle(folderPath);
            Log("set-wallpaper: " + title + " (" + folderPath + ")");
            try
            {
                File.WriteAllText(Path.Combine(BaseDir, "island-message.txt"), "壁纸已切换 · " + title, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void CycleNextWallpaper()
        {
            string wpRoot = FindFirstDir(
                Environment.GetEnvironmentVariable("GLASSDESKTOP_WALLPAPERS_DIR"),
                Path.Combine(ParentDir, "wallpapers"),
                Path.Combine(BaseDir, "wallpapers"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GlassDesktopSuite\wallpapers"));
            if (!Directory.Exists(wpRoot)) return;
            var dirs = new List<string>();
            foreach (string d in Directory.GetDirectories(wpRoot))
            {
                if (File.Exists(Path.Combine(d, "LivelyInfo.json")))
                    dirs.Add(d);
            }
            dirs.Sort(StringComparer.OrdinalIgnoreCase);
            if (dirs.Count == 0) return;

            string currentPath = "";
            try
            {
                string layout = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Lively Wallpaper\WallpaperLayout.json");
                if (File.Exists(layout))
                {
                    string raw = File.ReadAllText(layout, Encoding.UTF8);
                    var m = Regex.Match(raw, "\"LivelyInfoPath\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) currentPath = m.Groups[1].Value.Replace(@"\\", @"\").TrimEnd('\\');
                }
            }
            catch { }

            int idx = -1;
            for (int i = 0; i < dirs.Count; i++)
            {
                if (string.Equals(dirs[i].TrimEnd('\\'), currentPath, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            string nextDir = dirs[(idx + 1) % dirs.Count];
            SetWallpaper(nextDir);
        }

        private static void SetWallpaperProperty(string propAssign, string label)
        {
            if (string.IsNullOrEmpty(propAssign)) return;
            string livelyExe = Path.Combine(LivelyDir, "Lively.exe");
            if (!File.Exists(livelyExe)) return;
            if (!IsRunning("Lively"))
            {
                LaunchViaExplorer(livelyExe, "", LivelyDir, 1);
                Thread.Sleep(2200);
            }
            string safeAssign = propAssign.IndexOf(' ') >= 0 ? ("\"" + propAssign + "\"") : propAssign;
            string arg = "setprop --property " + safeAssign;
            LaunchViaExplorer(livelyExe, arg, LivelyDir, 0);
            Log("set-prop: " + propAssign);
            if (!string.IsNullOrEmpty(label))
            {
                try
                {
                    File.WriteAllText(Path.Combine(BaseDir, "island-message.txt"), "国风画卷 · " + label, new UTF8Encoding(false));
                }
                catch { }
            }
        }

        private static void TrimWidgetMemory()
        {
            string guardExe = FindFirstFile(
                Environment.GetEnvironmentVariable("SMARTRAMGUARD_EXE"),
                Path.Combine(BaseDir, "SmartRamGuard.exe"),
                Path.Combine(ParentDir, @"tools\SmartRamGuard\SmartRamGuard.exe"),
                Path.Combine(ParentDir, @"SmartRamGuard\SmartRamGuard.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GlassDesktopSuite\SmartRamGuard\SmartRamGuard.exe"));
            if (File.Exists(guardExe))
            {
                try
                {
                    var psi = new ProcessStartInfo
                    {
                        FileName = guardExe,
                        Arguments = "--force --notify",
                        WorkingDirectory = Path.GetDirectoryName(guardExe),
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (var proc = Process.Start(psi))
                    {
                        if (proc != null) proc.WaitForExit(8000);
                    }
                    Log("trim-memory: delegated to SmartRamGuard.exe --force --notify");
                    return;
                }
                catch (Exception ex)
                {
                    Log("trim-memory: SmartRamGuard fallback: " + ex.Message);
                }
            }

            string[] names = { "GlassClock", "DynamicIsland", "GlassPulse", "GlassNotes", "GlassStats", "GlassFocus", "GlassClip", "GlassDesk", "Lively", "TranslucentTB" };
            long beforeBytes = 0, afterBytes = 0;
            foreach (string n in names)
            {
                try
                {
                    foreach (var p in Process.GetProcessesByName(n))
                    {
                        try
                        {
                            beforeBytes += p.WorkingSet64;
                            SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1));
                        }
                        catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
                catch { }
            }
            Thread.Sleep(300);
            foreach (string n in names)
            {
                try
                {
                    foreach (var p in Process.GetProcessesByName(n))
                    {
                        try { afterBytes += p.WorkingSet64; }
                        catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
                catch { }
            }
            double beforeMb = beforeBytes / (1024.0 * 1024.0);
            double afterMb = afterBytes / (1024.0 * 1024.0);
            double savedMb = Math.Max(0, beforeMb - afterMb);
            Log(string.Format("trim-memory: {0:0.0} MB -> {1:0.0} MB (saved {2:0.0} MB)", beforeMb, afterMb, savedMb));
            try
            {
                File.WriteAllText(
                    Path.Combine(BaseDir, "island-message.txt"),
                    string.Format("小组件内存瘦身完成 · 释放 {0:0.0} MB（当前 {1:0.0} MB）", savedMb, afterMb),
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private static void StartTarget(string key, bool forceRestart)
        {
            key = (key ?? "").ToLowerInvariant();
            switch (key)
            {
                case "clock":
                    if (forceRestart) { KillByNames("GlassClock"); KillLegacyGlassHostMatching("GlassWidgets.ps1"); Thread.Sleep(250); }
                    if (!IsRunning("GlassClock"))
                    {
                        KillLegacyGlassHostMatching("GlassWidgets.ps1");
                        LaunchViaExplorer(Path.Combine(BaseDir, "GlassClock.exe"), "", BaseDir, 1);
                    }
                    break;
                case "island":
                    if (forceRestart) { KillByNames("DynamicIsland"); KillLegacyGlassHostMatching("DynamicIsland.ps1"); Thread.Sleep(250); }
                    if (!IsRunning("DynamicIsland"))
                    {
                        KillLegacyGlassHostMatching("DynamicIsland.ps1");
                        LaunchViaExplorer(Path.Combine(BaseDir, "DynamicIsland.exe"), "", BaseDir, 1);
                    }
                    break;
                case "pulse":
                    if (forceRestart) { KillByNames("GlassPulse"); KillLegacyGlassHostMatching("FoliaPulse.ps1"); Thread.Sleep(250); }
                    if (!IsRunning("GlassPulse"))
                    {
                        KillLegacyGlassHostMatching("FoliaPulse.ps1");
                        LaunchViaExplorer(Path.Combine(BaseDir, "GlassPulse.exe"), "", BaseDir, 1);
                    }
                    break;
                case "notes":
                    if (forceRestart) { KillByNames("GlassNotes"); Thread.Sleep(200); }
                    if (!IsRunning("GlassNotes") && File.Exists(Path.Combine(BaseDir, "GlassNotes.exe")))
                        LaunchViaExplorer(Path.Combine(BaseDir, "GlassNotes.exe"), "", BaseDir, 1);
                    break;
                case "stats":
                    if (forceRestart) { KillByNames("GlassStats"); Thread.Sleep(200); }
                    if (!IsRunning("GlassStats") && File.Exists(Path.Combine(BaseDir, "GlassStats.exe")))
                        LaunchViaExplorer(Path.Combine(BaseDir, "GlassStats.exe"), "", BaseDir, 1);
                    break;
                case "focus":
                    if (forceRestart) { KillByNames("GlassFocus"); Thread.Sleep(200); }
                    if (!IsRunning("GlassFocus") && File.Exists(Path.Combine(BaseDir, "GlassFocus.exe")))
                        LaunchViaExplorer(Path.Combine(BaseDir, "GlassFocus.exe"), "", BaseDir, 1);
                    break;
                case "clip":
                    if (forceRestart) { KillByNames("GlassClip"); Thread.Sleep(200); }
                    if (!IsRunning("GlassClip") && File.Exists(Path.Combine(BaseDir, "GlassClip.exe")))
                        LaunchViaExplorer(Path.Combine(BaseDir, "GlassClip.exe"), "", BaseDir, 1);
                    break;
                case "dock":
                case "glassdesk":
                    if (forceRestart) { KillByNames("GlassDesk"); Thread.Sleep(450); }
                    if (!IsRunning("GlassDesk"))
                    {
                        LaunchViaExplorer(Path.Combine(DeskDir, "GlassDesk.exe"), "", DeskDir, 1);
                    }
                    break;
                case "lively":
                    if (forceRestart) { KillByNames("Lively", "Lively.Watchdog"); Thread.Sleep(450); }
                    if (!IsRunning("Lively"))
                    {
                        LaunchViaExplorer(Path.Combine(LivelyDir, "Lively.exe"), "", LivelyDir, 1);
                    }
                    break;
            }
        }

        private static string ToolsConfigPath { get { return Path.Combine(BaseDir, "tools-config.json"); } }

        private static bool IsToolAutoStartEnabled(string key, bool defaultOn)
        {
            try
            {
                if (!File.Exists(ToolsConfigPath)) return defaultOn;
                string raw = File.ReadAllText(ToolsConfigPath, Encoding.UTF8);
                var m = Regex.Match(raw, "\"" + Regex.Escape(key) + "\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                if (m.Success) return string.Equals(m.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
            return defaultOn;
        }

        private static void SaveToolAutoStart(string key, bool enabled)
        {
            if (key != "notes" && key != "stats" && key != "clip") return;
            try
            {
                bool notes = IsToolAutoStartEnabled("notes", true);
                bool stats = IsToolAutoStartEnabled("stats", true);
                bool clip  = IsToolAutoStartEnabled("clip", true);
                if (key == "notes") notes = enabled;
                else if (key == "stats") stats = enabled;
                else if (key == "clip") clip = enabled;
                string json = string.Format("{{\"notes\":{0},\"stats\":{1},\"clip\":{2}}}",
                    notes ? "true" : "false", stats ? "true" : "false", clip ? "true" : "false");
                File.WriteAllText(ToolsConfigPath, json, new UTF8Encoding(false));
            }
            catch { }
        }

        private static void OpenClipPopup()
        {
            string exe = Path.Combine(BaseDir, "GlassClip.exe");
            if (!File.Exists(exe)) return;
            LaunchViaExplorer(exe, "--show", BaseDir, 1);
        }

        private static void ToggleTarget(string key)
        {
            key = (key ?? "").ToLowerInvariant();
            string proc = "";
            string label = "";
            switch (key)
            {
                case "notes": proc = "GlassNotes"; label = "墨笺便签"; break;
                case "stats": proc = "GlassStats"; label = "硬件与网速浮标"; break;
                case "focus": proc = "GlassFocus"; label = "专注番茄钟"; break;
                case "clip":  proc = "GlassClip";  label = "墨匣剪贴板 (Alt+Shift+V)"; break;
                case "clock": proc = "GlassClock"; label = "桌面时钟"; break;
                case "pulse": proc = "GlassPulse"; label = "声媒中枢"; break;
                default: return;
            }
            if (IsRunning(proc))
            {
                KillByNames(proc);
                SaveToolAutoStart(key, false);
                try { File.WriteAllText(Path.Combine(BaseDir, "island-message.txt"), "桌面工具 · 已关闭" + label, new UTF8Encoding(false)); } catch { }
            }
            else
            {
                SaveToolAutoStart(key, true);
                StartTarget(key, false);
                try { File.WriteAllText(Path.Combine(BaseDir, "island-message.txt"), "桌面工具 · 已开启" + label, new UTF8Encoding(false)); } catch { }
            }
        }

        private static void StartAll(bool forceRestart)
        {
            StartTarget("lively", forceRestart);
            Thread.Sleep(250);
            StartTarget("dock", forceRestart);
            Thread.Sleep(250);
            StartTarget("clock", forceRestart);
            Thread.Sleep(200);
            StartTarget("island", forceRestart);
            Thread.Sleep(200);
            StartTarget("pulse", forceRestart);
            Thread.Sleep(180);
            if (IsToolAutoStartEnabled("notes", true)) { StartTarget("notes", forceRestart); Thread.Sleep(150); }
            if (IsToolAutoStartEnabled("stats", true)) { StartTarget("stats", forceRestart); Thread.Sleep(150); }
            if (IsToolAutoStartEnabled("clip",  true)) { StartTarget("clip",  forceRestart); }
        }

        private static bool IconsVisible()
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
            IntPtr lv = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
            return lv != IntPtr.Zero && IsWindowVisible(lv);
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

        private static void SetIconsVisible(bool wantVisible)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", true))
                {
                    if (key != null) key.SetValue("HideIcons", wantVisible ? 0 : 1, RegistryValueKind.DWord);
                }
                if (IconsVisible() != wantVisible)
                {
                    IntPtr defView = FindDefView();
                    if (defView != IntPtr.Zero)
                    {
                        PostMessage(defView, 0x0111 /* WM_COMMAND */, (IntPtr)0x7402, IntPtr.Zero);
                        Thread.Sleep(600);
                    }
                }
            }
            catch { }
        }

        private static void ShowTaskbar(bool show)
        {
            IntPtr h = FindWindow("Shell_TrayWnd", null);
            if (h != IntPtr.Zero) ShowWindow(h, show ? 5 : 0);
            IntPtr s = IntPtr.Zero;
            while ((s = FindWindowEx(IntPtr.Zero, s, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero)
                ShowWindow(s, show ? 5 : 0);
        }

        private static void RepairAutorun()
        {
            var entries = new Dictionary<string, string>
            {
                { "GlassWidgets", "\"" + Path.Combine(BaseDir, "GlassClock.exe") + "\"" },
                { "DynamicIsland", "\"" + Path.Combine(BaseDir, "DynamicIsland.exe") + "\"" },
                { "FoliaPulse", "\"" + Path.Combine(BaseDir, "GlassPulse.exe") + "\"" },
                { "GlassWidgetsBuddy", "\"" + Path.Combine(BaseDir, "GlassLauncher.exe") + "\" --boot-check" }
            };
            byte[] enabledBytes = new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            var repaired = new List<string>();
            try
            {
                using (var runKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                using (var appKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run", true))
                {
                    foreach (var kv in entries)
                    {
                        if (runKey != null)
                        {
                            string cur = Convert.ToString(runKey.GetValue(kv.Key) ?? "");
                            if (!string.Equals(cur, kv.Value, StringComparison.OrdinalIgnoreCase))
                            {
                                runKey.SetValue(kv.Key, kv.Value, RegistryValueKind.String);
                                repaired.Add(kv.Key + "(Run)");
                            }
                        }
                        if (appKey != null)
                        {
                            byte[] val = appKey.GetValue(kv.Key) as byte[];
                            if (val != null && val.Length > 0 && ((val[0] & 3) == 3))
                            {
                                appKey.SetValue(kv.Key, enabledBytes, RegistryValueKind.Binary);
                                repaired.Add(kv.Key + "(启用)");
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { Log("autorun check err: " + ex.Message); }
            if (repaired.Count > 0) Log("repair: " + string.Join(", ", repaired));
        }

        private static void RunBootCheck()
        {
            Thread.Sleep(12000);
            bool created;
            using (var mutex = new Mutex(false, @"Local\GlassWidgetsStartupCheck", out created))
            {
                bool locked = false;
                try { locked = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) return;

                try
                {
                    Log("startup check begin (native GlassLauncher)");
                    RepairAutorun();
                    StartAll(false);
                    Thread.Sleep(12000);
                    bool wantHidden = File.Exists(Path.Combine(BaseDir, "hide-desktop-icons.flag"));
                    for (int pass = 1; pass <= 2; pass++)
                    {
                        if (IconsVisible() != (!wantHidden))
                        {
                            SetIconsVisible(!wantHidden);
                            Log("icons fixed (pass " + pass + ") hidden=" + wantHidden);
                        }
                        if (pass == 1) Thread.Sleep(15000);
                    }
                    Log("startup check done");
                }
                finally
                {
                    try { mutex.ReleaseMutex(); } catch { }
                }
            }
        }

        private static string DesktopModePath { get { return Path.Combine(BaseDir, "desktop-mode.json"); } }
        private static string FocusRequestPath { get { return Path.Combine(BaseDir, "focus-request.json"); } }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "").Replace("\n", " ");
        }

        private static void AtomicWrite(string path, string content)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        private static void NotifyIsland(string msg)
        {
            try { File.WriteAllText(Path.Combine(BaseDir, "island-message.txt"), msg, new UTF8Encoding(false)); } catch { }
        }

        private static void ReadDesktopMode(out bool zen, out int arrangeSeq, out int lockSeq, out bool lockAll)
        {
            zen = false; arrangeSeq = 0; lockSeq = 0; lockAll = false;
            try
            {
                if (!File.Exists(DesktopModePath)) return;
                string raw = File.ReadAllText(DesktopModePath, Encoding.UTF8);
                var mZen = Regex.Match(raw, "\"zen\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                if (mZen.Success) zen = string.Equals(mZen.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
                var mArr = Regex.Match(raw, "\"arrangeSeq\"\\s*:\\s*([0-9]+)");
                if (mArr.Success) int.TryParse(mArr.Groups[1].Value, out arrangeSeq);
                var mLs = Regex.Match(raw, "\"lockSeq\"\\s*:\\s*([0-9]+)");
                if (mLs.Success) int.TryParse(mLs.Groups[1].Value, out lockSeq);
                var mLa = Regex.Match(raw, "\"lockAll\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                if (mLa.Success) lockAll = string.Equals(mLa.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
            }
            catch { }
        }

        private static void WriteDesktopMode(bool zen, int arrangeSeq, int lockSeq, bool lockAll)
        {
            try
            {
                string json = string.Format("{{\"zen\":{0},\"arrangeSeq\":{1},\"lockSeq\":{2},\"lockAll\":{3}}}",
                    zen ? "true" : "false", arrangeSeq, lockSeq, lockAll ? "true" : "false");
                AtomicWrite(DesktopModePath, json);
            }
            catch { }
        }

        private static void SetZenMode(string arg)
        {
            bool zen, lockAll; int arrangeSeq, lockSeq;
            ReadDesktopMode(out zen, out arrangeSeq, out lockSeq, out lockAll);
            arg = (arg ?? "toggle").ToLowerInvariant();
            if (arg == "on" || arg == "true" || arg == "1") zen = true;
            else if (arg == "off" || arg == "false" || arg == "0") zen = false;
            else zen = !zen;
            WriteDesktopMode(zen, arrangeSeq, lockSeq, lockAll);
            Log("zen-mode: " + (zen ? "on" : "off"));
            NotifyIsland(zen
                ? "纯净赏画 · 已隐藏桌面组件，直点壁纸互动（右键灵动岛恢复）"
                : "纯净赏画 · 已恢复全部桌面组件");
        }

        private static void ArrangeAllWidgets()
        {
            bool zen, lockAll; int arrangeSeq, lockSeq;
            ReadDesktopMode(out zen, out arrangeSeq, out lockSeq, out lockAll);
            arrangeSeq++;
            WriteDesktopMode(false, arrangeSeq, lockSeq, lockAll);
            Log("arrange-all: seq=" + arrangeSeq);
            NotifyIsland("桌面排布 · 已对齐全部小组件位置");
        }

        private static void SetLockAll(bool locked)
        {
            bool zen, lockAll; int arrangeSeq, lockSeq;
            ReadDesktopMode(out zen, out arrangeSeq, out lockSeq, out lockAll);
            lockSeq++;
            lockAll = locked;
            WriteDesktopMode(zen, arrangeSeq, lockSeq, lockAll);
            Log("lock-all: " + locked + " seq=" + lockSeq);
            NotifyIsland(locked ? "桌面位置 · 已锁定全部小组件" : "桌面位置 · 已解锁全部小组件");
        }

        private static void StartFocusSession(int minutes, string task)
        {
            minutes = Math.Max(1, Math.Min(180, minutes));
            string label = minutes <= 10 ? "小憩" : (minutes >= 40 ? "深度专注" : "专注");
            string cleanTask = (task ?? "").Trim();
            try
            {
                string json = string.Format("{{\"minutes\":{0},\"label\":\"{1}\",\"task\":\"{2}\"}}",
                    minutes, EscapeJson(label), EscapeJson(cleanTask));
                AtomicWrite(FocusRequestPath, json);
            }
            catch { }
            if (!IsRunning("GlassFocus"))
            {
                StartTarget("focus", false);
            }
            Log("focus-start: " + minutes + "m task=" + cleanTask);
        }

        private static void OpenFolia()
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, l) =>
            {
                var sb = new StringBuilder(300);
                GetWindowText(h, sb, 300);
                if (sb.ToString() == "Folia") { found = h; return false; }
                return true;
            }, IntPtr.Zero);

            if (found != IntPtr.Zero)
            {
                RECT r;
                ShowWindow(found, 9 /* SW_RESTORE */);
                if (GetWindowRect(found, out r))
                {
                    int w = r.Right - r.Left;
                    int h = r.Bottom - r.Top;
                    if (w < 420 || h < 320 || r.Left < -300 || r.Top < -300)
                    {
                        SetWindowPos(found, IntPtr.Zero, 260, 140, 1180, 760, 0x0040);
                    }
                }
                SetForegroundWindow(found);
                return;
            }

            if (!IsRunning("Folia") && File.Exists(FoliaExe))
            {
                LaunchViaExplorer(FoliaExe, "", Path.GetDirectoryName(FoliaExe), 1);
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "--all";
            string target = args.Length > 1 ? args[1].ToLowerInvariant() : "all";

            switch (cmd)
            {
                case "--boot-check":
                    RunBootCheck();
                    break;
                case "--restart":
                    if (target == "all") StartAll(true);
                    else StartTarget(target, true);
                    break;
                case "--start":
                    if (target == "all") StartAll(false);
                    else StartTarget(target, false);
                    break;
                case "--toggle":
                    ToggleTarget(target);
                    break;
                case "--clip":
                    OpenClipPopup();
                    break;
                case "--focus":
                    {
                        int mins = 25;
                        string taskText = "";
                        if (args.Length > 1)
                        {
                            int parsed;
                            if (int.TryParse(args[1], out parsed))
                            {
                                mins = parsed;
                                if (args.Length > 2) taskText = string.Join(" ", args, 2, args.Length - 2);
                            }
                            else
                            {
                                taskText = string.Join(" ", args, 1, args.Length - 1);
                            }
                        }
                        StartFocusSession(mins, taskText);
                    }
                    break;
                case "--zen":
                    SetZenMode(args.Length > 1 ? args[1] : "toggle");
                    break;
                case "--arrange":
                    ArrangeAllWidgets();
                    break;
                case "--lock-all":
                    SetLockAll(true);
                    break;
                case "--unlock-all":
                    SetLockAll(false);
                    break;
                case "--stop-all":
                    KillByNames("GlassClock", "DynamicIsland", "GlassPulse", "GlassNotes", "GlassStats", "GlassFocus", "GlassClip", "GlassHost", "GlassDesk", "Lively", "Lively.Watchdog");
                    ShowTaskbar(true);
                    break;
                case "--restore-native":
                    try { File.Delete(Path.Combine(BaseDir, "hide-desktop-icons.flag")); } catch { }
                    SetIconsVisible(true);
                    ShowTaskbar(true);
                    break;
                case "--hide-icons":
                    try { File.WriteAllText(Path.Combine(BaseDir, "hide-desktop-icons.flag"), "1", Encoding.UTF8); } catch { }
                    SetIconsVisible(false);
                    break;
                case "--show-icons":
                    try { File.Delete(Path.Combine(BaseDir, "hide-desktop-icons.flag")); } catch { }
                    SetIconsVisible(true);
                    break;
                case "--folia":
                    OpenFolia();
                    break;
                case "--next-wallpaper":
                    CycleNextWallpaper();
                    break;
                case "--set-wallpaper":
                    if (args.Length > 1) SetWallpaper(args[1]);
                    break;
                case "--set-prop":
                    if (args.Length > 1) SetWallpaperProperty(args[1], args.Length > 2 ? args[2] : "");
                    break;
                case "--trim-memory":
                    TrimWidgetMemory();
                    break;
                case "--all":
                default:
                    StartAll(false);
                    break;
            }
            return 0;
        }
    }
}
