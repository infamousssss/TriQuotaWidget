# TriQuotaWidget

Windows 桌面置顶悬浮窗，在本机只读探测并展示 Antigravity、OpenAI Codex、DeepSeek 与 Command Code 四路额度或余额。

## 功能特性

- 同时监控四路提供商，可在托盘菜单中分别开关：
  - **Antigravity**：Gemini 的 5 小时与周剩余额度、重置倒计时；可展开 Claude / GPT 第三方额度池。
  - **OpenAI Codex**：5 小时与周剩余额度、订阅套餐标签。
  - **DeepSeek**：充值余额与赠送余额。
  - **Command Code**：5 小时与周剩余额度、套餐标签、剩余 / 加量 / 赠送额度，以及续费剩余天数。未配置密钥时显示“未配置”。
- 暗色无边框悬浮窗，支持拖动、边缘缩放，并记住位置与尺寸。
- 三种布局：紧凑小条（高度低于 125 或开启紧凑模式，显示 `G` / `C` / `DS` / `CC`）、窄窗竖排卡片（宽度低于 620）、宽窗两列卡片（宽度 ≥ 620）。
- 默认窗口 720×520。紧凑小条高度 66；开启 Command Code 时默认宽度 700，关闭后为 600。默认置顶，默认透明度 0.95，默认每 60 秒自动刷新，默认关闭紧凑模式。
- 透明度可在 96% / 85% / 72% / 60% 间循环；界面支持中文与英文。
- 系统托盘常驻。打开 Antigravity 时可自动弹出并刷新；手动隐藏后不会反复弹出。
- 默认仅在对应软件运行时查询 Codex 与 DeepSeek；未运行时显示“未启动”，可手动查一次。Command Code 在已配置密钥时直接查询官方接口。
- 单实例运行。再次启动会唤醒已有窗口。

## 运行与构建要求

- Windows 10 / 11
- 系统自带 .NET Framework 4.8（使用 `Framework64\v4.0.30319\csc.exe` 编译）
- 无需安装 Visual Studio、.NET SDK、Node.js 或 Python 即可构建本仓库

