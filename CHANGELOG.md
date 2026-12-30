# Changelog

## [v3.3.0] - 2026-12-30 — Hardened GlassClip v3.3, Telemetry-Tuned SmartRamGuard v1.2 & Auto Log Rotation
### Added
- **`GlassClip` v3.3 (informed by 11 days of daily use)**:
  - Atomic `File.Replace` persistence with automatic 1-generation `clips.json.bak` backup & recovery in `LoadClips()`.
  - Increased history capacity from `40` → **`60`** entries.
  - Added clickable / `Tab`-cycled **`全部 / ★ 置顶`** filter pill, search clear **`×`** button, full-text hover **`ToolTip`** preview (up to 600 chars), and **`Ctrl+Enter`** copy-without-paste mode (with `DynamicIsland` toast feedback).
- **Automatic 32 KB Log Rotation**:
  - `DynamicIsland` (`Island.log`), `GlassLauncher` (`StartupCheck.log`), and `GlassPulse` (`FoliaPulse.log`) now auto-trim logs exceeding 32 KB down to the newest 120 lines.

### Improved
- **`SmartRamGuard` v1.2 (11-day telemetry tuned)**:
  - Added Android emulator processes (`dnplayer`, `Ld9BoxHeadless`) to the game-safe exclusion list alongside `VALORANT-Win64-Shipping`.
  - Automatic Tier 1 trimming now skips idle widget page-outs when `FreeRAM >= 5.0 GB` (zero unnecessary wake-up stutter when RAM is abundant; `--force` still always trims both tiers).
- **`DynamicIsland` v3.3**: updated legacy footer/startup/toast version strings (`v2.8`/`v2.1` → `v3.3`).
- **`GlassClip` v3.3**: arrow-key navigation now calls `UpdateSelectionHighlight()` instead of rebuilding the whole visual tree per keypress.

## [v3.2.0] - 2026-12-19 — Zero-Polling Cross-Widget Coordination Bus, Zen Wallpaper Mode & One-Click Arrange
### Added
- **Zero-Polling Shared State Bus (`desktop-mode.json`, `focus-state.json`, `focus-request.json`)**:
  - Event-driven `FileSystemWatcher` + atomic `File.Replace` updates coordinate all 7 widgets instantaneously with 0% idle polling overhead.
- **Zen Wallpaper Mode (`纯净赏画模式`) & Global Layout Controls (`GlassLauncher --zen / --arrange / --lock-all / --unlock-all`)**:
  - New `桌面协调与模式 ▸` submenu on `DynamicIsland`: fade out `GlassClock`, `GlassPulse`, `GlassNotes`, `GlassStats`, and `GlassFocus` with OS-level click-through (`WS_EX_TRANSPARENT`) so clicks reach the live Guofeng wallpaper directly (Kongming lanterns, meteors, petals, ripples).
  - One-click **Arrange All** resets every running widget back to symmetrical non-overlapping golden-ratio positions; **Lock/Unlock All** propagates cleanly across all widgets via sequence counter (`lockSeq`) without clobbering later individual edits.
- **Task-Linked Pomodoro (`GlassFocus` ⇄ `GlassNotes` ⇄ `DynamicIsland`)**:
  - `GlassFocus` v3.2 uses a drift-free wall-clock timer (`_endUtc`), binds pending `notes.json` items from its context menu or via `GlassNotes` hover `▶` button, highlights active focused items in `GlassNotes` with warm-gold `▸`, streams a live warm-gold countdown capsule straight into `DynamicIsland` when no media is playing, and displays a clickable `✓ 标记墨笺「...」已完成` completion link.
- **`GlassClip` → `GlassNotes` Bridge**:
  - Click `箋` on any clipboard history entry in `GlassClip` to atomically save it as a new pending task in `GlassNotes` with a confirmation toast in `DynamicIsland`.

### Fixed
- **`GlassNotes` v3.2**: clicking text no longer prematurely flips Done before a double-click inline edit (`○`/`✓` bullet toggles done, double-click text edits cleanly).
- **`GlassClip` v3.2**: unified `UpdateSelectionHighlight()` keeps keyboard arrow keys and mouse hover highlights 100% synchronized.
- Unified assembly versions across all 8 widget binaries to `3.2.0.0`.

