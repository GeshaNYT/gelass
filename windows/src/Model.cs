using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Xml.Serialization;

namespace GlassFolders
{
    public class ItemData
    {
        public string Id;
        public string Name;
        public string Path;
        /// ярлык перенесён с рабочего стола в хранилище программы (вернётся обратно при удалении)
        public bool Owned;
        /// настоящее имя файла, если в хранилище он лежит под укороченным (из-за ограничения длины пути)
        public string OriginalName;
    }

    public class FolderData
    {
        public string Id;
        public string Name;
        public int X, Y;
        public List<ItemData> Items = new List<ItemData>();
    }

    public class SettingsData
    {
        public int Opacity = 150;      // 40..235 — плотность «стекла»
        public int Size = 1;           // 0 = мелкие, 1 = обычные, 2 = крупные
        public bool Autostart = true;
        public bool ContextMenu = true;
        public bool FirstRunDone = false;
        public string Language = "";   // "ru", "en" или пусто — как у Windows
    }

    public class AppData
    {
        public List<FolderData> Folders = new List<FolderData>();
        public SettingsData Settings = new SettingsData();
    }

    static class Store
    {
        public static readonly string Dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Gelass");
        public static readonly string ItemsDir = System.IO.Path.Combine(Dir, "Items");
        static readonly string File_ = System.IO.Path.Combine(Dir, "data.xml");

        public static AppData Load()
        {
            // файл может быть на мгновение занят (антивирус, синхронизация) — несколько попыток, а не «начать с нуля»
            for (int attempt = 0; attempt < 6; attempt++)
            {
                try
                {
                    if (!File.Exists(File_)) break;
                    return Read(File_);
                }
                catch (IOException) { System.Threading.Thread.Sleep(200); }
                catch (Exception ex)
                {
                    // файл повреждён — сохраняем его копию и берём предыдущую рабочую версию настроек
                    Log.Error("Настройки повреждены", ex);
                    try { File.Copy(File_, File_ + ".bad", true); } catch { }
                    break;
                }
            }
            try { if (File.Exists(File_ + ".prev")) { var p = Read(File_ + ".prev"); Log.Write("Настройки взяты из предыдущей копии"); return p; } }
            catch (Exception ex) { Log.Error("Предыдущая копия настроек", ex); }
            return new AppData();
        }

        static AppData Read(string file)
        {
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var d = (AppData)new XmlSerializer(typeof(AppData)).Deserialize(fs);
                if (d.Settings == null) d.Settings = new SettingsData();
                if (d.Folders == null) d.Folders = new List<FolderData>();
                foreach (var f in d.Folders) if (f.Items == null) f.Items = new List<ItemData>();
                return d;
            }
        }

