# WmfCapGuard 源码包 — 使用说明（v1.2）

## 1. 这是什么

`WmfCapGuard` 是一个 Windows 小工具，用来解决：

> **Apple Music 运行（尤其是播放）时，NVIDIA 即时重放（Instant Replay）会被自动关闭。**

它只做一件事：在 Apple Music 的 `AMPLibraryAgent.exe` 拉起 `WMFCapabilities.exe` 的瞬间终止后者，
从而避免 Windows 把整个桌面标记为「受保护内容」，NVIDIA 的 NvFBC 就能继续抓帧。
Apple Music 的媒体库与播放不受影响（本机实测：媒体库正常、在线播放正常、即时重放保持 `encoder=1,30`）。

此外提供可选的「自动保持即时重放开启」，有两种检测方式：
- **定时检查**：按「数值 + 单位」周期检查（单位可选 秒 / 分 / 时 / 天 / 周 / 月）；
- **事件触发**：监听 NVIDIA 捕获日志，发现回放被关闭时立即开启，平时只做极轻量的文件检查，更省性能。

- 不修改 NVIDIA 文件 / 驱动 / 注册表
- 不伪造受保护检测，不接触 DRM
- 关闭开关或退出程序后立即恢复原生行为，完全可逆

## 2. 原理（已在本机证实）

| 相对 Apple Music 启动 | 事件 |
|---|---|
| 533 ms | `AMPLibraryAgent.exe` 启动 |
| 978 ms | `WMFCapabilities.exe` 启动（父进程 = AMPLibraryAgent） |
| 1439 ms | NVIDIA 日志首次出现 `NVFBC_ERROR_PROTECTED_CONTENT` |
| 3012 ms | 第一个 `mfpmp.exe` 才出现（不是触发者） |

对照实验：不拦截时 `PROTECTED_CONTENT` 反复出现、编码归零；拦截后 25 秒内 0 次错误、`encoder=1,30`。

**自动开启的实现**：

- 定时模式：每「间隔」调用一次 `nvidia-smi --query-gpu=encoder.stats.sessionCount`，为 0 时发送 `Alt+Shift+F10`，2.5 秒后复查。
- 事件模式：每 1 秒只比较 `C:\ProgramData\NVIDIA Corporation\ShadowPlay\CaptureCore.log` 的长度与修改时间
  （元数据读取，几乎零开销）；一旦出现 `DVR Active = false`、`Auto-Disable IR Session`、
  `DestroyCaptureSession` 等关闭标记，立即复查编码会话并发送热键。
  程序启动 5 秒后也会检查一次，避免开机后回放一直未开启。

## 3. 目录结构

```
WmfCapGuard-src/
├─ README.md                     ← 本文件
├─ build-framework.cmd           ← 编译（.NET Framework，小体积）
├─ publish-selfcontained.cmd     ← 发布（.NET 10 自包含单文件）
├─ src/
│  ├─ Program.cs                 ← GUI 主程序源码（WinForms）
│  ├─ WmfCapGuardGui.csproj      ← .NET 10 项目文件
│  └─ app.ico                    ← 程序图标（多尺寸，含 256px）
├─ scripts/
│  ├─ install.ps1 / install.cmd  ← 安装（复制到 %LOCALAPPDATA%，创建开机启动，运行）
│  └─ uninstall.ps1 / uninstall.cmd ← 卸载
└─ legacy/
   └─ WmfCapGuard.cs             ← 早期无窗口版源码（历史参考）
```

## 4. 快速开始

### 4.1 使用已编译的自包含单文件

