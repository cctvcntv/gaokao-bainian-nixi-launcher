using System;
using System.Drawing;
using System.Windows.Forms;

namespace BainianLauncher
{
    public partial class MainForm
    {
        private bool _selfUpdOpen;
        private int _seenLauncherGen;

        private RectangleF SelfUpdateDialogRect()
        {
            float w = 640f;
            float h = 318f;
            float y = (LH - h) / 2f;
            if (y < 36f) y = 36f;
            return new RectangleF((LW - w) / 2f, y, w, h);
        }

        private RectangleF SelfUpdateCloseRect(RectangleF d)
        {
            return new RectangleF(d.Right - 46, d.Y + 16, 30, 30);
        }

        private RectangleF SelfUpdatePrimaryRect(RectangleF d)
        {
            return new RectangleF(d.Right - 28 - 132, d.Bottom - 62, 132, 42);
        }

        private RectangleF SelfUpdateDismissRect(RectangleF d)
        {
            RectangleF p = SelfUpdatePrimaryRect(d);
            return new RectangleF(p.X - 10 - 96, p.Y, 96, 42);
        }

        private void OpenSelfUpdateModal()
        {
            if (_settingsOpen) CloseSettingsModal();
            if (_updatesOpen) CloseUpdatesModal();
            _selfUpdOpen = true;
            _hoverKey = "";
            _pressedKey = "";
            Cursor = Cursors.Default;
            Invalidate();
        }

        private void CloseSelfUpdateModal()
        {
            if (_update.LauncherApplying)
            {
                _core.AddToast("ok", "启动器正在更新，请稍候…");
                return;
            }
            _selfUpdOpen = false;
            _hoverKey = "";
            _pressedKey = "";
            Invalidate();
        }

        private string HitTestSelfUpdate(PointF pt)
        {
            RectangleF d = SelfUpdateDialogRect();
            if (SelfUpdateCloseRect(d).Contains(pt)) return "selfupd:close";
            if (_update.LauncherApplying) return "";
            if (SelfUpdatePrimaryRect(d).Contains(pt)) return "selfupd:go";
            if (SelfUpdateDismissRect(d).Contains(pt)) return "selfupd:close";
            if (!d.Contains(pt)) return "selfupd:close";
            return "";
        }

        private void ExecuteSelfUpdateAction(string key)
        {
            if (key == "selfupd:close")
            {
                CloseSelfUpdateModal();
                return;
            }
            if (key == "selfupd:go")
            {
                if (_update.LauncherApplying) return;
                LauncherRelease rel = _update.LauncherLatest;
                string cur = UpdateService.CurrentLauncherVersion();
                string to = rel != null ? (rel.Version ?? "") : "";
                _update.StartLauncherUpdate("--updated-from " + cur + " --updated-to " + to);
                Invalidate();
            }
        }

        private static string SelfNotesLine(string notes)
        {
            if (string.IsNullOrEmpty(notes)) return "优化体验与问题修复，更新后自动重启。";
            string s = notes.Replace("\r", " ").Replace("\n", " ").Trim();
            while (s.IndexOf("  ") >= 0) s = s.Replace("  ", " ");
            while (s.StartsWith("#")) s = s.Substring(1).TrimStart();
            if (s.Length > 68) s = s.Substring(0, 68) + "…";
            return s;
        }

