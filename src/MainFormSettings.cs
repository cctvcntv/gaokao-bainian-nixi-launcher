using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace BainianLauncher
{
    public partial class MainForm
    {
        private bool _settingsOpen;
        private bool _settingsCheckUpdates = true;
        private TextBox _tbSource;
        private TextBox _tbHttp;
        private readonly Dictionary<string, TextBox> _tbPorts = new Dictionary<string, TextBox>(StringComparer.OrdinalIgnoreCase);

        private static readonly RectangleF SettingsDlg = new RectangleF(250, 58, 620, 614);
        private static readonly RectangleF SettingsSourceInput = new RectangleF(278, 164, 472, 38);
        private static readonly RectangleF SettingsBrowse = new RectangleF(760, 164, 82, 38);
        private static readonly RectangleF SettingsHttpInput = new RectangleF(278, 240, 564, 38);
        private static readonly RectangleF SettingsToggle = new RectangleF(278, 324, 38, 22);
        private static readonly RectangleF SettingsToggleRow = new RectangleF(278, 318, 564, 34);
        private static readonly RectangleF SettingsPortsReset = new RectangleF(278, 596, 142, 44);
        private static readonly RectangleF SettingsSave = new RectangleF(700, 596, 142, 44);
        private static readonly RectangleF SettingsCancel = new RectangleF(596, 596, 92, 44);
        private static readonly RectangleF SettingsClose = new RectangleF(824, 74, 30, 30);

        private static RectangleF SettingsPortInputRect(int index)
        {
            int col = index % 4;
            int row = index / 4;
            return new RectangleF(278f + col * 144f, 408f + row * 60f, 132f, 34f);
        }

        private void CreateSettingsControls()
        {
            _tbSource = new TextBox();
            _tbSource.BorderStyle = BorderStyle.None;
            _tbSource.BackColor = Theme.Hex("#F7FAF8");
            _tbSource.ForeColor = Theme.Ink;
            _tbSource.Visible = false;
            _tbSource.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveSettings(); }
            };
            Controls.Add(_tbSource);

            _tbHttp = new TextBox();
            _tbHttp.BorderStyle = BorderStyle.None;
            _tbHttp.BackColor = Theme.Hex("#F7FAF8");
            _tbHttp.ForeColor = Theme.Ink;
            _tbHttp.Visible = false;
            _tbHttp.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveSettings(); }
            };
            Controls.Add(_tbHttp);

            _tbPorts.Clear();
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                TextBox tb = new TextBox();
                tb.BorderStyle = BorderStyle.None;
                tb.BackColor = Theme.Hex("#F7FAF8");
                tb.ForeColor = Theme.Ink;
                tb.MaxLength = 5;
                tb.TextAlign = HorizontalAlignment.Center;
                tb.Visible = false;
                tb.KeyPress += delegate(object s, KeyPressEventArgs e)
                {
                    if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
                };
                tb.KeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveSettings(); }
                };
                Controls.Add(tb);
                _tbPorts[rt.Def.Key] = tb;
            }
        }

        private void PositionTextBox(TextBox tb, RectangleF inputRect)
        {
            float dpiY = 96f;
            using (Graphics g = CreateGraphics()) dpiY = g.DpiY;
            float px = 13f * _s;
            tb.Font = new Font(Theme.Family, px * 72f / dpiY, FontStyle.Regular, GraphicsUnit.Point);
            int h = tb.PreferredHeight;
            int x = (int)Math.Round((inputRect.X + 12f) * _s);
            int w = (int)Math.Round((inputRect.Width - 24f) * _s);
            int y = (int)Math.Round((inputRect.Y + inputRect.Height / 2f) * _s - h / 2f);
            tb.Bounds = new Rectangle(x, y, w, h);
        }

        private void OpenSettingsModal()
        {
            if (_updatesOpen) CloseUpdatesModal();
            _settingsOpen = true;
            _settingsCheckUpdates = _core.Config.CheckUpdatesOnStartup;
            _tbSource.Text = string.IsNullOrWhiteSpace(_core.Config.SourceDir) ? _core.LocalSourceDir : _core.Config.SourceDir;
            _tbHttp.Text = _core.Config.HttpSource ?? "";
            PositionTextBox(_tbSource, SettingsSourceInput);
            PositionTextBox(_tbHttp, SettingsHttpInput);
            _tbSource.Visible = true;
            _tbHttp.Visible = true;
            _tbSource.BringToFront();
            _tbHttp.BringToFront();
            for (int i = 0; i < _core.Subjects.Count; i++)
            {
                SubjectRuntime rt = _core.Subjects[i];
                TextBox tb;
                if (!_tbPorts.TryGetValue(rt.Def.Key, out tb)) continue;
                tb.Text = _core.GetPreferredPort(rt.Def).ToString();
                PositionTextBox(tb, SettingsPortInputRect(i));
                tb.Visible = true;
                tb.BringToFront();
            }
            _hoverKey = "";
            _hoverIdx = -1;
            Cursor = Cursors.Default;
            _tbSource.Focus();
            Invalidate();
        }

        private void CloseSettingsModal()
        {
            _settingsOpen = false;
            if (_tbSource != null) _tbSource.Visible = false;
            if (_tbHttp != null) _tbHttp.Visible = false;
            foreach (TextBox tb in _tbPorts.Values) tb.Visible = false;
            _hoverKey = "";
            _pressedKey = "";
            Invalidate();
        }

        private string HitTestSettings(PointF pt)
        {
            if (SettingsClose.Contains(pt)) return "settings-close";
            if (SettingsSave.Contains(pt)) return "settings-save";
            if (SettingsCancel.Contains(pt)) return "settings-cancel";
            if (SettingsPortsReset.Contains(pt)) return "settings-ports-reset";
            if (SettingsBrowse.Contains(pt)) return "settings-browse";
            if (SettingsToggleRow.Contains(pt)) return "settings-toggle";
            if (!SettingsDlg.Contains(pt)) return "modal-dim";
            return "";
        }

        private void BrowseSourceDir()
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择本地离线包目录（包含 manifest.json 与各学科 zip 安装包）";
                dlg.ShowNewFolderButton = false;
                string cur = (_tbSource.Text ?? "").Trim();
                if (cur.Length > 0 && Directory.Exists(cur)) dlg.SelectedPath = cur;
                else if (Directory.Exists(AppEnv.DefaultSourceDir)) dlg.SelectedPath = AppEnv.DefaultSourceDir;
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _tbSource.Text = dlg.SelectedPath;
                    Invalidate();
                }
            }
        }

        private void ResetPortsToDefault()
        {
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                TextBox tb;
                if (!_tbPorts.TryGetValue(rt.Def.Key, out tb)) continue;
                tb.Text = (rt.Def.Ports != null && rt.Def.Ports.Length > 0 ? rt.Def.Ports[0] : 8787).ToString();
            }
            _core.AddToast("ok", "已恢复各学科默认端口，点击「保存设置」后生效");
        }

        private void SaveSettings()
        {
            string src = (_tbSource.Text ?? "").Trim();
            string http = (_tbHttp.Text ?? "").Trim();
            if (src.Length > 0)
            {
                src = AppEnv.ExpandPath(src);
                if (!Directory.Exists(src))
                {
                    _core.AddToast("warn", "本地离线包目录不存在，请重新选择");
                    return;
                }
            }
            if (http.Length > 0)
            {
                string norm = LauncherCore.NormalizeHttpBase(http);
                Uri uri;
                if (!Uri.TryCreate(norm, UriKind.Absolute, out uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                {
                    _core.AddToast("warn", "HTTP 安装源地址格式不正确");
                    return;
                }
            }

            Dictionary<string, int> newPorts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, int> overrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, string> used = new Dictionary<int, string>();
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                TextBox tb;
                if (!_tbPorts.TryGetValue(rt.Def.Key, out tb)) continue;
                string raw = (tb.Text ?? "").Trim();
                int p;
                if (!int.TryParse(raw, out p) || !LauncherCore.IsValidPort(p))
                {
                    _core.AddToast("warn", "「" + rt.Def.Name + "」端口需为 1024–65535 之间的整数");
                    tb.Focus();
                    tb.SelectAll();
                    return;
                }
                string otherName;
                if (used.TryGetValue(p, out otherName))
                {
                    _core.AddToast("warn", "端口 " + p + " 重复：「" + otherName + "」与「" + rt.Def.Name + "」不能使用同一端口");
                    tb.Focus();
                    tb.SelectAll();
                    return;
                }
                used[p] = rt.Def.Name;
                newPorts[rt.Def.Key] = p;
                int defPort = rt.Def.Ports != null && rt.Def.Ports.Length > 0 ? rt.Def.Ports[0] : 8787;
                if (p != defPort) overrides[rt.Def.Key] = p;
            }
            bool restartNeeded = false;
            foreach (SubjectRuntime rt in _core.Subjects)
            {
                int p;
                if (!newPorts.TryGetValue(rt.Def.Key, out p)) continue;
                int prev = _core.GetPreferredPort(rt.Def);
                if (p == prev) continue;
                if (rt.Status == SubjectStatus.Running && rt.ActivePort == p) continue;
                if (!LauncherCore.PortFree(p))
                {
                    _core.AddToast("warn", "端口 " + p + " 已被占用，请为「" + rt.Def.Name + "」更换端口");
                    TextBox tb;
                    if (_tbPorts.TryGetValue(rt.Def.Key, out tb)) { tb.Focus(); tb.SelectAll(); }
                    return;
                }
                if (rt.Status == SubjectStatus.Running) restartNeeded = true;
            }

            // 若填写的正是启动器默认离线源目录，则存为空串，保留“随启动器目录移动”的默认语义
            try
            {
                string defSrc = Path.GetFullPath(AppEnv.DefaultSourceDir).TrimEnd('\\');
                if (src.Length > 0 && string.Equals(Path.GetFullPath(src).TrimEnd('\\'), defSrc, StringComparison.OrdinalIgnoreCase)) src = "";
            }
            catch { }

            bool prevCheck = _core.Config.CheckUpdatesOnStartup;
            _core.SaveConfig(src, http, _settingsCheckUpdates, overrides);
            if (_settingsCheckUpdates && !prevCheck)
            {
                _update.StartCheck(false);
                _update.StartLauncherStartupCheck();
            }
            CloseSettingsModal();
            if (restartNeeded) _core.AddToast("ok", "设置已保存；端口变更需重启对应学科后生效");
            else _core.AddToast("ok", "设置已保存，正在刷新安装源…");
        }

        private void DrawSettings(Graphics g)
        {
            using (SolidBrush dim = new SolidBrush(Theme.A(Theme.Hex("#153127"), 118)))
            {
                g.FillRectangle(dim, 0, 0, LW, LH);
            }
            RectangleF d = SettingsDlg;
            Theme.SoftShadow(g, d, 26, 10, 110);
            Theme.FillRound(g, d, 26, Color.White);

            // 头部图标
            RectangleF hi = new RectangleF(d.X + 28, d.Y + 20, 40, 40);
            Theme.FillGradientRound(g, hi, 13, Theme.Brand1, Theme.Brand2, 45f);
            Theme.DrawGear(g, new RectangleF(hi.X + 10, hi.Y + 10, 20, 20), Color.White);
            Theme.DrawText(g, "安装源、端口与更新设置", Theme.FSettingsTitle, Theme.Ink, new RectangleF(d.X + 80, d.Y + 16, 400, 30), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "一键安装会从安装源获取学科安装包，并在本机自动部署运行。", Theme.FSettingsSub, Theme.Muted, new RectangleF(d.X + 80, d.Y + 46, 460, 20), StringAlignment.Near, StringAlignment.Center);

            // 关闭按钮
            bool closeHover = _hoverKey == "settings-close";
            if (closeHover) Theme.FillRound(g, SettingsClose, 15, Theme.Hex("#FFE4E0"));
            using (Pen pen = new Pen(closeHover ? Theme.Red : Theme.Hex("#8A9C93"), 1.9f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = SettingsClose.X + 15, cy = SettingsClose.Y + 15;
                g.DrawLine(pen, cx - 5, cy - 5, cx + 5, cy + 5);
                g.DrawLine(pen, cx + 5, cy - 5, cx - 5, cy + 5);
            }

            // 本地离线包目录
            Theme.DrawText(g, "本地离线包目录", Theme.FSettingsLabel, Theme.Ink2, new RectangleF(d.X + 28, d.Y + 82, 300, 22), StringAlignment.Near, StringAlignment.Center);
            DrawInputBox(g, SettingsSourceInput);
            DrawButton(g, SettingsBrowse, "浏览…", ButtonKind.Outline, Theme.Brand1, Theme.Brand2, IconKind.None, _hoverKey == "settings-browse", _pressedKey == "settings-browse");

            // HTTP 安装源
            Theme.DrawText(g, "HTTP 安装源（可选）", Theme.FSettingsLabel, Theme.Ink2, new RectangleF(d.X + 28, d.Y + 158, 300, 22), StringAlignment.Near, StringAlignment.Center);
            DrawInputBox(g, SettingsHttpInput);
            Theme.DrawText(g, "支持局域网或互联网地址，例如 http://192.168.1.10:8799/ ；留空则仅使用本地离线包。", Theme.FSettingsHint, Theme.Muted, new RectangleF(d.X + 28, d.Y + 226, 564, 18), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "下载的安装包会进行 SHA256 完整性校验，校验失败将中止安装。", Theme.FSettingsHint, Theme.Light, new RectangleF(d.X + 28, d.Y + 246, 564, 18), StringAlignment.Near, StringAlignment.Center);

            // 启动时检查更新开关
            bool toggleHover = _hoverKey == "settings-toggle";
            RectangleF pill = SettingsToggle;
            Theme.FillRound(g, pill, 11, _settingsCheckUpdates ? Theme.Brand1 : Theme.Hex("#D5E0DA"));
            float knobX = _settingsCheckUpdates ? pill.X + pill.Width - 19 : pill.X + 3;
            using (SolidBrush kb = new SolidBrush(Color.White)) g.FillEllipse(kb, knobX, pill.Y + 3, 16, 16);
            Theme.DrawText(g, "启动时自动检查学科新版本", Theme.FSettingsLabel, toggleHover ? Theme.Brand1 : Theme.Ink2, new RectangleF(d.X + 86, d.Y + 264, 240, 26), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "默认码云 Releases 源，发现新版会提示下载安装", Theme.FSettingsHint, Theme.Light, new RectangleF(d.X + 300, d.Y + 264, 300, 26), StringAlignment.Far, StringAlignment.Center);

            // 学科端口设置
            Theme.DrawText(g, "学科端口设置", Theme.FSettingsLabel, Theme.Ink2, new RectangleF(d.X + 28, d.Y + 304, 200, 22), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "范围 1024–65535，不可重复；修改后重启对应学科生效", Theme.FSettingsHint, Theme.Muted, new RectangleF(d.X + 190, d.Y + 304, 402, 22), StringAlignment.Far, StringAlignment.Center);
            for (int i = 0; i < _core.Subjects.Count; i++)
            {
                SubjectRuntime rt = _core.Subjects[i];
                RectangleF ir = SettingsPortInputRect(i);
                Theme.DrawText(g, rt.Def.Name + " 端口", Theme.FSettingsHint, Theme.Ink2, new RectangleF(ir.X, ir.Y - 17, ir.Width, 15), StringAlignment.Near, StringAlignment.Center);
                DrawInputBox(g, ir);
            }

            // 目录信息
            RectangleF ib = new RectangleF(d.X + 28, d.Y + 458, 564, 52);
            Theme.FillRound(g, ib, 12, Theme.Hex("#F5F9F6"));
            Theme.DrawRound(g, ib, 12, Theme.Hex("#E3EEE8"), 1f);
            Theme.DrawText(g, "学科安装目录：" + _core.InstallRoot, Theme.FSettingsHint, Theme.Ink2, new RectangleF(ib.X + 14, ib.Y + 6, ib.Width - 28, 19), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, _core.SourceSummary, Theme.FSettingsHint, Theme.Light, new RectangleF(ib.X + 14, ib.Y + 26, ib.Width - 28, 19), StringAlignment.Near, StringAlignment.Center);

            // 底部按钮
            DrawButton(g, SettingsPortsReset, "恢复默认端口", ButtonKind.Outline, Theme.Brand1, Theme.Brand2, IconKind.None, _hoverKey == "settings-ports-reset", _pressedKey == "settings-ports-reset");
            DrawButton(g, SettingsCancel, "取消", ButtonKind.Neutral, Theme.Ink2, Theme.Ink2, IconKind.None, _hoverKey == "settings-cancel", _pressedKey == "settings-cancel");
            DrawButton(g, SettingsSave, "保存设置", ButtonKind.Learn, Theme.Brand1, Theme.Brand2, IconKind.None, _hoverKey == "settings-save", _pressedKey == "settings-save");
        }

        private void DrawInputBox(Graphics g, RectangleF r)
        {
            Theme.FillRound(g, r, 11, Theme.Hex("#F7FAF8"));
            Theme.DrawRound(g, r, 11, Theme.Hex("#DCE7E1"), 1.2f);
        }
    }
}
