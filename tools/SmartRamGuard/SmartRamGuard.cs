using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

[assembly: AssemblyTitle("SmartRamGuard")]
[assembly: AssemblyProduct("SmartRamGuard 16GB Gentle Memory Trimmer")]
[assembly: AssemblyVersion("1.2.0.0")]

namespace SmartRamGuard
{
    internal static class Program
    {
        private static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        private static readonly string LogPath = Path.Combine(AppDir, "SmartRamGuard.log");
        private static readonly string IslandMsgPath = ResolveIslandMsgPath();
        private const double Tier1ThresholdMb = 5120.0; // Skip unnecessary auto widget page-outs when Free RAM >= 5.0 GB
        private const double Tier2ThresholdMb = 3072.0; // Trigger gentle background trim when Free RAM < 3.0 GB

        private static string ResolveIslandMsgPath()
        {
            string parentDir = Path.GetDirectoryName(AppDir) ?? AppDir;
            string grandParent = Path.GetDirectoryName(parentDir) ?? parentDir;
            string[] dirs =
            {
                Environment.GetEnvironmentVariable("GLASSDESKTOP_WIDGETS_DIR") ?? "",
                AppDir,
                Path.Combine(parentDir, "widgets"),
                Path.Combine(grandParent, "widgets"),
                Path.Combine(parentDir, "GlassWidgets"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"GlassDesktopSuite\widgets")
            };
            foreach (string d in dirs)
            {
                if (!string.IsNullOrEmpty(d) && File.Exists(Path.Combine(d, "DynamicIsland.exe")))
                    return Path.Combine(d, "island-message.txt");
            }
            return Path.Combine(AppDir, "island-message.txt");
        }

        // Tier 1: Always safe desktop/IME processes (never kill, never pause media)
        private static readonly string[] Tier1Targets =
        {
            "GlassClock", "DynamicIsland", "GlassPulse", "GlassNotes", "GlassStats", "GlassFocus", "GlassClip",
            "GlassDesk", "Lively", "TranslucentTB", "SogouCloud", "SGTool"
        };

        // Tier 2: Background heavy apps when Free RAM is low (skips entire foreground ProcessName group!)
        private static readonly string[] Tier2Targets =
        {
            "msedge", "chrome", "msedgewebview2", "Doubao",
            "WeChatAppEx", "Weixin", "DeepSeek Harness", "MiniMax Code", "electron", "explorer"
        };

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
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

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        private static double GetAvailPhysMb()
        {
            MEMORYSTATUSEX mem = new MEMORYSTATUSEX();
            mem.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            if (GlobalMemoryStatusEx(ref mem))
                return mem.ullAvailPhys / (1024.0 * 1024.0);
            return 0.0;
        }

        private static int GetForegroundPid()
        {
            try
            {
                IntPtr h = GetForegroundWindow();
                if (h == IntPtr.Zero) return -1;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                return (int)pid;
            }
            catch { return -1; }
        }

        private static string GetProcessNameById(int pid)
        {
            if (pid <= 0) return "";
            try
            {
                using (var p = Process.GetProcessById(pid))
                    return p.ProcessName ?? "";
            }
            catch { return ""; }
        }

        private static int TrimNames(IEnumerable<string> names, int skipPid, string skipProcName, ref long beforeWs, ref long afterWs)
        {
            var touchedPids = new List<int>();
            foreach (string name in names)
            {
                if (!string.IsNullOrEmpty(skipProcName) && string.Equals(name, skipProcName, StringComparison.OrdinalIgnoreCase))
                    continue;
                try
                {
                    foreach (Process p in Process.GetProcessesByName(name))
                    {
                        try
                        {
                            if (p.Id == skipPid) continue;
                            long ws = p.WorkingSet64;
                            if (ws < 20L * 1024L * 1024L) continue; // skip tiny <20MB processes
                            beforeWs += ws;
                            if (SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1)))
                                touchedPids.Add(p.Id);
                        }
                        catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                }
                catch { }
            }

