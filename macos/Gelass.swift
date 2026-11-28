// Gelass for macOS — glass folders on the desktop, just like on a phone.
// © 2026 Geshan Corporation
import Cocoa
import QuickLookThumbnailing
import ServiceManagement

let appVersion = "1.0.0"
let copyrightText = "© 2026 Geshan Corporation"
let itemPasteboardType = NSPasteboard.PasteboardType("com.geshan.gelass.item")

// MARK: - Language

enum L {
    static var ru = false
    static func set(_ lang: String) {
        if lang == "ru" { ru = true } else if lang == "en" { ru = false } else {
            ru = (Locale.preferredLanguages.first ?? "").lowercased().hasPrefix("ru")
        }
    }
    static func s(_ ru: String, _ en: String) -> String { return L.ru ? ru : en }
}

// MARK: - Data

final class Item: Codable {
    var id: String = UUID().uuidString
    var name: String = ""
    var path: String = ""
    var owned: Bool = false
    init(name: String, path: String, owned: Bool) { self.name = name; self.path = path; self.owned = owned }
}

final class Folder: Codable {
    var id: String = UUID().uuidString
    var name: String = ""
    var x: Double = 100
    var y: Double = 100
    var items: [Item] = []
    init(name: String, x: Double, y: Double) { self.name = name; self.x = x; self.y = y }
}

final class Settings: Codable {
    var opacity: Double = 0.85
    var size: Int = 1
    var autostart: Bool = true
    var language: String = ""
    var firstRunDone: Bool = false
    init() {}
    required init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        opacity = (try? c.decode(Double.self, forKey: .opacity)) ?? 0.85
        size = (try? c.decode(Int.self, forKey: .size)) ?? 1
        autostart = (try? c.decode(Bool.self, forKey: .autostart)) ?? true
        language = (try? c.decode(String.self, forKey: .language)) ?? ""
        firstRunDone = (try? c.decode(Bool.self, forKey: .firstRunDone)) ?? false
    }
}

final class AppData: Codable {
    var settings = Settings()
    var folders: [Folder] = []
    init() {}
}

enum Store {
    static let fm = FileManager.default
    static var supportDir: URL {
        let base = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first!
        return base.appendingPathComponent("Gelass", isDirectory: true)
    }
    static var dataFile: URL { return supportDir.appendingPathComponent("data.json") }
    static var itemsDir: URL { return supportDir.appendingPathComponent("Items", isDirectory: true) }
    static var desktop: URL {
        return fm.urls(for: .desktopDirectory, in: .userDomainMask).first ?? fm.homeDirectoryForCurrentUser.appendingPathComponent("Desktop")
    }

    static func load() -> AppData {
        for url in [dataFile, dataFile.appendingPathExtension("prev")] {
            guard let raw = try? Data(contentsOf: url) else { continue }
            if let d = try? JSONDecoder().decode(AppData.self, from: raw) { return d }
            log("settings damaged: \(url.path)")
            try? fm.removeItem(at: url.appendingPathExtension("bad"))
            try? fm.copyItem(at: url, to: url.appendingPathExtension("bad"))
        }
        return AppData()
    }

    static func save(_ d: AppData) {
        do {
            try fm.createDirectory(at: supportDir, withIntermediateDirectories: true)
            let enc = JSONEncoder()
            enc.outputFormatting = [.prettyPrinted]
            let raw = try enc.encode(d)
            let prev = dataFile.appendingPathExtension("prev")
            if fm.fileExists(atPath: dataFile.path) {
                try? fm.removeItem(at: prev)
                try? fm.copyItem(at: dataFile, to: prev)
            }
            try raw.write(to: dataFile, options: .atomic)
        } catch { log("save failed: \(error)") }
    }

    static func unique(_ url: URL) -> URL {
        if !exists(url.path) { return url }
        let dir = url.deletingLastPathComponent()
        let ext = url.pathExtension
        let stem = url.deletingPathExtension().lastPathComponent
        var n = 2
        while true {
            let name = ext.isEmpty ? "\(stem) \(n)" : "\(stem) \(n).\(ext)"
            let u = dir.appendingPathComponent(name)
            if !exists(u.path) { return u }
            n += 1
        }
    }

    static func exists(_ path: String) -> Bool {
        var isDir: ObjCBool = false
        if fm.fileExists(atPath: path, isDirectory: &isDir) { return true }
        return (try? fm.attributesOfItem(atPath: path)) != nil   // broken alias / symlink
    }

    static func onDesktop(_ path: String) -> Bool {
        let parent = URL(fileURLWithPath: path).deletingLastPathComponent().standardizedFileURL.resolvingSymlinksInPath().path
        return parent == desktop.standardizedFileURL.resolvingSymlinksInPath().path
    }

    static func displayName(_ path: String) -> String {
        let n = fm.displayName(atPath: path)
        if path.hasSuffix(".app") && n.hasSuffix(".app") { return String(n.dropLast(4)) }
        return n
    }

    static func log(_ msg: String) {
        let line = "\(Date()) \(msg)\n"
        try? fm.createDirectory(at: supportDir, withIntermediateDirectories: true)
        let url = supportDir.appendingPathComponent("log.txt")
        if let h = try? FileHandle(forWritingTo: url) {
            h.seekToEndOfFile(); h.write(line.data(using: .utf8)!); h.closeFile()
        } else { try? line.data(using: .utf8)?.write(to: url) }
    }
}

// MARK: - Icons (exactly what Finder shows, with thumbnails for photos and documents)

enum Icons {
    static var cache: [String: NSImage] = [:]
    static var pending = Set<String>()

    static func icon(_ path: String, onUpdate: @escaping () -> Void) -> NSImage {
        if let c = cache[path] { return c }
        var base = NSWorkspace.shared.icon(forFile: path)
        // символьная ссылка: значок той программы или файла, на который она указывает, со стрелкой — как в Finder
        if let target = try? FileManager.default.destinationOfSymbolicLink(atPath: path) {
            let full = target.hasPrefix("/") ? target : (path as NSString).deletingLastPathComponent + "/" + target
            if FileManager.default.fileExists(atPath: full) { base = withAliasBadge(NSWorkspace.shared.icon(forFile: full)) }
            cache[path] = base
            return base
        }
        cache[path] = base
        if !pending.contains(path), Store.exists(path) {
            pending.insert(path)
            let req = QLThumbnailGenerator.Request(fileAt: URL(fileURLWithPath: path), size: CGSize(width: 128, height: 128),
                                                   scale: NSScreen.main?.backingScaleFactor ?? 2, representationTypes: .icon)
            QLThumbnailGenerator.shared.generateBestRepresentation(for: req) { rep, _ in
                guard let rep = rep else { return }
                DispatchQueue.main.async {
                    // программы и папки оставляем со значками Finder; превью — для фото и документов
                    let isApp = path.hasSuffix(".app")
                    var isDir: ObjCBool = false
                    FileManager.default.fileExists(atPath: path, isDirectory: &isDir)
                    if !isApp && !isDir.boolValue { cache[path] = rep.nsImage; onUpdate() }
                }
            }
        }
        return base
    }

