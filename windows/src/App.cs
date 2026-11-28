using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Gelass")]
[assembly: AssemblyProduct("Gelass")]
[assembly: AssemblyDescription("Gelass")]
[assembly: AssemblyCompany("Geshan Corporation")]
[assembly: AssemblyCopyright("© 2026 Geshan Corporation")]
[assembly: AssemblyTrademark("Gelass")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace GlassFolders
{
    static class App
    {
        public static AppData Data;
        public static float Dpi = 1f;
        public static float S { get { return Dpi * (Data.Settings.Size == 0 ? 0.85f : Data.Settings.Size == 2 ? 1.2f : 1f); } }
        public static readonly Dictionary<string, FolderWidget> Widgets = new Dictionary<string, FolderWidget>();
        public static FolderPanel Panel;
        static NotifyIcon tray;
        static IpcWindow ipc;
        static MainForm mainForm;
        static bool internalDropDone;
        public const string Fmt = "GelassItem";

        public static void Run(string[] args)
        {
            Log.Write("Запуск " + Application.ExecutablePath + " " + string.Join(" ", args));
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Dpi = g.DpiX / 96f;
            Legacy.Migrate();
            Icons.Init();
            // при автозапуске Windows может ещё не подготовить рабочий стол — ждём его (до минуты),
            // иначе папки встанут под рабочий стол и их не будет видно
            if (args.Contains("--autostart"))
            {
                try
                {
                    for (int i = 0; i < 120 && DesktopLayer.Host() == IntPtr.Zero; i++) Thread.Sleep(500);
                    Thread.Sleep(1500);
                    Log.Write("Рабочий стол готов");
                }
                catch (Exception ex) { Log.Error("Ожидание рабочего стола", ex); }
            }
            Data = Store.Load();
            L.Set(Data.Settings.Language);
            Directory.CreateDirectory(Store.ItemsDir);
            RecoverOrphans();
            try { ipc = new IpcWindow(); Log.Write("IPC готов"); }
            catch (Exception ex) { Log.Error("IPC", ex); }
            try { DesktopLayer.Init(); } catch (Exception ex) { Log.Error("DesktopLayer", ex); }

            foreach (var f in Data.Folders.ToList())
            {
                try { ClampOnScreen(f); AddWidget(f); }
                catch (Exception ex) { Log.Error("Папка " + f.Name, ex); }
            }
            Log.Write("Папок на рабочем столе: " + Widgets.Count);

            tray = new NotifyIcon { Text = "Gelass", Visible = true };
            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { tray.Icon = SystemIcons.Application; }
            // меню у значка в трее — то же стеклянное, что и везде
            tray.MouseUp += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) { ShowMain(); return; }
                if (e.Button != MouseButtons.Right) return;
                Menus.Make(
                    Menus.Item(Menus.IcHome, L.S("Открыть Gelass", "Open Gelass"), ShowMain),
                    Menus.Item(Menus.IcDesktop, L.S("Показать рабочий стол", "Show desktop"), Sys.ToggleDesktop),
                    Menus.Item(Menus.IcNewFolder, L.S("Новая папка", "New folder"), () => CreateFolderAuto(true)),
                    Menus.Sep(),
                    Menus.Item(Menus.IcQuit, L.S("Выход", "Quit"), Exit)).Show(Cursor.Position);
            };

            try { Sys.Sync(Data.Settings); } catch (Exception ex) { Log.Error("Sync", ex); }

            bool silent = args.Contains("--autostart");
            if (!Data.Settings.FirstRunDone)
            {
                Data.Settings.FirstRunDone = true;
                if (Data.Folders.Count == 0)
                {
                    var f = NewFolder(L.S("Мои программы", "My Programs"), DefaultSpot());
                    AddWidget(f);
                }
                Save();
                silent = false;
            }
            if (args.Contains("--new")) CreateFolderAt(Cursor.Position, true);
            else if (!silent) ShowMain();

            // в первую минуту несколько раз проверяем, что папки видны и метки на значках на месте
            foreach (int sec in new[] { 3, 8, 20, 45 })
            {
                var tm = new System.Windows.Forms.Timer { Interval = sec * 1000 };
                tm.Tick += (s, e) => { tm.Dispose(); RefreshDesktop(true); };
                tm.Start();
            }
            Log.Write("Готово, работаю");
            Application.Run();
            tray.Visible = false;
        }

        /// переключить язык: окно Gelass пересобирается на новом языке на том же месте
        public static void SetLanguage(string lang)
        {
            Data.Settings.Language = lang;
            L.Set(lang);
            // стандартные названия, которые вы не меняли, переводим вместе с языком; свои названия не трогаем
            var defaults = new[] { new[] { "Мои программы", "My Programs" }, new[] { "Новая папка", "New Folder" } };
            foreach (var f in Data.Folders)
                foreach (var d in defaults)
                    if (f.Name == d[0] || f.Name == d[1])
                    {
                        string name = L.Ru ? d[0] : d[1];
                        if (f.Name != name) { f.Name = name; FolderWidget w; if (Widgets.TryGetValue(f.Id, out w)) w.Render(); }
                    }
            Save();
            Sys.SetContextMenu(Data.Settings.ContextMenu);   // пункт в меню рабочего стола — тоже на новом языке
            if (mainForm != null && !mainForm.IsDisposed) mainForm.Relocalize();
        }

        public static void ShowMain()
        {
            if (mainForm == null || mainForm.IsDisposed) mainForm = new MainForm();
            if (!mainForm.Visible) mainForm.CenterOnScreen();
            mainForm.Show();
            if (mainForm.WindowState == FormWindowState.Minimized) mainForm.WindowState = FormWindowState.Normal;
            try { Native.SetForegroundWindow(mainForm.Handle); } catch { }
            mainForm.Activate();
        }

        public static void HandleCommand(string cmd)
        {
            Log.Write("Команда: " + cmd);
            if (cmd.Contains("--quit")) Exit();
            else if (cmd.Contains("--new")) CreateFolderAt(Cursor.Position, true);
            else ShowMain();
        }

        public static void Save() { Store.Save(Data); }

        /// вернуть все папки на рабочий стол: показать, перерисовать, поставить на нужный уровень
        /// (после запуска Windows, перезапуска Проводника и т. п.)
        public static void RefreshDesktop(bool recheckIcons)
        {
            foreach (var w in Widgets.Values.ToList())
            {
                try
                {
                    if (recheckIcons && Icons.Recheck(w.Folder.Items.Select(i => i.Path))) { }
                    if (!w.Visible) w.Show();
                    w.Bounds = new Rectangle(w.Folder.X, w.Folder.Y, FolderWidget.W, FolderWidget.H);
                    w.Render();
                    if (DesktopLayer.ShowDesktopMode) w.Raise(); else w.Lower();
                }
                catch (Exception ex) { Log.Error("RefreshDesktop", ex); }
            }
        }

        /// через некоторое время перепроверить метки на значках в папке
        static void RecheckLater(FolderData f, params int[] delays)
        {
            foreach (int ms in delays)
            {
                var tm = new System.Windows.Forms.Timer { Interval = ms };
                tm.Tick += (s, e) =>
                {
                    tm.Dispose();
                    if (Data.Folders.Contains(f) && Icons.Recheck(f.Items.Select(i => i.Path))) FolderChanged(f);
                };
                tm.Start();
            }
        }

        /// файлы в хранилище, о которых папки «забыли» (например, повредился файл настроек), — не теряем, а показываем
        static void RecoverOrphans()
        {
            try
            {
                var known = new HashSet<string>(Data.Folders.SelectMany(x => x.Items).Where(i => i.Owned).Select(i => Path.GetFullPath(i.Path)), StringComparer.OrdinalIgnoreCase);
                var lost = Directory.EnumerateFileSystemEntries(Store.ItemsDir).Where(q => !known.Contains(Path.GetFullPath(q))).ToList();
                if (lost.Count == 0) return;
                string name = L.S("Найденные", "Recovered");
                var rf = Data.Folders.FirstOrDefault(x => x.Name == name);
                if (rf == null) { rf = new FolderData { Id = Store.NewId(), Name = name }; var p0 = DefaultSpotSafe(); rf.X = p0.X; rf.Y = p0.Y; Data.Folders.Add(rf); }
                foreach (var p in lost)
                    rf.Items.Add(new ItemData { Id = Store.NewId(), Name = Store.DisplayName(p), Path = p, Owned = true });
                Save();
                Log.Write("Найдено потерявшихся файлов: " + lost.Count);
            }
            catch (Exception ex) { Log.Error("RecoverOrphans", ex); }
        }
        static Point DefaultSpotSafe() { try { return DefaultSpot(); } catch { return new Point(100, 100); } }

        /* ---------- папки ---------- */
        static FolderData NewFolder(string name, Point topLeft)
        {
            var f = new FolderData { Id = Store.NewId(), Name = name, X = topLeft.X, Y = topLeft.Y };
            ClampOnScreen(f);
            Data.Folders.Add(f);
            return f;
        }
        static void AddWidget(FolderData f)
        {
            var w = new FolderWidget(f);
            Widgets[f.Id] = w;
            try { w.ShowOnDesktop(); } catch (Exception ex) { Log.Error("Папка " + f.Name, ex); }
        }

        /// свободное место в правой части главного экрана
        static Point DefaultSpot()
        {
            var wa = Screen.PrimaryScreen.WorkingArea;
            int w = FolderWidget.W, h = FolderWidget.H, gap = (int)(8 * S);
            for (int col = 0; col < 8; col++)
                for (int row = 0; row < 8; row++)
                {
                    var r = new Rectangle(wa.Right - (w + gap) * (col + 1) - (int)(12 * S), wa.Top + (int)(16 * S) + row * (h + gap), w, h);
                    if (r.Bottom > wa.Bottom) break;
                    if (!Data.Folders.Any(f => new Rectangle(f.X, f.Y, w, h).IntersectsWith(r))) return r.Location;
                }
            return new Point(wa.Right - w - 40, wa.Top + 40);
        }

        /// новая папка там, где нажали правой кнопкой на рабочем столе (как обычная папка Windows)
        public static void CreateFolderAt(Point p, bool rename)
        {
            var pos = new Point(p.X - FolderWidget.W / 2, p.Y - (int)(36 * S));
            // если на этом месте уже есть папка Gelass — сдвигаем ниже, чтобы не накладывались
            int w = FolderWidget.W, h = FolderWidget.H, gap = (int)(8 * S);
            for (int i = 0; i < 12 && Data.Folders.Any(x => new Rectangle(x.X, x.Y, w, h).IntersectsWith(new Rectangle(pos.X, pos.Y, w, h))); i++)
                pos.Y += h + gap;
            Finish(NewFolder(L.S("Новая папка", "New Folder"), pos), rename);
        }

        /// новая папка на ближайшем свободном месте справа сверху (кнопка в окне, трей, меню папки)
        public static void CreateFolderAuto(bool rename)
        {
            Finish(NewFolder(L.S("Новая папка", "New Folder"), DefaultSpot()), rename);
        }

        static void Finish(FolderData f, bool rename)
        {
            AddWidget(f);
            Save();
            if (rename) OpenFolder(f, true);
        }

        public static void ClampOnScreen(FolderData f)
        {
            var r = new Rectangle(f.X, f.Y, FolderWidget.W, FolderWidget.H);
            var scr = Screen.AllScreens.FirstOrDefault(s => s.WorkingArea.IntersectsWith(r)) ?? Screen.PrimaryScreen;
            var wa = scr.WorkingArea;
            f.X = Math.Max(wa.Left, Math.Min(f.X, wa.Right - r.Width));
            f.Y = Math.Max(wa.Top, Math.Min(f.Y, wa.Bottom - r.Height));
        }

        public static void OpenFolder(FolderData f, bool rename = false)
        {
            if (Panel != null && !Panel.IsDisposed) Panel.Close();
            CleanupMissing(f);
            FolderWidget w;
            if (!Widgets.TryGetValue(f.Id, out w)) return;
            Panel = new FolderPanel(f, w.TileScreenRect);
            Panel.Open(rename);
            RecheckLater(f, 900);
        }
        public static void PanelClosed(FolderPanel p) { if (Panel == p) Panel = null; }

        public static void FolderChanged(FolderData f)
        {
            FolderWidget w;
            if (Widgets.TryGetValue(f.Id, out w)) w.Render();
            if (Panel != null && !Panel.IsDisposed && Panel.Folder == f) Panel.Refresh_();
            Save();
        }

        public static void DeleteFolder(FolderData f)
        {
            int owned = f.Items.Count(i => i.Owned);
            if (f.Items.Count > 0)
            {
                string text = (owned > 0 ? L.S("Всё, что вы перенесли сюда с рабочего стола, вернётся на рабочий стол. ", "Everything you moved here from the desktop will be put back on the desktop. ") : "") +
                    L.S("С компьютера ничего не удаляется.", "Nothing will be deleted from your computer.");
                if (!Ask(L.S("Удалить папку «" + f.Name + "»?", "Delete \u2018" + f.Name + "\u2019?"), text, L.S("Удалить", "Delete"))) return;
            }
            foreach (var it in f.Items.ToList())
                if (ReturnToDesktop(it)) f.Items.Remove(it);
            if (f.Items.Count > 0)
            {
                // что-то не удалось вернуть (например, файл открыт) — папку оставляем, чтобы ничего не потерять
                FolderChanged(f);
                CantReturn(f.Items[0]);
                return;
            }
            if (Panel != null && Panel.Folder == f) Panel.Close();
            Data.Folders.Remove(f);
            FolderWidget w;
            if (Widgets.TryGetValue(f.Id, out w)) { Widgets.Remove(f.Id); w.Close(); }
            Save();
        }

        static bool Ask(string title, string text, string yes)
        {
            if (Panel != null) Panel.HoldOpen++;
            try { return GlassDialog.Confirm(title, text, yes, true); }
            finally { if (Panel != null) Panel.HoldOpen--; }
        }

        /* ---------- программы в папке ---------- */
        public static void AddPaths(FolderData f, IEnumerable<string> paths, int index)
        {
            if (index < 0 || index > f.Items.Count) index = f.Items.Count;
            foreach (var raw in paths)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                string p = raw;
                if (f.Items.Any(i => string.Equals(i.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
                var it = new ItemData { Id = Store.NewId(), Name = Store.DisplayName(p), Path = p };
                // всё, что лежит на рабочем столе, «кладём внутрь» — оно исчезает с рабочего стола, как на телефоне.
                // файлы из других мест (Program Files, меню «Пуск») не трогаем — в папке будет ссылка
                if (Store.IsOnDesktop(p) && Exists(p))
                {
                    Directory.CreateDirectory(Store.ItemsDir);
                    string name = p.TrimEnd('\\', '/'); name = name.Substring(name.LastIndexOfAny(new[] { '\\', '/' }) + 1);
                    bool shortened;
                    string dest = StorageTarget(name, out shortened);
                    bool dir = IsDir(p);
                    if (MoveWithRetry(p, dest, dir))
                    {
                        Native.NotifyRemoved(p, dir);          // рабочий стол убирает значок сразу
                        it.Path = dest;
                        it.Owned = true;
                        if (shortened) it.OriginalName = name;
                        if (string.IsNullOrEmpty(it.Name) || it.Name == p) it.Name = Path.GetFileNameWithoutExtension(name);
                    }
                    // иначе файл открыт в другой программе или нет прав — оставляем ссылку
                }
                f.Items.Insert(index++, it);
            }
            FolderChanged(f);
            RecheckLater(f, 1500, 4000);
        }

        public static bool Exists(string p) { return File.Exists(p) || Directory.Exists(p) || Native.PathKind(p) != 0; }
        static bool IsDir(string p) { return Directory.Exists(p) || Native.PathKind(p) == 2; }

        /// путь в хранилище; если с настоящим именем он вышел бы длиннее предела Windows — имя укорачиваем
        static string StorageTarget(string name, out bool shortened)
        {
            string dest = Store.Unique(Path.Combine(Store.ItemsDir, name));
            shortened = false;
            if (dest.Length < 240) return dest;
            shortened = true;
            string ext = Path.GetExtension(name) ?? "";
            if (ext.Length > 12) ext = "";
            string stem = name.Substring(0, name.Length - ext.Length);
            int room = Math.Max(8, 230 - Store.ItemsDir.Length - ext.Length - 8);
            if (stem.Length > room) stem = stem.Substring(0, room).TrimEnd(' ', '.');
            return Store.Unique(Path.Combine(Store.ItemsDir, stem + "~" + Store.NewId().Substring(0, 6) + ext));
        }

        /// перенос с повторами: сразу после перетаскивания Проводник ещё долю секунды держит файл
        /// (рисует картинку значка), и Windows отвечает «файл занят» — тогда пробуем ещё раз
        static bool MoveWithRetry(string from, string to, bool dir)
        {
            int err = 0;
            for (int attempt = 0; attempt < 14; attempt++)
            {
                err = Native.Move(from, to, dir);
                if (err == 0)
                {
                    if (attempt > 0) Log.Write("Перенесено с попытки " + (attempt + 1) + ": " + from);
                    return true;
                }
                // 32/33 — файл занят, 5 — доступ запрещён (бывает, пока Проводник держит папку); остальное ждать бесполезно
                if ((err != 32 && err != 33 && err != 5) || !Exists(from)) break;
                Thread.Sleep(150);
            }
            Log.Write("ОШИБКА [Перенос] код Windows " + err + ": " + from + " -> " + to);
            return false;
        }

        static bool ReturnToDesktop(ItemData it)
        {
            if (!it.Owned || !Exists(it.Path)) return true;
            try
            {
                string name = !string.IsNullOrEmpty(it.OriginalName) ? it.OriginalName : Path.GetFileName(it.Path.TrimEnd('\\'));
                string dest = Store.Unique(Path.Combine(Store.UserDesktop, name));
                bool dir = IsDir(it.Path);
                if (!MoveWithRetry(it.Path, dest, dir)) return false;
                Native.NotifyCreated(dest, dir);
                Icons.Forget(it.Path);
                return true;
            }
            catch (Exception ex) { Log.Error("Возврат " + it.Path, ex); return false; }
        }

        static void CantReturn(ItemData it)
        {
            if (Panel != null) Panel.HoldOpen++;
            try
            {
                GlassDialog.Info(L.S("Не удалось вернуть «" + it.Name + "» на рабочий стол", "Couldn\u2019t move \u2018" + it.Name + "\u2019 back to the desktop"),
                    L.S("Возможно, файл сейчас открыт в другой программе. Закройте её и попробуйте ещё раз.",
                        "The file may be open in another program. Close it and try again."));
            }
            finally { if (Panel != null) Panel.HoldOpen--; }
        }

        public static void RemoveItem(FolderData f, ItemData it)
        {
            if (!ReturnToDesktop(it)) { CantReturn(it); return; }
            f.Items.Remove(it);
            FolderChanged(f);
        }

        static void CleanupMissing(FolderData f)
        {
            int n = f.Items.RemoveAll(i => i.Owned && !Exists(i.Path));
            if (n > 0) FolderChanged(f);
        }

        public static void Launch(ItemData it)
        {
            try
            {
                var psi = new ProcessStartInfo(it.Path) { UseShellExecute = true };
                try
                {
                    string dir = Path.GetDirectoryName(it.Path);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && !Store.IsShortcut(it.Path)) psi.WorkingDirectory = dir;
                }
                catch { }
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                GlassDialog.Info(L.S("Не удалось открыть «" + it.Name + "»", "Couldn\u2019t open \u2018" + it.Name + "\u2019"), ex.Message);
            }
        }

        public static void Reveal(ItemData it)
        {
            try
            {
                string target = it.Path;
                Process.Start("explorer.exe", "/select,\"" + target + "\"");
            }
            catch { }
        }

        public static void AddProgramsDialog(FolderData f)
        {
            if (Panel != null) Panel.HoldOpen++;
            try
            {
                using (var d = new OpenFileDialog())
                {
                    d.Title = L.S("Какие файлы и программы добавить?", "Which files and programs would you like to add?");
                    d.Multiselect = true;
                    d.DereferenceLinks = false;
                    d.Filter = L.S("Все файлы", "All files") + "|*.*|" + L.S("Программы и ярлыки", "Programs and shortcuts") + "|*.exe;*.lnk;*.url;*.bat;*.cmd;*.msc;*.appref-ms";
                    if (Directory.Exists(Store.UserDesktop)) d.InitialDirectory = Store.UserDesktop;
                    if (d.ShowDialog() == DialogResult.OK) AddPaths(f, d.FileNames, -1);
                }
            }
            finally
            {
                if (Panel != null) { Panel.HoldOpen--; if (!Panel.IsDisposed) Native.SetForegroundWindow(Panel.Handle); }
            }
        }

        public static void AddFolderDialog(FolderData f)
        {
            if (Panel != null) Panel.HoldOpen++;
            try
            {
                var dirs = FolderPicker.Pick(L.S("Какие папки добавить?", "Which folders would you like to add?"), Store.UserDesktop);
                if (dirs.Count > 0) AddPaths(f, dirs, -1);
            }
            finally
            {
                if (Panel != null) { Panel.HoldOpen--; if (!Panel.IsDisposed) Native.SetForegroundWindow(Panel.Handle); }
            }
        }

        /* ---------- перетаскивание ---------- */
        public static DragDropEffects DropEffectFor(DragEventArgs e, FolderData target)
        {
            if (e.Data.GetDataPresent(Fmt))
            {
                string[] ids = ((e.Data.GetData(Fmt) as string) ?? "").Split('|');
                if (target != null && ids.Length > 0 && ids[0] == target.Id) return DragDropEffects.None;
                return (e.AllowedEffect & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.Link;
            }
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                // никогда не просим Проводник удалить исходный файл: переносим ярлыки сами
                if ((e.AllowedEffect & DragDropEffects.Link) != 0) return DragDropEffects.Link;
                if ((e.AllowedEffect & DragDropEffects.Copy) != 0) return DragDropEffects.Copy;
            }
            return DragDropEffects.None;
        }

        public static void HandleDrop(DragEventArgs e, FolderData target, int index)
        {
            if (e.Data.GetDataPresent(Fmt))
            {
                string[] ids = ((e.Data.GetData(Fmt) as string) ?? "").Split('|');
                if (ids.Length != 2) return;
                var src = Data.Folders.FirstOrDefault(x => x.Id == ids[0]);
                var it = src == null ? null : src.Items.FirstOrDefault(x => x.Id == ids[1]);
                if (it == null) return;
                internalDropDone = true;
                int old = src.Items.IndexOf(it);
                src.Items.Remove(it);
                if (src == target && index > old) index--;
                if (index < 0 || index > target.Items.Count) index = target.Items.Count;
                target.Items.Insert(index, it);
                if (src != target) FolderChanged(src);
                FolderChanged(target);
                return;
            }
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths == null) return;
                // переносим сразу после того, как Проводник закончит перетаскивание — иначе значок «висит» на столе
                var t = new System.Windows.Forms.Timer { Interval = 1 };
                t.Tick += (s, ev) => { t.Dispose(); AddPaths(target, paths, index); };
                t.Start();
            }
        }

        public static void DragFromFolder(FolderData f, ItemData it, Control source, Rectangle from)
        {
            var data = new DataObject();
            data.SetData(Fmt, f.Id + "|" + it.Id);
            if (Exists(it.Path)) data.SetData(DataFormats.FileDrop, new[] { it.Path });
            internalDropDone = false;
            // своё (перенесённое со стола) можно вернуть на рабочий стол; чужой файл — только как ярлык, сам файл не трогаем
            var allowed = it.Owned ? (DragDropEffects.Move | DragDropEffects.Copy) : DragDropEffects.Link;

            DragGhost ghost = null;
            try { ghost = new DragGhost(it); } catch (Exception ex) { Log.Error("Ghost", ex); }
            GiveFeedbackEventHandler fb = (s, e) => { e.UseDefaultCursors = true; if (ghost != null) ghost.Follow(); };
            QueryContinueDragEventHandler qc = (s, e) => { if (ghost != null) ghost.Follow(); };
            source.GiveFeedback += fb;
            source.QueryContinueDrag += qc;
            DragDropEffects result = DragDropEffects.None;
            try { result = source.DoDragDrop(data, allowed); }
            catch (Exception ex) { Log.Error("DoDragDrop", ex); }
            finally
            {
                source.GiveFeedback -= fb;
                source.QueryContinueDrag -= qc;
                if (ghost != null) ghost.Close();
            }

            if (internalDropDone) return;
            bool removed = it.Owned ? !Exists(it.Path) : result == DragDropEffects.Link;
            if (removed && it.Owned) RestoreOriginalName(it);
            if (removed) { f.Items.Remove(it); FolderChanged(f); }
            else if (it.Owned)
            {
                // Проводник иногда переносит файл чуть позже — проверим ещё раз
                var t = new System.Windows.Forms.Timer { Interval = 1500 };
                t.Tick += (s, e) => { t.Dispose(); if (!Exists(it.Path) && f.Items.Remove(it)) { RestoreOriginalName(it); FolderChanged(f); } };
                t.Start();
            }
        }

        /// файл с укороченным в хранилище именем вытащили на рабочий стол — возвращаем ему настоящее имя
        static void RestoreOriginalName(ItemData it)
        {
            if (string.IsNullOrEmpty(it.OriginalName)) return;
            try
            {
                string onDesk = Path.Combine(Store.UserDesktop, Path.GetFileName(it.Path));
                if (!Exists(onDesk)) return;
                string wanted = Store.Unique(Path.Combine(Store.UserDesktop, it.OriginalName));
                bool dir = IsDir(onDesk);
                if (Native.Move(onDesk, wanted, dir) == 0) { Native.NotifyRemoved(onDesk, dir); Native.NotifyCreated(wanted, dir); }
            }
            catch (Exception ex) { Log.Error("Имя", ex); }
        }

        /* ---------- настройки ---------- */
        public static void ApplyLook()
        {
            foreach (var w in Widgets.Values)
            {
                w.Bounds = new Rectangle(w.Folder.X, w.Folder.Y, FolderWidget.W, FolderWidget.H);
                w.Render();
            }
            if (Panel != null && !Panel.IsDisposed) Panel.Close();
            Save();
        }

        public static void Exit()
        {
            Save();
            if (Panel != null && !Panel.IsDisposed) Panel.Close();
            tray.Visible = false;
            Application.Exit();
        }

        public static void Uninstall()
        {
            string un = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "Uninstall.exe");
            if (File.Exists(un))
            {
                try { Process.Start(un); return; } catch (Exception ex) { Log.Error("Uninstall", ex); }
            }
            if (!GlassDialog.Confirm(L.S("Удалить Gelass?", "Uninstall Gelass?"),
                    L.S("Всё, что вы перенесли в папки, вернётся на рабочий стол.", "Everything you moved into folders will be put back on the desktop."),
                    L.S("Удалить", "Uninstall"), true)) return;
            Cleanup();
            tray.Visible = false;
            Application.Exit();
        }

        /// вернуть ярлыки на рабочий стол и убрать следы из системы (вызывается и деинсталлятором)
        public static void Cleanup()
        {
            var d = Data ?? Store.Load();
            foreach (var f in d.Folders) foreach (var it in f.Items) ReturnToDesktop(it);
            Sys.RemoveAll();
            // если что-то не удалось вернуть (файл открыт), хранилище не трогаем, чтобы ничего не потерять
            bool itemsLeft = Directory.Exists(Store.ItemsDir) && Directory.EnumerateFileSystemEntries(Store.ItemsDir).Any();
            if (!itemsLeft) { try { Directory.Delete(Store.Dir, true); } catch { } }
            else Log.Write("Не всё вернулось на рабочий стол, файлы оставлены в " + Store.ItemsDir);
        }
    }

    /* ---------- установка, автозапуск, меню рабочего стола ---------- */
    static class Sys
    {
        const string MenuKey = @"Software\Classes\DesktopBackground\Shell\Gelass";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static string Exe { get { return Application.ExecutablePath; } }

        public static void Sync(SettingsData s)
        {
            SetContextMenu(s.ContextMenu);
            SetAutostart(s.Autostart);
        }

        public static void SetContextMenu(bool on)
        {
            try
            {
                if (on)
                {
                    using (var k = Registry.CurrentUser.CreateSubKey(MenuKey))
                    {
                        k.SetValue("MUIVerb", L.S("Создать папку Gelass", "New Gelass folder"));
                        k.SetValue("Icon", "\"" + Exe + "\",0");
                    }
                    using (var c = Registry.CurrentUser.CreateSubKey(MenuKey + @"\command"))
                        c.SetValue("", "\"" + Exe + "\" --new");
                }
                else Registry.CurrentUser.DeleteSubKeyTree(MenuKey, false);
            }
            catch { }
        }

        public static void SetAutostart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue("Gelass", "\"" + Exe + "\" --autostart");
                    else k.DeleteValue("Gelass", false);
                }
            }
            catch { }
        }

        /// то же, что Win+D: показать рабочий стол с папками
        public static void ToggleDesktop()
        {
            try
            {
                Type t = Type.GetTypeFromProgID("Shell.Application");
                object sh = Activator.CreateInstance(t);
                t.InvokeMember("ToggleDesktop", BindingFlags.InvokeMethod, null, sh, null);
                Marshal.FinalReleaseComObject(sh);
                // папки Gelass выходят наверх сразу, вместе с рабочим столом
                foreach (int delay in new[] { 120, 400 })
                {
                    var tm = new System.Windows.Forms.Timer { Interval = delay };
                    tm.Tick += (s, e) => { tm.Dispose(); DesktopLayer.Recheck(); };
                    tm.Start();
                }
            }
            catch (Exception ex) { Log.Error("ToggleDesktop", ex); }
        }

        public static void RemoveAll()
        {
            SetContextMenu(false);
            SetAutostart(false);
        }
    }

    /* ---------- связь со второй копией (пункт меню рабочего стола запускает exe с --new) ---------- */
    class IpcWindow : NativeWindow
    {
        public const string Title = "Gelass.IPC.v1";
        public IpcWindow() { CreateHandle(new CreateParams { Caption = Title, Parent = Native.HWND_MESSAGE }); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_COPYDATA)
            {
                var cds = (Native.COPYDATASTRUCT)Marshal.PtrToStructure(m.LParam, typeof(Native.COPYDATASTRUCT));
                string s = Marshal.PtrToStringUni(cds.lpData, Math.Max(0, cds.cbData / 2 - 1));
                m.Result = (IntPtr)1;
                // выполняем после возврата из SendMessage, чтобы не держать вторую копию
                var t = new System.Windows.Forms.Timer { Interval = 10 };
                t.Tick += (o, e) => { t.Dispose(); App.HandleCommand(s); };
                t.Start();
                return;
            }
            base.WndProc(ref m);
        }
        public static bool Send(string s)
        {
            IntPtr h = Native.FindWindowEx(Native.HWND_MESSAGE, IntPtr.Zero, null, Title);
            if (h == IntPtr.Zero) return false;
            Native.AllowSetForegroundWindow(-1);
            IntPtr mem = Marshal.StringToHGlobalUni(s);
            try
            {
                var cds = new Native.COPYDATASTRUCT { dwData = IntPtr.Zero, cbData = (s.Length + 1) * 2, lpData = mem };
                IntPtr res;
                return Native.SendMessageTimeout(h, Native.WM_COPYDATA, IntPtr.Zero, ref cds, 0x2 /*SMTO_ABORTIFHUNG*/, 4000, out res) != IntPtr.Zero;
            }
            finally { Marshal.FreeHGlobal(mem); }
        }
    }

    static class Log
    {
        public static readonly string File_ = Path.Combine(Store.Dir, "log.txt");
        public static void Write(string s)
        {
            try
            {
                Directory.CreateDirectory(Store.Dir);
                var fi = new FileInfo(File_);
                if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
                File.AppendAllText(File_, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + s + Environment.NewLine);
            }
            catch { }
        }
        public static void Error(string where, Exception ex) { Write("ОШИБКА [" + where + "] " + ex); }

        static bool shown;
        public static void Fatal(string where, Exception ex)
        {
            Error(where, ex);
            if (shown) return;
            shown = true;
            if (App.Panel != null) App.Panel.HoldOpen++;   // окно с ошибкой не должно закрывать папку
            try
            {
                MessageBox.Show(L.S("В Gelass произошла ошибка, программа может работать не полностью.", "Gelass ran into a problem and may not be working fully.") + "\n\n" +
                    ex.GetType().Name + ": " + ex.Message + "\n\n" + L.S("Подробности записаны в файл:", "Details have been saved to:") + "\n" + File_,
                    L.S("Gelass — ошибка", "Gelass — error"), MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageBoxOptions.DefaultDesktopOnly);
            }
            catch { }
            if (App.Panel != null) App.Panel.HoldOpen--;
            shown = false;
        }
    }

    /// перенос данных и уборка за первой версией («Папки» / GlassFolders)
    static class Legacy
    {
        public static void Migrate()
        {
            try
            {
                foreach (var p in Process.GetProcessesByName("GlassFolders"))
                    try { p.Kill(); p.WaitForExit(2000); } catch { }
                string oldDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GlassFolders");
                string oldData = Path.Combine(oldDir, "data.xml");
                string newData = Path.Combine(Store.Dir, "data.xml");
                if (File.Exists(oldData) && !File.Exists(newData))
                {
                    Directory.CreateDirectory(Store.Dir);
                    string text = File.ReadAllText(oldData);
                    string oldItems = Path.Combine(oldDir, "Items");
                    if (Directory.Exists(oldItems))
                    {
                        Directory.CreateDirectory(Store.ItemsDir);
                        foreach (var f in Directory.GetFiles(oldItems))
                            try { File.Move(f, Path.Combine(Store.ItemsDir, Path.GetFileName(f))); } catch { }
                        text = text.Replace(oldItems, Store.ItemsDir);
                    }
                    File.WriteAllText(newData, text);
                    Log.Write("Перенесены данные первой версии");
                }
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\DesktopBackground\Shell\GlassFolders", false);
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                    if (k != null) k.DeleteValue("GlassFolders", false);
                string oldLnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Папки.lnk");
                if (File.Exists(oldLnk)) File.Delete(oldLnk);
            }
            catch (Exception ex) { Log.Error("Legacy", ex); }
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            try { Native.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Log.Fatal("UI", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Fatal("Domain", e.ExceptionObject as Exception ?? new Exception("unknown error"));

            string cmd = string.Join(" ", args);
            if (args.Contains("--cleanup"))
            {
                // вызывается деинсталлятором: закрыть работающую копию, вернуть ярлыки, убрать записи
                IpcWindow.Send("--quit");
                using (var m = new Mutex(false, "Gelass.SingleInstance.v1"))
                    try { m.WaitOne(5000); } catch (AbandonedMutexException) { }
                try { App.Cleanup(); } catch (Exception ex) { Log.Error("Cleanup", ex); }
                return;
            }
            if (args.Contains("--quit"))
            {
                // установщик перед обновлением: просим закрыться и ждём, пока файл освободится
                if (IpcWindow.Send("--quit"))
                    using (var m = new Mutex(false, "Gelass.SingleInstance.v1"))
                        try { if (m.WaitOne(8000)) m.ReleaseMutex(); } catch (AbandonedMutexException) { try { m.ReleaseMutex(); } catch { } }
                return;
            }
            bool created;
            var mutex = new Mutex(true, "Gelass.SingleInstance.v1", out created);
            if (!created)
            {
                // программа уже работает — просим её показать окно (или создать папку)
                for (int i = 0; i < 20 && !IpcWindow.Send(cmd); i++) Thread.Sleep(150);
                return;
            }
            try
            {
                App.Run(args);
            }
            catch (Exception ex)
            {
                Log.Fatal("Запуск", ex);
            }
            GC.KeepAlive(mutex);
        }
    }
}
