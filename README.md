# OpenCode 任务守卫

监测本机 OpenCode 正在运行的会话和后台作业，全部结束后按你设定的方式收尾：**关机 / 重启 / 重启后关机 / 锁屏**。

单文件 Windows 桌面程序（WinForms，C#），不需要安装 Python、Node 或任何运行时依赖（使用 Windows 自带的 .NET Framework 4.x）。

![主界面](docs/screenshots/main.png)

## 功能

- **识别运行中的任务**：每 2 秒读取本机 OpenCode 后台服务的 `/api/session/active` 和 `/api/experimental/job`，会话和后台命令都算任务，列表里用「会话 / 作业」徽标区分。
- **四种最终动作**，在页面顶部随时切换并自动保存：
  - **关机**：`shutdown.exe /s /t 0`
  - **重启**：`shutdown.exe /r /t 0`
  - **重启后关机**：先重启；同时登记 `RunOnce`，下次登录 Windows 后再自动执行关机（见下文）
  - **锁屏**：调用 `LockWorkStation()`
- **单独关闭一个任务**：每张任务卡右上角有「关闭」按钮。会话类型调用 `/interrupt`（中断正在运行的代理，**不删除会话记录**）；后台作业调用 `/experimental/job/{id}/cancel`（只取消该作业）。点确认后只影响这一条任务，其余任务保持运行。
- **手动停止 OpenCode 后台服务**：页脚「停止 OpenCode 服务」按钮，确认后调用 `opencode-cli.exe service stop`，会中断所有正在运行的 OpenCode 会话和后台命令。停止成功后守卫按无任务重新确认，再进入所选动作的倒计时。
- **先确认、再倒计时**：全部任务结束后，先确认 6 秒无新任务（防止任务间隙误判），再进入 15 秒倒计时；倒计时期间出现新任务、或任务列表恢复，都会取消本次倒计时。
- **可取消 / 可重新启用**：倒计时中按 `Esc` 或点击「取消关机 / 取消重启 / 取消锁屏」即可中止；之后仍继续监测，点击「重新启用」可重新开始确认与倒计时。
- **不确认就不动作**：后台作业接口异常、OpenCode 鉴权失败、状态读取失败时不会倒计时，更不会执行关机/重启/锁屏；OpenCode 服务连不上时要连续离线满 30 秒才按「没有运行中的任务」处理。
- **日志**：写入 `%LOCALAPPDATA%\OpenCodeTaskGuard\guard.log`；最终动作选择保存在 `%LOCALAPPDATA%\OpenCodeTaskGuard\config.json`。

## 重启后关机

选择「重启后关机」后，倒计时结束时会：

1. 写入当前用户的 RunOnce：
   `HKCU\Software\Microsoft\Windows\CurrentVersion\RunOnce\OpenCodeTaskGuard_PostRebootShutdown = "<程序路径>" --after-reboot-shutdown`
2. 执行 `shutdown.exe /r /t 0` 重启。

下次这个 Windows 用户登录时，RunOnce 会启动本程序（`--after-reboot-shutdown`），弹出 10 秒关机倒计时，结束后执行 `shutdown.exe /s /t 0`，期间可点击「取消关机」。RunOnce 由 Windows 在运行后自动删除。

![重启后收尾](docs/screenshots/resume.png)

注意：

- 不会自动登录 Windows，也不修改登录设置；必须有人在该用户下登录，RunOnce 才会执行。
- 只对当前用户生效（`HKCU`）。
- 如果用外部方式（例如 `shutdown /a`）中止了重启，RunOnce 仍会保留；下次登录时会看到 10 秒关机倒计时，可以取消。
- 如果重启命令启动失败，程序会撤销刚写入的 RunOnce。

## 截图里的示例数据

截图和自动化测试使用 `--fixture=...` 提供的假数据（如 `示例任务 1`、`事件驱动稀疏更新成本实验`），不会动真实 OpenCode 任务，也不会真正关机、重启、锁屏或停服务。

## 使用方法

1. 把 `OpenCodeTaskGuard.exe` 放到桌面，双击运行。
2. 在页面顶部选择「最终动作」，选择会保存到配置文件，下次启动继续沿用。
3. 需要单独停掉某个任务时，点该任务卡右侧的「关闭」并确认。
4. 想立刻结束全部任务并收尾，用页脚的「停止 OpenCode 服务」，确认后进入收尾流程。
5. 不想自动执行时：倒计时里点取消，或退出程序（任务未结束/倒计时进行中退出会二次确认）。

命令行参数：

