using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace BainianLauncher
{
    /// <summary>启动器主窗口（无边框圆角、全自绘、40ms 动画）。</summary>
    public partial class MainForm : Form
    {
        private readonly LauncherCore _core;
        private readonly float _s;
        private const float LW = 1120f;
        private const float LH = 740f;

        private static readonly RectangleF LogoR = new RectangleF(36, 24, 56, 56);
        private static readonly RectangleF MinR = new RectangleF(1010, 18, 34, 34);
        private static readonly RectangleF CloseR = new RectangleF(1052, 18, 34, 34);
        private static readonly RectangleF Chip1R = new RectangleF(606, 24, 88, 62);
        private static readonly RectangleF Chip2R = new RectangleF(702, 24, 82, 62);
        private static readonly RectangleF CountR = new RectangleF(794, 24, 208, 62);
        private static readonly RectangleF LinkUpdateR = new RectangleF(778, 688, 90, 32);
        private static readonly RectangleF LinkDirR = new RectangleF(876, 688, 108, 32);
        private static readonly RectangleF LinkSettingsR = new RectangleF(992, 688, 92, 32);

        private readonly UpdateService _update;
        private readonly Timer _timer;
        private double _phase;
        private PointF _mouse = new PointF(-999, -999);
        private string _hoverKey = "";
        private string _pressedKey = "";
        private int _hoverIdx = -1;

        private ToastMsg _toast;
        private DateTime _toastShown;
        private DateTime _toastExpire;

        public MainForm(LauncherCore core)
        {
            _core = core;
            _update = new UpdateService(core);
            Text = "高考百日逆袭 · 学习启动器";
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

            // 按系统 DPI 缩放；若屏幕放不下（例如小屏 + 高缩放），等比缩小到恰好完整显示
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
                int px = (screenW - ClientSize.Width) / 2;
                int py = Math.Max(0, (screenH - 40 - ClientSize.Height) / 2);
                Location = new Point(px, py);
            }
            using (GraphicsPath p = Theme.RoundRect(new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), 16 * _s))
            {
                Region = new Region(p);
            }

            CreateSettingsControls();

            _timer = new Timer();
            _timer.Interval = 40;
            _timer.Tick += delegate { OnTick(); };
            _timer.Start();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _update.StartStartupCheck();
            _update.StartLauncherStartupCheck();
        }

        public static RectangleF CardRect(int i)
        {
            int col = i % 4;
            int row = i / 4;
            return new RectangleF(36f + col * 266f, 110f + row * 262f, 250f, 246f);
        }

        // ------------------------------------------------------------------ 动画循环

        private long _lastFingerprint;
        private int _tickCount;
        private bool _restartingForUpdate;

        private void OnTick()
        {
            _phase += 0.10;
            _tickCount++;
            bool fast = false;
            bool anyRunning = false;
            long fp = 17;
            for (int i = 0; i < _core.Subjects.Count; i++)
            {
                SubjectRuntime rt = _core.Subjects[i];
                SubjectStatus st = rt.Status;
                if (st == SubjectStatus.Installing)
                {
                    if (rt.Progress <= 2) rt.UiProgress = 0;
                    else
                    {
                        // 阶段跨越较大时快速追上目标值，保证进度条观感与真实进度一致
                        if (rt.UiProgress < rt.Progress - 28) rt.UiProgress = rt.Progress - 28;
                        rt.UiProgress += (rt.Progress - rt.UiProgress) * 0.30;
                        if (rt.UiProgress > rt.Progress) rt.UiProgress = rt.Progress;
                        if (rt.UiProgress < 0) rt.UiProgress = 0;
                    }
                }
                else
                {
                    rt.UiProgress = 0;
                }
                double target = (i == _hoverIdx) ? 1.0 : 0.0;
                if (Math.Abs(rt.UiHover - target) > 0.012) fast = true;
                rt.UiHover += (target - rt.UiHover) * 0.3;

                if (st == SubjectStatus.Installing || st == SubjectStatus.Starting || st == SubjectStatus.Stopping) fast = true;
                if (st == SubjectStatus.Running) anyRunning = true;
                if (rt.IsUpdating || _update.LauncherApplying) fast = true;
                fp = fp * 31 + (int)st;
                fp = fp * 31 + (rt.Installed ? 1 : 0);
                fp = fp * 31 + rt.ActivePort;
                fp = fp * 31 + _core.GetPreferredPort(rt.Def);
                fp = fp * 31 + rt.Progress;
                fp = fp * 31 + (rt.SizeText ?? "").GetHashCode();
                fp = fp * 31 + (rt.SourceAvailable ? 1 : 0);
                fp = fp * 31 + (rt.InstalledVersion ?? "").GetHashCode();
                fp = fp * 31 + (rt.UpdateAvailable ? 1 : 0);
                fp = fp * 31 + (rt.UpdateVersion ?? "").GetHashCode();
                fp = fp * 31 + rt.UpdateBusy;
                fp = fp * 31 + rt.UpdatePhase;
                fp = fp * 31 + rt.UpdateProgress;
                fp = fp * 31 + (rt.UpdateStage ?? "").GetHashCode();
                fp = fp * 31 + (rt.UpdateError ?? "").GetHashCode();
            }
            fp = fp * 31 + _core.SourceSummary.GetHashCode();
            fp = fp * 31 + (_settingsOpen ? 1 : 0);
            fp = fp * 31 + (_updatesOpen ? 1 : 0);
            fp = fp * 31 + (_selfUpdOpen ? 1 : 0);
            fp = fp * 31 + (_hoverKey ?? "").GetHashCode();
            fp = fp * 31 + (_pressedKey ?? "").GetHashCode();
            fp = fp * 31 + (_update.Checking ? 1 : 0);
            fp = fp * 31 + _update.PromptGeneration;
            fp = fp * 31 + (_update.LauncherChecking ? 1 : 0);
            fp = fp * 31 + _update.LauncherPromptGeneration;
            fp = fp * 31 + (_update.LauncherApplying ? 1 : 0);
            fp = fp * 31 + _update.LauncherProgress;
            fp = fp * 31 + (_update.LauncherStage ?? "").GetHashCode();
            fp = fp * 31 + (_update.LauncherError ?? "").GetHashCode();
            DrainToasts();
            HandleUpdatePrompt();
            if (_update.LauncherRestartPending)
            {
                _update.LauncherRestartPending = false;
                _restartingForUpdate = true;
                _timer.Stop();
                Close();
                return;
            }

            bool changed = fp != _lastFingerprint;
            _lastFingerprint = fp;
            // 静止（无安装/启动过渡、无运行服务、无悬浮动画、无提示）时不重绘，避免高 DPI 下空耗 CPU
            if (changed || fast || (anyRunning && _tickCount % 4 == 0) || (_toast != null && _tickCount % 3 == 0))
            {
                Invalidate();
            }
        }

        private void DrainToasts()
        {
            DateTime now = DateTime.Now;
            if (_toast == null || now > _toastExpire.AddMilliseconds(460))
            {
                ToastMsg t;
                if (_core.DequeueToast(out t))
                {
                    _toast = t;
                    _toastShown = now;
                    _toastExpire = now.AddMilliseconds(3300);
                }
                else if (_toast != null && now > _toastExpire.AddMilliseconds(460))
                {
                    _toast = null;
                }
            }
        }

        // ------------------------------------------------------------------ 绘制

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.ApplyQuality(g);
            g.Clear(Theme.Bg);
            g.ScaleTransform(_s, _s);

            DrawBackgroundDecor(g);
            DrawHeader(g);
            DrawCards(g);
            DrawFooter(g);
            if (_settingsOpen) DrawSettings(g);
            if (_updatesOpen) DrawUpdates(g);
            if (_selfUpdOpen) DrawSelfUpdate(g);
            DrawToast(g);

            // 1px 外描边，让圆角更利落
            using (Pen pen = new Pen(Theme.A(Theme.Ink, 22), 1f))
            using (GraphicsPath p = Theme.RoundRect(new RectangleF(0.5f, 0.5f, LW - 1f, LH - 1f), 16f))
            {
                g.DrawPath(pen, p);
            }
        }

        private void DrawBackgroundDecor(Graphics g)
        {
            Theme.Glow(g, 80, 20, 320, Theme.Hex("#CDEFDB"), 95);
            Theme.Glow(g, 1060, 0, 300, Theme.Hex("#FFE7BC"), 95);
            Theme.Glow(g, 50, 730, 280, Theme.Hex("#D6E6FF"), 62);
            Theme.Glow(g, 1080, 720, 220, Theme.Hex("#FFDDE8"), 45);

            Theme.DrawSparkle(g, 334, 45, 7, Theme.A(Theme.Hex("#F4B24B"), 160));
            Theme.DrawSparkle(g, 570, 40, 5, Theme.A(Theme.Hex("#58C48E"), 170));
            Theme.DrawSparkle(g, 1096, 104, 5, Theme.A(Theme.Hex("#F4B24B"), 150));
            Theme.DrawSparkle(g, 28, 96, 4, Theme.A(Theme.Hex("#58C48E"), 150));

            using (SolidBrush b = new SolidBrush(Theme.A(Theme.Hex("#8FC8AD"), 120))) g.FillEllipse(b, 356, 62, 5, 5);
            using (SolidBrush b = new SolidBrush(Theme.A(Theme.Hex("#F4B24B"), 120))) g.FillEllipse(b, 22, 122, 4, 4);
            using (SolidBrush b = new SolidBrush(Theme.A(Theme.Hex("#8FA8EF"), 110))) g.FillEllipse(b, 1100, 640, 5, 5);
        }

        private void DrawHeader(Graphics g)
        {
            // Logo
            Theme.SoftShadow(g, LogoR, 18, 4, 46);
            Theme.FillGradientRound3(g, LogoR, 18, Theme.Hex("#1F8658"), Theme.Hex("#33A670"), Theme.Hex("#6FD8A1"), 55f);
            Theme.DrawText(g, "百", Theme.FLogo, Color.White, LogoR, StringAlignment.Center, StringAlignment.Center);
            Theme.DrawSparkle(g, LogoR.Right - 1, LogoR.Top + 1, 7.5f, Theme.Hex("#FFD166"));

            // Title + badge
            Theme.DrawText(g, "高考百日逆袭", Theme.FTitle, Theme.Ink, new RectangleF(108, 19, 220, 36), StringAlignment.Near, StringAlignment.Center);
            float titleW = Theme.MeasureText(g, "高考百日逆袭", Theme.FTitle);
            RectangleF badge = new RectangleF(108 + titleW + 12, 25, 74, 24);
            Theme.FillRound(g, badge, 12, Theme.BrandSoft);
            Theme.DrawText(g, "学习启动器", Theme.FPill, Theme.Brand1, badge, StringAlignment.Center, StringAlignment.Center);

            Theme.DrawText(g, "八大学科 · 一站式学习启动台", Theme.FSubTitle, Theme.Muted, new RectangleF(110, 56, 360, 20), StringAlignment.Near, StringAlignment.Center);

            // Stats chips
            int installed = 0;
            int running = 0;
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                if (rt.Installed) installed++;
                if (rt.Status == SubjectStatus.Running) running++;
            }
            DrawStatChip(g, Chip1R, installed + "/" + _core.Subjects.Count, "已安装", Theme.Brand1);
            DrawStatChip(g, Chip2R, running.ToString(), "运行中", Theme.Hex("#22C55E"));

            // Countdown pill
            DrawCountdown(g, CountR);

            // Window buttons
            DrawWindowButtons(g);
        }

        private void DrawStatChip(Graphics g, RectangleF r, string value, string label, Color accent)
        {
            Theme.SoftShadow(g, r, 16, 3, 24);
            Theme.FillRound(g, r, 16, Color.White);
            Theme.DrawRound(g, r, 16, Theme.Border, 1f);
            Theme.DrawText(g, value, Theme.FStatVal, Theme.Ink, new RectangleF(r.X, r.Y + 7, r.Width, 28), StringAlignment.Center, StringAlignment.Center);
            Theme.DrawText(g, label, Theme.FStatLabel, Theme.Muted, new RectangleF(r.X, r.Y + 36, r.Width, 16), StringAlignment.Center, StringAlignment.Center);
            using (SolidBrush b = new SolidBrush(accent)) g.FillEllipse(b, r.X + 12, r.Y + 12, 5, 5);
        }

        private void DrawCountdown(Graphics g, RectangleF r)
        {
            DateTime exam = new DateTime(DateTime.Today.Year, 6, 7);
            if (exam.Date < DateTime.Today) exam = new DateTime(DateTime.Today.Year + 1, 6, 7);
            int days = (exam.Date - DateTime.Today).Days;

            Theme.SoftShadow(g, r, 18, 3, 30);
            Theme.FillGradientRound(g, r, 18, Theme.Hex("#FFF7E7"), Theme.Hex("#FFEAC9"), 25f);
            Theme.DrawRound(g, r, 18, Theme.Hex("#F6DFB2"), 1.2f);
            Theme.DrawSun(g, r.X + 27, r.Y + r.Height / 2f, 11f, Theme.Orange);

            if (days > 0)
            {
                Theme.DrawText(g, "距离 " + exam.Year + " 高考还有", Theme.FCountLabel, Theme.Hex("#9A6A1F"), new RectangleF(r.X + 46, r.Y + 7, 154, 17), StringAlignment.Near, StringAlignment.Center);
                string num = days.ToString();
                Theme.DrawText(g, num, Theme.FCountBig, Theme.Hex("#E07A12"), new RectangleF(r.X + 46, r.Y + 22, 70, 36), StringAlignment.Near, StringAlignment.Center);
                float nw = Theme.MeasureText(g, num, Theme.FCountBig);
                Theme.DrawText(g, "天", Theme.FCountLabel, Theme.Hex("#9A6A1F"), new RectangleF(r.X + 46 + nw + 4, r.Y + 33, 24, 18), StringAlignment.Near, StringAlignment.Center);
            }
            else
            {
                Theme.DrawText(g, "高考进行时 · 加油！", Theme.FSettingsLabel, Theme.Hex("#C06A12"), new RectangleF(r.X + 46, r.Y + 10, 154, 42), StringAlignment.Near, StringAlignment.Center);
            }
        }

        private void DrawWindowButtons(Graphics g)
        {
            // 关闭
            bool closeHover = _hoverKey == "win-close";
            if (closeHover) Theme.FillRound(g, CloseR, 17, Theme.Hex("#FFE4E0"));
            Color cc = closeHover ? Theme.Red : Theme.Hex("#83968D");
            using (Pen pen = new Pen(cc, 1.9f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = CloseR.X + CloseR.Width / 2f;
                float cy = CloseR.Y + CloseR.Height / 2f;
                g.DrawLine(pen, cx - 5.5f, cy - 5.5f, cx + 5.5f, cy + 5.5f);
                g.DrawLine(pen, cx + 5.5f, cy - 5.5f, cx - 5.5f, cy + 5.5f);
            }
            // 最小化
            bool minHover = _hoverKey == "win-min";
            if (minHover) Theme.FillRound(g, MinR, 17, Theme.Hex("#E4EEE8"));
            Color mc = minHover ? Theme.Ink : Theme.Hex("#83968D");
            using (Pen pen = new Pen(mc, 1.9f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = MinR.X + MinR.Width / 2f;
                float cy = MinR.Y + MinR.Height / 2f;
                g.DrawLine(pen, cx - 6f, cy + 1f, cx + 6f, cy + 1f);
            }
        }

        private void DrawCards(Graphics g)
        {
            for (int i = 0; i < _core.Subjects.Count; i++) DrawCard(g, i);
        }

        private static Color Shade(Color c, float f)
        {
            int r = (int)Math.Max(0, Math.Min(255, c.R * f));
            int gg = (int)Math.Max(0, Math.Min(255, c.G * f));
            int b = (int)Math.Max(0, Math.Min(255, c.B * f));
            return Color.FromArgb(c.A, r, gg, b);
        }

        private static Color Blend(Color a, Color b, float t)
        {
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * t),
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        private void DrawCard(Graphics g, int i)
        {
            SubjectRuntime rt = _core.Subjects[i];
            SubjectDef def = rt.Def;
            SubjectStatus st = rt.Status;
            RectangleF baseR = CardRect(i);
            float lift = (float)(rt.UiHover * 3.0);
            RectangleF r = baseR;
            r.Y -= lift;

            Color c1 = Theme.Hex(def.Color1);
            Color c2 = Theme.Hex(def.Color2);
            bool mutedLook = st == SubjectStatus.NotAvailable;
            if (mutedLook)
            {
                c1 = Blend(c1, Color.White, 0.42f);
                c2 = Blend(c2, Color.White, 0.32f);
            }

            // 卡片底与投影
            Theme.SoftShadow(g, r, 22, 5, (int)(26 + rt.UiHover * 22));
            Theme.FillRound(g, r, 22, Theme.CardBg);
            Color borderC = Theme.Border;
            if (rt.UiHover > 0.02) borderC = Blend(Theme.Border, Theme.A(c1, 255), (float)(0.55 * rt.UiHover));
            if (mutedLook) borderC = Theme.A(Theme.Hex("#D9D2F2"), 190);
            Theme.DrawRound(g, r, 22, borderC, 1.2f);

            // 学科图标
            RectangleF icon = new RectangleF(r.X + 18, r.Y + 18, 46, 46);
            if (!mutedLook) Theme.SoftShadow(g, icon, 14, 3, 34);
            Theme.FillGradientRound(g, icon, 14, c1, c2, 55f);
            Theme.DrawText(g, def.ShortName, Theme.FCardIcon, Color.White, icon, StringAlignment.Center, StringAlignment.Center);
            // 图标高光小点
            using (SolidBrush hb = new SolidBrush(Theme.A(Color.White, 70)))
            {
                g.FillEllipse(hb, icon.X + 9, icon.Y + 8, 5, 5);
            }

            // 状态胶囊
            DrawStatusPill(g, r, rt);

            // 学科名
            Theme.DrawText(g, def.Name, Theme.FCardName, Theme.Ink, new RectangleF(r.X + 18, r.Y + 74, 140, 26), StringAlignment.Near, StringAlignment.Center);

            // 一句话描述
            Color tagColor = mutedLook ? Theme.Light : Theme.Muted;
            Theme.DrawTextWrap(g, def.Tagline, Theme.FTagline, tagColor, new RectangleF(r.X + 18, r.Y + 104, 214, 36), StringAlignment.Near);

            // 辅助信息（安装包信息 / 更新提示）
            string meta = BuildMeta(rt);
            Color metaColor = Theme.Light;
            if (rt.IsUpdating)
            {
                meta = "正在更新 " + rt.UpdateProgress + "% · " + (rt.UpdateStage ?? "…");
                if (meta.Length > 26) meta = meta.Substring(0, 26) + "…";
                metaColor = Theme.Orange;
            }
            else if (rt.UpdateAvailable && !rt.IsTransient)
            {
                bool metaHover = _hoverKey == KeyOf(i, "updates");
                meta = "发现新版本 v" + rt.UpdateVersion + " · 点击更新";
                metaColor = metaHover ? Theme.Hex("#C26A0A") : Theme.Hex("#E08A1A");
            }
            Theme.DrawText(g, meta, Theme.FMeta, metaColor, new RectangleF(r.X + 18, r.Y + 143, 214, 16), StringAlignment.Near, StringAlignment.Center);
            if (rt.UpdateAvailable && !rt.IsUpdating && _hoverKey == KeyOf(i, "updates"))
            {
                float mw = Math.Min(214f, Theme.MeasureText(g, meta, Theme.FMeta));
                using (Pen up = new Pen(Theme.A(metaColor, 150), 1f))
                {
                    g.DrawLine(up, r.X + 18, r.Y + 160.5f, r.X + 18 + mw, r.Y + 160.5f);
                }
            }

            // 底部按钮 / 进度
            float by = r.Y + 184;
            if (st == SubjectStatus.Installing)
            {
                DrawProgress(g, r, rt, c1, c2);
            }
            else if (st == SubjectStatus.NotAvailable)
            {
                DrawButton(g, new RectangleF(r.X + 18, by, 214, 44), "敬请期待", ButtonKind.Soft, c1, c2, IconKind.None, false, false);
            }
            else if (st == SubjectStatus.NotInstalled)
            {
                RectangleF p = new RectangleF(r.X + 18, by, 214, 44);
                bool hov = _hoverKey == KeyOf(i, "install");
                bool press = _pressedKey == KeyOf(i, "install");
                DrawButton(g, p, "一键安装", ButtonKind.Primary, c1, c2, IconKind.Download, hov, press);
            }
            else if (st == SubjectStatus.Stopped)
            {
                DrawStoppedButtons(g, i, rt, r, c1, c2, by);
            }
            else if (st == SubjectStatus.Starting)
            {
                DrawButton(g, new RectangleF(r.X + 18, by, 108, 44), "启动中" + Dots(), ButtonKind.PrimaryMuted, c1, c2, IconKind.None, false, false);
                DrawButton(g, new RectangleF(r.X + 134, by, 98, 44), "开始学习", ButtonKind.Disabled, Color.Gray, Color.Gray, IconKind.Play, false, false);
            }
            else if (st == SubjectStatus.Stopping)
            {
                DrawButton(g, new RectangleF(r.X + 18, by, 88, 44), "停止中" + Dots(), ButtonKind.Stop, Theme.Red, Theme.Red, IconKind.Stop, false, false);
                DrawButton(g, new RectangleF(r.X + 114, by, 118, 44), "开始学习", ButtonKind.Disabled, Color.Gray, Color.Gray, IconKind.Play, false, false);
            }
            else if (st == SubjectStatus.Running)
            {
                RectangleF stopR = new RectangleF(r.X + 18, by, 88, 44);
                RectangleF learnR = new RectangleF(r.X + 114, by, 118, 44);
                string stopKey = KeyOf(i, "stop");
                string learnKey = KeyOf(i, "learn");
                DrawButton(g, stopR, "停止运行", ButtonKind.Stop, Theme.Red, Theme.Red, IconKind.Stop, _hoverKey == stopKey, _pressedKey == stopKey);
                DrawButton(g, learnR, "开始学习", ButtonKind.Learn, Theme.Brand1, Theme.Brand2, IconKind.Play, _hoverKey == learnKey, _pressedKey == learnKey);
            }
        }

        private void DrawStoppedButtons(Graphics g, int i, SubjectRuntime rt, RectangleF r, Color c1, Color c2, float by)
        {
            RectangleF startR = new RectangleF(r.X + 18, by, 108, 44);
            RectangleF learnR = new RectangleF(r.X + 134, by, 98, 44);
            string startKey = KeyOf(i, "start");
            DrawButton(g, startR, "启动运行", ButtonKind.Primary, c1, c2, IconKind.Play, _hoverKey == startKey, _pressedKey == startKey);
            DrawButton(g, learnR, "开始学习", ButtonKind.Disabled, Color.Gray, Color.Gray, IconKind.Play, false, false);
        }

        private static string KeyOf(int i, string action)
        {
            return "subj:" + i + ":" + action;
        }

        private string Dots()
        {
            int n = 1 + (int)((_phase * 0.9) % 3);
            return new string('·', n);
        }

        private string BuildMeta(SubjectRuntime rt)
        {
            SubjectStatus st = rt.Status;
            if (st == SubjectStatus.Installing) return "";
            if (st == SubjectStatus.NotAvailable) return "敬请期待 · 即将上线";
            if (rt.Installed)
            {
                string ver = string.IsNullOrEmpty(rt.InstalledVersion) ? "1.0.0" : rt.InstalledVersion;
                int port = rt.ActivePort > 0 ? rt.ActivePort : _core.GetPreferredPort(rt.Def);
                return "v" + ver + " · 本地端口 " + port;
            }
            SourceEntry e = rt.Source;
            if (e != null)
            {
                string kindText = (rt.SourceOrigin == "http") ? "在线安装包" : "离线安装包";
                return "v" + e.Version + " · " + AppEnv.FormatBytes(e.Size) + " · " + kindText;
            }
            return "";
        }

        private void DrawStatusPill(Graphics g, RectangleF r, SubjectRuntime rt)
        {
            SubjectStatus st = rt.Status;
            string label;
            Color bg, fg, dot;
            bool pulse = false;
            switch (st)
            {
                case SubjectStatus.NotAvailable:
                    label = "敬请期待"; bg = Theme.Hex("#F1ECFF"); fg = Theme.Hex("#7C5CD6"); dot = Theme.Hex("#A78BEA"); break;
                case SubjectStatus.NotInstalled:
                    label = "尚未安装"; bg = Theme.Hex("#F3F5F2"); fg = Theme.Hex("#7D8E85"); dot = Theme.Hex("#B7C4BD"); break;
                case SubjectStatus.Installing:
                    label = "安装中"; bg = Theme.Hex("#E8F1FF"); fg = Theme.Hex("#2F6FD6"); dot = Theme.Hex("#4C8DF0"); pulse = true; break;
                case SubjectStatus.Stopped:
                    label = "尚未运行"; bg = Theme.Hex("#EEF5F2"); fg = Theme.Hex("#4F7C69"); dot = Theme.Hex("#93B9A8"); break;
                case SubjectStatus.Starting:
                    label = "启动中"; bg = Theme.Hex("#E7F6EE"); fg = Theme.Brand1; dot = Theme.Brand1; pulse = true; break;
                case SubjectStatus.Stopping:
                    label = "停止中"; bg = Theme.Hex("#FFF2E8"); fg = Theme.Hex("#C06A1B"); dot = Theme.Hex("#F0A04B"); pulse = true; break;
                default:
                    label = "运行中"; bg = Theme.Hex("#E1F7EA"); fg = Theme.Hex("#15803D"); dot = Theme.Hex("#22C55E"); pulse = true; break;
            }
            float tw = Theme.MeasureText(g, label, Theme.FPill);
            float pw = 11 + 7 + 6 + tw + 12;
            RectangleF pr = new RectangleF(r.Right - 18 - pw, r.Y + 25, pw, 24);
            Theme.FillRound(g, pr, 12, bg);
            float dx = pr.X + 14.5f;
            float dy = pr.Y + 12f;
            if (pulse)
            {
                float k = (float)(0.5 + 0.5 * Math.Sin(_phase));
                using (SolidBrush ring = new SolidBrush(Theme.A(dot, (int)(30 + 60 * k))))
                {
                    g.FillEllipse(ring, dx - 6f, dy - 6f, 12f, 12f);
                }
            }
            using (SolidBrush db = new SolidBrush(dot)) g.FillEllipse(db, dx - 3.5f, dy - 3.5f, 7f, 7f);
            Theme.DrawText(g, label, Theme.FPill, fg, new RectangleF(pr.X + 24, pr.Y, pw - 30, 24), StringAlignment.Near, StringAlignment.Center);
        }

        private void DrawProgress(Graphics g, RectangleF r, SubjectRuntime rt, Color c1, Color c2)
        {
            int pct = (int)Math.Round(Math.Min(100, Math.Max(0, rt.UiProgress)));
            string stage = rt.Stage ?? "";
            if (stage.Length > 12) stage = stage.Substring(0, 12) + "…";
            Theme.DrawText(g, stage, Theme.FProgressLabel, Theme.Ink2, new RectangleF(r.X + 18, r.Y + 179, 152, 18), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, pct + "%", Theme.FProgressPct, Shade(c1, 0.82f), new RectangleF(r.X + 158, r.Y + 178, 74, 19), StringAlignment.Far, StringAlignment.Center);

            RectangleF barBg = new RectangleF(r.X + 18, r.Y + 202, 214, 9);
            Theme.FillRound(g, barBg, 4.5f, Theme.Hex("#ECF1EE"));
            float w = 214f * pct / 100f;
            if (w < 9f) w = 9f;
            RectangleF barFill = new RectangleF(barBg.X, barBg.Y, w, 9f);
            Theme.FillGradientRound(g, barFill, 4.5f, c1, c2, 0f);
            // 流动高光
            float shine = (float)((_phase * 26.0) % (w + 30)) - 15;
            RectangleF sr = new RectangleF(barBg.X + shine, barBg.Y + 1.5f, 14, 6);
            using (GraphicsPath clip = Theme.RoundRect(barFill, 4.5f))
            {
                GraphicsState state = g.Save();
                g.SetClip(clip, CombineMode.Intersect);
                using (LinearGradientBrush sb = new LinearGradientBrush(new RectangleF(sr.X - 8, sr.Y, sr.Width + 16, sr.Height), Theme.A(Color.White, 0), Theme.A(Color.White, 150), 0f))
                {
                    ColorBlend cb = new ColorBlend();
                    cb.Colors = new Color[] { Theme.A(Color.White, 0), Theme.A(Color.White, 110), Theme.A(Color.White, 0) };
                    cb.Positions = new float[] { 0f, 0.5f, 1f };
                    sb.InterpolationColors = cb;
                    g.FillRectangle(sb, sr);
                }
                g.Restore(state);
            }

            string size = rt.SizeText ?? "";
            Theme.DrawText(g, size, Theme.FProgressSize, Theme.Light, new RectangleF(r.X + 18, r.Y + 215, 214, 15), StringAlignment.Near, StringAlignment.Center);
        }

        private enum ButtonKind { Primary, PrimaryMuted, Learn, Stop, Disabled, Soft, Outline, Neutral }

        private enum IconKind { None, Download, Play, Stop }

        private void DrawButton(Graphics g, RectangleF rect, string text, ButtonKind kind, Color c1, Color c2, IconKind icon, bool hover, bool pressed)
        {
            float dy = pressed ? 1.2f : 0f;
            RectangleF r = new RectangleF(rect.X, rect.Y + dy, rect.Width, rect.Height);
            Color textColor = Color.White;
            Color iconColor = Color.White;

            if (kind == ButtonKind.Primary || kind == ButtonKind.PrimaryMuted || kind == ButtonKind.Learn)
            {
                Color g1, g2;
                if (kind == ButtonKind.Learn)
                {
                    g1 = hover ? Theme.Hex("#2A9465") : Theme.Brand1;
                    g2 = hover ? Theme.Hex("#57CD96") : Theme.Brand2;
                }
                else
                {
                    g1 = c1;
                    g2 = c2;
                    if (hover)
                    {
                        g1 = Shade(c1, 0.93f);
                        g2 = Shade(c2, 0.93f);
                    }
                }
                if (kind == ButtonKind.PrimaryMuted)
                {
                    g1 = Blend(g1, Theme.DisabledBg, 0.52f);
                    g2 = Blend(g2, Theme.DisabledBg, 0.52f);
                }
                if (hover && !pressed)
                {
                    using (GraphicsPath sp = Theme.RoundRect(new RectangleF(r.X + 1, r.Y + 3, r.Width - 2, r.Height), 13))
                    using (SolidBrush sh = new SolidBrush(Theme.A(kind == ButtonKind.Learn ? Theme.Brand1 : c1, kind == ButtonKind.PrimaryMuted ? 22 : 46)))
                    {
                        g.FillPath(sh, sp);
                    }
                }
                Theme.FillGradientRound(g, r, 13, g1, g2, 12f);
                // 顶部柔和高光
                using (GraphicsPath hp = Theme.RoundRect(new RectangleF(r.X + 1.5f, r.Y + 1.5f, r.Width - 3f, r.Height * 0.46f), 11f))
                using (SolidBrush hb = new SolidBrush(Theme.A(Color.White, 34)))
                {
                    g.FillPath(hb, hp);
                }
                if (kind == ButtonKind.PrimaryMuted)
                {
                    textColor = Theme.A(Color.White, 235);
                    iconColor = Theme.A(Color.White, 235);
                }
            }
            else if (kind == ButtonKind.Stop)
            {
                Color bg = hover ? Theme.Hex("#FFE4E0") : Theme.Hex("#FFF3F1");
                Theme.FillRound(g, r, 13, bg);
                Theme.DrawRound(g, r, 13, hover ? Theme.Hex("#F4B7AF") : Theme.Hex("#F8D2CD"), 1.2f);
                textColor = Theme.Hex("#D8483E");
                iconColor = textColor;
            }
            else if (kind == ButtonKind.Soft)
            {
                Theme.FillRound(g, r, 13, Theme.Hex("#F3F0FF"));
                Theme.DrawRound(g, r, 13, Theme.Hex("#E3DCFA"), 1.2f);
                textColor = Theme.Hex("#8B72D9");
                iconColor = textColor;
            }
            else if (kind == ButtonKind.Outline)
            {
                Theme.FillRound(g, r, 13, hover ? Theme.BrandSoft : Color.White);
                Theme.DrawRound(g, r, 13, hover ? Theme.Brand2 : Theme.Hex("#CFE3D8"), 1.2f);
                textColor = Theme.Brand1;
                iconColor = textColor;
            }
            else if (kind == ButtonKind.Neutral)
            {
                Theme.FillRound(g, r, 13, hover ? Theme.Hex("#F1F6F2") : Color.White);
                Theme.DrawRound(g, r, 13, Theme.Hex("#DCE6E0"), 1.2f);
                textColor = Theme.Ink2;
                iconColor = textColor;
            }
            else
            {
                Theme.FillRound(g, r, 13, Theme.DisabledBg);
                textColor = Theme.DisabledText;
                iconColor = Theme.DisabledText;
            }

            float tw = Theme.MeasureText(g, text, Theme.FBtn);
            float iconW = icon == IconKind.None ? 0f : 14f;
            float gap = icon == IconKind.None ? 0f : 6f;
            float totalW = tw + iconW + gap;
            float startX = r.X + (r.Width - totalW) / 2f;
            if (icon != IconKind.None)
            {
                RectangleF ir = new RectangleF(startX, r.Y + (r.Height - 14f) / 2f, 14f, 14f);
                if (icon == IconKind.Download) Theme.DrawDownload(g, ir, iconColor);
                else if (icon == IconKind.Play) Theme.DrawPlay(g, ir, iconColor);
                else if (icon == IconKind.Stop) Theme.DrawStopSquare(g, ir, iconColor);
            }
            Theme.DrawText(g, text, Theme.FBtn, textColor, new RectangleF(startX + iconW + gap, r.Y, tw + 8, r.Height), StringAlignment.Near, StringAlignment.Center);
        }

        private void DrawFooter(Graphics g)
        {
            float cy = 704f;
            string left = "本地运行 · 学习数据仅保存在本机";
            using (SolidBrush dot = new SolidBrush(Theme.Hex("#3FBF83"))) g.FillEllipse(dot, 40, cy - 4, 8, 8);
            Theme.DrawText(g, left, Theme.FFooter, Theme.Muted, new RectangleF(56, cy - 12, 240, 24), StringAlignment.Near, StringAlignment.Center);
            float lw = Theme.MeasureText(g, left, Theme.FFooter);
            Theme.DrawText(g, "·", Theme.FFooter, Theme.Light, new RectangleF(56 + lw + 8, cy - 12, 14, 24), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, _core.SourceSummary, Theme.FFooter, Theme.Light, new RectangleF(56 + lw + 22, cy - 12, 420, 24), StringAlignment.Near, StringAlignment.Center);

            string updateLabel = _update.Checking ? "检查中…" : "检查更新";
            DrawFooterLink(g, LinkUpdateR, updateLabel, IconKindRefresh, _hoverKey == "link-update");
            DrawFooterLink(g, LinkDirR, "打开应用目录", IconKindFolder, _hoverKey == "link-dir");
            DrawFooterLink(g, LinkSettingsR, "安装源设置", IconKindGear, _hoverKey == "link-settings");
        }

        private const int IconKindFolder = 1;
        private const int IconKindGear = 2;
        private const int IconKindRefresh = 3;

        private void DrawFooterLink(Graphics g, RectangleF r, string text, int icon, bool hover)
        {
            if (hover) Theme.FillRound(g, r, 16, Theme.BrandSoft);
            Color c = hover ? Theme.Brand1 : Theme.Muted;
            float tw = Theme.MeasureText(g, text, Theme.FLink);
            float totalW = 13 + 5 + tw;
            float startX = r.X + (r.Width - totalW) / 2f;
            RectangleF ir = new RectangleF(startX, r.Y + (r.Height - 13) / 2f, 13, 13);
            if (icon == IconKindFolder) Theme.DrawFolder(g, ir, c);
            else if (icon == IconKindGear) Theme.DrawGear(g, ir, c);
            else Theme.DrawRefresh(g, ir, c);
            Theme.DrawText(g, text, Theme.FLink, c, new RectangleF(startX + 18, r.Y, tw + 8, r.Height), StringAlignment.Near, StringAlignment.Center);
        }

        private void DrawToast(Graphics g)
        {
            if (_toast == null) return;
            DateTime now = DateTime.Now;
            double elapsed = (now - _toastShown).TotalMilliseconds;
            double remain = (_toastExpire.AddMilliseconds(450) - now).TotalMilliseconds;
            if (remain <= 0) return;
            float alpha = 1f;
            if (elapsed < 200) alpha = (float)(elapsed / 200.0);
            else if (remain < 450) alpha = (float)(remain / 450.0);
            if (alpha < 0) alpha = 0;
            if (alpha > 1) alpha = 1;

            float tw = Theme.MeasureText(g, _toast.Text, Theme.FToast);
            float w = 24 + 22 + 10 + tw + 24;
            if (w > 680f) w = 680f;
            float x = (LW - w) / 2f;
            float y = 632f + (1f - alpha) * 8f;
            RectangleF r = new RectangleF(x, y, w, 42f);
            Theme.FillRound(g, r, 21, Theme.A(Theme.Hex("#223F35"), (int)(242 * alpha)));

            Color ic = _toast.Kind == "ok" ? Theme.Hex("#7FE0A8") : _toast.Kind == "warn" ? Theme.Hex("#FFD166") : Theme.Hex("#FF9389");
            float cx = x + 24 + 9;
            float cy = y + 21;
            using (SolidBrush b = new SolidBrush(Theme.A(ic, (int)(255 * alpha)))) g.FillEllipse(b, cx - 9, cy - 9, 18, 18);
            Color mark = Theme.A(Theme.Hex("#1F3D32"), (int)(255 * alpha));
            if (_toast.Kind == "err") Theme.DrawExclaim(g, new RectangleF(cx - 6, cy - 6, 12, 12), mark);
            else Theme.DrawCheck(g, new RectangleF(cx - 6, cy - 6, 12, 12), mark);
            Theme.DrawText(g, _toast.Text, Theme.FToast, Theme.A(Color.White, (int)(255 * alpha)), new RectangleF(x + 56, y, w - 76, r.Height), StringAlignment.Near, StringAlignment.Center);
        }

        // ------------------------------------------------------------------ 命中测试与交互

        private PointF ToLogical(Point p)
        {
            return new PointF(p.X / _s, p.Y / _s);
        }

        private RectangleF CardButtonPrimary(int i)
        {
            SubjectRuntime rt = _core.Subjects[i];
            RectangleF r = CardRect(i);
            float by = r.Y + 184;
            SubjectStatus st = rt.Status;
            if (st == SubjectStatus.Running || st == SubjectStatus.Stopping) return new RectangleF(r.X + 18, by, 88, 44);
            if (st == SubjectStatus.NotInstalled || st == SubjectStatus.NotAvailable || st == SubjectStatus.Installing) return new RectangleF(r.X + 18, by, 214, 44);
            return new RectangleF(r.X + 18, by, 108, 44);
        }

        private RectangleF CardButtonLearn(int i)
        {
            SubjectRuntime rt = _core.Subjects[i];
            RectangleF r = CardRect(i);
            float by = r.Y + 184;
            SubjectStatus st = rt.Status;
            if (st == SubjectStatus.Running || st == SubjectStatus.Stopping) return new RectangleF(r.X + 114, by, 118, 44);
            if (st == SubjectStatus.Stopped || st == SubjectStatus.Starting) return new RectangleF(r.X + 134, by, 98, 44);
            return RectangleF.Empty;
        }

        private string HitTest(PointF pt)
        {
            if (_selfUpdOpen) return HitTestSelfUpdate(pt);
            if (_updatesOpen) return HitTestUpdates(pt);
            if (_settingsOpen) return HitTestSettings(pt);
            if (CloseR.Contains(pt)) return "win-close";
            if (MinR.Contains(pt)) return "win-min";
            if (LinkUpdateR.Contains(pt)) return "link-update";
            if (LinkDirR.Contains(pt)) return "link-dir";
            if (LinkSettingsR.Contains(pt)) return "link-settings";
            for (int i = 0; i < _core.Subjects.Count; i++)
            {
                if (!CardRect(i).Contains(pt)) continue;
                SubjectRuntime rt = _core.Subjects[i];
                SubjectStatus st = rt.Status;
                RectangleF metaR = new RectangleF(CardRect(i).X + 18, CardRect(i).Y + 138, 214, 26);
                if (rt.UpdateAvailable && !rt.IsTransient && !rt.IsUpdating && metaR.Contains(pt)) return KeyOf(i, "updates");
                if (st == SubjectStatus.NotInstalled && rt.SourceAvailable && CardButtonPrimary(i).Contains(pt)) return KeyOf(i, "install");
                if (st == SubjectStatus.Stopped && CardButtonPrimary(i).Contains(pt)) return KeyOf(i, "start");
                if (st == SubjectStatus.Running)
                {
                    if (CardButtonPrimary(i).Contains(pt)) return KeyOf(i, "stop");
                    if (CardButtonLearn(i).Contains(pt)) return KeyOf(i, "learn");
                }
                return "";
            }
            return "";
        }

        private static bool IsActionable(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            if (key == "win-close" || key == "win-min" || key == "link-dir" || key == "link-settings" || key == "link-update") return true;
            if (key == "settings-save" || key == "settings-cancel" || key == "settings-browse" || key == "settings-close" || key == "settings-ports-reset") return true;
            if (key.StartsWith("upd:")) return true;
            if (key.StartsWith("selfupd:")) return true;
            if (key.StartsWith("subj:"))
            {
                return key.EndsWith(":install") || key.EndsWith(":start") || key.EndsWith(":stop") || key.EndsWith(":learn") || key.EndsWith(":updates");
            }
            return false;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _mouse = ToLogical(e.Location);
            string key = HitTest(_mouse);
            if (key != _hoverKey)
            {
                _hoverKey = key;
                UpdateHoverIndex();
                Cursor = IsActionable(key) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        private void UpdateHoverIndex()
        {
            _hoverIdx = -1;
            if (_hoverKey.StartsWith("subj:"))
            {
                int idx;
                string[] parts = _hoverKey.Split(':');
                if (parts.Length > 1 && int.TryParse(parts[1], out idx)) _hoverIdx = idx;
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _mouse = new PointF(-999, -999);
            if (_hoverKey.Length > 0)
            {
                _hoverKey = "";
                _hoverIdx = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            PointF pt = ToLogical(e.Location);
            string key = HitTest(pt);
            if (key.Length == 0 && !_settingsOpen && !_selfUpdOpen)
            {
                NativeMethods.BeginWindowDrag(Handle);
                return;
            }
            _pressedKey = key;
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            PointF pt = ToLogical(e.Location);
            string key = HitTest(pt);
            string pressed = _pressedKey;
            _pressedKey = "";
            if (pressed.Length > 0 && pressed == key) Execute(key);
            Invalidate();
        }

        private void Execute(string key)
        {
            if (key == "win-close") { Close(); return; }
            if (key == "win-min") { WindowState = FormWindowState.Minimized; return; }
            if (key == "link-update") { RequestManualUpdateCheck(); return; }
            if (key == "link-dir") { _core.OpenInstallRoot(); return; }
            if (key == "link-settings") { OpenSettingsModal(); return; }
            if (key.StartsWith("selfupd:")) { ExecuteSelfUpdateAction(key); return; }
            if (key.StartsWith("upd:")) { ExecuteUpdateAction(key); return; }
            if (key == "settings-toggle") { _settingsCheckUpdates = !_settingsCheckUpdates; Invalidate(); return; }
            if (key == "settings-ports-reset") { ResetPortsToDefault(); return; }
            if (key == "settings-save") { SaveSettings(); return; }
            if (key == "settings-cancel" || key == "settings-close" || key == "modal-dim") { CloseSettingsModal(); return; }
            if (key == "settings-browse") { BrowseSourceDir(); return; }
            if (key.StartsWith("subj:"))
            {
                string[] parts = key.Split(':');
                int idx;
                if (parts.Length < 3 || !int.TryParse(parts[1], out idx) || idx < 0 || idx >= _core.Subjects.Count) return;
                SubjectRuntime rt = _core.Subjects[idx];
                string action = parts[2];
                if (action == "install") _core.RequestInstall(rt);
                else if (action == "start") _core.RequestStart(rt);
                else if (action == "stop") _core.RequestStop(rt);
                else if (action == "learn") _core.OpenLearning(rt);
                else if (action == "updates") OpenUpdatesModal();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                if (_selfUpdOpen)
                {
                    CloseSelfUpdateModal();
                    e.Handled = true;
                }
                else if (_updatesOpen)
                {
                    CloseUpdatesModal();
                    e.Handled = true;
                }
                else if (_settingsOpen)
                {
                    CloseSettingsModal();
                    e.Handled = true;
                }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            bool updating = false;
            foreach (SubjectRuntime rt in _core.Subjects) if (rt.IsUpdating) updating = true;
            bool launcherUpdating = _update != null && _update.LauncherApplying;
            if (!_restartingForUpdate && (_core.AnyInstalling || updating || launcherUpdating))
            {
                DialogResult dr = MessageBox.Show(this, "有学科正在安装或更新，或启动器正在更新，确定要退出吗？\r\n退出后本次操作将中断，稍后重新操作即可。", "高考百日逆袭 · 学习启动器", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (dr != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }
            }
            _timer.Stop();
            _core.StopMonitor();
            base.OnFormClosing(e);
        }
    }
}
