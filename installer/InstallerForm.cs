using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BainianLauncher;

namespace BainianSetup
{
    /// <summary>全套安装程序界面：配置页（安装位置/内容/选项）+ 安装明细页（实时进度、步骤、逐学科状态）。</summary>
    public class InstallerForm : Form, IInstallProgress
    {
        private readonly InstallOptions _opts;
        private readonly float _s;
        private const float LW = 880f;
        private const float LH = 700f;

        private static readonly RectangleF LogoR = new RectangleF(36, 24, 56, 56);
        private static readonly RectangleF CloseR = new RectangleF(834, 18, 32, 32);
        private static readonly RectangleF CardAR = new RectangleF(36, 108, 808, 122);
        private static readonly RectangleF DirInputR = new RectangleF(58, 150, 612, 40);
        private static readonly RectangleF BrowseR = new RectangleF(682, 150, 100, 40);
        private static readonly RectangleF CardBR = new RectangleF(36, 242, 808, 170);
        private static readonly RectangleF ExitR = new RectangleF(596, 636, 84, 44);
        private static readonly RectangleF StartR = new RectangleF(692, 636, 152, 46);
        private static readonly RectangleF ProgressCardR = new RectangleF(36, 108, 808, 130);
        private static readonly RectangleF StepsCardR = new RectangleF(36, 250, 808, 372);
        private static readonly RectangleF DoneR = new RectangleF(724, 634, 120, 46);
        private static readonly RectangleF OpenDirR = new RectangleF(592, 634, 122, 44);
        private static readonly RectangleF FailExitR = new RectangleF(600, 634, 88, 44);
        private static readonly RectangleF RetryR = new RectangleF(700, 634, 140, 46);

        private static readonly string[] StepNames = new string[]
        {
            "准备安装环境",
            "释放启动器与 Node.js 运行环境",
            "释放八门学科离线安装包",
            "部署学科网站（8 门）",
            "创建快捷方式与写入卸载信息"
        };

        private readonly TextBox _tbDir;
        private readonly System.Windows.Forms.Timer _timer;
        private readonly Dictionary<string, string> _versions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private double _phase;
        private double _uiPct;
        private volatile int _overall;
        private volatile string _stage = "正在准备安装…";
        private volatile string _detail = "";
        private bool _installing;
        private bool _finished;
        private bool _failed;
        private string _error = "";
        private string _configError = "";
        private bool _optDesktop = true;
        private bool _optStartMenu = true;
        private bool _optPreinstall = true;
        private bool _optLaunch = true;
        private string _hoverKey = "";
        private string _pressedKey = "";

        private readonly object _sync = new object();
        private int[] _stepState = new int[5];
        private string[] _stepDetail = new string[5];
        private int[] _subjState = new int[8];
        private int[] _subjPct = new int[8];
        private string[] _subjDetail = new string[8];

        // 字体（逻辑像素，随 DPI 缩放）
        private static readonly Font FTitle2 = F(22, FontStyle.Bold);
        private static readonly Font FBadge = F(11, FontStyle.Bold);
        private static readonly Font FSub2 = F(11.5f);
        private static readonly Font FCardTitle = F(13, FontStyle.Bold);
        private static readonly Font FHint2 = F(10.2f);
        private static readonly Font FOpt = F(11.5f);
        private static readonly Font FCardIcon2 = F(23, FontStyle.Bold);
        private static readonly Font FChipName = F(11.5f, FontStyle.Bold);
        private static readonly Font FChipVer = F(9.5f);
        private static readonly Font FBigPct = new Font("Segoe UI", 40f, FontStyle.Bold, GraphicsUnit.Pixel);
        private static readonly Font FStage = F(16, FontStyle.Bold);
        private static readonly Font FDetail2 = F(10.5f);
        private static readonly Font FStepLabel = F(12, FontStyle.Bold);
        private static readonly Font FStepDetail = F(10);
        private static readonly Font FBtn2 = F(13.5f, FontStyle.Bold);
        private static readonly Font FSmallBtn = F(11.5f, FontStyle.Bold);

        private static Font F(float px)
        {
            return F(px, FontStyle.Regular);
        }

        private static Font F(float px, FontStyle style)
        {
            return new Font(Theme.Family, px, style, GraphicsUnit.Pixel);
        }

