# 高考百日逆袭 · 学习启动器（Windows）

面向高中生的本地学习启动台：把一个精致可爱的窗口，变成语文、数学、英语、物理、化学、生物、历史、地理八门学科网站的**统一入口**——一键安装部署、一键启动/停止、一键打开浏览器学习、启动时自动检查学科新版本并一键更新。另附**全套离线安装包**，在新装的 Windows 电脑上双击即可一次装好启动器、Node.js 运行时、八门学科网站与全部依赖。

- GitHub 仓库：`https://github.com/cctvcntv/gaokao-bainian-nixi-launcher`
- 码云（Gitee）镜像仓库：`https://gitee.com/my2021eof/gaokao-bainian-nixi-launcher`
- 学科发行版（码云 Releases）：`https://gitee.com/my2021eof/gaokao-bainian-nixi-<key>/releases`（key：chinese/math/english/physics/chemistry/biology/history/geography）
- 全套安装包：`..\安装包\高考百日逆袭·全套安装包-v1.2.1.exe`（约 49 MB，离线安装，含 8 门学科）
- 启动器本体：`百日逆袭启动器.exe`（约 150 KB；随目录携带 `runtime\node.exe` 与 `源\` 离线安装包）

---

## 1. 环境速查

| 项目 | 说明 |
|---|---|
| 运行平台 | Windows 10 / 11 x64（推荐）；Windows 7 SP1 x64 兼容模式（启动器与安装程序使用系统自带 .NET Framework 4.x；内置 Node.js 运行时已应用 Windows 7 兼容补丁，见 2.3） |
| 内置运行时 | `runtime\node.exe`（Node.js v22.23.1，八门学科服务共用；构建时由 `tools\patch-node-win7.cs` 改写导入表以兼容 Windows 7） |
| 安装源 | `源\manifest.json` + 8 个学科离线安装包（`<key>-<version>.zip`，内置 express/multer 运行时依赖） |
| 配置与日志 | `%LOCALAPPDATA%\BainianNixiLauncher\config.json`、`launcher.log`、`setup.log`、`update-cache.json` |
| 学科安装目录 | `%LOCALAPPDATA%\BainianNixi\<key>\`（key：chinese/math/english/physics/chemistry/biology/history/geography） |
| 服务日志 / 运行态 | `<安装目录>\logs\server.log`、`<安装目录>\.bainian-runtime.json` |
| 默认账号 | 各学科首次启动自动初始化数据库并创建：`student / 123456`（登录后请在学科设置中修改密码） |
| 界面尺寸 | 启动器逻辑 1120×740、安装程序逻辑 880×700；按系统 DPI 自动缩放，高缩放小屏自动等比缩小适配 |
| 学科端口 | 默认：语文 8792 / 数学 8787 / 英语 8789 / 物理 8788 / 化学 8791 / 生物 8790 / 历史 8793 / 地理 8794（候选 8793）；可在「安装源与更新设置 → 学科端口设置」中逐科修改（1024–65535，不可重复）；首选端口被占用时自动切换备用端口（配置端口 +100 起） |

### 配置字段（`%LOCALAPPDATA%\BainianNixiLauncher\config.json`）

| 字段 | 说明 | 默认（留空时） |
|---|---|---|
| `sourceDir` | 本地离线包目录（含 `manifest.json`） | `<启动器目录>\源` |
| `httpSource` | HTTP 安装源地址（局域网/互联网） | 不使用 HTTP 源 |
| `installRoot` | 学科安装根目录 | `%LOCALAPPDATA%\BainianNixi` |
| `checkUpdatesOnStartup` | 启动时是否自动检查学科新版本 | `true` |
| `updateFeed` | 自定义更新源（URL 或本地 JSON 路径）；留空为默认码云源 | 码云 Releases（Gitee） |
| `ports` | 学科端口覆盖（`{"chinese": 8792, ...}`），仅保存与默认值不同的学科；键为 chinese/math/english/physics/chemistry/biology/history/geography | `{}`（使用各学科默认端口） |

### 目录结构

```
启动器\
├─ 百日逆袭启动器.exe          启动器（单文件）
├─ runtime\node.exe            内置 Node.js 运行时
├─ 源\manifest.json + *.zip    8 门学科离线安装包与清单
├─ installer\                  全套安装程序源码（FullInstaller.cs / InstallerForm.cs / Uninstaller.cs）
├─ src\                        启动器 C# 源码
│   ├─ LauncherCore.cs         安装源、离线安装、服务探测/启停
│   ├─ UpdateService.cs        新版本检测（码云 Gitee Releases）、下载校验与静默安装新版 exe
│   ├─ MainForm*.cs            主界面（卡片/动画/Toast）、设置弹窗、更新弹窗
│   ├─ SelfTest.cs / CliTools.cs / TinyHttpServer.cs  自测、CLI（--status/--updatecheck）、模拟更新源
│   └─ AppEnv / Models / NativeMethods / Theme / Program
├─ tools\                      build.ps1（启动器）、build-full-installer.ps1（全套安装包）、pack-sources.mjs、
│                              make-icon.ps1、ui-check.ps1、ui-update.ps1、mock-installer.cs、
│                              build-portable-releases.ps1（免安装便携发行包）、publish-gitee-releases.ps1（码云发行版发布）、
│                              patch-node-win7.cs（node.exe Windows 7 兼容补丁工具）
└─ build\                      构建中间产物、自测报告（selftest*.json）、更新检查报告、真实界面截图（shots\）
```

---

## 2. 执行约定

### 2.1 日常操作

1. 双击 `百日逆袭启动器.exe`（或桌面快捷方式「高考百日逆袭启动器」）；单实例运行。
2. 状态：`尚未安装`、`安装中`、`尚未运行`、`启动中`、`运行中`、`停止中`。
3. 按钮规则：未安装「一键安装」→ 安装完成「启动运行」+ 禁用「开始学习」→ 运行中变为「停止运行」+ 绿色可用「开始学习」→ 停止后「开始学习」恢复禁用。
4. 「一键安装」：后台读取/下载 zip → 校验大小与 SHA256 → 安全解压（拒绝路径穿越）→ 切换安装目录 → 写安装标记；卡片内实时显示阶段、百分比、文件数与字节数。
5. 「开始学习」：调用系统默认浏览器打开 `http://127.0.0.1:<端口>/`。
6. 关闭启动器不会停止已运行的服务；再次打开自动回读运行状态。有学科正在安装或更新时退出会二次确认。
7. 安装源优先级：配置的 HTTP 源（可连通）> 本地 `源\` 目录；安装过程均做 SHA256 校验与路径穿越防护。
8. 「安装源与更新设置」→「学科端口设置」：8 门学科端口集中配置（4×2 输入框），支持「恢复默认端口」；保存时校验 1024–65535、学科间不可重复、已修改端口不可被占用；端口写入 `config.json` 的 `ports`，卡片在未运行状态显示配置端口，启动时优先使用配置端口，被占用则自动回退到 `配置端口+100..+140`；修改运行中学科的端口需重启该学科后生效（保存时会提示）。

### 2.2 启动检查学科新版本（默认码云 Gitee 源）

- 启动器启动后在后台检查八门学科在码云的最新发行版（仓库 `my2021eof/gaokao-bainian-nixi-<key>`，通过 `https://gitee.com/api/v5/repos/my2021eof/gaokao-bainian-nixi-<key>/releases/latest` 匿名读取版本号 `tag_name`、说明 `body`、创建时间与资产 `assets`，无需内置任何令牌）。
- 容错：码云 OpenAPI 匿名访问可能被限流（HTTP 403 `Rate Limit Exceeded`）；此时启动器自动回退到码云发行版页面 JSON 端点 `https://gitee.com/my2021eof/gaokao-bainian-nixi-<key>/releases/latest`（`Accept: application/json`，返回 `release.tag.name` 与 `attach_files[].cli_download_url`），两条通道均不依赖令牌，解析结果一致。
- 资产选择规则：优先选择 `.exe` 安装包（优先含 `setup`/`install`/`安装`）；若发行版未提供 exe（便携版学科），自动回退选择 `*-Portable.zip` 便携包，并排除码云/GitHub 自动生成的源码归档（如 `v1.4.0.zip`/`.tar.gz`）。
- 码云 Release 接口不返回资产大小与 SHA256：启动器自动读取发行版附带的 `SHA256SUMS.txt` 解析所选资产（exe 或 Portable.zip）的哈希，并通过 HTTP `HEAD` 探测大小；两者均作为更新校验依据（若缺少 `SHA256SUMS.txt`，则仅按大小与安装后版本号校验）。
- 检查结果写入 `update-cache.json`（`sourceKey=gitee`）：启动检查时若缓存已超过 1 分钟会重新联网校验（避免旧缓存掩盖刚发布的新版本，如码云刚发布英语 v1.4.0）；网络失败时自动沿用 12 小时内的缓存并静默跳过，不打扰学习；页脚「检查更新」始终强制联网。
- 发现新版本时自动弹出「发现 N 门学科新版本」窗口：逐行显示 `当前版本 → 新版本`、安装包大小与「更新」按钮，底部提供「全部更新」「稍后再说」。关闭弹窗后，对应卡片信息行变为橙色「发现新版本 vX · 点击更新」，可随时点击再次打开。
- 更新流程（单科或全部）：自动停止该学科运行中的服务 → 从码云 Releases 下载新版资产到临时目录（显示进度）→ 校验大小与 SHA256（不匹配立即中止，原安装不受影响）→ 按资产类型安装 → 校验安装后版本号达到新版 → 状态回读为「尚未运行」，原有学习数据保留：
  - **exe 安装器**（数学/物理/化学/生物）：按学科静默执行新版 exe 安装程序（安装到当前学科目录）。数学安装器使用 `--silent --dir "<目录>" --no-desktop --no-startmenu --no-launch`；物理/化学/生物等安装器使用 `--silent --dir=<目录> --no-shortcut`，并带通用参数兜底。
  - **便携包 zip**（语文/英语/历史/地理）：安全解压到暂存目录 → 校验包内 `package.json` 版本与关键文件（`server\index.js`、`dist\index.html`）→ 合并保留原学习数据（`data\app.db*`、`data\uploads`、`uploads`、`backups`）→ 原子替换目录（旧目录备份，失败自动回滚）→ 写入便携来源标记 `.bainian-app.json`。
