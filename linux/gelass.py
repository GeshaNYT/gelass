#!/usr/bin/env python3
# Gelass for Linux — glass folders on the desktop, like on a phone.
# © 2026 Geshan Corporation
import os
import sys

# On Wayland, ordinary programs may not place windows on the desktop. Through XWayland they can,
# so prefer X11 when it is available.
if os.environ.get("WAYLAND_DISPLAY") and os.environ.get("DISPLAY") and "GDK_BACKEND" not in os.environ:
    os.environ["GDK_BACKEND"] = "x11"

import json
import math
import shutil
import subprocess
import time
import uuid
from urllib.parse import unquote, urlparse

import gi
gi.require_version("Gtk", "3.0")
gi.require_version("Gdk", "3.0")
gi.require_version("PangoCairo", "1.0")
from gi.repository import Gtk, Gdk, Gio, GLib, GdkPixbuf, Pango, PangoCairo  # noqa: E402
import cairo  # noqa: E402

VERSION = "1.0.0"
APP_ID = "com.geshan.gelass"
COPYRIGHT = "© 2026 Geshan Corporation"

CONFIG_DIR = os.path.join(GLib.get_user_config_dir(), "gelass")
DATA_FILE = os.path.join(CONFIG_DIR, "data.json")
ITEMS_DIR = os.path.join(GLib.get_user_data_dir(), "gelass", "items")
LOG_FILE = os.path.join(CONFIG_DIR, "log.txt")
AUTOSTART_FILE = os.path.join(GLib.get_user_config_dir(), "autostart", "gelass.desktop")
ITEM_TARGET = "GELASS_ITEM"


def log(msg):
    try:
        os.makedirs(CONFIG_DIR, exist_ok=True)
        with open(LOG_FILE, "a", encoding="utf-8") as f:
            f.write(time.strftime("%Y-%m-%d %H:%M:%S ") + msg + "\n")
    except OSError:
        pass


def desktop_dir():
    d = GLib.get_user_special_dir(GLib.UserDirectory.DIRECTORY_DESKTOP)
    if not d or os.path.realpath(d) == os.path.realpath(os.path.expanduser("~")):
        d = os.path.expanduser("~/Desktop")
    return d


def new_id():
    return uuid.uuid4().hex[:12]


# ---------------------------------------------------------------- language
class L:
    ru = False

    @staticmethod
    def system_is_russian():
        for k in ("LANGUAGE", "LC_ALL", "LC_MESSAGES", "LANG"):
            v = os.environ.get(k, "")
            if v:
                return v.lower().startswith("ru")
        return False

    @staticmethod
    def set(lang):
        L.ru = (lang == "ru") if lang in ("ru", "en") else L.system_is_russian()

    @staticmethod
    def s(ru, en):
        return ru if L.ru else en


# ---------------------------------------------------------------- data
def default_data():
    return {"settings": {"opacity": 150, "size": 1, "autostart": True, "language": "", "first_run_done": False},
            "folders": []}


class Store:
    @staticmethod
    def load():
        for path in (DATA_FILE, DATA_FILE + ".prev"):
            try:
                if os.path.exists(path):
                    with open(path, encoding="utf-8") as f:
                        d = json.load(f)
                    base = default_data()
                    base["settings"].update(d.get("settings", {}))
                    base["folders"] = d.get("folders", [])
                    for fo in base["folders"]:
                        fo.setdefault("items", [])
                    return base
            except Exception as e:  # damaged file — keep a copy and try the previous version
                log("settings damaged: %s: %s" % (path, e))
                try:
                    shutil.copy(path, path + ".bad")
                except OSError:
                    pass
        return default_data()

    @staticmethod
    def save(d):
        try:
            os.makedirs(CONFIG_DIR, exist_ok=True)
            tmp = DATA_FILE + ".tmp"
            with open(tmp, "w", encoding="utf-8") as f:
                json.dump(d, f, ensure_ascii=False, indent=1)
            if os.path.exists(DATA_FILE):
                shutil.copy2(DATA_FILE, DATA_FILE + ".prev")
            os.replace(tmp, DATA_FILE)
        except OSError as e:
            log("save failed: %s" % e)

    @staticmethod
    def unique(path):
        if not os.path.lexists(path):
            return path
        base, ext = os.path.splitext(path)
        if os.path.isdir(path):
            base, ext = path, ""
        n = 2
        while os.path.lexists("%s (%d)%s" % (base, n, ext)):
            n += 1
        return "%s (%d)%s" % (base, n, ext)

    @staticmethod
    def on_desktop(path):
        try:
            return os.path.dirname(os.path.abspath(path.rstrip("/"))) == os.path.abspath(desktop_dir())
        except Exception:
            return False


def display_name(path):
    if path.endswith(".desktop"):
        try:
            info = Gio.DesktopAppInfo.new_from_filename(path)
            if info:
                return info.get_display_name() or info.get_name()
        except Exception:
            pass
    name = os.path.basename(path.rstrip("/"))
    if os.path.isdir(path) or name.startswith("."):
        return name
    stem, ext = os.path.splitext(name)
    return stem if stem else name


# ---------------------------------------------------------------- icons
_icon_cache = {}


def item_icon(path, size):
    key = (path, size)
    if key in _icon_cache:
        return _icon_cache[key]
    pb = None
    theme = Gtk.IconTheme.get_default()
    try:
        if path.endswith(".desktop"):
            info = Gio.DesktopAppInfo.new_from_filename(path)
            if info and info.get_icon():
                ii = theme.lookup_by_gicon(info.get_icon(), size, Gtk.IconLookupFlags.FORCE_SIZE)
                if ii:
                    pb = ii.load_icon()
        if pb is None:
            f = Gio.File.new_for_path(path)
            info = f.query_info("standard::icon,thumbnail::path", Gio.FileQueryInfoFlags.NONE, None)
            thumb = info.get_attribute_byte_string("thumbnail::path")
            if thumb and os.path.exists(thumb):
                pb = GdkPixbuf.Pixbuf.new_from_file_at_scale(thumb, size, size, True)
            elif info.get_icon():
                ii = theme.lookup_by_gicon(info.get_icon(), size, Gtk.IconLookupFlags.FORCE_SIZE)
                if ii:
                    pb = ii.load_icon()
            if pb is None and os.path.splitext(path)[1].lower() in (".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp"):
                pb = GdkPixbuf.Pixbuf.new_from_file_at_scale(path, size, size, True)
    except Exception:
        pb = None
    if pb is None:
        try:
            name = "folder" if os.path.isdir(path) else "text-x-generic"
            if not os.path.exists(path):
                name = "dialog-question"
            pb = theme.load_icon(name, size, Gtk.IconLookupFlags.FORCE_SIZE)
        except Exception:
            pb = None
    _icon_cache[key] = pb
    return pb


def forget_icons(path):
    for k in [k for k in _icon_cache if k[0] == path]:
        del _icon_cache[k]


# ---------------------------------------------------------------- drawing helpers
def rounded(cr, x, y, w, h, r):
    r = min(r, w / 2, h / 2)
    cr.new_sub_path()
    cr.arc(x + w - r, y + r, r, -math.pi / 2, 0)
    cr.arc(x + w - r, y + h - r, r, 0, math.pi / 2)
    cr.arc(x + r, y + h - r, r, math.pi / 2, math.pi)
    cr.arc(x + r, y + r, r, math.pi, 3 * math.pi / 2)
    cr.close_path()


