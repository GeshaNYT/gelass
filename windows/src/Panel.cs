using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace GlassFolders
{
    /// раскрытая папка — полупрозрачная панель как на телефоне
    class FolderPanel : LayeredWindow
    {
        public readonly FolderData Folder;
        readonly Rectangle originRect;   // откуда «вырастает» панель (значок папки)
        Backdrop backdrop;
        Bitmap frame;
        int hoverIndex = -1, slot = -1, scroll;
        string dragId;                                    // программа, которую сейчас тащат из этой папки
        readonly Dictionary<string, PointF> pos = new Dictionary<string, PointF>();   // текущее (анимированное) место значков
        Timer anim;
        bool titleHover, pressed, closing, swallowUp, textMenuPending, opening;
        // переименование прямо в стекле: null — нет, "" — название папки, иначе Id программы
        string editId, editText = "";
        int caret;
        int anchor;                 // второй конец выделения (выделено от anchor до caret)
        bool caretOn, dragSel;
        bool HasSel { get { return anchor != caret; } }
        int SelStart { get { return Math.Min(anchor, caret); } }
        int SelLen { get { return Math.Abs(anchor - caret); } }
        string SelText { get { return HasSel ? editText.Substring(SelStart, SelLen) : ""; } }
        void SelectAll() { anchor = 0; caret = editText.Length; }
        void Collapse(int pos) { caret = anchor = Math.Max(0, Math.Min(pos, editText.Length)); }
        void DeleteSel() { if (!HasSel) return; int st = SelStart; editText = editText.Remove(st, SelLen); Collapse(st); }
        static bool Ws(char c) { return char.IsWhiteSpace(c) || char.IsPunctuation(c); }
        int WordLeft(int i) { while (i > 0 && Ws(editText[i - 1])) i--; while (i > 0 && !Ws(editText[i - 1])) i--; return i; }
        int WordRight(int i) { int n = editText.Length; while (i < n && !Ws(editText[i])) i++; while (i < n && Ws(editText[i])) i++; return i; }
        Timer blink;
        Timer awayTimer;
        DesktopLayer.ForeignWatch away;
        RectangleF editRect, clearRect, titleHit;
        Point pressPt;
        public int HoldOpen;             // >0 — не закрываться при потере фокуса (диалоги, переименование)

        const int Cols = 4, MaxRows = 4;

        public FolderPanel(FolderData f, Rectangle origin)
        {
            Folder = f;
            originRect = origin;
            AllowDrop = true;
            KeyPreview = true;
            TopMost = true;
        }

        float S { get { return App.S; } }
        float CellW { get { return 104 * S; } }
        float CellH { get { return 104 * S; } }
        float Pad { get { return 20 * S; } }
        float TitleH { get { return 46 * S; } }
        float Gap { get { return 10 * S; } }
        float Margin_ { get { return 18 * S; } }
        int Rows { get { return Math.Max(1, (Folder.Items.Count + Cols - 1) / Cols); } }
        int VisRows { get { return Math.Min(MaxRows, Rows); } }
        int MaxScroll { get { return (int)Math.Max(0, (Rows - VisRows) * CellH); } }
        float PanelW { get { return Pad * 2 + Cols * CellW; } }
        float PanelH { get { return Pad * 2 + VisRows * CellH; } }
        int WinW { get { return (int)(PanelW + Margin_ * 2); } }
        int WinH { get { return (int)(TitleH + Gap + PanelH + Margin_ * 2); } }
        RectangleF TitleRect { get { return new RectangleF(Margin_ + PanelW * 0.15f, Margin_, PanelW * 0.7f, TitleH); } }
        RectangleF PanelRect { get { return new RectangleF(Margin_, Margin_ + TitleH + Gap, PanelW, PanelH); } }

        /* ---------- раскладка значков: как на телефоне, соседи плавно раздвигаются ---------- */
        List<ItemData> VisibleItems() { return Folder.Items.Where(i => i.Id != dragId).ToList(); }
        PointF Target(int disp) { return new PointF((disp % Cols) * CellW, (disp / Cols) * CellH); }
        RectangleF CellAt(PointF q) { var pr = PanelRect; return new RectangleF(pr.X + Pad + q.X, pr.Y + Pad + q.Y - scroll, CellW, CellH); }

        /// цели для всех видимых значков; true — кому-то ещё нужно доехать
        bool UpdateTargets(bool step)
        {
            var vis = VisibleItems();
            bool moving = false;
            for (int j = 0; j < vis.Count; j++)
            {
                var t = Target(slot >= 0 && j >= slot ? j + 1 : j);
                PointF cur;
                if (!pos.TryGetValue(vis[j].Id, out cur)) { pos[vis[j].Id] = t; continue; }
                float dx = t.X - cur.X, dy = t.Y - cur.Y;
                if (Math.Abs(dx) < 0.6f && Math.Abs(dy) < 0.6f) { pos[vis[j].Id] = t; continue; }
                moving = true;
                if (step) pos[vis[j].Id] = new PointF(cur.X + dx * 0.32f, cur.Y + dy * 0.32f);
            }
            return moving;
        }
        void Animate()
        {
            if (!UpdateTargets(false)) return;
            if (anim == null)
            {
                anim = new Timer { Interval = 15 };
                anim.Tick += (s, e) =>
                {
                    if (IsDisposed || closing) { anim.Dispose(); anim = null; return; }
                    bool more = UpdateTargets(true);
                    RenderFrame(); Present(frame, Left, Top);
                    if (!more) { anim.Dispose(); anim = null; }
                };
                anim.Start();
            }
        }

        RectangleF CellRect(int i)
        {
            var it = Folder.Items[i];
            PointF q;
            if (!pos.TryGetValue(it.Id, out q)) q = Target(i);
            return CellAt(q);
        }

        /* ---------- открытие и закрытие ---------- */
        public void Open(bool renameTitle)
        {
            var scr = Screen.FromRectangle(originRect);
            backdrop = new Backdrop(scr.Bounds);
            backdrop.Clicked += () => Close();
            backdrop.Show();
            backdrop.FadeIn(0.28);

            var wa = scr.WorkingArea;
            int x = originRect.X + originRect.Width / 2 - WinW / 2;
            int y = originRect.Y + originRect.Height / 2 - WinH / 2;
            x = Math.Max(wa.Left, Math.Min(x, wa.Right - WinW));
            y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - WinH));
            Bounds = new Rectangle(x, y, WinW, WinH);
            var before = new DesktopLayer.ForeignWatch();
            Show();
            BringToFront();
            Native.SetForegroundWindow(Handle);
            Activate();
            AnimateIn(renameTitle);
            // открылось чужое окно (снимок экрана по Win+Shift+S, другая программа) — закрываем папку,
            // даже если Windows не сообщила о потере фокуса, чтобы она не оставалась поверх и не нажималась
            away = before;
            awayTimer = new Timer { Interval = 120 };
            awayTimer.Tick += (s, e) =>
            {
                if (IsDisposed || closing) return;
                if (away.SwitchedAway()) { Commit(true); Close(); }
            };
            awayTimer.Start();
        }

        void AnimateIn(bool renameTitle)
        {
            RenderFrame();
            var full = frame;
            float ox = originRect.X + originRect.Width / 2f - Left, oy = originRect.Y + originRect.Height / 2f - Top;
            int step = 0; const int steps = 9;
            var t = new Timer { Interval = 14 };
            t.Tick += (s, e) =>
            {
                step++;
                if (IsDisposed || closing) { t.Dispose(); opening = false; return; }
                if (step >= steps) { t.Dispose(); opening = false; Repaint(); if (renameTitle) BeginRenameTitle(); return; }
                float k = step / (float)steps;
                float ease = 1 - (1 - k) * (1 - k) * (1 - k);
                float sc = 0.35f + 0.65f * ease;
                using (var b = new Bitmap(WinW, WinH, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = Gfx.Prepare(b))
                    {
                        g.TranslateTransform(ox, oy);
                        g.ScaleTransform(sc, sc);
                        g.TranslateTransform(-ox, -oy);
                        g.DrawImage(full, 0, 0, WinW, WinH);
                    }
                    Present(b, Left, Top, (byte)(255 * Math.Min(1f, ease * 1.4f)));
                }
            };
            using (var blank = new Bitmap(WinW, WinH)) Present(blank, Left, Top, 0);
            opening = true;
            t.Start();
        }

        /// меню закрылось: если пользователь ушёл в другое окно (снимок экрана, другая программа) — закрываем и папку,
        /// а не вытаскиваем её обратно наверх, иначе она окажется поверх снимка экрана и будет нажиматься
        void AfterMenu()
        {
            HoldOpen--;
            if (IsDisposed || closing) return;
            if (away != null && away.SwitchedAway()) { Commit(true); Close(); return; }
            Native.SetForegroundWindow(Handle);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Commit(true);
            closing = true;
            if (backdrop != null && !backdrop.IsDisposed) backdrop.Close();
            base.OnFormClosing(e);
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (frame != null) { frame.Dispose(); frame = null; }
            if (anim != null) { anim.Dispose(); anim = null; }
            if (blink != null) { blink.Dispose(); blink = null; }
            if (awayTimer != null) { awayTimer.Dispose(); awayTimer = null; }
            base.OnFormClosed(e);
            App.PanelClosed(this);
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || closing || HoldOpen > 0) return;
                if (Form.ActiveForm == this) return;
                Commit(true);
                Close();
            }));
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (editId != null) return;
            if (e.KeyCode == Keys.Escape) Close();
            else if (e.KeyCode == Keys.F2) BeginRenameTitle();
        }

        /* ---------- отрисовка ---------- */
        public void Refresh_()
        {
            if (IsDisposed) return;
            scroll = Math.Max(0, Math.Min(scroll, MaxScroll));
            if (Width != WinW || Height != WinH)
            {
                // число рядов изменилось — меняем размер, оставаясь на экране
                var wa = Screen.FromRectangle(Bounds).WorkingArea;
                int x = Left - (WinW - Width) / 2, y = Top - (WinH - Height) / 2;
                x = Math.Max(wa.Left, Math.Min(x, wa.Right - WinW));
                y = Math.Max(wa.Top, Math.Min(y, wa.Bottom - WinH));
                Bounds = new Rectangle(x, y, WinW, WinH);
            }
            Repaint();
        }

        void Repaint()
        {
            if (IsDisposed || closing) return;
            RenderFrame();
            if (opening) return;            // пока папка раскрывается, кадры рисует анимация — иначе мигнёт
            Present(frame, Left, Top);
            Animate();
        }

        void RenderFrame()
        {
            if (frame != null && (frame.Width != WinW || frame.Height != WinH)) { frame.Dispose(); frame = null; }
            if (frame == null) frame = new Bitmap(WinW, WinH, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            float s = S;
            int op = App.Data.Settings.Opacity;
            using (var g = Gfx.Prepare(frame))
            {
                g.Clear(Color.Transparent);   // пустые поля вокруг стекла пропускают клик насквозь (к затемнению — оно закрывает папку)

                // заголовок — нажмите, чтобы переименовать
                var tr = TitleRect;
                using (var f = new Font("Segoe UI Semibold", 25 * s, GraphicsUnit.Pixel))
                {
                    if (editId == "") EditField(g, tr, f, 40 * s);
                    else
                    {
                        // нажимается только само название, а не пустое место рядом
                        float nw = Math.Min(tr.Width, g.MeasureString(Folder.Name, f).Width + 24 * s);
                        titleHit = new RectangleF(tr.X + (tr.Width - nw) / 2, tr.Y + 4 * s, nw, tr.Height - 8 * s);
                        Gfx.Fill(g, titleHit, 12 * s, Color.FromArgb(titleHover ? 40 : 1, 255, 255, 255));
                        using (var sf = Gfx.Center(false))
                        {
                            sf.LineAlignment = StringAlignment.Center;
                            Gfx.Label(g, Folder.Name, f, tr, sf);
                        }
                    }
                }

                // стеклянная панель с мягкой тенью
                var pr = PanelRect;
                float rad = 32 * s;
                for (int i = 6; i >= 1; i--)
                {
                    var sr = pr; sr.Inflate(i * 2 * s, i * 2 * s); sr.Offset(0, 4 * s);
                    Gfx.Fill(g, sr, rad + i * 2 * s, Color.FromArgb(7, 0, 0, 0));
                }
                Gfx.Fill(g, pr, rad, Color.FromArgb(op, 28, 29, 36));
                using (var p = Gfx.Round(pr, rad))
                using (var br = new System.Drawing.Drawing2D.LinearGradientBrush(pr, Color.FromArgb(30, 255, 255, 255), Color.FromArgb(4, 255, 255, 255), 90f))
                    g.FillPath(br, p);
                Gfx.Stroke(g, pr, rad, Color.FromArgb(70, 255, 255, 255), 1.2f * s);

                using (var clip = Gfx.Round(pr, rad))
                {
                    g.SetClip(clip);
                    if (Folder.Items.Count == 0)
                    {
                        using (var f = new Font("Segoe UI", 14 * s, GraphicsUnit.Pixel))
                        using (var sf = Gfx.Center(true))
                        {
                            sf.LineAlignment = StringAlignment.Center;
                            var hr = pr; hr.Inflate(-Pad, -Pad);
                            Gfx.Label(g, L.S("Папка пуста\nПеретащите сюда значки с рабочего стола\nили программы из Проводника", "This folder is empty\nDrag items here from your desktop\nor programs from File Explorer"), f, hr, sf, 200);
                        }
                    }
                    using (var f = new Font("Segoe UI", 12.4f * s, GraphicsUnit.Pixel))
                    using (var sf = Gfx.Center(true))
                    {
                        UpdateTargets(false);
                        for (int i = 0; i < Folder.Items.Count; i++)
                        {
                            var it = Folder.Items[i];
                            if (it.Id == dragId) continue;     // её значок сейчас «в руке» у курсора
                            var c = CellRect(i);
                            if (c.Bottom < pr.Top || c.Top > pr.Bottom) continue;
                            bool missing = !it.Owned && !System.IO.File.Exists(it.Path) && !System.IO.Directory.Exists(it.Path);
                            int a = missing ? 140 : 255;
                            if (i == hoverIndex && dragId == null && slot < 0)
                                Gfx.Fill(g, new RectangleF(c.X + 4 * s, c.Y + 2 * s, c.Width - 8 * s, c.Height - 4 * s), 14 * s, Color.FromArgb(pressed ? 55 : 32, 255, 255, 255));
                            float isz = 54 * s;
                            var ir = new RectangleF(c.X + (c.Width - isz) / 2, c.Y + 9 * s, isz, isz);
                            Gfx.AppIcon(g, it, ir, a);
                            if (editId == it.Id) EditField(g, new RectangleF(c.X - 8 * s, ir.Bottom + 3 * s, c.Width + 16 * s, 26 * s), f, 24 * s);
                            else Gfx.Label(g, it.Name, f, new RectangleF(c.X + 4 * s, ir.Bottom + 6 * s, c.Width - 8 * s, 34 * s), sf, a);
                        }
                    }
                    g.ResetClip();
                }

                // полоса прокрутки
                if (MaxScroll > 0)
                {
                    float trackH = pr.Height - rad * 2;
                    float thumbH = Math.Max(24 * s, trackH * VisRows / Rows);
                    float ty = pr.Top + rad + (trackH - thumbH) * scroll / MaxScroll;
                    Gfx.Fill(g, new RectangleF(pr.Right - 9 * s, ty, 4 * s, thumbH), 2 * s, Color.FromArgb(110, 255, 255, 255));
                }
            }
        }

        /* ---------- мышь ---------- */
        int HitItem(Point p)
        {
            if (!PanelRect.Contains(p)) return -1;
            for (int i = 0; i < Folder.Items.Count; i++)
            {
                if (Folder.Items[i].Id == dragId) continue;
                var c = CellRect(i);
                c.Inflate(-4 * S, -2 * S);
                if (c.Contains(p)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (pressed && hoverIndex >= 0 && (Math.Abs(e.X - pressPt.X) > 6 || Math.Abs(e.Y - pressPt.Y) > 6))
            {
                pressed = false;
                int idx = hoverIndex;
                hoverIndex = -1;
                StartDrag(idx);
                return;
            }
            if (editId != null)
            {
                if (dragSel && (MouseButtons & MouseButtons.Left) != 0)
                {
                    int pos = CaretFromX(e.X);
                    if (pos != caret) { caret = pos; caretOn = true; Repaint(); }
                    return;
                }
                Cursor = editRect.Contains(e.Location) && !clearRect.Contains(e.Location) ? Cursors.IBeam : Cursors.Default;
                return;
            }
            int h = HitItem(e.Location);
            bool th = titleHit.Contains(e.Location);
            if (h != hoverIndex || th != titleHover) { hoverIndex = h; titleHover = th; Repaint(); }
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            if (hoverIndex != -1 || titleHover) { hoverIndex = -1; titleHover = false; pressed = false; Repaint(); }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (editId != null)
            {
                if (e.Button == MouseButtons.Right && editRect.Contains(e.Location)) { textMenuPending = true; swallowUp = true; return; }
                if (editRect.Contains(e.Location))
                {
                    if (clearRect.Contains(e.Location)) { editText = ""; Collapse(0); }
                    else
                    {
                        int pos = CaretFromX(e.X);
                        if (e.Clicks >= 2)
                        {
                            // двойной щелчок — выделить слово
                            int st = pos, en = pos, n = editText.Length;
                            while (st > 0 && !Ws(editText[st - 1])) st--;
                            while (en < n && !Ws(editText[en])) en++;
                            anchor = st; caret = en;
                        }
                        else if ((ModifierKeys & Keys.Shift) != 0) caret = pos;   // Shift + щелчок — расширить выделение
                        else Collapse(pos);
                        dragSel = e.Clicks < 2;      // можно протянуть мышью
                        Capture = true;
                    }
                    caretOn = true;
                    swallowUp = true;
                    Repaint();
                    return;
                }
                Commit(true);
                swallowUp = true;
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            pressed = true;
            pressPt = e.Location;
            hoverIndex = HitItem(e.Location);
            Repaint();
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (swallowUp)
            {
                swallowUp = false; pressed = false;
                if (dragSel) { dragSel = false; Capture = false; }
                if (textMenuPending) { textMenuPending = false; TextMenu(); }
                return;
            }
            bool wasPressed = pressed;
            pressed = false;
            int i = HitItem(e.Location);
            if (e.Button == MouseButtons.Right)
            {
                // у каждого места своё меню
                if (i >= 0) ItemMenu(Folder.Items[i]);
                else if (titleHit.Contains(e.Location)) TitleMenu();
                else if (PanelRect.Contains(e.Location)) PanelMenu();
                return;
            }
            if (e.Button != MouseButtons.Left || !wasPressed) return;
            if (i >= 0) { var it = Folder.Items[i]; Close(); App.Launch(it); return; }
            if (titleHit.Contains(e.Location)) { BeginRenameTitle(); return; }
            if (!PanelRect.Contains(e.Location)) { Close(); return; }
            Repaint();
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (MaxScroll == 0) return;
            scroll = Math.Max(0, Math.Min(MaxScroll, scroll - Math.Sign(e.Delta) * (int)(CellH / 2)));
            hoverIndex = HitItem(PointToClient(Cursor.Position));
            Repaint();
        }

        void ItemMenu(ItemData it)
        {
            HoldOpen++;
            var m = Menus.Make(
                Menus.Item(Menus.IcOpen, L.S("Открыть", "Open"), () => { Close(); App.Launch(it); }),
                Menus.Item(Menus.IcRename, L.S("Переименовать", "Rename"), () => BeginRenameItem(it)),
                Menus.Item(Menus.IcLocation, L.S("Показать расположение файла", "Show file location"), () => { Close(); App.Reveal(it); }),
                Menus.Sep(),
                Menus.Item(it.Owned ? Menus.IcDesktop : Menus.IcRemove, it.Owned ? L.S("Вернуть на рабочий стол", "Move back to desktop") : L.S("Убрать из папки", "Remove from folder"), () => App.RemoveItem(Folder, it), !it.Owned));
            m.Closed += (s, e) => BeginInvoke(new Action(AfterMenu));
            m.Show(Cursor.Position);
        }
        void ShowMenu(GlassMenu m)
        {
            HoldOpen++;
            m.Closed += (s, e) => BeginInvoke(new Action(AfterMenu));
            m.Show(Cursor.Position);
        }

        void TitleMenu()
        {
            ShowMenu(Menus.Make(
                Menus.Item(Menus.IcRename, L.S("Переименовать папку", "Rename folder"), BeginRenameTitle),
                Menus.Sep(),
                Menus.Item(Menus.IcDelete, L.S("Удалить папку", "Delete folder"), () => { Close(); App.DeleteFolder(Folder); }, true)));
        }

        /// меню поля ввода — как у обычного текстового поля
        void TextMenu()
        {
            if (editId == null) return;
            bool has = HasSel, any = editText.Length > 0 && SelLen < editText.Length;
            bool canPaste = false;
            try { canPaste = Clipboard.ContainsText(); } catch { }
            Action after = () => { caretOn = true; if (blink != null) { blink.Stop(); blink.Start(); } Repaint(); };
            ShowMenu(Menus.Make(
                Menus.Item(Menus.IcCut, L.S("Вырезать", "Cut"), () => { try { Clipboard.SetText(SelText); } catch { } DeleteSel(); after(); }, false, has),
                Menus.Item(Menus.IcCopy, L.S("Копировать", "Copy"), () => { try { Clipboard.SetText(SelText); } catch { } after(); }, false, has),
                Menus.Item(Menus.IcPaste, L.S("Вставить", "Paste"), () => { try { Insert(Clipboard.GetText() ?? ""); } catch { } after(); }, false, canPaste),
                Menus.Sep(),
                Menus.Item(Menus.IcSelectAll, L.S("Выделить всё", "Select all"), () => { SelectAll(); after(); }, false, any)));
        }

        void PanelMenu()
        {
            HoldOpen++;
            var m = Menus.Make(
                Menus.Item(Menus.IcFiles, L.S("Добавить файлы и программы…", "Add files and programs…"), () => App.AddProgramsDialog(Folder)),
                Menus.Item(Menus.IcFolder, L.S("Добавить папки…", "Add folders…"), () => App.AddFolderDialog(Folder)),
                Menus.Item(Menus.IcRename, L.S("Переименовать папку", "Rename folder"), BeginRenameTitle),
                Menus.Sep(),
                Menus.Item(Menus.IcDelete, L.S("Удалить папку", "Delete folder"), () => { Close(); App.DeleteFolder(Folder); }, true));
            m.Closed += (s, e) => BeginInvoke(new Action(AfterMenu));
            m.Show(Cursor.Position);
        }

        /* ---------- переименование прямо в стекле, как на телефоне ---------- */
        public void BeginRenameTitle() { BeginEdit("", Folder.Name); }
        void BeginRenameItem(ItemData it) { BeginEdit(it.Id, it.Name); }

        void BeginEdit(string id, string text)
        {
            if (IsDisposed) return;
            if (editId != null) Commit(true);
            editId = id; editText = text ?? ""; SelectAll(); caretOn = true; dragSel = false;
            titleHover = false; hoverIndex = -1;
            if (blink == null)
            {
                blink = new Timer { Interval = 530 };
                blink.Tick += (s, e) => { if (editId == null || IsDisposed) return; caretOn = !caretOn; Repaint(); };
            }
            blink.Start();
            try { Native.SetForegroundWindow(Handle); } catch { }
            Activate();
            Repaint();
        }

        void Commit(bool ok)
        {
            if (editId == null) return;
            string id = editId, t = editText.Trim();
            editId = null;
            if (blink != null) blink.Stop();
            Cursor = Cursors.Default;
            if (ok && t.Length > 0)
            {
                if (id == "") Folder.Name = t;
                else { var it = Folder.Items.FirstOrDefault(x => x.Id == id); if (it != null) it.Name = t; }
                App.FolderChanged(Folder);
            }
            if (!IsDisposed && !closing) Repaint();
        }

        static readonly StringFormat Typo = MakeTypo();
        static StringFormat MakeTypo()
        {
            var sf = (StringFormat)StringFormat.GenericTypographic.Clone();
            sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
            return sf;
        }
        float editTextX;           // где начинается текст в поле (для курсора и кликов)
        string editFontName; float editFontSize; FontStyle editFontStyle;   // параметры шрифта поля (сам шрифт после отрисовки закрывается)

        float TextW(Graphics g, string t, Font f) { return t.Length == 0 ? 0 : g.MeasureString(t, f, PointF.Empty, Typo).Width; }

        /// светлое стеклянное поле с текстом, выделением, мигающим курсором и кнопкой очистки
        void EditField(Graphics g, RectangleF area, Font f, float h)
        {
            float s = S;
            editFontName = f.Name; editFontSize = f.Size; editFontStyle = f.Style;
            float padX = 14 * s, clr = h * 0.62f;
            float tw = TextW(g, editText, f);
            // поле широкое, чтобы по нему было легко попасть (а не только по самому тексту)
            float minW = editId == "" ? area.Width * 0.8f : area.Width;
            float side = padX + clr + 4 * s;            // одинаковый отступ слева и справа — текст ровно по центру
            float w = Math.Min(area.Width, Math.Max(minW, tw + side * 2));
            var r = new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
            editRect = r;
            Gfx.Fill(g, r, h / 2, Color.FromArgb(52, 255, 255, 255));
            Gfx.Fill(g, r, h / 2, Color.FromArgb(40, 20, 22, 30));
            Gfx.Stroke(g, r, h / 2, Color.FromArgb(210, 64, 156, 255), 1.6f * s);

            var textArea = new RectangleF(r.X + side, r.Y, Math.Max(10 * s, r.Width - side * 2), r.Height);
            float tx = tw <= textArea.Width ? textArea.X + (textArea.Width - tw) / 2 : textArea.Right - tw;
            editTextX = tx;
            float lineH = f.GetHeight(g);
            float ty = r.Y + (r.Height - lineH) / 2;
            var oldClip = g.Clip;
            g.SetClip(textArea);
            if (HasSel)
            {
                float x1 = tx + TextW(g, editText.Substring(0, SelStart), f);
                float x2 = tx + TextW(g, editText.Substring(0, SelStart + SelLen), f);
                Gfx.Fill(g, new RectangleF(x1 - 1 * s, ty + 1 * s, x2 - x1 + 2 * s, lineH - 2 * s), 3 * s, Color.FromArgb(150, 10, 132, 255));
            }
            using (var br = new SolidBrush(Color.White)) g.DrawString(editText, f, br, tx, ty, Typo);
            if (caretOn && !HasSel)
            {
                float cx = tx + TextW(g, editText.Substring(0, Math.Min(caret, editText.Length)), f);
                using (var pen = new Pen(Color.White, Math.Max(1.2f, 1.6f * s)))
                    g.DrawLine(pen, cx, ty + lineH * 0.12f, cx, ty + lineH * 0.88f);
            }
            g.Clip = oldClip;

            // кнопка «×» — очистить
            clearRect = new RectangleF(r.Right - padX * 0.6f - clr, r.Y + (r.Height - clr) / 2, clr, clr);
            using (var br = new SolidBrush(Color.FromArgb(editText.Length > 0 ? 120 : 50, 255, 255, 255))) g.FillEllipse(br, clearRect);
            float d = clr * 0.2f, cx2 = clearRect.X + clr / 2, cy2 = clearRect.Y + clr / 2;
            using (var pen = new Pen(Color.FromArgb(220, 28, 29, 36), Math.Max(1.2f, 1.5f * s)))
            {
                g.DrawLine(pen, cx2 - d, cy2 - d, cx2 + d, cy2 + d);
                g.DrawLine(pen, cx2 + d, cy2 - d, cx2 - d, cy2 + d);
            }
        }

        int CaretFromX(float x)
        {
            if (editFontName == null || frame == null) return editText.Length;
            using (var g = Graphics.FromImage(frame))
            using (var font = new Font(editFontName, editFontSize, editFontStyle, GraphicsUnit.Pixel))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                int best = 0; float bestD = float.MaxValue;
                for (int i = 0; i <= editText.Length; i++)
                {
                    float d = Math.Abs(editTextX + TextW(g, editText.Substring(0, i), font) - x);
                    if (d < bestD) { bestD = d; best = i; }
                }
                return best;
            }
        }

        void Insert(string t)
        {
            int max = editId == "" ? 40 : 60;
            DeleteSel();
            t = t.Replace("\r", "").Replace("\n", " ");
            if (editText.Length + t.Length > max) t = t.Substring(0, Math.Max(0, max - editText.Length));
            editText = editText.Insert(caret, t);
            Collapse(caret + t.Length);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (editId == null) return base.ProcessCmdKey(ref msg, keyData);
            Keys key = keyData & Keys.KeyCode;
            bool ctrl = (keyData & Keys.Control) != 0, shift = (keyData & Keys.Shift) != 0;
            bool handled = true;
            int n = editText.Length;
            switch (key)
            {
                case Keys.Enter: Commit(true); return true;
                case Keys.Escape: Commit(false); return true;
                case Keys.Left:
                {
                    int to = ctrl ? WordLeft(caret) : Math.Max(0, caret - 1);
                    if (shift) caret = to;
                    else if (HasSel && !ctrl) Collapse(SelStart);
                    else Collapse(to);
                    break;
                }
                case Keys.Right:
                {
                    int to = ctrl ? WordRight(caret) : Math.Min(n, caret + 1);
                    if (shift) caret = to;
                    else if (HasSel && !ctrl) Collapse(SelStart + SelLen);
                    else Collapse(to);
                    break;
                }
                case Keys.Home: if (shift) caret = 0; else Collapse(0); break;
                case Keys.End: if (shift) caret = n; else Collapse(n); break;
                case Keys.Back:
                    if (HasSel) DeleteSel();
                    else if (caret > 0) { int st = ctrl ? WordLeft(caret) : caret - 1; editText = editText.Remove(st, caret - st); Collapse(st); }
                    break;
                case Keys.Delete:
                    if (HasSel) DeleteSel();
                    else if (caret < n) { int en = ctrl ? WordRight(caret) : caret + 1; editText = editText.Remove(caret, en - caret); Collapse(caret); }
                    break;
                case Keys.A: if (ctrl) SelectAll(); else handled = false; break;
                case Keys.C: if (ctrl) { try { if (HasSel) Clipboard.SetText(SelText); } catch { } } else handled = false; break;
                case Keys.X: if (ctrl) { try { if (HasSel) Clipboard.SetText(SelText); } catch { } DeleteSel(); } else handled = false; break;
                case Keys.V: if (ctrl) { try { Insert(Clipboard.GetText() ?? ""); } catch { } } else handled = false; break;
                default: handled = false; break;
            }
            if (!handled) return base.ProcessCmdKey(ref msg, keyData);
            caretOn = true;
            if (blink != null) { blink.Stop(); blink.Start(); }
            Repaint();
            return true;
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (editId == null) return;
            if (e.KeyChar >= ' ' && !char.IsControl(e.KeyChar))
            {
                Insert(e.KeyChar.ToString());
                caretOn = true;
                if (blink != null) { blink.Stop(); blink.Start(); }
                Repaint();
            }
            e.Handled = true;
        }

        /* ---------- перетаскивание программ ---------- */
        void StartDrag(int idx)
        {
            if (idx < 0 || idx >= Folder.Items.Count) return;
            var it = Folder.Items[idx];
            dragId = it.Id;
            HoldOpen++;
            if (backdrop != null && !backdrop.IsDisposed) backdrop.PassThrough(true);   // курсор проходит насквозь — можно бросить на рабочий стол
            Repaint();                                                                   // соседи сдвигаются, закрывая место
            var start = CellRect(idx);
            App.DragFromFolder(Folder, it, this, new Rectangle(Left + (int)start.X, Top + (int)start.Y, (int)start.Width, (int)start.Height));
            HoldOpen--;
            dragId = null;
            slot = -1;
            if (IsDisposed) return;
            if (!Bounds.Contains(Cursor.Position)) { Close(); return; }
            if (backdrop != null && !backdrop.IsDisposed) backdrop.PassThrough(false);
            Native.SetForegroundWindow(Handle);
            Refresh_();
        }

        /// в какое место сетки попадёт значок под курсором (-1 — мимо панели)
        int SlotAt(Point client)
        {
            var pr = PanelRect;
            if (!pr.Contains(client)) return -1;
            int col = Math.Max(0, Math.Min(Cols - 1, (int)((client.X - pr.X - Pad) / CellW)));
            int row = Math.Max(0, (int)((client.Y - pr.Y - Pad + scroll) / CellH));
            return Math.Min(row * Cols + col, VisibleItems().Count);
        }

        protected override void OnDragEnter(DragEventArgs e) { DragUpd(e); DropHelper.Enter(this, e); }
        protected override void OnDragOver(DragEventArgs e) { DragUpd(e); DropHelper.Over(e); }
        void DragUpd(DragEventArgs e)
        {
            e.Effect = App.DropEffectFor(e, null);
            var p = PointToClient(new Point(e.X, e.Y));
            var pr = PanelRect;
            bool scrolled = false;
            if (MaxScroll > 0)
            {
                int old = scroll;
                if (p.Y < pr.Top + 24 * S) scroll = Math.Max(0, scroll - (int)(8 * S));
                else if (p.Y > pr.Bottom - 24 * S) scroll = Math.Min(MaxScroll, scroll + (int)(8 * S));
                scrolled = old != scroll;
            }
            int ns = e.Effect == DragDropEffects.None ? -1 : SlotAt(p);
            if (ns != slot || scrolled) { slot = ns; Repaint(); }
        }
        protected override void OnDragLeave(EventArgs e) { DropHelper.Leave(); slot = -1; Repaint(); }
        protected override void OnDragDrop(DragEventArgs e)
        {
            DropHelper.Drop(e);
            var p = PointToClient(new Point(e.X, e.Y));
            int s = SlotAt(p);
            if (s < 0) s = VisibleItems().Count;
            int at = s;
            if (dragId != null)
            {
                int old = Folder.Items.FindIndex(x => x.Id == dragId);
                if (old >= 0 && s >= old) at = s + 1;
                // значок «опускается» с того места, где его отпустили
                var pr = PanelRect;
                pos[dragId] = new PointF(p.X - pr.X - Pad - CellW / 2, p.Y - pr.Y - Pad + scroll - CellH / 3);
            }
            slot = -1;
            App.HandleDrop(e, Folder, at);
            Refresh_();
        }
    }
}