- 页脚「检查更新」可随时手动强制检查；「安装源与更新设置」可开关"启动时自动检查学科新版本"。
- 码云发行版现状：8 个学科仓库均已发布 Release 并附带可更新资产——数学、物理、化学、生物为独立 exe 安装包（另有更新包等）；语文、英语、历史、地理为免安装便携包（`BainianNixi-<Subject>-v<版本>-Portable.zip`，另可解压双击「百日逆袭.exe」离线使用）。启动器对两类资产均可检测并一键更新；各学科最新版本与资产以 `https://gitee.com/my2021eof/gaokao-bainian-nixi-<key>/releases` 为准（截至本次发布：英语 v1.4.0、历史 v1.2.1、地理 v1.2.1、语文 v1.0.0、数学 v1.5.1、物理 v1.2.1、化学 v1.0.0、生物 v1.2.1）。
- 一键发布/刷新码云发行版：`pwsh -NoProfile -File tools\publish-gitee-releases.ps1`（令牌通过本机 `git credential fill` 读取，仅内存使用，不落盘）；为暂无安装器的学科重建免安装便携包：`powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-portable-releases.ps1`。
- 自定义更新源（`updateFeed`，供局域网/测试使用，支持 HTTP(S) URL 或本地 JSON 文件）：

```json
{
  "subjects": {
    "math": {
      "version": "9.9.9",
      "notes": "更新说明（可选）",
      "exe": {
        "name": "BainianNixi-Math-Setup-v9.9.9.exe",
        "url": "files/math-9.9.9-setup.exe",
        "size": 38454784,
        "sha256": "<64 位十六进制 SHA256>"
      }
    }
  }
}
```

### 2.3 Windows 7 兼容（内置 Node.js 运行时补丁）