    static func forget(_ path: String) { cache[path] = nil; pending.remove(path) }

    static func withAliasBadge(_ icon: NSImage) -> NSImage {
        let badge = NSWorkspace.shared.icon(forFileType: NSFileTypeForHFSTypeCode(OSType(kAliasBadgeIcon)))
        let size = NSSize(width: 128, height: 128)
        let out = NSImage(size: size)
        out.lockFocus()
        icon.draw(in: NSRect(origin: .zero, size: size))
        badge.draw(in: NSRect(origin: .zero, size: size))
        out.unlockFocus()
        return out
    }
}

// MARK: - Drawing helpers

extension NSBezierPath {
    static func rounded(_ r: NSRect, _ radius: CGFloat) -> NSBezierPath {
        return NSBezierPath(roundedRect: r, xRadius: radius, yRadius: radius)
    }
}

func drawLabel(_ text: String, in rect: NSRect, size: CGFloat, bold: Bool = false, lines: Int = 2, shadow: Bool = true) {
    let p = NSMutableParagraphStyle()
    p.alignment = .center
    p.lineBreakMode = .byTruncatingTail
    let sh = NSShadow()
    sh.shadowColor = NSColor.black.withAlphaComponent(shadow ? 0.75 : 0)
    sh.shadowOffset = NSSize(width: 0, height: -1)
    sh.shadowBlurRadius = 2.5
    let attrs: [NSAttributedString.Key: Any] = [
        .font: bold ? NSFont.boldSystemFont(ofSize: size) : NSFont.systemFont(ofSize: size, weight: .medium),
        .foregroundColor: NSColor.white, .paragraphStyle: p, .shadow: sh]
    let s = NSAttributedString(string: text, attributes: attrs)
    let opts: NSString.DrawingOptions = lines > 1 ? [.usesLineFragmentOrigin, .truncatesLastVisibleLine] : [.truncatesLastVisibleLine]
    var r = rect
    if lines == 1 { r.size.height = size * 1.4 }
    s.draw(with: r, options: opts)
}

func makeGlass(cornerRadius: CGFloat) -> NSVisualEffectView {
    let v = NSVisualEffectView()
    v.material = .popover
    v.blendingMode = .behindWindow
    v.state = .active
    v.appearance = NSAppearance(named: .aqua)
    v.wantsLayer = true
    v.layer?.cornerRadius = cornerRadius
    v.layer?.masksToBounds = true
    v.layer?.borderWidth = 1
    v.layer?.borderColor = NSColor.white.withAlphaComponent(0.55).cgColor
    return v
}

// MARK: - Folder on the desktop

final class DesktopPanel: NSPanel {
    override var canBecomeKey: Bool { return false }
    override var canBecomeMain: Bool { return false }
}

final class FolderWidget: NSObject {
    let folder: Folder
    let window: DesktopPanel
    let view: FolderView
    let glass: NSVisualEffectView

    static var W: CGFloat { return 98 * App.shared.scale }
    static var H: CGFloat { return 106 * App.shared.scale }

    init(folder: Folder) {
        self.folder = folder
        window = DesktopPanel(contentRect: NSRect(x: folder.x, y: folder.y, width: FolderWidget.W, height: FolderWidget.H),
                              styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        // над значками рабочего стола, но под всеми окнами; виден на всех рабочих столах
        window.level = NSWindow.Level(rawValue: Int(CGWindowLevelForKey(.desktopIconWindow)) + 1)
        window.collectionBehavior = [.canJoinAllSpaces, .stationary, .ignoresCycle, .fullScreenAuxiliary]
        window.isOpaque = false
        window.backgroundColor = .clear
        window.hasShadow = false
        window.hidesOnDeactivate = false
        window.isReleasedWhenClosed = false
        let root = NSView(frame: NSRect(x: 0, y: 0, width: FolderWidget.W, height: FolderWidget.H))
        glass = makeGlass(cornerRadius: 18 * App.shared.scale)
        view = FolderView(frame: root.bounds)
        super.init()
        view.widget = self
        root.addSubview(glass)
        root.addSubview(view)
        view.autoresizingMask = [.width, .height]
        window.contentView = root
        layout()
        window.orderFront(nil)
    }

    var tileRect: NSRect {
        let s = App.shared.scale, t = 72 * s
        return NSRect(x: (FolderWidget.W - t) / 2, y: FolderWidget.H - 6 * s - t, width: t, height: t)
    }

    func layout() {
        var f = window.frame
        f.size = NSSize(width: FolderWidget.W, height: FolderWidget.H)
        window.setFrame(f, display: false)
        let t = tileRect
        let k: CGFloat = view.dropHover ? 1.06 : (view.hover ? 1.02 : 1)
        glass.frame = t.insetBy(dx: -(k - 1) * t.width / 2, dy: -(k - 1) * t.height / 2)
        glass.layer?.cornerRadius = 18 * App.shared.scale * k
        glass.alphaValue = CGFloat(min(1, App.shared.data.settings.opacity + (view.dropHover ? 0.15 : 0)))
        view.needsDisplay = true
    }

    func refresh() { layout() }

    func close() { window.orderOut(nil); window.close() }

    var tileScreenCenter: NSPoint {
        let t = tileRect
        return NSPoint(x: window.frame.minX + t.midX, y: window.frame.minY + t.midY)
    }
}

final class FolderView: NSView {
    weak var widget: FolderWidget?
    var hover = false
    var dropHover = false
    private var tracking: NSTrackingArea?

    override init(frame: NSRect) {
        super.init(frame: frame)
        registerForDraggedTypes([.fileURL, itemPasteboardType])
    }
    required init?(coder: NSCoder) { fatalError() }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { return true }

    override func updateTrackingAreas() {
        if let t = tracking { removeTrackingArea(t) }
        tracking = NSTrackingArea(rect: bounds, options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self)
        addTrackingArea(tracking!)
    }
    override func mouseEntered(with event: NSEvent) { hover = true; widget?.layout() }
    override func mouseExited(with event: NSEvent) { hover = false; widget?.layout() }

