# 高考百日逆袭 · 学习启动器（Windows）

面向高中生的本地学习启动台：把语文、数学、英语、物理、化学、生物、历史、地理八门学科网站收进一个精致可爱的窗口，**一键安装部署、一键启动/停止、一键打开浏览器开始学习**。全程本地运行，学习数据保存在本机。

---

## 1. 环境速查

| 项目 | 说明 |
|---|---|
| 运行平台 | Windows 10 / 11 x64（使用系统自带 .NET Framework 4.x，无需安装 Node.js、npm 或数据库） |
| 启动器本体 | `百日逆袭启动器.exe`（约 107 KB，单文件；随包携带图标与高 DPI 适配清单） |
| 内置运行时 | `runtime\node.exe`（Node.js v22.23.1，供八门学科服务共用） |
| 安装源 | `源\manifest.json` + 8 个学科离线安装包（`<key>-<version>.zip`，内置 express/multer 运行时依赖） |
| 配置与日志 | `%LOCALAPPDATA%\BainianNixiLauncher\config.json`、`launcher.log` |
| 学科安装目录 | `%LOCALAPPDATA%\BainianNixi\<key>\`（key：chinese/math/english/physics/chemistry/biology/history/geography） |
| 学科服务日志 | `<安装目录>\logs\server.log` |
| 运行状态文件 | `<安装目录>\.bainian-runtime.json`（记录启动器拉起的服务 PID 与端口） |
| 默认账号 | 各学科首次启动自动初始化数据库并创建：`student / 123456`（登录后请在学科设置中修改密码） |
| 界面尺寸 | 逻辑 1120×740，按系统 DPI 自动缩放；高缩放小屏时自动等比缩小，避免超出屏幕 |

### 学科端口分配

| 学科 | 首选端口 | 备用端口（首选被占用时自动尝试） | 独占安装目录 | 离线包版本 |
|---|---|---|---|---|
| 语文 | 8792 | 8892–8932 | `chinese` | 1.0.0 |
| 数学 | 8787 | 8887–8927 | `math` | 1.5.1 |
| 英语 | 8789 | 8889–8929 | `english` | 1.2.0 |
| 物理 | 8788 | 8888–8928 | `physics` | 1.2.0 |
| 化学 | 8791 | 8891–8931 | `chemistry` | 1.0.0 |
| 生物 | 8790 | 8890–8930 | `biology` | 1.0.0 |
| 历史 | 8793 | 8893–8933 | `history` | 1.0.0 |
| 地理 | 8794（候选 8793） | 8894–8934 | `geography` | 1.0.0 |

> 服务只监听 `127.0.0.1`；端口被其他程序占用时自动切到空闲端口并写入 `launcher.log`（`PORT_FALLBACK`）。并发点击多门「启动运行」时，内部对端口做预留，避免抢占。

### 目录结构

```
启动器\
├─ 百日逆袭启动器.exe        可直接运行的启动器
├─ runtime\node.exe          内置 Node.js 运行时
├─ 源\manifest.json + *.zip  8 门学科离线安装包与清单（离线安装源）
├─ assets\app.manifest       DPI 感知与系统兼容声明
├─ src\                      C# 源码（AppEnv / Models / LauncherCore / NativeMethods / Theme / MainForm / SelfTest / Program）
├─ tools\                    build.ps1（一键构建）、pack-sources.mjs（打离线包）、make-icon.ps1（图标）、ui-check.ps1（界面自动化验证）
└─ build\                    构建中间产物、自测报告（selftest*.json）、真实界面截图（shots\）、HTTP 测试静态服务器脚本
```

---

## 2. 执行约定

1. **启动方式**：双击 `百日逆袭启动器.exe`；单实例（重复启动会激活已有窗口）。
2. **状态含义**：`尚未安装`、`安装中`、`尚未运行`、`启动中`、`运行中`、`停止中`（仅当安装源清单中缺少某学科时显示 `敬请期待`）。
3. **按钮规则**：
   - 尚未安装：显示「一键安装」；
   - 安装完成：显示「启动运行」，右侧「开始学习」保持禁用；
   - 运行中：左侧变为「停止运行」，「开始学习」变为可用的绿色按钮；
   - 停止后：「开始学习」恢复禁用。
4. **一键安装流程**：从安装源读取/下载 zip → 大小与 SHA256 校验 → 安全解压（拒绝 `..` 路径穿越）→ 切换到安装目录 → 写入 `.bainian-app.json` → 进入「尚未运行」。卡片内实时显示阶段、百分比、已部署文件数与字节数；失败自动清理并弹出提示。
5. **安装源优先级**：在「安装源设置」中配置了 HTTP 源且可连通 → 使用 HTTP 源；否则使用本地 `源\` 目录；HTTP 不可用时自动回退本地离线包。
6. **服务生命周期**：服务进程独立于启动器（stdout/stderr 重定向到 `logs\server.log` 文件句柄），**关闭启动器不会停止已运行的服务**；再次打开启动器会自动回读运行状态。停止时按运行状态文件 PID + 命令行匹配安装目录的 `node.exe` 进程结束，并确认端口释放。
7. **安全边界**：启动器不写注册表、不改系统目录，仅写入 `%LOCALAPPDATA%`。只识别/停止由启动器部署目录（`%LOCALAPPDATA%\BainianNixi\<key>`）对应的服务；其他目录（如开发环境）的同学科服务不会被误判为「运行中」，也不会被停止。
8. **退出保护**：有学科正在安装时关闭窗口会二次确认，退出会中断本次安装（下次重新安装即可）。

---

## 3. 分步命令

### 3.1 日常使用

1. 双击 `百日逆袭启动器.exe`，窗口列出八门学科卡片与状态。
2. 点击目标学科的「一键安装」，等待进度完成（本地离线包通常 1–3 秒）。
3. 点击「启动运行」，等待状态胶囊变为「运行中」（通常 0.7–2 秒）。
4. 点击「开始学习」，系统默认浏览器打开 `http://127.0.0.1:<端口>/`（首次可用 `student / 123456` 登录）。
5. 学习结束点击「停止运行」释放端口；也可保持运行，直接关闭启动器。
6. 右下角链接：「打开应用目录」打开 `%LOCALAPPDATA%\BainianNixi`；「安装源设置」配置本地离线包目录与 HTTP 安装源。

