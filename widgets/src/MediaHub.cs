using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace GlassDesktop
{
    public sealed class MediaSnapshot
    {
        public bool HasSession;
        public bool IsPlaying;
        public string SourceTag = "IDLE";
        public string SourceKind = "None";
        public string SourceAppId = "";
        public string Title = "";
        public string Artist = "";
        public string Album = "";
        public double PositionSec = 0;
        public double DurationSec = 0;
        public string CoverKey = "";
        public string CoverUrl = "";
        public byte[] CoverBytes = null;
    }

    public static class MediaHub
    {
        private static string ResolveFoliaConfigPath()
        {
            string envPath = Environment.GetEnvironmentVariable("FOLIA_CONFIG_PATH");
            if (!string.IsNullOrEmpty(envPath) && File.Exists(envPath)) return envPath;
            try
            {
                foreach (var p in Process.GetProcessesByName("Folia"))
                {
                    try
                    {
                        string exe = p.MainModule != null ? p.MainModule.FileName : "";
                        string dir = string.IsNullOrEmpty(exe) ? "" : Path.GetDirectoryName(exe);
                        if (!string.IsNullOrEmpty(dir))
                        {
                            string cfg = Path.Combine(dir, @"UserData\config.json");
                            if (File.Exists(cfg)) return cfg;
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
            catch { }
            string[] fallbacks =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Folia\UserData\config.json"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Folia\UserData\config.json")
            };
            foreach (string f in fallbacks) { if (File.Exists(f)) return f; }
            return "";
        }
        private static string FoliaConfigPath { get { return ResolveFoliaConfigPath(); } }
        private static readonly object Sync = new object();

        private static Thread _foliaThread;
        private static Thread _smtcThread;
        private static volatile bool _stop = false;
        private static bool _started = false;

        // Event signal to wake SMTC worker immediately on WinRT change callbacks
        private static readonly AutoResetEvent _smtcWake = new AutoResetEvent(true);

        // Folia SSE feed state
        private static string _foliaSong = "";
        private static string _foliaArtist = "";
        private static string _foliaAlbum = "";
        private static string _foliaCoverUrl = "";
        private static string _foliaState = "";
        private static double _foliaPos = 0;
        private static double _foliaDur = 0;
        private static DateTime _foliaUpdated = DateTime.MinValue;
        private static int _stagePort = 32107;
        private static string _stageToken = null;

        // SMTC state (event-driven + lightweight timeline extrapolation)
        private static GlobalSystemMediaTransportControlsSessionManager _smtcMgr;
        private static GlobalSystemMediaTransportControlsSession _smtcSession;
        private static string _smtcAppId = "";
        private static string _smtcFriendlyApp = "";
        private static string _smtcTitle = "";
        private static string _smtcArtist = "";
        private static string _smtcAlbum = "";
        private static bool _smtcPlaying = false;
        private static double _smtcBasePos = 0;
        private static double _smtcDur = 0;
        private static DateTimeOffset _smtcTimelineRef = DateTimeOffset.MinValue;
        private static string _smtcCoverKey = "";
        private static byte[] _smtcCoverBytes = null;

        [DllImport("user32.dll")]
        private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll", EntryPoint = "ShowWindow")]
        private static extern bool ShowWindowNative(IntPtr hWnd, int cmd);

        [DllImport("user32.dll", EntryPoint = "SetForegroundWindow")]
        private static extern bool SetForegroundNative(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string cls, string title);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        // Native Windows Core Audio COM interfaces for exact master volume & mute control (zero extra dependencies!)
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            int OpenPropertyStore(int stgmAccess, out IPropertyStore ppProperties);
            int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            int GetState(out int pdwState);
        }

        [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPropertyStore
        {
            int GetCount(out uint cProps);
            int GetAt(uint iProp, out PROPERTYKEY pkey);
            int GetValue(ref PROPERTYKEY key, out PROPVARIANT pv);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

        [StructLayout(LayoutKind.Explicit, Size = 24)]
        private struct PROPVARIANT
        {
            [FieldOffset(0)] public ushort vt;
            [FieldOffset(8)] public IntPtr pwszVal;
        }

        [DllImport("ole32.dll")]
        private static extern int PropVariantClear(ref PROPVARIANT pvar);

        private static PROPERTYKEY PKEY_DeviceDesc = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 2 };
        private static PROPERTYKEY PKEY_FriendlyName = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
        private static string _cachedAudioDevice = "扬声器";
        private static DateTime _lastAudioDevCheckUtc = DateTime.MinValue;

        public static string GetDefaultOutputDeviceName()
        {
            if ((DateTime.UtcNow - _lastAudioDevCheckUtc).TotalSeconds < 3) return _cachedAudioDevice;
            _lastAudioDevCheckUtc = DateTime.UtcNow;
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            IPropertyStore store = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorCom());
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) == 0 && device != null)
                {
                    if (device.OpenPropertyStore(0 /* STGM_READ */, out store) == 0 && store != null)
                    {
                        PROPVARIANT pv;
                        if (store.GetValue(ref PKEY_DeviceDesc, out pv) == 0)
                        {
                            try
                            {
                                if (pv.vt == 31 && pv.pwszVal != IntPtr.Zero)
                                {
                                    string name = (Marshal.PtrToStringUni(pv.pwszVal) ?? "").Trim();
                                    if (!string.IsNullOrEmpty(name)) { _cachedAudioDevice = name; return _cachedAudioDevice; }
                                }
                            }
                            finally { PropVariantClear(ref pv); }
                        }
                        if (store.GetValue(ref PKEY_FriendlyName, out pv) == 0)
                        {
                            try
                            {
                                if (pv.vt == 31 && pv.pwszVal != IntPtr.Zero)
                                {
                                    string name = (Marshal.PtrToStringUni(pv.pwszVal) ?? "").Trim();
                                    if (!string.IsNullOrEmpty(name)) { _cachedAudioDevice = name; return _cachedAudioDevice; }
                                }
                            }
                            finally { PropVariantClear(ref pv); }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (store != null) try { Marshal.ReleaseComObject(store); } catch { }
                if (device != null) try { Marshal.ReleaseComObject(device); } catch { }
                if (enumerator != null) try { Marshal.ReleaseComObject(enumerator); } catch { }
            }
            return _cachedAudioDevice;
        }

        public static void SetMasterVolumePercent(int pct)
        {
            int clamped = Math.Max(0, Math.Min(100, pct));
            var ep = TryGetEndpointVolume();
            if (ep == null) return;
            try
            {
                Guid ctx = Guid.Empty;
                if (clamped > 0) ep.SetMute(false, ref ctx);
                ep.SetMasterVolumeLevelScalar(clamped / 100.0f, ref ctx);
            }
            catch { }
            finally { try { Marshal.ReleaseComObject(ep); } catch { } }
        }

        public static void OpenSystemMediaPlayer()
        {
            try { Process.Start(new ProcessStartInfo("mswindowsmusic:") { UseShellExecute = true }); }
            catch { }
        }

        public static void OpenSenaryAudio()
        {
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\SenaryTechnologyLimited.SenarySmartAudio_dqz7eftfn33jw!SenaryAudioApp") { UseShellExecute = true });
            }
            catch { }
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out uint pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        private static readonly Guid IID_IAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");

        private static IAudioEndpointVolume TryGetEndpointVolume()
        {
            IMMDeviceEnumerator enumerator = null;
            IMMDevice device = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorCom());
                if (enumerator.GetDefaultAudioEndpoint(0 /* eRender */, 1 /* eMultimedia */, out device) != 0 || device == null)
                    return null;
                Guid iid = IID_IAudioEndpointVolume;
                object obj;
                if (device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out obj) != 0 || obj == null)
                    return null;
                return (IAudioEndpointVolume)obj;
            }
            catch { return null; }
            finally
            {
                if (device != null) try { Marshal.ReleaseComObject(device); } catch { }
                if (enumerator != null) try { Marshal.ReleaseComObject(enumerator); } catch { }
            }
        }

        public static bool GetMasterVolume(out int percent, out bool muted)
        {
            percent = 50;
            muted = false;
            var ep = TryGetEndpointVolume();
            if (ep == null) return false;
            try
            {
                float scalar;
                bool m;
                ep.GetMasterVolumeLevelScalar(out scalar);
                ep.GetMute(out m);
                percent = (int)Math.Round(Math.Max(0f, Math.Min(1f, scalar)) * 100f);
                muted = m;
                return true;
            }
            catch { return false; }
            finally { try { Marshal.ReleaseComObject(ep); } catch { } }
        }

        public static bool ToggleMute(out int percent, out bool muted)
        {
            percent = 50;
            muted = false;
            var ep = TryGetEndpointVolume();
            if (ep == null) return false;
            try
            {
                bool cur;
                float scalar;
                ep.GetMute(out cur);
                Guid ctx = Guid.Empty;
                ep.SetMute(!cur, ref ctx);
                ep.GetMasterVolumeLevelScalar(out scalar);
                percent = (int)Math.Round(Math.Max(0f, Math.Min(1f, scalar)) * 100f);
                muted = !cur;
                return true;
            }
            catch { return false; }
            finally { try { Marshal.ReleaseComObject(ep); } catch { } }
        }

        public static void OpenVolumeMixer()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true }); }
            catch { try { Process.Start("SndVol.exe"); } catch { } }
        }

        public static void OpenSoundSettings()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
            catch { }
        }

        public static void TrimWorkingSet()
        {
            try
            {
                GC.Collect(2, GCCollectionMode.Optimized, false);
                SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        private static bool IsFoliaRunning()
        {
            if (FindWindow(null, "Folia") != IntPtr.Zero) return true;
            try
            {
                Process[] list = Process.GetProcessesByName("Folia");
                bool found = list.Length > 0;
                foreach (var p in list) { try { p.Dispose(); } catch { } }
                return found;
            }
            catch { return false; }
        }

        public static void Start()
        {
            if (_started) return;
            _started = true;
            _stop = false;
            LoadFoliaStageConfig();

            _foliaThread = new Thread(FoliaLoop) { IsBackground = true, Name = "FoliaSseWorker" };
            _foliaThread.Start();

            _smtcThread = new Thread(SmtcEventDrivenLoop) { IsBackground = true, Name = "SmtcEventWorker" };
            _smtcThread.Start();
        }

        public static void Stop()
        {
            _stop = true;
            try { _smtcWake.Set(); } catch { }
        }

        public static void AdjustSystemVolume(int deltaSteps)
        {
            var ep = TryGetEndpointVolume();
            if (ep != null)
            {
                try
                {
                    float scalar;
                    ep.GetMasterVolumeLevelScalar(out scalar);
                    float next = Math.Max(0f, Math.Min(1f, scalar + (deltaSteps * 0.02f)));
                    Guid ctx = Guid.Empty;
                    ep.SetMute(false, ref ctx);
                    ep.SetMasterVolumeLevelScalar(next, ref ctx);
                    return;
                }
                catch { }
                finally { try { Marshal.ReleaseComObject(ep); } catch { } }
            }
            byte vk = deltaSteps > 0 ? (byte)0xAF /* VK_VOLUME_UP */ : (byte)0xAE /* VK_VOLUME_DOWN */;
            int steps = Math.Min(5, Math.Abs(deltaSteps));
            for (int i = 0; i < steps; i++)
            {
                keybd_event(vk, 0, 0, UIntPtr.Zero);
                keybd_event(vk, 0, 2, UIntPtr.Zero);
            }
        }

        private static void LoadFoliaStageConfig()
        {
            try
            {
                string cfgPath = FoliaConfigPath;
                if (string.IsNullOrEmpty(cfgPath) || !File.Exists(cfgPath)) return;
                string raw = File.ReadAllText(cfgPath, Encoding.UTF8);
                var mPort = Regex.Match(raw, "\"STAGE_API_PORT\"\\s*:\\s*([0-9]+)");
                if (mPort.Success) int.TryParse(mPort.Groups[1].Value, out _stagePort);
                var mEn = Regex.Match(raw, "\"STAGE_MODE_ENABLED\"\\s*:\\s*(true|false)", RegexOptions.IgnoreCase);
                if (mEn.Success && string.Equals(mEn.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase))
                {
                    var mTok = Regex.Match(raw, "\"STAGE_API_TOKEN\"\\s*:\\s*\"([^\"]+)\"");
                    if (mTok.Success) _stageToken = mTok.Groups[1].Value;
                }
            }
            catch { }
        }

        private static string Unescape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Regex.Unescape(s); } catch { return s; }
        }

        private static string MatchJson(string text, string pattern)
        {
            var m = Regex.Match(text, pattern);
            return m.Success ? Unescape(m.Groups[1].Value) : "";
        }

        private static void FoliaLoop()
        {
            while (!_stop)
            {
                try
                {
                    // Zero network overhead when Folia.exe is not even running!
                    if (!IsFoliaRunning())
                    {
                        Thread.Sleep(10000);
                        continue;
                    }

                    string token = null;
                    var healthReq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:32108/obs/health");
                    healthReq.Timeout = 2000;
                    using (var hResp = healthReq.GetResponse())
                    using (var hReader = new StreamReader(hResp.GetResponseStream(), Encoding.UTF8))
                    {
                        token = MatchJson(hReader.ReadToEnd(), "\"token\"\\s*:\\s*\"([^\"]+)\"");
                    }

                    if (string.IsNullOrEmpty(token))
                    {
                        Thread.Sleep(4000);
                        continue;
                    }

                    var sseReq = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:32108/obs/events?token=" + token);
                    sseReq.Timeout = 8000;
                    sseReq.ReadWriteTimeout = 60000;
                    using (var resp = sseReq.GetResponse())
                    using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string evt = "";
                        string line;
                        while (!_stop && (line = reader.ReadLine()) != null)
                        {
                            if (line.StartsWith("event:")) evt = line.Substring(6).Trim();
                            else if (line.StartsWith("data:"))
                            {
                                string data = line.Substring(5).Trim();
                                lock (Sync)
                                {
                                    if (evt == "config")
                                    {
                                        _foliaSong = MatchJson(data, "\"song\":\\{\"id\":\"[^\"]*\",\"name\":\"((?:\\\\.|[^\"])*)\"");
                                        _foliaArtist = MatchJson(data, "\"songArtist\":\"((?:\\\\.|[^\"])*)\"");
                                        _foliaAlbum = MatchJson(data, "\"songAlbum\":\"((?:\\\\.|[^\"])*)\"");
                                        _foliaCoverUrl = MatchJson(data, "\"coverUrl\":\"((?:\\\\.|[^\"])*)\"");
                                        _foliaUpdated = DateTime.Now;
                                    }
                                    else if (evt == "clock")
                                    {
                                        double v;
                                        var m1 = Regex.Match(data, "\"currentTime\":([0-9.]+)");
                                        if (m1.Success && double.TryParse(m1.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                                            _foliaPos = v;
                                        var m2 = Regex.Match(data, "\"duration\":([0-9.]+)");
                                        if (m2.Success && double.TryParse(m2.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                                            _foliaDur = v;
                                        _foliaState = MatchJson(data, "\"playerState\":\"([A-Za-z]+)\"");
                                        _foliaUpdated = DateTime.Now;
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                    Thread.Sleep(4000);
                }
            }
        }

        private static string FriendlyAppName(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return "系统媒体";
            string low = appId.ToLowerInvariant();
            if (low.Contains("folia")) return "Folia";
            if (low.Contains("msedge") || low.Contains("edge")) return "Edge";
            if (low.Contains("chrome")) return "Chrome";
            if (low.Contains("soda") || low.Contains("qishui") || low.Contains("汽水")) return "汽水音乐";
            if (low.Contains("kugou") || low.Contains("酷狗")) return "酷狗音乐";
            if (low.Contains("cloudmusic") || low.Contains("netease")) return "网易云音乐";
            if (low.Contains("qqmusic")) return "QQ音乐";
            if (low.Contains("bilibili") || low.Contains("哔哩")) return "哔哩哔哩";
            if (low.Contains("douyin") || low.Contains("抖音")) return "抖音";
            if (low.Contains("spotify")) return "Spotify";
            string name = Path.GetFileNameWithoutExtension(appId);
            if (name.Contains("!")) name = name.Substring(name.LastIndexOf('!') + 1);
            return string.IsNullOrEmpty(name) ? "系统媒体" : name;
        }

        private static T AwaitWinRt<T>(IAsyncOperation<T> op, int timeoutMs = 4000)
        {
            if (op == null) return default(T);
            if (op.Status == AsyncStatus.Completed) return op.GetResults();
            using (var ev = new ManualResetEventSlim(false))
            {
                op.Completed = (info, status) => { try { ev.Set(); } catch { } };
                if (op.Status != AsyncStatus.Started) ev.Set();
                ev.Wait(timeoutMs);
            }
            if (op.Status == AsyncStatus.Completed) return op.GetResults();
            return default(T);
        }

        private static byte[] ReadThumbnailBytes(IRandomAccessStreamReference thumbRef)
        {
            if (thumbRef == null) return null;
            try
            {
                using (IRandomAccessStreamWithContentType winrtStream = AwaitWinRt(thumbRef.OpenReadAsync(), 3000))
                {
                    if (winrtStream == null || winrtStream.Size == 0 || winrtStream.Size > 15 * 1024 * 1024) return null;
                    uint len = (uint)winrtStream.Size;
                    using (var reader = new DataReader(winrtStream))
                    {
                        uint loaded = AwaitWinRt(reader.LoadAsync(len), 3000);
                        if (loaded == 0) return null;
                        byte[] buf = new byte[loaded];
                        reader.ReadBytes(buf);
                        return buf;
                    }
                }
            }
            catch { return null; }
        }

        private static GlobalSystemMediaTransportControlsSession _subscribedSession = null;

        private static void OnSmtcChanged(object sender, object args)
        {
            try { _smtcWake.Set(); } catch { }
        }

        private static void AttachSessionEvents(GlobalSystemMediaTransportControlsSession sess)
        {
            if (ReferenceEquals(_subscribedSession, sess)) return;
            if (_subscribedSession != null)
            {
                try
                {
                    _subscribedSession.MediaPropertiesChanged -= OnSmtcChanged;
                    _subscribedSession.PlaybackInfoChanged -= OnSmtcChanged;
                    _subscribedSession.TimelinePropertiesChanged -= OnSmtcChanged;
                }
                catch { }
                _subscribedSession = null;
            }
            if (sess != null)
            {
                try
                {
                    sess.MediaPropertiesChanged += OnSmtcChanged;
                    sess.PlaybackInfoChanged += OnSmtcChanged;
                    sess.TimelinePropertiesChanged += OnSmtcChanged;
                    _subscribedSession = sess;
                }
                catch { }
            }
        }

        private static void SmtcEventDrivenLoop()
        {
            while (!_stop)
            {
                bool activeNow = false;
                try
                {
                    if (_smtcMgr == null)
                    {
                        _smtcMgr = AwaitWinRt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 4000);
                        if (_smtcMgr != null)
                        {
                            try
                            {
                                _smtcMgr.CurrentSessionChanged += OnSmtcChanged;
                                _smtcMgr.SessionsChanged += OnSmtcChanged;
                            }
                            catch { }
                        }
                    }

                    if (_smtcMgr != null)
                    {
                        GlobalSystemMediaTransportControlsSession best = null;
                        IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions = _smtcMgr.GetSessions();
                        if (sessions != null)
                        {
                            foreach (var s in sessions)
                            {
                                try
                                {
                                    var pb = s.GetPlaybackInfo();
                                    if (pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                                    {
                                        best = s;
                                        break;
                                    }
                                }
                                catch { }
                            }
                        }
                        if (best == null) best = _smtcMgr.GetCurrentSession();
                        AttachSessionEvents(best);

                        if (best == null)
                        {
                            lock (Sync)
                            {
                                _smtcSession = null;
                                _smtcTitle = "";
                                _smtcPlaying = false;
                                _smtcCoverKey = "";
                                _smtcCoverBytes = null;
                            }
                        }
                        else
                        {
                            string appId = best.SourceAppUserModelId ?? "";
                            var pb = best.GetPlaybackInfo();
                            bool playing = pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                            activeNow = playing;

                            var props = AwaitWinRt(best.TryGetMediaPropertiesAsync(), 2500);
                            string title = props != null ? (props.Title ?? "").Trim() : "";
                            string artist = props != null ? (props.Artist ?? "").Trim() : "";
                            string album = props != null ? (props.AlbumTitle ?? "").Trim() : "";

                            double basePos = 0, dur = 0;
                            DateTimeOffset tlRef = DateTimeOffset.MinValue;
                            try
                            {
                                var tl = best.GetTimelineProperties();
                                if (tl != null)
                                {
                                    dur = Math.Max(0, (tl.EndTime - tl.StartTime).TotalSeconds);
                                    basePos = Math.Max(0, (tl.Position - tl.StartTime).TotalSeconds);
                                    tlRef = tl.LastUpdatedTime;
                                }
                            }
                            catch { }

                            string newKey = appId + "|" + title + "|" + artist + "|" + album;
                            byte[] coverBytes = null;
                            bool needThumb = false;
                            lock (Sync) { needThumb = (newKey != _smtcCoverKey) && !string.IsNullOrEmpty(title); }
                            if (needThumb && props != null && props.Thumbnail != null)
                            {
                                coverBytes = ReadThumbnailBytes(props.Thumbnail);
                            }

                            lock (Sync)
                            {
                                _smtcSession = best;
                                _smtcAppId = appId;
                                _smtcFriendlyApp = FriendlyAppName(appId);
                                _smtcTitle = title;
                                _smtcArtist = artist;
                                _smtcAlbum = album;
                                _smtcPlaying = playing;
                                _smtcBasePos = basePos;
                                _smtcDur = dur;
                                _smtcTimelineRef = tlRef;
                                if (needThumb)
                                {
                                    _smtcCoverKey = newKey;
                                    _smtcCoverBytes = coverBytes;
                                }
                                else if (string.IsNullOrEmpty(title))
                                {
                                    _smtcCoverKey = "";
                                    _smtcCoverBytes = null;
                                }
                            }
                        }
                    }
                }
                catch
                {
                    AttachSessionEvents(null);
                    _smtcMgr = null;
                }

                // Event-driven sleep: wakes instantly (<50ms) when song/play state changes;
                // otherwise sleeps 8s when idle or 4s while playing (position is smoothly extrapolated in GetSnapshot).
                _smtcWake.WaitOne(activeNow ? 4000 : 8000);
            }
        }

        public static MediaSnapshot GetSnapshot()
        {
            lock (Sync)
            {
                bool foliaFresh = _foliaUpdated != DateTime.MinValue && (DateTime.Now - _foliaUpdated).TotalSeconds < 12 && !string.IsNullOrEmpty(_foliaSong);
                bool foliaPlaying = foliaFresh && string.Equals(_foliaState, "PLAYING", StringComparison.OrdinalIgnoreCase);
                bool hasSmtc = _smtcSession != null && !string.IsNullOrEmpty(_smtcTitle);

                bool useFolia = foliaPlaying || (!(_smtcPlaying && hasSmtc) && foliaFresh);

                if (useFolia)
                {
                    return new MediaSnapshot
                    {
                        HasSession = true,
                        IsPlaying = foliaPlaying,
                        SourceTag = "FOLIA MUSIC",
                        SourceKind = "Folia",
                        SourceAppId = "Folia",
                        Title = _foliaSong,
                        Artist = string.IsNullOrEmpty(_foliaArtist) ? "Folia · 本地音乐" : _foliaArtist,
                        Album = string.IsNullOrEmpty(_foliaAlbum) ? "Folia" : _foliaAlbum,
                        PositionSec = _foliaPos,
                        DurationSec = _foliaDur,
                        CoverKey = "url:" + _foliaCoverUrl,
                        CoverUrl = _foliaCoverUrl,
                        CoverBytes = null
                    };
                }

                if (hasSmtc)
                {
                    double livePos = _smtcBasePos;
                    if (_smtcPlaying && _smtcTimelineRef != DateTimeOffset.MinValue)
                    {
                        double elapsed = (DateTimeOffset.Now - _smtcTimelineRef).TotalSeconds;
                        if (elapsed > 0 && elapsed < 3600)
                            livePos = _smtcDur > 0 ? Math.Min(_smtcDur, _smtcBasePos + elapsed) : (_smtcBasePos + elapsed);
                    }
                    return new MediaSnapshot
                    {
                        HasSession = true,
                        IsPlaying = _smtcPlaying,
                        SourceTag = "SMTC · " + _smtcFriendlyApp.ToUpperInvariant(),
                        SourceKind = "SMTC",
                        SourceAppId = _smtcAppId,
                        Title = _smtcTitle,
                        Artist = string.IsNullOrEmpty(_smtcArtist) ? _smtcFriendlyApp : _smtcArtist,
                        Album = _smtcAlbum,
                        PositionSec = livePos,
                        DurationSec = _smtcDur,
                        CoverKey = "bytes:" + _smtcCoverKey,
                        CoverUrl = "",
                        CoverBytes = _smtcCoverBytes
                    };
                }

                return new MediaSnapshot { HasSession = false, IsPlaying = false };
            }
        }

        public static BitmapImage LoadCoverBitmap(MediaSnapshot snap)
        {
            if (snap == null) return null;
            try
            {
                if (snap.CoverBytes != null && snap.CoverBytes.Length > 0)
                {
                    using (var ms = new MemoryStream(snap.CoverBytes))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 128;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        return bmp;
                    }
                }
                if (!string.IsNullOrEmpty(snap.CoverUrl))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(snap.CoverUrl);
                    bmp.DecodePixelWidth = 128;
                    bmp.CacheOption = BitmapCacheOption.OnDemand;
                    bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    bmp.EndInit();
                    return bmp;
                }
            }
            catch { }
            return null;
        }

        private static bool TryFoliaStageControl(string action)
        {
            if (string.IsNullOrEmpty(_stageToken)) LoadFoliaStageConfig();
            if (string.IsNullOrEmpty(_stageToken)) return false;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + _stagePort + "/stage/player/control");
                req.Method = "POST";
                req.Timeout = 2000;
                req.ContentType = "application/json";
                req.Headers["Authorization"] = "Bearer " + _stageToken;
                byte[] body = Encoding.UTF8.GetBytes("{\"action\":\"" + action + "\"}");
                req.ContentLength = body.Length;
                using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                using (req.GetResponse()) { }
                return true;
            }
            catch { return false; }
        }

        private static void PressMediaKey(byte vk)
        {
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            Thread.Sleep(40);
            keybd_event(vk, 0, 2, UIntPtr.Zero);
        }

        public static void Control(string action)
        {
            Task.Run(() =>
            {
                var snap = GetSnapshot();
                if (snap.SourceKind == "Folia")
                {
                    string foliaAct = action == "toggle" ? (snap.IsPlaying ? "pause" : "resume") : action;
                    if (TryFoliaStageControl(foliaAct)) return;
                }
                else if (snap.SourceKind == "SMTC")
                {
                    GlobalSystemMediaTransportControlsSession sess;
                    lock (Sync) { sess = _smtcSession; }
                    if (sess != null)
                    {
                        try
                        {
                            if (action == "prev") { AwaitWinRt(sess.TrySkipPreviousAsync(), 1500); _smtcWake.Set(); return; }
                            if (action == "next") { AwaitWinRt(sess.TrySkipNextAsync(), 1500); _smtcWake.Set(); return; }
                            if (action == "toggle") { AwaitWinRt(sess.TryTogglePlayPauseAsync(), 1500); _smtcWake.Set(); return; }
                        }
                        catch { }
                    }
                }

                if (!snap.HasSession && action == "toggle")
                {
                    OpenSourcePlayer();
                    return;
                }
                byte vk = action == "prev" ? (byte)0xB1 : (action == "next" ? (byte)0xB0 : (byte)0xB3);
                PressMediaKey(vk);
                _smtcWake.Set();
            });
        }

        public static void OpenSourcePlayer()
        {
            var snap = GetSnapshot();
            if (snap.SourceKind == "SMTC" && !string.IsNullOrEmpty(snap.SourceAppId) && snap.SourceAppId.IndexOf("folia", StringComparison.OrdinalIgnoreCase) < 0)
            {
                string procGuess = Path.GetFileNameWithoutExtension(snap.SourceAppId);
                try
                {
                    Process[] procs = Process.GetProcessesByName(procGuess);
                    bool activated = false;
                    foreach (var p in procs)
                    {
                        try
                        {
                            if (!activated && p.MainWindowHandle != IntPtr.Zero)
                            {
                                ShowWindowNative(p.MainWindowHandle, 9);
                                SetForegroundNative(p.MainWindowHandle);
                                activated = true;
                            }
                        }
                        catch { }
                        finally { try { p.Dispose(); } catch { } }
                    }
                    if (activated) return;
                }
                catch { }
            }

            string launcher = Path.Combine(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), "GlassLauncher.exe");
            if (File.Exists(launcher))
            {
                try { Process.Start(new ProcessStartInfo(launcher, "--folia") { UseShellExecute = false, CreateNoWindow = true }); }
                catch { }
            }
        }
    }
}
