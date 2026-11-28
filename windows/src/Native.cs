using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace GlassFolders
{
    static class Native
    {
        public const int WS_EX_TRANSPARENT = 0x20, WS_EX_LAYERED = 0x80000, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOPMOST = 0x8;
        public const int GWL_EXSTYLE = -20;
        public const int WM_WINDOWPOSCHANGING = 0x46, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3, WM_COPYDATA = 0x4A;
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1), HWND_TOP = IntPtr.Zero, HWND_MESSAGE = new IntPtr(-3);
        public const uint SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOZORDER = 4, SWP_NOACTIVATE = 0x10;
        public const uint GW_HWNDNEXT = 2, GW_HWNDPREV = 3;

        [StructLayout(LayoutKind.Sequential)]
        public struct WINDOWPOS { public IntPtr hwnd, hwndInsertAfter; public int x, y, cx, cy; public uint flags; }
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int x, y; public POINT(int x, int y) { this.x = x; this.y = y; } }
        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int cx, cy; public SIZE(int a, int b) { cx = a; cy = b; } }
        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
        [StructLayout(LayoutKind.Sequential)]
        public struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int left, top, right, bottom; }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
        [DllImport("user32.dll")] public static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr hDC);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr hObject);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int X, int Y, int cx, int cy, uint uFlags);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", EntryPoint = "SetForegroundWindow")] static extern bool SetForegroundWindowRaw(IntPtr h);
        [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")] static extern bool BringWindowToTop(IntPtr h);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

        /// надёжно отдать окну фокус клавиатуры: Windows иногда не разрешает это фоновой программе,
        /// и тогда текст выделен, но нажатия клавиш до окна не доходят
        public static bool SetForegroundWindow(IntPtr h)
        {
            try
            {
                IntPtr fg = GetForegroundWindow();
                if (fg == h) return true;
                uint pid;
                uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out pid);
                uint me = GetCurrentThreadId();
                bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
                try
                {
                    BringWindowToTop(h);
                    SetForegroundWindowRaw(h);
                }
                finally { if (attached) AttachThreadInput(me, fgThread, false); }
                if (GetForegroundWindow() != h)
                {
                    // запасной способ: короткое нажатие Alt снимает запрет Windows на смену активного окна
                    keybd_event(0x12, 0, 0, UIntPtr.Zero);
                    keybd_event(0x12, 0, 2, UIntPtr.Zero);
                    SetForegroundWindowRaw(h);
                }
                return GetForegroundWindow() == h;
            }
            catch { return false; }
        }
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] public static extern IntPtr GetTopWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int idx, int val);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
        public delegate bool EnumWindowsProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr l);
        public delegate void WinEventDelegate(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr hmod, WinEventDelegate cb, uint pid, uint tid, uint flags);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool DeleteFile(string path);

        /* ---------- длинные пути: Windows по умолчанию ограничивает путь 260 символами ---------- */
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint GetFileAttributesW(string path);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileExW(string from, string to, uint flags);
        const uint INVALID_ATTR = 0xFFFFFFFF, ATTR_DIRECTORY = 0x10, MOVEFILE_COPY_ALLOWED = 0x2;

        /// путь в виде, который Windows принимает без ограничения длины
        public static string LongPath(string p)
        {
            if (string.IsNullOrEmpty(p) || p.StartsWith(@"\\?\")) return p;
            if (p.StartsWith(@"\\")) return @"\\?\UNC\" + p.Substring(2);
            return @"\\?\" + p;
        }
        /// 0 — нет такого, 1 — файл, 2 — папка (работает и с очень длинными путями)
        public static int PathKind(string p)
        {
            try
            {
                uint a = GetFileAttributesW(LongPath(p));
                if (a == INVALID_ATTR) return 0;
                return (a & ATTR_DIRECTORY) != 0 ? 2 : 1;
            }
            catch (DllNotFoundException) { return System.IO.Directory.Exists(p) ? 2 : System.IO.File.Exists(p) ? 1 : 0; }
            catch (EntryPointNotFoundException) { return System.IO.Directory.Exists(p) ? 2 : System.IO.File.Exists(p) ? 1 : 0; }
        }
        /// перенос файла или папки; возвращает код ошибки Windows (0 — успех)
        public static int Move(string from, string to, bool dir)
        {
            try
            {
                if (MoveFileExW(LongPath(from), LongPath(to), dir ? 0 : MOVEFILE_COPY_ALLOWED)) return 0;
                return Marshal.GetLastWin32Error();
            }
            catch (DllNotFoundException) { return ManagedMove(from, to, dir); }
            catch (EntryPointNotFoundException) { return ManagedMove(from, to, dir); }
        }
        static int ManagedMove(string from, string to, bool dir)
        {
            try { if (dir) System.IO.Directory.Move(from, to); else System.IO.File.Move(from, to); return 0; }
            catch (UnauthorizedAccessException) { return 5; }
            catch (System.IO.IOException) { return 32; }
            catch { return 1; }
        }

        public static string ClassOf(IntPtr h)
        {
            var sb = new StringBuilder(256);
            GetClassName(h, sb, sb.Capacity);
            return sb.ToString();
        }

        /* ---------- значки оболочки ---------- */
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon; public int iIcon; public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }
        public const uint SHGFI_ICON = 0x100, SHGFI_DISPLAYNAME = 0x200, SHGFI_SYSICONINDEX = 0x4000, SHGFI_LARGEICON = 0, SHGFI_ADDOVERLAYS = 0x20, SHGFI_OVERLAYINDEX = 0x40;
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SHGetFileInfo(string path, uint attr, ref SHFILEINFO psfi, uint cb, uint flags);

        [ComImport, Guid("46EB5926-582E-4017-9FDF-E8998DAA0950"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IImageList
        {
            [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
            [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, ref int pi);
            [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
            [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
            [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
            [PreserveSig] int Draw(IntPtr pimldp);
            [PreserveSig] int Remove(int i);
            [PreserveSig] int GetIcon(int i, int flags, ref IntPtr picon);
            [PreserveSig] int GetImageInfo(int i, IntPtr pImageInfo);
            [PreserveSig] int Copy(int iDst, IntPtr punkSrc, int iSrc, int uFlags);
            [PreserveSig] int Merge(int i1, IntPtr punk2, int i2, int dx, int dy, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int Clone(ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetImageRect(int i, IntPtr prc);
            [PreserveSig] int GetIconSize(out int cx, out int cy);
            [PreserveSig] int SetIconSize(int cx, int cy);
            [PreserveSig] int GetImageCount(out int pi);
            [PreserveSig] int SetImageCount(int uNewCount);
            [PreserveSig] int SetBkColor(int clrBk, out int pclr);
            [PreserveSig] int GetBkColor(out int pclr);
            [PreserveSig] int BeginDrag(int iTrack, int dxHotspot, int dyHotspot);
            [PreserveSig] int EndDrag();
            [PreserveSig] int DragEnter(IntPtr hwndLock, int x, int y);
            [PreserveSig] int DragLeave(IntPtr hwndLock);
            [PreserveSig] int DragMove(int x, int y);
            [PreserveSig] int SetDragCursorImage(IntPtr punk, int iDrag, int dxHotspot, int dyHotspot);
            [PreserveSig] int DragShowNolock(int fShow);
            [PreserveSig] int GetDragImage(IntPtr ppt, IntPtr pptHotspot, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetItemFlags(int i, out int dwFlags);
            [PreserveSig] int GetOverlayImage(int iOverlay, out int piIndex);
        }
        /* ---------- щит администратора: Windows лишь сообщает «нужен щит», рисует его сам Проводник ---------- */
        [ComImport, Guid("000214FA-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IExtractIconW
        {
            [PreserveSig] int GetIconLocation(uint uFlags, [MarshalAs(UnmanagedType.LPWStr)] StringBuilder szIconFile, int cchMax, out int piIndex, out uint pwFlags);
            [PreserveSig] int Extract([MarshalAs(UnmanagedType.LPWStr)] string pszFile, uint nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIconSize);
        }
        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellItemForBind
        {
            [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHCreateItemFromParsingName")]
        static extern int SHCreateItemForBind(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemForBind item);

        const uint GIL_FORSHELL = 0x2, GIL_CHECKSHIELD = 0x200, GIL_SHIELD = 0x200, GIL_FORCENOSHIELD = 0x400;

        /// нужен ли значку щит (программа запускается с правами администратора)
        public static bool NeedsShield(string path)
        {
            IntPtr p = IntPtr.Zero;
            try
            {
                var iidItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
                IShellItemForBind item;
                if (SHCreateItemForBind(path, IntPtr.Zero, ref iidItem, out item) != 0 || item == null) return false;
                try
                {
                    var bhid = new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5");   // BHID_SFUIObject
                    var iid = new Guid("000214FA-0000-0000-C000-000000000046");    // IExtractIconW
                    if (item.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out p) != 0 || p == IntPtr.Zero) return false;
                    var ex = (IExtractIconW)Marshal.GetObjectForIUnknown(p);
                    try
                    {
                        var sb = new StringBuilder(520);
                        int idx; uint fl;
                        int hr = ex.GetIconLocation(GIL_FORSHELL | GIL_CHECKSHIELD, sb, sb.Capacity, out idx, out fl);
                        return hr >= 0 && (fl & GIL_SHIELD) != 0 && (fl & GIL_FORCENOSHIELD) == 0;
                    }
                    finally { Marshal.ReleaseComObject(ex); }
                }
                finally { Marshal.ReleaseComObject(item); }
            }
            catch { return false; }
            finally { if (p != IntPtr.Zero) Marshal.Release(p); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHSTOCKICONINFO
        {
            public uint cbSize; public IntPtr hIcon; public int iSysImageIndex; public int iIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szPath;
        }
        [DllImport("shell32.dll")] static extern int SHGetStockIconInfo(uint siid, uint flags, ref SHSTOCKICONINFO info);
        static Bitmap shield; static bool shieldTried;
        /// системная картинка щита (та же, что рисует Проводник)
        public static Bitmap ShieldImage()
        {
            if (shieldTried) return shield;
            shieldTried = true;
            try
            {
                var info = new SHSTOCKICONINFO { cbSize = (uint)Marshal.SizeOf(typeof(SHSTOCKICONINFO)) };
                if (SHGetStockIconInfo(77 /*SIID_SHIELD*/, 0x100 /*SHGSI_ICON*/, ref info) == 0 && info.hIcon != IntPtr.Zero)
                {
                    shield = IconToBitmap(info.hIcon);
                    DestroyIcon(info.hIcon);
                }
            }
            catch { }
            return shield;
        }

        /// включает в Windows систему меток на значках (щит, стрелка ярлыка, OneDrive) для нашей программы
        [DllImport("shell32.dll", EntryPoint = "#660")]
        public static extern bool FileIconInit(bool fRestoreCache);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int RegisterWindowMessage(string name);

        [DllImport("shell32.dll", EntryPoint = "#727")]
        public static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList ppv);
        public const int SHIL_EXTRALARGE = 2, SHIL_JUMBO = 4, ILD_TRANSPARENT = 1;

        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO info);
        [StructLayout(LayoutKind.Sequential)]
        public struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAP { public int bmType, bmWidth, bmHeight, bmWidthBytes; public ushort bmPlanes, bmBitsPixel; public IntPtr bmBits; }
        [DllImport("gdi32.dll")] public static extern int GetObject(IntPtr h, int c, ref BITMAP bm);
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight; public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER h;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 256)] public uint[] colors;
        }
        [DllImport("gdi32.dll")]
        public static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFO bi, uint usage);

        /* ---------- миниатюры, как в Проводнике (фото, видео, превью папок) ---------- */
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        public static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        public const int SIIGBF_BIGGERSIZEOK = 1, SIIGBF_THUMBNAILONLY = 8;

        /* ---------- сообщить рабочему столу об изменениях сразу, без задержки ---------- */
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern void SHChangeNotify(int eventId, uint flags, string item1, string item2);
        public const int SHCNE_CREATE = 0x2, SHCNE_DELETE = 0x4, SHCNE_MKDIR = 0x8, SHCNE_RMDIR = 0x10, SHCNE_UPDATEDIR = 0x1000;
        public const uint SHCNF_PATHW = 0x5, SHCNF_FLUSH = 0x1000;

        public static void NotifyRemoved(string path, bool dir)
        {
            try
            {
                SHChangeNotify(dir ? SHCNE_RMDIR : SHCNE_DELETE, SHCNF_PATHW | SHCNF_FLUSH, path, null);
                SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSH, System.IO.Path.GetDirectoryName(path), null);
            }
            catch { }
        }
        public static void NotifyCreated(string path, bool dir)
        {
            try
            {
                SHChangeNotify(dir ? SHCNE_MKDIR : SHCNE_CREATE, SHCNF_PATHW | SHCNF_FLUSH, path, null);
                SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW | SHCNF_FLUSH, System.IO.Path.GetDirectoryName(path), null);
            }
            catch { }
        }

        /// миниатюра файла или папки (как в Проводнике), или null
        public static Bitmap Thumbnail(string path, int size)
        {
            IntPtr hbm = IntPtr.Zero;
            try
            {
                var iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                IShellItemImageFactory f;
                SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out f);
                if (f == null) return null;
                try
                {
                    if (f.GetImage(new SIZE(size, size), SIIGBF_THUMBNAILONLY | SIIGBF_BIGGERSIZEOK, out hbm) != 0 || hbm == IntPtr.Zero) return null;
                }
                finally { Marshal.ReleaseComObject(f); }
                return HBitmapToBitmap(hbm);
            }
            catch { return null; }
            finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); }
        }

        static Bitmap HBitmapToBitmap(IntPtr hbm)
        {
            var bm = new BITMAP();
            GetObject(hbm, Marshal.SizeOf(typeof(BITMAP)), ref bm);
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            if (w <= 0 || h <= 0 || w > 2048 || h > 2048) return null;
            var bi = NewInfo(w, h);
            var px = new byte[w * h * 4];
            IntPtr dc = GetDC(IntPtr.Zero);
            try { if (GetDIBits(dc, hbm, 0, (uint)h, px, ref bi, 0) == 0) return null; }
            finally { ReleaseDC(IntPtr.Zero, dc); }
            bool hasAlpha = false;
            for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { hasAlpha = true; break; }
            for (int i = 0; i < px.Length; i += 4)
            {
                int a = px[i + 3];
                if (!hasAlpha) { px[i + 3] = 255; continue; }
                if (a > 0 && a < 255)
                {
                    // из «предумноженных» цветов в обычные, чтобы края не темнели
                    px[i] = (byte)Math.Min(255, px[i] * 255 / a);
                    px[i + 1] = (byte)Math.Min(255, px[i + 1] * 255 / a);
                    px[i + 2] = (byte)Math.Min(255, px[i + 2] * 255 / a);
                }
            }
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < h; y++) Marshal.Copy(px, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
            bmp.UnlockBits(data);
            return bmp;
        }

        /// HICON → Bitmap с сохранением прозрачности
        public static Bitmap IconToBitmap(IntPtr hIcon)
        {
            ICONINFO ii;
            if (hIcon == IntPtr.Zero || !GetIconInfo(hIcon, out ii)) return null;
            try
            {
                if (ii.hbmColor == IntPtr.Zero) return null;
                var bm = new BITMAP();
                GetObject(ii.hbmColor, Marshal.SizeOf(typeof(BITMAP)), ref bm);
                int w = bm.bmWidth, h = bm.bmHeight;
                if (w <= 0 || h <= 0 || w > 1024 || h > 1024) return null;
                var bi = NewInfo(w, h);
                var px = new byte[w * h * 4];
                IntPtr dc = GetDC(IntPtr.Zero);
                try
                {
                    if (GetDIBits(dc, ii.hbmColor, 0, (uint)h, px, ref bi, 0) == 0) return null;
                    bool hasAlpha = false;
                    for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { hasAlpha = true; break; }
                    if (!hasAlpha && ii.hbmMask != IntPtr.Zero)
                    {
                        var mk = new byte[w * h * 4];
                        var bi2 = NewInfo(w, h);
                        if (GetDIBits(dc, ii.hbmMask, 0, (uint)h, mk, ref bi2, 0) != 0)
                            for (int i = 0; i < px.Length; i += 4) px[i + 3] = (byte)(mk[i] == 0 ? 255 : 0);
                        else
                            for (int i = 3; i < px.Length; i += 4) px[i] = 255;
                    }
                }
                finally { ReleaseDC(IntPtr.Zero, dc); }
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                for (int y = 0; y < h; y++)
                    Marshal.Copy(px, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
                bmp.UnlockBits(data);
                return bmp;
            }
            finally
            {
                if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
                if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
            }
        }
        static BITMAPINFO NewInfo(int w, int h)
        {
            var bi = new BITMAPINFO();
            bi.colors = new uint[256];
            bi.h.biSize = Marshal.SizeOf(typeof(BITMAPINFOHEADER));
            bi.h.biWidth = w; bi.h.biHeight = -h; bi.h.biPlanes = 1; bi.h.biBitCount = 32; bi.h.biCompression = 0;
            return bi;
        }
    }
}
