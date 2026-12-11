// 随口问：一个悬浮的、问完就丢的问答小窗。
// 只用 AppKit，不存任何对话；每次提问只把这一句话发给 DeepSeek。

import AppKit
import Carbon.HIToolbox
import ServiceManagement

// MARK: - 可以改的设置

#if DEBUG
// 只在测试版里：可以把接口换成本机的假服务器，正式版没有这段。
let apiURL = URL(string: ProcessInfo.processInfo.environment["SKW_API_URL"] ?? "https://api.deepseek.com/chat/completions")!
#else
let apiURL = URL(string: "https://api.deepseek.com/chat/completions")!
#endif
let modelName = "deepseek-flash"
let systemPrompt = """
你是一个随口问答助手。直接给出答案，不寒暄，不反问，尽量在三五句话内说完；\
问题需要时可以多写几句。用户用什么语言问，就用什么语言答；\
问某个词用英文怎么说，先给最常用的说法，再补一句用法区别。\
只用纯文本，不要用 Markdown 符号（不要星号、井号、反引号）。\
你可以联网搜索。翻译、常识这类问题直接回答，不用搜；\
需要最新信息、价格、具体链接，或者你拿不准的事实，就先搜再答。\
只给搜索结果里真实存在的链接，不要编链接；搜不到就直说没搜到。\
用户追问时结合前面的对话回答。
"""
// 让模型自己决定要不要搜索、要不要读用户贴的链接。搜索本身不另收费，只算模型的字数。
let webTools: [[String: String]] = [["type": "deepseek_web_search"], ["type": "deepseek_read_url"]]
let maxSources = 5
let appVersion = "1.0.0"
let keyPageURL = URL(string: "https://platform.deepseek.com/api_keys")!
let welcomeText = """
这是随口问：问一句，答完就走，关掉小窗就清空，不留记录。

· 点屏幕上的「问」圆球，或按 Option + A 呼出；圆球可以拖到任何地方
· 第一次提问时会请你填一个 DeepSeek API Key（自己在 platform.deepseek.com 申请，按用量付费）
· 右键点圆球：设置 Key、开机自动启动、退出
"""
// 全局快捷键：Option + A
let hotKeyCode = UInt32(kVK_ANSI_A)
let hotKeyModifiers = UInt32(optionKey)

// MARK: - API Key 存在本机的一个只有自己能读的文件里

enum KeyStore {
    static var dir: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("SuiKouWen", isDirectory: true)
    }
    static var file: URL { dir.appendingPathComponent("deepseek-key") }

    static func load() -> String? {
        #if DEBUG
        if ProcessInfo.processInfo.environment["SKW_NOKEY"] != nil { return nil }
        if let k = ProcessInfo.processInfo.environment["SKW_KEY"] { return k }
        #endif
        guard let s = try? String(contentsOf: file, encoding: .utf8) else { return nil }
        let t = s.trimmingCharacters(in: .whitespacesAndNewlines)
        return t.isEmpty ? nil : t
    }

    static func save(_ key: String) throws {
        try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        try key.write(to: file, atomically: true, encoding: .utf8)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
    }
}

// MARK: - 悬浮球

final class BubbleView: NSView {
    var onClick: (() -> Void)?
    var onMoving: (() -> Void)?
    var onMoved: (() -> Void)?
    var menuProvider: (() -> NSMenu)?

    private var downMouse = NSPoint.zero
    private var downOrigin = NSPoint.zero
    private var dragged = false

    override func draw(_ dirtyRect: NSRect) {
        let attrs: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 19, weight: .semibold),
            .foregroundColor: NSColor.labelColor.withAlphaComponent(0.88),
        ]
        let text = NSAttributedString(string: "问", attributes: attrs)
        let size = text.size()
        text.draw(at: NSPoint(x: (bounds.width - size.width) / 2, y: (bounds.height - size.height) / 2))
    }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func mouseDown(with event: NSEvent) {
        downMouse = NSEvent.mouseLocation
        downOrigin = window?.frame.origin ?? .zero
        dragged = false
    }

    override func mouseDragged(with event: NSEvent) {
        let p = NSEvent.mouseLocation
        let dx = p.x - downMouse.x, dy = p.y - downMouse.y
        if !dragged && hypot(dx, dy) < 4 { return }
        dragged = true
        window?.setFrameOrigin(NSPoint(x: downOrigin.x + dx, y: downOrigin.y + dy))
        onMoving?()
    }

    override func mouseUp(with event: NSEvent) {
        if dragged { onMoved?() } else { onClick?() }
    }

    override func rightMouseDown(with event: NSEvent) {
        guard let menu = menuProvider?() else { return }
        NSMenu.popUpContextMenu(menu, with: event, for: self)
    }
}

final class BubblePanel: NSPanel {
    override var canBecomeKey: Bool { false }
    override var canBecomeMain: Bool { false }
}

// MARK: - 问答小窗

