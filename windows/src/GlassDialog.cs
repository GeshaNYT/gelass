using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GlassFolders
{
    /// вопрос или сообщение в стиле Gelass вместо серого окна Windows
    class GlassDialog : Form
    {
        readonly string title, text;
        readonly string[] buttons;
        readonly int primary, danger;
        readonly RectangleF[] rb;
        readonly float k;
        readonly Font fT, fB, fBtn;
        int hover = -1, down = -1;
        public int Result = -1;

        GlassDialog(string title, string text, string[] buttons, int primary, int danger)
        {
            this.title = title; this.text = text; this.buttons = buttons; this.primary = primary; this.danger = danger;
            k = App.Dpi;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            Text = "Gelass";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            fT = new Font("Segoe UI Semibold", 17f * k, GraphicsUnit.Pixel);
            fB = new Font("Segoe UI", 13.5f * k, GraphicsUnit.Pixel);
            fBtn = new Font("Segoe UI Semibold", 13.5f * k, GraphicsUnit.Pixel);

            float w = 420 * k, pad = 24 * k;
            float th, bh;
            using (var g = CreateGraphics())
            {
                th = g.MeasureString(title, fT, (int)(w - pad * 2)).Height;
                bh = string.IsNullOrEmpty(text) ? 0 : g.MeasureString(text, fB, (int)(w - pad * 2)).Height;
            }
            float y = pad + th + 10 * k + bh + 22 * k;
            rb = new RectangleF[buttons.Length];
            float x = w - pad;
            for (int i = buttons.Length - 1; i >= 0; i--)
            {
                float bw;
                using (var g = CreateGraphics()) bw = Math.Max(96 * k, g.MeasureString(buttons[i], fBtn).Width + 32 * k);
                x -= bw;
                rb[i] = new RectangleF(x, y, bw, 38 * k);
                x -= 8 * k;
            }
            ClientSize = new Size((int)w, (int)(y + 38 * k + pad));
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; return cp; }
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; bool ok = false;
            try { ok = DwmSetWindowAttribute(Handle, 33, ref round, 4) == 0; } catch { }
            if (!ok) using (var p = Gfx.Round(new RectangleF(0, 0, Width, Height), 10 * k)) Region = new Region(p);
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); try { Native.SetForegroundWindow(Handle); } catch { } Activate(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Result = -1; Close(); }
            else if (e.KeyCode == Keys.Enter) { Result = primary; Close(); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            float pad = 24 * k, w = Width;
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(30, 32, 43), Color.FromArgb(20, 21, 29), 90f))
                g.FillRectangle(br, 0, 0, Width, Height);
            using (var p = new GraphicsPath())
            {
                var r = new RectangleF(-100 * k, -120 * k, 320 * k, 260 * k);
                p.AddEllipse(r);
                using (var br = new PathGradientBrush(p) { CenterColor = Color.FromArgb(50, 10, 132, 255), SurroundColors = new[] { Color.FromArgb(0, 10, 132, 255) } })
                    g.FillPath(br, p);
            }
            using (var pen = new Pen(Color.FromArgb(44, 255, 255, 255))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            float th = g.MeasureString(title, fT, (int)(w - pad * 2)).Height;
            using (var br = new SolidBrush(Color.FromArgb(242, 244, 248))) g.DrawString(title, fT, br, new RectangleF(pad, pad, w - pad * 2, th + 4));
            if (!string.IsNullOrEmpty(text))
                using (var br = new SolidBrush(Color.FromArgb(160, 166, 182)))
                    g.DrawString(text, fB, br, new RectangleF(pad, pad + th + 10 * k, w - pad * 2, 400 * k));
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            for (int i = 0; i < buttons.Length; i++)
            {
                var r = rb[i]; float rad = 11 * k;
                bool h = hover == i, d = down == i;
                if (i == danger)
                    Gfx.Fill(g, r, rad, d ? Color.FromArgb(200, 40, 40) : (h ? Color.FromArgb(255, 80, 72) : Color.FromArgb(235, 64, 58)));
                else if (i == primary)
                    Gfx.Fill(g, r, rad, d ? Color.FromArgb(8, 110, 220) : (h ? Color.FromArgb(40, 148, 255) : Gfx.Accent));
                else
                {
                    Gfx.Fill(g, r, rad, Color.FromArgb(d ? 34 : (h ? 26 : 16), 255, 255, 255));
                    Gfx.Stroke(g, r, rad, Color.FromArgb(34, 255, 255, 255), 1f);
                }
                using (var br = new SolidBrush(Color.White)) g.DrawString(buttons[i], fBtn, br, r, sf);
            }
        }

        int Hit(Point p) { for (int i = 0; i < rb.Length; i++) if (rb[i].Contains(p)) return i; return -1; }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (h != hover) { hover = h; Invalidate(); }
        }
        protected override void OnMouseDown(MouseEventArgs e) { down = Hit(e.Location); Invalidate(); }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h >= 0 && h == down) { Result = h; Close(); }
            down = -1; Invalidate();
        }

        /// вопрос «да / нет»; true — пользователь согласился
        public static bool Confirm(string title, string text, string yes, bool dangerous)
        {
            using (var d = new GlassDialog(title, text, new[] { L.S("Отмена", "Cancel"), yes }, dangerous ? -1 : 1, dangerous ? 1 : -1))
            {
                d.ShowDialog();
                return d.Result == 1;
            }
        }
        public static void Info(string title, string text)
        {
            using (var d = new GlassDialog(title, text, new[] { "OK" }, 0, -1)) d.ShowDialog();
        }
    }
}
