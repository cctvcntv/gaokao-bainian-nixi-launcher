using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BainianLauncher
{
    public partial class MainForm
    {
        private bool _updatesOpen;
        private int _seenUpdateGen;
        private bool _manualUpdateCheck;
        private readonly List<string> _updatesKeys = new List<string>();
        private readonly Dictionary<string, string> _updatesFrom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private const float UpdateRowH = 44f;
        private const float UpdateRowGap = 8f;

        private SubjectRuntime SubjectByKey(string key)
        {
            foreach (SubjectRuntime rt in _core.Subjects) if (rt.Def.Key == key) return rt;
            return null;
        }

        private void HandleUpdatePrompt()
        {
            bool anyOpen = _updatesOpen || _selfUpdOpen;
            int lgen = _update.LauncherPromptGeneration;
            if (lgen != _seenLauncherGen)
            {
                _seenLauncherGen = lgen;
                if (_update.LauncherHasUpdate && !anyOpen)
                {
                    _manualUpdateCheck = false;
                    OpenSelfUpdateModal();
                    return;
                }
            }
            int gen = _update.PromptGeneration;
            if (gen != _seenUpdateGen)
            {
                _seenUpdateGen = gen;
                if (!anyOpen && _update.HasAnyUpdate)
                {
                    _manualUpdateCheck = false;
                    OpenUpdatesModal();
                    return;
                }
            }
            if (_manualUpdateCheck && !anyOpen && !_update.Checking && !_update.LauncherChecking)
            {
                _manualUpdateCheck = false;
                if (_update.LauncherHasUpdate)
                {
                    OpenSelfUpdateModal();
                    return;
                }
                if (_update.HasAnyUpdate)
                {
                    OpenUpdatesModal();
                    return;
                }
                bool ok = _update.LastCheckOk && _update.LauncherLastCheckOk;
                _core.AddToast(ok ? "ok" : "warn", ok ? "学习启动器与全部学科均为最新版本" : "检查更新失败，请检查网络连接");
            }
        }

        private void RequestManualUpdateCheck()
        {
            if (_update.Checking || _update.LauncherChecking || _update.LauncherApplying)
            {
                _core.AddToast("ok", "正在检查更新，请稍候…");
                return;
            }
            _manualUpdateCheck = true;
            _update.StartCheck(true);
            _update.StartLauncherCheck();
        }

        private void OpenUpdatesModal()
        {
            if (_settingsOpen) CloseSettingsModal();
            _updatesKeys.Clear();
            _updatesFrom.Clear();
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                if (rt.UpdateAvailable)
                {
                    _updatesKeys.Add(rt.Def.Key);
                    string cur = rt.Installed && !string.IsNullOrEmpty(rt.InstalledVersion)
                        ? rt.InstalledVersion
                        : (rt.Source != null ? rt.Source.Version : "0.0.0");
                    _updatesFrom[rt.Def.Key] = cur;
                }
            }
            _updatesOpen = true;
            _hoverKey = "";
            _pressedKey = "";
            _hoverIdx = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }

        private void CloseUpdatesModal()
        {
            _updatesOpen = false;
            _hoverKey = "";
            _pressedKey = "";
            Invalidate();
        }

        private RectangleF UpdatesDialogRect()
        {
            int n = _updatesKeys.Count;
            float contentH = n == 0 ? 88f : n * (UpdateRowH + UpdateRowGap) - UpdateRowGap;
            float h = 112f + contentH + 74f;
            float w = 680f;
            float y = (LH - h) / 2f;
            if (y < 36f) y = 36f;
            return new RectangleF((LW - w) / 2f, y, w, h);
        }

        private RectangleF UpdatesRowRect(RectangleF d, int i)
        {
            return new RectangleF(d.X + 28, d.Y + 118 + i * (UpdateRowH + UpdateRowGap), d.Width - 56, UpdateRowH);
        }

        private RectangleF UpdatesRowButtonRect(RectangleF rr)
        {
            return new RectangleF(rr.Right - 96, rr.Y + 6, 84, 32);
        }

        private RectangleF UpdatesCloseRect(RectangleF d)
        {
            return new RectangleF(d.Right - 46, d.Y + 16, 30, 30);
        }

        private RectangleF UpdatesPrimaryRect(RectangleF d)
        {
            return new RectangleF(d.Right - 28 - 130, d.Bottom - 62, 130, 42);
        }

        private RectangleF UpdatesDismissRect(RectangleF d)
        {
            RectangleF p = UpdatesPrimaryRect(d);
            return new RectangleF(p.X - 10 - 94, p.Y, 94, 42);
        }

        private void UpdatesFlags(out bool anyBusy, out bool anyPending)
        {
            anyBusy = false;
            anyPending = false;
            foreach (string key in _updatesKeys)
            {
                SubjectRuntime rt = SubjectByKey(key);
                if (rt == null) continue;
                if (rt.IsUpdating) anyBusy = true;
                if (rt.UpdateAvailable) anyPending = true;
            }
        }

        private string HitTestUpdates(PointF pt)
        {
            RectangleF d = UpdatesDialogRect();
            if (UpdatesCloseRect(d).Contains(pt)) return "upd:close";
            bool anyBusy;
            bool anyPending;
            UpdatesFlags(out anyBusy, out anyPending);
            if (_updatesKeys.Count > 0)
            {
                for (int i = 0; i < _updatesKeys.Count; i++)
                {
                    SubjectRuntime rt = SubjectByKey(_updatesKeys[i]);
                    if (rt == null) continue;
                    RectangleF rr = UpdatesRowRect(d, i);
                    if (rt.UpdateAvailable && !rt.IsUpdating && UpdatesRowButtonRect(rr).Contains(pt)) return "upd:row:" + i;
                }
                if (anyPending && !anyBusy && UpdatesPrimaryRect(d).Contains(pt)) return "upd:all";
                if (UpdatesDismissRect(d).Contains(pt)) return "upd:close";
                if (!anyPending && UpdatesPrimaryRect(d).Contains(pt)) return "upd:close";
                if (!d.Contains(pt)) return "upd:close";
                return "";
            }
            if (UpdatesPrimaryRect(d).Contains(pt)) return "upd:close";
            if (!d.Contains(pt)) return "upd:close";
            return "";
        }

        private void ExecuteUpdateAction(string key)
        {
            if (key == "upd:close")
            {
                CloseUpdatesModal();
                return;
            }
            if (key == "upd:all")
            {
                _update.RequestUpdateAll();
                return;
            }
            if (key.StartsWith("upd:row:"))
            {
                int i;
                if (!int.TryParse(key.Substring(8), out i)) return;
                if (i < 0 || i >= _updatesKeys.Count) return;
                SubjectRuntime rt = SubjectByKey(_updatesKeys[i]);
                if (rt != null && rt.UpdateAvailable && !rt.IsUpdating) _update.RequestUpdate(rt);
            }
        }

        private void DrawUpdates(Graphics g)
        {
            using (SolidBrush dim = new SolidBrush(Theme.A(Theme.Hex("#153127"), 118)))
            {
                g.FillRectangle(dim, 0, 0, LW, LH);
            }
            RectangleF d = UpdatesDialogRect();
            Theme.SoftShadow(g, d, 26, 10, 110);
            Theme.FillRound(g, d, 26, Color.White);

            bool anyBusy;
            bool anyPending;
            UpdatesFlags(out anyBusy, out anyPending);
            int n = _updatesKeys.Count;

            // 头部
            RectangleF hi = new RectangleF(d.X + 28, d.Y + 22, 44, 44);
            Theme.FillGradientRound(g, hi, 14, Theme.Hex("#F08A24"), Theme.Hex("#FBCB5C"), 45f);
            Theme.DrawRefresh(g, new RectangleF(hi.X + 11, hi.Y + 11, 22, 22), Color.White);
            string title = n > 0 ? ("发现 " + n + " 门学科新版本") : "全部学科已是最新";
            Theme.DrawText(g, title, Theme.FDialogTitle, Theme.Ink, new RectangleF(d.X + 86, d.Y + 18, 440, 30), StringAlignment.Near, StringAlignment.Center);
            string sub;
            if (n > 0) sub = "获取最新版本并自动安装（安装包或便携包），原有学习数据完整保留。";
            else sub = "当前没有可更新的学科版本，可以安心开始今天的学习。";
            Theme.DrawText(g, sub, Theme.FSettingsSub, Theme.Muted, new RectangleF(d.X + 86, d.Y + 48, 470, 20), StringAlignment.Near, StringAlignment.Center);

            // 更新源与检查时间
            string timeline = _update.LastCheckTime == DateTime.MinValue ? "尚未检查" : _update.LastCheckTime.ToString("HH:mm");
            string srcLine = "更新源：" + _update.SourceDescription + " · " + timeline + (_update.Checking ? " · 正在检查…" : "");
            Theme.DrawText(g, srcLine, Theme.FSettingsHint, Theme.Light, new RectangleF(d.X + 30, d.Y + 84, 460, 18), StringAlignment.Near, StringAlignment.Center);

            // 关闭按钮
            bool closeHover = _hoverKey == "upd:close";
            RectangleF cr = UpdatesCloseRect(d);
            if (closeHover) Theme.FillRound(g, cr, 15, Theme.Hex("#FFE4E0"));
            using (Pen pen = new Pen(closeHover ? Theme.Red : Theme.Hex("#8A9C93"), 1.9f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = cr.X + 15, cy = cr.Y + 15;
                g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
            }

            if (n == 0)
            {
                RectangleF panel = new RectangleF(d.X + 28, d.Y + 112, d.Width - 56, 88);
                Theme.FillRound(g, panel, 16, Theme.Hex("#F2FAF5"));
                Theme.DrawRound(g, panel, 16, Theme.Hex("#DDF1E6"), 1f);
                float cy = panel.Y + panel.Height / 2f;
                using (SolidBrush b = new SolidBrush(Theme.Hex("#22C55E"))) g.FillEllipse(b, panel.X + 28, cy - 15, 30, 30);
                Theme.DrawCheck(g, new RectangleF(panel.X + 34, cy - 9, 18, 18), Color.White);
                Theme.DrawText(g, "全部学科均为最新版本", Theme.FUpdateName, Theme.Ink, new RectangleF(panel.X + 72, cy - 20, 380, 20), StringAlignment.Near, StringAlignment.Center);
                Theme.DrawText(g, "启动器会在启动时自动检查码云上的学科新版本。", Theme.FSettingsHint, Theme.Muted, new RectangleF(panel.X + 72, cy + 1, 480, 18), StringAlignment.Near, StringAlignment.Center);
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    SubjectRuntime rt = SubjectByKey(_updatesKeys[i]);
                    if (rt == null) continue;
                    DrawUpdateRow(g, d, i, rt);
                }
            }

            // 底部按钮
            RectangleF primary = UpdatesPrimaryRect(d);
            if (n == 0)
            {
                DrawButton(g, primary, "关闭", ButtonKind.Learn, Theme.Brand1, Theme.Brand2, IconKind.None, _hoverKey == "upd:close", false);
            }
            else if (!anyPending && !anyBusy)
            {
                DrawButton(g, primary, "完成", ButtonKind.Learn, Theme.Brand1, Theme.Brand2, IconKind.None, _hoverKey == "upd:close", false);
            }
            else
            {
                RectangleF dismiss = UpdatesDismissRect(d);
                Theme.DrawText(g, "更新时会自动停止对应学科服务，学习数据不受影响。", Theme.FSettingsHint, Theme.Light, new RectangleF(d.X + 28, primary.Y + 6, 360, 30), StringAlignment.Near, StringAlignment.Center);
                DrawButton(g, dismiss, anyBusy ? "后台更新" : "稍后再说", ButtonKind.Neutral, Theme.Ink2, Theme.Ink2, IconKind.None, _hoverKey == "upd:close", false);
                if (anyBusy)
                {
                    DrawButton(g, primary, "更新中" + Dots(), ButtonKind.PrimaryMuted, Theme.Brand1, Theme.Brand2, IconKind.None, false, false);
                }
                else
                {
                    DrawButton(g, primary, "全部更新", ButtonKind.Learn, Theme.Brand1, Theme.Brand2, IconKind.None, _hoverKey == "upd:all", _pressedKey == "upd:all");
                }
            }
        }

        private void DrawUpdateRow(Graphics g, RectangleF d, int i, SubjectRuntime rt)
        {
            SubjectDef def = rt.Def;
            Color c1 = Theme.Hex(def.Color1);
            Color c2 = Theme.Hex(def.Color2);
            RectangleF rr = UpdatesRowRect(d, i);
            Theme.FillRound(g, rr, 13, Theme.Hex("#F7FAF8"));
            Theme.DrawRound(g, rr, 13, Theme.Hex("#E8EFEA"), 1f);

            // 学科图标
            RectangleF icon = new RectangleF(rr.X + 8, rr.Y + 7, 30, 30);
            Theme.FillGradientRound(g, icon, 9, c1, c2, 55f);
            Theme.DrawText(g, def.ShortName, Theme.FPill, Color.White, icon, StringAlignment.Center, StringAlignment.Center);

            // 名称
            Theme.DrawText(g, def.Name, Theme.FUpdateName, Theme.Ink, new RectangleF(rr.X + 48, rr.Y, 46, rr.Height), StringAlignment.Near, StringAlignment.Center);

            // 版本迁移：当前 → 新版本（当前版本在打开弹窗时记录，避免更新完成后前后相同）
            string cur;
            if (!_updatesFrom.TryGetValue(def.Key, out cur) || string.IsNullOrEmpty(cur))
            {
                cur = rt.Installed && !string.IsNullOrEmpty(rt.InstalledVersion) ? rt.InstalledVersion : (rt.Source != null ? rt.Source.Version : "0.0.0");
            }
            string oldText = "v" + cur;
            float oldW = Theme.MeasureText(g, oldText, Theme.FUpdateVer);
            float vx = rr.X + 96;
            Theme.DrawText(g, oldText, Theme.FUpdateVer, Theme.Muted, new RectangleF(vx, rr.Y, oldW + 6, rr.Height), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "→", Theme.FUpdateVer, Theme.Light, new RectangleF(vx + oldW + 2, rr.Y, 18, rr.Height), StringAlignment.Near, StringAlignment.Center);
            string newText = "v" + rt.UpdateVersion;
            Theme.DrawText(g, newText, Theme.FBtn, Theme.Hex("#E08A1A"), new RectangleF(vx + oldW + 20, rr.Y, 100, rr.Height), StringAlignment.Near, StringAlignment.Center);

            // 右侧状态区
            float rx = rr.Right - 232;
            float rw = 220;
            if (rt.IsUpdating)
            {
                string stage = rt.UpdateStage ?? "";
                if (stage.Length > 22) stage = stage.Substring(0, 22) + "…";
                Theme.DrawText(g, stage, Theme.FUpdateVer, Theme.Ink2, new RectangleF(rx, rr.Y + 3, rw - 46, 18), StringAlignment.Near, StringAlignment.Center);
                Theme.DrawText(g, rt.UpdateProgress + "%", Theme.FUpdatePct, Shade(c1, 0.85f), new RectangleF(rr.Right - 54, rr.Y + 3, 42, 18), StringAlignment.Far, StringAlignment.Center);
                RectangleF barBg = new RectangleF(rx, rr.Y + 25, rw, 8);
                Theme.FillRound(g, barBg, 4, Theme.Hex("#E8EEE9"));
                float w = rw * Math.Min(100, Math.Max(0, rt.UpdateProgress)) / 100f;
                if (w > 0)
                {
                    if (w < 8) w = 8;
                    Theme.FillGradientRound(g, new RectangleF(barBg.X, barBg.Y, w, 8), 4, c1, c2, 0f);
                }
            }
            else if (rt.UpdateAvailable && rt.UpdatePhase == 4)
            {
                string err = string.IsNullOrEmpty(rt.UpdateError) ? "更新失败" : rt.UpdateError;
                if (err.Length > 18) err = err.Substring(0, 18) + "…";
                Theme.DrawText(g, err, Theme.FUpdateErr, Theme.Red, new RectangleF(rx, rr.Y + 4, rw - 80, 16), StringAlignment.Near, StringAlignment.Center);
                Theme.DrawText(g, "可点击重试", Theme.FUpdateErr, Theme.Light, new RectangleF(rx, rr.Y + 21, rw - 80, 16), StringAlignment.Near, StringAlignment.Center);
                string rk = "upd:row:" + i;
                DrawButton(g, UpdatesRowButtonRect(rr), "重试", ButtonKind.Primary, c1, c2, IconKind.None, _hoverKey == rk, _pressedKey == rk);
            }
            else if (rt.UpdateAvailable)
            {
                if (rt.UpdateSize > 0)
                {
                    Theme.DrawText(g, AppEnv.FormatBytes(rt.UpdateSize), Theme.FUpdateVer, Theme.Light, new RectangleF(rx, rr.Y + 8, 100, 18), StringAlignment.Near, StringAlignment.Center);
                }
                string rk = "upd:row:" + i;
                DrawButton(g, UpdatesRowButtonRect(rr), "更新", ButtonKind.Primary, c1, c2, IconKind.None, _hoverKey == rk, _pressedKey == rk);
            }
            else
            {
                // 已完成
                float cy = rr.Y + rr.Height / 2f;
                using (SolidBrush b = new SolidBrush(Theme.Hex("#22C55E"))) g.FillEllipse(b, rx, cy - 9, 18, 18);
                Theme.DrawCheck(g, new RectangleF(rx + 3, cy - 6, 12, 12), Color.White);
                string doneText = "已是最新 v" + (rt.InstalledVersion ?? rt.UpdateVersion ?? "");
                Theme.DrawText(g, doneText, Theme.FUpdateVer, Theme.Hex("#15803D"), new RectangleF(rx + 24, rr.Y, rw - 24, rr.Height), StringAlignment.Near, StringAlignment.Center);
            }
        }
    }
}