## [v3.1.0] - 2026-12-17 — GlassClip Clipboard Hub, Zero-Jitter Stats Anchor, Tool Auto-Start Memory & Foreground Process-Group RAM Protection
### Added
- **`GlassClip` v3.1 (无边框墨匣剪贴板 · 全局热键 `Alt+Shift+V`)**:
  - Event-driven `AddClipboardFormatListener` (0% polling CPU) capturing up to 40 unique text clips plus unlimited pinned (`★`) snippets persisted to `clips.json`.
  - Respects Windows 11 privacy clipboard exclusion formats (`ExcludeClipboardContentFromMonitorProcessing`) so password managers are never recorded.
  - Instant cursor-anchored dark-ink popup with live keyword search, `↑/↓` + `Enter` or `1-9` quick-paste back into the previous foreground window, plus direct launch from `DynamicIsland` right-click menu (`GlassLauncher --clip`).
- **Auto-Start Preference Memory (`tools-config.json`)**:
  - `GlassLauncher --toggle notes|stats|clip` now persists each optional tool's ON/OFF preference to `tools-config.json`, so tools you intentionally close stay closed across reboots and re-deployments.

### Improved
- **`GlassStats` v3.1**: added pixel-locked **Right-Edge Anchor** (`RightAnchor`) so fluctuating network speeds never cause horizontal jitter, and fixed top-edge clamp (`Top >= 0`) so flush top-right placement persists cleanly across reboots.
- **`GlassNotes` v3.1**: double-click the `墨笺` header to smoothly collapse/expand, plus `Top >= 0` flush placement support.
- **`SmartRamGuard` v1.1**: upgraded foreground protection from single-PID to **full foreground `ProcessName` process-group protection** (skipping all sibling renderer/GPU/worker subprocesses of your active browser or Electron IDE), and added `GlassClip` (Tier 1) & `MiniMax Code` (Tier 2).

## [v3.0.0] - 2026-12-16 — Three New Native Zero-Border Desktop Tools (`GlassNotes`, `GlassStats`, `GlassFocus`)
### Added
- **`GlassNotes` v3.0 (无边框墨笺 · 桌面便签与待办)**:
  - Pure zero-border floating moonlight-pearl checklist perched cleanly in the upper-left negative space (`Left=46, Top=52`).
  - Click bullet/item to toggle done (`○` → `✓`), double-click text to edit inline, hover bottom hairline to quick-add (`Enter` saves to `notes.json`), pin-to-top (`↑`), delete (`×`), collapse to 1-line title, `Ctrl+Scroll` scale, drag & lock, unified dark-ink rounded `ContextMenu`.
- **`GlassStats` v3.0 (无边框硬件与网速极简浮标 · 原生 NVML 零子进程)**:
  - Pure zero-border upper-right telemetry ribbon displaying real-time Network Down/Up (`↓ MB/s · ↑ KB/s`), `CPU %`, `RAM Used/Total`, and NVIDIA `GPU Temp / Util / VRAM / Power` via **direct `nvml.dll` P/Invoke** (zero `nvidia-smi.exe` subprocesses, auto-hides GPU line cleanly on non-NVIDIA PCs).
  - Dynamic thermal/memory warning tint (amber/coral at high load or low RAM); click `RAM` to trigger `SmartRamGuard` gentle trim; click `CPU/GPU` to open Task Manager; 3 display modes (`详显 / 极简两行 / 纯网速`).
- **`GlassFocus` v3.0 (无边框专注番茄钟 · 按需呼出 · 联动灵动岛)**:
  - On-demand zero-border Pomodoro countdown (`25m / 45m / 5m / 15m`) with 2px warm-gold progress hairline, hover-revealed controls, click digits to start/pause, native completion chime, and live `DynamicIsland` toast notifications via `island-message.txt`.
- **Desktop Tools Control Submenu (`桌面工具（开启 / 关闭）▸`)**:
  - Added to `DynamicIsland` right-click menu with live running indicators (`●` / `○`) backed by `GlassLauncher.exe --toggle notes|stats|focus`.
  - Updated `SmartRamGuard` Tier 1 & `GlassLauncher` to cover all 6 desktop widgets (`9` native x64 binaries total).

