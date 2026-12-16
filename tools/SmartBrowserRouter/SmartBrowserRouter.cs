using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

[assembly: System.Reflection.AssemblyTitle("SmartBrowserRouter")]
[assembly: System.Reflection.AssemblyProduct("SmartBrowserRouter (Chrome Foreign / Edge Domestic)")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace SmartBrowserRouter
{
    internal static class Program
    {
        private static readonly string AppDir = Path.GetDirectoryName(typeof(Program).Assembly.Location) ?? AppDomain.CurrentDomain.BaseDirectory;
        private static readonly string RulesPath = Path.Combine(AppDir, "rules.json");
        private static readonly string LogPath = Path.Combine(AppDir, "router.log");

        private static string _chromeExe = @"C:\Program Files\Google\Chrome\Application\chrome.exe";
        private static string _edgeExe   = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
        private static string _defaultBrowser = "chrome";

        private static readonly List<string> _domesticSuffixes = new List<string>();
        private static readonly List<string> _foreignSuffixes  = new List<string>();
        private static readonly List<string> _domesticApps     = new List<string>();
        private static readonly List<string> _foreignApps      = new List<string>();

        private static string ParseJsonString(string json, string key, string fallback)
        {
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : fallback;
        }

        private static List<string> ParseJsonStringArray(string json, string key)
        {
            var list = new List<string>();
            var m = Regex.Match(json, "\"" + Regex.Escape(key) + "\"\\s*:\\s*\\[(.*?)\\]", RegexOptions.Singleline);
            if (!m.Success) return list;
            foreach (Match item in Regex.Matches(m.Groups[1].Value, "\"((?:\\\\.|[^\"])*)\""))
            {
                string v = Regex.Unescape(item.Groups[1].Value).Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(v)) list.Add(v);
            }
            return list;
        }

        private static void LoadRules()
        {
            if (!File.Exists(RulesPath)) return;
            try
            {
                string raw = File.ReadAllText(RulesPath, Encoding.UTF8);
                _chromeExe = ParseJsonString(raw, "chromePath", _chromeExe);
                _edgeExe   = ParseJsonString(raw, "edgePath", _edgeExe);
                _defaultBrowser = ParseJsonString(raw, "defaultBrowser", _defaultBrowser).ToLowerInvariant();
                _domesticSuffixes.AddRange(ParseJsonStringArray(raw, "domesticDomains"));
                _foreignSuffixes.AddRange(ParseJsonStringArray(raw, "foreignDomains"));
                _domesticApps.AddRange(ParseJsonStringArray(raw, "domesticApps"));
                _foreignApps.AddRange(ParseJsonStringArray(raw, "foreignApps"));
            }
            catch { }
        }

        private static bool HostMatchesList(string host, List<string> suffixes)
        {
            foreach (string s in suffixes)
            {
                if (string.IsNullOrEmpty(s)) continue;
                string clean = s.StartsWith(".") ? s.Substring(1) : s;
                if (host == clean || host.EndsWith("." + clean, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsPrivateOrLocalHost(string host)
        {
            if (host == "localhost" || host.EndsWith(".local") || host.EndsWith(".lan")) return true;
            IPAddress ip;
            if (IPAddress.TryParse(host, out ip))
            {
                if (IPAddress.IsLoopback(ip)) return true;
                byte[] b = ip.GetAddressBytes();
                if (b.Length == 4)
                {
                    if (b[0] == 10) return true;
                    if (b[0] == 192 && b[1] == 168) return true;
                    if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) return true;
                    if (b[0] == 100 && b[1] >= 64 && b[1] <= 127) return true; // Tailscale CGNAT
                }
            }
            return false;
        }

        private static string GetParentProcessName()
        {
            try
            {
                int myPid = Process.GetCurrentProcess().Id;
                using (var searcher = new ManagementObjectSearcher("SELECT ParentProcessId FROM Win32_Process WHERE ProcessId=" + myPid))
                {
                    foreach (ManagementObject mo in searcher.Get())
                    {
                        int ppid = Convert.ToInt32(mo["ParentProcessId"]);
                        using (var p = Process.GetProcessById(ppid))
                        {
                            return (p.ProcessName ?? "").ToLowerInvariant();
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static void WriteLog(string msg)
        {
            try
            {
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 102400)
                {
                    File.WriteAllText(LogPath, "", new UTF8Encoding(false));
                }
                File.AppendAllText(LogPath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        private static string DecideBrowser(string url, string parentProc, out string reason)
        {
            reason = "default";
            if (string.IsNullOrWhiteSpace(url))
            {
                reason = "empty_url";
                return _defaultBrowser;
            }

            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                if (!Uri.TryCreate("https://" + url, UriKind.Absolute, out uri))
                {
                    reason = "invalid_uri";
                    return _defaultBrowser;
                }
            }

            string host = (uri.Host ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(host))
            {
                reason = "no_host";
                return _defaultBrowser;
            }

            // 1. Local / LAN addresses -> Edge (fast local/dev/router access)
            if (IsPrivateOrLocalHost(host))
            {
                reason = "local_lan";
                return "edge";
            }

            // 2. Explicit foreign list (takes priority for explicit foreign domains even if ending ambiguously)
            if (HostMatchesList(host, _foreignSuffixes))
            {
                reason = "foreign_domain";
                return "chrome";
            }

            // 3. Explicit domestic list or .cn TLD -> Edge
            if (host.EndsWith(".cn", StringComparison.OrdinalIgnoreCase) || HostMatchesList(host, _domesticSuffixes))
            {
                reason = "domestic_domain";
                return "edge";
            }

            // 4. Parent calling app hint for unlisted/shortlink domains
            if (!string.IsNullOrEmpty(parentProc))
            {
                foreach (string app in _foreignApps)
                {
                    if (parentProc.IndexOf(app, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        reason = "foreign_app:" + parentProc;
                        return "chrome";
                    }
                }
                foreach (string app in _domesticApps)
                {
                    if (parentProc.IndexOf(app, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        reason = "domestic_app:" + parentProc;
                        return "edge";
                    }
                }
            }

            // 5. Default fallback (unlisted non-.cn international sites -> Chrome)
            reason = "default_fallback";
            return _defaultBrowser;
        }

        [STAThread]
        public static int Main(string[] args)
        {
            LoadRules();

            // Self-test mode:
            //   SmartBrowserRouter.exe --test                      (built-in routing test suite)
            //   SmartBrowserRouter.exe --test <url> [fakeParent]   (single-URL routing check)
            if (args.Length >= 1 && string.Equals(args[0], "--test", StringComparison.OrdinalIgnoreCase))
            {
                if (args.Length >= 2)
                {
                    string testUrl = args[1];
                    string fakeParent = args.Length >= 3 ? args[2].ToLowerInvariant() : "";
                    string why;
                    string target = DecideBrowser(testUrl, fakeParent, out why);
                    Console.WriteLine(target.ToUpperInvariant() + " | reason=" + why + " | url=" + testUrl);
                    return 0;
                }

                var cases = new[]
                {
                    new[] { "https://github.com/CNJXDY/GlassDesktop-Suite", "", "chrome" },
                    new[] { "https://www.google.com/search?q=glass", "", "chrome" },
                    new[] { "https://www.bilibili.com/video/BV1xx", "", "edge" },
                    new[] { "https://www.zhihu.com/question/123", "", "edge" },
                    new[] { "http://127.0.0.1:8080/health", "", "edge" },
                    new[] { "https://example.org/doc", "wechat", "edge" },
                    new[] { "https://example.org/doc", "discord", "chrome" }
                };
                int failed = 0;
                foreach (var c in cases)
                {
                    string why;
                    string actual = DecideBrowser(c[0], c[1], out why);
                    bool ok = string.Equals(actual, c[2], StringComparison.OrdinalIgnoreCase);
                    if (!ok) failed++;
                    Console.WriteLine(string.Format("[{0}] {1} (parent={2}) -> {3} (expected={4}, reason={5})",
                        ok ? "PASS" : "FAIL", c[0], string.IsNullOrEmpty(c[1]) ? "-" : c[1],
                        actual.ToUpperInvariant(), c[2].ToUpperInvariant(), why));
                }
                Console.WriteLine(string.Format("Summary: {0}/{1} passed", cases.Length - failed, cases.Length));
                return failed == 0 ? 0 : 1;
            }

            string url = "";
            foreach (string a in args)
            {
                if (!string.IsNullOrWhiteSpace(a) && !a.StartsWith("-"))
                {
                    url = a;
                    break;
                }
            }

            string parentProc = GetParentProcessName();
            string reason;
            string browser = DecideBrowser(url, parentProc, out reason);

            string exe = (browser == "edge") ? _edgeExe : _chromeExe;
            if (!File.Exists(exe))
            {
                exe = File.Exists(_chromeExe) ? _chromeExe : _edgeExe;
            }

            WriteLog(string.Format("[{0}] ({1}, parent={2}) -> {3}", browser.ToUpperInvariant(), reason, string.IsNullOrEmpty(parentProc) ? "-" : parentProc, url));

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = string.IsNullOrEmpty(url) ? "" : ("\"" + url.Replace("\"", "\\\"") + "\""),
                    UseShellExecute = false
                };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                WriteLog("LAUNCH_ERROR: " + ex.Message);
            }
            return 0;
        }
    }
}
