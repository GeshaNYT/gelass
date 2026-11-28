using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace GlassFolders
{
    /// держит папки на уровне рабочего стола: над значками, но под окнами программ
    static class DesktopLayer
    {
        public static bool ShowDesktopMode;
        static Native.WinEventDelegate hookCb;
        static IntPtr host;
        static Timer keeper;
        static readonly uint myPid = (uint)Process.GetCurrentProcess().Id;

        public static void Init()
        {
            hookCb = OnForeground;
            Native.SetWinEventHook(3, 3, IntPtr.Zero, hookCb, 0, 0, 0);   // EVENT_SYSTEM_FOREGROUND
            keeper = new Timer { Interval = 3000 };
            keeper.Tick += (s, e) =>
            {
                foreach (var w in App.Widgets.Values.ToList())
                    if (!w.IsDisposed && !w.Visible) { try { w.Show(); w.Render(); } catch { } }
                // заново проверяем, показан ли рабочий стол: Windows не всегда сообщает о новых окнах
                // (например, «Ножницы» по Print Screen), и папки не должны остаться поверх них
                IntPtr fg = Native.GetForegroundWindow();
                if (!IsMine(fg)) Recheck();
                else if (!ShowDesktopMode) LowerAll();
            };
            keeper.Start();
        }

        /// окно, в котором живут значки рабочего стола (Progman или WorkerW)
        public static IntPtr Host()
        {
            if (host != IntPtr.Zero && Native.IsWindow(host) && Native.FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                return host;
            host = IntPtr.Zero;
            Native.EnumWindows((h, l) =>
            {
                // только настоящий рабочий стол: такой же элемент есть в окнах «Открыть/Сохранить» других программ
                string cls = Native.ClassOf(h);
                if ((cls == "Progman" || cls == "WorkerW") && Native.FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) { host = h; return false; }
                return true;
            }, IntPtr.Zero);
            return host;
        }

        /// после какого окна поставить наше, чтобы оказаться прямо над рабочим столом
        public static IntPtr InsertAfter(IntPtr self)
        {
            IntPtr h = Host();
            // рабочий стол не найден (Проводник перезапускается) — уровень не трогаем,
            // иначе папки уйдут в самый низ, под рабочий стол, и станут невидимыми
            if (h == IntPtr.Zero) return self;
            IntPtr prev = Native.GetWindow(h, Native.GW_HWNDPREV);
            int guard = 0;
            while (prev == self && guard++ < 50) prev = Native.GetWindow(prev, Native.GW_HWNDPREV);
            return prev == IntPtr.Zero ? Native.HWND_TOP : prev;
        }

        /// в режиме «показать рабочий стол»: прямо над верхним окном рабочего стола, но под любыми окнами,
        /// которые открылись поверх него (снимок экрана, уведомления, новые программы)
        public static IntPtr RaiseAfter(IntPtr self)
        {
            IntPtr prev = IntPtr.Zero, w = Native.GetTopWindow(IntPtr.Zero);
            int guard = 0;
            while (w != IntPtr.Zero && guard++ < 800)
            {
                if (w != self && !IsMine(w))
                {
                    if (Native.IsWindowVisible(w) && IsDesktopClass(w))
                    {
                        if (prev == IntPtr.Zero) return Native.HWND_TOP;
                        // окно «поверх всех» (панель задач) — встаём в начало обычных окон, но не делаемся «поверх всех»
                        if ((Native.GetWindowLong(prev, Native.GWL_EXSTYLE) & Native.WS_EX_TOPMOST) != 0) return Native.HWND_TOP;
                        return prev;
                    }
                    prev = w;
                }
                w = Native.GetWindow(w, Native.GW_HWNDNEXT);
            }
            return Native.HWND_TOP;
        }

        public static bool IsMine(IntPtr h) { uint pid; Native.GetWindowThreadProcessId(h, out pid); return pid == myPid; }

        static bool IsDesktopClass(IntPtr h)
        {
            string c = Native.ClassOf(h);
            return c == "WorkerW" || c == "Progman";
        }

        /// рабочий стол действительно показан (Win+D), а не просто получил фокус
        static bool DesktopIsShown(IntPtr fg)
        {
            if (!IsDesktopClass(fg)) return false;
            IntPtr w = Native.GetTopWindow(IntPtr.Zero);
            int guard = 0;
            while (w != IntPtr.Zero && guard++ < 600)
            {
                if (Native.IsWindowVisible(w) && !Native.IsIconic(w) && !IsMine(w))
                {
                    int ex = Native.GetWindowLong(w, Native.GWL_EXSTYLE);
                    int cloaked = 0;
                    try { Native.DwmGetWindowAttribute(w, 14, out cloaked, 4); } catch { }
                    Native.RECT r;
                    Native.GetWindowRect(w, out r);
                    bool sized = r.right - r.left > 1 && r.bottom - r.top > 1;
                    if ((ex & Native.WS_EX_TOPMOST) == 0 && (ex & Native.WS_EX_TOOLWINDOW) == 0 && cloaked == 0 && sized)
                        return IsDesktopClass(w);
                }
                w = Native.GetWindow(w, Native.GW_HWNDNEXT);
            }
            return false;
        }

        static void OnForeground(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            try
            {
                if (IsMine(hwnd)) return;
                bool shown = DesktopIsShown(hwnd);
                if (shown == ShowDesktopMode) return;
                ShowDesktopMode = shown;
                if (shown) RaiseAll(); else LowerAll();
            }
            catch { }
        }

        /// перепроверить сразу (после Win+D из нашей кнопки), не дожидаясь сигнала от Windows
        public static void Recheck()
        {
            try
            {
                bool shown = DesktopIsShown(Native.GetForegroundWindow());
                ShowDesktopMode = shown;
                if (shown) RaiseAll(); else LowerAll();
            }
            catch { }
        }

        /// следит, не переключился ли пользователь на чужое окно (снимок экрана, другая программа, Alt+Tab).
        /// Окно, которое было активным в момент открытия, не считается — иначе панель закрылась бы сразу,
        /// если Windows не отдала ей фокус
        public class ForeignWatch
        {
            IntPtr baseline;
            readonly DateTime started = DateTime.Now;
            readonly HashSet<IntPtr> before = new HashSet<IntPtr>();
            public ForeignWatch()
            {
                try { baseline = Native.GetForegroundWindow(); foreach (var h in FullScreenOverlays()) before.Add(h); } catch { }
            }
            public bool SwitchedAway()
            {
                try
                {
                    // поверх экрана появилось новое окно во весь экран «поверх всех» (затемнение снимка экрана) —
                    // оно может и не забирать фокус, поэтому проверяем отдельно
                    foreach (var h in FullScreenOverlays()) if (!before.Contains(h)) return true;
                    IntPtr fg = Native.GetForegroundWindow();
                    if (fg == IntPtr.Zero || IsMine(fg) || IsDesktopClass(fg)) return false;
                    // первые полсекунды Windows ещё раздаёт фокус (закрылось меню, открылась папка) — это не уход
                    if ((DateTime.Now - started).TotalMilliseconds < 600) { baseline = fg; return false; }
                    return fg != baseline;
                }
                catch { return false; }
            }

            /// видимые чужие окна «поверх всех», закрывающие почти весь экран
            static List<IntPtr> FullScreenOverlays()
            {
                var list = new List<IntPtr>();
                IntPtr w = Native.GetTopWindow(IntPtr.Zero);
                int guard = 0;
                while (w != IntPtr.Zero && guard++ < 800)
                {
                    int ex = Native.GetWindowLong(w, Native.GWL_EXSTYLE);
                    if ((ex & Native.WS_EX_TOPMOST) == 0) break;          // окна «поверх всех» идут первыми
                    if (Native.IsWindowVisible(w) && !IsMine(w) && !IsDesktopClass(w))
                    {
                        int cloaked = 0;
                        try { Native.DwmGetWindowAttribute(w, 14, out cloaked, 4); } catch { }
                        Native.RECT r;
                        if (cloaked == 0 && Native.GetWindowRect(w, out r))
                        {
                            var rc = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
                            var scr = Screen.FromRectangle(rc).Bounds;
                            if (rc.Width >= scr.Width * 0.9 && rc.Height >= scr.Height * 0.9) list.Add(w);
                        }
                    }
                    w = Native.GetWindow(w, Native.GW_HWNDNEXT);
                }
                return list;
            }
        }

        public static void RaiseAll() { foreach (var w in App.Widgets.Values.ToList()) w.Raise(); }
        public static void LowerAll() { foreach (var w in App.Widgets.Values.ToList()) w.Lower(); }
    }

    /// значок папки на рабочем столе
    class FolderWidget : LayeredWindow
    {
        public readonly FolderData Folder;
        bool hover, dropHover, pressed, moving;
        Point pressCursor, pressPos;

        public FolderWidget(FolderData f)
        {
            Folder = f;
            AllowDrop = true;
        }
        protected override bool NoActivate { get { return true; } }

        public static int W { get { return (int)(98 * App.S); } }
        public static int H { get { return (int)(106 * App.S); } }

        static readonly int WM_TASKBARCREATED = SafeRegister();
        static int SafeRegister() { try { return Native.RegisterWindowMessage("TaskbarCreated"); } catch { return -1; } }
        static Timer explorerTimer;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_TASKBARCREATED && WM_TASKBARCREATED > 0)
            {
                // Проводник перезапустился — заново ставим папки на рабочий стол (один раз, а не от каждой папки)
                if (explorerTimer == null)
                {
                    explorerTimer = new Timer { Interval = 1500 };
                    explorerTimer.Tick += (s, e) => { explorerTimer.Dispose(); explorerTimer = null; App.RefreshDesktop(false); };
                    explorerTimer.Start();
                }
            }
            if (m.Msg == Native.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Native.MA_NOACTIVATE; return; }
            if (m.Msg == Native.WM_WINDOWPOSCHANGING)
            {
                var wp = (Native.WINDOWPOS)Marshal.PtrToStructure(m.LParam, typeof(Native.WINDOWPOS));
                if ((wp.flags & Native.SWP_NOZORDER) == 0)
                {
                    wp.hwndInsertAfter = DesktopLayer.ShowDesktopMode ? DesktopLayer.RaiseAfter(m.HWnd) : DesktopLayer.InsertAfter(m.HWnd);
                    if (wp.hwndInsertAfter == m.HWnd) wp.flags |= Native.SWP_NOZORDER;
                    Marshal.StructureToPtr(wp, m.LParam, false);
                }
            }
            base.WndProc(ref m);
        }

        public void Raise()
        {
            if (!IsHandleCreated) return;
            IntPtr after = DesktopLayer.RaiseAfter(Handle);
            Native.SetWindowPos(Handle, after, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
        public void Lower()
        {
            if (!IsHandleCreated) return;
            IntPtr after = DesktopLayer.InsertAfter(Handle);
            if (after == Handle) return;          // рабочий стол не найден или папка уже на месте
            Native.SetWindowPos(Handle, after, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        public void ShowOnDesktop()
        {
            Bounds = new Rectangle(Folder.X, Folder.Y, W, H);
            Show();
            Render();
            if (DesktopLayer.ShowDesktopMode) Raise(); else Lower();
        }

        public Rectangle TileScreenRect
        {
            get
            {
                float s = App.S;
                return new Rectangle(Folder.X + (int)((W - 62 * s) / 2), Folder.Y + (int)(6 * s), (int)(62 * s), (int)(62 * s));
            }
        }

        public void Render()
        {
            if (IsDisposed) return;
            float s = App.S;
            int w = W, h = H;
            using (var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Gfx.Prepare(bmp))
                {
                    g.Clear(Color.FromArgb(1, 0, 0, 0));    // чтобы ловить мышь по всей площади
                    if (hover || pressed)
                    {
                        var hr = new RectangleF(3 * s, 1 * s, w - 6 * s, h - 3 * s);
                        Gfx.Fill(g, hr, 10 * s, Color.FromArgb(pressed ? 60 : 38, 255, 255, 255));
                        Gfx.Stroke(g, hr, 10 * s, Color.FromArgb(70, 255, 255, 255), 1f);
                    }
                    float ts = 62 * s;
                    if (dropHover) ts *= 1.1f;
                    var tile = new RectangleF((w - ts) / 2, 6 * s + (62 * s - ts) / 2, ts, ts);
                    DrawTile(g, tile, s);
                    if (dropHover) Gfx.Stroke(g, tile, ts * 0.25f, Gfx.Accent, 2.5f * s);

                    using (var f = new Font("Segoe UI", 12.2f * s, GraphicsUnit.Pixel))
                    using (var sf = Gfx.Center(true))
                        Gfx.Label(g, Folder.Name, f, new RectangleF(2 * s, 72 * s, w - 4 * s, h - 73 * s), sf);
                }
                Present(bmp, Folder.X, Folder.Y);
            }
        }

        void DrawTile(Graphics g, RectangleF tile, float s)
        {
            int op = App.Data.Settings.Opacity;
            float rad = tile.Width * 0.25f;
            // мягкая тень, чтобы папка читалась и на светлых обоях
            for (int i = 3; i >= 1; i--)
            {
                var sr = tile; sr.Inflate(i * s, i * s); sr.Offset(0, 1.5f * s);
                Gfx.Fill(g, sr, rad + i * s, Color.FromArgb(10, 0, 0, 0));
            }
            int tileA = Math.Max(30, Math.Min(200, op * 2 / 3));
            Gfx.Fill(g, tile, rad, Color.FromArgb(tileA, 235, 238, 245));
            using (var p = Gfx.Round(tile, rad))
            using (var br = new System.Drawing.Drawing2D.LinearGradientBrush(tile, Color.FromArgb(55, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillPath(br, p);
            Gfx.Stroke(g, tile, rad, Color.FromArgb(120, 255, 255, 255), 1.1f * s);

            float pad = tile.Width * 0.15f, gap = tile.Width * 0.06f;
            float cell = (tile.Width - pad * 2 - gap * 2) / 3;
            int n = Math.Min(9, Folder.Items.Count);
            for (int i = 0; i < n; i++)
            {
                int r = i / 3, c = i % 3;
                var ir = new RectangleF(tile.X + pad + c * (cell + gap), tile.Y + pad + r * (cell + gap), cell, cell);
                Gfx.AppIcon(g, Folder.Items[i], ir);
            }
        }

        /* ---------- мышь: клик открывает, перетаскивание двигает ---------- */
        protected override void OnMouseEnter(EventArgs e) { hover = true; Render(); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; if (!moving) { pressed = false; } Render(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            pressed = true; moving = false;
            pressCursor = Cursor.Position;
            pressPos = new Point(Folder.X, Folder.Y);
            Capture = true;
            Render();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!pressed) return;
            var c = Cursor.Position;
            if (!moving && (Math.Abs(c.X - pressCursor.X) > 5 || Math.Abs(c.Y - pressCursor.Y) > 5)) moving = true;
            if (moving)
            {
                Folder.X = pressPos.X + c.X - pressCursor.X;
                Folder.Y = pressPos.Y + c.Y - pressCursor.Y;
                Native.SetWindowPos(Handle, IntPtr.Zero, Folder.X, Folder.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
            }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { ShowMenu(); return; }
            if (e.Button != MouseButtons.Left || !pressed) return;
            Capture = false;
            pressed = false;
            if (moving)
            {
                moving = false;
                App.ClampOnScreen(Folder);
                Native.SetWindowPos(Handle, IntPtr.Zero, Folder.X, Folder.Y, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                App.Save();
                Render();
            }
            else
            {
                Render();
                App.OpenFolder(Folder);
            }
        }

        void ShowMenu()
        {
            var m = Menus.Make(
                Menus.Item(Menus.IcOpen, L.S("Открыть", "Open"), () => App.OpenFolder(Folder)),
                Menus.Item(Menus.IcRename, L.S("Переименовать", "Rename"), () => App.OpenFolder(Folder, true)),
                Menus.Item(Menus.IcFiles, L.S("Добавить файлы и программы…", "Add files and programs…"), () => App.AddProgramsDialog(Folder)),
                Menus.Item(Menus.IcFolder, L.S("Добавить папки…", "Add folders…"), () => App.AddFolderDialog(Folder)),
                Menus.Sep(),
                Menus.Item(Menus.IcDelete, L.S("Удалить папку", "Delete folder"), () => App.DeleteFolder(Folder), true),
                Menus.Sep(),
                Menus.Item(Menus.IcNewFolder, L.S("Новая папка", "New folder"), () => App.CreateFolderAuto(true)),
                Menus.Item(Menus.IcHome, L.S("Открыть Gelass", "Open Gelass"), App.ShowMain));
            m.Show(Cursor.Position);
        }

        /* ---------- бросили ярлыки на папку ---------- */
        protected override void OnDragEnter(DragEventArgs e) { UpdateDrop(e); DropHelper.Enter(this, e); }
        protected override void OnDragOver(DragEventArgs e) { UpdateDrop(e); DropHelper.Over(e); }
        protected override void OnDragLeave(EventArgs e) { DropHelper.Leave(); dropHover = false; Render(); }
        void UpdateDrop(DragEventArgs e)
        {
            e.Effect = App.DropEffectFor(e, Folder);
            bool on = e.Effect != DragDropEffects.None;
            if (on != dropHover) { dropHover = on; Render(); }
        }
        protected override void OnDragDrop(DragEventArgs e)
        {
            DropHelper.Drop(e);
            dropHover = false;
            App.HandleDrop(e, Folder, -1);
            Render();
        }
    }
}
