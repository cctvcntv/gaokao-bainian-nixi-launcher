# 高考百日逆袭 · 学习启动器（Windows）

面向高中生的本地学习启动台：把一个精致可爱的窗口，变成语文、数学、英语、物理、化学、生物、历史、地理八门学科网站的**统一入口**——一键安装部署、一键启动/停止、一键打开浏览器学习、启动时自动检查学科新版本并一键更新。另附**全套离线安装包**，在新装的 Windows 电脑上双击即可一次装好启动器、Node.js 运行时、八门学科网站与全部依赖。

- GitHub 仓库：`https://github.com/cctvcntv/gaokao-bainian-nixi-launcher`
- 码云（Gitee）镜像仓库：`https://gitee.com/my2021eof/gaokao-bainian-nixi-launcher`
- 学科发行版（码云 Releases）：`https://gitee.com/my2021eof/gaokao-bainian-nixi-<key>/releases`（key：chinese/math/english/physics/chemistry/biology/history/geography）
- 全套安装包：`..\安装包\高考百日逆袭·全套安装包-v1.0.0.exe`（约 49.4 MB，离线安装，含 8 门学科）
- 启动器本体：`百日逆袭启动器.exe`（约 140 KB；随目录携带 `runtime\node.exe` 与 `源\` 离线安装包）

---

## 1. 环境速查

| 项目 | 说明 |
|---|---|
| 运行平台 | Windows 10 / 11 x64（使用系统自带 .NET Framework 4.x；无需安装 Node.js、npm 或数据库） |
| 内置运行时 | `runtime\node.exe`（Node.js v22.23.1，八门学科服务共用） |
| 安装源 | `源\manifest.json` + 8 个学科离线安装包（`<key>-<version>.zip`，内置 express/multer 运行时依赖） |
| 配置与日志 | `%LOCALAPPDATA%\BainianNixiLauncher\config.json`、`launcher.log`、`setup.log`、`update-cache.json` |
| 学科安装目录 | `%LOCALAPPDATA%\BainianNixi\<key>\`（key：chinese/math/english/physics/chemistry/biology/history/geography） |
| 服务日志 / 运行态 | `<安装目录>\logs\server.log`、`<安装目录>\.bainian-runtime.json` |
| 默认账号 | 各学科首次启动自动初始化数据库并创建：`student / 123456`（登录后请在学科设置中修改密码） |
| 界面尺寸 | 启动器逻辑 1120×740、安装程序逻辑 880×700；按系统 DPI 自动缩放，高缩放小屏自动等比缩小适配 |
| 学科端口 | 语文 8792 / 数学 8787 / 英语 8789 / 物理 8788 / 化学 8791 / 生物 8790 / 历史 8793 / 地理 8794（候选 8793）；被占用自动切换备用端口（默认 +100 起） |

### 配置字段（`%LOCALAPPDATA%\BainianNixiLauncher\config.json`）

| 字段 | 说明 | 默认（留空时） |
|---|---|---|
| `sourceDir` | 本地离线包目录（含 `manifest.json`） | `<启动器目录>\源` |
| `httpSource` | HTTP 安装源地址（局域网/互联网） | 不使用 HTTP 源 |
| `installRoot` | 学科安装根目录 | `%LOCALAPPDATA%\BainianNixi` |
| `checkUpdatesOnStartup` | 启动时是否自动检查学科新版本 | `true` |
| `updateFeed` | 自定义更新源（URL 或本地 JSON 路径）；留空为默认码云源 | 码云 Releases（Gitee） |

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
│                              build-portable-releases.ps1（免安装便携发行包）、publish-gitee-releases.ps1（码云发行版发布）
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

### 2.2 启动检查学科新版本（默认码云 Gitee 源）

- 启动器启动后在后台检查八门学科在码云的最新发行版（仓库 `my2021eof/gaokao-bainian-nixi-<key>`，通过 `https://gitee.com/api/v5/repos/my2021eof/gaokao-bainian-nixi-<key>/releases/latest` 匿名读取版本号 `tag_name`、说明 `body`、创建时间与资产 `assets`，无需内置任何令牌）。
- 容错：码云 OpenAPI 匿名访问可能被限流（HTTP 403 `Rate Limit Exceeded`）；此时启动器自动回退到码云发行版页面 JSON 端点 `https://gitee.com/my2021eof/gaokao-bainian-nixi-<key>/releases/latest`（`Accept: application/json`，返回 `release.tag.name` 与 `attach_files[].cli_download_url`），两条通道均不依赖令牌，解析结果一致。
- 码云 Release 接口不返回资产大小与 SHA256：启动器自动读取发行版附带的 `SHA256SUMS.txt` 资产解析 exe 安装包哈希，并通过 HTTP `HEAD` 探测安装包大小；两者均作为更新校验依据（若未来发行版缺少 `SHA256SUMS.txt`，则仅按大小与安装后版本号校验）。
- 检查结果缓存到 `update-cache.json`（`sourceKey=gitee`，12 小时内复用，避免频繁请求；也支持离线沿用缓存）。网络失败时保留缓存并静默跳过，不打扰学习。
- 发现新版本时自动弹出「发现 N 门学科新版本」窗口：逐行显示 `当前版本 → 新版本`、安装包大小与「更新」按钮，底部提供「全部更新」「稍后再说」。关闭弹窗后，对应卡片信息行变为橙色「发现新版本 vX · 点击更新」，可随时点击再次打开。
- 更新流程（单科或全部）：自动停止该学科运行中的服务 → 从码云 Releases 下载新版 exe 到临时目录（显示进度）→ 校验大小与 SHA256（不匹配立即中止，原安装不受影响）→ 按学科静默执行新版 exe 安装程序（安装到当前学科目录）→ 校验安装后版本号达到新版 → 状态回读为「尚未运行」，原有 `data\app.db` 学习数据保留。
- 数学安装器使用 `--silent --dir "<目录>" --no-desktop --no-startmenu --no-launch`；物理/化学/生物等安装器使用 `--silent --dir=<目录> --no-shortcut`，并带通用参数兜底。
- 页脚「检查更新」可随时手动强制检查；「安装源与更新设置」可开关"启动时自动检查学科新版本"。
- 码云发行版现状（均通过 `tools\publish-gitee-releases.ps1` 发布）：数学 v1.5.1、物理 v1.2.0、化学 v1.0.0、生物 v1.0.0 附独立 exe 安装包及更新资产，启动器可检测并自动更新；语文 v1.0.0、英语 v1.2.0、历史 v1.0.0、地理 v1.0.0 当前以免安装便携版 zip 发布（解压双击「百日逆袭.exe」即用），无 exe 安装器，启动器仅记录远端版本、不产生更新提示，后续如附带 exe 安装包将自动参与更新。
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