- Node.js 22 官方仅支持 Windows 8.1 及以上。在 Windows 7 上直接运行原版 `node.exe` 会弹出「无法定位程序输入点 GetSystemTimePreciseAsFileTime 于动态链接库 KERNEL32.dll 上」并退出（`0xC0000139`）。
- 构建脚本 `tools\build.ps1` 在复制 `runtime\node.exe` 后自动调用 `tools\patch-node-win7.cs`（编译为 `build\patch-node-win7.exe`）做**等长导入表改写**（不改文件大小、不重签、幂等）：
  - `KERNEL32.dll!GetSystemTimePreciseAsFileTime` → `GetSystemTimeAsFileTime`（同签名、同 UTC FILETIME 语义，精度略低，不影响学习服务）；
  - `ADVAPI32.dll!EventSetInformation` → `EventUnregister`（仅影响 ETW 诊断事件注册，失败会被忽略）。
- 启动器通过 `NativeMethods.SpawnWithLog` 拉起 Node 时设置环境变量 `NODE_SKIP_PLATFORM_CHECK=1`，跳过 Node 主函数的 Windows 8.1 版本检查；该变量仅在子进程创建期间临时设置，随即恢复。
- 启动失败诊断：若 Node 进程提前退出且日志无输出，错误提示会给出退出码（如 `退出码 0xC0000139，系统缺少运行库入口…`），不再把分隔标题行当作错误信息；`ReadTailFrom` 同时忽略 `====` 标题行。
- 验证限制：开发机为 Windows 10，补丁后的 `node.exe` 已在 Windows 10 完成 `--version`、8 门学科安装/启动/接口/停止全量自测（50 项）与安装版自测（45 项）；Windows 7 实机行为依赖导入表静态分析（仅该 2 个 Win8+ 静态导入），如目标机仍失败，请按错误退出码排查系统补丁或在 Windows 10/11 上使用。

### 2.4 启动器自身自动更新（码云 launcher 仓库）

- 启动时与学科检查并行，从码云 `my2021eof/gaokao-bainian-nixi-launcher` 的 `releases/latest` 读取启动器最新版本（OpenAPI 匿名限流 403 时同样自动回退发行版页面 JSON 端点）。
- 资产选择：从发行版附件中挑选 `BainianNixi-Launcher-v*.exe`（排除 `FullSuite-Setup` 安装包与其他 zip），SHA256 来自发行版 `SHA256SUMS.txt`（解析不到 SHA256 时拒绝自动更新），大小通过 HTTP `HEAD` 探测。
- 版本比较：`AssemblyVersion`（如 1.2.0.0 归一化为 `1.2.0`）与远端 tag 比较，远端更高才提示；发现新版自动弹出「发现启动器新版本 vX」自定义弹窗（显示 当前版本 → 新版本、大小、更新说明、进度条与「立即更新 / 稍后再说」）；页脚「检查更新」会同时检查启动器与学科，均无更新时提示「学习启动器与全部学科均为最新版本」。
- 自更新流程：下载新版 exe 到 `%TEMP%\BainianNixiSelfUpdate\`（显示进度）→ 校验大小与 SHA256 → 校验下载文件 FileVersion 不低于远端版本 → 以**新版 exe 作为更新助手**启动（`--selfupdate-apply <旧进程PID> <当前exe路径> --relaunch "--updated-from <旧版> --updated-to <新版>"`）→ 旧启动器立即退出 → 助手等待旧进程结束并重试覆盖目标 exe（40×250ms）→ 以 `--updated-from/--updated-to` 重新启动新启动器 → 新启动器启动后 Toast 提示「学习启动器已更新到 vX」。
- 关闭确认：启动器正在下载/替换时退出会二次确认；更新助手替换完成后才启动新版，不依赖批处理/脚本，原生支持中文与空格路径。
- 命令行（运维/自动化）：`--selfcheck [report]` 输出当前/远端版本、资产、SHA256 与 `hasUpdate`；`--selfupdate [report] [--no-relaunch]` 真实执行一次自更新并输出报告（`--no-relaunch` 用于自动化测试仅替换不重启）。
- 仓库公开状态：GitHub `cctvcntv/gaokao-bainian-nixi-launcher` 与码云 `my2021eof/gaokao-bainian-nixi-launcher` 均已确认/设置为公开（匿名可访问，无需登录即可下载发行版）。

### 2.5 全套安装程序

- `高考百日逆袭·全套安装包-v1.2.1.exe` 内置：启动器、Node.js v22.23.1 运行时、8 门学科离线安装包与依赖、卸载程序。全程离线，无需联网。
- 安装界面（880×700，自绘圆角 + 奶油白/品牌绿 + 卡通装饰）：
  1. **配置页**：安装位置（默认 `%LOCALAPPDATA%\Programs\BainianNixiLauncher`，无需管理员权限，可浏览更改）、安装内容（8 门学科彩色卡片 + 版本号、内置依赖说明）、安装选项（桌面快捷方式 / 开始菜单快捷方式 / 预装全部八门学科网站（保留已有学习数据） / 安装完成后启动启动器）。
  2. **安装明细页**：大号百分比 + 当前阶段 + 实时字节/文件数 + 渐变流动进度条；5 步进度明细（准备环境 / 释放启动器与 Node 运行时 / 释放学科离线安装包 / 部署学科网站 / 快捷方式与卸载信息）；8 门学科的逐科状态卡片（等待 / 部署中 xx% / 完成 / 跳过 / 失败）；完成后显示「打开安装目录」与「完成」。
- 预装学科部署到 `%LOCALAPPDATA%\BainianNixi\<key>\`（若已有 `installRoot` 配置则尊重之），升级安装时保留原有 `data\app.db*`、`uploads\`、`backups\` 学习数据。
- 安装完成后写入：桌面快捷方式「高考百日逆袭启动器」、开始菜单「高考百日逆袭」文件夹（学习启动器 / 卸载全套）、`HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\BainianNixiLauncher` 卸载项、`<安装目录>\.bainian-suite.json` 安装清单。
- 卸载：开始菜单「卸载全套」或运行 `<安装目录>\卸载.exe`；可选择「仅卸载启动器（保留学科与学习数据）」或「同时删除八门学科与学习数据」。

### 2.6 出厂质量加固（v1.2.1）

- **端口回退边界**：`GetCandidatePorts` 回退候选上限收紧到 65535（例如配置 65500 时仅返回 65500 自身），避免生成非法端口导致启动失败。
- **设置持久化语义**：设置弹窗保存时若安装源仍为默认本地 `源\`，写回空串 `sourceDir=""`，保持离线源随启动器目录移动；重新开启「启动时自动检查新版本」时同时启动启动器检查与学科检查。
- **自更新重启体验**：自更新触发重启退出时不再弹出「正在更新/安装」退出确认框；GUI 启动时自动清理 `%TEMP%\BainianNixiSelfUpdate` 残留升级包（被占用文件跳过）。
- **覆盖升级健壮性**：全套安装包升级安装前，通过 WMI 停止占用内置 `runtime\node.exe` 或学科目录的 node 服务（日志记录 `STOP_SUBJECT_SERVICE pid=...`），避免运行中的学科占用文件导致覆盖失败；安装前校验目标磁盘可用空间，不足时明确提示所需容量与可用容量。
- **学习数据保护**：升级安装保留 `data\app.db*`、`uploads\`、`backups\` 失败时立即中止安装并报错，不再静默吞掉异常；文件释放失败同样报错回滚。
- **卸载清理**：卸载器延迟删除自身与安装目录时，将 `cmd.exe` 工作目录切到系统临时目录并改用 `ping` 延时，修复卸载后启动器目录残留空文件夹的问题。
- **更新弹窗文案**：学科更新弹窗副标题更新为「获取最新版本并自动安装（安装包或便携包），原有学习数据完整保留。」。

---

## 3. 分步命令

### 3.1 使用全套安装包（新电脑推荐）

1. 双击 `高考百日逆袭·全套安装包-v1.2.1.exe`。
2. 配置页确认安装位置与勾选项（默认已全选：快捷方式、预装 8 门学科、完成后启动）。
3. 点击「开始安装」，观看实时进度与逐学科部署状态（约 10 秒）。
4. 完成后点击「完成」，启动器自动打开并显示 8 门学科全部已安装；点击任意学科「启动运行」→「开始学习」即可。

静默安装（自动化 / 批量部署）：

```powershell
# 默认安装到当前用户目录 + 预装 8 门学科 + 创建快捷方式 + 写入卸载项
.\高考百日逆袭·全套安装包-v1.2.1.exe --silent