    override func draw(_ dirtyRect: NSRect) {
        guard let w = widget else { return }
        let s = App.shared.scale
        let t = w.glass.frame
        let pad = 9 * s * (t.width / (72 * s)), gap = 4 * s
        let cell = (t.width - pad * 2 - gap * 2) / 3
        for (i, it) in w.folder.items.prefix(9).enumerated() {
            let r = i / 3, c = i % 3
            let rect = NSRect(x: t.minX + pad + CGFloat(c) * (cell + gap), y: t.maxY - pad - CGFloat(r + 1) * cell - CGFloat(r) * gap,
                              width: cell, height: cell)
            Icons.icon(it.path) { [weak self] in self?.needsDisplay = true }.draw(in: rect)
        }
        let labelRect = NSRect(x: 3 * s, y: 0, width: bounds.width - 6 * s, height: w.tileRect.minY - 4 * s)
        drawLabel(w.folder.name, in: labelRect, size: 12 * s)
    }

    // перетаскивание папки по рабочему столу и щелчок, чтобы открыть
    override func mouseDown(with event: NSEvent) {
        guard let w = widget else { return }
        let start = NSEvent.mouseLocation
        let origin = w.window.frame.origin
        var moved = false
        while true {
            guard let e = window?.nextEvent(matching: [.leftMouseDragged, .leftMouseUp]) else { break }
            let p = NSEvent.mouseLocation
            if e.type == .leftMouseDragged {
                if !moved && hypot(p.x - start.x, p.y - start.y) > 4 { moved = true }
                if moved { w.window.setFrameOrigin(NSPoint(x: origin.x + p.x - start.x, y: origin.y + p.y - start.y)) }
            } else { break }
        }
        if moved {
            w.folder.x = Double(w.window.frame.minX)
            w.folder.y = Double(w.window.frame.minY)
            App.shared.save()
        } else {
            App.shared.openFolder(w.folder)
        }
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let w = widget else { return }
        let f = w.folder
        let m = GlassMenu()
        m.add(L.s("Открыть", "Open")) { App.shared.openFolder(f) }
        m.add(L.s("Переименовать", "Rename")) { App.shared.openFolder(f, rename: true) }
        m.add(L.s("Добавить файлы и программы…", "Add files and programs…")) { App.shared.addDialog(f) }
        m.sep()
        m.add(L.s("Удалить папку", "Delete folder")) { App.shared.deleteFolder(f) }
        m.sep()
        m.add(L.s("Новая папка", "New folder")) { App.shared.createFolder(rename: true) }
        m.add(L.s("Открыть Gelass", "Open Gelass")) { App.shared.showMain() }
        NSMenu.popUpContextMenu(m.menu, with: event, for: self)
    }

    // приём файлов
    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation { return dragOp(sender) }
    override func draggingUpdated(_ sender: NSDraggingInfo) -> NSDragOperation { return dragOp(sender) }
    override func draggingExited(_ sender: NSDraggingInfo?) { dropHover = false; widget?.layout() }
    private func dragOp(_ sender: NSDraggingInfo) -> NSDragOperation {
        guard let w = widget else { return [] }
        if let s = sender.draggingPasteboard.string(forType: itemPasteboardType), s.hasPrefix(w.folder.id + "|") { return [] }
        let op = App.shared.dropOperation(sender)
        let on = !op.isEmpty
        if on != dropHover { dropHover = on; w.layout() }
        return op
    }
    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        dropHover = false
        widget?.layout()
        guard let w = widget else { return false }
        return App.shared.handleDrop(sender, target: w.folder, index: -1)
    }
}

// MARK: - Menu helper

final class GlassMenu: NSObject {
    let menu = NSMenu()
    private var actions: [() -> Void] = []
    override init() { super.init(); menu.autoenablesItems = false }
    func add(_ title: String, _ action: @escaping () -> Void) {
        let mi = NSMenuItem(title: title, action: #selector(run(_:)), keyEquivalent: "")
        mi.target = self
        mi.tag = actions.count
        actions.append(action)
        menu.addItem(mi)
    }
    func sep() { menu.addItem(.separator()) }
    @objc private func run(_ sender: NSMenuItem) {
        let a = actions[sender.tag]
        DispatchQueue.main.async { a() }
    }
}

// MARK: - Open folder

final class KeyPanel: NSPanel {
    override var canBecomeKey: Bool { return true }
    override var canBecomeMain: Bool { return false }
    var onEscape: (() -> Void)?
    override func cancelOperation(_ sender: Any?) { onEscape?() }
}

final class FolderPanel: NSObject, NSWindowDelegate, NSTextFieldDelegate {
    let folder: Folder
    let window: KeyPanel
    let glass: NSVisualEffectView
    let grid: ItemGrid
    let title: NSTextField
    var hold = 0
    var closing = false
    private var monitor: Any?
    let cols = 4, maxRows = 4

    var s: CGFloat { return App.shared.scale }
    var cell: CGFloat { return 100 * s }
    var pad: CGFloat { return 18 * s }
    var titleH: CGFloat { return 46 * s }
    var gapH: CGFloat { return 10 * s }
    var rows: Int { return max(1, (folder.items.count + cols - 1) / cols) }
    var visRows: Int { return min(maxRows, rows) }
    var panelW: CGFloat { return pad * 2 + CGFloat(cols) * cell }
    var panelH: CGFloat { return pad * 2 + CGFloat(visRows) * cell }