```text
--action=shutdown|restart|restart-then-shutdown|lock   本次最终动作（默认读取配置文件）
--config=文件          配置文件路径（默认 %LOCALAPPDATA%\OpenCodeTaskGuard\config.json）
--dry-run              试运行：只监测和记日志，不执行关机/重启/锁屏
--interval=秒          刷新间隔（默认 2）
--confirm=秒           无任务确认时长（默认 6）
--countdown=秒         最终动作倒计时时长（默认 15）
--outage=秒            服务离线多久后视为无任务（默认 30）
--log-dir=目录         日志目录（默认 %LOCALAPPDATA%\OpenCodeTaskGuard）
--after-reboot-shutdown 内部参数：由 RunOnce 在重新登录后调用
--resume-delay=秒      重启后收尾的倒计时（默认 10）
--help                 查看帮助
```

`config.json`：

```json
{
  "action": "shutdown"
}
```

`action` 取值：`shutdown` / `restart` / `restart-then-shutdown` / `lock`；也兼容旧键名 `FinalAction`。读到无法识别的值时回退为 `shutdown` 并在日志中记录警告。

## 工作原理

OpenCode 后台服务会在 `%USERPROFILE%\.local\state\opencode\service.json` 写入本机服务地址、PID 和访问密钥，守卫读取它并用 HTTP Basic 访问本机 API：

| 接口 | 用途 |
|---|---|
| `GET /api/session/active` | 当前代理仍在运行的会话 |
| `GET /api/session/{id}` | 会话标题、代理和目录 |
| `GET /api/experimental/job` | 当前运行中的后台作业（shell、subagent、image、video、codemode） |
| `POST /api/session/{id}/interrupt` | 「关闭」单个会话任务（不删除会话） |
| `POST /api/experimental/job/{id}/cancel` | 「关闭」单个后台作业 |

「停止 OpenCode 服务」通过本机 `opencode-cli.exe service stop` 实现：定位 CLI 的优先级为 服务 PID 对应可执行文件 → 正在运行的 `opencode-cli` 进程 → `%APPDATA%\rune-opencode*\cli\*\opencode-cli.exe` → `opencode-desktop.exe` 同目录。

程序只访问本机服务与本机电源接口，不联网、不改 OpenCode 配置。

## 构建与测试

环境：Windows 10/11，.NET Framework 4.x（系统自带 `csc.exe`）。

```powershell
# 构建到 dist\OpenCodeTaskGuard.exe
.\build.ps1

# 构建并运行自动化测试
.\build.ps1 -Test

# 连同本机 OpenCode 服务一起验证（不会中断真实任务）
$env:GUARD_TEST_LIVE = '1'
.\build.ps1 -Test
```

测试覆盖：

- 任务识别（会话 + 后台作业）、6 秒无任务确认、15 秒倒计时、新任务打断、取消 / 重新启用、`--dry-run`
- 四种最终动作的参数（`/s /t 0`、`/r /t 0`、RunOnce 登记、锁屏）
- 单个任务关闭：会话用 `session <id>`、作业用 `job <id>`（测试用假 CLI；联网测试只对不存在的 job/session id 验证 POST 路由，不触碰真实任务）
- 手动停止服务：`service stop` 调用、非零退出处理、停服后的确认与倒计时、服务带任务恢复时取消倒计时
- 离线宽限、重复离线不重置倒计时、鉴权失败 / 后台任务接口异常不误动作
- 重启后收尾：10 秒倒计时、取消、重新启用、失败状态
- 配置读写、旧键名兼容、非法值回退

自动化测试用测试替身代替真正的关机、重启、锁屏、RunOnce 注册和停止服务（写入临时标记文件），不会改动真实系统电源状态或注册表。手动停止服务的实际命令需要真实 `opencode-cli.exe service stop`，会中断全部任务，因此没有在开发过程中对真实会话执行。

重新生成图标：

```powershell
csc /nologo /r:System.Drawing.dll /out:MakeIcon.exe tools\MakeIcon.cs
.\MakeIcon.exe assets
```

## 已知限制

- 针对 OpenCode 2.6.x 的本机后台服务 API 开发（实测到 2.6.4）；`/api/experimental/job` 标记为实验接口，未来版本可能变化。接口异常时状态不明，不会自动执行动作。
- `shutdown.exe` 不加 `/f`，不会强制结束其他程序；如果别的程序阻止关机/重启，Windows 可能停在确认界面。
- 锁屏依赖当前交互式桌面会话，服务会话/无桌面环境下可能失败并显示「锁屏失败」。
- 重启后关机要求当前用户重新登录 Windows，不做自动登录，也不支持其他用户。
- 程序未做代码签名，从网络下载的副本首次运行可能触发 SmartScreen 提示。
- 只在 Windows 11 上做过界面实测（v1：2880×1620 / 175%；v2：1920×1080 / 100%）。

## 版本记录

- **v2.0.0**：加入最终动作选择（关机 / 重启 / 重启后关机 / 锁屏）与配置持久化；任务卡单独「关闭」；手动停止 OpenCode 服务；重启后收尾模式。
- **v1.0.0**：监测 OpenCode 运行中会话与后台作业，全部结束后自动关机。

## 许可证

[MIT](LICENSE)