final class AskPanel: NSPanel {
    var onEscape: (() -> Void)?
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }

    override func cancelOperation(_ sender: Any?) { onEscape?() }

    // 这个小窗不抢别的 App 的焦点，所以复制粘贴这些快捷键要自己接。
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        if event.type == .keyDown, flags == .command, let ch = event.charactersIgnoringModifiers?.lowercased() {
            var sel: Selector?
            switch ch {
            case "v": sel = #selector(NSText.paste(_:))
            case "c": sel = #selector(NSText.copy(_:))
            case "x": sel = #selector(NSText.cut(_:))
            case "a": sel = #selector(NSText.selectAll(_:))
            case "z": sel = Selector(("undo:"))
            default: break
            }
            if let sel, let responder = firstResponder, responder.tryToPerform(sel, with: nil) { return true }
        }
        return super.performKeyEquivalent(with: event)
    }
}

// MARK: - 毛玻璃底

/// macOS 26 用系统的玻璃效果；更早的系统退回到普通的毛玻璃。
func makeGlass(frame: NSRect, cornerRadius: CGFloat, content: NSView) -> NSView {
    content.frame = NSRect(origin: .zero, size: frame.size)
    content.autoresizingMask = [.width, .height]
    if #available(macOS 26.0, *) {
        let glass = NSGlassEffectView(frame: frame)
        glass.cornerRadius = cornerRadius
        glass.style = .regular
        glass.contentView = content
        return glass
    } else {
        let v = NSVisualEffectView(frame: frame)
        v.material = .hudWindow
        v.blendingMode = .behindWindow
        v.state = .active
        v.wantsLayer = true
        v.layer?.cornerRadius = cornerRadius
        v.layer?.masksToBounds = true
        v.layer?.borderWidth = 0.5
        v.layer?.borderColor = NSColor.white.withAlphaComponent(0.28).cgColor
        v.addSubview(content)
        return v
    }
}

// MARK: - 主逻辑

final class AppDelegate: NSObject, NSApplicationDelegate, NSTextFieldDelegate {
    let bubbleSize: CGFloat = 48
    let panelWidth: CGFloat = 480
    let pad: CGFloat = 20
    let collapsedHeight: CGFloat = 60
    let maxAnswerHeight: CGFloat = 380
    let margin: CGFloat = 16          // 窗口比玻璃大一圈，给阴影留位置
    let panelRadius: CGFloat = 26

    var bubble: BubblePanel!
    var panel: AskPanel!
    var input: NSTextField!
    var icon: NSImageView!
    var separator: NSBox!
    var scroll: NSScrollView!
    var textView: NSTextView!
    var hint: NSTextField!
    var copyButton: NSButton!

    var task: Task<Void, Never>?
    var answer = ""
    var pendingQuestion: String?

    // 小窗开着的时候记住前几轮，方便追问；关掉就全部清空。
    var history: [[String: Any]] = []
    var currentQuestion: String?
    var turnID = 0
    var questionStart = 0        // 当前问题在文字区里的起点
    var answerStart = 0          // 当前回答在文字区里的起点
    var userScrolled = false
    var showingWelcome = false
    var pinnedY: CGFloat = 0
    let maxTurns = 6
    let firstPlaceholder = "随口问一句，回车发送"
    let followPlaceholder = "接着问，或按 Esc 清空"

    lazy var questionAttrs: [NSAttributedString.Key: Any] = {
        let ps = NSMutableParagraphStyle()
        ps.lineSpacing = 3
        ps.paragraphSpacing = 5
        return [.font: NSFont.systemFont(ofSize: 13, weight: .medium),
                .foregroundColor: NSColor.secondaryLabelColor, .paragraphStyle: ps]
    }()

    func setPlaceholder(_ text: String) {
        input.placeholderAttributedString = NSAttributedString(string: text, attributes: [
            .font: NSFont.systemFont(ofSize: 19, weight: .regular),
            .foregroundColor: NSColor.tertiaryLabelColor,
        ])
    }
    let session = URLSession(configuration: .ephemeral)   // 不留缓存和 cookie
    var hotKeyRef: EventHotKeyRef?

    lazy var answerAttrs: [NSAttributedString.Key: Any] = {
        let ps = NSMutableParagraphStyle()
        ps.lineSpacing = 6
        return [.font: NSFont.systemFont(ofSize: 15), .foregroundColor: NSColor.labelColor, .paragraphStyle: ps]
    }()

    func applicationDidFinishLaunching(_ notification: Notification) {
        buildMainMenu()
        buildBubble()
        buildPanel()
        #if DEBUG
        if CommandLine.arguments.contains("--headless") {
            bubble.orderOut(nil)        // 不显示、不占快捷键，只在后台跑一遍问答
            runDebugHooks()
            return
        }
        #endif
        registerHotKey()
        if CommandLine.arguments.contains("--show") { showPanel() }
        if KeyStore.load() == nil && !UserDefaults.standard.bool(forKey: "welcomed") {
            UserDefaults.standard.set(true, forKey: "welcomed")
            showPanel()
            showingWelcome = true
            setAnswer(welcomeText, color: .secondaryLabelColor)
        }
        #if DEBUG
        runDebugHooks()
        #endif
    }