## [v2.9.0 / Wallpaper v4.3] - 2026-12-16
### Added
- **Direct Wallpaper Picker Submenu (`切换动态壁纸 ▸`)** in both `DynamicIsland` and `GlassClock`: dynamically scans `wallpapers/*/LivelyInfo.json` on menu open, marks the active Lively wallpaper with `● `, and switches to any wallpaper in 1 click.
- **Dual-Sync Weather City Switcher (`实时气象城市（双端联动）▸`)** in `DynamicIsland`: 14 built-in Chinese cities (`长沙 / 北京 / 上海 / 广州 / 深圳 / 杭州 / 成都 / 武汉 / 西安 / 南京 / 重庆 / 苏州 / 厦门 / 青岛`); 1 click updates `weather-city.json`, refreshes `DynamicIsland`, and dispatches `--set-prop city=<城市>` to sync the live Guofeng wallpaper simultaneously.
- **Engineering & Release Scripts**:
  - `scripts/verify_all.ps1`: 1-command JSON validation, full 6-binary x64 build, `SmartBrowserRouter --test`, and privacy/portability audit.
  - `scripts/install_startup.ps1`: portable Windows login auto-start installer with `-Uninstall` rollback.
  - `scripts/package_release.ps1`: reproducible portable GitHub Release `.zip` + `SHA256SUMS.txt` packager.

### Improved
- **`guofeng-weather` v4.3**: startup `localStorage` cache restore now verifies `saved.cityLabel === config.city` to avoid stale-city flash after switching cities, and immediately updates the bottom-right calligraphy seal city label on `livelyPropertyListener('city', ...)`.
- **`DynamicIsland` v2.9**: dynamic `FindEverythingExe()` discovery with graceful toast fallback when Everything is not installed; weather refresh toast now reflects the active city name.
- **`GlassLauncher` v2.9**: safely quotes `setprop --property` assignments containing spaces.

## [v2.8.0 / Wallpaper v4.2] - 2026-12-16
### Added
- **Guofeng Live-Weather Wallpaper v4.2 (`guofeng-weather`)**:
  - Real-time Open-Meteo live weather sync (zero API key, 15-min refresh, 40+ built-in China city coordinates, `localStorage` instant cache).
  - Accurate 24 Chinese Solar Terms (`二十四节气`) & real astronomical lunar phase (`真实月相`) with seamless additive lighting.
  - Full-canvas desktop interactivity: click cliff pavilion to launch glowing Kongming sky lanterns (`孔明灯`), click night sky for wishing shooting stars (`许愿流星`), click plum branch for crimson blossom flurries (`落英缤纷`), click/glide ink lake for 3-ring perspective ripples (`水墨涟漪`), brush left bamboo to sway leaves.
  - Real inverted water reflection of the cliffside pavilion, warm lattice windows, swinging palace lanterns, and arching pine.
- **GlassWidgets v2.8 (Pure Zero-Border Native x64)**:
  - Unified dark-ink rounded borderless `ContextMenu` + dark submenu popup style across `GlassClock`, `GlassPulse`, and `DynamicIsland` (fixes Windows 11 Light Mode Aero2 white submenu conflict).
  - `GlassClock v2.7`: Chinese poetic couplets (`国风雅句模式`, double-click to cycle), `Ctrl+Scroll` centered aspect-locked resize, ±18px magnetic horizontal center snap, right-click live Guofeng weather/time switcher via Lively CLI `setprop`.
  - `DynamicIsland v2.8`: 145ms hover-intent dwell + 280ms leave grace, clickable Weather tile (force refresh) & System tile (Task Manager), Control Center `意境` weather cycler & `秒搜` (Everything) launcher, portable `weather-city.json` support.
  - `GlassPulse v2.8`: zero-border idle layout (no dark cover box or circular play box), smooth equalizer settle on pause, hover-thickened volume track, right-click quick volume presets, magnetic center snap.
- **Portable Repo & CI**:
  - Refactored all hardcoded local paths to dynamic discovery (`AppDomain.CurrentDomain.BaseDirectory`).
  - Added `scripts/build_all.ps1`, `scripts/deploy_to_live.ps1`, reversible Win11 UX & Ryzen tuning scripts, PowerShell `PSReadLine 2.3+` profile, and GitHub Actions Windows CI workflow.

## [v2.5.0] - 2026-12-15
### Added
- **Cyber Monolith (`cyber-monolith`)**: 60fps raymarched floating obsidian monolith with dual-tone holographic rings, craggy basalt peaks, mirror ocean reflections, and 3 color palettes.
- **SmartRamGuard**: 8.7 KB 0-resident-RAM gentle working-set trimmer for 16 GB laptops (skips foreground window & active games).
- **SmartBrowserRouter**: 0-RAM Windows Default Browser URL/caller router (foreign -> Chrome, domestic -> Edge) with 10/10 verified routing tests.

## [v2.4.0] - 2026-12-13
### Added
- **Obsidian Singularity (`obsidian-singularity`)**: 60fps real-time WebGL GLSL raymarched relativistic Gargantua black hole wallpaper.
- Native Core Audio COM integration in `MediaHub.cs` for accurate master volume, mute toggle, and active output device detection.