# 常用参数：--dir <目录>  --subjects-dir <学科根目录>  --no-shortcuts  --no-preinstall
#           --no-launch / --launch  --log <日志>  --progress <进度JSON>
.\高考百日逆袭·全套安装包-v1.2.1.exe --silent --dir "D:\Apps\BNLauncher" --no-shortcuts --log setup.log --progress progress.json

# 卸载：--silent（保留学科与学习数据）/ --silent --all（全部删除）
& "$env:LOCALAPPDATA\Programs\BainianNixiLauncher\卸载.exe" --silent --all
```

### 3.2 使用启动器本体（开发目录或解压离线包）

1. 双击 `百日逆袭启动器.exe`，卡片显示八门学科状态（初始为「尚未安装」）。
2. 点击「一键安装」→ 等待进度完成 → 点击「启动运行」→ 点击「开始学习」（默认浏览器打开，首次账号 `student / 123456`）。
3. 页脚「检查更新」手动检查学科新版本；「安装源设置」配置本地离线包目录 / HTTP 安装源 / 启动自动检查开关 / 八门学科端口（含恢复默认端口）；「打开应用目录」打开 `%LOCALAPPDATA%\BainianNixi`。

HTTP 安装源模拟验证：`node build\http-test-server.cjs 源 8799`（临时静态服务，仅供测试）。

### 3.3 命令行工具与自动化验证

```powershell
# 端到端自测（本地离线源，8 门学科 + 更新流程；50 项，含端口配置、英语自定义端口 18889 启动、Node Win7 补丁导入表校验）
.\百日逆袭启动器.exe --selftest build\selftest-report.json
# 自测后保留安装目录；或仅清理部署的学科目录
.\百日逆袭启动器.exe --selftest build\selftest-report.json --keep
.\百日逆袭启动器.exe --selftest build\cleanup-report.json --cleanup
# 真实码云更新检查报告（默认码云 Releases 源）
.\百日逆袭启动器.exe --updatecheck build\gitee-updatecheck.json
# 真实执行某学科更新（检查 → 下载 → 校验 → 安装）并输出报告，例如英语
.\百日逆袭启动器.exe --updateapply english build\gitee-updateapply-english.json
# 当前安装状态报告
.\百日逆袭启动器.exe --status build\status.json