    #if DEBUG
    // 测试用：--ask "问题" 自动提问；--snapshot 路径 过几秒把小窗画成图片后退出。
    func runDebugHooks() {
        let args = CommandLine.arguments
        if args.contains("--regular") { NSApp.setActivationPolicy(.regular) }
        if args.contains("--dark") { NSApp.appearance = NSAppearance(named: .darkAqua) }
        if let i = args.firstIndex(of: "--ask"), i + 1 < args.count {
            if !args.contains("--headless") {
                positionPanel()
                panel.orderFrontRegardless()   // 测试时不抢键盘
            }
            input.stringValue = args[i + 1]
            submit()
        }
        if let i = args.firstIndex(of: "--ask2"), i + 1 < args.count {
            let delay = args.contains("--headless") ? 25.0 : 2.5
            DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [self] in
                print("---- 第一问的全部文字 ----\n" + textView.string)
                input.stringValue = args[i + 1]
                submit()
            }
        }
        if let i = args.firstIndex(of: "--snapshot"), i + 1 < args.count {
            let path = args[i + 1]
            DispatchQueue.main.asyncAfter(deadline: .now() + (args.contains("--headless") ? 55 : 5)) { [self] in
                print("---- 全部文字 ----\n" + textView.string)
                print("history has tool calls:", history.map { $0["server_tool_calls"] != nil })
                snapshot(panel.contentView!, to: path + "-panel.png")
                snapshot(bubble.contentView!, to: path + "-bubble.png")
                if args.contains("--stay") { return }
                print("panel frame:", panel.frame, "key:", panel.isKeyWindow, "visible:", panel.isVisible)
                print("bubble frame:", bubble.frame)
                print("answer:", answer)
                print("history roles:", history.map { $0["role"] as? String ?? "" })
                print("clip bounds:", scroll.contentView.bounds, "flipped:", scroll.contentView.isFlipped, "text frame:", textView.frame, "scroll frame:", scroll.frame)
                NSApp.terminate(nil)
            }
        }
    }

    func snapshot(_ view: NSView, to path: String) {
        guard let rep = view.bitmapImageRepForCachingDisplay(in: view.bounds) else { return }
        view.cacheDisplay(in: view.bounds, to: rep)
        let img = NSImage(size: view.bounds.size)
        img.lockFocus()
        NSColor.windowBackgroundColor.setFill()
        NSRect(origin: .zero, size: view.bounds.size).fill()
        rep.draw(in: NSRect(origin: .zero, size: view.bounds.size))
        img.unlockFocus()
        if let tiff = img.tiffRepresentation, let out = NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]) {
            try? out.write(to: URL(fileURLWithPath: path))
        }
    }
    #endif

    // MARK: 菜单（只为了让输入 Key 的对话框里能粘贴）

    func buildMainMenu() {
        let main = NSMenu()
        let editItem = NSMenuItem()
        let edit = NSMenu(title: "编辑")
        edit.addItem(withTitle: "撤销", action: Selector(("undo:")), keyEquivalent: "z")
        edit.addItem(withTitle: "剪切", action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        edit.addItem(withTitle: "拷贝", action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        edit.addItem(withTitle: "粘贴", action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        edit.addItem(withTitle: "全选", action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        editItem.submenu = edit
        main.addItem(editItem)
        NSApp.mainMenu = main
    }

    // MARK: 悬浮球

    /// 悬浮球看得见的那个圆（窗口比它大一圈）。
    var bubbleRect: NSRect { bubble.frame.insetBy(dx: margin, dy: margin) }

    var defaultBubbleOrigin: NSPoint {
        guard let vf = NSScreen.main?.visibleFrame else { return .zero }
        return NSPoint(x: vf.maxX - bubbleSize - 28, y: vf.maxY - bubbleSize - 120)
    }

    func buildBubble() {
        var origin = defaultBubbleOrigin
        let d = UserDefaults.standard
        if d.object(forKey: "bubbleX") != nil {
            origin = NSPoint(x: d.double(forKey: "bubbleX"), y: d.double(forKey: "bubbleY"))
        }
        let side = bubbleSize + margin * 2
        let frame = NSRect(x: origin.x - margin, y: origin.y - margin, width: side, height: side)
        bubble = BubblePanel(contentRect: frame, styleMask: [.borderless, .nonactivatingPanel],
                             backing: .buffered, defer: false)
        bubble.isOpaque = false
        bubble.backgroundColor = .clear
        bubble.hasShadow = false
        bubble.level = .floating
        bubble.hidesOnDeactivate = false
        bubble.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]

        let view = BubbleView(frame: NSRect(x: 0, y: 0, width: bubbleSize, height: bubbleSize))
        view.toolTip = "点一下提问（⌥A），按住可以拖动，右键是设置"
        view.onClick = { [weak self] in self?.bubbleClicked() }
        view.onMoving = { [weak self] in self?.positionPanel() }
        view.onMoved = { [weak self] in self?.saveBubblePosition() }
        view.menuProvider = { [weak self] in self?.buildContextMenu() ?? NSMenu() }

        let root = NSView(frame: NSRect(x: 0, y: 0, width: side, height: side))
        let glass = makeGlass(frame: NSRect(x: margin, y: margin, width: bubbleSize, height: bubbleSize),
                              cornerRadius: bubbleSize / 2, content: view)
        root.addSubview(softShadow(for: glass.frame, cornerRadius: bubbleSize / 2, in: root.bounds))
        root.addSubview(glass)
        bubble.contentView = root

        keepBubbleOnScreen()
        bubble.orderFrontRegardless()
    }

    /// 玻璃外面一圈很淡的阴影。中间挖空，不会把玻璃本身压暗。
    func softShadow(for rect: NSRect, cornerRadius: CGFloat, in bounds: NSRect) -> NSView {
        let v = NSView(frame: bounds)
        v.autoresizingMask = [.width, .height]
        v.wantsLayer = true
        let shadow = CALayer()
        shadow.name = "shadow"
        v.layer?.addSublayer(shadow)
        updateSoftShadow(v, rect: rect, cornerRadius: cornerRadius)
        return v
    }

    func updateSoftShadow(_ v: NSView, rect: NSRect, cornerRadius: CGFloat) {
        guard let shadow = v.layer?.sublayers?.first(where: { $0.name == "shadow" }) else { return }
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        shadow.frame = v.bounds
        let path = CGPath(roundedRect: rect, cornerWidth: cornerRadius, cornerHeight: cornerRadius, transform: nil)
        shadow.shadowPath = path
        shadow.shadowColor = NSColor.black.cgColor
        shadow.shadowOpacity = 0.22
        shadow.shadowRadius = 9
        shadow.shadowOffset = CGSize(width: 0, height: -3)
        let hole = CGMutablePath()
        hole.addRect(v.bounds)
        hole.addPath(path)
        let mask = CAShapeLayer()
        mask.frame = v.bounds
        mask.path = hole
        mask.fillRule = .evenOdd
        shadow.mask = mask
        CATransaction.commit()
    }

    func keepBubbleOnScreen() {
        let f = bubbleRect
        let onSomeScreen = NSScreen.screens.contains { $0.visibleFrame.intersects(f) }
        if !onSomeScreen {
            let o = defaultBubbleOrigin
            bubble.setFrameOrigin(NSPoint(x: o.x - margin, y: o.y - margin))
        }
    }

    func saveBubblePosition() {
        UserDefaults.standard.set(Double(bubbleRect.origin.x), forKey: "bubbleX")
        UserDefaults.standard.set(Double(bubbleRect.origin.y), forKey: "bubbleY")
    }

    func buildContextMenu() -> NSMenu {
        let menu = NSMenu()
        let keyItem = NSMenuItem(title: "设置 DeepSeek API Key…", action: #selector(promptForKey), keyEquivalent: "")
        keyItem.target = self
        menu.addItem(keyItem)

        let loginItem = NSMenuItem(title: "开机自动启动", action: #selector(toggleLoginItem), keyEquivalent: "")
        loginItem.target = self
        loginItem.state = SMAppService.mainApp.status == .enabled ? .on : .off
        menu.addItem(loginItem)

        menu.addItem(.separator())
        let about = NSMenuItem(title: "随口问 \(appVersion)", action: nil, keyEquivalent: "")
        about.isEnabled = false
        menu.addItem(about)
        let quit = NSMenuItem(title: "退出随口问", action: #selector(NSApplication.terminate(_:)), keyEquivalent: "")
        menu.addItem(quit)
        return menu
    }

    @objc func toggleLoginItem() {
        do {
            if SMAppService.mainApp.status == .enabled {
                try SMAppService.mainApp.unregister()
            } else {
                try SMAppService.mainApp.register()
            }
        } catch {
            showAlert("没能改开机启动", "\(error.localizedDescription)\n\n也可以在「系统设置 → 通用 → 登录项」里手动添加随口问。")
        }
    }

    func showAlert(_ title: String, _ text: String) {
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = text
        alert.runModal()
    }

    // MARK: 问答小窗

    var panelShadow: NSView!

    func buildPanel() {
        let frame = NSRect(x: 0, y: 0, width: panelWidth + margin * 2, height: collapsedHeight + margin * 2)
        panel = AskPanel(contentRect: frame, styleMask: [.borderless, .nonactivatingPanel],
                         backing: .buffered, defer: true)
        panel.isOpaque = false
        panel.backgroundColor = .clear
        panel.hasShadow = false
        panel.level = .floating
        panel.hidesOnDeactivate = false
        panel.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        panel.onEscape = { [weak self] in self?.hidePanel() }

        let root = NSView(frame: frame)
        let glassFrame = frame.insetBy(dx: margin, dy: margin)
        let bg = NSView(frame: .zero)          // 所有内容都放在这层上
        let glass = makeGlass(frame: glassFrame, cornerRadius: panelRadius, content: bg)
        glass.autoresizingMask = [.width, .height]
        panelShadow = softShadow(for: glassFrame, cornerRadius: panelRadius, in: root.bounds)
        root.addSubview(panelShadow)
        root.addSubview(glass)
        panel.contentView = root

        icon = NSImageView(frame: .zero)
        icon.image = NSImage(systemSymbolName: "magnifyingglass", accessibilityDescription: nil)
        icon.symbolConfiguration = NSImage.SymbolConfiguration(pointSize: 17, weight: .medium)
        icon.contentTintColor = .secondaryLabelColor
        bg.addSubview(icon)

        input = NSTextField(frame: .zero)
        input.isBordered = false
        input.drawsBackground = false
        input.focusRingType = .none
        input.font = NSFont.systemFont(ofSize: 19, weight: .regular)
        input.textColor = .labelColor
        setPlaceholder(firstPlaceholder)
        input.usesSingleLineMode = true
        input.cell?.isScrollable = true
        input.cell?.wraps = false
        input.delegate = self
        bg.addSubview(input)

        separator = NSBox(frame: .zero)
        separator.boxType = .custom
        separator.borderWidth = 0
        separator.fillColor = NSColor.labelColor.withAlphaComponent(0.14)
        bg.addSubview(separator)

        scroll = NSScrollView(frame: .zero)
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.autohidesScrollers = true
        scroll.scrollerStyle = .overlay
        scroll.borderType = .noBorder

        textView = NSTextView(frame: NSRect(x: 0, y: 0, width: panelWidth - pad * 2, height: 10))
        textView.isEditable = false
        textView.isSelectable = true
        textView.drawsBackground = false
        textView.textContainerInset = NSSize(width: 0, height: 2)
        textView.textContainer?.lineFragmentPadding = 0
        textView.textContainer?.widthTracksTextView = true
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = false
        textView.autoresizingMask = [.width]
        textView.minSize = NSSize(width: 0, height: 0)
        textView.maxSize = NSSize(width: CGFloat.greatestFiniteMagnitude, height: CGFloat.greatestFiniteMagnitude)
        textView.linkTextAttributes = [.cursor: NSCursor.pointingHand]
        scroll.documentView = textView
        // 她自己滚动过，就不再自动把画面拉回当前这一问。
        scroll.contentView.postsBoundsChangedNotifications = true
        NotificationCenter.default.addObserver(forName: NSView.boundsDidChangeNotification,
                                               object: scroll.contentView, queue: .main) { [weak self] _ in
            guard let self else { return }
            if abs(self.scroll.contentView.bounds.origin.y - self.pinnedY) > 1 { self.userScrolled = true }
        }
        bg.addSubview(scroll)

        hint = NSTextField(labelWithString: "Esc 关闭并清空 · 不关可以接着问")
        hint.font = NSFont.systemFont(ofSize: 11)
        hint.textColor = .tertiaryLabelColor
        bg.addSubview(hint)

        copyButton = NSButton(title: "复制回答", target: self, action: #selector(copyAnswer))
        if #available(macOS 26.0, *) {
            copyButton.bezelStyle = .glass
        } else {
            copyButton.bezelStyle = .inline
        }
        copyButton.controlSize = .small
        copyButton.font = NSFont.systemFont(ofSize: 11, weight: .medium)
        bg.addSubview(copyButton)

        layoutPanel(answerHeight: nil)
    }

    /// answerHeight 为 nil 时只显示输入框。小窗的上边缘固定，向下变高。
    func layoutPanel(answerHeight: CGFloat?) {
        let showAnswer = answerHeight != nil
        let footer: CGFloat = 40
        let h = showAnswer ? collapsedHeight + 1 + 12 + answerHeight! + footer : collapsedHeight
        let old = panel.frame
        let newFrame = NSRect(x: old.minX, y: old.maxY - (h + margin * 2),
                              width: panelWidth + margin * 2, height: h + margin * 2)
        let resized = newFrame != old
        if resized {
            panel.setFrame(newFrame, display: true)
            updateSoftShadow(panelShadow, rect: NSRect(x: margin, y: margin, width: panelWidth, height: h),
                             cornerRadius: panelRadius)
        }

        // 下面的坐标都以玻璃的左下角为原点。
        let rowMid = h - collapsedHeight / 2
        icon.frame = NSRect(x: pad, y: rowMid - 11, width: 22, height: 22)
        let inputX = pad + 22 + 10
        input.frame = NSRect(x: inputX, y: rowMid - 14, width: panelWidth - inputX - pad, height: 28)
        separator.frame = NSRect(x: pad, y: h - collapsedHeight - 1, width: panelWidth - pad * 2, height: 1)
        scroll.frame = NSRect(x: pad, y: footer, width: panelWidth - pad * 2,
                              height: max(0, h - collapsedHeight - 1 - 12 - footer))
        hint.frame = NSRect(x: pad, y: 13, width: 260, height: 16)
        copyButton.sizeToFit()
        copyButton.frame.origin = NSPoint(x: panelWidth - pad - copyButton.frame.width + 2, y: 9)

        separator.isHidden = !showAnswer
        scroll.isHidden = !showAnswer
        hint.isHidden = !showAnswer
        copyButton.isHidden = !showAnswer || answer.isEmpty

    }

    /// 把当前这一问顶到可见区域的最上面（前面几轮往上滚走）。
    func pinToQuestion() {
        guard !userScrolled, let lm = textView.layoutManager, let ts = textView.textStorage, ts.length > 0 else { return }
        let glyph = lm.glyphIndexForCharacter(at: min(questionStart, ts.length - 1))
        let y = lm.lineFragmentRect(forGlyphAt: glyph, effectiveRange: nil).minY
        let maxY = max(0, textView.frame.height - scroll.contentView.bounds.height)
        pinnedY = min(y, maxY)
        scroll.contentView.scroll(to: NSPoint(x: 0, y: pinnedY))
        scroll.reflectScrolledClipView(scroll.contentView)
    }

    func fitAnswer() {
        guard let lm = textView.layoutManager, let tc = textView.textContainer else { return }
        lm.ensureLayout(for: tc)
        let content = ceil(lm.usedRect(for: tc).height) + textView.textContainerInset.height * 2
        layoutPanel(answerHeight: min(max(content, 24), maxAnswerHeight))
        pinToQuestion()
    }

    /// 小窗贴在悬浮球下面；下面放不下整段回答时，改放到悬浮球的左边或右边，不盖住它。
    func positionPanel() {
        let b = bubbleRect
        let screen = NSScreen.screens.first { $0.frame.intersects(b) } ?? NSScreen.main
        guard let vf = screen?.visibleFrame else { return }
        let fullHeight = collapsedHeight + 1 + 12 + maxAnswerHeight + 40
        let gap: CGFloat = 10, edge: CGFloat = 12
        var x = b.minX
        var top = b.minY - gap
        if top - fullHeight < vf.minY + edge {
            top = b.maxY
            if b.minX - gap - panelWidth >= vf.minX + edge {
                x = b.minX - gap - panelWidth          // 左边
            } else {
                x = b.maxX + gap                       // 右边
            }
        }
        x = max(min(x, vf.maxX - panelWidth - edge), vf.minX + edge)
        top = min(max(top, vf.minY + fullHeight + edge), vf.maxY - edge)
        panel.setFrameOrigin(NSPoint(x: x - margin, y: top + margin - panel.frame.height))
    }

    func bubbleClicked() {
        if panel.isVisible { hidePanel() } else { showPanel() }
    }

    func hotKeyPressed() {
        if panel.isVisible && panel.isKeyWindow { hidePanel() } else { showPanel() }
    }

    func showPanel() {
        keepBubbleOnScreen()
        positionPanel()
        panel.makeKeyAndOrderFront(nil)
        panel.makeFirstResponder(input)
    }

    /// 关掉就把问题和回答都清掉。
    func hidePanel() {
        task?.cancel()
        task = nil
        panel.orderOut(nil)
        input.stringValue = ""
        answer = ""
        textView.string = ""
        turnID += 1
        history = []
        currentQuestion = nil
        questionStart = 0
        answerStart = 0
        pinnedY = 0
        userScrolled = false
        showingWelcome = false
        setPlaceholder(firstPlaceholder)
        layoutPanel(answerHeight: nil)
    }

    // 回车发送，Esc 关闭。输入法选字时的回车不会走到这里。
    func control(_ control: NSControl, textView: NSTextView, doCommandBy commandSelector: Selector) -> Bool {
        if commandSelector == #selector(NSResponder.insertNewline(_:)) {
            submit()
            return true
        }
        if commandSelector == #selector(NSResponder.cancelOperation(_:)) {
            hidePanel()
            return true
        }
        return false
    }

    func submit() {
        let q = input.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !q.isEmpty else { return }
        guard let key = KeyStore.load() else {
            pendingQuestion = q
            promptForKey()
            return
        }
        ask(q, key: key)
    }

    /// 只改当前这一问的回答部分，前面几轮不动。
    func setAnswer(_ text: String, color: NSColor = .labelColor) {
        guard let ts = textView.textStorage else { return }
        var attrs = answerAttrs
        attrs[.foregroundColor] = color
        let start = min(answerStart, ts.length)
        ts.replaceCharacters(in: NSRange(location: start, length: ts.length - start),
                             with: NSAttributedString(string: text, attributes: attrs))
        fitAnswer()
    }

    func remember(_ question: String, _ reply: String, toolCalls: [Any]? = nil) {
        history.append(["role": "user", "content": question])
        var msg: [String: Any] = ["role": "assistant", "content": reply]
        if let toolCalls { msg["server_tool_calls"] = toolCalls }   // 按文档原样带回去
        history.append(msg)
        if history.count > maxTurns * 2 { history.removeFirst(history.count - maxTurns * 2) }
    }

    /// 告诉模型今天的日期，格式是 DeepSeek 规定的：日期,星期,地点,平台,语言
    static func todayReminder() -> String {
        let cal = Calendar(identifier: .gregorian)
        let now = Date()
        let c = cal.dateComponents([.year, .month, .day, .weekday], from: now)
        let names = ["星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六"]
        return String(format: "%04d-%02d-%02d,%@,,App,中文", c.year ?? 0, c.month ?? 0, c.day ?? 0,
                      names[((c.weekday ?? 1) - 1) % 7])
    }

    /// 搜索进行中的提示，比如「正在搜索：xxx」。
    static func progressText(for event: [String: Any]) -> String? {
        guard event["type"] as? String == "call_started",
              let call = event["call"] as? [String: Any],
              let action = call["action"] as? [String: Any] else { return nil }
        switch action["type"] as? String {
        case "search":
            let queries = (action["queries"] as? [String] ?? []).prefix(2).joined(separator: "、")
            return queries.isEmpty ? "正在搜索…" : "正在搜索：\(queries)…"
        case "read_link", "open_page", "find_in_page":
            let host = (action["url"] as? String).flatMap { URL(string: $0)?.host } ?? ""
            return host.isEmpty ? "正在读网页…" : "正在读网页：\(host)…"
        default:
            return nil
        }
    }

    /// 回答正文里的网址做成可以点开的链接。
    func linkifyAnswer() {
        guard let ts = textView.textStorage,
              let detector = try? NSDataDetector(types: NSTextCheckingResult.CheckingType.link.rawValue) else { return }
        let start = min(answerStart, ts.length)
        let range = NSRange(location: start, length: min((answer as NSString).length, ts.length - start))
        var found: [(NSRange, URL)] = []
        detector.enumerateMatches(in: ts.string, options: [], range: range) { match, _, _ in
            guard let match, let url = match.url, let scheme = url.scheme?.lowercased(),
                  scheme == "http" || scheme == "https" else { return }
            found.append((match.range, url))
        }
        for (r, url) in found {
            ts.addAttributes([.link: url, .foregroundColor: NSColor.linkColor], range: r)
        }
    }

    /// 回答引用了哪些网页，列在回答下面，点一下用浏览器打开。
    func appendSources(_ annotations: [[String: Any]]) {
        guard let ts = textView.textStorage else { return }
        var seen = Set<String>()
        var items: [(title: String, url: URL)] = []
        for a in annotations {
            guard let c = a["url_citation"] as? [String: Any], let raw = c["url"] as? String,
                  let url = URL(string: raw), let scheme = url.scheme?.lowercased(),
                  scheme == "http" || scheme == "https",       // 只认网页链接
                  !seen.contains(raw) else { continue }
            seen.insert(raw)
            var title = (c["title"] as? String ?? "").trimmingCharacters(in: .whitespacesAndNewlines)
            if title.isEmpty || title == raw { title = url.host ?? raw }
            if title.count > 40 { title = String(title.prefix(40)) + "…" }
            items.append((title, url))
            if items.count == maxSources { break }
        }
        guard !items.isEmpty else { return }

        let ps = NSMutableParagraphStyle()
        ps.lineSpacing = 2
        ps.paragraphSpacing = 3
        let base: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: 12), .foregroundColor: NSColor.tertiaryLabelColor, .paragraphStyle: ps,
        ]
        let out = NSMutableAttributedString(string: "\n\n来源\n", attributes: base)
        for (i, item) in items.enumerated() {
            var link = base
            link[.link] = item.url
            let host = item.url.host ?? ""
            let label = host.isEmpty || item.title == host ? item.title : "\(item.title) · \(host)"
            out.append(NSAttributedString(string: "\(i + 1). \(label)", attributes: link))
            if i < items.count - 1 { out.append(NSAttributedString(string: "\n", attributes: base)) }
        }
        ts.append(out)
        fitAnswer()
    }

    func ask(_ question: String, key: String) {
        guard let ts = textView.textStorage else { return }

        if showingWelcome {            // 第一次的使用说明，开始提问就收起
            showingWelcome = false
            ts.setAttributedString(NSAttributedString())
        }

        // 上一问还没答完就问了下一句：答了多少记多少。
        task?.cancel()
        if let q = currentQuestion {
            if answer.isEmpty {
                setAnswer("（没等到回答）", color: .secondaryLabelColor)
            } else {
                remember(q, answer)
            }
        }

        turnID += 1
        let turn = turnID
        if ts.length > 0 { ts.append(NSAttributedString(string: "\n\n", attributes: answerAttrs)) }
        questionStart = ts.length
        ts.append(NSAttributedString(string: question + "\n", attributes: questionAttrs))
        answerStart = ts.length
        currentQuestion = question
        answer = ""
        userScrolled = false
        input.stringValue = ""
        setPlaceholder(followPlaceholder)
        setAnswer("…", color: .secondaryLabelColor)

        var messages: [[String: Any]] = [["role": "system", "content": systemPrompt]]
        messages += history
        messages.append(["role": "latest_reminder", "content": Self.todayReminder()])
        messages.append(["role": "user", "content": question])

        task = Task { @MainActor [weak self] in
            guard let self else { return }
            do {
                var req = URLRequest(url: apiURL)
                req.httpMethod = "POST"
                req.timeoutInterval = 90
                req.setValue("application/json", forHTTPHeaderField: "Content-Type")
                req.setValue("Bearer \(key)", forHTTPHeaderField: "Authorization")
                let body: [String: Any] = [
                    "model": modelName,
                    "stream": true,
                    "thinking": ["type": "disabled"],
                    "tools": webTools,
                    "messages": messages,
                ]
                req.httpBody = try JSONSerialization.data(withJSONObject: body)

                let (bytes, response) = try await self.session.bytes(for: req)
                guard self.turnID == turn else { return }
                let status = (response as? HTTPURLResponse)?.statusCode ?? 0
                if status != 200 {
                    var raw = ""
                    for try await line in bytes.lines { raw += line }
                    guard self.turnID == turn else { return }
                    self.currentQuestion = nil
                    self.setAnswer(Self.friendlyError(status: status, raw: raw), color: .secondaryLabelColor)
                    return
                }

                var toolCalls: [Any]?
                var annotations: [[String: Any]] = []
                var streamError: String?

                for try await line in bytes.lines {
                    try Task.checkCancellation()
                    guard self.turnID == turn else { return }
                    guard line.hasPrefix("data:") else { continue }
                    let payload = line.dropFirst(5).trimmingCharacters(in: .whitespaces)
                    if payload == "[DONE]" { break }
                    guard let data = payload.data(using: .utf8),
                          let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else { continue }
                    if let err = obj["error"] as? [String: Any] {      // 答到一半出错
                        streamError = err["message"] as? String ?? "回答中断了"
                        break
                    }
                    guard let choice = (obj["choices"] as? [[String: Any]])?.first else { continue }

                    if self.answer.isEmpty, let event = choice["server_tool_event"] as? [String: Any],
                       let progress = Self.progressText(for: event) {
                        self.setAnswer(progress, color: .secondaryLabelColor)
                    }
                    guard let delta = choice["delta"] as? [String: Any] else { continue }
                    if let calls = delta["server_tool_calls"] as? [Any] { toolCalls = calls }
                    if let ann = delta["annotations"] as? [[String: Any]] { annotations = ann }
                    guard let piece = delta["content"] as? String, !piece.isEmpty else { continue }
                    if self.answer.isEmpty {
                        self.answer = piece
                        self.setAnswer(piece)
                    } else {
                        self.answer += piece
                        self.textView.textStorage?.append(NSAttributedString(string: piece, attributes: self.answerAttrs))
                        self.fitAnswer()
                    }
                }
                guard self.turnID == turn else { return }
                self.currentQuestion = nil
                if self.answer.isEmpty {
                    self.setAnswer(streamError.map { "DeepSeek 没答完：\($0)" } ?? "没有收到回答，再问一次试试。",
                                   color: .secondaryLabelColor)
                } else {
                    self.remember(question, self.answer, toolCalls: toolCalls)
                    self.linkifyAnswer()
                    self.appendSources(annotations)
                }
            } catch is CancellationError {
            } catch {
                if (error as? URLError)?.code == .cancelled { return }
                guard self.turnID == turn else { return }
                self.currentQuestion = nil
                self.setAnswer("没连上 DeepSeek：\(error.localizedDescription)", color: .secondaryLabelColor)
            }
        }
    }

    static func friendlyError(status: Int, raw: String) -> String {
        var detail = ""
        if let data = raw.data(using: .utf8),
           let obj = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
           let err = obj["error"] as? [String: Any], let msg = err["message"] as? String {
            detail = "\n（DeepSeek 返回：\(msg)）"
        }
        switch status {
        case 401: return "API Key 不对。右键点悬浮球 →「设置 DeepSeek API Key…」重新填一次。" + detail
        case 402: return "DeepSeek 账户余额不足，去 platform.deepseek.com 充值后再问。" + detail
        case 429: return "问得太快，被 DeepSeek 限流了，等几秒再问。" + detail
        case 500...599: return "DeepSeek 服务器现在出了问题（\(status)），过一会儿再试。" + detail
        default: return "请求没成功（状态码 \(status)）。" + detail
        }
    }

    @objc func copyAnswer() {
        guard !answer.isEmpty else { return }
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(answer, forType: .string)
        copyButton.title = "已复制"
        layoutPanel(answerHeight: scroll.isHidden ? nil : scroll.frame.height)
        DispatchQueue.main.asyncAfter(deadline: .now() + 1.2) { [weak self] in
            guard let self else { return }
            self.copyButton.title = "复制回答"
            self.layoutPanel(answerHeight: self.scroll.isHidden ? nil : self.scroll.frame.height)
        }
    }

    // MARK: API Key

    @objc func promptForKey() {
        NSApp.activate(ignoringOtherApps: true)
        let alert = NSAlert()
        alert.messageText = "填入 DeepSeek API Key"
        alert.informativeText = "在 platform.deepseek.com 的「API Keys」里创建一个，粘贴到下面。Key 只存在这台电脑上，只发给 DeepSeek。还没有 Key 就点「去申请」，申请好再回来填。"
        let field = NSSecureTextField(frame: NSRect(x: 0, y: 0, width: 320, height: 24))
        field.placeholderString = "sk-…"
        alert.accessoryView = field
        alert.addButton(withTitle: "保存")
        alert.addButton(withTitle: "取消")
        alert.addButton(withTitle: "去申请")
        alert.window.initialFirstResponder = field
        alert.window.level = .modalPanel
        let result = alert.runModal()
        if result == .alertThirdButtonReturn {      // 打开申请页面；问题先留着，回来再填
            NSWorkspace.shared.open(keyPageURL)
            return
        }
        let pending = pendingQuestion
        pendingQuestion = nil
        guard result == .alertFirstButtonReturn else { return }
        let key = field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !key.isEmpty else { return }
        do {
            try KeyStore.save(key)
        } catch {
            showAlert("Key 没存上", error.localizedDescription)
            return
        }
        if let q = pending {
            showPanel()
            ask(q, key: key)
        }
    }

    // MARK: 全局快捷键

    func registerHotKey() {
        var spec = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetApplicationEventTarget(), { _, _, _ in
            DispatchQueue.main.async {
                (NSApp.delegate as? AppDelegate)?.hotKeyPressed()
            }
            return noErr
        }, 1, &spec, nil, nil)
        let id = EventHotKeyID(signature: OSType(0x534B5731), id: 1)   // "SKW1"
        let status = RegisterEventHotKey(hotKeyCode, hotKeyModifiers, id, GetApplicationEventTarget(), 0, &hotKeyRef)
        if status != noErr {
            NSLog("随口问：快捷键没注册上，状态码 %d", status)
        } else {
            NSLog("随口问：快捷键 Option+A 已注册")
        }
    }
}

if CommandLine.arguments.contains("--login-on") {
    do {
        try SMAppService.mainApp.register()
    } catch {
        print("没能打开开机启动：\(error.localizedDescription)")
    }
    print("开机启动状态码：\(SMAppService.mainApp.status.rawValue)（1 是已打开，2 是等你在系统设置里批准）")
    exit(0)
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)
app.run()