        private void DrawSelfUpdate(Graphics g)
        {
            using (SolidBrush dim = new SolidBrush(Theme.A(Theme.Hex("#153127"), 118)))
            {
                g.FillRectangle(dim, 0, 0, LW, LH);
            }
            RectangleF d = SelfUpdateDialogRect();
            Theme.SoftShadow(g, d, 26, 10, 110);
            Theme.FillRound(g, d, 26, Color.White);

            LauncherRelease rel = _update.LauncherLatest;
            string cur = UpdateService.CurrentLauncherVersion();
            string ver = rel != null ? (rel.Version ?? "") : "";
            bool applying = _update.LauncherApplying;
            bool failed = !applying && !string.IsNullOrEmpty(_update.LauncherError) && _update.LauncherProgress == 0 && rel != null && !_update.LauncherRestartPending;

            // 头部图标
            RectangleF hi = new RectangleF(d.X + 28, d.Y + 22, 44, 44);
            Theme.FillGradientRound(g, hi, 14, Theme.Hex("#F08A24"), Theme.Hex("#FBCB5C"), 45f);
            Theme.DrawRefresh(g, new RectangleF(hi.X + 11, hi.Y + 11, 22, 22), Color.White);

            string title;
            if (failed) title = "启动器更新失败";
            else if (applying) title = "正在更新启动器 v" + ver + "…";
            else title = "发现启动器新版本 v" + ver;
            Theme.DrawText(g, title, Theme.FDialogTitle, Theme.Ink, new RectangleF(d.X + 86, d.Y + 18, 460, 30), StringAlignment.Near, StringAlignment.Center);
            string sub = "当前版本 v" + cur + " → 最新版本 v" + ver + "，更新后自动重启，学科服务与学习数据不受影响。";
            Theme.DrawText(g, sub, Theme.FSettingsSub, Theme.Muted, new RectangleF(d.X + 86, d.Y + 48, 500, 20), StringAlignment.Near, StringAlignment.Center);

            string timeline = _update.LauncherLastCheckTime == DateTime.MinValue ? "尚未检查" : _update.LauncherLastCheckTime.ToString("HH:mm");
            string srcLine = "更新源：码云 Releases（学习启动器）· " + timeline + (_update.LauncherChecking ? " · 正在检查…" : "");
            Theme.DrawText(g, srcLine, Theme.FSettingsHint, Theme.Light, new RectangleF(d.X + 30, d.Y + 84, 480, 18), StringAlignment.Near, StringAlignment.Center);

            // 关闭按钮
            bool closeHover = _hoverKey == "selfupd:close" && !applying;
            RectangleF cr = SelfUpdateCloseRect(d);
            if (closeHover) Theme.FillRound(g, cr, 15, Theme.Hex("#FFE4E0"));
            using (Pen pen = new Pen(closeHover ? Theme.Red : Theme.Hex("#8A9C93"), 1.9f))
            {
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                float cx = cr.X + 15, cy = cr.Y + 15;
                g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
            }

            // 版本信息面板
            RectangleF panel = new RectangleF(d.X + 28, d.Y + 114, d.Width - 56, 92);
            Theme.FillRound(g, panel, 16, Theme.Hex("#FFF8EC"));
            Theme.DrawRound(g, panel, 16, Theme.Hex("#FBE6C2"), 1f);
            Theme.DrawText(g, "学习启动器", Theme.FUpdateName, Theme.Ink, new RectangleF(panel.X + 18, panel.Y + 10, 200, 22), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "v" + cur, Theme.FUpdateVer, Theme.Muted, new RectangleF(panel.X + 18, panel.Y + 38, 80, 22), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "→", Theme.FUpdateVer, Theme.Light, new RectangleF(panel.X + 96, panel.Y + 38, 20, 22), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "v" + ver, Theme.FBtn, Theme.Hex("#E08A1A"), new RectangleF(panel.X + 118, panel.Y + 38, 120, 22), StringAlignment.Near, StringAlignment.Center);
            string sizeText = rel != null && rel.Size > 0 ? AppEnv.FormatBytes(rel.Size) : "—";
            Theme.DrawText(g, "更新包 " + sizeText + " · 已签名校验 SHA256", Theme.FSettingsHint, Theme.Light, new RectangleF(panel.X + 300, panel.Y + 12, 250, 20), StringAlignment.Far, StringAlignment.Center);
            Theme.DrawText(g, SelfNotesLine(rel != null ? rel.Notes : ""), Theme.FSettingsHint, Theme.Ink2, new RectangleF(panel.X + 18, panel.Y + 62, panel.Width - 36, 20), StringAlignment.Near, StringAlignment.Center);

            // 进度 / 错误
            if (applying || _update.LauncherProgress > 0)
            {
                int pct = Math.Max(0, Math.Min(100, _update.LauncherProgress));
                RectangleF barBg = new RectangleF(d.X + 28, d.Y + 218, d.Width - 56, 10);
                Theme.FillRound(g, barBg, 5, Theme.Hex("#EEF2EF"));
                float w = (d.Width - 56) * pct / 100f;
                if (w > 0)
                {
                    if (w < 10) w = 10;
                    Theme.FillGradientRound(g, new RectangleF(barBg.X, barBg.Y, w, 10), 5, Theme.Hex("#F08A24"), Theme.Hex("#3CC47C"), 0f);
                }
                string stage = _update.LauncherStage ?? "";
                if (stage.Length > 40) stage = stage.Substring(0, 40) + "…";
                Theme.DrawText(g, stage, Theme.FSettingsHint, Theme.Ink2, new RectangleF(d.X + 28, d.Y + 234, 420, 18), StringAlignment.Near, StringAlignment.Center);
                Theme.DrawText(g, pct + "%", Theme.FUpdatePct, Theme.Hex("#E08A1A"), new RectangleF(d.Right - 90, d.Y + 234, 62, 18), StringAlignment.Far, StringAlignment.Center);
            }
            else if (failed)
            {
                string err = _update.LauncherError ?? "更新失败";
                if (err.Length > 60) err = err.Substring(0, 60) + "…";
                Theme.DrawText(g, err, Theme.FUpdateErr, Theme.Red, new RectangleF(d.X + 28, d.Y + 220, d.Width - 56, 20), StringAlignment.Near, StringAlignment.Center);
            }

            // 底部按钮
            RectangleF primary = SelfUpdatePrimaryRect(d);
            RectangleF dismiss = SelfUpdateDismissRect(d);
            if (applying)
            {
                DrawButton(g, dismiss, "请稍候", ButtonKind.Neutral, Theme.Ink2, Theme.Ink2, IconKind.None, false, false);
                DrawButton(g, primary, "更新中" + Dots(), ButtonKind.PrimaryMuted, Theme.Brand1, Theme.Brand2, IconKind.None, false, false);
            }
            else
            {
                DrawButton(g, dismiss, "稍后再说", ButtonKind.Neutral, Theme.Ink2, Theme.Ink2, IconKind.None, _hoverKey == "selfupd:close", false);
                DrawButton(g, primary, failed ? "重试" : "立即更新", ButtonKind.Learn, Theme.Brand1, Theme.Brand2, IconKind.None, _hoverKey == "selfupd:go", _pressedKey == "selfupd:go");
            }
        }
    }
}