        public InstallerForm(InstallOptions opts)
        {
            _opts = opts;
            if (string.IsNullOrEmpty(_opts.LogFile))
            {
                _opts.LogFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BainianNixiLauncher", "setup.log");
            }
            LoadVersions();
            Text = InstallerEngine.SuiteName;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            MaximizeBox = false;
            MinimizeBox = false;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            KeyPreview = true;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            using (Graphics g = CreateGraphics()) _s = Math.Max(1f, g.DpiX / 96f);
            int screenW = NativeMethods.GetSystemMetrics(0);
            int screenH = NativeMethods.GetSystemMetrics(1);
            if (screenW > 0 && screenH > 0)
            {
                float fit = Math.Min((screenW - 24f) / LW, (screenH - 72f) / LH);
                if (fit > 0.5f && fit < _s) _s = fit;
            }
            ClientSize = new Size((int)Math.Round(LW * _s), (int)Math.Round(LH * _s));
            if (screenW > 0 && screenH > 0)
            {
                Location = new Point((screenW - ClientSize.Width) / 2, Math.Max(0, (screenH - 40 - ClientSize.Height) / 2));
            }
            try
            {
                using (GraphicsPath p = Theme.RoundRect(new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), 16 * _s))
                {
                    Region = new Region(p);
                }
            }
            catch { }

            _tbDir = new TextBox();
            _tbDir.BorderStyle = BorderStyle.None;
            _tbDir.BackColor = Theme.Hex("#F7FAF8");
            _tbDir.ForeColor = Theme.Ink;
            _tbDir.Text = _opts.Dir ?? "";
            Controls.Add(_tbDir);
            PositionDirTextBox();

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 40;
            _timer.Tick += delegate { OnTick(); };
        }