把 `WmfCapGuard.exe`（约 49 MB，已内置 .NET 运行时）放到 `scripts\` 目录，然后双击 `scripts\install.cmd`。

### 4.2 从源码编译

**方式 A：.NET Framework（约 110 KB，Windows 10/11 自带运行时）**

双击 `build-framework.cmd`，产物在 `out\WmfCapGuard.exe`（已嵌入 `src\app.ico`）。
把它复制到 `scripts\`，再运行 `scripts\install.cmd`。

**方式 B：.NET 10 自包含单文件（约 49 MB，无需安装 .NET）**

双击 `publish-selfcontained.cmd`（需要 .NET 8/9/10 SDK），
产物在 `dist\WmfCapGuard.exe` 并自动复制到 `scripts\`，再运行 `scripts\install.cmd`。

## 5. 程序使用

### 5.1 主窗口

- 顶部显示状态：`● 守护中` / `○ 已暂停`
- 累计拦截次数、最近一次拦截的 PID/时间
- 日志区实时显示运行记录

### 5.2 设置项（修改即时生效，自动保存）

| 设置 | 说明 |
|---|---|
| 开机自启动 | 在「启动」文件夹创建/删除快捷方式 |
| 启动时不显示主窗口（仅托盘） | 下次启动直接驻留托盘 |
| 关闭窗口时最小化到托盘（不退出） | 点 × 隐藏到托盘，继续守护 |
| 启用守护功能（拦截 WMFCapabilities.exe） | 总开关 |
| 自动保持即时重放开启 | 自动开启功能的总开关 |
| ○ 定时检查 + 数值 + 单位 | 周期检查（单位：秒/分/时/天/周/月），值 1–999 |
| ○ 回放关闭时立即开启（事件触发） | 监听捕获日志，关闭时立即开启，更省性能 |

### 5.3 托盘

右键：显示主窗口 / 启用守护功能 / 开机自启动 / 退出；双击恢复窗口。

### 5.4 日志与配置

| 内容 | 路径 |
|---|---|
| 程序 | `%LOCALAPPDATA%\WmfCapGuard\WmfCapGuard.exe` |
| 配置 | `%APPDATA%\WmfCapGuard\config.ini` |
| 日志 | `%APPDATA%\WmfCapGuard\guard.log` |
| 开机启动项 | `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\WmfCapGuard.lnk` |

`config.ini`：

```ini
autostart=1
starthidden=0
trayonclose=1
enabled=1
autocheck=1
detectmode=event      ; timer | event
checkvalue=10
checkunit=second      ; second|minute|hour|day|week|month
```

## 6. 验证是否生效

```powershell
# 应看到 killed WMFCapabilities.exe pid=... 以及 auto-check / event 记录
Get-Content "$env:APPDATA\WmfCapGuard\guard.log" -Tail 20

# 即时重放编码会话：1,30 表示正在录制
nvidia-smi --query-gpu=encoder.stats.sessionCount,encoder.stats.averageFps --format=csv,noheader

# 受保护内容错误：出现即失败
Select-String "C:\ProgramData\NVIDIA Corporation\ShadowPlay\CaptureCore.log" -Pattern PROTECTED_CONTENT
```

## 7. 故障排查

**程序双击后一闪而过，或进程启动即退出**

- 不要从 DSH 会话工作区（或任何受限沙箱目录）直接运行；
- 请用 `install.cmd` 安装到 `%LOCALAPPDATA%` 后运行。

**守护在运行但从未拦截**

1. 确认「● 守护中」，总开关已勾选；
2. 重启一次 Apple Music，查看日志是否有 `killed ...`；
3. 确认日志目录可写（`%APPDATA%\WmfCapGuard\guard.log`）。

**自动开启没有生效**

- 定时模式：确认已勾选「自动保持即时重放开启」，且选择的是「定时检查」，间隔值/单位正确；
- 事件模式：确认选择的是「回放关闭时立即开启」，并查看日志是否有 `event: ...`；
- 确认 NVIDIA Overlay 正在运行（热键由 Overlay 处理）；
- 若日志出现 `nvidia-smi query failed`，检查显卡驱动/PATH。

**Apple Music 播放异常**

先关闭总开关或退出程序对比；本机实测媒体库与在线播放均正常。

**退出与回滚**

- 托盘右键 → 退出；或结束 `WmfCapGuard` 进程。
- 卸载：`scripts\uninstall.cmd`（保留日志副本，配置目录保留）。
- 全部为普通文件操作，不涉及注册表/驱动/NVIDIA 文件。

## 8. 已知限制

1. 只按进程名 `WMFCapabilities.exe` 匹配；Apple Music 更新若改名需同步修改 `src\Program.cs`。
2. 自动开启以 `encoder.stats.sessionCount >= 1` 判断即时重放是否开启；其他程序占用 NVENC 时可能误判。
3. 事件模式依赖 `CaptureCore.log` 的关闭标记；NVIDIA 更改日志格式时需调整关键词（见 `LooksClosed`）。
4. 自动开启依赖 NVIDIA Overlay 热键 `Alt+Shift+F10`。
5. 麦克风是否录进即时重放取决于 NVIDIA App 内的麦克风开关。
6. 当前发布为 win-x64，未测试 32 位环境。

## 9. 图标

`src/app.ico` 由用户提供的图标生成（绿色音符 + 盾形），包含 16/20/24/32/40/48/64/128/256 九种尺寸，
编译时通过 `/win32icon`（.NET Framework）或 `ApplicationIcon`（.NET 10）嵌入 exe，窗口与托盘均使用它。

## 10. 变更记录

- v1.2（2026-11-21）：检查间隔支持秒/分/时/天/周/月；新增「回放关闭时立即开启（事件触发）」检测方式，解决高频检查的性能顾虑。
- v1.1（2026-11-21）：新增程序图标；新增定时检查/自动开启（可输入秒数）。
- v1.0（2026-11-21）：GUI 版（窗口 + 托盘 + 设置项），两种构建方式。