def glass(cr, x, y, w, h, r, alpha):
    """Frosted-glass tile: soft shadow, light fill, highlight and a thin bright edge."""
    for i in range(6, 0, -1):
        rounded(cr, x - i * 0.5, y - i * 0.5 + 2, w + i, h + i, r + i * 0.5)
        cr.set_source_rgba(0, 0, 0, 0.025)
        cr.fill()
    rounded(cr, x, y, w, h, r)
    g = cairo.LinearGradient(0, y, 0, y + h)
    a = alpha / 255.0
    g.add_color_stop_rgba(0, 1, 1, 1, min(1, a * 0.62 + 0.08))
    g.add_color_stop_rgba(1, 0.92, 0.94, 1, min(1, a * 0.42 + 0.05))
    cr.set_source(g)
    cr.fill_preserve()
    cr.set_source_rgba(1, 1, 1, 0.55)
    cr.set_line_width(1.2)
    cr.stroke()


def draw_text(cr, text, x, y, w, size, bold=False, color=(1, 1, 1), shadow=True, lines=2):
    layout = PangoCairo.create_layout(cr)
    fd = Pango.FontDescription("Sans %s %d" % ("Bold" if bold else "", 1))
    fd.set_absolute_size(size * Pango.SCALE)
    layout.set_font_description(fd)
    layout.set_width(int(w * Pango.SCALE))
    layout.set_alignment(Pango.Alignment.CENTER)
    layout.set_wrap(Pango.WrapMode.WORD_CHAR)
    layout.set_ellipsize(Pango.EllipsizeMode.END)
    layout.set_height(-lines)
    layout.set_text(text, -1)
    if shadow:
        cr.move_to(x + 0.8, y + 1)
        cr.set_source_rgba(0, 0, 0, 0.75)
        PangoCairo.show_layout(cr, layout)
    cr.move_to(x, y)
    cr.set_source_rgba(color[0], color[1], color[2], 1)
    PangoCairo.show_layout(cr, layout)


def paint_icon(cr, pb, x, y, size):
    if pb is None:
        return
    s = min(size / pb.get_width(), size / pb.get_height())
    cr.save()
    cr.translate(x + (size - pb.get_width() * s) / 2, y + (size - pb.get_height() * s) / 2)
    cr.scale(s, s)
    Gdk.cairo_set_source_pixbuf(cr, pb, 0, 0)
    cr.get_source().set_filter(cairo.FILTER_GOOD)
    cr.paint()
    cr.restore()


def make_transparent(win):
    screen = win.get_screen()
    visual = screen.get_rgba_visual()
    if visual is not None and screen.is_composited():
        win.set_visual(visual)
        return True
    return False


def uri_to_path(u):
    p = urlparse(u.strip())
    if p.scheme != "file":
        return None
    return unquote(p.path)


CSS = b"""
.gelass-menu { background-color: rgba(250,250,252,0.97); border-radius: 12px; padding: 6px; }
.gelass-menu menuitem { padding: 7px 14px; border-radius: 8px; color: #1c1c1e; }
.gelass-menu menuitem:hover { background-color: rgba(0,122,255,0.92); color: white; }
.gelass-menu menuitem:hover label { color: white; }
.gelass-menu .danger label { color: #d70015; }
.gelass-menu menuitem.danger:hover label { color: white; }
.gelass-menu separator { margin: 4px 8px; }
entry.gelass-title { background: rgba(255,255,255,0.22); border: 1px solid rgba(255,255,255,0.55); border-radius: 10px;
  color: white; font-weight: bold; box-shadow: none; caret-color: white; }
entry.gelass-title selection { background-color: rgba(0,122,255,0.85); color: white; }
.gelass-main { background: transparent; }
.gelass-main label { color: #f2f2f7; }
.gelass-main .dim { color: rgba(242,242,247,0.6); }
.gelass-main .title { font-size: 22px; font-weight: bold; }
.gelass-main button { background: rgba(255,255,255,0.12); color: white; border: none; border-radius: 10px; padding: 8px 14px; box-shadow: none; text-shadow: none; }
.gelass-main button:hover { background: rgba(255,255,255,0.2); }
.gelass-main button.accent { background: #0a84ff; }
.gelass-main button.accent:hover { background: #3399ff; }
.gelass-main button.danger { color: #ff6961; }
.gelass-main button label { color: inherit; }
.gelass-main scale trough { background: rgba(255,255,255,0.18); border-radius: 4px; min-height: 6px; }
.gelass-main scale highlight { background: #0a84ff; border-radius: 4px; }
.gelass-main scale slider { background: white; border-radius: 10px; min-width: 18px; min-height: 18px; border: none; }
.gelass-main combobox button, .gelass-main combobox box { color: white; }
.gelass-main switch { background: rgba(255,255,255,0.18); border: none; border-radius: 14px; }
.gelass-main switch:checked { background: #30d158; }
.gelass-main switch slider { background: white; border-radius: 12px; border: none; }
"""


def glass_menu(entries, event=None, widget=None, on_closed=None):
    """entries: list of (label, callback, danger) or None for a separator."""
    m = Gtk.Menu()
    m.get_style_context().add_class("gelass-menu")
    for e in entries:
        if e is None:
            m.append(Gtk.SeparatorMenuItem())
            continue
        label, cb = e[0], e[1]
        mi = Gtk.MenuItem(label=label)
        if len(e) > 2 and e[2]:
            mi.get_style_context().add_class("danger")
        mi.connect("activate", lambda _w, c=cb: GLib.idle_add(lambda: (c(), False)[1]))
        m.append(mi)
    m.show_all()
    if on_closed:
        m.connect("deactivate", lambda _m: on_closed())
    if widget is not None:
        m.attach_to_widget(widget, None)
    m.popup_at_pointer(event)
    return m