        public static void Save(AppData d)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string tmp = File_ + ".tmp";
                using (var fs = File.Create(tmp))
                    new XmlSerializer(typeof(AppData)).Serialize(fs, d);
                // предыдущая рабочая версия остаётся в data.xml.prev — к ней можно откатиться
                if (File.Exists(File_)) File.Replace(tmp, File_, File_ + ".prev");
                else File.Move(tmp, File_);
            }
            catch (Exception ex) { Log.Error("Сохранение настроек", ex); }
        }

        public static string NewId() { return Guid.NewGuid().ToString("N").Substring(0, 12); }

        public static string UserDesktop { get { return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } }
        public static string CommonDesktop { get { return Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory); } }

        public static bool IsOnDesktop(string path)
        {
            try
            {
                // без Path.GetFullPath — он падает на путях длиннее 260 символов
                string p = (path ?? "").TrimEnd('\\', '/');
                int cut = p.LastIndexOfAny(new[] { '\\', '/' });
                if (cut <= 0) return false;
                string dir = p.Substring(0, cut);
                return Same(dir, UserDesktop) || Same(dir, CommonDesktop);
            }
            catch { return false; }
        }
        static bool Same(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        public static string Unique(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return path;
            string dir = System.IO.Path.GetDirectoryName(path);
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            string ext = System.IO.Path.GetExtension(path);
            for (int i = 2; i < 1000; i++)
            {
                string p = System.IO.Path.Combine(dir, name + " (" + i + ")" + ext);
                if (!File.Exists(p) && !Directory.Exists(p)) return p;
            }
            return System.IO.Path.Combine(dir, name + " " + NewId() + ext);
        }

        public static bool IsShortcut(string path)
        {
            string ext = (System.IO.Path.GetExtension(path) ?? "").ToLowerInvariant();
            return ext == ".lnk" || ext == ".url" || ext == ".appref-ms";
        }

        /// показываемое имя файла (как в Проводнике)
        public static string DisplayName(string path)
        {
            try
            {
                var sfi = new Native.SHFILEINFO();
                Native.SHGetFileInfo(path, 0, ref sfi, (uint)System.Runtime.InteropServices.Marshal.SizeOf(sfi), Native.SHGFI_DISPLAYNAME);
                string n = sfi.szDisplayName;
                if (!string.IsNullOrEmpty(n))
                {
                    if (IsShortcut(n)) n = System.IO.Path.GetFileNameWithoutExtension(n);
                    return n;
                }
            }
            catch { }
            string b = System.IO.Path.GetFileName(path.TrimEnd('\\'));
            if (IsShortcut(b) || b.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) b = System.IO.Path.GetFileNameWithoutExtension(b);
            return string.IsNullOrEmpty(b) ? path : b;
        }
    }

    static class Icons
    {
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, int> overlays = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);   // какую метку видели у файла
        static readonly Dictionary<string, bool> shields = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);  // нужен ли щит

        /// щит в правом нижнем углу — как рисует Проводник у программ, которым нужны права администратора
        static void DrawShield(Bitmap target, string path, Rectangle iconArea)
        {
            bool need = Native.NeedsShield(path);
            shields[path] = need;
            if (!need) return;
            var sh = Native.ShieldImage();
            if (sh == null) return;
            // вырезаем сам щит без прозрачных полей картинки, иначе видимый щит выходит мельче, чем у Проводника
            var bb = Bounds(sh);
            if (bb.Width <= 0 || bb.Height <= 0) bb = new Rectangle(0, 0, sh.Width, sh.Height);
            // подогнано по снимкам рабочего стола и папки: щит 20 точек на значке 44, вровень с правым и нижним краем рисунка
            float glyph = Math.Max(9f, iconArea.Width * 0.44f);
            float inset = iconArea.Width * 0.045f, insetY = iconArea.Width * 0.025f;
            float sc = glyph / Math.Max(bb.Width, bb.Height);
            float w = bb.Width * sc, h = bb.Height * sc;
            using (var g = Graphics.FromImage(target))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(sh, new RectangleF(iconArea.Right - inset - w, iconArea.Bottom - insetY - h, w, h), bb, GraphicsUnit.Pixel);
            }
        }

        /// один раз при запуске: без этого Windows может не отдавать программе метки на значках
        public static void Init()
        {
            try { Native.FileIconInit(true); } catch { }
        }

        /// номер значка и метки (щит, стрелка ярлыка, облачко OneDrive…) — как у Проводника
        static bool ShellIndex(string path, out int index, out int overlay)
        {
            index = 0; overlay = 0;
            try
            {
                var sfi = new Native.SHFILEINFO();
                uint sz = (uint)System.Runtime.InteropServices.Marshal.SizeOf(sfi);
                if (Native.SHGetFileInfo(path, 0, ref sfi, sz, Native.SHGFI_SYSICONINDEX | Native.SHGFI_ICON | Native.SHGFI_OVERLAYINDEX | Native.SHGFI_LARGEICON) == IntPtr.Zero) return false;
                if (sfi.hIcon != IntPtr.Zero) Native.DestroyIcon(sfi.hIcon);
                index = sfi.iIcon & 0x00FFFFFF;
                overlay = (sfi.iIcon >> 24) & 0xFF;
                return true;
            }
            catch { return false; }
        }

        /// Windows готовит метки с задержкой: перепроверяем и, если метка появилась или пропала, перерисовываем
        public static bool Recheck(IEnumerable<string> paths)
        {
            bool changed = false;
            foreach (var p in paths)
            {
                if (string.IsNullOrEmpty(p)) continue;
                int seen;
                if (!overlays.TryGetValue(p, out seen)) continue;
                int idx, ov;
                if (ShellIndex(p, out idx, out ov) && ov != seen) { Forget(p); changed = true; continue; }
                bool sh;
                if (shields.TryGetValue(p, out sh) && Native.NeedsShield(p) != sh) { Forget(p); changed = true; }
            }
            return changed;
        }

        /// кладём картинку метки (она во весь квадрат значка, сама метка — в углу) поверх значка
        static void DrawOverlay(Bitmap target, Native.IImageList list, int overlay, Rectangle where)
        {
            if (overlay <= 0 || list == null) return;
            int idx;
            try { if (list.GetOverlayImage(overlay, out idx) != 0 || idx < 0) return; } catch { return; }
            var ov = FromList(list, idx, Native.ILD_TRANSPARENT);
            if (ov == null) return;
            using (ov)
            {
                // вырезаем саму метку из её картинки и рисуем в пропорциях Проводника (≈ треть значка),
                // а не растягиваем всю картинку — иначе метка получается крупнее, чем на рабочем столе
                var bb = Bounds(ov);
                if (bb.Width <= 0 || bb.Height <= 0) return;
                bool left = bb.X + bb.Width / 2 < ov.Width / 2;       // стрелка ярлыка — слева, большинство меток OneDrive — тоже по месту
                bool top = bb.Y + bb.Height / 2 < ov.Height / 2;
                float side = where.Width * 0.26f;   // стрелка ярлыка и метки OneDrive — около четверти значка, как в Проводнике
                float sc = side / Math.Max(bb.Width, bb.Height);
                float w = bb.Width * sc, h = bb.Height * sc;
                float x = left ? where.X : where.Right - w;
                float y = top ? where.Y : where.Bottom - h;
                using (var g = Graphics.FromImage(target))
                {
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(ov, new RectangleF(x, y, w, h), bb, GraphicsUnit.Pixel);
                }
            }
        }
        static Native.IImageList small, large, xl, jumbo;
        static bool listsTried;

        // какой из системных размеров значка ближе всего к нужному — как делает Проводник,
        // иначе при сильном уменьшении пропадают тонкие линии
        static int Bucket(int px)
        {
            if (px <= 20) return 16;
            if (px <= 38) return 32;
            if (px <= 72) return 48;
            return 256;
        }

        public static Bitmap Get(string path, int px = 64)
        {
            if (string.IsNullOrEmpty(path)) return null;
            int b = Bucket(px);
            string key = path + "|" + b;
            Bitmap bmp;
            if (cache.TryGetValue(key, out bmp)) return bmp;
            bmp = Load(path, b);
            cache[key] = bmp;
            return bmp;
        }
        public static void Forget(string path)
        {
            if (path == null) return;
            overlays.Remove(path);
            shields.Remove(path);
            foreach (var k in cache.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList()) cache.Remove(k);
        }

        static Bitmap Load(string path, int bucket)
        {
            if (!File.Exists(path) && !Directory.Exists(path)) return null;
            // фото, видео, документы с превью и папки — миниатюра как в Проводнике
            string ext = (System.IO.Path.GetExtension(path) ?? "").ToLowerInvariant();
            bool iconOnly = ext == ".exe" || ext == ".lnk" || ext == ".url" || ext == ".appref-ms" || ext == ".bat" || ext == ".cmd" || ext == ".msc" || ext == ".ico";
            if (!iconOnly && bucket >= 32)
            {
                var th = Native.Thumbnail(path, bucket >= 256 ? 256 : 128);
                if (th != null) return WithOverlay(th, path, bucket);
            }
            try
            {
                int index, overlay;
                if (ShellIndex(path, out index, out overlay))
                {
                    overlays[path] = overlay;
                    EnsureLists();
                    Native.IImageList list;
                    Bitmap img = null;
                    if (bucket == 256)
                    {
                        list = jumbo;
                        img = FromList(jumbo, index, Native.ILD_TRANSPARENT);
                        if (img != null && img.Width >= 128 && ContentExtent(img) <= 48)
                        {
                            // у программы нет большого значка — берём 48×48, чтобы не было «маленькой картинки в углу»
                            var mid = FromList(xl, index, Native.ILD_TRANSPARENT);
                            if (mid != null) { img.Dispose(); img = mid; list = xl; }
                        }
                    }
                    else if (bucket == 48) { list = xl; img = FromList(xl, index, Native.ILD_TRANSPARENT); }
                    else if (bucket == 32) { list = large; img = FromList(large, index, Native.ILD_TRANSPARENT); }
                    else { list = small; img = FromList(small, index, Native.ILD_TRANSPARENT); }
                    if (img == null) { list = xl; img = FromList(xl, index, Native.ILD_TRANSPARENT); }
                    if (img == null) { list = large; img = FromList(large, index, Native.ILD_TRANSPARENT); }
                    if (img != null)
                    {
                        // метку рисуем сами поверх значка — так она не теряется
                        DrawOverlay(img, list, overlay, new Rectangle(0, 0, img.Width, img.Height));
                        DrawShield(img, path, new Rectangle(0, 0, img.Width, img.Height));
                        return img;
                    }
                }
                var sfi2 = new Native.SHFILEINFO();
                Native.SHGetFileInfo(path, 0, ref sfi2, (uint)System.Runtime.InteropServices.Marshal.SizeOf(sfi2), Native.SHGFI_ICON | Native.SHGFI_LARGEICON | Native.SHGFI_ADDOVERLAYS);
                if (sfi2.hIcon != IntPtr.Zero)
                {
                    var bmp = Native.IconToBitmap(sfi2.hIcon);
                    Native.DestroyIcon(sfi2.hIcon);
                    return bmp;
                }
            }
            catch { }
            return null;
        }

        /// метка поверх миниатюры (стрелка ярлыка, облачко OneDrive и т. п.) — как в Проводнике
        static Bitmap WithOverlay(Bitmap thumb, string path, int bucket)
        {
            try
            {
                int index, overlay;
                if (!ShellIndex(path, out index, out overlay)) return thumb;
                overlays[path] = overlay;
                if (overlay <= 0) return thumb;
                EnsureLists();
                int side = Math.Max(thumb.Width, thumb.Height);
                DrawOverlay(thumb, bucket >= 256 ? (jumbo ?? xl) : xl, overlay, new Rectangle(0, thumb.Height - side, side, side));
            }
            catch { }
            return thumb;
        }

        static void EnsureLists()
        {
            if (listsTried) return;
            listsTried = true;
            var iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
            try { Native.SHGetImageList(1, ref iid, out small); } catch { small = null; }
            try { Native.SHGetImageList(0, ref iid, out large); } catch { large = null; }
            try { Native.SHGetImageList(Native.SHIL_EXTRALARGE, ref iid, out xl); } catch { xl = null; }
            try { Native.SHGetImageList(Native.SHIL_JUMBO, ref iid, out jumbo); } catch { jumbo = null; }
        }

        static Bitmap FromList(Native.IImageList list, int index, int flags)
        {
            if (list == null) return null;
            IntPtr h = IntPtr.Zero;
            try
            {
                if (list.GetIcon(index, flags, ref h) != 0 || h == IntPtr.Zero) return null;
                return Native.IconToBitmap(h);
            }
            catch { return null; }
            finally { if (h != IntPtr.Zero) Native.DestroyIcon(h); }
        }

        /// прямоугольник, где в картинке есть хоть что-то непрозрачное
        static Rectangle Bounds(Bitmap b)
        {
            int minX = b.Width, minY = b.Height, maxX = -1, maxY = -1;
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[b.Width * 4];
                for (int y = 0; y < b.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                    for (int x = 0; x < b.Width; x++)
                        if (row[x * 4 + 3] > 8) { if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y; }
                }
            }
            finally { b.UnlockBits(data); }
            return maxX < 0 ? Rectangle.Empty : new Rectangle(minX, minY, maxX - minX + 1, maxY - minY + 1);
        }

        /// размер непрозрачной области от левого верхнего угла
        static int ContentExtent(Bitmap b)
        {
            int maxX = 0, maxY = 0;
            var data = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[b.Width * 4];
                for (int y = 0; y < b.Height; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                    for (int x = 0; x < b.Width; x++)
                        if (row[x * 4 + 3] > 8) { if (x > maxX) maxX = x; if (y > maxY) maxY = y; }
                }
            }
            finally { b.UnlockBits(data); }
            return Math.Max(maxX, maxY) + 1;
        }
    }
}