### 3.2 配置 HTTP 安装源

- 在「安装源设置」填写服务根地址（如 `http://192.168.1.10:8799/`）或完整清单地址（`.../manifest.json`），保存后自动拉取清单并刷新可安装状态。
- 清单格式（`manifest.json`）：

```json
{
  "schema": 1,
  "subjects": {
    "math": {
      "name": "数学",
      "packageName": "gaokao-100-math-beijing",
      "version": "1.5.1",
      "file": "math-1.5.1.zip",
      "size": 3416381,
      "sha256": "<64 位十六进制 SHA256>"
    }
  }
}
```

- 本机模拟验证可用：`node build\http-test-server.cjs 源 8799`（临时静态服务，仅供测试）。

### 3.3 自动化验证命令

```powershell
# 端到端自测（本地离线源）：8 门学科 安装→启动→健康检查/登录→状态回读→停止→清理，报告为 JSON
.\百日逆袭启动器.exe --selftest build\selftest-report.json
# 自测后保留安装目录（用于界面验证）
.\百日逆袭启动器.exe --selftest build\selftest-report.json --keep
# 仅停止服务并清理启动器部署的学科目录
.\百日逆袭启动器.exe --selftest build\cleanup-report.json --cleanup

# 界面自动化（真实窗口 + 模拟点击 + PrintWindow 截图）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui-check.ps1 -Flow uninstalled
powershell -NoProfile -ExecutionPolicy Bypass -File tools\ui-check.ps1 -Flow full
```

自测退出码：`0` 全部通过，`1` 存在失败项（命令为 GUI 程序，可用 `Start-Process -Wait -PassThru` 获取退出码）。

### 3.4 重新构建