# ---------------------------------------------------------------- folder on the desktop
class FolderWidget(Gtk.Window):
    def __init__(self, app, folder):
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        self.app = app
        self.folder = folder
        self.hover = False
        self.drop_hover = False
        self.press = None
        self.moved = False
        self.set_decorated(False)
        self.set_app_paintable(True)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_accept_focus(False)
        self.set_focus_on_map(False)
        self.set_resizable(False)
        self.set_title("Gelass")
        self.set_keep_below(True)   # над значками рабочего стола, под окнами
        self.stick()                # на всех рабочих столах
        self.transparent = make_transparent(self)
        self.resize_to_settings()
        self.move(folder.get("x", 100), folder.get("y", 100))
        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK |
                        Gdk.EventMask.POINTER_MOTION_MASK | Gdk.EventMask.ENTER_NOTIFY_MASK |
                        Gdk.EventMask.LEAVE_NOTIFY_MASK)
        self.connect("draw", self.on_draw)
        self.connect("button-press-event", self.on_press)
        self.connect("button-release-event", self.on_release)
        self.connect("motion-notify-event", self.on_motion)
        self.connect("enter-notify-event", lambda *_: self.set_hover(True))
        self.connect("leave-notify-event", lambda *_: self.set_hover(False))
        self.connect("configure-event", self.on_configure)
        self.connect("delete-event", lambda *_: True)
        self.drag_dest_set(Gtk.DestDefaults.ALL, [], Gdk.DragAction.COPY | Gdk.DragAction.MOVE | Gdk.DragAction.LINK)
        tl = Gtk.TargetList.new([])
        tl.add(Gdk.Atom.intern(ITEM_TARGET, False), Gtk.TargetFlags.SAME_APP, 1)
        tl.add_uri_targets(0)
        self.drag_dest_set_target_list(tl)
        self.connect("drag-motion", self.on_drag_motion)
        self.connect("drag-leave", lambda *_: self.set_drop(False))
        self.connect("drag-data-received", self.on_drop)

    @property
    def W(self):
        return int(98 * self.app.scale)

    @property
    def H(self):
        return int(106 * self.app.scale)

    def resize_to_settings(self):
        self.set_size_request(self.W, self.H)
        self.resize(self.W, self.H)

    def set_hover(self, v):
        self.hover = v
        self.queue_draw()

    def set_drop(self, v):
        if self.drop_hover != v:
            self.drop_hover = v
            self.queue_draw()

    def tile_rect(self):
        s = self.app.scale
        t = 72 * s
        return (self.W - t) / 2, 6 * s, t, t

    def on_draw(self, _w, cr):
        cr.set_operator(cairo.OPERATOR_SOURCE)
        cr.set_source_rgba(0, 0, 0, 0 if self.transparent else 1)
        cr.paint()
        cr.set_operator(cairo.OPERATOR_OVER)
        s = self.app.scale
        x, y, t, _ = self.tile_rect()
        k = 1.06 if self.drop_hover else (1.02 if self.hover else 1.0)
        cx, cy = x + t / 2, y + t / 2
        tt = t * k
        alpha = self.app.data["settings"]["opacity"] + (40 if self.drop_hover else 0)
        glass(cr, cx - tt / 2, cy - tt / 2, tt, tt, 18 * s * k, min(255, alpha))
        # 3×3 мини-значки
        items = self.folder["items"][:9]
        pad, gap = 9 * s * k, 4 * s * k
        cell = (tt - pad * 2 - gap * 2) / 3
        for i, it in enumerate(items):
            r, c = divmod(i, 3)
            ix = cx - tt / 2 + pad + c * (cell + gap)
            iy = cy - tt / 2 + pad + r * (cell + gap)
            paint_icon(cr, item_icon(it["path"], 32), ix, iy, cell)
        draw_text(cr, self.folder["name"], 3 * s, y + t + 5 * s, self.W - 6 * s, 12 * s, lines=2)
        return False

    def on_press(self, _w, ev):
        if ev.type != Gdk.EventType.BUTTON_PRESS:
            return True
        if ev.button == 3:
            self.show_menu(ev)
            return True
        if ev.button == 1:
            self.press = (ev.x_root, ev.y_root, ev.time)
            self.moved = False
        return True

    def on_motion(self, _w, ev):
        if self.press and not self.moved and (abs(ev.x_root - self.press[0]) > 5 or abs(ev.y_root - self.press[1]) > 5):
            self.moved = True
            self.begin_move_drag(1, int(self.press[0]), int(self.press[1]), ev.time)
            self.press = None
        return True

    def on_release(self, _w, ev):
        if ev.button == 1 and self.press and not self.moved:
            self.press = None
            self.app.open_folder(self.folder)
        self.press = None
        return True

    def on_configure(self, _w, ev):
        x, y = self.get_position()
        if (x, y) != (self.folder.get("x"), self.folder.get("y")):
            self.folder["x"], self.folder["y"] = x, y
            self.app.save_later()
        return False

    def show_menu(self, ev):
        a, f = self.app, self.folder
        glass_menu([
            (L.s("Открыть", "Open"), lambda: a.open_folder(f)),
            (L.s("Переименовать", "Rename"), lambda: a.open_folder(f, rename=True)),
            (L.s("Добавить файлы и программы…", "Add files and programs…"), lambda: a.add_dialog(f, folders=False)),
            (L.s("Добавить папки…", "Add folders…"), lambda: a.add_dialog(f, folders=True)),
            None,
            (L.s("Удалить папку", "Delete folder"), lambda: a.delete_folder(f), True),
            None,
            (L.s("Новая папка", "New folder"), lambda: a.create_folder(rename=True)),
            (L.s("Открыть Gelass", "Open Gelass"), a.show_main),
        ], ev, self)

    def on_drag_motion(self, _w, ctx, x, y, t):
        self.set_drop(True)
        src = Gtk.drag_get_source_widget(ctx)
        if src is not None and getattr(src, "panel_folder", None) is self.folder:
            Gdk.drag_status(ctx, 0, t)
            return True
        return False

    def on_drop(self, _w, ctx, x, y, data, info, t):
        self.set_drop(False)
        self.app.handle_drop(self.folder, data, info, -1)


