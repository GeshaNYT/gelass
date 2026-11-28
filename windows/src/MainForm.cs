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
    /// главное окно — целиком нарисовано вручную в том же стеклянном стиле, что и папки
    class MainForm : Form
    {
        // палитра (та же, что у раскрытой папки)
        static readonly Color BgTop = Color.FromArgb(27, 29, 39), BgBottom = Color.FromArgb(18, 19, 26);
        static readonly Color Txt = Color.FromArgb(242, 244, 248), Txt2 = Color.FromArgb(150, 156, 172), Txt3 = Color.FromArgb(112, 118, 134);
        static readonly Color CardFill = Color.FromArgb(14, 255, 255, 255), CardLine = Color.FromArgb(26, 255, 255, 255);
        static readonly Color Accent = Gfx.Accent, Accent2 = Color.FromArgb(64, 156, 255);

        readonly float k;          // масштаб под DPI
        readonly int W;
        int H;
        readonly Font fTitle, fHero, fSub, fBody, fBodyB, fSmall, fCaps, fBtn;

        // области элементов
        RectangleF rClose, rMin, rNew, rShow, rTrack, rToggleAuto, rToggleMenu, rUninstall, rDone;
        RectangleF[] rSeg = new RectangleF[3];
        RectangleF rCard1, rCard2, rCard3, rHeroTile;
        float yRowLang;
        readonly RectangleF[] rLang = new RectangleF[2];
        float yCaps1, yCaps2, yCaps3, yRowOpacity, yRowSize, yRowAuto, yRowMenu, yHint, yFooter;
        readonly List<float> helpY = new List<float>();
        string[] help;

        string hover, pressed;
        bool draggingSlider;
        float sliderT;            // 0 = плотнее, 1 = прозрачнее

        public MainForm()
        {
            k = App.Dpi;
            W = (int)(760 * k);
            Text = "Gelass";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = BgBottom;

            fTitle = new Font("Segoe UI", 12.5f * k, GraphicsUnit.Pixel);
            fHero = new Font("Segoe UI Semibold", 27f * k, GraphicsUnit.Pixel);
            fSub = new Font("Segoe UI", 13.5f * k, GraphicsUnit.Pixel);
            fBody = new Font("Segoe UI", 13.5f * k, GraphicsUnit.Pixel);
            fBodyB = new Font("Segoe UI Semibold", 13.5f * k, GraphicsUnit.Pixel);
            fSmall = new Font("Segoe UI", 11.5f * k, GraphicsUnit.Pixel);
            fCaps = new Font("Segoe UI Semibold", 11f * k, GraphicsUnit.Pixel);
            fBtn = new Font("Segoe UI Semibold", 13.5f * k, GraphicsUnit.Pixel);

            BuildTexts();
            sliderT = (235 - App.Data.Settings.Opacity) / 195f;
            DoLayout();
        }

        void BuildTexts()
        {
            help = new[]
            {
                L.S("Перетащите любой значок с рабочего стола на папку — он переедет внутрь.", "Drag anything from the desktop onto a folder to move it inside."),
                L.S("Нажмите на папку, чтобы открыть, и на её название — чтобы переименовать.", "Click a folder to open it, and click its name to rename it."),
                L.S("Перетащите программу из папки на рабочий стол — она вернётся на место.", "Drag a program out of a folder onto the desktop to move it back."),
                L.S("Папку можно двигать мышью, а правый клик открывает меню.", "Drag a folder to move it; right-click it for more options."),
            };
        }

        /// сменить язык прямо в этом окне — без пересоздания, чтобы окно и значок на панели задач не мигали
        public void Relocalize()
        {
            BuildTexts();
            SuspendLayout();
            DoLayout();
            ResumeLayout();
            // на Windows 10 скругление задано формой окна — обновляем под новую высоту
            if (Region != null) using (var p = Gfx.Round(new RectangleF(0, 0, W, H), 10 * k)) Region = new Region(p);
            Invalidate();
        }

        /// ставит окно ровно в центр экрана, на котором сейчас курсор
        public void CenterOnScreen()
        {
            var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(wa.Left + Math.Max(0, (wa.Width - Width) / 2), wa.Top + Math.Max(0, (wa.Height - Height) / 2));
        }

        /* ---------- окно без рамки: скругление, тень, перетаскивание ---------- */
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ClassStyle |= 0x20000; /* CS_DROPSHADOW */ return cp; }
        }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int round = 2;   // DWMWCP_ROUND (Windows 11)
            bool ok = false;
            try { ok = DwmSetWindowAttribute(Handle, 33, ref round, 4) == 0; } catch { }
            if (!ok) using (var p = Gfx.Round(new RectangleF(0, 0, W, H), 10 * k)) Region = new Region(p);
        }
        protected override void WndProc(ref Message m)
        {
            const int WM_NCHITTEST = 0x84, HTCAPTION = 2;
            if (m.Msg == WM_NCHITTEST)
            {
                base.WndProc(ref m);
                var pt = PointToClient(new Point((short)(m.LParam.ToInt64() & 0xFFFF), (short)((m.LParam.ToInt64() >> 16) & 0xFFFF)));
                if (pt.Y < 44 * k && !rClose.Contains(pt) && !rMin.Contains(pt)) m.Result = (IntPtr)HTCAPTION;
                return;
            }
            base.WndProc(ref m);
        }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Hide(); }
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            base.OnFormClosing(e);
        }

        /* ---------- раскладка ---------- */
        void DoLayout()
        {
            float pad = 22 * k, gapC = 20 * k;
            float lw = 340 * k, rw = W - pad * 2 - gapC - lw;
            float lx = pad, rx = pad + lw + gapC;
            rClose = new RectangleF(W - 46 * k, 0, 46 * k, 36 * k);
            rMin = new RectangleF(W - 92 * k, 0, 46 * k, 36 * k);

            // левая колонка: шапка, кнопки, внешний вид
            float y = 58 * k;
            rHeroTile = new RectangleF(lx, y, 68 * k, 68 * k);
            y += 68 * k + 22 * k;
            float bw = (lw - 10 * k) / 2;
            rNew = new RectangleF(lx, y, bw, 42 * k);
            rShow = new RectangleF(lx + bw + 10 * k, y, bw, 42 * k);
            y += 42 * k + 24 * k;

            yCaps1 = y; y += 22 * k;
            rCard1 = new RectangleF(lx, y, lw, 0);
            float iy = y + 16 * k;
            yRowOpacity = iy;
            rTrack = new RectangleF(lx + 18 * k, iy + 30 * k, lw - 36 * k, 22 * k);
            iy += 30 * k + 22 * k + 34 * k;
            yRowSize = iy;
            float segW = (lw - 36 * k) / 3;
            for (int i = 0; i < 3; i++) rSeg[i] = new RectangleF(lx + 18 * k + segW * i, iy + 28 * k, segW, 34 * k);
            iy += 28 * k + 34 * k + 18 * k;
            rCard1.Height = iy - rCard1.Y;
            float leftBottom = rCard1.Bottom;

            // правая колонка: система, как пользоваться
            y = 58 * k;
            yCaps2 = y; y += 22 * k;
            rCard2 = new RectangleF(rx, y, rw, 0);
            iy = y + 6 * k;
            yRowAuto = iy;
            rToggleAuto = new RectangleF(rx + rw - 18 * k - 44 * k, iy + 13 * k, 44 * k, 26 * k);
            iy += 52 * k;
            yRowMenu = iy;
            rToggleMenu = new RectangleF(rx + rw - 18 * k - 44 * k, iy + 13 * k, 44 * k, 26 * k);
            yHint = iy + 48 * k;
            float hintH;
            using (var g = CreateGraphics()) hintH = g.MeasureString(HintText, fSmall, (int)(rw - 36 * k - 60 * k)).Height;
            iy = yHint + hintH + 12 * k;
            // язык: RU | EN
            yRowLang = iy;
            float lw2 = 52 * k;
            rLang[1] = new RectangleF(rx + rw - 18 * k - lw2, iy + 11 * k, lw2, 30 * k);
            rLang[0] = new RectangleF(rLang[1].X - lw2, iy + 11 * k, lw2, 30 * k);
            iy += 52 * k;
            rCard2.Height = iy - rCard2.Y;
            y = rCard2.Bottom + 24 * k;

            yCaps3 = y; y += 22 * k;
            rCard3 = new RectangleF(rx, y, rw, 0);
            iy = y + 14 * k;
            helpY.Clear();
            using (var g = CreateGraphics())
                foreach (var h in help)
                {
                    helpY.Add(iy);
                    float th = g.MeasureString(h, fBody, (int)(rw - 36 * k - 34 * k)).Height;
                    iy += Math.Max(24 * k, th) + 10 * k;
                }
            rCard3.Height = iy + 4 * k - rCard3.Y;
            // выравниваем низ колонок
            float bottom = Math.Max(leftBottom, rCard3.Bottom);
            rCard1.Height += bottom - leftBottom;
            rCard3.Height += bottom - rCard3.Bottom;

            yFooter = bottom + 22 * k;
            rDone = new RectangleF(W - pad - 104 * k, yFooter, 104 * k, 38 * k);
            rUninstall = new RectangleF(rDone.X - 8 * k - 104 * k, yFooter, 104 * k, 38 * k);
            H = (int)(yFooter + 38 * k + 20 * k);
            ClientSize = new Size(W, H);
        }

        string HintText
        {
            get
            {
                return L.S("В Windows 11 пункт находится в «Показать дополнительные параметры» (или Shift + правый клик).",
                           "On Windows 11 it’s under ‘Show more options’ (or Shift + right-click).");
            }
        }

        /* ---------- отрисовка ---------- */
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var s = App.Data.Settings;
            float pad = 22 * k, cw = W - pad * 2;

            // фон: тёмное стекло с мягкими цветными пятнами
            using (var br = new LinearGradientBrush(new Rectangle(0, 0, W, H), BgTop, BgBottom, 90f)) g.FillRectangle(br, 0, 0, W, H);
            Glow(g, new RectangleF(-120 * k, -140 * k, 380 * k, 340 * k), Color.FromArgb(60, 10, 132, 255));
            Glow(g, new RectangleF(W - 200 * k, 10 * k, 330 * k, 300 * k), Color.FromArgb(38, 191, 90, 242));
            Glow(g, new RectangleF(-80 * k, H - 260 * k, 340 * k, 320 * k), Color.FromArgb(30, 48, 209, 180));
            using (var pen = new Pen(Color.FromArgb(40, 255, 255, 255))) g.DrawRectangle(pen, 0, 0, W - 1, H - 1);

            // заголовок окна
            try { using (var ic = new Icon(Icon, (int)(16 * k), (int)(16 * k))) g.DrawIcon(ic, new Rectangle((int)(16 * k), (int)(11 * k), (int)(16 * k), (int)(16 * k))); } catch { }
            Str(g, "Gelass", fTitle, Txt2, 40 * k, 9 * k);
            WinButton(g, rMin, "min");
            WinButton(g, rClose, "close");

            // шапка: стеклянная папка + название
            DrawHeroTile(g, rHeroTile);
            Str(g, "Gelass", fHero, Txt, rHeroTile.Right + 16 * k, rHeroTile.Y + 2 * k);
            Str(g, L.S("Стеклянные папки на рабочем столе", "Glass folders for your desktop"), fSub, Txt2, rHeroTile.Right + 18 * k, rHeroTile.Y + 42 * k);

            // главные кнопки
            Button(g, rNew, L.S("Создать папку", "New folder"), true, "new");
            Button(g, rShow, L.S("Показать рабочий стол", "Show desktop"), false, "show");

            // внешний вид
            Caps(g, L.S("ВНЕШНИЙ ВИД", "APPEARANCE"), yCaps1, rCard1.X);
            Card(g, rCard1);
            float x0 = rCard1.X + 18 * k;
            Str(g, L.S("Прозрачность стекла", "Glass transparency"), fBody, Txt, x0, yRowOpacity);
            string pct = (int)Math.Round(sliderT * 100) + "%";
            var pw = g.MeasureString(pct, fBody).Width;
            Str(g, pct, fBody, Txt2, rCard1.Right - 18 * k - pw, yRowOpacity);
            Slider(g);
            Str(g, L.S("Размер значков", "Icon size"), fBody, Txt, x0, yRowSize);
            Segmented(g, s.Size);

            // система
            Caps(g, L.S("СИСТЕМА", "SYSTEM"), yCaps2, rCard2.X);
            Card(g, rCard2);
            x0 = rCard2.X + 18 * k;
            Str(g, L.S("Запускать вместе с Windows", "Start with Windows"), fBody, Txt, x0, yRowAuto + 16 * k);
            Toggle(g, rToggleAuto, s.Autostart, "auto");
            using (var pen = new Pen(CardLine)) g.DrawLine(pen, x0, yRowMenu, rCard2.Right - 18 * k, yRowMenu);
            Str(g, L.S("Пункт «Создать папку Gelass» в меню", "‘New Gelass folder’ in the"), fBody, Txt, x0, yRowMenu + 8 * k);
            Str(g, L.S("рабочего стола", "desktop right-click menu"), fBody, Txt, x0, yRowMenu + 26 * k);
            Toggle(g, rToggleMenu, s.ContextMenu, "menu");
            using (var br = new SolidBrush(Txt3))
                g.DrawString(HintText, fSmall, br, new RectangleF(x0, yHint, rCard2.Width - 36 * k - 60 * k, 60 * k));
            using (var pen = new Pen(CardLine)) g.DrawLine(pen, x0, yRowLang, rCard2.Right - 18 * k, yRowLang);
            Str(g, L.S("Язык", "Language"), fBody, Txt, x0, yRowLang + 16 * k);
            LangSwitch(g);

            // как пользоваться
            Caps(g, L.S("КАК ПОЛЬЗОВАТЬСЯ", "HOW TO USE"), yCaps3, rCard3.X);
            Card(g, rCard3);
            x0 = rCard3.X + 18 * k;
            for (int i = 0; i < help.Length; i++)
            {
                var c = new RectangleF(x0, helpY[i] + 1 * k, 22 * k, 22 * k);
                using (var br = new SolidBrush(Color.FromArgb(46, 10, 132, 255))) g.FillEllipse(br, c);
                CenteredGlyph(g, (i + 1).ToString(), c, 12.5f * k, Accent2);
                using (var br = new SolidBrush(Color.FromArgb(215, 220, 230)))
                    g.DrawString(help[i], fBody, br, new RectangleF(x0 + 34 * k, helpY[i], rCard3.Width - 36 * k - 34 * k, 80 * k));
            }

            // низ
            Str(g, "Gelass " + Application.ProductVersion, fSmall, Txt3, pad, yFooter + 2 * k);
            Str(g, "© 2026 Geshan Corporation", fSmall, Txt3, pad, yFooter + 19 * k);
            Ghost(g, rUninstall, L.S("Удалить", "Uninstall"), "uninstall");
            Button(g, rDone, L.S("Готово", "Done"), true, "done");
        }

        void Glow(Graphics g, RectangleF r, Color c)
        {
            using (var p = new GraphicsPath())
            {
                p.AddEllipse(r);
                using (var br = new PathGradientBrush(p) { CenterColor = c, SurroundColors = new[] { Color.FromArgb(0, c) } })
                    g.FillPath(br, p);
            }
        }

        /// цифра ровно по центру кружка: считаем границы самого знака, без невидимых полей шрифта
        void CenteredGlyph(Graphics g, string t, RectangleF circle, float px, Color c)
        {
            using (var path = new GraphicsPath())
            using (var fam = new FontFamily("Segoe UI"))
            {
                path.AddString(t, fam, (int)FontStyle.Bold, px, PointF.Empty, StringFormat.GenericTypographic);
                var b = path.GetBounds();
                using (var mx = new Matrix())
                {
                    mx.Translate(circle.X + circle.Width / 2 - (b.X + b.Width / 2), circle.Y + circle.Height / 2 - (b.Y + b.Height / 2));
                    path.Transform(mx);
                }
                using (var br = new SolidBrush(c)) g.FillPath(br, path);
            }
        }

        void Str(Graphics g, string t, Font f, Color c, float x, float y)
        {
            using (var br = new SolidBrush(c)) g.DrawString(t, f, br, x, y);
        }

        void Caps(Graphics g, string t, float y, float x)
        {
            Str(g, t, fCaps, Txt3, x + 2 * k, y);
        }

        void Card(Graphics g, RectangleF r)
        {
            Gfx.Fill(g, r, 16 * k, CardFill);
            Gfx.Stroke(g, r, 16 * k, CardLine, 1f);
        }

        void DrawHeroTile(Graphics g, RectangleF tile)
        {
            float rad = tile.Width * 0.25f;
            int op = App.Data.Settings.Opacity;
            for (int i = 4; i >= 1; i--)
            {
                var sr = tile; sr.Inflate(i * k, i * k); sr.Offset(0, 2 * k);
                Gfx.Fill(g, sr, rad + i * k, Color.FromArgb(12, 0, 0, 0));
            }
            Gfx.Fill(g, tile, rad, Color.FromArgb(Math.Max(30, Math.Min(200, op * 2 / 3)) / 2, 235, 238, 245));
            using (var p = Gfx.Round(tile, rad))
            using (var br = new LinearGradientBrush(tile, Color.FromArgb(50, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillPath(br, p);
            Gfx.Stroke(g, tile, rad, Color.FromArgb(110, 255, 255, 255), 1.2f * k);
            Color[] cols = { Color.FromArgb(255, 94, 87), Color.FromArgb(255, 189, 46), Color.FromArgb(52, 199, 89), Color.FromArgb(10, 132, 255),
                             Color.FromArgb(191, 90, 242), Color.FromArgb(255, 55, 95), Color.FromArgb(100, 210, 255), Color.FromArgb(255, 159, 10), Color.FromArgb(48, 209, 88) };
            float padT = tile.Width * 0.15f, gap = tile.Width * 0.06f, cell = (tile.Width - padT * 2 - gap * 2) / 3;
            for (int i = 0; i < 9; i++)
            {
                var r = new RectangleF(tile.X + padT + (i % 3) * (cell + gap), tile.Y + padT + (i / 3) * (cell + gap), cell, cell);
                Gfx.Fill(g, r, cell * 0.26f, cols[i]);
            }
        }

        void Button(Graphics g, RectangleF r, string t, bool primary, string id)
        {
            bool h = hover == id, p = pressed == id;
            float rad = 12 * k;
            if (primary)
            {
                Color a = p ? Color.FromArgb(8, 110, 220) : (h ? Color.FromArgb(40, 148, 255) : Accent);
                Color b = p ? Color.FromArgb(8, 100, 205) : (h ? Color.FromArgb(24, 132, 245) : Color.FromArgb(6, 116, 232));
                using (var path = Gfx.Round(r, rad))
                using (var br = new LinearGradientBrush(r, a, b, 90f)) g.FillPath(br, path);
                Gfx.Stroke(g, r, rad, Color.FromArgb(60, 255, 255, 255), 1f);
            }
            else
            {
                Gfx.Fill(g, r, rad, Color.FromArgb(p ? 34 : (h ? 26 : 16), 255, 255, 255));
                Gfx.Stroke(g, r, rad, Color.FromArgb(34, 255, 255, 255), 1f);
            }
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            using (var br = new SolidBrush(Color.White)) g.DrawString(t, fBtn, br, r, sf);
        }

        void Ghost(Graphics g, RectangleF r, string t, string id)
        {
            if (hover == id) Gfx.Fill(g, r, 12 * k, Color.FromArgb(18, 255, 255, 255));
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var br = new SolidBrush(hover == id ? Color.FromArgb(255, 120, 110) : Txt2)) g.DrawString(t, fBody, br, r, sf);
        }

        void WinButton(Graphics g, RectangleF r, string id)
        {
            bool h = hover == id;
            if (h)
            {
                var c = id == "close" ? Color.FromArgb(232, 17, 35) : Color.FromArgb(22, 255, 255, 255);
                if (id == "close")
                    using (var p = new GraphicsPath())
                    {
                        // верхний правый угол окна скруглён — повторяем это скругление
                        float rr = 8 * k;
                        p.AddLine(r.X, r.Y, r.Right - rr, r.Y);
                        p.AddArc(r.Right - rr * 2, r.Y, rr * 2, rr * 2, 270, 90);
                        p.AddLine(r.Right, r.Y + rr, r.Right, r.Bottom);
                        p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
                        p.CloseFigure();
                        using (var br = new SolidBrush(c)) g.FillPath(br, p);
                    }
                else using (var br = new SolidBrush(c)) g.FillRectangle(br, r);
            }
            float cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, d = 5 * k;
            using (var pen = new Pen(h ? Color.White : Txt2, 1.1f * k))
            {
                if (id == "close") { g.DrawLine(pen, cx - d, cy - d, cx + d, cy + d); g.DrawLine(pen, cx + d, cy - d, cx - d, cy + d); }
                else g.DrawLine(pen, cx - d, cy, cx + d, cy);
            }
        }

        void Slider(Graphics g)
        {
            var r = rTrack;
            float cy = r.Y + r.Height / 2, th = 5 * k;
            var track = new RectangleF(r.X, cy - th / 2, r.Width, th);
            Gfx.Fill(g, track, th / 2, Color.FromArgb(34, 255, 255, 255));
            var fill = new RectangleF(r.X, cy - th / 2, r.Width * sliderT, th);
            if (fill.Width > 1)
                using (var p = Gfx.Round(fill, th / 2))
                using (var br = new LinearGradientBrush(new RectangleF(r.X - 1, fill.Y, r.Width + 2, th), Accent, Accent2, 0f)) g.FillPath(br, p);
            float kx = r.X + r.Width * sliderT, kr = (hover == "slider" || draggingSlider ? 10.5f : 9.5f) * k;
            using (var br = new SolidBrush(Color.FromArgb(60, 0, 0, 0))) g.FillEllipse(br, kx - kr, cy - kr + 1.5f * k, kr * 2, kr * 2);
            using (var br = new SolidBrush(Color.White)) g.FillEllipse(br, kx - kr, cy - kr, kr * 2, kr * 2);
            Str(g, L.S("плотнее", "more solid"), fSmall, Txt3, r.X, r.Bottom + 1 * k);
            string right = L.S("прозрачнее", "clearer");
            Str(g, right, fSmall, Txt3, r.Right - g.MeasureString(right, fSmall).Width, r.Bottom + 1 * k);
        }

        void Segmented(Graphics g, int sel)
        {
            var all = RectangleF.Union(rSeg[0], rSeg[2]);
            Gfx.Fill(g, all, 10 * k, Color.FromArgb(22, 0, 0, 0));
            Gfx.Fill(g, all, 10 * k, Color.FromArgb(12, 255, 255, 255));
            string[] names = { L.S("Мелкие", "Small"), L.S("Обычные", "Medium"), L.S("Крупные", "Large") };
            for (int i = 0; i < 3; i++)
            {
                var r = rSeg[i]; r.Inflate(-3 * k, -3 * k);
                if (i == sel)
                {
                    Gfx.Fill(g, r, 8 * k, Color.FromArgb(46, 255, 255, 255));
                    Gfx.Stroke(g, r, 8 * k, Color.FromArgb(40, 255, 255, 255), 1f);
                }
                else if (hover == "seg" + i) Gfx.Fill(g, r, 8 * k, Color.FromArgb(14, 255, 255, 255));
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using (var br = new SolidBrush(i == sel ? Txt : Txt2)) g.DrawString(names[i], i == sel ? fBodyB : fBody, br, r, sf);
            }
        }

        /// переключатель языка RU | EN — в том же стиле, что и выбор размера значков
        void LangSwitch(Graphics g)
        {
            var all = RectangleF.Union(rLang[0], rLang[1]);
            Gfx.Fill(g, all, 9 * k, Color.FromArgb(22, 0, 0, 0));
            Gfx.Fill(g, all, 9 * k, Color.FromArgb(12, 255, 255, 255));
            string[] names = { "RU", "EN" };
            int sel = L.Ru ? 0 : 1;
            for (int i = 0; i < 2; i++)
            {
                var r = rLang[i]; r.Inflate(-3 * k, -3 * k);
                if (i == sel)
                {
                    using (var p = Gfx.Round(r, 7 * k))
                    using (var br = new LinearGradientBrush(r, Accent2, Accent, 90f)) g.FillPath(br, p);
                }
                else if (hover == "lang" + i) Gfx.Fill(g, r, 7 * k, Color.FromArgb(18, 255, 255, 255));
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using (var br = new SolidBrush(i == sel ? Color.White : Txt2)) g.DrawString(names[i], fBodyB, br, r, sf);
            }
        }

        void Toggle(Graphics g, RectangleF r, bool on, string id)
        {
            float rad = r.Height / 2;
            if (on)
                using (var p = Gfx.Round(r, rad))
                using (var br = new LinearGradientBrush(r, Accent2, Accent, 90f)) g.FillPath(br, p);
            else
            {
                Gfx.Fill(g, r, rad, Color.FromArgb(hover == id ? 44 : 34, 255, 255, 255));
                Gfx.Stroke(g, r, rad, Color.FromArgb(30, 255, 255, 255), 1f);
            }
            float d = r.Height - 6 * k;
            float x = on ? r.Right - 3 * k - d : r.X + 3 * k;
            using (var br = new SolidBrush(Color.FromArgb(50, 0, 0, 0))) g.FillEllipse(br, x, r.Y + 3 * k + 1 * k, d, d);
            using (var br = new SolidBrush(Color.White)) g.FillEllipse(br, x, r.Y + 3 * k, d, d);
        }

        /* ---------- мышь ---------- */
        string HitTest(Point p)
        {
            if (rClose.Contains(p)) return "close";
            if (rMin.Contains(p)) return "min";
            if (rNew.Contains(p)) return "new";
            if (rShow.Contains(p)) return "show";
            var tr = rTrack; tr.Inflate(6 * k, 6 * k);
            if (tr.Contains(p)) return "slider";
            for (int i = 0; i < 3; i++) if (rSeg[i].Contains(p)) return "seg" + i;
            var ta = new RectangleF(rCard2.X, yRowAuto, rCard2.Width, 52 * k);
            if (ta.Contains(p)) return "auto";
            var tm = new RectangleF(rCard2.X, yRowMenu, rCard2.Width, 46 * k);
            if (tm.Contains(p)) return "menu";
            if (rLang[0].Contains(p)) return "lang0";
            if (rLang[1].Contains(p)) return "lang1";
            if (rUninstall.Contains(p)) return "uninstall";
            if (rDone.Contains(p)) return "done";
            return null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (draggingSlider) { SetSlider(e.X); return; }
            string h = HitTest(e.Location);
            Cursor = h != null && h != "close" && h != "min" ? Cursors.Hand : Cursors.Default;
            if (h != hover) { hover = h; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { if (!draggingSlider && hover != null) { hover = null; Invalidate(); } }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            pressed = HitTest(e.Location);
            if (pressed == "slider") { draggingSlider = true; Capture = true; SetSlider(e.X); }
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (draggingSlider)
            {
                draggingSlider = false; Capture = false; pressed = null;
                App.ApplyLook();
                Invalidate();
                return;
            }
            string up = HitTest(e.Location), was = pressed;
            pressed = null;
            Invalidate();
            if (up == null || up != was) return;
            var s = App.Data.Settings;
            switch (up)
            {
                case "close": Hide(); break;
                case "min": WindowState = FormWindowState.Minimized; break;
                case "new": NewFolder(); break;
                case "show": Hide(); Sys.ToggleDesktop(); break;
                case "seg0": case "seg1": case "seg2":
                    s.Size = up[3] - '0'; App.ApplyLook(); break;
                case "auto": s.Autostart = !s.Autostart; Sys.SetAutostart(s.Autostart); App.Save(); break;
                case "menu": s.ContextMenu = !s.ContextMenu; Sys.SetContextMenu(s.ContextMenu); App.Save(); break;
                case "lang0": if (!L.Ru) { App.SetLanguage("ru"); return; } break;
                case "lang1": if (L.Ru) { App.SetLanguage("en"); return; } break;
                case "uninstall": App.Uninstall(); break;
                case "done": Hide(); break;
            }
            Invalidate();
        }

        void SetSlider(int x)
        {
            sliderT = Math.Max(0, Math.Min(1, (x - rTrack.X) / rTrack.Width));
            App.Data.Settings.Opacity = (int)Math.Round(235 - sliderT * 195);
            Invalidate();
        }

        void NewFolder()
        {
            // окна не сворачиваем: новая папка сразу открывается поверх всего, с полем для названия
            Hide();
            App.CreateFolderAuto(true);
        }
    }
}