    init(folder: Folder, center: NSPoint) {
        self.folder = folder
        window = KeyPanel(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        glass = makeGlass(cornerRadius: 28 * App.shared.scale)
        grid = ItemGrid(frame: .zero)
        title = NSTextField(string: folder.name)
        super.init()
        window.isOpaque = false
        window.backgroundColor = .clear
        window.hasShadow = true
        window.level = .floating
        window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .transient]
        window.delegate = self
        window.isReleasedWhenClosed = false
        window.onEscape = { [weak self] in self?.close() }
        let W = panelW, H = titleH + gapH + panelH
        let scr = NSScreen.screens.first(where: { $0.frame.contains(center) }) ?? NSScreen.main ?? NSScreen.screens[0]
        let va = scr.visibleFrame
        var x = center.x - W / 2, y = center.y - H / 2
        x = max(va.minX, min(x, va.maxX - W))
        y = max(va.minY, min(y, va.maxY - H))
        window.setFrame(NSRect(x: x, y: y, width: W, height: H), display: false)

        let root = NSView(frame: NSRect(x: 0, y: 0, width: W, height: H))
        glass.frame = NSRect(x: 0, y: 0, width: W, height: panelH)
        glass.alphaValue = CGFloat(App.shared.data.settings.opacity)
        root.addSubview(glass)
        let scroll = NSScrollView(frame: glass.frame)
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = rows > maxRows
        scroll.scrollerStyle = .overlay
        scroll.borderType = .noBorder
        grid.panel = self
        grid.frame = NSRect(x: 0, y: 0, width: W, height: pad * 2 + CGFloat(rows) * cell)
        scroll.documentView = grid
        root.addSubview(scroll)

        title.frame = NSRect(x: W * 0.15, y: panelH + gapH + (titleH - 30 * s) / 2, width: W * 0.7, height: 30 * s)
        title.alignment = .center
        title.font = NSFont.boldSystemFont(ofSize: 19 * s)
        title.textColor = .white
        title.isBordered = false
        title.drawsBackground = false
        title.isEditable = false
        title.isSelectable = false
        title.focusRingType = .none
        title.delegate = self
        title.lineBreakMode = .byTruncatingTail
        let sh = NSShadow(); sh.shadowColor = NSColor.black.withAlphaComponent(0.6); sh.shadowBlurRadius = 3; sh.shadowOffset = NSSize(width: 0, height: -1)
        title.shadow = sh
        root.addSubview(title)
        let tap = NSClickGestureRecognizer(target: self, action: #selector(titleClicked))
        title.addGestureRecognizer(tap)
        window.contentView = root
    }

    func open(rename: Bool) {
        NSApp.activate(ignoringOtherApps: true)
        window.alphaValue = 0
        window.makeKeyAndOrderFront(nil)
        NSAnimationContext.runAnimationGroup { ctx in
            ctx.duration = 0.16
            window.animator().alphaValue = 1
        }
        if rename { DispatchQueue.main.asyncAfter(deadline: .now() + 0.12) { self.beginRename() } }
        // щелчок мимо папки (по рабочему столу, другому окну) — закрываем
        monitor = NSEvent.addGlobalMonitorForEvents(matching: [.leftMouseDown, .rightMouseDown]) { [weak self] _ in
            guard let self = self, self.hold == 0 else { return }
            self.close()
        }
    }

    func close() {
        if closing { return }
        commitRename()
        closing = true
        if let m = monitor { NSEvent.removeMonitor(m); monitor = nil }
        window.orderOut(nil)
        window.close()
        App.shared.panelClosed(self)
    }

    func windowDidResignKey(_ notification: Notification) {
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.1) {
            if !self.closing && self.hold == 0 && !self.window.isKeyWindow { self.close() }
        }
    }

    func refresh() {
        grid.frame.size.height = max(panelH, pad * 2 + CGFloat(rows) * cell)
        grid.needsDisplay = true
    }

    // переименование прямо в стекле
    @objc func titleClicked() { beginRename() }

    func beginRename() {
        if closing { return }
        title.isEditable = true
        title.isSelectable = true
        title.drawsBackground = true
        title.backgroundColor = NSColor.white.withAlphaComponent(0.25)
        title.wantsLayer = true
        title.layer?.cornerRadius = 8
        window.makeFirstResponder(title)
        title.currentEditor()?.selectAll(nil)
    }

    func commitRename() {
        guard title.isEditable else { return }
        let name = title.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        title.isEditable = false
        title.isSelectable = false
        title.drawsBackground = false
        window.makeFirstResponder(nil)
        if !name.isEmpty && name != folder.name {
            folder.name = name
            App.shared.folderChanged(folder)
        }
        title.stringValue = folder.name
    }

    func control(_ control: NSControl, textView: NSTextView, doCommandBy sel: Selector) -> Bool {
        if sel == #selector(NSResponder.insertNewline(_:)) { commitRename(); return true }
        if sel == #selector(NSResponder.cancelOperation(_:)) {
            title.stringValue = folder.name
            commitRename()
            return true
        }
        return false
    }

    func controlTextDidEndEditing(_ obj: Notification) { commitRename() }

    func withHold(_ body: () -> Void) {
        hold += 1
        body()
        hold -= 1
        if !closing { window.makeKeyAndOrderFront(nil) }
    }
}

final class ItemGrid: NSView, NSDraggingSource {
    weak var panel: FolderPanel?
    var hoverIndex = -1
    private var tracking: NSTrackingArea?
    private var dragItem: Item?

    override var isFlipped: Bool { return true }
    override init(frame: NSRect) {
        super.init(frame: frame)
        registerForDraggedTypes([.fileURL, itemPasteboardType])
    }
    required init?(coder: NSCoder) { fatalError() }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { return true }

    override func updateTrackingAreas() {
        if let t = tracking { removeTrackingArea(t) }
        tracking = NSTrackingArea(rect: bounds, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self)
        addTrackingArea(tracking!)
    }

    func cellRect(_ i: Int) -> NSRect {
        guard let p = panel else { return .zero }
        let r = i / p.cols, c = i % p.cols
        return NSRect(x: p.pad + CGFloat(c) * p.cell, y: p.pad + CGFloat(r) * p.cell, width: p.cell, height: p.cell)
    }

    func index(at pt: NSPoint) -> Int {
        guard let p = panel else { return -1 }
        for i in 0..<p.folder.items.count where cellRect(i).contains(pt) { return i }
        return -1
    }

    override func draw(_ dirtyRect: NSRect) {
        guard let p = panel else { return }
        let s = p.s
        let items = p.folder.items
        if items.isEmpty {
            drawLabel(L.s("Перетащите сюда программы и файлы с рабочего стола", "Drag programs and files here from the desktop"),
                      in: NSRect(x: 20 * s, y: bounds.height / 2 - 16 * s, width: bounds.width - 40 * s, height: 40 * s), size: 13 * s)
            return
        }
        let isz = 56 * s
        for (i, it) in items.enumerated() {
            let r = cellRect(i)
            if !r.intersects(dirtyRect) { continue }
            if i == hoverIndex {
                NSColor.white.withAlphaComponent(0.22).setFill()
                NSBezierPath.rounded(r.insetBy(dx: 4 * s, dy: 2 * s), 14 * s).fill()
            }
            let img = Icons.icon(it.path) { [weak self] in self?.needsDisplay = true }
            let missing = !Store.exists(it.path)
            img.draw(in: NSRect(x: r.midX - isz / 2, y: r.minY + 8 * s, width: isz, height: isz), from: .zero,
                     operation: .sourceOver, fraction: missing ? 0.4 : 1, respectFlipped: true, hints: nil)
            drawLabel(it.name, in: NSRect(x: r.minX + 4 * s, y: r.minY + 8 * s + isz + 4 * s, width: r.width - 8 * s, height: 30 * s), size: 11.5 * s)
        }
    }

    override func mouseMoved(with event: NSEvent) {
        let i = index(at: convert(event.locationInWindow, from: nil))
        if i != hoverIndex { hoverIndex = i; needsDisplay = true }
    }
    override func mouseExited(with event: NSEvent) { hoverIndex = -1; needsDisplay = true }

    override func mouseDown(with event: NSEvent) {
        guard let p = panel else { return }
        p.commitRename()
        let start = convert(event.locationInWindow, from: nil)
        let idx = index(at: start)
        guard idx >= 0 else { return }
        while true {
            guard let e = window?.nextEvent(matching: [.leftMouseDragged, .leftMouseUp]) else { return }
            if e.type == .leftMouseUp {
                let it = p.folder.items[idx]
                p.close()
                App.shared.launch(it)
                return
            }
            let pt = convert(e.locationInWindow, from: nil)
            if hypot(pt.x - start.x, pt.y - start.y) > 5 { startDrag(idx, event: e); return }
        }
    }