        private void LoadVersions()
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("suite-manifest.json"))
                {
                    if (s == null) return;
                    using (StreamReader sr = new StreamReader(s, Encoding.UTF8))
                    {
                        JavaScriptSerializer js = new JavaScriptSerializer();
                        Dictionary<string, object> root = js.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                        object subsObj;
                        if (root == null || !root.TryGetValue("subjects", out subsObj) || subsObj == null) return;
                        Dictionary<string, object> subs = subsObj as Dictionary<string, object>;
                        if (subs == null) return;
                        foreach (KeyValuePair<string, object> kv in subs)
                        {
                            Dictionary<string, object> e = kv.Value as Dictionary<string, object>;
                            object v;
                            if (e != null && e.TryGetValue("version", out v) && v != null) _versions[kv.Key] = Convert.ToString(v);
                        }
                    }
                }
            }
            catch { }
        }

        private void PositionDirTextBox()
        {
            float dpiY = 96f;
            using (Graphics g = CreateGraphics()) dpiY = g.DpiY;
            float px = 13f * _s;
            _tbDir.Font = new Font(Theme.Family, px * 72f / dpiY, FontStyle.Regular, GraphicsUnit.Point);
            int h = _tbDir.PreferredHeight;
            _tbDir.Bounds = new Rectangle(
                (int)Math.Round((DirInputR.X + 14) * _s),
                (int)Math.Round((DirInputR.Y + DirInputR.Height / 2f) * _s - h / 2f),
                (int)Math.Round((DirInputR.Width - 28) * _s),
                h);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;
                return cp;
            }
        }

        // ------------------------------------------------------------------ IInstallProgress（后台线程回调）

        public void Stage(int step, int state, string detail)
        {
            lock (_sync)
            {
                if (step >= 0 && step < 5)
                {
                    _stepState[step] = state;
                    _stepDetail[step] = detail ?? "";
                }
            }
        }

        public void Subject(int index, int state, int percent, string detail)
        {
            lock (_sync)
            {
                if (index >= 0 && index < 8)
                {
                    _subjState[index] = state;
                    _subjPct[index] = percent;
                    _subjDetail[index] = detail ?? "";
                }
            }
        }

        public void Overall(int percent, string stage, string detail)
        {
            _overall = percent;
            _stage = stage ?? "";
            _detail = detail ?? "";
        }

        // ------------------------------------------------------------------ 交互

        private PointF ToLogical(Point p)
        {
            return new PointF(p.X / _s, p.Y / _s);
        }

        private RectangleF OptionRowRect(int i)
        {
            float x = (i == 0 || i == 2) ? 52 : 450;
            float y = (i == 0 || i == 1) ? 446 : 484;
            return new RectangleF(x, y, 390, 32);
        }

        private RectangleF OptionBoxRect(int i)
        {
            RectangleF r = OptionRowRect(i);
            return new RectangleF(r.X + 6, r.Y + 6, 20, 20);
        }

        private string HitTest(PointF pt)
        {
            if (CloseR.Contains(pt)) return "win-close";
            if (_installing) return "";
            if (_finished)
            {
                if (OpenDirR.Contains(pt)) return "open-dir";
                if (DoneR.Contains(pt)) return "finish";
                return "";
            }
            if (_failed)
            {
                if (FailExitR.Contains(pt)) return "exit";
                if (RetryR.Contains(pt)) return "retry";
                return "";
            }
            if (BrowseR.Contains(pt)) return "browse";
            for (int i = 0; i < 4; i++)
            {
                if (OptionRowRect(i).Contains(pt)) return "opt:" + i;
            }
            if (ExitR.Contains(pt)) return "exit";
            if (StartR.Contains(pt)) return "start";
            return "";
        }

        private static bool IsActionable(string key)
        {
            return !string.IsNullOrEmpty(key);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string key = HitTest(ToLogical(e.Location));
            if (key != _hoverKey)
            {
                _hoverKey = key;
                Cursor = IsActionable(key) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverKey.Length > 0)
            {
                _hoverKey = "";
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            string key = HitTest(ToLogical(e.Location));
            if (key.Length == 0)
            {
                if (!_installing) NativeMethods.BeginWindowDrag(Handle);
                return;
            }
            _pressedKey = key;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            string key = HitTest(ToLogical(e.Location));
            string pressed = _pressedKey;
            _pressedKey = "";
            if (pressed.Length > 0 && pressed == key) Execute(key);
            Invalidate();
        }

        private void Execute(string key)
        {
            if (key == "win-close")
            {
                if (_installing) return;
                Close();
                return;
            }
            if (key == "browse")
            {
                using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                {
                    dlg.Description = "选择启动器的安装位置";
                    string cur = (_tbDir.Text ?? "").Trim();
                    if (cur.Length > 0 && Directory.Exists(cur)) dlg.SelectedPath = cur;
                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        _tbDir.Text = dlg.SelectedPath;
                        _configError = "";
                        Invalidate();
                    }
                }
                return;
            }
            if (key == "opt:0") { _optDesktop = !_optDesktop; Invalidate(); return; }
            if (key == "opt:1") { _optStartMenu = !_optStartMenu; Invalidate(); return; }
            if (key == "opt:2") { _optPreinstall = !_optPreinstall; Invalidate(); return; }
            if (key == "opt:3") { _optLaunch = !_optLaunch; Invalidate(); return; }
            if (key == "start" || key == "retry") { StartInstall(); return; }
            if (key == "exit") { if (!_installing) Close(); return; }
            if (key == "open-dir")
            {
                try { Process.Start(new ProcessStartInfo(_opts.Dir) { UseShellExecute = true }); } catch { }
                return;
            }
            if (key == "finish")
            {
                if (_opts.Launch && _finished)
                {
                    try
                    {
                        string exe = Path.Combine(_opts.Dir, InstallerEngine.LauncherExeName);
                        if (File.Exists(exe)) Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = _opts.Dir, UseShellExecute = true });
                    }
                    catch { }
                }
                Close();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape && !_installing) Close();
        }

        // ------------------------------------------------------------------ 安装启动

        private void StartInstall()
        {
            string dir = (_tbDir.Text ?? "").Trim();
            if (dir.Length == 0)
            {
                _configError = "请先选择安装位置";
                Invalidate();
                return;
            }
            string full;
            try
            {
                full = Path.GetFullPath(dir).TrimEnd('\\');
            }
            catch
            {
                _configError = "安装路径格式不正确，请重新选择";
                Invalidate();
                return;
            }
            if (full.Length <= 3 || string.Equals(full, Path.GetPathRoot(full), StringComparison.OrdinalIgnoreCase))
            {
                _configError = "请选择具体的安装文件夹（不能是磁盘根目录）";
                Invalidate();
                return;
            }
            try
            {
                Directory.CreateDirectory(full);
                string probe = Path.Combine(full, ".bn-write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                _configError = "无法写入该目录：" + ex.Message;
                Invalidate();
                return;
            }
            _configError = "";
            _opts.Dir = full;
            _opts.SubjectsRoot = InstallerEngine.DefaultSubjectsRoot;
            _opts.Preinstall = _optPreinstall;
            _opts.CreateDesktop = _optDesktop;
            _opts.CreateStartMenu = _optStartMenu;
            _opts.Launch = _optLaunch;

            lock (_sync)
            {
                for (int i = 0; i < 5; i++) { _stepState[i] = 0; _stepDetail[i] = ""; }
                for (int i = 0; i < 8; i++) { _subjState[i] = 0; _subjPct[i] = 0; _subjDetail[i] = ""; }
            }
            _overall = 0;
            _uiPct = 0;
            _stage = "正在准备安装…";
            _detail = "";
            _error = "";
            _failed = false;
            _finished = false;
            _installing = true;
            _hoverKey = "";
            _tbDir.Visible = false;
            _timer.Start();
            Invalidate();

            Thread t = new Thread(delegate()
            {
                string err;
                bool ok = InstallerEngine.Install(_opts, this, out err);
                try { BeginInvoke(new Action(delegate() { OnInstallDone(ok, err); })); } catch { }
            });
            t.IsBackground = true;
            t.Name = "bn-suite-install";
            t.Start();
        }

        private void OnInstallDone(bool ok, string err)
        {
            _installing = false;
            _finished = ok;
            _failed = !ok;
            _error = err ?? "";
            if (ok)
            {
                _overall = 100;
                _uiPct = 100;
                _stage = "安装完成";
                _detail = "已安装 8 门学科与启动器，全部离线就绪";
            }
            _timer.Stop();
            _hoverKey = "";
            Invalidate();
        }

        private void OnTick()
        {
            _phase += 0.10;
            double target = _overall;
            if (Math.Abs(target - _uiPct) > 22) _uiPct = target - 22;
            _uiPct += (target - _uiPct) * 0.28;
            if (_uiPct > target) _uiPct = target;
            if (_uiPct < 0) _uiPct = 0;
            Invalidate();
        }

        // ------------------------------------------------------------------ 绘制

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.ApplyQuality(g);
            g.Clear(Theme.Bg);
            g.ScaleTransform(_s, _s);
            DrawDecor(g);
            DrawHeader(g);
            if (!_installing && !_finished && !_failed) DrawConfigPage(g);
            else DrawProgressPage(g);
            using (Pen pen = new Pen(Theme.A(Theme.Ink, 22), 1f))
            using (GraphicsPath p = Theme.RoundRect(new RectangleF(0.5f, 0.5f, LW - 1f, LH - 1f), 16f))
            {
                g.DrawPath(pen, p);
            }
        }

        private void DrawDecor(Graphics g)
        {
            Theme.Glow(g, 80, 20, 320, Theme.Hex("#CDEFDB"), 95);
            Theme.Glow(g, 1060, 0, 300, Theme.Hex("#FFE7BC"), 95);
            Theme.Glow(g, 50, 700, 280, Theme.Hex("#D6E6FF"), 58);
            Theme.DrawSparkle(g, 352, 42, 7, Theme.A(Theme.Hex("#F4B24B"), 160));
            Theme.DrawSparkle(g, 560, 44, 5, Theme.A(Theme.Hex("#58C48E"), 170));
            Theme.DrawSparkle(g, 868, 92, 5, Theme.A(Theme.Hex("#F4B24B"), 140));
            Theme.DrawSparkle(g, 22, 100, 4, Theme.A(Theme.Hex("#58C48E"), 150));
            using (SolidBrush b = new SolidBrush(Theme.A(Theme.Hex("#8FC8AD"), 120))) g.FillEllipse(b, 372, 66, 5, 5);
            using (SolidBrush b = new SolidBrush(Theme.A(Theme.Hex("#F4B24B"), 120))) g.FillEllipse(b, 18, 130, 4, 4);
        }

        private void DrawHeader(Graphics g)
        {
            Theme.SoftShadow(g, LogoR, 18, 4, 46);
            Theme.FillGradientRound3(g, LogoR, 18, Theme.Hex("#1F8658"), Theme.Hex("#33A670"), Theme.Hex("#6FD8A1"), 55f);
            Theme.DrawText(g, "百", Theme.FLogo, Color.White, LogoR, StringAlignment.Center, StringAlignment.Center);
            Theme.DrawSparkle(g, LogoR.Right - 1, LogoR.Top + 1, 7.5f, Theme.Hex("#FFD166"));

            string title = "高考百日逆袭 · 全套安装程序";
            Theme.DrawText(g, title, FTitle2, Theme.Ink, new RectangleF(112, 19, 470, 36), StringAlignment.Near, StringAlignment.Center);
            float tw = Theme.MeasureText(g, title, FTitle2);
            RectangleF badge = new RectangleF(112 + tw + 10, 26, 58, 22);
            Theme.FillRound(g, badge, 11, Theme.BrandSoft);
            Theme.DrawText(g, "v" + InstallerEngine.SuiteVersion, FBadge, Theme.Brand1, badge, StringAlignment.Center, StringAlignment.Center);
            Theme.DrawText(g, "八门学科网站 · 内置 Node.js 运行时 · 全部依赖离线打包", FSub2, Theme.Muted, new RectangleF(114, 55, 500, 20), StringAlignment.Near, StringAlignment.Center);

            bool closeHover = _hoverKey == "win-close" && !_installing;
            if (closeHover) Theme.FillRound(g, CloseR, 16, Theme.Hex("#FFE4E0"));
            Color cc = _installing ? Theme.A(Theme.Hex("#A9B8B0"), 140) : (closeHover ? Theme.Red : Theme.Hex("#83968D"));
            using (Pen pen = new Pen(cc, 1.9f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = CloseR.X + CloseR.Width / 2f, cy = CloseR.Y + CloseR.Height / 2f;
                g.DrawLine(pen, cx - 5.5f, cy - 5.5f, cx + 5.5f, cy + 5.5f);
                g.DrawLine(pen, cx + 5.5f, cy - 5.5f, cx - 5.5f, cy + 5.5f);
            }
        }

        // ---- 配置页 ----

        private void DrawConfigPage(Graphics g)
        {
            // 安装位置
            DrawCard(g, CardAR);
            Theme.DrawText(g, "安装位置", FCardTitle, Theme.Ink, new RectangleF(58, 120, 200, 22), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "无需管理员权限 · 安装到当前用户目录", FHint2, Theme.Light, new RectangleF(CardAR.Right - 330, 120, 310, 22), StringAlignment.Far, StringAlignment.Center);
            DrawInputBg(g, DirInputR);
            DrawBtn(g, BrowseR, "浏览…", BtnStyle.Outline, _hoverKey == "browse", _pressedKey == "browse", false);
            if (_configError.Length > 0)
            {
                Theme.DrawText(g, _configError, FHint2, Theme.Red, new RectangleF(58, 196, 760, 20), StringAlignment.Near, StringAlignment.Center);
            }
            else
            {
                Theme.DrawText(g, "启动器 + 八门学科网站 + 全部依赖约 190 MB；默认位置可随时更改，不写入系统目录。", FHint2, Theme.Light, new RectangleF(58, 196, 760, 20), StringAlignment.Near, StringAlignment.Center);
            }

            // 安装内容
            DrawCard(g, CardBR);
            Theme.DrawText(g, "安装内容", FCardTitle, Theme.Ink, new RectangleF(58, 254, 200, 22), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "全部离线可用 · 无需联网", FHint2, Theme.Light, new RectangleF(CardBR.Right - 280, 254, 260, 22), StringAlignment.Far, StringAlignment.Center);
            for (int i = 0; i < 8; i++)
            {
                int col = i % 4;
                int row = i / 4;
                RectangleF chip = new RectangleF(58 + col * 194, 284 + row * 38, 184, 32);
                Theme.FillRound(g, chip, 10, Theme.Hex("#F6F9F7"));
                Theme.DrawRound(g, chip, 10, Theme.Hex("#E9F0EB"), 1f);
                RectangleF ic = new RectangleF(chip.X + 6, chip.Y + 5, 22, 22);
                Theme.FillGradientRound(g, ic, 7, Theme.Hex(InstallerEngine.Color1[i]), Theme.Hex(InstallerEngine.Color2[i]), 55f);
                Theme.DrawText(g, InstallerEngine.Shorts[i], Theme.FPill, Color.White, ic, StringAlignment.Center, StringAlignment.Center);
                Theme.DrawText(g, InstallerEngine.Names[i], FChipName, Theme.Ink, new RectangleF(chip.X + 34, chip.Y, 70, chip.Height), StringAlignment.Near, StringAlignment.Center);
                string ver;
                if (!_versions.TryGetValue(InstallerEngine.Keys[i], out ver)) ver = "";
                Theme.DrawText(g, ver.Length > 0 ? "v" + ver : "离线包", FChipVer, Theme.Light, new RectangleF(chip.Right - 64, chip.Y, 56, chip.Height), StringAlignment.Far, StringAlignment.Center);
            }
            Theme.DrawText(g, "全部依赖已内置：学习启动器 v" + InstallerEngine.SuiteVersion + " · Node.js v22.23.1 运行时 · express / multer · 卸载程序", FHint2, Theme.Muted, new RectangleF(58, 366, 764, 20), StringAlignment.Near, StringAlignment.Center);

            // 安装选项
            Theme.DrawText(g, "安装选项", FCardTitle, Theme.Ink, new RectangleF(58, 420, 200, 22), StringAlignment.Near, StringAlignment.Center);
            DrawOption(g, 0, "创建桌面快捷方式", _optDesktop, _hoverKey == "opt:0");
            DrawOption(g, 1, "创建开始菜单快捷方式", _optStartMenu, _hoverKey == "opt:1");
            DrawOption(g, 2, "预装全部八门学科网站（开箱即用，保留已有学习数据）", _optPreinstall, _hoverKey == "opt:2");
            DrawOption(g, 3, "安装完成后启动启动器", _optLaunch, _hoverKey == "opt:3");

            // 底部
            Theme.DrawText(g, "离线安装 · 不修改系统设置 · 可随时在开始菜单中卸载", FHint2, Theme.Light, new RectangleF(58, 648, 460, 24), StringAlignment.Near, StringAlignment.Center);
            DrawBtn(g, ExitR, "退出", BtnStyle.Neutral, _hoverKey == "exit", _pressedKey == "exit", false);
            DrawBtn(g, StartR, "开始安装", BtnStyle.Learn, _hoverKey == "start", _pressedKey == "start", false, true);
        }

        private void DrawCard(Graphics g, RectangleF r)
        {
            Theme.SoftShadow(g, r, 20, 5, 26);
            Theme.FillRound(g, r, 20, Color.White);
            Theme.DrawRound(g, r, 20, Theme.Border, 1.2f);
        }

        private void DrawInputBg(Graphics g, RectangleF r)
        {
            Theme.FillRound(g, r, 11, Theme.Hex("#F7FAF8"));
            Theme.DrawRound(g, r, 11, Theme.Hex("#DCE7E1"), 1.2f);
        }

        private void DrawOption(Graphics g, int idx, string label, bool on, bool hover)
        {
            RectangleF row = OptionRowRect(idx);
            RectangleF box = OptionBoxRect(idx);
            if (on)
            {
                Theme.FillGradientRound(g, box, 6, Theme.Brand1, Theme.Brand2, 45f);
                Theme.DrawCheck(g, new RectangleF(box.X + 3, box.Y + 3, 14, 14), Color.White);
            }
            else
            {
                Theme.FillRound(g, box, 6, Color.White);
                Theme.DrawRound(g, box, 6, hover ? Theme.Brand2 : Theme.Hex("#C8D6CE"), 1.4f);
            }
            Theme.DrawText(g, label, FOpt, hover ? Theme.Brand1 : Theme.Ink2, new RectangleF(box.Right + 10, row.Y, row.Width - 40, row.Height), StringAlignment.Near, StringAlignment.Center);
        }

        // ---- 安装进度页 ----

        private void DrawProgressPage(Graphics g)
        {
            int[] stepState = new int[5];
            string[] stepDetail = new string[5];
            int[] subjState = new int[8];
            int[] subjPct = new int[8];
            string[] subjDetail = new string[8];
            lock (_sync)
            {
                Array.Copy(_stepState, stepState, 5);
                Array.Copy(_stepDetail, stepDetail, 5);
                Array.Copy(_subjState, subjState, 8);
                Array.Copy(_subjPct, subjPct, 8);
                Array.Copy(_subjDetail, subjDetail, 8);
            }

            // 进度卡片
            DrawCard(g, ProgressCardR);
            int pctShow = (int)Math.Round(Math.Min(100, Math.Max(0, _uiPct)));
            Color pctColor = _failed ? Theme.Red : (_finished ? Theme.Brand1 : Theme.Ink);
            Theme.DrawText(g, pctShow + "%", FBigPct, pctColor, new RectangleF(56, 118, 140, 66), StringAlignment.Near, StringAlignment.Center);

            string stageText = _failed ? "安装失败" : (_finished ? "安装完成" : (_stage ?? "正在安装…"));
            string detailText = _failed ? (_error ?? "") : (_detail ?? "");
            if (detailText.Length > 78) detailText = detailText.Substring(0, 78) + "…";
            Theme.DrawText(g, stageText, FStage, _failed ? Theme.Red : Theme.Ink, new RectangleF(196, 128, 610, 28), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, detailText, FDetail2, _failed ? Theme.Red : Theme.Muted, new RectangleF(196, 160, 620, 20), StringAlignment.Near, StringAlignment.Center);

            RectangleF barBg = new RectangleF(58, 198, 764, 14);
            Theme.FillRound(g, barBg, 7, Theme.Hex("#EAF0EC"));
            float ratio = (float)Math.Min(1.0, Math.Max(0.0, _uiPct / 100.0));
            float fillW = 764f * ratio;
            if (fillW > 0)
            {
                if (fillW < 12f) fillW = 12f;
                RectangleF barFill = new RectangleF(barBg.X, barBg.Y, fillW, 14f);
                Color gc1 = _failed ? Theme.Hex("#EF6A5E") : Theme.Brand1;
                Color gc2 = _failed ? Theme.Hex("#F9A39A") : Theme.Brand2;
                Theme.FillGradientRound(g, barFill, 7, gc1, gc2, 0f);
                // 流动高光
                float shine = (float)((_phase * 34.0) % (fillW + 60)) - 30;
                using (GraphicsPath clip = Theme.RoundRect(barFill, 7f))
                {
                    GraphicsState state = g.Save();
                    g.SetClip(clip, CombineMode.Intersect);
                    RectangleF sr = new RectangleF(barBg.X + shine, barBg.Y + 2f, 22, 10);
                    using (LinearGradientBrush sb = new LinearGradientBrush(new RectangleF(sr.X - 10, sr.Y, sr.Width + 20, sr.Height), Theme.A(Color.White, 0), Theme.A(Color.White, 150), 0f))
                    {
                        ColorBlend cb = new ColorBlend();
                        cb.Colors = new Color[] { Theme.A(Color.White, 0), Theme.A(Color.White, 110), Theme.A(Color.White, 0) };
                        cb.Positions = new float[] { 0f, 0.5f, 1f };
                        sb.InterpolationColors = cb;
                        g.FillRectangle(sb, sr);
                    }
                    g.Restore(state);
                }
            }

            // 步骤明细卡片
            DrawCard(g, StepsCardR);
            Theme.DrawText(g, "安装进度明细", FCardTitle, Theme.Muted, new RectangleF(58, 262, 240, 22), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "共 5 步 · 全部离线完成", FHint2, Theme.Light, new RectangleF(StepsCardR.Right - 260, 262, 240, 22), StringAlignment.Far, StringAlignment.Center);

            for (int i = 0; i < 5; i++)
            {
                float y = 292 + i * 30;
                DrawStepIcon(g, 58, y, stepState[i]);
                Color labelColor;
                if (stepState[i] == 1) labelColor = Theme.Ink;
                else if (stepState[i] == 2) labelColor = Theme.Ink2;
                else if (stepState[i] == 4) labelColor = Theme.Red;
                else labelColor = Theme.Light;
                Theme.DrawText(g, StepNames[i], FStepLabel, labelColor, new RectangleF(86, y, 420, 22), StringAlignment.Near, StringAlignment.Center);
                string d = stepDetail[i] ?? "";
                if (d.Length > 44) d = d.Substring(0, 44) + "…";
                Theme.DrawText(g, d, FStepDetail, stepState[i] == 1 ? Theme.Muted : Theme.Light, new RectangleF(500, y, 340, 22), StringAlignment.Far, StringAlignment.Center);
            }

            // 逐学科部署状态
            for (int i = 0; i < 8; i++)
            {
                int col = i % 4;
                int row = i / 4;
                RectangleF chip = new RectangleF(58 + col * 194, 446 + row * 40, 184, 32);
                int st = subjState[i];
                Color bg = Theme.Hex("#F7FAF9");
                Color border = Theme.Hex("#ECF1EE");
                Color c1 = Theme.Hex(InstallerEngine.Color1[i]);
                Color c2 = Theme.Hex(InstallerEngine.Color2[i]);
                if (st == 1) { bg = Theme.Hex("#F2FAF6"); border = Theme.A(c1, 150); }
                else if (st == 2) { bg = Theme.Hex("#F0FAF4"); border = Theme.Hex("#CFEBDD"); }
                else if (st == 3) { bg = Theme.Hex("#F6F8F7"); border = Theme.Hex("#E6EDE9"); }
                else if (st == 4) { bg = Theme.Hex("#FFF3F1"); border = Theme.Hex("#F6C9C3"); }
                Theme.FillRound(g, chip, 10, bg);
                Theme.DrawRound(g, chip, 10, border, 1f);
                if (st == 0 || st == 3)
                {
                    c1 = Color.FromArgb(255, (int)(c1.R + (255 - c1.R) * 0.55), (int)(c1.G + (255 - c1.G) * 0.55), (int)(c1.B + (255 - c1.B) * 0.55));
                    c2 = Color.FromArgb(255, (int)(c2.R + (255 - c2.R) * 0.55), (int)(c2.G + (255 - c2.G) * 0.55), (int)(c2.B + (255 - c2.B) * 0.55));
                }
                RectangleF ic = new RectangleF(chip.X + 6, chip.Y + 6, 20, 20);
                Theme.FillGradientRound(g, ic, 6, c1, c2, 55f);
                Theme.DrawText(g, InstallerEngine.Shorts[i], FHint2, Color.White, ic, StringAlignment.Center, StringAlignment.Center);
                Theme.DrawText(g, InstallerEngine.Names[i], FChipName, st == 0 || st == 3 ? Theme.Light : Theme.Ink, new RectangleF(chip.X + 32, chip.Y, 64, chip.Height), StringAlignment.Near, StringAlignment.Center);
                string stateText;
                Color stateColor;
                if (st == 1) { stateText = subjPct[i] + "%"; stateColor = Theme.Hex(InstallerEngine.Color1[i]); }
                else if (st == 2) { stateText = "完成"; stateColor = Theme.Hex("#15803D"); }
                else if (st == 3) { stateText = "跳过"; stateColor = Theme.Light; }
                else if (st == 4) { stateText = "失败"; stateColor = Theme.Red; }
                else { stateText = "等待"; stateColor = Theme.Light; }
                Theme.DrawText(g, stateText, FHint2, stateColor, new RectangleF(chip.Right - 58, chip.Y, 50, chip.Height), StringAlignment.Far, StringAlignment.Center);
            }

            // 底部
            if (_finished)
            {
                Theme.DrawText(g, "安装完成！八门学科已就绪，点击「完成」开始学习之旅。", FOpt, Theme.Hex("#15803D"), new RectangleF(58, 648, 520, 24), StringAlignment.Near, StringAlignment.Center);
                DrawBtn(g, OpenDirR, "打开安装目录", BtnStyle.Neutral, _hoverKey == "open-dir", _pressedKey == "open-dir", false);
                DrawBtn(g, DoneR, "完成", BtnStyle.Learn, _hoverKey == "finish", _pressedKey == "finish", false);
            }
            else if (_failed)
            {
                string e = "安装失败：" + (_error ?? "");
                if (e.Length > 46) e = e.Substring(0, 46) + "…";
                Theme.DrawText(g, e, FOpt, Theme.Red, new RectangleF(58, 648, 520, 24), StringAlignment.Near, StringAlignment.Center);
                DrawBtn(g, FailExitR, "退出", BtnStyle.Neutral, _hoverKey == "exit", _pressedKey == "exit", false);
                DrawBtn(g, RetryR, "重试安装", BtnStyle.Learn, _hoverKey == "retry", _pressedKey == "retry", false);
            }
            else
            {
                Theme.DrawText(g, "正在安装，请不要关闭窗口" + new string('·', 1 + (int)(_phase * 0.9) % 3), FOpt, Theme.Muted, new RectangleF(58, 648, 520, 24), StringAlignment.Near, StringAlignment.Center);
            }
        }

        private void DrawStepIcon(Graphics g, float x, float rowY, int state)
        {
            float cx = x + 9f;
            float cy = rowY + 11f;
            if (state == 0)
            {
                using (Pen pen = new Pen(Theme.Hex("#C9D6CE"), 1.8f)) g.DrawEllipse(pen, cx - 7, cy - 7, 14, 14);
            }
            else if (state == 1)
            {
                using (Pen pen = new Pen(Theme.Hex("#D5E5DC"), 2.4f)) g.DrawEllipse(pen, cx - 8, cy - 8, 16, 16);
                using (Pen pen = new Pen(Theme.Brand1, 2.4f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawArc(pen, cx - 8, cy - 8, 16, 16, (float)(_phase * 55.0) % 360f, 110f);
                }
            }
            else if (state == 2)
            {
                using (SolidBrush b = new SolidBrush(Theme.Hex("#22C55E"))) g.FillEllipse(b, cx - 9, cy - 9, 18, 18);
                Theme.DrawCheck(g, new RectangleF(cx - 6, cy - 6, 12, 12), Color.White);
            }
            else if (state == 3)
            {
                using (SolidBrush b = new SolidBrush(Theme.Hex("#D6E1DA"))) g.FillEllipse(b, cx - 9, cy - 9, 18, 18);
                using (Pen pen = new Pen(Color.White, 2.2f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, cx - 4, cy, cx + 4, cy);
                }
            }
            else
            {
                using (SolidBrush b = new SolidBrush(Theme.Red)) g.FillEllipse(b, cx - 9, cy - 9, 18, 18);
                Theme.DrawExclaim(g, new RectangleF(cx - 6, cy - 6, 12, 12), Color.White);
            }
        }

        private enum BtnStyle { Learn, Neutral, Outline, Disabled }

        private void DrawBtn(Graphics g, RectangleF rect, string text, BtnStyle style, bool hover, bool pressed, bool disabled, bool withDownloadIcon = false)
        {
            float dy = pressed ? 1.2f : 0f;
            RectangleF r = new RectangleF(rect.X, rect.Y + dy, rect.Width, rect.Height);
            Color textColor = Color.White;
            Font font = (rect.Width <= 100) ? FSmallBtn : FBtn2;
            if (style == BtnStyle.Learn)
            {
                Color g1 = hover ? Theme.Hex("#2A9465") : Theme.Brand1;
                Color g2 = hover ? Theme.Hex("#57CD96") : Theme.Brand2;
                if (hover && !pressed)
                {
                    using (GraphicsPath sp = Theme.RoundRect(new RectangleF(r.X + 1, r.Y + 3, r.Width - 2, r.Height), 13))
                    using (SolidBrush sh = new SolidBrush(Theme.A(Theme.Brand1, 46)))
                    {
                        g.FillPath(sh, sp);
                    }
                }
                Theme.FillGradientRound(g, r, 13, g1, g2, 12f);
                using (GraphicsPath hp = Theme.RoundRect(new RectangleF(r.X + 1.5f, r.Y + 1.5f, r.Width - 3f, r.Height * 0.46f), 11f))
                using (SolidBrush hb = new SolidBrush(Theme.A(Color.White, 34)))
                {
                    g.FillPath(hb, hp);
                }
            }
            else if (style == BtnStyle.Outline)
            {
                Theme.FillRound(g, r, 13, hover ? Theme.BrandSoft : Color.White);
                Theme.DrawRound(g, r, 13, hover ? Theme.Brand2 : Theme.Hex("#CFE3D8"), 1.2f);
                textColor = Theme.Brand1;
            }
            else if (style == BtnStyle.Neutral)
            {
                Theme.FillRound(g, r, 13, hover ? Theme.Hex("#F1F6F2") : Color.White);
                Theme.DrawRound(g, r, 13, Theme.Hex("#DCE6E0"), 1.2f);
                textColor = Theme.Ink2;
            }
            else
            {
                Theme.FillRound(g, r, 13, Theme.DisabledBg);
                textColor = Theme.DisabledText;
            }
            float tw = Theme.MeasureText(g, text, font);
            float iconW = withDownloadIcon ? 15f : 0f;
            float gap = withDownloadIcon ? 7f : 0f;
            float totalW = tw + iconW + gap;
            float startX = r.X + (r.Width - totalW) / 2f;
            if (withDownloadIcon)
            {
                Theme.DrawDownload(g, new RectangleF(startX, r.Y + (r.Height - 15) / 2f, 15, 15), textColor);
            }
            Theme.DrawText(g, text, font, textColor, new RectangleF(startX + iconW + gap, r.Y, tw + 8, r.Height), StringAlignment.Near, StringAlignment.Center);
        }
    }
}