### 2.3 全套安装程序

- `高考百日逆袭·全套安装包-v1.0.0.exe` 内置：启动器、Node.js v22.23.1 运行时、8 门学科离线安装包与依赖、卸载程序。全程离线，无需联网。
- 安装界面（880×700，自绘圆角 + 奶油白/品牌绿 + 卡通装饰）：
  1. **配置页**：安装位置（默认 `%LOCALAPPDATA%\Programs\BainianNixiLauncher`，无需管理员权限，可浏览更改）、安装内容（8 门学科彩色卡片 + 版本号、内置依赖说明）、安装选项（桌面快捷方式 / 开始菜单快捷方式 / 预装全部八门学科网站（保留已有学习数据） / 安装完成后启动启动器）。
  2. **安装明细页**：大号百分比 + 当前阶段 + 实时字节/文件数 + 渐变流动进度条；5 步进度明细（准备环境 / 释放启动器与 Node 运行时 / 释放学科离线安装包 / 部署学科网站 / 快捷方式与卸载信息）；8 门学科的逐科状态卡片（等待 / 部署中 xx% / 完成 / 跳过 / 失败）；完成后显示「打开安装目录」与「完成」。
- 预装学科部署到 `%LOCALAPPDATA%\BainianNixi\<key>\`（若已有 `installRoot` 配置则尊重之），升级安装时保留原有 `data\app.db*`、`uploads\`、`backups\` 学习数据。
- 安装完成后写入：桌面快捷方式「高考百日逆袭启动器」、开始菜单「高考百日逆袭」文件夹（学习启动器 / 卸载全套）、`HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\BainianNixiLauncher` 卸载项、`<安装目录>\.bainian-suite.json` 安装清单。
- 卸载：开始菜单「卸载全套」或运行 `<安装目录>\卸载.exe`；可选择「仅卸载启动器（保留学科与学习数据）」或「同时删除八门学科与学习数据」。

---

## 3. 分步命令

### 3.1 使用全套安装包（新电脑推荐）

1. 双击 `高考百日逆袭·全套安装包-v1.0.0.exe`。
2. 配置页确认安装位置与勾选项（默认已全选：快捷方式、预装 8 门学科、完成后启动）。
3. 点击「开始安装」，观看实时进度与逐学科部署状态（约 10 秒）。
4. 完成后点击「完成」，启动器自动打开并显示 8 门学科全部已安装；点击任意学科「启动运行」→「开始学习」即可。

静默安装（自动化 / 批量部署）：

```powershell
# 默认安装到当前用户目录 + 预装 8 门学科 + 创建快捷方式 + 写入卸载项
.\高考百日逆袭·全套安装包-v1.0.0.exe --silent