前提：Node.js 22+ 与 .NET Framework 4.x 的 `csc.exe`。在 `启动器` 目录执行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\build.ps1
```

脚本步骤：复制 `runtime\node.exe` → 准备 `build\deps`（express + multer 生产依赖）→ `node tools\pack-sources.mjs` 重新打包 8 门学科离线包与 `manifest.json` → `tools\make-icon.ps1` 生成多尺寸图标 → `csc.exe` 编译 `百日逆袭启动器.exe`。修改任一学科项目后重新执行本脚本即可发布新版本。

### 3.5 配置字段

`%LOCALAPPDATA%\BainianNixiLauncher\config.json`：

| 字段 | 说明 | 留空时 |
|---|---|---|
| `sourceDir` | 本地离线包目录（含 `manifest.json`） | `<启动器目录>\源` |
| `httpSource` | HTTP 安装源地址 | 不使用 HTTP 源 |
| `installRoot` | 学科安装根目录 | `%LOCALAPPDATA%\BainianNixi` |

---

## 4. 验证清单

### 4.1 自动化证据（已实测通过）

| 证据 | 结果 |
|---|---|
| `build\selftest-report.json` | `ok=true`，**38 项全通过**：5 项基础校验 + 8 门学科 ×（一键安装 / 启动与接口 / 运行状态回读 / 停止与端口释放）+ 清理后状态回读 |
| `build\selftest-http-report.json` | `ok=true`，**47 项全通过**：HTTP 安装源清单加载、8 门学科全部从 HTTP 下载并 SHA256 校验后安装运行 |
| 基础安全校验 | 篡改安装包被 SHA256 校验拒绝；含 `../` 的恶意 zip 条目被拒绝且未写出目标目录 |
| 真实窗口截图 | `build\shots\`（2800×1850，250% DPI，PrintWindow 抓取）：`final-1-uninstalled-s.png`（全部尚未安装 + 一键安装）、`final-2-installing-s.png`（安装中 47% 进度）、`final-3-installed-stopped-s.png`（尚未运行 + 开始学习禁用）、`final-4-running-s.png`（运行中 + 开始学习使能 + 完成提示）、`final-6-stopped-again-s.png`（停止后开始学习恢复禁用）、`final-7-settings-s.png`（安装源设置）、`full-1-all-installed-s.png`、`full-2-running-s.png`（8 门已安装，6 门同时运行） |

### 4.2 需求对照核对表

| 需求 | 实现与验证 |
|---|---|
| 列出全部学科网站状态 | 8 张学科卡片 + 状态胶囊（尚未安装 / 尚未运行 / 运行中 / 安装中 / 启动中 / 停止中） |
| 未安装显示一键安装 | `final-1-uninstalled-s.png`，每门学科均显示带下载图标的「一键安装」 |
| 尚未运行按钮为「启动运行」 | `final-3-installed-stopped-s.png` |
| 启动后使能「开始学习」 | `final-4-running-s.png`；自测中 `/api/health` 与默认账号登录均通过 |
| 运行时按钮为「停止运行」 | `final-4-running-s.png`、`full-2-running-s.png` |
| 停止后不使能「开始学习」 | `final-6-stopped-again-s.png`；自测确认端口关闭、状态回读为 Stopped |
| 点击「开始学习」打开默认浏览器 | 实测本机默认浏览器（Yandex Browser）弹出 `百日逆袭 · 高考语文` 站点窗口；地址为本机 `http://127.0.0.1:<端口>/` |
| 一键安装在后台自动完成并显示实时进度 | 后台线程执行；卡片内显示阶段文案、百分比、进度条、已部署文件数与字节数（`final-2-installing-s.png`） |
| 精致美观可爱、学习软件风格 | 奶油白背景 + 柔和光斑 + 品牌绿渐变 Logo + 八学科彩色渐变卡片 + 圆角投影 + 呼吸状态点 + Toast 轻提示 + 流沙进度条；250% DPI 实测截图见上 |

### 4.3 实测记录摘要（本机 3840×2400，250% 缩放）

- 8 门学科端到端（本地离线源）：安装（校验+解压部署）0.42–0.59 s、启动 0.67–1.80 s、停止 0.24–0.28 s。
- HTTP 源模式：安装（下载+校验+部署）0.42–0.58 s，8 门全部成功。
- 并发启动 6 门（语文/数学/英语/物理/历史/地理）：全部成功；因本机 8792 等端口被开发态服务占用，自动分配为 8892/8887/8889/8888/8793/8894；全新环境将使用首选端口。

---

## 5. 回滚路径

1. **回滚单个学科到未安装**：在启动器点击「停止运行」→ 删除 `%LOCALAPPDATA%\BainianNixi\<key>` 目录（不影响 `源\` 安装包，可随时重装）。
2. **一键清理全部学科**：`.\百日逆袭启动器.exe --selftest build\cleanup-report.json --cleanup`。
3. **回滚配置**：删除 `%LOCALAPPDATA%\BainianNixiLauncher\config.json` 即恢复默认（本地离线包、默认安装根目录）；如需保留旧配置，请先按 `YYYYMMDD` 备份并记录 SHA256。
4. **回滚启动器版本**：完整备份旧版 `百日逆袭启动器.exe`、`runtime\node.exe`、`源\` 后整体替换即可；启动器不写注册表、不装系统服务，无残留。
5. **学习数据备份**：各学科学习进度位于 `<安装目录>\data\app.db`；重装前可整体复制该目录（或使用学科内「学习数据备份与恢复」导出 JSON）。

### 已知风险与限制

- `百日逆袭启动器.exe` 尚未做代码签名，首次运行可能出现 SmartScreen「未知发布者」提示；正式分发请按 `..\安装包\代码签名配置说明.md` 使用受信任证书签名。
- 默认本地离线安装耗时短（约 1–3 秒），进度真实但停留时间短；配置 HTTP 源后可看到明显的下载字节进度。
- 若本机有开发态同学科服务占用默认端口（如 8787–8794），启动器会自动使用备用端口（默认端口 + 100 起）并在日志记录；不会误判/误杀其他目录的服务。
- 安装收尾的目录切换带重试（最多约 1.8 秒），用于规避杀毒/索引器瞬时占用。
- 地理学科离线包取自工作区 `百日逆袭（地理）` 当前已构建版本；若该学科继续迭代，重新运行 `tools\build.ps1` 即可更新离线包与清单。
- 目标机建议 Windows 10 及以上（.NET Framework 4.x）；界面已按 DPI 缩放并做小屏等比适配。
