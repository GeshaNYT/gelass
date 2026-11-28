using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GlassFolders
{
    /// пункт меню
    class MenuEntry
    {
        public string Icon, Text;
        public Action Action;
        public bool Danger, Enabled = true, Separator;
    }

    static class Menus
    {
        public static GlassMenu Make(params MenuEntry[] items) { return new GlassMenu(items); }
        public static MenuEntry Item(string icon, string text, Action a, bool danger = false, bool enabled = true)
        {
            return new MenuEntry { Icon = icon, Text = text, Action = a, Danger = danger, Enabled = enabled };
        }
        public static MenuEntry Sep() { return new MenuEntry { Separator = true }; }

        // значки из системного шрифта Windows (Segoe Fluent Icons / Segoe MDL2 Assets)
        public const string IcOpen = "", IcRename = "", IcLocation = "", IcDesktop = "",
            IcRemove = "", IcAdd = "", IcDelete = "", IcNewFolder = "", IcFolder = "\uE8B7", IcFiles = "\uE8A5", IcCut = "\uE8C6", IcCopy = "\uE8C8", IcPaste = "\uE77F", IcSelectAll = "\uE8B3", IcHome = "", IcQuit = "";
    }

    /// контекстное меню в стиле Gelass: тёмное стекло, скругления, подсветка пунктов
    class GlassMenu : Form
    {
        readonly List<MenuEntry> items;
        readonly List<RectangleF> rects = new List<RectangleF>();
        readonly float k;
        readonly Font fText, fIcon;
        int hover = -1;
        bool done;
        public new event EventHandler Closed;

        static string iconFamily;
        static bool iconChecked;
        static string IconFamily
        {
            get
            {
                if (!iconChecked)
                {
                    iconChecked = true;
                    var names = new HashSet<string>(FontFamily.Families.Select(f => f.Name));
                    if (names.Contains("Segoe Fluent Icons")) iconFamily = "Segoe Fluent Icons";
                    else if (names.Contains("Segoe MDL2 Assets")) iconFamily = "Segoe MDL2 Assets";
                }
                return iconFamily;
            }
        }

        public GlassMenu(IEnumerable<MenuEntry> entries)
        {
            items = entries.Where(e => e != null).ToList();
            k = App.Dpi;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            fText = new Font("Segoe UI", 13.5f * k, GraphicsUnit.Pixel);
            fIcon = IconFamily != null ? new Font(IconFamily, 14f * k, GraphicsUnit.Pixel) : null;

            float pad = 6 * k, rowH = 36 * k, sepH = 11 * k, w = 0;
            using (var g = CreateGraphics())
                foreach (var it in items)
                    if (!it.Separator) w = Math.Max(w, g.MeasureString(it.Text, fText).Width);
            float width = Math.Max(210 * k, w + 48 * k + 26 * k);
            float y = pad;
            foreach (var it in items)
            {
                float h = it.Separator ? sepH : rowH;
                rects.Add(new RectangleF(pad, y, width - pad * 2, h));
                y += h;
            }
            ClientSize = new Size((int)Math.Ceiling(width), (int)Math.Ceiling(y + pad));
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;                     // тень
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW;
                return cp;
            }
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2; bool ok = false;
            try { ok = DwmSetWindowAttribute(Handle, 33, ref round, 4) == 0; } catch { }
            if (!ok) using (var p = Gfx.Round(new RectangleF(0, 0, Width, Height), 10 * k)) Region = new Region(p);
        }

        /// показать у курсора, не вылезая за край экрана
        public void Show(Point at)
        {
            var wa = Screen.FromPoint(at).WorkingArea;
            int x = at.X, y = at.Y;
            if (x + Width > wa.Right) x = Math.Max(wa.Left, at.X - Width);
            if (y + Height > wa.Bottom) y = Math.Max(wa.Top, at.Y - Height);
            Location = new Point(x, y);
            Show();
            try { Native.SetForegroundWindow(Handle); } catch { }
            Activate();
            // Windows не всегда отдаёт меню фокус (оно открыто с папки на рабочем столе, которая фокус не берёт),
            // и тогда клик мимо меню его не закрывал. Поэтому сами следим за нажатием кнопок мыши вне меню
            watch = new Timer { Interval = 25 };
            watch.Tick += (s, e) => WatchOutside();
            wasDown = AnyButtonDown();
            away = new DesktopLayer.ForeignWatch();
            watch.Start();
        }

        Timer watch;
        bool wasDown;
        DesktopLayer.ForeignWatch away;
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
        static bool AnyButtonDown()
        {
            return (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0 || (GetAsyncKeyState(0x04) & 0x8000) != 0;
        }
        void WatchOutside()
        {
            if (done || IsDisposed) return;
            bool down = AnyButtonDown();
            if (down && !wasDown && !Bounds.Contains(Cursor.Position)) { Finish(null); return; }
            if (away != null && away.SwitchedAway()) { Finish(null); return; }
            wasDown = down;
        }

        protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Finish(null); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { Finish(null); return; }
            if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Up)
            {
                int dir = e.KeyCode == Keys.Down ? 1 : -1, n = items.Count, i = hover;
                for (int t = 0; t < n; t++)
                {
                    i = ((i + dir) % n + n) % n;
                    if (!items[i].Separator && items[i].Enabled) { hover = i; break; }
                }
                Invalidate();
            }
            if (e.KeyCode == Keys.Enter && hover >= 0) Finish(items[hover]);
        }

        void Finish(MenuEntry chosen)
        {
            if (done) return;
            done = true;
            if (watch != null) { watch.Stop(); watch.Dispose(); watch = null; }
            Hide();
            BeginInvoke(new Action(() =>
            {
                // сначала меню полностью закрывается, потом выполняется действие —
                // иначе закрывающееся меню забирает фокус у только что открытой папки
                if (Closed != null) Closed(this, EventArgs.Empty);
                var act = chosen != null ? chosen.Action : null;
                Close();
                Dispose();
                if (act != null)
                {
                    try { act(); } catch (Exception ex) { Log.Error("Меню", ex); }
                }
            }));
        }

        int Hit(Point p)
        {
            for (int i = 0; i < rects.Count; i++)
                if (!items[i].Separator && items[i].Enabled && rects[i].Contains(p)) return i;
            return -1;
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h != hover) { hover = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { if (hover != -1) { hover = -1; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h >= 0) Finish(items[h]);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, Width, Height), Color.FromArgb(40, 42, 54), Color.FromArgb(30, 31, 41), 90f))
                g.FillRectangle(br, 0, 0, Width, Height);
            using (var pen = new Pen(Color.FromArgb(46, 255, 255, 255))) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            var sfMid = new StringFormat { LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
            var sfIcon = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            for (int i = 0; i < items.Count; i++)
            {
                var it = items[i]; var r = rects[i];
                if (it.Separator)
                {
                    using (var pen = new Pen(Color.FromArgb(30, 255, 255, 255))) g.DrawLine(pen, r.X + 10 * k, r.Y + r.Height / 2, r.Right - 10 * k, r.Y + r.Height / 2);
                    continue;
                }
                bool h = i == hover;
                if (h)
                {
                    if (it.Danger) Gfx.Fill(g, r, 8 * k, Color.FromArgb(220, 235, 64, 58));
                    else using (var p = Gfx.Round(r, 8 * k))
                        using (var br = new LinearGradientBrush(r, Color.FromArgb(40, 148, 255), Gfx.Accent, 90f)) g.FillPath(br, p);
                }
                Color fg = !it.Enabled ? Color.FromArgb(100, 255, 255, 255)
                         : h ? Color.White
                         : it.Danger ? Color.FromArgb(255, 112, 104) : Color.FromArgb(236, 239, 245);
                Color ic = !it.Enabled ? fg : h ? Color.White : it.Danger ? Color.FromArgb(255, 112, 104) : Color.FromArgb(150, 170, 200);
                if (fIcon != null && !string.IsNullOrEmpty(it.Icon))
                    using (var br = new SolidBrush(ic)) g.DrawString(it.Icon, fIcon, br, new RectangleF(r.X + 4 * k, r.Y, 32 * k, r.Height), sfIcon);
                using (var br = new SolidBrush(fg))
                    g.DrawString(it.Text, fText, br, new RectangleF(r.X + 40 * k, r.Y, r.Width - 46 * k, r.Height), sfMid);
            }
        }
    }
}