    func startDrag(_ idx: Int, event: NSEvent) {
        guard let p = panel else { return }
        let it = p.folder.items[idx]
        dragItem = it
        App.shared.internalDrop = false
        let pbItem = NSPasteboardItem()
        pbItem.setString(p.folder.id + "|" + it.id, forType: itemPasteboardType)
        if Store.exists(it.path) { pbItem.setString(URL(fileURLWithPath: it.path).absoluteString, forType: .fileURL) }
        let di = NSDraggingItem(pasteboardWriter: pbItem)
        let isz = 56 * p.s
        let r = cellRect(idx)
        di.setDraggingFrame(NSRect(x: r.midX - isz / 2, y: r.minY + 8 * p.s, width: isz, height: isz),
                            contents: Icons.icon(it.path) {})
        p.hold += 1
        beginDraggingSession(with: [di], event: event, source: self)
    }

    func draggingSession(_ session: NSDraggingSession, sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
        if context == .withinApplication { return [.move, .copy, .generic] }
        // своё (перенесённое со стола) можно вернуть на рабочий стол; чужой файл — только ссылкой, сам файл не трогаем
        return (dragItem?.owned ?? false) ? [.move, .copy] : [.link, .copy]
    }

    func draggingSession(_ session: NSDraggingSession, endedAt screenPoint: NSPoint, operation: NSDragOperation) {
        guard let p = panel, let it = dragItem else { return }
        p.hold = max(0, p.hold - 1)
        dragItem = nil
        if App.shared.internalDrop { return }
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) {
            if it.owned && !Store.exists(it.path) {
                if let i = p.folder.items.firstIndex(where: { $0 === it }) { p.folder.items.remove(at: i) }
                App.shared.folderChanged(p.folder)
            }
            if !p.closing && !p.window.frame.contains(NSEvent.mouseLocation) { p.close() }
        }
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let p = panel else { return }
        p.commitRename()
        let idx = index(at: convert(event.locationInWindow, from: nil))
        let m = GlassMenu()
        let f = p.folder
        if idx >= 0 {
            let it = f.items[idx]
            m.add(L.s("Открыть", "Open")) { p.close(); App.shared.launch(it) }
            m.add(L.s("Показать в Finder", "Show in Finder")) { App.shared.reveal(it) }
            m.sep()
            if it.owned { m.add(L.s("Вернуть на рабочий стол", "Put back on desktop")) { App.shared.removeItem(f, it) } }
            else { m.add(L.s("Убрать из папки", "Remove from folder")) { App.shared.removeItem(f, it) } }
        } else {
            m.add(L.s("Добавить файлы и программы…", "Add files and programs…")) { App.shared.addDialog(f) }
            m.add(L.s("Переименовать", "Rename")) { p.beginRename() }
        }
        p.hold += 1
        NSMenu.popUpContextMenu(m.menu, with: event, for: self)
        p.hold -= 1
    }

    // приём файлов и перестановка значков
    override func draggingEntered(_ sender: NSDraggingInfo) -> NSDragOperation { return App.shared.dropOperation(sender) }
    override func draggingUpdated(_ sender: NSDraggingInfo) -> NSDragOperation { return App.shared.dropOperation(sender) }
    override func performDragOperation(_ sender: NSDraggingInfo) -> Bool {
        guard let p = panel else { return false }
        return App.shared.handleDrop(sender, target: p.folder, index: index(at: convert(sender.draggingLocation, from: nil)))
    }
}

// MARK: - Settings window

final class MainWindowController: NSObject, NSWindowDelegate {
    let window: NSWindow

