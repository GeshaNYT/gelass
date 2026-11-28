using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace GlassFolders
{
    /* ---------- картинка перетаскиваемого значка из Проводника над нашими окнами ----------
       Без этого Windows прячет значок, когда курсор над папкой Gelass, и он «прыгает». */
    [ComImport, Guid("4657278B-411B-11D2-839A-00C04FD918D0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDropTargetHelper
    {
        void DragEnter(IntPtr hwndTarget, [MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject dataObject, ref Native.POINT pt, int effect);
        void DragLeave();
        void DragOver(ref Native.POINT pt, int effect);
        void Drop([MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject dataObject, ref Native.POINT pt, int effect);
        void Show([MarshalAs(UnmanagedType.Bool)] bool show);
    }
    [ComImport, Guid("4657278A-411B-11D2-839A-00C04FD918D0")]
    class DragDropHelperClass { }

    static class DropHelper
    {
        static IDropTargetHelper helper;
        static bool tried;
        static IDropTargetHelper H
        {
            get
            {
                if (!tried) { tried = true; try { helper = (IDropTargetHelper)new DragDropHelperClass(); } catch { helper = null; } }
                return helper;
            }
        }
        // свои перетаскивания рисуем сами (DragGhost), помощник нужен только для Проводника
        static bool Ours(DragEventArgs e) { try { return e.Data.GetDataPresent(App.Fmt); } catch { return false; } }

        public static void Enter(Control c, DragEventArgs e)
        {
            if (Ours(e) || H == null) return;
            try
            {
                var d = e.Data as ComTypes.IDataObject;
                if (d == null) return;
                var p = new Native.POINT(e.X, e.Y);
                H.DragEnter(c.Handle, d, ref p, (int)e.Effect);
            }
            catch { }
        }
        public static void Over(DragEventArgs e)
        {
            if (Ours(e) || H == null) return;
            try { var p = new Native.POINT(e.X, e.Y); H.DragOver(ref p, (int)e.Effect); } catch { }
        }
        public static void Leave()
        {
            if (H == null) return;
            try { H.DragLeave(); } catch { }
        }
        public static void Drop(DragEventArgs e)
        {
            if (Ours(e) || H == null) return;
            try
            {
                var d = e.Data as ComTypes.IDataObject;
                if (d == null) return;
                var p = new Native.POINT(e.X, e.Y);
                H.Drop(d, ref p, (int)e.Effect);
            }
            catch { }
        }
    }

    /// значок, который «поднимается» из папки и следует за курсором, как палец на телефоне
    class DragGhost : LayeredWindow
    {
        readonly int size;
        int ox, oy;

        public DragGhost(ItemData it)
        {
            float s = App.S;
            size = (int)(84 * s);
            using (var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (var g = Gfx.Prepare(bmp))
                {
                    float isz = 62 * s;
                    var r = new RectangleF((size - isz) / 2, (size - isz) / 2 - 2 * s, isz, isz);
                    for (int i = 5; i >= 1; i--)
                    {
                        var sr = r; sr.Inflate(i * 1.6f * s, i * 1.6f * s); sr.Offset(0, 4 * s);
                        Gfx.Fill(g, sr, isz * 0.26f + i * s, Color.FromArgb(9, 0, 0, 0));
                    }
                    Gfx.Fill(g, r, isz * 0.26f, Color.FromArgb(70, 245, 247, 252));
                    Gfx.Stroke(g, r, isz * 0.26f, Color.FromArgb(120, 255, 255, 255), 1.1f * s);
                    var ir = r; ir.Inflate(-isz * 0.12f, -isz * 0.12f);
                    Gfx.AppIcon(g, it, ir);
                }
                ox = size / 2; oy = size / 2;
                var c = Cursor.Position;
                Bounds = new Rectangle(c.X - ox, c.Y - oy, size, size);
                Show();
                Present(bmp, c.X - ox, c.Y - oy, 235);
            }
        }
        protected override bool NoActivate { get { return true; } }
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST; return cp; }
        }
        public void Follow()
        {
            if (IsDisposed) return;
            var c = Cursor.Position;
            Native.SetWindowPos(Handle, new IntPtr(-1) /* HWND_TOPMOST */, c.X - ox, c.Y - oy, 0, 0, Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }
    }
}
