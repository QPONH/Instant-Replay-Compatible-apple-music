# WmfCapGuard · Apple Music 与 NVIDIA 即时重放

WmfCapGuard 在 Windows 登录后监视新进程。它只尝试终止当前会话中由 `AppleMusic.exe` 或 `AMPLibraryAgent.exe` 直接启动的 `WMFCapabilities.exe`，用来减少 Apple Music 启动时 NVIDIA 即时重放意外关闭的情况。

## 安装与升级

1. 将运行包完整解压，用日常登录 Windows 的账户运行 `install.cmd`。从源码编译时运行 `scripts\install.cmd`。
2. 安装程序会替换 `%LOCALAPPDATA%\WmfCapGuard\WmfCapGuard.exe`，保留已有配置，设置登录自启并启动工具。其他目录下手动启动的旧版需先从托盘退出。
3. 确认“启用守护功能”已勾选。想减少登录时的界面开销，可勾选“启动时不显示主窗口（仅托盘）”。双击托盘图标可恢复窗口。

**升级旧版请运行安装脚本。** 只替换 exe 会沿用原有启动方式。也可在工具里先关闭再开启“开机自启动”，把当前 exe 注册为自启程序。移动便携版前请先关闭自启。

自启优先使用仅针对当前用户的登录计划任务 `WmfCapGuard-<用户 SID>`，无额外延时，使用普通用户权限。注册失败会回退到用户启动文件夹的 `WmfCapGuard.lnk`。日志中的 `startup: logon task` 或 `startup: shortcut fallback` 表明实际方式。Windows 调度、系统负载和策略会影响启动次序。

运行 `uninstall.cmd` 可移除程序、自启项和工具创建的延迟脚本，并尝试恢复配置中记录的 Apple Music 快捷方式。配置和日志保留在 `%APPDATA%\WmfCapGuard`。

## 守护如何启动

- 单实例检查、读取配置后启动守护线程，随后初始化 WinForms。暂停状态不会扫描，恢复时立即唤醒。托盘启动时，第一次显示主窗口才创建设置控件。
- 守护启动、恢复或检测到新的 Apple Music / AMPLibraryAgent 进程后，60 秒内每轮扫描后等待 5 毫秒，其余时间等待 20 毫秒。实际间隔还包括扫描和系统调度时间。
- 按直接父进程的文件名、会话和创建时间核对，目标进程也会再次核对。如果父进程已退出、无权查询或名称不符，会跳过。只有 Windows 接受终止请求后才计数。文件名检查无法验证软件发布者。
- 窗口隐藏时停止界面刷新。显示时，仅在日志更新后读取末尾最多 64 KiB，展示最后 80 行。

## 其他选项

| 设置 | 用途 |
| --- | --- |
| 关闭窗口时最小化到托盘 | 点 × 继续守护，托盘菜单中的“退出”结束程序 |
| 自动保持即时重放开启 | 默认关闭。开启后运行一次启动检查，之后按选定模式检查；暂停守护时也会暂停检查 |
| 定时检查 | 1–999 秒、分、时、天、周或月，每月按 30 天计算 |
| 事件触发 | 每秒查看一次 `%ProgramData%\NVIDIA Corporation\ShadowPlay\CaptureCore.log`，读取新增的关闭标记 |
| 延迟启动 Apple Music | 默认关闭。通过启动文件夹中的 `WmfCapGuard-AM.vbs` 独立延迟 1–999 秒或分钟，依赖 Windows Script Host 和对应的商店应用 ID |

自动回放检查使用 `nvidia-smi.exe`。所有显卡均报告 0 个编码会话时才发送默认切换热键 Alt+Shift+F10。查询超时、输出异常时跳过。其他 NVENC 应用可能导致误判，重放关闭也可能是用户主动操作。请根据需要启用，并确认 NVIDIA Overlay 已启动、热键一致。

延迟功能只会尝试接管当前用户启动文件夹中明确匹配 Apple Music 的一个快捷方式。原链接会重命名为 `.lnk.disabled`，关闭此功能时尝试恢复。商店应用自己的开机启动设置、其他计划任务和系统重启应用功能可能仍会先行启动 Apple Music。若延迟脚本不可用，请关闭此选项。

## 如何验证

```powershell
Get-Content "$env:APPDATA\WmfCapGuard\guard.log" -Tail 30
```

- `first scan complete` 表示本次首次扫描完成。毫秒数从进入程序 Main 开始计算，包含用户暂停等待时间，不含系统登录调度和运行时加载。
- `killed WMFCapabilities.exe pid=… parent=…` 表示命中一次。正常情况下，其他播放器启动的同名进程不会产生该记录。
- 若启动工具前即时重放已经关闭，建议先确认守护已运行，再重新打开 Apple Music，并在 NVIDIA 界面核对实际录制状态。已经发生的关闭无法通过事后扫描撤销。
- 可检查 `%APPDATA%\WmfCapGuard\config.ini` 中的 `enabled`、`starthidden` 和 `autocheck`。修改配置前先退出程序。崩溃信息写入 `%TEMP%\wmfcapguard-crash.txt`。

## 构建与测试

- **推荐小体积版**。Windows x64，使用 .NET Framework 4.8，运行 `build-framework.cmd`。输出到 `out` 并复制到 `scripts`。
- **可选自包含版**。安装 .NET 10 SDK 和所需 win-x64 运行时包，运行 `publish-selfcontained.cmd`，输出到 `dist` 并复制到 `scripts`。单文件关闭压缩，文件更大。
- **隔离测试**。运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\run.ps1`。测试生成随机命名的模拟进程并使用临时配置，不注册自启项，不接触真实目标进程。

`src/Program.cs` 管理启动和托盘，`Guard.cs` 实现进程扫描，`Startup.cs` 管理登录任务及快捷方式，`AutoEnable.cs` 负责回放检查，`Config.cs` 负责配置和延迟启动，`MainForm.cs` 提供设置界面。
