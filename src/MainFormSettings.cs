using System;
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

        private static readonly RectangleF SettingsDlg = new RectangleF(250, 131, 620, 478);
        private static readonly RectangleF SettingsSourceInput = new RectangleF(278, 253, 472, 38);
        private static readonly RectangleF SettingsBrowse = new RectangleF(760, 253, 82, 38);
        private static readonly RectangleF SettingsHttpInput = new RectangleF(278, 337, 564, 38);
        private static readonly RectangleF SettingsToggle = new RectangleF(278, 428, 38, 22);
        private static readonly RectangleF SettingsToggleRow = new RectangleF(278, 422, 564, 34);
        private static readonly RectangleF SettingsSave = new RectangleF(700, 533, 142, 44);
        private static readonly RectangleF SettingsCancel = new RectangleF(596, 533, 92, 44);
        private static readonly RectangleF SettingsClose = new RectangleF(824, 147, 30, 30);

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
            _hoverKey = "";
            _pressedKey = "";
            Invalidate();
        }

        private string HitTestSettings(PointF pt)
        {
            if (SettingsClose.Contains(pt)) return "settings-close";
            if (SettingsSave.Contains(pt)) return "settings-save";
            if (SettingsCancel.Contains(pt)) return "settings-cancel";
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
            bool prevCheck = _core.Config.CheckUpdatesOnStartup;
            _core.SaveConfig(src, http, _settingsCheckUpdates);
            if (_settingsCheckUpdates && !prevCheck) _update.StartCheck(false);
            CloseSettingsModal();
            _core.AddToast("ok", "设置已保存，正在刷新安装源…");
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
            RectangleF hi = new RectangleF(d.X + 28, d.Y + 22, 40, 40);
            Theme.FillGradientRound(g, hi, 13, Theme.Brand1, Theme.Brand2, 45f);
            Theme.DrawGear(g, new RectangleF(hi.X + 10, hi.Y + 10, 20, 20), Color.White);
            Theme.DrawText(g, "安装源与更新设置", Theme.FSettingsTitle, Theme.Ink, new RectangleF(d.X + 80, d.Y + 18, 360, 30), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "一键安装会从安装源获取学科安装包，并在本机自动部署运行。", Theme.FSettingsSub, Theme.Muted, new RectangleF(d.X + 80, d.Y + 48, 460, 20), StringAlignment.Near, StringAlignment.Center);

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
            Theme.DrawText(g, "本地离线包目录", Theme.FSettingsLabel, Theme.Ink2, new RectangleF(d.X + 28, d.Y + 92, 300, 22), StringAlignment.Near, StringAlignment.Center);
            DrawInputBox(g, SettingsSourceInput);
            DrawButton(g, SettingsBrowse, "浏览…", ButtonKind.Outline, Theme.Brand1, Theme.Brand2, IconKind.None, _hoverKey == "settings-browse", _pressedKey == "settings-browse");

            // HTTP 安装源
            Theme.DrawText(g, "HTTP 安装源（可选）", Theme.FSettingsLabel, Theme.Ink2, new RectangleF(d.X + 28, d.Y + 176, 300, 22), StringAlignment.Near, StringAlignment.Center);
            DrawInputBox(g, SettingsHttpInput);
            Theme.DrawText(g, "支持局域网或互联网地址，例如 http://192.168.1.10:8799/ ；留空则仅使用本地离线包。", Theme.FSettingsHint, Theme.Muted, new RectangleF(d.X + 28, d.Y + 248, 564, 18), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "下载的安装包会进行 SHA256 完整性校验，校验失败将中止安装。", Theme.FSettingsHint, Theme.Light, new RectangleF(d.X + 28, d.Y + 268, 564, 18), StringAlignment.Near, StringAlignment.Center);

            // 启动时检查更新开关
            bool toggleHover = _hoverKey == "settings-toggle";
            RectangleF pill = SettingsToggle;
            Theme.FillRound(g, pill, 11, _settingsCheckUpdates ? Theme.Brand1 : Theme.Hex("#D5E0DA"));
            float knobX = _settingsCheckUpdates ? pill.X + pill.Width - 19 : pill.X + 3;
            using (SolidBrush kb = new SolidBrush(Color.White)) g.FillEllipse(kb, knobX, pill.Y + 3, 16, 16);
            Theme.DrawText(g, "启动时自动检查学科新版本", Theme.FSettingsLabel, toggleHover ? Theme.Brand1 : Theme.Ink2, new RectangleF(d.X + 86, d.Y + 294, 240, 26), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, "默认 GitHub Releases 源，发现新版会提示下载安装", Theme.FSettingsHint, Theme.Light, new RectangleF(d.X + 300, d.Y + 294, 300, 26), StringAlignment.Far, StringAlignment.Center);

            // 目录信息
            RectangleF ib = new RectangleF(d.X + 28, d.Y + 330, 564, 52);
            Theme.FillRound(g, ib, 12, Theme.Hex("#F5F9F6"));
            Theme.DrawRound(g, ib, 12, Theme.Hex("#E3EEE8"), 1f);
            Theme.DrawText(g, "学科安装目录：" + _core.InstallRoot, Theme.FSettingsHint, Theme.Ink2, new RectangleF(ib.X + 14, ib.Y + 6, ib.Width - 28, 19), StringAlignment.Near, StringAlignment.Center);
            Theme.DrawText(g, _core.SourceSummary, Theme.FSettingsHint, Theme.Light, new RectangleF(ib.X + 14, ib.Y + 26, ib.Width - 28, 19), StringAlignment.Near, StringAlignment.Center);

            // 底部按钮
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