# ---------------------------------------------------------------- open folder panel
class FolderPanel(Gtk.Window):
    COLS, MAX_ROWS = 4, 4

    def __init__(self, app, folder, origin):
        super().__init__(type=Gtk.WindowType.TOPLEVEL)
        self.app = app
        self.folder = folder
        self.hold = 0
        self.closing = False
        self.opened_at = time.time()
        self.hover_index = -1
        self.press = None
        self.panel_folder = folder
        self.set_decorated(False)
        self.set_app_paintable(True)
        self.set_skip_taskbar_hint(True)
        self.set_skip_pager_hint(True)
        self.set_keep_above(True)
        self.set_type_hint(Gdk.WindowTypeHint.DIALOG)
        self.set_title(folder["name"])
        self.transparent = make_transparent(self)
        s = app.scale
        self.cell = 100 * s
        self.pad = 18 * s
        self.title_h = 46 * s
        self.gap = 10 * s
        self.margin = 16 * s
        rows = max(1, min(self.MAX_ROWS, (len(folder["items"]) + self.COLS - 1) // self.COLS))
        self.panel_w = self.pad * 2 + self.COLS * self.cell
        self.panel_h = self.pad * 2 + rows * self.cell
        W = int(self.panel_w + self.margin * 2)
        H = int(self.title_h + self.gap + self.panel_h + self.margin * 2)
        self.set_size_request(W, H)
        self.resize(W, H)
        # по центру над папкой, не вылезая за экран
        mon = self.get_screen().get_display().get_monitor_at_point(origin[0], origin[1])
        wa = mon.get_workarea()
        x = int(origin[0] - W / 2)
        y = int(origin[1] - H / 2)
        x = max(wa.x, min(x, wa.x + wa.width - W))
        y = max(wa.y, min(y, wa.y + wa.height - H))
        self.move(x, y)

        overlay = Gtk.Fixed()
        self.add(overlay)
        self.entry = Gtk.Entry()
        self.entry.get_style_context().add_class("gelass-title")
        self.entry.set_alignment(0.5)
        self.entry.set_size_request(int(self.panel_w * 0.7), int(34 * s))
        self.entry.set_no_show_all(True)
        self.entry.connect("activate", lambda *_: self.commit_rename())
        self.entry.connect("key-press-event", self.on_entry_key)
        self.entry.connect("focus-out-event", lambda *_: (self.commit_rename(), False)[1])
        overlay.put(self.entry, int(self.margin + self.panel_w * 0.15), int(self.margin + (self.title_h - 34 * s) / 2))
        self.scroll = 0

        self.add_events(Gdk.EventMask.BUTTON_PRESS_MASK | Gdk.EventMask.BUTTON_RELEASE_MASK |
                        Gdk.EventMask.POINTER_MOTION_MASK | Gdk.EventMask.LEAVE_NOTIFY_MASK |
                        Gdk.EventMask.SCROLL_MASK | Gdk.EventMask.KEY_PRESS_MASK)
        self.connect("draw", self.on_draw)
        self.connect("button-press-event", self.on_press)
        self.connect("button-release-event", self.on_release)
        self.connect("motion-notify-event", self.on_motion)
        self.connect("leave-notify-event", lambda *_: self.set_hover(-1))
        self.connect("scroll-event", self.on_scroll)
        self.connect("key-press-event", self.on_key)
        self.connect("focus-out-event", self.on_focus_out)
        self.connect("destroy", lambda *_: app.panel_closed(self))

        self.drag_dest_set(Gtk.DestDefaults.ALL, [], Gdk.DragAction.COPY | Gdk.DragAction.MOVE | Gdk.DragAction.LINK)
        tl = Gtk.TargetList.new([])
        tl.add(Gdk.Atom.intern(ITEM_TARGET, False), Gtk.TargetFlags.SAME_APP, 1)
        tl.add_uri_targets(0)
        self.drag_dest_set_target_list(tl)
        self.connect("drag-data-received", self.on_drop)
        self.drag_index = None

    # --- geometry
    def panel_rect(self):
        return self.margin, self.margin + self.title_h + self.gap, self.panel_w, self.panel_h

    def title_rect(self):
        return self.margin + self.panel_w * 0.15, self.margin, self.panel_w * 0.7, self.title_h

    def cell_rect(self, i):
        px, py, _, _ = self.panel_rect()
        r, c = divmod(i, self.COLS)
        return px + self.pad + c * self.cell, py + self.pad + r * self.cell - self.scroll, self.cell, self.cell

    def index_at(self, x, y):
        px, py, pw, ph = self.panel_rect()
        if not (px <= x <= px + pw and py <= y <= py + ph):
            return -1
        for i in range(len(self.folder["items"])):
            cx, cy, cw, ch = self.cell_rect(i)
            if cx <= x < cx + cw and cy <= y < cy + ch:
                return i
        return -1

    def max_scroll(self):
        rows = (len(self.folder["items"]) + self.COLS - 1) // self.COLS
        vis = max(1, min(self.MAX_ROWS, rows))
        return max(0, (rows - vis) * self.cell)

    # --- drawing
    def on_draw(self, _w, cr):
        cr.set_operator(cairo.OPERATOR_SOURCE)
        cr.set_source_rgba(0, 0, 0, 0 if self.transparent else 1)
        cr.paint()
        cr.set_operator(cairo.OPERATOR_OVER)
        s = self.app.scale
        if not self.entry.get_visible():
            tx, ty, tw, th = self.title_rect()
            draw_text(cr, self.folder["name"], tx, ty + (th - 22 * s) / 2, tw, 19 * s, bold=True, lines=1)
        px, py, pw, ph = self.panel_rect()
        glass(cr, px, py, pw, ph, 28 * s, self.app.data["settings"]["opacity"])
        cr.save()
        rounded(cr, px, py, pw, ph, 28 * s)
        cr.clip()
        items = self.folder["items"]
        if not items:
            draw_text(cr, L.s("Перетащите сюда программы и файлы с рабочего стола",
                              "Drag programs and files here from the desktop"),
                      px + 20 * s, py + ph / 2 - 16 * s, pw - 40 * s, 13 * s, lines=2)
        isz = 52 * s
        for i, it in enumerate(items):
            cx, cy, cw, ch = self.cell_rect(i)
            if cy + ch < py or cy > py + ph:
                continue
            if i == self.hover_index:
                rounded(cr, cx + 4 * s, cy + 2 * s, cw - 8 * s, ch - 4 * s, 14 * s)
                cr.set_source_rgba(1, 1, 1, 0.22)
                cr.fill()
            missing = not os.path.lexists(it["path"])
            if missing:
                cr.push_group()
            paint_icon(cr, item_icon(it["path"], 64), cx + (cw - isz) / 2, cy + 8 * s, isz)
            draw_text(cr, it["name"], cx + 4 * s, cy + 8 * s + isz + 5 * s, cw - 8 * s, 11.5 * s, lines=2)
            if missing:
                cr.pop_group_to_source()
                cr.paint_with_alpha(0.4)
        cr.restore()
        return False

    def set_hover(self, i):
        if i != self.hover_index:
            self.hover_index = i
            self.queue_draw()

    # --- open / close
    def open(self, rename=False):
        self.show_all()
        self.present()
        if rename:
            GLib.timeout_add(80, lambda: (self.begin_rename(), False)[1])
        GLib.timeout_add(150, self.watch_away)

    def watch_away(self):
        # окно потеряло фокус, а Gtk не сообщил (бывает при снимке экрана) — закрываемся
        if self.closing:
            return False
        if self.hold == 0 and time.time() - self.opened_at > 0.8 and not self.is_active() and not self.entry.has_focus():
            self.close_panel()
            return False
        return True

    def close_panel(self):
        if self.closing:
            return
        self.commit_rename()
        self.closing = True
        self.destroy()

    def on_focus_out(self, *_):
        GLib.timeout_add(120, self._maybe_close)
        return False

    def _maybe_close(self):
        if not self.closing and self.hold == 0 and not self.is_active():
            self.close_panel()
        return False

    def on_key(self, _w, ev):
        if self.entry.get_visible():
            return False
        if ev.keyval == Gdk.KEY_Escape:
            self.close_panel()
            return True
        if ev.keyval == Gdk.KEY_F2:
            self.begin_rename()
            return True
        return False

    def on_scroll(self, _w, ev):
        step = self.cell / 2
        if ev.direction == Gdk.ScrollDirection.UP:
            self.scroll -= step
        elif ev.direction == Gdk.ScrollDirection.DOWN:
            self.scroll += step
        elif ev.direction == Gdk.ScrollDirection.SMOOTH:
            self.scroll += ev.delta_y * step
        self.scroll = max(0, min(self.scroll, self.max_scroll()))
        self.queue_draw()
        return True

    # --- rename
    def begin_rename(self):
        if self.closing:
            return
        self.entry.set_text(self.folder["name"])
        self.entry.show()
        self.entry.grab_focus()
        self.entry.select_region(0, -1)
        self.queue_draw()

    def commit_rename(self):
        if not self.entry.get_visible():
            return
        name = self.entry.get_text().strip()
        self.entry.hide()
        if name and name != self.folder["name"]:
            self.folder["name"] = name
            self.app.folder_changed(self.folder)
        self.queue_draw()

    def on_entry_key(self, _w, ev):
        if ev.keyval == Gdk.KEY_Escape:
            self.entry.set_text(self.folder["name"])
            self.entry.hide()
            self.queue_draw()
            return True
        return False

    # --- mouse
    def on_motion(self, _w, ev):
        if self.press and self.press[2] >= 0 and (abs(ev.x - self.press[0]) > 6 or abs(ev.y - self.press[1]) > 6):
            idx = self.press[2]
            self.press = None
            self.start_drag(idx, ev)
            return True
        self.set_hover(self.index_at(ev.x, ev.y))
        return True

    def on_press(self, _w, ev):
        if ev.type == Gdk.EventType._2BUTTON_PRESS:
            tx, ty, tw, th = self.title_rect()
            if tx <= ev.x <= tx + tw and ty <= ev.y <= ty + th:
                self.begin_rename()
            return True
        if ev.type != Gdk.EventType.BUTTON_PRESS:
            return True
        if self.entry.get_visible():
            self.commit_rename()
        idx = self.index_at(ev.x, ev.y)
        if ev.button == 3:
            if idx >= 0:
                self.item_menu(self.folder["items"][idx], ev)
            else:
                tx, ty, tw, th = self.title_rect()
                if tx <= ev.x <= tx + tw and ty <= ev.y <= ty + th:
                    self.menu([(L.s("Переименовать", "Rename"), self.begin_rename)], ev)
                else:
                    f = self.folder
                    self.menu([
                        (L.s("Добавить файлы и программы…", "Add files and programs…"), lambda: self.app.add_dialog(f, False)),
                        (L.s("Добавить папки…", "Add folders…"), lambda: self.app.add_dialog(f, True)),
                    ], ev)
            return True
        if ev.button == 1:
            px, py, pw, ph = self.panel_rect()
            tx, ty, tw, th = self.title_rect()
            inside = (px <= ev.x <= px + pw and py <= ev.y <= py + ph) or (tx <= ev.x <= tx + tw and ty <= ev.y <= ty + th)
            if not inside:
                self.close_panel()
                return True
            self.press = (ev.x, ev.y, idx)
        return True

    def on_release(self, _w, ev):
        if ev.button == 1 and self.press:
            idx = self.press[2]
            self.press = None
            if idx >= 0:
                it = self.folder["items"][idx]
                self.close_panel()
                self.app.launch(it)
            else:
                tx, ty, tw, th = self.title_rect()
                if tx <= ev.x <= tx + tw and ty <= ev.y <= ty + th:
                    self.begin_rename()
        return True

    def menu(self, entries, ev):
        self.hold += 1

        def done():
            GLib.timeout_add(200, self._after_menu)
        glass_menu(entries, ev, self, on_closed=done)

    def _after_menu(self):
        self.hold = max(0, self.hold - 1)
        if not self.closing and self.hold == 0:
            if self.get_window() is not None:
                self.present()
        return False

    def item_menu(self, it, ev):
        f, a = self.folder, self.app
        entries = [(L.s("Открыть", "Open"), lambda: (self.close_panel(), a.launch(it))),
                   (L.s("Показать в папке", "Show in folder"), lambda: a.reveal(it)),
                   None]
        if it.get("owned"):
            entries.append((L.s("Вернуть на рабочий стол", "Put back on desktop"), lambda: a.remove_item(f, it)))
        else:
            entries.append((L.s("Убрать из папки", "Remove from folder"), lambda: a.remove_item(f, it)))
        self.menu(entries, ev)

    # --- drag out / reorder
    def start_drag(self, idx, ev):
        it = self.folder["items"][idx]
        tl = Gtk.TargetList.new([])
        tl.add(Gdk.Atom.intern(ITEM_TARGET, False), Gtk.TargetFlags.SAME_APP, 1)
        if os.path.lexists(it["path"]):
            tl.add_uri_targets(0)
        actions = (Gdk.DragAction.MOVE | Gdk.DragAction.COPY) if it.get("owned") else Gdk.DragAction.LINK | Gdk.DragAction.COPY
        self.hold += 1
        self.drag_item = it
        self.app.internal_drop = False
        ctx = self.drag_begin_with_coordinates(tl, actions, 1, ev, int(ev.x), int(ev.y))
        pb = item_icon(it["path"], 64)
        if pb is not None:
            Gtk.drag_set_icon_pixbuf(ctx, pb, pb.get_width() // 2, pb.get_height() // 2)
        if not getattr(self, "_drag_hooked", False):
            self._drag_hooked = True
            self.connect("drag-data-get", self.on_drag_get)
            self.connect("drag-end", self.on_drag_end)

    def on_drag_get(self, _w, ctx, data, info, t):
        it = self.drag_item
        if info == 1:
            data.set(Gdk.Atom.intern(ITEM_TARGET, False), 8, (self.folder["id"] + "|" + it["id"]).encode())
        else:
            data.set_uris([Gio.File.new_for_path(it["path"]).get_uri()])

    def on_drag_end(self, _w, ctx):
        it = self.drag_item
        self.hold = max(0, self.hold - 1)
        GLib.timeout_add(300, self._after_drag, it)

    def _after_drag(self, it):
        a = self.app
        if a.internal_drop:
            return False
        if it.get("owned"):
            if not os.path.lexists(it["path"]):     # файл менеджер файлов перенёс на рабочий стол — убираем из папки
                if it in self.folder["items"]:
                    self.folder["items"].remove(it)
                    a.folder_changed(self.folder)
                return False
            GLib.timeout_add(1500, lambda: (a.cleanup_missing(self.folder), False)[1])
        if not self.closing and self.get_window() is not None:
            ptr = self.get_display().get_default_seat().get_pointer()
            _s, x, y = ptr.get_position()
            wx, wy = self.get_position()
            w, h = self.get_size()
            if not (wx <= x <= wx + w and wy <= y <= wy + h):
                self.close_panel()
        return False

    def on_drop(self, _w, ctx, x, y, data, info, t):
        idx = self.index_at(x, y)
        self.app.handle_drop(self.folder, data, info, idx)

    def refresh(self):
        self.queue_draw()


# ---------------------------------------------------------------- settings window
class MainWindow(Gtk.Window):
    def __init__(self, app):
        super().__init__(title="Gelass")
        self.app = app
        self.set_decorated(False)
        self.set_resizable(False)
        self.set_position(Gtk.WindowPosition.CENTER)
        self.set_app_paintable(True)
        self.transparent = make_transparent(self)
        self.set_icon_name("gelass")
        self.connect("delete-event", lambda *_: (self.hide(), True)[1])
        self.connect("draw", self.on_draw)
        self.build()

    def on_draw(self, _w, cr):
        cr.set_operator(cairo.OPERATOR_SOURCE)
        cr.set_source_rgba(0, 0, 0, 0)
        cr.paint()
        cr.set_operator(cairo.OPERATOR_OVER)
        w, h = self.get_allocated_width(), self.get_allocated_height()
        rounded(cr, 0.5, 0.5, w - 1, h - 1, 18 if self.transparent else 0)
        cr.set_source_rgba(0.118, 0.125, 0.157, 0.97)
        cr.fill_preserve()
        cr.set_source_rgba(1, 1, 1, 0.12)
        cr.set_line_width(1)
        cr.stroke()
        return False

    def build(self):
        for c in self.get_children():
            self.remove(c)
        a = self.app
        st = a.data["settings"]
        box = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=14)
        box.get_style_context().add_class("gelass-main")
        box.set_border_width(26)
        self.add(box)

        # перетаскивание окна за верх
        head = Gtk.EventBox()
        head.connect("button-press-event", lambda _w, e: self.begin_move_drag(e.button, int(e.x_root), int(e.y_root), e.time) if e.button == 1 else None)
        hb = Gtk.Box(spacing=14)
        head.add(hb)
        img = Gtk.Image()
        pb = load_app_icon(56)
        if pb:
            img.set_from_pixbuf(pb)
        hb.pack_start(img, False, False, 0)
        tb = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=2)
        t = Gtk.Label(label="Gelass", xalign=0)
        t.get_style_context().add_class("title")
        d = Gtk.Label(label=L.s("Стеклянные папки на рабочем столе — как на телефоне",
                                "Glass folders on your desktop — just like on a phone"), xalign=0)
        d.get_style_context().add_class("dim")
        tb.pack_start(t, False, False, 0)
        tb.pack_start(d, False, False, 0)
        hb.pack_start(tb, True, True, 0)
        box.pack_start(head, False, False, 0)

        btns = Gtk.Box(spacing=10)
        nb = Gtk.Button(label=L.s("Новая папка", "New folder"))
        nb.get_style_context().add_class("accent")
        nb.connect("clicked", lambda *_: (self.hide(), a.create_folder(rename=True)))
        btns.pack_start(nb, True, True, 0)
        box.pack_start(btns, False, False, 0)

        def row(text, widget):
            r = Gtk.Box(spacing=12)
            lb = Gtk.Label(label=text, xalign=0)
            r.pack_start(lb, True, True, 0)
            r.pack_end(widget, False, False, 0)
            box.pack_start(r, False, False, 0)

        sc = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, 40, 230, 5)
        sc.set_draw_value(False)
        sc.set_value(st["opacity"])
        sc.set_size_request(200, -1)
        sc.connect("value-changed", lambda w: a.set_opacity(int(w.get_value())))
        row(L.s("Прозрачность стекла", "Glass transparency"), sc)

        cb = Gtk.ComboBoxText()
        for n in (L.s("Маленькие", "Small"), L.s("Средние", "Medium"), L.s("Большие", "Large")):
            cb.append_text(n)
        cb.set_active(st["size"])
        cb.connect("changed", lambda w: a.set_size(w.get_active()))
        row(L.s("Размер папок", "Folder size"), cb)

        sw = Gtk.Switch()
        sw.set_active(st["autostart"])
        sw.connect("notify::active", lambda w, _p: a.set_autostart(w.get_active()))
        row(L.s("Запускать вместе с системой", "Start with the system"), sw)

        lc = Gtk.ComboBoxText()
        lc.append("ru", "Русский")
        lc.append("en", "English")
        lc.set_active_id("ru" if L.ru else "en")
        lc.connect("changed", lambda w: a.set_language(w.get_active_id()))
        row(L.s("Язык", "Language"), lc)

        how = Gtk.Label(label=L.s(
            "1. Перетащите значок с рабочего стола на стеклянную папку — он уберётся внутрь.\n"
            "2. Нажмите на папку, чтобы открыть её.\n"
            "3. Вытащите значок из папки обратно на рабочий стол.\n"
            "4. Правый клик по папке — переименовать, добавить, удалить.",
            "1. Drag an icon from the desktop onto a glass folder — it moves inside.\n"
            "2. Click a folder to open it.\n"
            "3. Drag an icon out of the folder back onto the desktop.\n"
            "4. Right-click a folder to rename, add or delete."), xalign=0)
        how.set_line_wrap(True)
        how.set_max_width_chars(52)
        how.get_style_context().add_class("dim")
        box.pack_start(how, False, False, 4)

        if os.environ.get("XDG_SESSION_TYPE") == "wayland" and os.environ.get("GDK_BACKEND") != "x11":
            wl = Gtk.Label(label=L.s("Сеанс Wayland без X11: папки будут обычными окнами.",
                                     "Wayland session without X11: folders will behave like normal windows."), xalign=0)
            wl.set_line_wrap(True)
            wl.get_style_context().add_class("dim")
            box.pack_start(wl, False, False, 0)

        foot = Gtk.Box(spacing=10)
        ver = Gtk.Label(label="Gelass %s · %s" % (VERSION, COPYRIGHT), xalign=0)
        ver.get_style_context().add_class("dim")
        foot.pack_start(ver, True, True, 0)
        ub = Gtk.Button(label=L.s("Удалить…", "Uninstall…"))
        ub.get_style_context().add_class("danger")
        ub.connect("clicked", lambda *_: a.uninstall())
        qb = Gtk.Button(label=L.s("Выход", "Quit"))
        qb.connect("clicked", lambda *_: a.quit_app())
        db = Gtk.Button(label=L.s("Готово", "Done"))
        db.get_style_context().add_class("accent")
        db.connect("clicked", lambda *_: self.hide())
        foot.pack_end(db, False, False, 0)
        foot.pack_end(qb, False, False, 0)
        foot.pack_end(ub, False, False, 0)
        box.pack_start(foot, False, False, 0)
        box.show_all()


