# Changelog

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
