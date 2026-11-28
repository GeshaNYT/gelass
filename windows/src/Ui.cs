using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace GlassFolders
{
    static class Gfx
    {
        public static readonly Color Accent = Color.FromArgb(10, 132, 255);

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, RectangleF r, float rad, Color c)
        {
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
        public static void Stroke(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }

        public static Graphics Prepare(Bitmap bmp)
        {
            var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.CompositingQuality = CompositingQuality.HighQuality;
            return g;
        }

        /// белый текст с тенью, как подписи на рабочем столе
        public static void Label(Graphics g, string s, Font f, RectangleF r, StringFormat sf, int alpha = 255)
        {
            using (var sh1 = new SolidBrush(Color.FromArgb(alpha * 150 / 255, 0, 0, 0)))
            using (var sh2 = new SolidBrush(Color.FromArgb(alpha * 70 / 255, 0, 0, 0)))
            using (var fg = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
            {
                var r1 = r; r1.Offset(0, 1.2f); g.DrawString(s, f, sh1, r1, sf);
                var r2 = r; r2.Offset(0.8f, 2f); g.DrawString(s, f, sh2, r2, sf);
                g.DrawString(s, f, fg, r, sf);
            }
        }

        public static StringFormat Center(bool wrap, bool ellipsis = true)
        {
            var sf = new StringFormat(wrap ? 0 : StringFormatFlags.NoWrap);
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Near;
            if (ellipsis) sf.Trimming = StringTrimming.EllipsisCharacter;
            return sf;
        }

        /// значок программы или цветная плитка с буквой, если значка нет
        public static void AppIcon(Graphics g, ItemData it, RectangleF r, int alpha = 255)
        {
            Bitmap ic = Icons.Get(it.Path, (int)Math.Round(Math.Max(r.Width, r.Height)));
            if (ic != null)
            {
                // значок почти нужного размера рисуем как есть, без растягивания — линии остаются чёткими
                if (ic.Width == ic.Height && ic.Width <= r.Width && ic.Width >= r.Width * 0.8f)
                    r = new RectangleF((float)Math.Round(r.X + (r.Width - ic.Width) / 2), (float)Math.Round(r.Y + (r.Height - ic.Height) / 2), ic.Width, ic.Height);
                // миниатюры фото бывают не квадратные — вписываем, сохраняя пропорции
                else if (ic.Width != ic.Height)
                {
                    float sc = Math.Min(r.Width / ic.Width, r.Height / ic.Height);
                    float w = ic.Width * sc, h2 = ic.Height * sc;
                    r = new RectangleF(r.X + (r.Width - w) / 2, r.Y + (r.Height - h2) / 2, w, h2);
                }
                if (alpha >= 255) g.DrawImage(ic, r);
                else
                {
                    var cm = new System.Drawing.Imaging.ColorMatrix(); cm.Matrix33 = alpha / 255f;
                    using (var ia = new System.Drawing.Imaging.ImageAttributes())
                    {
                        ia.SetColorMatrix(cm);
                        g.DrawImage(ic, Rectangle.Round(r), 0, 0, ic.Width, ic.Height, GraphicsUnit.Pixel, ia);
                    }
                }
                return;
            }
            int h = 0;
            foreach (char ch in it.Name ?? "?") h = (h * 31 + ch) % 360;
            Color c1 = Hsl(h, 0.72f, 0.58f, alpha), c2 = Hsl((h + 35) % 360, 0.68f, 0.44f, alpha);
            using (var p = Round(r, r.Width * 0.24f))
            using (var br = new LinearGradientBrush(r, c1, c2, 45f)) g.FillPath(br, p);
            string nm = (it.Name ?? "").Trim();
            string letter = nm.Length == 0 ? "?" : nm.Substring(0, 1).ToUpper();
            using (var f = new Font("Segoe UI Semibold", Math.Max(4f, r.Height * 0.44f), GraphicsUnit.Pixel))
            using (var br = new SolidBrush(Color.FromArgb(alpha, 255, 255, 255)))
            {
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(letter, f, br, r, sf);
            }
        }

        static Color Hsl(float h, float s, float l, int a)
        {
            float c = (1 - Math.Abs(2 * l - 1)) * s, x = c * (1 - Math.Abs(h / 60f % 2 - 1)), m = l - c / 2;
            float r = 0, g = 0, b = 0;
            if (h < 60) { r = c; g = x; } else if (h < 120) { r = x; g = c; } else if (h < 180) { g = c; b = x; }
            else if (h < 240) { g = x; b = c; } else if (h < 300) { r = x; b = c; } else { r = c; b = x; }
            return Color.FromArgb(a, (int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
        }
    }

    /// окно с попиксельной прозрачностью (рисуем сами в ARGB-картинку)
    class LayeredWindow : Form
    {
        public LayeredWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
        }
        protected virtual bool NoActivate { get { return false; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW;
                if (NoActivate) cp.ExStyle |= Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }
        protected override bool ShowWithoutActivation { get { return NoActivate; } }
        protected override void OnPaintBackground(PaintEventArgs e) { }
        protected override void OnPaint(PaintEventArgs e) { }

        public void Present(Bitmap bmp, int x, int y, byte alpha = 255)
        {
            if (IsDisposed) return;
            IntPtr screen = Native.GetDC(IntPtr.Zero);
            IntPtr mem = Native.CreateCompatibleDC(screen);
            IntPtr hbmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hbmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(mem, hbmp);
                var size = new Native.SIZE(bmp.Width, bmp.Height);
                var src = new Native.POINT(0, 0);
                var dst = new Native.POINT(x, y);
                var blend = new Native.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
                Native.UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, 2);
            }
            finally
            {
                Native.ReleaseDC(IntPtr.Zero, screen);
                if (hbmp != IntPtr.Zero) { Native.SelectObject(mem, old); Native.DeleteObject(hbmp); }
                Native.DeleteDC(mem);
            }
        }
    }

    /// поле ввода поверх стекла — для переименования
    class InlineEditor : Form
    {
        readonly TextBox box;
        readonly Action<string> done;
        bool finished;

        public InlineEditor(Rectangle screenRect, string text, float fontPx, Action<string> onDone)
        {
            done = onDone;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            BackColor = Color.FromArgb(44, 44, 52);
            Bounds = screenRect;
            box = new TextBox
            {
                BorderStyle = BorderStyle.None,
                BackColor = BackColor,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", fontPx, GraphicsUnit.Pixel),
                TextAlign = HorizontalAlignment.Center,
                Text = text,
                MaxLength = 60,
            };
            Controls.Add(box);
            box.Width = screenRect.Width - 16;
            box.Left = 8;
            box.Top = Math.Max(0, (screenRect.Height - box.PreferredHeight) / 2);
            box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Finish(true); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Finish(false); }
            };
            Deactivate += (s, e) => Finish(true);
            using (var p = Gfx.Round(new RectangleF(0, 0, screenRect.Width, screenRect.Height), 10))
                Region = new Region(p);
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Native.SetForegroundWindow(Handle);
            Activate();
            box.Focus();
            box.SelectAll();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Gfx.Stroke(e.Graphics, new RectangleF(1, 1, Width - 2.5f, Height - 2.5f), 9, Gfx.Accent, 2f);
        }
        void Finish(bool ok)
        {
            if (finished) return;
            finished = true;
            string t = box.Text.Trim();
            BeginInvoke(new Action(() => { Close(); done(ok ? t : null); }));
        }
    }

    /// затемнение экрана под открытой папкой
    class Backdrop : Form
    {
        public event Action Clicked;
        public Backdrop(Rectangle bounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Black;
            Opacity = 0;
            TopMost = true;
            Bounds = bounds;
            MouseDown += (s, e) => { if (Clicked != null) Clicked(); };
        }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE; return cp; }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        double level;
        /// во время перетаскивания: затемнение исчезает и не мешает бросить файл на рабочий стол
        public void PassThrough(bool on)
        {
            if (IsDisposed) return;
            Opacity = on ? 0.01 : level;
            int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
            ex = on ? (ex | Native.WS_EX_TRANSPARENT) : (ex & ~Native.WS_EX_TRANSPARENT);
            Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
        }

        public void FadeIn(double target)
        {
            level = target;
            var t = new Timer { Interval = 15 };
            int step = 0;
            t.Tick += (s, e) =>
            {
                step++;
                if (IsDisposed) { t.Dispose(); return; }
                Opacity = target * Math.Min(1.0, step / 10.0);
                if (step >= 10) t.Dispose();
            };
            t.Start();
        }
    }
}