def load_app_icon(size):
    here = os.path.dirname(os.path.abspath(__file__))
    for p in (os.path.join(here, "gelass.png"), "/usr/share/icons/hicolor/256x256/apps/gelass.png",
              os.path.join(here, "..", "assets", "icon-256.png")):
        if os.path.exists(p):
            try:
                return GdkPixbuf.Pixbuf.new_from_file_at_scale(p, size, size, True)
            except Exception:
                pass
    try:
        return Gtk.IconTheme.get_default().load_icon("gelass", size, 0)
    except Exception:
        return None


def confirm(parent, title, text, yes, danger=False):
    d = Gtk.MessageDialog(transient_for=parent, modal=True, message_type=Gtk.MessageType.QUESTION,
                          buttons=Gtk.ButtonsType.NONE, text=title)
    d.format_secondary_text(text)
    d.add_button(L.s("Отмена", "Cancel"), Gtk.ResponseType.CANCEL)
    b = d.add_button(yes, Gtk.ResponseType.OK)
    if danger:
        b.get_style_context().add_class("destructive-action")
    d.set_keep_above(True)
    r = d.run()
    d.destroy()
    return r == Gtk.ResponseType.OK


def info(parent, title, text):
    d = Gtk.MessageDialog(transient_for=parent, modal=True, message_type=Gtk.MessageType.INFO,
                          buttons=Gtk.ButtonsType.OK, text=title)
    d.format_secondary_text(text)
    d.set_keep_above(True)
    d.run()
    d.destroy()