# 界面自动化（真实窗口 + 模拟点击 + PrintWindow 截图）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui-check.ps1 -Flow uninstalled
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui-check.ps1 -Flow full
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui-update.ps1
```

自测退出码 `0` 表示全部通过（GUI 程序请用 `Start-Process -Wait -PassThru` 获取退出码）。

### 3.4 重新构建

前提：Node.js 22+、.NET Framework 4.x `csc.exe`。

```powershell
# 构建启动器 + 离线源 + 图标 + 自测辅助
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
# 构建全套离线安装包（会先执行上一个脚本），输出到 ..\安装包\
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build-full-installer.ps1
```

- `pack-sources.mjs` 在缺少某学科源码目录时会沿用 `源\` 中已有的离线包（因此仅克隆本仓库也能重新构建全套安装包）。
- 修改任一学科项目后重新执行 `build-full-installer.ps1` 即可刷新离线包、版本号与全套安装包。

---

## 4. 验证清单

### 4.1 自动化证据（均实测通过）

| 证据 | 结果 |
|---|---|
| `build\selftest-report.json` | `ok=true`，**50 项全通过**：5 项基础安全校验 + 端口配置校验（范围/覆盖/备用端口/恢复默认）+ Node Win7 补丁导入表校验 + 8 门学科 ×（一键安装 / 启动与接口 / 运行状态回读 / 停止与端口释放，其中英语使用自定义端口 18889 启动验证）+ 清理回读 + 10 项更新/自更新校验（版本比较、码云学科 Release 解析与 exe 资产选择及 SHA256SUMS 解析、便携包 Release 解析与源码归档排除、启动器 Release 解析与启动器资产选择（排除 FullSuite）、模拟更新源发现 exe 新版本、模拟更新源发现便携包新版本、下载校验并静默安装新版本 exe、下载校验并升级便携包 zip 且保留 app.db 与 uploads、SHA256 不匹配拒绝更新、验证后恢复离线版本） |
| `build\selftest-http-report.json` | `ok=true`，**59 项全通过**：HTTP 安装源清单加载 + 8 门学科全部经 HTTP 下载校验安装运行（含端口配置、英语自定义端口 18889 与 Node Win7 补丁校验） |
| `build\selftest-installed-app.json` | `ok=true`，**45 项全通过**：把全套安装包 v1.2.1 静默安装到隔离目录（且从 PATH 移除 Node），用安装后的启动器与内置运行时完成全量自测（未随附 mock 时自动跳过模拟更新 E2E） |
| `build\gitee-updatecheck.json` | `ok=true`（v1.1.0 时期报告）：默认码云源真实检查成功（`source=码云 Releases`）；OpenAPI 通道正常时约 5.7 秒；OpenAPI 匿名限流（403）时自动回退发行版页面 JSON 端点，约 8.6 秒仍成功；8 个学科仓库均读取到 `remoteVersion` 且与本地一致、无误报更新；数学/物理/化学/生物正确解析出 exe 资产名、码云下载 URL、大小（HEAD）与 SHA256（`SHA256SUMS.txt`，与本地安装包一致） |
| `build\gitee-updatecheck-english.json` | `ok=true`（v1.2.1，隔离环境安装英语 1.3.0 后真实检查，14.8 秒）：`english currentVersion=1.3.0 remoteVersion=1.4.0 updateAvailable=true kind=zip asset=BainianNixi-English-v1.4.0-Portable.zip size=34842462 sha256=01a0333baa84e948…`，其余学科无误报 |
| `build\gitee-updateapply-english.json` | `ok=true`（v1.2.1，真实执行 `--updateapply english`，31.8 秒）：从码云下载 34,842,462 字节并校验 SHA256 后由 1.3.0 升级到 1.4.0，`status=Stopped`、`updateAvailableAfter=false`；`data\app.db` 哨兵内容 `E2E-USER-DB-KEEP` 与 `data\uploads\e2e-sentinel.txt` 哨兵内容 `E2E-UPLOAD-KEEP` 保持不变，`.bainian-app.json` 记录 `source=portable`、`version=1.4.0` |
| `build\selfcheck-report.json` | `ok=true`（v1.2.1）：`currentVersion=1.2.0 latestVersion=1.2.0 hasUpdate=false asset=BainianNixi-Launcher-v1.2.1.exe size=183296 sha256=73ee4b0e… message=启动器已是最新版本`，码云自检正常 |
| `build\selfupdate-check-before.json` / `selfupdate-apply.json` / `selfupdate-check-after.json` | 真实自更新链路：用版本号为 1.1.9 的测试启动器（当前 v1.2.1 源码改版本号编译）执行 `--selfcheck` 得到 `currentVersion=1.1.9 latestVersion=1.2.0 hasUpdate=true`、资产 `BainianNixi-Launcher-v1.2.1.exe`（183296 字节 / SHA256 `73ee4b0e…`）；执行 `--selfupdate --no-relaunch` 退出码 0、耗时约 3.0 秒，更新助手等待旧进程退出后把目标 `百日逆袭启动器.exe` 替换为 v1.2.1.0（SHA256 与发行资产一致 `73ee4b0e…`）；复检 `--selfcheck` 得 `currentVersion=1.2.0 latestVersion=1.2.0 hasUpdate=false`。另一次带重启测试生成新进程 `百日逆袭启动器.exe --updated-from 1.1.9 --updated-to 1.2.0`，日志记录 `SELFUPDATE_APPLIED` 与 `LAUNCHER_UPDATED to=1.2.0` |
| `build\gitee-releases-report.json` | 码云 8 个学科仓库发行版核验：`chinese v1.0.0`、`math v1.5.1`、`english v1.2.1`、`physics v1.2.1`、`chemistry v1.0.0`、`biology v1.0.0`、`history v1.0.0`、`geography v1.0.0`，资产下载 URL 匿名 `HEAD` 均返回 200 及正确大小（约 34–40 MB） |
| `build\installed-status.json` | 全套安装包默认安装后，8 门学科全部 `installed=true`，版本 1.0.0/1.5.1/1.2.0 等正确 |
| 界面截图 `build\shots\`（250% DPI 真实窗口 PrintWindow） | 启动器：`final-1-uninstalled-s.png`（全部未安装+一键安装）、`final-2-installing-s.png`（安装中进度）、`final-3-installed-stopped-s.png`（尚未运行+开始学习禁用）、`final-4-running-s.png`（运行中+开始学习使能+Toast）、`final-6-stopped-again-s.png`（停止后恢复禁用）、`final-7-settings-s.png`（安装源与更新设置，含自动检查开关与八门学科端口设置）、`full-1-all-installed-s.png`、`full-2-running-s.png`（8 门已安装 6 门同时运行）；更新：`update-1-modal-s.png`（发现 3 门新版本弹窗）、`update-2-progress-s.png`、`update-3-done-s.png`（全部更新完成）、`update-4-cards-s.png`（更新后版本号）；全套安装：`suite-1-config-s.png`（配置页）、`suite-2-progress-s.png`（42% 实时部署明细）、`suite-4-done-s.png`（完成页）、`suite-5-launcher-s.png`（安装后启动器 8/8 已安装） |

### 4.2 关键实测记录

- 更新流程（模拟更新源）：启动 → 自动弹出 3 门学科 `v1.5.1/v1.2.1 → v9.9.9` → 全部更新 → 逐科下载、SHA256 校验、静默安装 exe、版本校验 → 弹窗显示「已是最新 v9.9.9」→ 卡片信息行显示新版本号；临时缓存旧哈希时会被 SHA256 校验拦截并给出「重试」提示，清理缓存后正常更新成功。
- 便携包更新（模拟更新源，v1.2.1 自测）：`chinese` 发现 `v9.9.9` 便携包（kind=zip、大小与 SHA256 解析正确）→ `UpdateSync` 安全解压、校验包内版本与关键文件、原地换目录 → 升级后版本 9.9.9、状态 Stopped、`UpdateAvailable=false`；`data\app.db` 哈希不变、`data\uploads` 哨兵文件保留、`.bainian-app.json` 含 `portable` 标记；随后恢复离线包 v1.0.0。
- 启动器自更新真实链路（v1.2.1）：测试用 v1.1.9 启动器 → 码云 `releases/latest` 返回 v1.2.1（OpenAPI 匿名限流时同样自动回退发行版页面 JSON）→ 命中资产 `BainianNixi-Launcher-v1.2.1.exe`（排除 `FullSuite-Setup`）→ 读取 `SHA256SUMS.txt` 得到 SHA256 `73ee4b0e…`、HEAD 得到大小 183,296 字节 → `--selfupdate --no-relaunch` 下载校验后由新版 exe 作为助手等待旧进程退出，重试覆盖目标 exe 成功 → 目标文件版本由 1.1.9.0 变为 1.2.0.0 且 SHA256 与发行资产一致 → 再次 `--selfcheck` 报 `hasUpdate=false`；带重启模式验证新进程以 `--updated-from 1.1.9 --updated-to 1.2.0` 启动，日志记录 `LAUNCHER_UPDATED to=1.2.0`。
- 英语 1.4.0 真实更新（v1.2.1）：隔离目录安装英语 1.3.0（含哨兵 app.db 与 uploads）→ `--updatecheck` 从码云发现 `1.4.0` 便携包（`updateAvailable=true`、`kind=zip`，14.8 秒）→ `--updateapply english` 真实下载 34,842,462 字节、校验 SHA256 `01a0333baa84e948…`、解压并原地升级到 1.4.0（31.8 秒）；升级后 `package.json` 版本 1.4.0、`app.db` 与 `uploads` 文件内容保持不变；升级目录含 `node.exe`、`百日逆袭.exe`、`使用说明.txt`。
- 码云真实检查（`--updatecheck`）：`source=码云 Releases`，OpenAPI 正常时 5.7 秒完成 8 个仓库检查；随后在 OpenAPI 匿名限流（403）状态下复测，日志记录 `UPDATE_GITEE_API_FALLBACK` 后自动回退网页 JSON 端点，8.6 秒仍返回 `ok=true`，数学 1.5.1（38454784 字节 / SHA256 `470d14da…`）、物理 1.2.0（39725568 / `de131198…`）、化学 1.0.0（39287808 / `8876c765…`）、生物 1.0.0（38726656 / `c70ec1b8…`）资产 URL、大小与 SHA256 全部正确解析；4 门便携版学科版本一致、不误报更新。
- 全套安装包静默安装（隔离目录 + 移除 Node 的 PATH）：v1.2.1 约 7 秒完成，进度文件最终 `percent=100`；`suite version=1.2.1`、8 门学科全部就绪（含英语离线包 v2.3.0）；安装目录 `runtime\node.exe` 为已打补丁版本（SHA256 `205E2713…`，`v22.23.1` 可执行）；安装后的启动器自测 45 项全通过；`卸载.exe --silent --all` 后程序目录、学科目录与配置目录全部清除。
- Windows 7 兼容补丁验证：`tools\patch-node-win7.cs` 编译后对 `runtime\node.exe` 输出「已改写导入: EventSetInformation → EventUnregister（1 处）；GetSystemTimePreciseAsFileTime → GetSystemTimeAsFileTime（1 处）」，重复执行为幂等；补丁后 `PeImports` 解析确认导入表不再含两个 Win8+ API；`node.exe --version` 返回 `v22.23.1`；自测用例「内置 Node.js 运行时 Windows 7 兼容补丁」在本地（50 项）、HTTP（59 项）与安装版（45 项）报告中均为 `ok=true`。
- 全套安装包界面安装：配置页 → 点击「开始安装」→ 42% 时显示「正在部署 语文… 已部署 405/854 个文件 · 3.0 MB / 49.3 MB」→ 100% 完成页 → 点击「完成」自动启动已安装的启动器并显示 8/8 已安装；桌面快捷方式、开始菜单文件夹与卸载注册表项均已核验。
- 「开始学习」：默认浏览器（Yandex Browser）窗口标题由其他页面切换为 `百日逆袭 · 高考语文`，确认打开了本地学科站点。
- 并发启动 6 门（语文/数学/英语/物理/历史/地理）：全部成功；本机默认端口被开发态服务占用时自动分配备用端口（8892/8887/8889/8888/8793/8894）。
- 端口设置端到端：自测中英语学科以自定义端口 18889 启动并完成标题匹配、`/api/health`、默认账号登录、数据库初始化、运行状态回读与停止校验；真实界面自动化（`build\ui-port-input.ps1`，250% DPI 真实键鼠输入）验证：语文/数学同时填 18892 时保存被拒绝（弹窗保持打开、配置未写入），数学改回 8787 后保存成功并写入 `"ports":{"chinese":18892}`。

### 4.3 需求对照

| 需求 | 实现与验证 |
|---|---|
| 增加端口设置功能 | 「安装源与更新设置」新增「学科端口设置」：8 门学科端口 4×2 输入框 + 恢复默认端口；校验 1024–65535、不可重复、已修改端口不可被占用；保存到 `config.json` 的 `ports`；卡片显示配置端口，启动优先使用配置端口，被占用自动回退 `配置端口+100..+140`；运行中学科改端口提示重启生效。验证见自测 50/59/45 项、英语 18889 实际启动、界面键鼠输入自动化与 `final-7-settings-s.png` |
| 新机器（Windows 7）安装后启动学科弹出 node.exe 入口点错误 | 构建时对 `runtime\node.exe` 应用等长导入表补丁（`GetSystemTimePreciseAsFileTime → GetSystemTimeAsFileTime`、`EventSetInformation → EventUnregister`），启动子进程时设置 `NODE_SKIP_PLATFORM_CHECK=1`；启动失败时输出退出码与可读原因；已用补丁后运行时完成全部自测（见 2.3 与 4.2） |
| 启动时检测学科网站 exe 新版本（默认源由 GitHub 改为码云），提示下载安装新版 | `UpdateService` 后台检查各学科码云 `releases/latest`（匿名 API，启动时缓存超过 1 分钟即重新联网）；从 `SHA256SUMS.txt` 解析 SHA256、HEAD 探测大小；优先选 exe、无 exe 时回退选择 `*-Portable.zip`；发现新版自动弹出更新弹窗，卡片信息行同步提示；下载 → 大小与 SHA256 校验 → 静默安装 exe 或便携包原地升级 → 版本验证；见 `gitee-updatecheck.json`、`gitee-updatecheck-english.json`、`gitee-updateapply-english.json` 与 `update-*.png` |
| 码云英语已发布 1.4.0，离线包安装的 1.3.0 启动后未提示更新 | 原因：① 码云英语仓库当时只有 `main` 代码 1.4.0 与 git tag `v1.4.0`，尚未创建 Gitee Release（`/releases/latest` 仍是 v1.2.1）；② 更新检测只接收 exe 资产，未识别便携包 zip；③ 启动检查复用 12h 内缓存。修复：为英语仓库发布 Gitee Release `v1.4.0`（`BainianNixi-English-v1.4.0-Portable.zip` + INSTALL.md + SHA256SUMS），为历史 v1.1.0 补齐便携资产；启动器识别便携包 zip 并原地升级（保留 `data\app.db*`、`data\uploads`、`uploads`、`backups`）、启动检查超过 1 分钟重新联网。实测：英语 1.3.0 环境 `--updatecheck` 报 `updateAvailable=true kind=zip remote=1.4.0`；`--updateapply english` 从码云下载 34,842,462 字节、校验 SHA256 `01a0333b…` 后升级到 1.4.0，app.db 与 uploads 哨兵文件保持不变 |
| 将每个学科网站发行版发布到码云对应学科项目 | 码云 8 个仓库 `my2021eof/gaokao-bainian-nixi-<key>` 均已创建 `v<版本>` 发行版并上传资产：数学/物理/化学/生物为原 exe 安装包与更新资产（SHA256 与 GitHub 一致），语文/英语/历史/地理为免安装便携发行包（离线源 + Node 运行时 + 启动器 + 使用说明）；各发行版均附 `SHA256SUMS.txt`；本次补齐英语 `v1.4.0`（`BainianNixi-English-v1.4.0-Portable.zip`，34,842,462 字节）与历史 `v1.1.0` 便携资产；发布脚本 `tools\publish-gitee-releases.ps1`；核验见 `gitee-releases-report.json` 与 `gitee-updatecheck-english.json` |
| 生成含各科网站与全部依赖的完整安装包，安装界面详细、精美可爱、实时进度，可在新装 Windows 完整安装运行 | `高考百日逆袭·全套安装包-v1.2.1.exe`（约 49.5 MB，含英语 2.3.0 离线包）：内置启动器 + Node.js 运行时 + 8 门学科离线包 + 全部依赖 + 卸载程序；配置页/进度明细/逐科状态/完成页；隔离目录 + 剥离 Node PATH 的静默安装与安装后自测全通过；界面实测见 `suite-*.png` |
| 启动器自身支持自动更新，启动时从码云检查新版本 | `UpdateService` 启动时并行检查码云 launcher 仓库 `releases/latest`（OpenAPI 403 回退网页 JSON），选择 `BainianNixi-Launcher-v*.exe`（排除 FullSuite），SHA256 来自 `SHA256SUMS.txt`；发现新版弹出「发现启动器新版本」自定义弹窗（进度条/立即更新/稍后再说），下载校验后以新版 exe 作为更新助手等待旧进程退出、重试覆盖当前 exe 并带 `--updated-from/--updated-to` 重启，新启动器 Toast 提示已更新；页脚「检查更新」同时检查启动器与学科；新增 `--selfcheck` / `--selfupdate` 命令行；实测见 4.1/4.2（1.1.9 → 1.2.0 自替换成功） |
| 将 GitHub 和码云的启动器项目由私有设置为公开 | GitHub `cctvcntv/gaokao-bainian-nixi-launcher` 经 `gh repo view --json visibility,isPrivate` 核验为 `PUBLIC`/`isPrivate=false`；码云 `my2021eof/gaokao-bainian-nixi-launcher` 经 OpenAPI 与匿名 GET 核验 `private=false`、匿名可访问；两仓库 Release 资产可匿名下载（本次 v1.2.1 已下载复验 SHA256 一致） |
| 启动器项目上传 GitHub 与码云，并发布版本（含离线安装包） | GitHub 仓库 `https://github.com/cctvcntv/gaokao-bainian-nixi-launcher`、码云仓库 `https://gitee.com/my2021eof/gaokao-bainian-nixi-launcher`（源码、工具、离线源、安装程序源码、README、LICENSE）；Release `v1.2.1` 同步发布启动器、全套离线安装包、离线安装源与 SHA256SUMS（GitHub 与码云各一份，SHA256 一致） |