            Thread.Sleep(350);

            foreach (int pid in touchedPids)
            {
                try
                {
                    using (Process p = Process.GetProcessById(pid))
                    {
                        afterWs += p.WorkingSet64;
                    }
                }
                catch { }
            }
            return touchedPids.Count;
        }

        private static void AppendLogCapped(string line)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                var lines = new List<string>();
                if (File.Exists(LogPath))
                {
                    lines.AddRange(File.ReadAllLines(LogPath, Encoding.UTF8));
                }
                lines.Add(line);
                if (lines.Count > 150)
                    lines = lines.GetRange(lines.Count - 150, 150);
                File.WriteAllLines(LogPath, lines.ToArray(), new UTF8Encoding(false));
            }
            catch { }
        }

        [STAThread]
        private static int Main(string[] args)
        {
            bool force = false;
            bool notify = false;
            foreach (string a in args)
            {
                if (string.Equals(a, "--force", StringComparison.OrdinalIgnoreCase)) force = true;
                else if (string.Equals(a, "--notify", StringComparison.OrdinalIgnoreCase)) notify = true;
            }

            // Skip Tier 2 entirely if a fullscreen game or Android emulator is running
            bool gameRunning =
                Process.GetProcessesByName("VALORANT-Win64-Shipping").Length > 0 ||
                Process.GetProcessesByName("dnplayer").Length > 0 ||
                Process.GetProcessesByName("Ld9BoxHeadless").Length > 0;
            double freeBeforeMb = GetAvailPhysMb();
            int fgPid = GetForegroundPid();
            string fgProcName = GetProcessNameById(fgPid);

            bool runTier1 = force || freeBeforeMb < Tier1ThresholdMb;
            bool runTier2 = !gameRunning && (force || freeBeforeMb < Tier2ThresholdMb);
            if (!runTier1 && !runTier2)
            {
                return 0;
            }

            var targets = new List<string>();
            if (runTier1) targets.AddRange(Tier1Targets);
            if (runTier2) targets.AddRange(Tier2Targets);

            long beforeWs = 0, afterWs = 0;
            int count = TrimNames(targets, fgPid, fgProcName, ref beforeWs, ref afterWs);
            double freeAfterMb = GetAvailPhysMb();
            double savedWsMb = Math.Max(0.0, (beforeWs - afterWs) / (1024.0 * 1024.0));
            double gainedFreeMb = Math.Max(0.0, freeAfterMb - freeBeforeMb);

            string summary = string.Format(
                "[{0}] mode={1} tier2={2} game={3} fg={4}({5}) trimmed={6} ws={7:0.0}->{8:0.0}MB(saved={9:0.0}MB) freeRAM={10:0.00}->{11:0.00}GB(+{12:0.0}MB)",
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                force ? "force" : "auto",
                runTier2 ? "yes" : "no",
                gameRunning ? "yes" : "no",
                string.IsNullOrEmpty(fgProcName) ? "-" : fgProcName,
                fgPid,
                count,
                beforeWs / (1024.0 * 1024.0),
                afterWs / (1024.0 * 1024.0),
                savedWsMb,
                freeBeforeMb / 1024.0,
                freeAfterMb / 1024.0,
                gainedFreeMb);
            AppendLogCapped(summary);

            if (notify)
            {
                try
                {
                    if (Directory.Exists(Path.GetDirectoryName(IslandMsgPath)))
                    {
                        string toast = gainedFreeMb >= 10.0
                            ? string.Format("内存温和整理 · 空闲 +{0:0} MB（当前可用 {1:0.00} GB）", gainedFreeMb, freeAfterMb / 1024.0)
                            : string.Format("内存温和整理 · 压缩工作集 {0:0} MB（当前可用 {1:0.00} GB）", savedWsMb, freeAfterMb / 1024.0);
                        File.WriteAllText(IslandMsgPath, toast, new UTF8Encoding(false));
                    }
                }
                catch { }
            }

            return 0;
        }
    }
}
