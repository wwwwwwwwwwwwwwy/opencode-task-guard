# OpenCode 任务守卫

监测本机 OpenCode 正在运行的会话与后台作业，等全部结束后自动关机。单文件 Windows 桌面程序（WinForms，C#），不需要安装 Python、Node 或任何运行时依赖（Windows 自带的 .NET Framework 4.x 即可）。

![主界面](docs/screenshots/main-v1.png)

## 它做什么

- 每 2 秒读取本机 OpenCode 后台服务：`/api/session/active` 和 `/api/experimental/job`。
- 把「运行中的会话」和「运行中的后台命令」都算作任务，界面里标明类型（会话 / 作业）。
- 新任务出现时取消关机倒计时；全部任务结束后先确认 6 秒无新任务，再进入 15 秒关机倒计时。
- 倒计时期间可点「取消关机」或按 `Esc` 中止；取消后仍继续监测，可点「恢复自动关机」重新启用。
- OpenCode 服务连不上时不会立刻关机：离线满 30 秒才按「没有运行中的任务」处理。
- 后台任务接口异常、鉴权失败等状态不明的情况不会自动关机。
- 关机执行 `shutdown.exe /s /t 0`（不加 `/f`，不强制结束其他程序）。
- 日志写入 `%LOCALAPPDATA%\OpenCodeTaskGuard\guard.log`。

## 使用方法

1. 把 `OpenCodeTaskGuard.exe` 放到桌面，双击运行。
2. 窗口会实时列出 OpenCode 当前运行中的任务和倒计时状态。
3. 保持窗口开着即可；全部任务结束后自动关机。想中途取消，点「退出」或倒计时里的「取消关机」。

也可以命令行运行：

```powershell
# 试运行：只监测、记录日志，不真正关机
.\OpenCodeTaskGuard.exe --dry-run

# 调整时间参数（秒）
.\OpenCodeTaskGuard.exe --interval=2 --confirm=6 --countdown=15 --outage=30

# 指定日志目录
.\OpenCodeTaskGuard.exe --log-dir=D:\Logs\OpenCodeTaskGuard

# 查看帮助
.\OpenCodeTaskGuard.exe --help
```

## 工作原理

OpenCode 后台服务会在 `%USERPROFILE%\.local\state\opencode\service.json` 写入本机服务地址和访问密码，本程序读取它并用 HTTP Basic 访问本机 API：

| 接口 | 用途 |
|---|---|
| `GET /api/session/active` | 当前代理仍在运行的会话 |
| `GET /api/session/{id}` | 读取会话标题、代理和目录 |
| `GET /api/experimental/job` | 当前运行中的后台作业（shell、subagent、image、video、codemode） |

程序只读本机 OpenCode 服务状态并执行本机电源命令，不修改 OpenCode 配置，不联网。

## 构建与测试

环境：Windows 10/11，.NET Framework 4.x（系统自带 `csc.exe`）。

```powershell
# 构建到 dist\OpenCodeTaskGuard.exe
.\build.ps1

# 构建并运行核心逻辑测试
.\build.ps1 -Test

# 同时验证本机正在运行的 OpenCode 服务
$env:GUARD_TEST_LIVE = '1'
.\build.ps1 -Test
```

测试覆盖：任务识别、6 秒确认、15 秒倒计时、新任务打断、取消/恢复、试运行、后台作业接口异常、服务离线宽限、重复离线不重置倒计时、关机命令参数等。

重新生成图标：

```powershell
csc /nologo /r:System.Drawing.dll /out:MakeIcon.exe tools\MakeIcon.cs
.\MakeIcon.exe assets
```

## 已知限制

- 针对 OpenCode 2.6.x 的本机后台服务 API 开发（实测版本 2.6.4）；未来版本接口变化可能导致读取失败，此时状态不明不会自动关机。
- 关机命令不带 `/f`；如果其他程序阻止关机，Windows 可能弹出确认，而不是强制关闭。
- OpenCode 桌面端里处于等待权限确认/等待用户输入的会话不算「运行中」，这是 OpenCode 服务自己的状态定义。
- 程序未做代码签名，首次从网络下载的副本可能触发 SmartScreen 提示。
- 只在 Windows 11 + OpenCode 2.6.x 上实测。

## 许可证

[MIT](LICENSE)