    override init() {
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 460, height: 520), styleMask: [.titled, .closable, .fullSizeContentView],
                          backing: .buffered, defer: false)
        super.init()
        window.titlebarAppearsTransparent = true
        window.titleVisibility = .hidden
        window.isMovableByWindowBackground = true
        window.isReleasedWhenClosed = false
        window.delegate = self
        build()
    }

    func build() {
        let a = App.shared
        let st = a.data.settings
        let fx = NSVisualEffectView()
        fx.material = .sidebar
        fx.blendingMode = .behindWindow
        fx.state = .active
        let stack = NSStackView()
        stack.orientation = .vertical
        stack.alignment = .leading
        stack.spacing = 14
        stack.edgeInsets = NSEdgeInsets(top: 34, left: 26, bottom: 22, right: 26)
        stack.translatesAutoresizingMaskIntoConstraints = false
        fx.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: fx.leadingAnchor), stack.trailingAnchor.constraint(equalTo: fx.trailingAnchor),
            stack.topAnchor.constraint(equalTo: fx.topAnchor), stack.bottomAnchor.constraint(equalTo: fx.bottomAnchor)])

        let head = NSStackView()
        head.spacing = 14
        let icon = NSImageView(image: NSApp.applicationIconImage ?? NSImage())
        icon.widthAnchor.constraint(equalToConstant: 56).isActive = true
        icon.heightAnchor.constraint(equalToConstant: 56).isActive = true
        let t = NSTextField(labelWithString: "Gelass")
        t.font = .boldSystemFont(ofSize: 22)
        let d = NSTextField(labelWithString: L.s("Стеклянные папки на рабочем столе — как на телефоне", "Glass folders on your desktop — just like on a phone"))
        d.textColor = .secondaryLabelColor
        let tv = NSStackView(views: [t, d])
        tv.orientation = .vertical
        tv.alignment = .leading
        tv.spacing = 2
        head.addArrangedSubview(icon)
        head.addArrangedSubview(tv)
        stack.addArrangedSubview(head)

        let nb = NSButton(title: L.s("Новая папка", "New folder"), target: self, action: #selector(newFolder))
        nb.bezelStyle = .rounded
        nb.keyEquivalent = "\r"
        nb.controlSize = .large
        stack.addArrangedSubview(nb)

        func row(_ text: String, _ control: NSView) {
            let l = NSTextField(labelWithString: text)
            let r = NSStackView(views: [l, NSView(), control])
            r.distribution = .fill
            r.translatesAutoresizingMaskIntoConstraints = false
            stack.addArrangedSubview(r)
            r.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -52).isActive = true
        }
        let sl = NSSlider(value: st.opacity, minValue: 0.3, maxValue: 1, target: self, action: #selector(opacityChanged(_:)))
        sl.widthAnchor.constraint(equalToConstant: 180).isActive = true
        row(L.s("Прозрачность стекла", "Glass transparency"), sl)

        let sz = NSPopUpButton(frame: .zero, pullsDown: false)
        sz.addItems(withTitles: [L.s("Маленькие", "Small"), L.s("Средние", "Medium"), L.s("Большие", "Large")])
        sz.selectItem(at: st.size)
        sz.target = self
        sz.action = #selector(sizeChanged(_:))
        row(L.s("Размер папок", "Folder size"), sz)

        if #available(macOS 13.0, *) {
            let au = NSSwitch()
            au.state = st.autostart ? .on : .off
            au.target = self
            au.action = #selector(autostartChanged(_:))
            row(L.s("Открывать при входе в систему", "Open at login"), au)
        }

        let lang = NSPopUpButton(frame: .zero, pullsDown: false)
        lang.addItems(withTitles: ["Русский", "English"])
        lang.selectItem(at: L.ru ? 0 : 1)
        lang.target = self
        lang.action = #selector(langChanged(_:))
        row(L.s("Язык", "Language"), lang)

        let how = NSTextField(wrappingLabelWithString: L.s(
            "1. Перетащите значок с рабочего стола на стеклянную папку — он уберётся внутрь.\n2. Нажмите на папку, чтобы открыть её.\n3. Вытащите значок из папки обратно на рабочий стол.\n4. Правый клик по папке — переименовать, добавить, удалить.",
            "1. Drag an icon from the desktop onto a glass folder — it moves inside.\n2. Click a folder to open it.\n3. Drag an icon out of the folder back onto the desktop.\n4. Right-click a folder to rename, add or delete."))
        how.textColor = .secondaryLabelColor
        how.preferredMaxLayoutWidth = 400
        stack.addArrangedSubview(how)

        let ver = NSTextField(labelWithString: "Gelass \(appVersion) · \(copyrightText)")
        ver.textColor = .tertiaryLabelColor
        ver.font = .systemFont(ofSize: 11)
        let ub = NSButton(title: L.s("Удалить…", "Uninstall…"), target: self, action: #selector(uninstall))
        ub.bezelStyle = .rounded
        let qb = NSButton(title: L.s("Выход", "Quit"), target: self, action: #selector(quit))
        qb.bezelStyle = .rounded
        let db = NSButton(title: L.s("Готово", "Done"), target: self, action: #selector(done))
        db.bezelStyle = .rounded
        let foot = NSStackView(views: [ver, NSView(), ub, qb, db])
        foot.translatesAutoresizingMaskIntoConstraints = false
        stack.addArrangedSubview(foot)
        foot.widthAnchor.constraint(equalTo: stack.widthAnchor, constant: -52).isActive = true

        window.contentView = fx
        window.setContentSize(fx.fittingSize.width > 0 ? NSSize(width: 480, height: max(420, fx.fittingSize.height)) : NSSize(width: 480, height: 520))
    }

    func show() {
        if !window.isVisible { window.center() }
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    @objc func newFolder() { window.orderOut(nil); App.shared.createFolder(rename: true) }
    @objc func opacityChanged(_ s: NSSlider) { App.shared.setOpacity(s.doubleValue) }
    @objc func sizeChanged(_ p: NSPopUpButton) { App.shared.setSize(p.indexOfSelectedItem) }
    @objc func autostartChanged(_ s: NSSwitch) { App.shared.setAutostart(s.state == .on) }
    @objc func langChanged(_ p: NSPopUpButton) { App.shared.setLanguage(p.indexOfSelectedItem == 0 ? "ru" : "en") }
    @objc func uninstall() { App.shared.uninstall() }
    @objc func quit() { App.shared.quit() }
    @objc func done() { window.orderOut(nil) }
}

// MARK: - Application

final class App: NSObject, NSApplicationDelegate {
    static let shared = App()
    var data = AppData()
    var widgets: [String: FolderWidget] = [:]
    var panel: FolderPanel?
    var main: MainWindowController?
    var statusItem: NSStatusItem?
    var trayMenu: GlassMenu?
    var internalDrop = false

    var scale: CGFloat { return [0.85, 1.0, 1.2][max(0, min(2, data.settings.size))] }

    func applicationDidFinishLaunching(_ n: Notification) {
        // уже запущен — показываем его окно и выходим
        let me = NSRunningApplication.current
        if let other = NSRunningApplication.runningApplications(withBundleIdentifier: Bundle.main.bundleIdentifier ?? "com.geshan.gelass")
            .first(where: { $0.processIdentifier != me.processIdentifier }) {
            other.activate(options: [])
            NSApp.terminate(nil)
            return
        }
        NSApp.setActivationPolicy(.accessory)
        data = Store.load()
        L.set(data.settings.language)
        try? FileManager.default.createDirectory(at: Store.itemsDir, withIntermediateDirectories: true)
        recoverOrphans()
        let first = !data.settings.firstRunDone
        if first {
            data.settings.firstRunDone = true
            if data.folders.isEmpty { _ = newFolder(L.s("Мои программы", "My Programs"), at: defaultSpot()) }
            syncAutostart()
            save()
        }
        for f in data.folders { clampOnScreen(f); addWidget(f) }
        setupStatusItem()
        NotificationCenter.default.addObserver(self, selector: #selector(screensChanged), name: NSApplication.didChangeScreenParametersNotification, object: nil)
        NSWorkspace.shared.notificationCenter.addObserver(self, selector: #selector(spaceChanged), name: NSWorkspace.activeSpaceDidChangeNotification, object: nil)
        if first || !launchedAtLogin() { showMain() }
        // проверка при сборке: кладём файлы со стола в первую папку и открываем её
        if ProcessInfo.processInfo.environment["GELASS_SELFTEST"] == "1", let f = data.folders.first {
            DispatchQueue.main.asyncAfter(deadline: .now() + 2) {
                self.main?.window.orderOut(nil)
                let names = (try? FileManager.default.contentsOfDirectory(atPath: Store.desktop.path)) ?? []
                self.addPaths(f, names.filter { !$0.hasPrefix(".") }.map { Store.desktop.appendingPathComponent($0).path }, index: -1)
                self.openFolder(f)
            }
        }
    }

    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows flag: Bool) -> Bool {
        showMain()
        return true
    }

    func launchedAtLogin() -> Bool {
        // при входе в систему macOS запускает программу без событий «открыть»; отличаем по времени с загрузки входа
        guard let ev = NSAppleEventManager.shared().currentAppleEvent, ev.eventID == AEEventID(kAEOpenApplication) else { return false }
        return ev.paramDescriptor(forKeyword: AEKeyword(keyAEPropData))?.enumCodeValue == OSType(keyAELaunchedAsLogInItem)
    }

    @objc func screensChanged() { for w in widgets.values { clampOnScreen(w.folder); w.window.setFrameOrigin(NSPoint(x: w.folder.x, y: w.folder.y)) } }
    @objc func spaceChanged() { for w in widgets.values { w.window.orderFront(nil) } }

    func setupStatusItem() {
        let si = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let img = NSApp.applicationIconImage?.copy() as? NSImage {
            img.size = NSSize(width: 18, height: 18)
            si.button?.image = img
        }
        si.button?.toolTip = "Gelass"
        let m = GlassMenu()
        m.add(L.s("Открыть Gelass", "Open Gelass")) { App.shared.showMain() }
        m.add(L.s("Новая папка", "New folder")) { App.shared.createFolder(rename: true) }
        m.sep()
        m.add(L.s("Выход", "Quit")) { App.shared.quit() }
        si.menu = m.menu
        trayMenu = m
        statusItem = si
    }

    func save() { Store.save(data) }

    func recoverOrphans() {
        let known = Set(data.folders.flatMap { $0.items }.filter { $0.owned }.map { URL(fileURLWithPath: $0.path).standardizedFileURL.path })
        guard let names = try? FileManager.default.contentsOfDirectory(atPath: Store.itemsDir.path) else { return }
        let lost = names.map { Store.itemsDir.appendingPathComponent($0).standardizedFileURL.path }.filter { !known.contains($0) && !$0.hasSuffix("/.DS_Store") }
        if lost.isEmpty { return }
        let name = L.s("Найденные", "Recovered")
        let rf = data.folders.first(where: { $0.name == name }) ?? newFolder(name, at: defaultSpot())
        for p in lost { rf.items.append(Item(name: Store.displayName(p), path: p, owned: true)) }
        save()
        Store.log("recovered \(lost.count) items")
    }

    // MARK: folders
    func defaultSpot() -> NSPoint {
        // значки Finder по умолчанию стоят справа — папки Gelass ставим слева сверху
        let va = (NSScreen.main ?? NSScreen.screens[0]).visibleFrame
        let w = FolderWidget.W, h = FolderWidget.H, gap = 8 * scale
        for col in 0..<8 {
            for row in 0..<8 {
                let r = NSRect(x: va.minX + 16 * scale + CGFloat(col) * (w + gap), y: va.maxY - 12 * scale - CGFloat(row + 1) * (h + gap), width: w, height: h)
                if r.minY < va.minY { break }
                if !data.folders.contains(where: { NSRect(x: $0.x, y: $0.y, width: Double(w), height: Double(h)).intersects(r) }) { return r.origin }
            }
        }
        return NSPoint(x: va.minX + 40, y: va.maxY - h - 40)
    }

    func clampOnScreen(_ f: Folder) {
        let r = NSRect(x: f.x, y: f.y, width: Double(FolderWidget.W), height: Double(FolderWidget.H))
        let scr = NSScreen.screens.first(where: { $0.visibleFrame.intersects(r) }) ?? NSScreen.main ?? NSScreen.screens[0]
        let va = scr.visibleFrame
        f.x = Double(max(va.minX, min(r.minX, va.maxX - r.width)))
        f.y = Double(max(va.minY, min(r.minY, va.maxY - r.height)))
    }

    func newFolder(_ name: String, at p: NSPoint) -> Folder {
        let f = Folder(name: name, x: Double(p.x), y: Double(p.y))
        data.folders.append(f)
        return f
    }

    func addWidget(_ f: Folder) { widgets[f.id] = FolderWidget(folder: f) }

    func createFolder(rename: Bool) {
        let f = newFolder(L.s("Новая папка", "New Folder"), at: defaultSpot())
        addWidget(f)
        save()
        if rename { DispatchQueue.main.asyncAfter(deadline: .now() + 0.15) { self.openFolder(f, rename: true) } }
    }

    func openFolder(_ f: Folder, rename: Bool = false) {
        panel?.close()
        cleanupMissing(f)
        guard let w = widgets[f.id] else { return }
        let p = FolderPanel(folder: f, center: w.tileScreenCenter)
        panel = p
        p.open(rename: rename)
    }

    func panelClosed(_ p: FolderPanel) { if panel === p { panel = nil } }

    func folderChanged(_ f: Folder) {
        widgets[f.id]?.refresh()
        if let p = panel, p.folder === f, !p.closing { p.refresh() }
        save()
    }

    func cleanupMissing(_ f: Folder) {
        let before = f.items.count
        f.items.removeAll { $0.owned && !Store.exists($0.path) }
        if f.items.count != before { folderChanged(f) }
    }

    func confirm(_ title: String, _ text: String, _ yes: String) -> Bool {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        a.alertStyle = .warning
        a.addButton(withTitle: yes)
        a.addButton(withTitle: L.s("Отмена", "Cancel"))
        if #available(macOS 11.0, *) { a.buttons.first?.hasDestructiveAction = true }
        NSApp.activate(ignoringOtherApps: true)
        var ok = false
        if let p = panel { p.withHold { ok = a.runModal() == .alertFirstButtonReturn } } else { ok = a.runModal() == .alertFirstButtonReturn }
        return ok
    }

    func info(_ title: String, _ text: String) {
        let a = NSAlert()
        a.messageText = title
        a.informativeText = text
        NSApp.activate(ignoringOtherApps: true)
        if let p = panel { p.withHold { _ = a.runModal() } } else { _ = a.runModal() }
    }

    func deleteFolder(_ f: Folder) {
        if !f.items.isEmpty {
            let owned = f.items.contains { $0.owned }
            let text = (owned ? L.s("Всё, что вы перенесли сюда с рабочего стола, вернётся на рабочий стол. ", "Everything you moved here from the desktop will be put back on the desktop. ") : "")
                + L.s("С компьютера ничего не удаляется.", "Nothing will be deleted from your Mac.")
            if !confirm(L.s("Удалить папку «\(f.name)»?", "Delete \u{2018}\(f.name)\u{2019}?"), text, L.s("Удалить", "Delete")) { return }
        }
        for it in f.items where returnToDesktop(it) { f.items.removeAll { $0 === it } }
        if let first = f.items.first { folderChanged(f); cantReturn(first); return }
        if let p = panel, p.folder === f { p.close() }
        data.folders.removeAll { $0 === f }
        widgets.removeValue(forKey: f.id)?.close()
        save()
    }

    // MARK: items
    func addPaths(_ f: Folder, _ paths: [String], index: Int) {
        var idx = (index < 0 || index > f.items.count) ? f.items.count : index
        for raw in paths {
            let p = raw.hasSuffix("/") && raw.count > 1 ? String(raw.dropLast()) : raw
            if p.hasPrefix(Store.itemsDir.path + "/") || f.items.contains(where: { $0.path == p }) { continue }
            let it = Item(name: Store.displayName(p), path: p, owned: false)
            // то, что лежит на рабочем столе, кладём внутрь — оно исчезает со стола, как на телефоне
            if Store.onDesktop(p) && Store.exists(p) {
                let dest = Store.unique(Store.itemsDir.appendingPathComponent(URL(fileURLWithPath: p).lastPathComponent))
                do {
                    try FileManager.default.moveItem(atPath: p, toPath: dest.path)
                    it.path = dest.path
                    it.owned = true
                } catch { Store.log("move failed \(p): \(error)") }
            }
            f.items.insert(it, at: idx)
            idx += 1
        }
        folderChanged(f)
    }

    @discardableResult
    func returnToDesktop(_ it: Item) -> Bool {
        if !it.owned || !Store.exists(it.path) { return true }
        let dest = Store.unique(Store.desktop.appendingPathComponent(URL(fileURLWithPath: it.path).lastPathComponent))
        do {
            try FileManager.default.moveItem(atPath: it.path, toPath: dest.path)
            Icons.forget(it.path)
            return true
        } catch { Store.log("return failed \(it.path): \(error)"); return false }
    }

    func cantReturn(_ it: Item) {
        info(L.s("Не удалось вернуть «\(it.name)» на рабочий стол", "Couldn\u{2019}t move \u{2018}\(it.name)\u{2019} back to the desktop"),
             L.s("Разрешите Gelass доступ к папке «Рабочий стол» в Системных настройках → Конфиденциальность и безопасность → Файлы и папки и попробуйте ещё раз.",
                 "Allow Gelass to access the Desktop folder in System Settings → Privacy & Security → Files and Folders, then try again."))
    }

    func removeItem(_ f: Folder, _ it: Item) {
        if !returnToDesktop(it) { cantReturn(it); return }
        f.items.removeAll { $0 === it }
        folderChanged(f)
    }

    func launch(_ it: Item) {
        if !NSWorkspace.shared.open(URL(fileURLWithPath: it.path)) {
            info(L.s("Не удалось открыть «\(it.name)»", "Couldn\u{2019}t open \u{2018}\(it.name)\u{2019}"), it.path)
        }
    }

    func reveal(_ it: Item) { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: it.path)]) }

    func addDialog(_ f: Folder) {
        let d = NSOpenPanel()
        d.title = L.s("Что добавить?", "What would you like to add?")
        d.prompt = L.s("Добавить", "Add")
        d.canChooseFiles = true
        d.canChooseDirectories = true
        d.allowsMultipleSelection = true
        d.treatsFilePackagesAsDirectories = false
        d.resolvesAliases = false
        d.directoryURL = Store.desktop
        NSApp.activate(ignoringOtherApps: true)
        var res: NSApplication.ModalResponse = .cancel
        if let p = panel { p.withHold { res = d.runModal() } } else { res = d.runModal() }
        if res == .OK { addPaths(f, d.urls.map { $0.path }, index: -1) }
    }

    // MARK: drag and drop
    func dropOperation(_ sender: NSDraggingInfo) -> NSDragOperation {
        let pb = sender.draggingPasteboard
        if pb.string(forType: itemPasteboardType) != nil { return .move }
        if pb.canReadObject(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) {
            // никогда не просим Finder перенести файл: переносим сами
            let mask = sender.draggingSourceOperationMask
            if mask.contains(.link) { return .link }
            if mask.contains(.copy) { return .copy }
            return .generic
        }
        return []
    }

    func handleDrop(_ sender: NSDraggingInfo, target: Folder, index: Int) -> Bool {
        let pb = sender.draggingPasteboard
        if let s = pb.string(forType: itemPasteboardType) {
            let parts = s.split(separator: "|").map(String.init)
            guard parts.count == 2, let src = data.folders.first(where: { $0.id == parts[0] }),
                  let it = src.items.first(where: { $0.id == parts[1] }), let old = src.items.firstIndex(where: { $0 === it }) else { return false }
            internalDrop = true
            src.items.remove(at: old)
            var idx = index
            if src === target && idx > old { idx -= 1 }
            if idx < 0 || idx > target.items.count { idx = target.items.count }
            target.items.insert(it, at: idx)
            if src !== target { folderChanged(src) }
            folderChanged(target)
            return true
        }
        guard let urls = pb.readObjects(forClasses: [NSURL.self], options: [.urlReadingFileURLsOnly: true]) as? [URL], !urls.isEmpty else { return false }
        let paths = urls.map { $0.path }
        // переносим сразу после того, как Finder закончит перетаскивание
        DispatchQueue.main.async { self.addPaths(target, paths, index: index) }
        return true
    }

    // MARK: settings
    func setOpacity(_ v: Double) {
        data.settings.opacity = v
        for w in widgets.values { w.refresh() }
        save()
    }

    func setSize(_ v: Int) {
        data.settings.size = v
        panel?.close()
        for w in widgets.values {
            w.glass.layer?.cornerRadius = 18 * scale
            w.refresh()
        }
        save()
    }

    func setAutostart(_ v: Bool) {
        data.settings.autostart = v
        syncAutostart()
        save()
    }

    func syncAutostart() {
        if #available(macOS 13.0, *) {
            do {
                if data.settings.autostart { if SMAppService.mainApp.status != .enabled { try SMAppService.mainApp.register() } }
                else if SMAppService.mainApp.status == .enabled { try SMAppService.mainApp.unregister() }
            } catch { Store.log("login item: \(error)") }
        }
    }

    func setLanguage(_ lang: String) {
        data.settings.language = lang
        L.set(lang)
        let pairs = [("Мои программы", "My Programs"), ("Новая папка", "New Folder"), ("Найденные", "Recovered")]
        for f in data.folders {
            for (ru, en) in pairs where f.name == ru || f.name == en {
                f.name = L.ru ? ru : en
                widgets[f.id]?.refresh()
            }
        }
        save()
        if let st = statusItem { NSStatusBar.system.removeStatusItem(st) }
        setupStatusItem()
        main?.build()
    }

    func showMain() {
        if main == nil { main = MainWindowController() }
        main?.show()
    }

    func uninstall() {
        if !confirm(L.s("Удалить Gelass?", "Uninstall Gelass?"),
                    L.s("Всё, что вы перенесли в папки, вернётся на рабочий стол, а Gelass закроется. После этого перетащите Gelass из папки «Программы» в Корзину.",
                        "Everything you moved into folders will be put back on the desktop and Gelass will quit. Then drag Gelass from Applications to the Bin."),
                    L.s("Удалить", "Uninstall")) { return }
        var left = 0
        for f in data.folders { for it in f.items where !returnToDesktop(it) { left += 1 } }
        data.settings.autostart = false
        syncAutostart()
        if left == 0 { try? FileManager.default.removeItem(at: Store.supportDir) } else { save() }
        NSWorkspace.shared.activateFileViewerSelecting([Bundle.main.bundleURL])
        NSApp.terminate(nil)
    }

    func quit() {
        save()
        panel?.close()
        NSApp.terminate(nil)
    }
}

let application = NSApplication.shared
application.delegate = App.shared
application.run()