# 常用参数：--dir <目录>  --subjects-dir <学科根目录>  --no-shortcuts  --no-preinstall
#           --no-launch / --launch  --log <日志>  --progress <进度JSON>
.\高考百日逆袭·全套安装包-v1.0.0.exe --silent --dir "D:\Apps\BNLauncher" --no-shortcuts --log setup.log --progress progress.json

# 卸载：--silent（保留学科与学习数据）/ --silent --all（全部删除）
& "$env:LOCALAPPDATA\Programs\BainianNixiLauncher\卸载.exe" --silent --all
```

### 3.2 使用启动器本体（开发目录或解压离线包）

1. 双击 `百日逆袭启动器.exe`，卡片显示八门学科状态（初始为「尚未安装」）。
2. 点击「一键安装」→ 等待进度完成 → 点击「启动运行」→ 点击「开始学习」（默认浏览器打开，首次账号 `student / 123456`）。
3. 页脚「检查更新」手动检查学科新版本；「安装源设置」配置本地离线包目录 / HTTP 安装源 / 启动自动检查开关；「打开应用目录」打开 `%LOCALAPPDATA%\BainianNixi`。

HTTP 安装源模拟验证：`node build\http-test-server.cjs 源 8799`（临时静态服务，仅供测试）。

### 3.3 命令行工具与自动化验证

```powershell
# 端到端自测（本地离线源，8 门学科 + 更新流程；44 项）
.\百日逆袭启动器.exe --selftest build\selftest-report.json
# 自测后保留安装目录；或仅清理部署的学科目录
.\百日逆袭启动器.exe --selftest build\selftest-report.json --keep
.\百日逆袭启动器.exe --selftest build\cleanup-report.json --cleanup
# 真实码云更新检查报告（默认码云 Releases 源）
.\百日逆袭启动器.exe --updatecheck build\gitee-updatecheck.json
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
| `build\selftest-report.json` | `ok=true`，**44 项全通过**：5 项基础安全校验 + 8 门学科 ×（一键安装 / 启动与接口 / 运行状态回读 / 停止与端口释放）+ 清理回读 + 6 项更新校验（版本比较、码云 Release 解析与 exe 资产选择及 SHA256SUMS 解析、模拟更新源发现新版、下载校验并静默安装 exe、SHA256 不匹配拒绝更新、验证后恢复离线版本） |
| `build\selftest-http-report.json` | `ok=true`，**53 项全通过**：HTTP 安装源清单加载 + 8 门学科全部经 HTTP 下载校验安装运行 |
| `build\selftest-installed-app.json` | `ok=true`，**41 项全通过**：把全套安装包静默安装到隔离目录（且从 PATH 移除 Node），用安装后的启动器与内置运行时完成全量自测（未随附 mock 时自动跳过模拟更新 E2E） |
| `build\gitee-updatecheck.json` | `ok=true`：默认码云源真实检查成功（`source=码云 Releases`）；OpenAPI 通道正常时约 5.7 秒；OpenAPI 匿名限流（403）时自动回退发行版页面 JSON 端点，约 8.6 秒仍成功；8 个学科仓库均读取到 `remoteVersion` 且与本地一致、无误报更新；数学/物理/化学/生物正确解析出 exe 资产名、码云下载 URL、大小（HEAD）与 SHA256（`SHA256SUMS.txt`，与本地安装包一致）；语文/英语/历史/地理以免安装便携包发布，正常忽略 |
| `build\gitee-releases-report.json` | 码云 8 个学科仓库发行版核验：`chinese v1.0.0`、`math v1.5.1`、`english v1.2.0`、`physics v1.2.0`、`chemistry v1.0.0`、`biology v1.0.0`、`history v1.0.0`、`geography v1.0.0`，资产下载 URL 匿名 `HEAD` 均返回 200 及正确大小（约 34–40 MB） |
| `build\installed-status.json` | 全套安装包默认安装后，8 门学科全部 `installed=true`，版本 1.0.0/1.5.1/1.2.0 等正确 |
| 界面截图 `build\shots\`（250% DPI 真实窗口 PrintWindow） | 启动器：`final-1-uninstalled-s.png`（全部未安装+一键安装）、`final-2-installing-s.png`（安装中进度）、`final-3-installed-stopped-s.png`（尚未运行+开始学习禁用）、`final-4-running-s.png`（运行中+开始学习使能+Toast）、`final-6-stopped-again-s.png`（停止后恢复禁用）、`final-7-settings-s.png`（安装源与更新设置，含自动检查开关）、`full-1-all-installed-s.png`、`full-2-running-s.png`（8 门已安装 6 门同时运行）；更新：`update-1-modal-s.png`（发现 3 门新版本弹窗）、`update-2-progress-s.png`、`update-3-done-s.png`（全部更新完成）、`update-4-cards-s.png`（更新后版本号）；全套安装：`suite-1-config-s.png`（配置页）、`suite-2-progress-s.png`（42% 实时部署明细）、`suite-4-done-s.png`（完成页）、`suite-5-launcher-s.png`（安装后启动器 8/8 已安装） |

### 4.2 关键实测记录

- 更新流程（模拟更新源）：启动 → 自动弹出 3 门学科 `v1.5.1/v1.2.0 → v9.9.9` → 全部更新 → 逐科下载、SHA256 校验、静默安装 exe、版本校验 → 弹窗显示「已是最新 v9.9.9」→ 卡片信息行显示新版本号；临时缓存旧哈希时会被 SHA256 校验拦截并给出「重试」提示，清理缓存后正常更新成功。
- 码云真实检查（`--updatecheck`）：`source=码云 Releases`，OpenAPI 正常时 5.7 秒完成 8 个仓库检查；随后在 OpenAPI 匿名限流（403）状态下复测，日志记录 `UPDATE_GITEE_API_FALLBACK` 后自动回退网页 JSON 端点，8.6 秒仍返回 `ok=true`，数学 1.5.1（38454784 字节 / SHA256 `470d14da…`）、物理 1.2.0（39725568 / `de131198…`）、化学 1.0.0（39287808 / `8876c765…`）、生物 1.0.0（38726656 / `c70ec1b8…`）资产 URL、大小与 SHA256 全部正确解析；4 门便携版学科版本一致、不误报更新。
- 全套安装包静默安装（隔离目录 + 移除 Node 的 PATH）：9.7 秒完成，进度文件最终 `percent=100`；8 门学科全部就绪；安装后的启动器自测 41 项全通过；`卸载.exe --silent --all` 后程序目录、学科目录与配置目录全部清除。
- 全套安装包界面安装：配置页 → 点击「开始安装」→ 42% 时显示「正在部署 语文… 已部署 405/854 个文件 · 3.0 MB / 49.3 MB」→ 100% 完成页 → 点击「完成」自动启动已安装的启动器并显示 8/8 已安装；桌面快捷方式、开始菜单文件夹与卸载注册表项均已核验。
- 「开始学习」：默认浏览器（Yandex Browser）窗口标题由其他页面切换为 `百日逆袭 · 高考语文`，确认打开了本地学科站点。
- 并发启动 6 门（语文/数学/英语/物理/历史/地理）：全部成功；本机默认端口被开发态服务占用时自动分配备用端口（8892/8887/8889/8888/8793/8894）。

### 4.3 需求对照

| 需求 | 实现与验证 |
|---|---|
| 启动时检测学科网站 exe 新版本（默认源由 GitHub 改为码云），提示下载安装新版 | `UpdateService` 后台检查各学科码云 `releases/latest`（匿名 API，缓存 12h）；从 `SHA256SUMS.txt` 解析 SHA256、HEAD 探测大小；发现新版自动弹出更新弹窗，卡片信息行同步提示；下载 exe → 大小与 SHA256 校验 → 静默安装 → 版本验证；见 `gitee-updatecheck.json` 与 `update-*.png` |
| 将每个学科网站发行版发布到码云对应学科项目 | 码云 8 个仓库 `my2021eof/gaokao-bainian-nixi-<key>` 均已创建 `v<版本>` 发行版并上传资产：数学/物理/化学/生物为原 exe 安装包与更新资产（SHA256 与 GitHub 一致），语文/英语/历史/地理为免安装便携发行包（离线源 + Node 运行时 + 启动器 + 使用说明）；各发行版均附 `SHA256SUMS.txt`；发布脚本 `tools\publish-gitee-releases.ps1`；核验见 `gitee-releases-report.json` |
| 生成含各科网站与全部依赖的完整安装包，安装界面详细、精美可爱、实时进度，可在新装 Windows 完整安装运行 | `高考百日逆袭·全套安装包-v1.0.0.exe`（49.43 MB）：内置启动器 + Node.js 运行时 + 8 门学科离线包 + 全部依赖 + 卸载程序；配置页/进度明细/逐科状态/完成页；隔离目录 + 剥离 Node PATH 的静默安装与安装后自测全通过；界面实测见 `suite-*.png` |
| 启动器项目上传 GitHub 与码云 | GitHub 仓库 `https://github.com/cctvcntv/gaokao-bainian-nixi-launcher`、码云仓库 `https://gitee.com/my2021eof/gaokao-bainian-nixi-launcher`（源码、工具、离线源、安装程序源码、README、LICENSE），Release `v1.0.0` 附带启动器、全套安装包、离线安装源与 SHA256SUMS |