在仓库根目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1
```

成功后生成 `dist\TriQuotaWidget.exe`，并把 `probes\` 复制到 `dist\probes\`。

## 运行与自测

```powershell
.\dist\TriQuotaWidget.exe
.\dist\TriQuotaWidget.exe --tray
.\dist\TriQuotaWidget.exe --self-test
.\dist\TriQuotaWidget.exe --dump-json
```

- 直接运行：显示悬浮窗并驻留托盘。
- `--tray`：启动后先藏到托盘。
- `--self-test`：运行内置解析与设置自测，共 15 项；全部通过时退出码为 0。
- `--dump-json`：向标准输出打印当前四路快照 JSON。

可选环境变量（用于非常规安装位置或数据目录）：

| 变量 | 作用 |
| --- | --- |
| `TRIQUOTA_DATA_DIR` | 覆盖本程序数据目录 |
| `AGY_CLI_PATH` | 指定 `agy.exe` |
| `CODEX_CLI_PATH` | 指定 `codex.exe` / `codex.cmd` |
| `CODEX_HOME` | 指定 Codex 数据目录 |
| `DSH_CLI_PATH` | 指定 `dsh.cmd` |
| `DEEPSEEK_API_KEY` | DeepSeek 账号与本地探针都不可用时，用于请求官方余额接口 |
| `COMMANDCODE_API_KEY` | Command Code API 密钥（优先于 `COMMAND_CODE_API_KEY`） |
| `COMMAND_CODE_API_KEY` | Command Code API 密钥的备用环境变量名 |

## 首次运行安全提示

本开源工具未购买商业代码签名证书。因此，部分 Windows 系统，或下载后的压缩包 / 可执行文件，在首次运行时可能弹出无法验证发布者或 SmartScreen 提示。这属于未签名开源软件的正常现象。

通过本仓库 `build.ps1` 在本机自行编译的产物不带下载来源标记，在大多数普通 Windows 电脑上通常不会弹出下载警告；但仍可能受本机安全策略影响。

若看到提示：先确认源码或文件来源可信，再点击「更多信息」→「仍要运行」或「运行」。若每次仍重复提示，且文件来自下载，可右键 `.exe` →「属性」→ 勾选「解除锁定」并确定。

若后续使用发布包，也请先核对来源；若 Release 提供了校验值，建议一并核对。请勿关闭 Windows Defender、杀毒软件，也不要导入自制根证书。

## CLI 参数

共 11 个开关。未列出的参数会被忽略。

| 参数 | 说明 |
| --- | --- |
| `--self-test` | 运行内置自测（15 项）并退出 |
| `--dump-json` | 采集四路额度并输出 JSON |
| `--force-all` | 与 `--dump-json` 一起使用时，即使 Codex / DeepSeek 未运行也强制查询 |
| `--tray` | 启动 GUI 后先隐藏到托盘 |
| `--plugin-mode` | 跟随 Antigravity 窗口时，关闭判定增加短暂宽限 |
| `--preview-shot <png> [宽] [高] [compact]` | 渲染预览 PNG；默认按 720×520，并额外写出 `<文件名>-compact.png`。`compact` 可写在末尾 |
| `--mock-not-running` | 与 `--preview-shot` 一起使用时，将 Codex 与 DeepSeek 显示为未启动 |
| `--diagnostics` | 打印数据目录、设置路径、窗口状态与开机启动信息 |
| `--autostart-on` | 写入当前用户开机启动项 |
| `--autostart-off` | 删除当前用户开机启动项 |
| `--autostart-status` | 查询开机启动是否已按当前可执行文件路径精确匹配 |

## 数据与隐私

本程序在本机做只读探测，不写入各提供商的凭据，也不把采集结果上传到第三方服务。

- **Antigravity**：优先读取本机 `%USERPROFILE%\.gemini\antigravity\daemon\hub_*.json`，向本机 language server 查询额度摘要；必要时调用本机 `agy usage --json`。
- **OpenAI Codex**：通过本机 Codex CLI 的 `app-server` 读取额度；失败时只读 `%CODEX_HOME%\sessions`（默认 `%USERPROFILE%\.codex\sessions`）中的会话缓存。
- **DeepSeek**：优先只读 `%USERPROFILE%\.dsh\.credentials.yaml` 中的已有登录令牌，请求 DeepSeek Platform 钱包摘要；失败时用本机 DeepSeek Harness 运行仓库内探针；再失败且设置了 `DEEPSEEK_API_KEY` 时，才请求官方 `/user/balance`。
- **Command Code**：按以下顺序解析密钥，且只读不写：`COMMANDCODE_API_KEY`，其次 `COMMAND_CODE_API_KEY`，再读 `%USERPROFILE%\.dsh\.credentials.yaml` 中的 `refs.COMMANDCODE_API_KEY`，最后读 `%USERPROFILE%\.commandcode\auth.json`（官方 `cmd login` / `cmdc login`）。拿到密钥后请求 `https://api.commandcode.ai` 的 `/v1/whoami`、`/v1/billing/credits`，并可选读取 `/v1/billing/subscriptions`。
- 本程序自己的设置保存在 `%LOCALAPPDATA%\TriQuotaWidget\settings.json`（可用 `TRIQUOTA_DATA_DIR` 覆盖）。若旁边找不到匹配的探针文件，会把内置探针释放到该数据目录下的 `probes\v2`。
- 开机启动只写入当前用户 `Run` 注册表项，内容为当前可执行文件的带引号路径（不含 `--tray`）。是否已启用按该路径与当前 exe 精确匹配判断。

查询过程会按上表访问本机服务或对应官方接口，用于读取额度或余额。请勿把 `settings.json`、凭据文件或密钥提交到公开仓库。

## 仓库目录结构

```text
TriQuotaWidget/
├── src/                      C# 源码（窗口、托盘、采集、设置、自测）
│   ├── CodexAppServer.cs
│   ├── CommandCodeQuota.cs   Command Code 密钥解析与额度采集
│   ├── HiddenProcess.cs
│   ├── Models.cs
│   ├── Program.cs
│   ├── QuotaCollector.cs
│   ├── QuotaHttp.cs
│   ├── SelfTests.cs
│   ├── SettingsStore.cs
│   ├── TrayManager.cs
│   ├── WidgetWindow.cs
│   └── Win32Helper.cs
├── probes/                   DeepSeek 余额探针脚本与补丁
│   ├── dsh-balance-probe.mjs
│   └── dsh-balance-patch.yml
├── build.ps1                 使用系统 csc.exe 编译到 dist/
├── README.md
├── LICENSE
└── .gitignore
```

`dist/`、`backup/`、日志、临时文件、本地 `settings.json` 与密钥类文件由 `.gitignore` 排除。

## License

本项目以 [MIT License](LICENSE) 发布。