### 4.4 出厂测试加固验证（v1.2.1）

- **本地自测**：50/50 通过（含新增「码云启动器 Release 解析与启动器资产选择（排除 FullSuite）」用例与高端口 65500 候选端口边界用例）。
- **HTTP 安装源自测**：59/59 通过。
- **隔离安装 + 安装版自测**：`安装包\高考百日逆袭·全套安装包-v1.2.1.exe` 静默安装到隔离目录（最终安装包约 7.5 秒，`suite version=1.2.1`、启动器 `1.2.1.0`），安装后自测 45/45 通过。
- **运行中覆盖升级**（`build\factory-upgrade2\`）：在数学服务运行中重新执行全套安装包 `--silent` 覆盖升级，日志出现 `STOP_SUBJECT_SERVICE pid=27892`、`INSTALL_OK`；升级后 `data\app.db` 前后长度保持 4096、`data\uploads` 哨兵文件保留，数学服务可重新启动并就绪。
- **卸载验证**（`build\factory-un1\`、`build\factory-un2\`）：`卸载.exe --silent` 保留学科与学习数据且启动器目录完全移除（`appDirExists=False`、`subjectsExist=True`、`keepFile=True`）；`卸载.exe --silent --all` 后启动器目录、学科目录与配置目录全部移除（`appDirExists=False`、`subjectsExists=False`、`configDirExists=False`）。
- **界面自动化**：`tools\ui-port-input.ps1` 真实键鼠输入验证端口校验、保存与默认源归一化（`sourceDir` 写回空串、`ports.chinese=18892`）通过；`tools\ui-update.ps1` 模拟更新流验证更新弹窗新副标题、3 门学科更新到 v9.9.9 与卡片版本回读通过（截图 `build\shots\update-*.png`）。
- **旧版 GUI 自更新实测（v1.2.0 → v1.2.1）**：隔离目录放入 v1.2.0 启动器副本，启动后自动从码云发现 v1.2.1 并弹出「发现启动器新版本 v1.2.1」弹窗（截图 `build\shots\selfupd-1-modal-s.png`，显示当前 v1.2.0 → 最新版 v1.2.1、更新包 179.5 KB）；点击「立即更新」后日志记录 `LAUNCHER_UPDATE_BEGIN`、`SELFUPDATE_APPLIED`、`LAUNCHER_UPDATED to=1.2.1`，目标 exe 文件版本变为 `1.2.1.0`、SHA256 `7a114c51…` 与 GitHub/码云发行资产一致；新版以 `--updated-from 1.2.0 --updated-to 1.2.1` 重启并复查 `hasUpdate=False`。

---

## 5. 回滚路径

1. **卸载全套（保留学习数据）**：开始菜单「高考百日逆袭 → 卸载全套」，选择「否」；或 `卸载.exe --silent`。仅移除启动器，保留 `%LOCALAPPDATA%\BainianNixi` 下的学科与学习数据。
2. **彻底卸载**：卸载时选择「是」，或 `卸载.exe --silent --all`；会停止服务并删除启动器目录、八门学科目录、快捷方式、卸载注册表项与 `%LOCALAPPDATA%\BainianNixiLauncher` 配置。
3. **回滚单个学科到未安装**：启动器内「停止运行」后删除 `%LOCALAPPDATA%\BainianNixi\<key>`（或 `--selftest ... --cleanup` 清理全部），不影响 `源\` 与离线安装包。
4. **回滚更新**：更新前的学习数据（`data\app.db*`、`uploads\`、`backups\`）保留在学科目录中；如需回到旧版本，删除该学科目录后用启动器「一键安装」重新部署离线包版本（再用旧版安装包装回旧 exe 即可）。
5. **回滚配置**：删除 `%LOCALAPPDATA%\BainianNixiLauncher\config.json`（与 `update-cache.json`）即恢复默认；也可在设置弹窗点击「恢复默认端口」清除端口覆盖。如需保留请按 `YYYYMMDD` 备份并记录 SHA256。
6. **回滚启动器/安装包版本**：旧版 `百日逆袭启动器.exe` + `runtime\` + `源\` 整体替换即可；安装程序无系统服务、无驱动，唯一系统写入为当前用户快捷方式与 HKCU 卸载项（卸载即清除）。

### 已知风险与限制

- `百日逆袭启动器.exe`、全套安装包与各学科新版 exe 未做代码签名，首次运行可能出现 SmartScreen「未知发布者」提示；正式分发请按 `..\安装包\代码签名配置说明.md` 使用受信任证书签名。
- 版本检查优先使用码云 OpenAPI（`gitee.com/api/v5` 匿名只读，无需令牌；启动检查 8 个仓库 + 4 份校验清单 + 4 次 HEAD，结果缓存 12 小时）；匿名请求被限流（403）时自动回退码云发行版页面 JSON 端点，两条通道均不可用时才提示检查失败并保留缓存，此时可配置局域网 `updateFeed`（或手动从码云发行版下载新版 exe 安装）绕过。
- 码云 Release API 不返回资产 SHA256 与大小：启动器依赖发行版中的 `SHA256SUMS.txt` 获取哈希、HEAD 获取大小。若后续发布未附 `SHA256SUMS.txt`，则仅做大小与安装后版本号校验；建议发布脚本保持附带 `SHA256SUMS.txt`。
- 新版 exe 的静默安装沿用各学科安装器的命令行参数；若学科安装目录所在路径含空格，旧版学科安装器的 `--dir=` 解析可能失败，此时更新会明确报错并保留原目录，可手动运行已下载的安装包覆盖安装。
- 语文、英语、历史、地理在码云以免安装便携版 zip 发布：启动器会检测并原地升级便携包（保留 `data\app.db*`、`uploads`、`backups`）；升级后在学科目录中会带有便携包的 `node.exe`、`百日逆袭.exe` 与 `使用说明.txt`，不影响启动器拉起服务。若后续这四门学科提供 exe 安装包，启动器会优先使用 exe 安装器更新，无需修改代码。
- Windows 7 支持为兼容性补丁：开发机为 Windows 10，未在 Windows 7 实机回归；如目标机仍提示缺少入口点/退出码 `0xC0000139`/`0xC0000135`，请先安装 Windows 7 SP1 与系统更新（KB2533623 等），或升级到 Windows 10/11。若仍失败，启动器会给出可读错误而不是只显示日志标题。
- 全套安装包默认写入 `%LOCALAPPDATA%`（无需管理员权限）；若选择其他盘符或系统目录，请确保当前用户有写权限。
- 卸载采用延迟删除自身与安装目录（约 2 秒后由系统命令完成）；若安装目录正被其他程序占用，可能需要稍后手动删除残留目录。
- 地理学科离线包取自工作区 `百日逆袭（地理）` 当前已构建版本；该学科继续迭代后重新运行 `tools\build-full-installer.ps1` 即可刷新。