---

## 5. 回滚路径

1. **卸载全套（保留学习数据）**：开始菜单「高考百日逆袭 → 卸载全套」，选择「否」；或 `卸载.exe --silent`。仅移除启动器，保留 `%LOCALAPPDATA%\BainianNixi` 下的学科与学习数据。
2. **彻底卸载**：卸载时选择「是」，或 `卸载.exe --silent --all`；会停止服务并删除启动器目录、八门学科目录、快捷方式、卸载注册表项与 `%LOCALAPPDATA%\BainianNixiLauncher` 配置。
3. **回滚单个学科到未安装**：启动器内「停止运行」后删除 `%LOCALAPPDATA%\BainianNixi\<key>`（或 `--selftest ... --cleanup` 清理全部），不影响 `源\` 与离线安装包。
4. **回滚更新**：更新前的学习数据（`data\app.db*`、`uploads\`、`backups\`）保留在学科目录中；如需回到旧版本，删除该学科目录后用启动器「一键安装」重新部署离线包版本（再用旧版安装包装回旧 exe 即可）。
5. **回滚配置**：删除 `%LOCALAPPDATA%\BainianNixiLauncher\config.json`（与 `update-cache.json`）即恢复默认；如需保留请按 `YYYYMMDD` 备份并记录 SHA256。
6. **回滚启动器/安装包版本**：旧版 `百日逆袭启动器.exe` + `runtime\` + `源\` 整体替换即可；安装程序无系统服务、无驱动，唯一系统写入为当前用户快捷方式与 HKCU 卸载项（卸载即清除）。

### 已知风险与限制

- `百日逆袭启动器.exe`、全套安装包与各学科新版 exe 未做代码签名，首次运行可能出现 SmartScreen「未知发布者」提示；正式分发请按 `..\安装包\代码签名配置说明.md` 使用受信任证书签名。
- 版本检查优先使用码云 OpenAPI（`gitee.com/api/v5` 匿名只读，无需令牌；启动检查 8 个仓库 + 4 份校验清单 + 4 次 HEAD，结果缓存 12 小时）；匿名请求被限流（403）时自动回退码云发行版页面 JSON 端点，两条通道均不可用时才提示检查失败并保留缓存，此时可配置局域网 `updateFeed`（或手动从码云发行版下载新版 exe 安装）绕过。
- 码云 Release API 不返回资产 SHA256 与大小：启动器依赖发行版中的 `SHA256SUMS.txt` 获取哈希、HEAD 获取大小。若后续发布未附 `SHA256SUMS.txt`，则仅做大小与安装后版本号校验；建议发布脚本保持附带 `SHA256SUMS.txt`。
- 新版 exe 的静默安装沿用各学科安装器的命令行参数；若学科安装目录所在路径含空格，旧版学科安装器的 `--dir=` 解析可能失败，此时更新会明确报错并保留原目录，可手动运行已下载的安装包覆盖安装。
- 语文、英语、历史、地理当前在码云仅发布免安装便携版 zip（无独立 exe 安装器），启动器不会弹出 exe 更新提示；待这四门学科提供 exe 安装包并上传到对应码云发行版后，启动器会自动开始检测与提示，无需修改代码。
- 全套安装包默认写入 `%LOCALAPPDATA%`（无需管理员权限）；若选择其他盘符或系统目录，请确保当前用户有写权限。
- 卸载采用延迟删除自身与安装目录（约 2 秒后由系统命令完成）；若安装目录正被其他程序占用，可能需要稍后手动删除残留目录。
- 地理学科离线包取自工作区 `百日逆袭（地理）` 当前已构建版本；该学科继续迭代后重新运行 `tools\build-full-installer.ps1` 即可刷新。
