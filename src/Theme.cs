using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace BainianLauncher
{
    /// <summary>配色、字体与 GDI+ 绘制辅助。</summary>
    public static class Theme
    {
        // 基础配色：奶油白背景 + 品牌绿 + 暖橙点缀
        public static readonly Color Bg = Hex("#F6F8F3");
        public static readonly Color Ink = Hex("#1E3A2F");
        public static readonly Color Ink2 = Hex("#38564A");
        public static readonly Color Muted = Hex("#75897F");
        public static readonly Color Light = Hex("#9BAD9F");
        public static readonly Color CardBg = Color.White;
        public static readonly Color Border = Hex("#E8EEE9");
        public static readonly Color Brand1 = Hex("#2E9C6A");
        public static readonly Color Brand2 = Hex("#63D29B");
        public static readonly Color BrandSoft = Hex("#E7F6EE");
        public static readonly Color Orange = Hex("#F08A24");
        public static readonly Color OrangeSoft = Hex("#FFF3DF");
        public static readonly Color Red = Hex("#E2574C");
        public static readonly Color RedSoft = Hex("#FFF1EF");
        public static readonly Color DisabledBg = Hex("#EEF2EF");
        public static readonly Color DisabledText = Hex("#A7B6AD");

        public const string Family = "Microsoft YaHei UI";
        public const string NumFamily = "Segoe UI";

        // 字体尺寸均为“逻辑像素”，随 Graphics.ScaleTransform 一起缩放
        public static readonly Font FLogo = F(28, FontStyle.Bold);
        public static readonly Font FTitle = F(26, FontStyle.Bold);
        public static readonly Font FSubTitle = F(12);
        public static readonly Font FCardName = F(18.5f, FontStyle.Bold);
        public static readonly Font FCardIcon = F(23, FontStyle.Bold);
        public static readonly Font FTagline = F(11.5f);
        public static readonly Font FMeta = F(10);
        public static readonly Font FBtn = F(13, FontStyle.Bold);
        public static readonly Font FPill = F(10.5f, FontStyle.Bold);
        public static readonly Font FStatVal = F(20, FontStyle.Bold, NumFamily);
        public static readonly Font FStatLabel = F(10);
        public static readonly Font FCountBig = F(28, FontStyle.Bold, NumFamily);
        public static readonly Font FCountLabel = F(10.5f);
        public static readonly Font FProgressLabel = F(10.5f);
        public static readonly Font FProgressPct = F(12, FontStyle.Bold, NumFamily);
        public static readonly Font FProgressSize = F(9.5f);
        public static readonly Font FToast = F(12, FontStyle.Bold);
        public static readonly Font FFooter = F(11);
        public static readonly Font FLink = F(11, FontStyle.Bold);
        public static readonly Font FSettingsTitle = F(18, FontStyle.Bold);
        public static readonly Font FSettingsSub = F(11);
        public static readonly Font FSettingsLabel = F(12, FontStyle.Bold);
        public static readonly Font FSettingsHint = F(10.5f);
        public static readonly Font FSettingsInput = F(12);
        public static readonly Font FDialogTitle = F(20, FontStyle.Bold);
        public static readonly Font FUpdateName = F(13.5f, FontStyle.Bold);
        public static readonly Font FUpdateVer = F(10.5f);
        public static readonly Font FUpdatePct = F(11.5f, FontStyle.Bold, NumFamily);
        public static readonly Font FUpdateErr = F(10f);

        public static Color Hex(string hex)
        {
            return ColorTranslator.FromHtml(hex);
        }

        public static Color A(Color c, int alpha)
        {
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            return Color.FromArgb(alpha, c.R, c.G, c.B);
        }

        private static Font F(float px)
        {
            return F(px, FontStyle.Regular);
        }

        private static Font F(float px, FontStyle style)
        {
            return new Font(Family, px, style, GraphicsUnit.Pixel);
        }

        private static Font F(float px, FontStyle style, string family)
        {
            return new Font(family, px, style, GraphicsUnit.Pixel);
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0.01f)
            {
                p.AddRectangle(r);
                return p;
            }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Brush b)
        {
            using (GraphicsPath p = RoundRect(r, radius)) g.FillPath(b, p);
        }

        public static void FillRound(Graphics g, RectangleF r, float radius, Color c)
        {
            using (SolidBrush b = new SolidBrush(c))
            using (GraphicsPath p = RoundRect(r, radius)) g.FillPath(b, p);
        }

        public static void DrawRound(Graphics g, RectangleF r, float radius, Color c, float width)
        {
            using (Pen pen = new Pen(c, width))
            using (GraphicsPath p = RoundRect(r, radius)) g.DrawPath(pen, p);
        }

        public static void FillGradientRound(Graphics g, RectangleF r, float radius, Color c1, Color c2, float angle)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (LinearGradientBrush b = new LinearGradientBrush(r, c1, c2, angle))
            using (GraphicsPath p = RoundRect(r, radius)) g.FillPath(b, p);
        }

        public static void FillGradientRound3(Graphics g, RectangleF r, float radius, Color c1, Color c2, Color c3, float angle)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (LinearGradientBrush b = new LinearGradientBrush(r, c1, c3, angle))
            {
                ColorBlend blend = new ColorBlend();
                blend.Colors = new Color[] { c1, c2, c3 };
                blend.Positions = new float[] { 0f, 0.5f, 1f };
                b.InterpolationColors = blend;
                using (GraphicsPath p = RoundRect(r, radius)) g.FillPath(b, p);
            }
        }

        /// <summary>多层半透明圆角矩形模拟柔和投影。</summary>
        public static void SoftShadow(Graphics g, RectangleF r, float radius, int offsetY, int alpha)
        {
            for (int i = 4; i >= 1; i--)
            {
                RectangleF rr = r;
                rr.Inflate(i * 1.6f, i * 1.6f);
                rr.Y += offsetY;
                FillRound(g, rr, radius + i * 1.2f, A(Color.FromArgb(20, 46, 78, 62), alpha / 4 + 2));
            }
        }

        /// <summary>中心亮、边缘透明的柔光斑。</summary>
        public static void Glow(Graphics g, float cx, float cy, float radius, Color color, int alpha)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(cx - radius, cy - radius, radius * 2f, radius * 2f);
                using (PathGradientBrush b = new PathGradientBrush(p))
                {
                    b.CenterColor = A(color, alpha);
                    b.SurroundColors = new Color[] { A(color, 0) };
                    g.FillPath(b, p);
                }
            }
        }

        public static void DrawText(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment hAlign, StringAlignment vAlign)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = hAlign;
                sf.LineAlignment = vAlign;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(text, font, b, rect, sf);
            }
        }

        public static void DrawTextWrap(Graphics g, string text, Font font, Color color, RectangleF rect, StringAlignment hAlign)
        {
            if (string.IsNullOrEmpty(text)) return;
            using (SolidBrush b = new SolidBrush(color))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = hAlign;
                sf.LineAlignment = StringAlignment.Near;
                sf.Trimming = StringTrimming.EllipsisWord;
                g.DrawString(text, font, b, rect, sf);
            }
        }

        public static float MeasureText(Graphics g, string text, Font font)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            using (StringFormat sf = new StringFormat())
            {
                sf.FormatFlags = StringFormatFlags.NoWrap;
                sf.Trimming = StringTrimming.EllipsisCharacter;
                return g.MeasureString(text, font, 4000, sf).Width;
            }
        }

        public static void ApplyQuality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        }

        /// <summary>四角星（可爱闪光装饰），r 为外半径。</summary>
        public static void DrawSparkle(Graphics g, float cx, float cy, float r, Color color)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                float inner = r * 0.28f;
                p.AddPolygon(new PointF[]
                {
                    new PointF(cx, cy - r), new PointF(cx + inner, cy - inner), new PointF(cx + r, cy),
                    new PointF(cx + inner, cy + inner), new PointF(cx, cy + r), new PointF(cx - inner, cy + inner),
                    new PointF(cx - r, cy), new PointF(cx - inner, cy - inner)
                });
                using (SolidBrush b = new SolidBrush(color)) g.FillPath(b, p);
            }
        }

        public static void DrawCheck(Graphics g, RectangleF r, Color color)
        {
            using (Pen pen = new Pen(color, 2.2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                float x = r.X, y = r.Y, w = r.Width, h = r.Height;
                g.DrawLines(pen, new PointF[]
                {
                    new PointF(x + w * 0.22f, y + h * 0.52f),
                    new PointF(x + w * 0.43f, y + h * 0.72f),
                    new PointF(x + w * 0.79f, y + h * 0.30f)
                });
            }
        }

        public static void DrawExclaim(Graphics g, RectangleF r, Color color)
        {
            using (Pen pen = new Pen(color, 2.2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = r.X + r.Width / 2f;
                g.DrawLine(pen, cx, r.Y + r.Height * 0.22f, cx, r.Y + r.Height * 0.58f);
                using (SolidBrush b = new SolidBrush(color)) g.FillEllipse(b, cx - 1.4f, r.Y + r.Height * 0.72f, 2.8f, 2.8f);
            }
        }

        public static void DrawPlay(Graphics g, RectangleF r, Color color)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddPolygon(new PointF[]
                {
                    new PointF(r.X + r.Width * 0.18f, r.Y + r.Height * 0.08f),
                    new PointF(r.X + r.Width * 0.94f, r.Y + r.Height * 0.5f),
                    new PointF(r.X + r.Width * 0.18f, r.Y + r.Height * 0.92f)
                });
                using (SolidBrush b = new SolidBrush(color)) g.FillPath(b, p);
            }
        }

        public static void DrawStopSquare(Graphics g, RectangleF r, Color color)
        {
            float s = r.Width * 0.62f;
            RectangleF rr = new RectangleF(r.X + (r.Width - s) / 2f, r.Y + (r.Height - s) / 2f, s, s);
            FillRound(g, rr, 2.2f, color);
        }

        public static void DrawDownload(Graphics g, RectangleF r, Color color)
        {
            using (Pen pen = new Pen(color, 2.2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                float cx = r.X + r.Width / 2f;
                float top = r.Y + r.Height * 0.10f;
                float bottom = r.Y + r.Height * 0.66f;
                g.DrawLine(pen, cx, top, cx, bottom);
                g.DrawLines(pen, new PointF[]
                {
                    new PointF(cx - r.Width * 0.24f, bottom - r.Height * 0.24f),
                    new PointF(cx, bottom),
                    new PointF(cx + r.Width * 0.24f, bottom - r.Height * 0.24f)
                });
                g.DrawLine(pen, r.X + r.Width * 0.14f, r.Y + r.Height * 0.90f, r.X + r.Width * 0.86f, r.Y + r.Height * 0.90f);
            }
        }

        public static void DrawFolder(Graphics g, RectangleF r, Color color)
        {
            using (SolidBrush b = new SolidBrush(color))
            using (GraphicsPath p = new GraphicsPath())
            {
                float x = r.X, y = r.Y, w = r.Width, h = r.Height;
                p.AddPolygon(new PointF[]
                {
                    new PointF(x + w * 0.06f, y + h * 0.26f),
                    new PointF(x + w * 0.40f, y + h * 0.26f),
                    new PointF(x + w * 0.50f, y + h * 0.40f),
                    new PointF(x + w * 0.94f, y + h * 0.40f),
                    new PointF(x + w * 0.94f, y + h * 0.84f),
                    new PointF(x + w * 0.06f, y + h * 0.84f)
                });
                g.FillPath(b, p);
            }
        }

        public static void DrawGear(Graphics g, RectangleF r, Color color)
        {
            float cx = r.X + r.Width / 2f;
            float cy = r.Y + r.Height / 2f;
            float outer = r.Width * 0.46f;
            using (SolidBrush b = new SolidBrush(color))
            {
                for (int i = 0; i < 6; i++)
                {
                    double a = Math.PI / 3.0 * i;
                    float x = cx + (float)Math.Cos(a) * outer * 0.8f;
                    float y = cy + (float)Math.Sin(a) * outer * 0.8f;
                    g.FillEllipse(b, x - outer * 0.26f, y - outer * 0.26f, outer * 0.52f, outer * 0.52f);
                }
                g.FillEllipse(b, cx - outer * 0.72f, cy - outer * 0.72f, outer * 1.44f, outer * 1.44f);
                using (SolidBrush hole = new SolidBrush(CardBg))
                {
                    g.FillEllipse(hole, cx - outer * 0.34f, cy - outer * 0.34f, outer * 0.68f, outer * 0.68f);
                }
            }
        }

        /// <summary>刷新/检查更新图标：环形箭头。</summary>
        public static void DrawRefresh(Graphics g, RectangleF r, Color color)
        {
            using (Pen pen = new Pen(color, 1.8f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float cx = r.X + r.Width / 2f;
                float cy = r.Y + r.Height / 2f;
                float rad = r.Width * 0.40f;
                g.DrawArc(pen, cx - rad, cy - rad, rad * 2f, rad * 2f, 40f, 285f);
                // 箭头
                double a = 40.0 * Math.PI / 180.0;
                float ax = cx + (float)Math.Cos(a) * rad;
                float ay = cy + (float)Math.Sin(a) * rad;
                using (SolidBrush b = new SolidBrush(color))
                {
                    PointF[] tri = new PointF[]
                    {
                        new PointF(ax + r.Width * 0.02f, ay - r.Height * 0.22f),
                        new PointF(ax + r.Width * 0.22f, ay + r.Height * 0.04f),
                        new PointF(ax - r.Width * 0.10f, ay + r.Height * 0.14f)
                    };
                    g.FillPolygon(b, tri);
                }
            }
        }

        public static void DrawSun(Graphics g, float cx, float cy, float r, Color color)
        {
            using (SolidBrush b = new SolidBrush(color))
            {
                g.FillEllipse(b, cx - r * 0.52f, cy - r * 0.52f, r * 1.04f, r * 1.04f);
            }
            using (Pen pen = new Pen(color, 2.2f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                for (int i = 0; i < 8; i++)
                {
                    double a = Math.PI / 4.0 * i;
                    float x1 = cx + (float)Math.Cos(a) * r * 0.82f;
                    float y1 = cy + (float)Math.Sin(a) * r * 0.82f;
                    float x2 = cx + (float)Math.Cos(a) * r * 1.12f;
                    float y2 = cy + (float)Math.Sin(a) * r * 1.12f;
                    g.DrawLine(pen, x1, y1, x2, y2);
                }
            }
        }
    }
}