# ---------------------------------------------------------------- application
class GelassApp(Gtk.Application):
    def __init__(self):
        super().__init__(application_id=APP_ID, flags=Gio.ApplicationFlags.HANDLES_COMMAND_LINE)
        self.data = None
        self.widgets = {}
        self.panel = None
        self.main = None
        self.internal_drop = False
        self._save_id = 0
        self.started = False

    @property
    def scale(self):
        return {0: 0.85, 1: 1.0, 2: 1.2}.get(self.data["settings"].get("size", 1), 1.0)

    # --- start
    def do_command_line(self, cmd):
        args = cmd.get_arguments()[1:]
        if not self.started:
            self.started = True
            self.startup_app("--autostart" in args)
        if "--quit" in args:
            self.quit_app()
        elif "--new" in args:
            self.create_folder(rename=True)
        elif "--autostart" not in args:
            self.show_main()
        return 0

    def startup_app(self, autostart):
        log("start " + " ".join(sys.argv))
        self.hold()   # работаем в фоне, даже когда окон нет
        prov = Gtk.CssProvider()
        prov.load_from_data(CSS)
        Gtk.StyleContext.add_provider_for_screen(Gdk.Screen.get_default(), prov, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)
        self.data = Store.load()
        L.set(self.data["settings"].get("language", ""))
        os.makedirs(ITEMS_DIR, exist_ok=True)
        self.recover_orphans()
        first = not self.data["settings"].get("first_run_done")
        if first:
            self.data["settings"]["first_run_done"] = True
            if not self.data["folders"]:
                self.new_folder(L.s("Мои программы", "My Programs"), self.default_spot())
            self.sync_autostart()
            self.save()
        for f in self.data["folders"]:
            self.add_widget(f)
        self.setup_tray()
        GLib.timeout_add_seconds(3, self.keeper)
        if autostart and first:
            self.show_main()

    def keeper(self):
        for w in list(self.widgets.values()):
            if not w.get_visible():
                w.show_all()
            w.set_keep_below(True)
        return True

    def setup_tray(self):
        self.indicator = None
        menu = Gtk.Menu()
        for label, cb in ((L.s("Открыть Gelass", "Open Gelass"), self.show_main),
                          (L.s("Новая папка", "New folder"), lambda: self.create_folder(True)),
                          (None, None),
                          (L.s("Выход", "Quit"), self.quit_app)):
            if label is None:
                menu.append(Gtk.SeparatorMenuItem())
                continue
            mi = Gtk.MenuItem(label=label)
            mi.connect("activate", lambda _w, c=cb: c())
            menu.append(mi)
        menu.show_all()
        self.tray_menu = menu
        try:
            gi.require_version("AyatanaAppIndicator3", "0.1")
            from gi.repository import AyatanaAppIndicator3 as AI
            ind = AI.Indicator.new("gelass", "gelass", AI.IndicatorCategory.APPLICATION_STATUS)
            ind.set_status(AI.IndicatorStatus.ACTIVE)
            ind.set_menu(menu)
            self.indicator = ind
            return
        except (ValueError, ImportError):
            pass
        except Exception as e:
            log("indicator: %s" % e)
        try:
            si = Gtk.StatusIcon()
            pb = load_app_icon(24)
            if pb:
                si.set_from_pixbuf(pb)
            si.set_tooltip_text("Gelass")
            si.connect("activate", lambda *_: self.show_main())
            si.connect("popup-menu", lambda _s, b, t: menu.popup(None, None, None, None, b, t))
            self.indicator = si
        except Exception as e:
            log("status icon: %s" % e)

    # --- data
    def save(self):
        Store.save(self.data)

    def save_later(self):
        if self._save_id:
            GLib.source_remove(self._save_id)

        def go():
            self._save_id = 0
            self.save()
            return False
        self._save_id = GLib.timeout_add(600, go)

    def recover_orphans(self):
        try:
            known = {os.path.abspath(i["path"]) for f in self.data["folders"] for i in f["items"] if i.get("owned")}
            lost = [os.path.join(ITEMS_DIR, n) for n in os.listdir(ITEMS_DIR)
                    if os.path.abspath(os.path.join(ITEMS_DIR, n)) not in known]
            if not lost:
                return
            name = L.s("Найденные", "Recovered")
            rf = next((f for f in self.data["folders"] if f["name"] == name), None)
            if rf is None:
                rf = self.new_folder(name, self.default_spot())
            for p in lost:
                rf["items"].append({"id": new_id(), "name": display_name(p), "path": p, "owned": True})
            self.save()
            log("recovered %d items" % len(lost))
        except Exception as e:
            log("recover: %s" % e)

    # --- folders
    def folder_size(self):
        return int(98 * self.scale), int(106 * self.scale)

    def workarea(self):
        disp = Gdk.Display.get_default()
        mon = disp.get_primary_monitor() or disp.get_monitor(0)
        return mon.get_workarea()

    def default_spot(self):
        wa = self.workarea()
        w, h = self.folder_size()
        gap = int(8 * self.scale)
        for col in range(8):
            for row in range(8):
                x = wa.x + wa.width - (w + gap) * (col + 1) - int(12 * self.scale)
                y = wa.y + int(16 * self.scale) + row * (h + gap)
                if y + h > wa.y + wa.height:
                    break
                if not any(abs(f["x"] - x) < w and abs(f["y"] - y) < h for f in self.data["folders"]):
                    return x, y
        return wa.x + wa.width - w - 40, wa.y + 40

    def new_folder(self, name, pos):
        f = {"id": new_id(), "name": name, "x": int(pos[0]), "y": int(pos[1]), "items": []}
        self.data["folders"].append(f)
        return f

    def add_widget(self, f):
        w = FolderWidget(self, f)
        self.widgets[f["id"]] = w
        w.show_all()

    def create_folder(self, rename=True):
        f = self.new_folder(L.s("Новая папка", "New Folder"), self.default_spot())
        self.add_widget(f)
        self.save()
        if rename:
            GLib.timeout_add(250, lambda: (self.open_folder(f, rename=True), False)[1])

    def open_folder(self, f, rename=False):
        if self.panel is not None:
            self.panel.close_panel()
        self.cleanup_missing(f)
        w = self.widgets.get(f["id"])
        if w is None:
            return
        x, y = w.get_position()
        tx, ty, t, _ = w.tile_rect()
        self.panel = FolderPanel(self, f, (x + tx + t / 2, y + ty + t / 2))
        self.panel.open(rename)

    def panel_closed(self, p):
        if self.panel is p:
            self.panel = None

    def folder_changed(self, f):
        w = self.widgets.get(f["id"])
        if w:
            w.queue_draw()
        if self.panel is not None and self.panel.folder is f and not self.panel.closing:
            self.panel.refresh()
        self.save()

    def cleanup_missing(self, f):
        before = len(f["items"])
        f["items"] = [i for i in f["items"] if not (i.get("owned") and not os.path.lexists(i["path"]))]
        if len(f["items"]) != before:
            self.folder_changed(f)

    def delete_folder(self, f):
        if f["items"]:
            owned = any(i.get("owned") for i in f["items"])
            text = (L.s("Всё, что вы перенесли сюда с рабочего стола, вернётся на рабочий стол. ",
                        "Everything you moved here from the desktop will be put back on the desktop. ") if owned else "") + \
                L.s("С компьютера ничего не удаляется.", "Nothing will be deleted from your computer.")
            if not confirm(None, L.s("Удалить папку «%s»?" % f["name"], "Delete ‘%s’?" % f["name"]), text,
                           L.s("Удалить", "Delete"), True):
                return
        for it in list(f["items"]):
            if self.return_to_desktop(it):
                f["items"].remove(it)
        if f["items"]:
            self.folder_changed(f)
            self.cant_return(f["items"][0])
            return
        if self.panel is not None and self.panel.folder is f:
            self.panel.close_panel()
        self.data["folders"].remove(f)
        w = self.widgets.pop(f["id"], None)
        if w:
            w.destroy()
        self.save()

    # --- items
    def add_paths(self, f, paths, index=-1):
        if index < 0 or index > len(f["items"]):
            index = len(f["items"])
        for p in paths:
            if not p:
                continue
            p = p.rstrip("/") or p
            if os.path.abspath(p).startswith(os.path.abspath(ITEMS_DIR) + os.sep):
                continue
            if any(i["path"] == p for i in f["items"]):
                continue
            it = {"id": new_id(), "name": display_name(p), "path": p, "owned": False}
            # то, что лежит на рабочем столе, кладём внутрь — оно исчезает со стола, как на телефоне
            if Store.on_desktop(p) and os.path.lexists(p):
                dest = Store.unique(os.path.join(ITEMS_DIR, os.path.basename(p)))
                try:
                    shutil.move(p, dest)
                    it["path"] = dest
                    it["owned"] = True
                except OSError as e:
                    log("move failed %s: %s" % (p, e))
            f["items"].insert(index, it)
            index += 1
        self.folder_changed(f)

    def return_to_desktop(self, it):
        if not it.get("owned") or not os.path.lexists(it["path"]):
            return True
        try:
            dest = Store.unique(os.path.join(desktop_dir(), os.path.basename(it["path"])))
            os.makedirs(desktop_dir(), exist_ok=True)
            shutil.move(it["path"], dest)
            # ярлыки .desktop на рабочем столе Ubuntu/Mint должны оставаться «доверенными»
            if dest.endswith(".desktop"):
                try:
                    os.chmod(dest, os.stat(dest).st_mode | 0o100)
                except OSError:
                    pass
            forget_icons(it["path"])
            return True
        except OSError as e:
            log("return failed %s: %s" % (it["path"], e))
            return False

    def cant_return(self, it):
        info(None, L.s("Не удалось вернуть «%s» на рабочий стол" % it["name"],
                       "Couldn’t move ‘%s’ back to the desktop" % it["name"]),
             L.s("Проверьте, что рабочий стол доступен для записи, и попробуйте ещё раз.",
                 "Check that the desktop folder is writable and try again."))

    def remove_item(self, f, it):
        if not self.return_to_desktop(it):
            self.cant_return(it)
            return
        if it in f["items"]:
            f["items"].remove(it)
        self.folder_changed(f)

    def launch(self, it):
        p = it["path"]
        try:
            if p.endswith(".desktop"):
                ai = Gio.DesktopAppInfo.new_from_filename(p)
                if ai and ai.launch([], None):
                    return
            if os.path.isfile(p) and os.access(p, os.X_OK) and not os.path.splitext(p)[1]:
                subprocess.Popen([p], cwd=os.path.dirname(p), start_new_session=True)
                return
            Gio.AppInfo.launch_default_for_uri(Gio.File.new_for_path(p).get_uri(), None)
        except Exception as e:
            info(None, L.s("Не удалось открыть «%s»" % it["name"], "Couldn’t open ‘%s’" % it["name"]), str(e))

    def reveal(self, it):
        uri = Gio.File.new_for_path(it["path"]).get_uri()
        try:
            bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
            bus.call_sync("org.freedesktop.FileManager1", "/org/freedesktop/FileManager1",
                          "org.freedesktop.FileManager1", "ShowItems",
                          GLib.Variant("(ass)", ([uri], "")), None, Gio.DBusCallFlags.NONE, 2000, None)
        except Exception:
            try:
                Gio.AppInfo.launch_default_for_uri(Gio.File.new_for_path(os.path.dirname(it["path"])).get_uri(), None)
            except Exception:
                pass

    def add_dialog(self, f, folders):
        if self.panel is not None:
            self.panel.hold += 1
        try:
            d = Gtk.FileChooserDialog(
                title=L.s("Какие папки добавить?", "Which folders would you like to add?") if folders else
                L.s("Какие файлы и программы добавить?", "Which files and programs would you like to add?"),
                action=Gtk.FileChooserAction.SELECT_FOLDER if folders else Gtk.FileChooserAction.OPEN)
            d.add_buttons(L.s("Отмена", "Cancel"), Gtk.ResponseType.CANCEL, L.s("Добавить", "Add"), Gtk.ResponseType.OK)
            d.set_select_multiple(True)
            d.set_keep_above(True)
            if os.path.isdir(desktop_dir()):
                d.set_current_folder(desktop_dir())
            if d.run() == Gtk.ResponseType.OK:
                paths = d.get_filenames()
                d.destroy()
                self.add_paths(f, paths)
            else:
                d.destroy()
        finally:
            if self.panel is not None:
                self.panel.hold = max(0, self.panel.hold - 1)
                if not self.panel.closing:
                    self.panel.present()

    # --- drag and drop
    def handle_drop(self, target, data, info_id, index):
        if info_id == 1:
            raw = data.get_data()
            parts = (raw.decode() if raw else "").split("|")
            if len(parts) != 2:
                return
            src = next((f for f in self.data["folders"] if f["id"] == parts[0]), None)
            it = next((i for i in src["items"] if i["id"] == parts[1]), None) if src else None
            if it is None:
                return
            self.internal_drop = True
            old = src["items"].index(it)
            src["items"].remove(it)
            if src is target and index > old:
                index -= 1
            if index < 0 or index > len(target["items"]):
                index = len(target["items"])
            target["items"].insert(index, it)
            if src is not target:
                self.folder_changed(src)
            self.folder_changed(target)
            return
        uris = data.get_uris() or []
        paths = [p for p in (uri_to_path(u) for u in uris) if p]
        if paths:
            GLib.idle_add(lambda: (self.add_paths(target, paths, index), False)[1])

    # --- settings
    def set_opacity(self, v):
        self.data["settings"]["opacity"] = v
        for w in self.widgets.values():
            w.queue_draw()
        self.save_later()

    def set_size(self, v):
        self.data["settings"]["size"] = v
        if self.panel is not None:
            self.panel.close_panel()
        for w in self.widgets.values():
            w.resize_to_settings()
            w.queue_draw()
        self.save()

    def set_autostart(self, v):
        self.data["settings"]["autostart"] = v
        self.sync_autostart()
        self.save()

    def sync_autostart(self):
        try:
            if self.data["settings"]["autostart"]:
                os.makedirs(os.path.dirname(AUTOSTART_FILE), exist_ok=True)
                exe = os.environ.get("GELASS_EXEC") or shutil.which("gelass") or os.path.abspath(sys.argv[0])
                with open(AUTOSTART_FILE, "w", encoding="utf-8") as f:
                    f.write("[Desktop Entry]\nType=Application\nName=Gelass\nExec=\"%s\" --autostart\nIcon=gelass\n"
                            "X-GNOME-Autostart-enabled=true\nNoDisplay=true\n" % exe)
            elif os.path.exists(AUTOSTART_FILE):
                os.remove(AUTOSTART_FILE)
        except OSError as e:
            log("autostart: %s" % e)

    def set_language(self, lang):
        self.data["settings"]["language"] = lang
        L.set(lang)
        pairs = (("Мои программы", "My Programs"), ("Новая папка", "New Folder"), ("Найденные", "Recovered"))
        for f in self.data["folders"]:
            for ru, en in pairs:
                if f["name"] in (ru, en):
                    f["name"] = ru if L.ru else en
                    w = self.widgets.get(f["id"])
                    if w:
                        w.queue_draw()
        self.save()
        if self.main is not None:
            self.main.build()
        old = getattr(self, "indicator", None)
        if isinstance(old, Gtk.StatusIcon):
            old.set_visible(False)
        self.setup_tray()

    def show_main(self):
        if self.main is None:
            self.main = MainWindow(self)
        self.main.show_all()
        self.main.present()

    def uninstall(self):
        if not confirm(self.main, L.s("Удалить Gelass?", "Uninstall Gelass?"),
                       L.s("Всё, что вы перенесли в папки, вернётся на рабочий стол, а Gelass закроется. "
                           "После этого удалите пакет: sudo apt remove gelass",
                           "Everything you moved into folders will be put back on the desktop and Gelass will close. "
                           "Then remove the package: sudo apt remove gelass"),
                       L.s("Удалить", "Uninstall"), True):
            return
        left = 0
        for f in self.data["folders"]:
            for it in f["items"]:
                if not self.return_to_desktop(it):
                    left += 1
        self.data["settings"]["autostart"] = False
        self.sync_autostart()
        if left == 0:
            shutil.rmtree(os.path.dirname(ITEMS_DIR), ignore_errors=True)
            shutil.rmtree(CONFIG_DIR, ignore_errors=True)
        else:
            self.save()
        self.quit_app(save=False)

    def quit_app(self, save=True):
        if save and self.data is not None:
            self.save()
        if self.panel is not None:
            self.panel.close_panel()
        for w in list(self.widgets.values()):
            w.destroy()
        self.quit()


def main():
    app = GelassApp()
    return app.run(sys.argv)


if __name__ == "__main__":
    sys.exit(main())
