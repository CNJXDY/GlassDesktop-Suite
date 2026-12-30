# GlassDesktop Suite · Windows 11 国风无边框桌面与极致性能套件

[![Windows 11](https://img.shields.io/badge/Windows%2011-x64%20Native-0078D6?logo=windows11&logoColor=white)](https://github.com/CNJXDY/GlassDesktop-Suite)
[![Zero Dependencies](https://img.shields.io/badge/Runtime-.NET%204.8%20Zero--Deps-512BD4)](https://github.com/CNJXDY/GlassDesktop-Suite)
[![WebGL 60fps](https://img.shields.io/badge/Wallpapers-WebGL%2060fps-FF6B35)](wallpapers/)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

一套专为 Windows 11 打造的**零依赖、超轻量、全无边框（Zero-Border）动态桌面美化与底层性能优化套件**。  
全套自定义小组件与系统工具采用纯原生 x64 C#（`csc.exe` 离线直编，无需安装 Visual Studio 或 Electron）与 WebGL/GLSL 实时着色器编写，**整套桌面组件常驻仅 ~60–70 MB 内存**，60fps 动态壁纸在 RTX 5060 笔记本上待机仅 **~48–52°C / 6–8% GPU**。

---

## 视觉预览 · Live Wallpapers Gallery

### 1. 烟雨青山 · 国风实时天气画卷 (`wallpapers/guofeng-weather` · v4.2)
实时联动 **Open-Meteo 气象数据（免 API Key，每 15 分钟自动刷新）** 与真实昼夜、**二十四节气**、**真实天文月相**；支持全屏分区点击互动（点古亭放飞孔明灯、点夜空划过许愿流星、点红梅落英纷飞、点墨湖泛起三层水墨涟漪、轻拂左下墨竹摇曳）。

| 墨夜晴空 · 清风朗月 | 江南烟雨 · 寒夜细雨 |
| :---: | :---: |
| ![Guofeng Clear Night](docs/preview-guofeng-night.jpg) | ![Guofeng Rain Night](docs/preview-guofeng-rain.jpg) |
| **踏雪寒亭 · 飞檐挂雪** | **落霞孤鹜 · 残阳古亭** |
| ![Guofeng Snow Night](docs/preview-guofeng-snow.jpg) | ![Guofeng Sunset Clear](docs/preview-guofeng-sunset.jpg) |

### 2. 科幻实时 60fps 光线步进（Raymarched WebGL）壁纸

| Cyber Monolith · 赛博黑曜石方尖碑 | Obsidian Singularity · 星际黑洞视界 |
| :---: | :---: |
| ![Cyber Monolith](docs/preview-cyber-monolith.jpg) | ![Obsidian Singularity](docs/preview-singularity.jpg) |

---

## 核心模块与特性

```text
GlassDesktop-Suite/
├── wallpapers/                 # 3 套零依赖 60fps WebGL/GLSL Lively 动态壁纸
│   ├── guofeng-weather/        # 烟雨青山：实时天气/昼夜/节气/月相/孔明灯/流星/湖面涟漪
│   ├── cyber-monolith/         # 赛博黑曜石方尖碑：双色全息环 + 镜面黑海 + 3 套配色
│   └── obsidian-singularity/   # 星际黑洞视界：相对论吸积盘光线弯曲 + 鼠标视差
├── widgets/                    # 原生 x64 无边框 WPF 桌面工具套件 (v3.3，7 大组件 + 启动器 · 零轮询联动总线)
│   └── src/
│       ├── GlassClock.cs       # 无边框时钟：农历、国风雅句（双击换句）、Ctrl+滚轮缩放、磁吸居中、直选壁纸与天色
│       ├── GlassPulse.cs       # 无边框声媒中枢：Core Audio COM 主音量/静音、Folia+SMTC 双通道、频谱平滑回落
│       ├── DynamicIsland.cs    # 无边框灵动中枢：专注倒计时胶囊、145ms 悬停、14 城联动、桌面工具与模式总控
│       ├── GlassNotes.cs       # 无边框墨笺便签：双向同步番茄钟任务高亮、悬停 ▶ 发起专注、双击编辑、原子持久化
│       ├── GlassStats.cs       # 无边框硬件与网速浮标：右边缘像素锁定防抖、网速 + CPU/RAM + 原生 NVML GPU 监控
│       ├── GlassFocus.cs       # 无边框专注番茄钟：绑定墨笺待办、结束后一键回写完成、实时同步灵动岛倒计时
│       ├── GlassClip.cs        # 无边框墨匣剪贴板：Alt+Shift+V、60 条原子持久化+备份、Tab 切置顶、Ctrl+Enter 仅复制、一键「箋」
│       ├── GlassLauncher.cs    # Explorer Broker 拉起器 + --focus/--zen/--arrange/--lock-all 协调中枢
│       └── MediaHub.cs         # 原生 Core Audio COM + WinRT SMTC 媒体聚合引擎
├── tools/
│   ├── SmartRamGuard/          # 8.7 KB 零常驻内存 16GB 温和内存守护（自动跳过活动窗口与游戏进程）
│   ├── SmartBrowserRouter/     # 零常驻智能默认浏览器分流器（外网 Chrome / 内网 Edge，含自测）
│   └── PowerShellProfile/      # PSReadLine 2.3+ 行内历史联想补全 + 一键快捷指令
└── scripts/                    # 全部可一键回滚的编译、部署与 Win11 性能调优脚本
```

### 交互细节亮点
- **真正零边框（Zero-Border）**：去除了所有外框、内嵌深色方块、按钮胶囊底框、Toast 黑框与壁纸天气角标框；三大组件统一内置**深墨圆角玻璃右键菜单与子菜单**，彻底兼容 Windows 11 浅色系统模式无白底冲突。
- **零常驻效率工具**：
  - `SmartRamGuard`（8.7 KB）：配合 15 分钟静默计划任务，空闲内存 `< 3 GB` 时自动温和回收后台闲置工作集，永不强杀进程，自动避让当前焦点窗口与《无畏契约》等游戏。
  - `SmartBrowserRouter`（9.7 KB）：注册为标准系统浏览器，按 `rules.json` + 父进程来源将外网链接/海外软件分流至 Chrome、国内域名/国区软件分流至 Edge。

---

## 快速开始

### 1. 一键离线编译全部原生 x64 程序（无需 Visual Studio）
Windows 10/11 自带 `.NET Framework 4.8` 编译器 `csc.exe`，直接在仓库根目录执行：

```powershell
.\scripts\build_all.ps1
```

将自动产出全部 10 个原生 x64 可执行文件：
- `widgets\GlassLauncher.exe`、`GlassClock.exe`、`GlassPulse.exe`、`DynamicIsland.exe`、`GlassNotes.exe`、`GlassStats.exe`、`GlassFocus.exe`、`GlassClip.exe`
- `tools\SmartRamGuard\SmartRamGuard.exe`
- `tools\SmartBrowserRouter\SmartBrowserRouter.exe`

### 2. 部署到本机实时桌面并设置开机自启
```powershell
# 全量验证（JSON 校验 + 6 个 x64 二进制编译 + 路由自测 + 隐私审计）
.\scripts\verify_all.ps1

# 部署到本地桌面并拉起全部无边框小组件
.\scripts\deploy_to_live.ps1

# 可选：注册开机静默自启（支持 -Uninstall 一键取消）
.\scripts\install_startup.ps1
```
如需自定义部署目录，可传入 `-WidgetsDir`、`-WallpapersDir`、`-RamGuardDir` 参数；不想本地编译也可直接前往右侧 **Releases** 下载已编译好的便携压缩包。

### 3. 导入 Lively 动态壁纸
打开 **Lively Wallpaper** → 添加壁纸 → 分别选择 `wallpapers\guofeng-weather\index.html`（或其他两套目录）即可；在 Lively「自定义」中可修改实时天气城市（内置 40+ 中国主要城市精准坐标，其他城市自动在线解析）。

### 4. 可选系统调优脚本（全部支持 `-Rollback` 一键还原）
```powershell
# 注册 15 分钟静默 16GB 内存温和守护
.\scripts\setup_smart_ram_guard.ps1

# 经典完整右键菜单 + 显示文件扩展名 + 1:1 无加速鼠标 + Edge 5分钟休眠 + 关闭更新 P2P 上传
.\scripts\tune_win11_ux.ps1

# AMD Ryzen 笔记本高性能方案降噪降温（满载依然 100% 睿频）
.\scripts\tune_ryzen_highperf.ps1

# 编译并向系统默认应用注册 SmartBrowserRouter（外网 Chrome / 内网 Edge）
.\tools\SmartBrowserRouter\build_and_register.ps1 -Register
```

---

## 快捷键与交互速查

| 位置 / 快捷键 | 交互效果 |
| :--- | :--- |
| 点击国风壁纸 **古亭 / 夜空 / 红梅 / 湖面** | 放飞孔明灯 / 划过许愿流星 / 红梅落英 / 三层水墨涟漪 |
| 时钟 **双击** / **`Ctrl + 滚轮`** / **右键** | 切换古风雅句 / 居中无级缩放 / **直选壁纸**与国风天气昼夜 |
| 音乐条 **滚轮** / **悬停音量线** / **点设备名** | 调主音量（暖金脉冲反馈）/ 细线微加粗拖动 / 切换扬声器耳机 |
| 灵动岛 **悬停 145ms** / **右键** / **点天气·系统区** | 防误触展开 / **壁纸·14 城·工具开关·纯净赏画·整齐排布** / 刷新天气·任务管理器 |
| 墨笺便签 **点圆点** / **双击文字** / **悬停 `▶`** | 标记完成 / 行内编辑 / **一键绑定 25 分钟番茄钟专注**（当前任务高亮 `▸`） |
| 硬件网速浮标 **点击 RAM** / **点击 CPU·GPU** / **右键** | 一键 `SmartRamGuard` 温和整理内存 / 任务管理器 / 切换详显·两行·纯网速模式 |
| 专注番茄钟 **点时间** / **右键选任务** / **结束后点提示** | 开始或暂停 / 绑定墨笺待办 / **一键回写墨笺已完成**（倒计时同步灵动岛） |
| 墨匣剪贴板 **`Alt + Shift + V`** / **`Tab`** / **`Ctrl+Enter`** / **点 `箋`** | 光标处瞬呼历史 / 切置顶筛选 / 仅复制不粘贴 / 一键存入墨笺待办 |
| 全局 **`Alt + Space`**（配合 Everything） | 毫秒级呼出全盘搜索，`Esc` 隐回托盘 |
| PowerShell 输入 `ram` / `wp-rain` / `wp-snow` / `wp-auto` | 终端一键整理内存或实时切换国风壁纸天气 |

---

## 维护说明
- 每次提交前均通过 `scripts/build_all.ps1`、`SmartBrowserRouter.exe --test` 与全量 JSON 校验确保零依赖可复现构建。
- 欢迎通过 Issue 反馈新天气意境、节气特效或桌面组件交互想法。
