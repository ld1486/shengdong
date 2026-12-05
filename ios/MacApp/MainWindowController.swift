import AppKit
import WebKit

/// macOS 外壳。结构照着 iOS 的 MainViewController 抄：
/// 底层是全屏的 WKWebView，上面浮着一条进度、一个转圈、两个遮罩层（连不上 / 还没填地址）。
/// 差别是 UIKit 换成了 AppKit，弹窗换成 NSAlert。
final class MainWindowController: NSWindowController, NSWindowDelegate {

    private let speech = SpeechBridge()
    private let progress = NSProgressIndicator()
    private let spinner = NSProgressIndicator()
    private let errorDetail = NSTextField(labelWithString: "")
    private let errorView = NSView()
    private let emptyView = NSView()
    private var progressObservation: NSKeyValueObservation?

    /// 记住上次加载的地址，WebKit 进程被回收时用它原地恢复。
    private var lastLoadedBase: String?

    private let brand = NSColor(srgbRed: 0.294, green: 0.275, blue: 0.871, alpha: 1)

    // MARK: - 初始化

    init() {
        let window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: 1120, height: 800),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false
        )
        window.title = AppRole.displayName
        window.minSize = NSSize(width: 720, height: 560)
        window.center()
        window.setFrameAutosaveName("ShengdongMainWindow")
        window.tabbingMode = .disallowed
        super.init(window: window)
        window.delegate = self
        configure()
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    // MARK: - 视图

    private lazy var webView: WKWebView = {
        let config = WKWebViewConfiguration()
        config.userContentController.add(self, name: "shengdong")
        // 自动化调试：启动参数 -sd_token 直接带上登录态，CI 里截图不用手打账号。
        if let token = UserDefaults.standard.string(forKey: "sd_token"), !token.isEmpty {
            let script = "try{localStorage.setItem('sd_token','\(token)');}catch(e){}"
            config.userContentController.addUserScript(
                WKUserScript(source: script, injectionTime: .atDocumentStart, forMainFrameOnly: true))
        }
        let view = WKWebView(frame: .zero, configuration: config)
        view.navigationDelegate = self
        view.uiDelegate = self
        view.allowsBackForwardNavigationGestures = true
        view.translatesAutoresizingMaskIntoConstraints = false
        return view
    }()

    private func configure() {
        guard let window = window, let content = window.contentView else { return }

        progress.style = .bar
        progress.isIndeterminate = false
        progress.minValue = 0
        progress.maxValue = 1
        progress.doubleValue = 0
        // 注意：NSProgressIndicator 没有 UIKit 那个 progressTintColor，也没有
        // contentTintColor（那是 NSButton / NSTextField 这类控件才有的）。
        // .bar 样式的进度条颜色由系统按外观决定，代码里染不了，保持默认即可。
        progress.isHidden = true
        progress.translatesAutoresizingMaskIntoConstraints = false

        spinner.style = .spinning
        spinner.controlSize = .regular
        spinner.isIndeterminate = true
        spinner.isDisplayedWhenStopped = false
        spinner.translatesAutoresizingMaskIntoConstraints = false

        errorView.wantsLayer = true
        errorView.layer?.backgroundColor = NSColor.windowBackgroundColor.cgColor
        errorView.isHidden = true
        errorView.translatesAutoresizingMaskIntoConstraints = false
        buildErrorView()

        emptyView.wantsLayer = true
        emptyView.layer?.backgroundColor = NSColor.windowBackgroundColor.cgColor
        emptyView.isHidden = true
        emptyView.translatesAutoresizingMaskIntoConstraints = false
        buildEmptyView()

        content.addSubview(webView)
        content.addSubview(progress)
        content.addSubview(spinner)
        content.addSubview(errorView)
        content.addSubview(emptyView)

        NSLayoutConstraint.activate([
            webView.topAnchor.constraint(equalTo: content.topAnchor),
            webView.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            webView.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            webView.bottomAnchor.constraint(equalTo: content.bottomAnchor),

            progress.topAnchor.constraint(equalTo: content.topAnchor),
            progress.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            progress.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            progress.heightAnchor.constraint(equalToConstant: 3),

            spinner.centerXAnchor.constraint(equalTo: content.centerXAnchor),
            spinner.centerYAnchor.constraint(equalTo: content.centerYAnchor),

            errorView.topAnchor.constraint(equalTo: content.topAnchor),
            errorView.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            errorView.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            errorView.bottomAnchor.constraint(equalTo: content.bottomAnchor),

            emptyView.topAnchor.constraint(equalTo: content.topAnchor),
            emptyView.leadingAnchor.constraint(equalTo: content.leadingAnchor),
            emptyView.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            emptyView.bottomAnchor.constraint(equalTo: content.bottomAnchor)
        ])

        bindSpeech()

        progressObservation = webView.observe(\.estimatedProgress, options: [.new]) { [weak self] view, _ in
            let value = view.estimatedProgress
            self?.progress.doubleValue = value
            if value >= 1 {
                self?.progress.isHidden = true
            }
        }

        if let base = ServerStore.url {
            NSLog("[shengdong] ServerStore.url = %@", base)
            // CI 诊断：先用 URLSession 探一次同样的地址。
            // 如果这里通、WKWebView 却发不出请求，问题就落在 WebKit 的 XPC / ATS 上，
            // 而不是网络或服务端本身 —— 这两种情况排查方向完全不同。
            if ProcessInfo.processInfo.environment["SHENGDONG_PROBE"] == "1" {
                probeNetwork(base)
            }
            load(base)
        } else {
            NSLog("[shengdong] ServerStore.url = (nil)，参数：%@", CommandLine.arguments.joined(separator: " "))
            emptyView.isHidden = false
            // 自动化（CI）里不应该弹模态框：runModal() 会阻塞主线程，
            // app 进程活着但永远不加载网页，日志上表现为「零请求」，极难定位。
            let interactive = ProcessInfo.processInfo.environment["SHENGDONG_NONINTERACTIVE"] == nil
            if interactive {
                DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
                    self?.promptServer()
                }
            } else {
                NSLog("[shengdong] 非交互模式：跳过服务器地址对话框")
            }
        }
    }

    private func buildErrorView() {
        let title = NSTextField(labelWithString: "连不上服务器")
        title.font = .systemFont(ofSize: 20, weight: .bold)
        title.alignment = .center

        errorDetail.stringValue = "请确认服务端已启动，电脑与服务端在同一个局域网。"
        errorDetail.font = .systemFont(ofSize: 13)
        errorDetail.textColor = .secondaryLabelColor
        errorDetail.alignment = .center
        errorDetail.lineBreakMode = .byWordWrapping
        errorDetail.maximumNumberOfLines = 0

        let stack = NSStackView(views: [
            title,
            errorDetail,
            makeButton(title: "重新连接", filled: true, action: #selector(retryTapped)),
            makeButton(title: "修改服务器地址", filled: false, action: #selector(changeServerTapped))
        ])
        stack.orientation = .vertical
        stack.alignment = .centerX
        stack.spacing = 12
        stack.setCustomSpacing(20, after: errorDetail)
        stack.translatesAutoresizingMaskIntoConstraints = false
        errorView.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.centerXAnchor.constraint(equalTo: errorView.centerXAnchor),
            stack.centerYAnchor.constraint(equalTo: errorView.centerYAnchor),
            stack.leadingAnchor.constraint(greaterThanOrEqualTo: errorView.leadingAnchor, constant: 28),
            stack.trailingAnchor.constraint(lessThanOrEqualTo: errorView.trailingAnchor, constant: -28),
            errorDetail.widthAnchor.constraint(lessThanOrEqualToConstant: 460)
        ])
    }

    private func buildEmptyView() {
        let name = NSTextField(labelWithString: "声动")
        name.font = .systemFont(ofSize: 30, weight: .bold)
        name.alignment = .center

        let subtitle = NSTextField(labelWithString: "英语听说练习 · 电脑端")
        subtitle.font = .systemFont(ofSize: 13)
        subtitle.textColor = .secondaryLabelColor
        subtitle.alignment = .center

        let stack = NSStackView(views: [
            name,
            subtitle,
            makeButton(title: "填写服务器地址", filled: true, action: #selector(changeServerTapped))
        ])
        stack.orientation = .vertical
        stack.alignment = .centerX
        stack.spacing = 10
        stack.setCustomSpacing(22, after: subtitle)
        stack.translatesAutoresizingMaskIntoConstraints = false
        emptyView.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.centerXAnchor.constraint(equalTo: emptyView.centerXAnchor),
            stack.centerYAnchor.constraint(equalTo: emptyView.centerYAnchor)
        ])
    }

    private func bindSpeech() {
        speech.onResult = { [weak self] text in
            self?.eval(JSBridge.callback("__sdSpeechResult", text))
        }
        speech.onError = { [weak self] message in
            self?.eval(JSBridge.callback("__sdSpeechError", message))
        }
        speech.onState = { [weak self] message in
            self?.eval(JSBridge.callback("__sdSpeechState", message))
        }
    }

    // MARK: - 服务器

    private func load(_ base: String) {
        // 调试：启动参数 -sd_tab 直达某个页签，方便 CI 里无操作截图。
        // 和 server_url 一样自己解析命令行，不依赖 UserDefaults 的 NSArgumentDomain。
        let tab = ServerStore.argumentValue(for: "sd_tab")
            ?? UserDefaults.standard.string(forKey: "sd_tab")
            ?? ""
        var query: [String] = []
        if !tab.isEmpty { query.append("tab=\(tab)") }
        // 角色走 URL 参数而不靠桥：app.js 里 URL 优先级最高，
        // 这样教师端和学生端即使共用同一个数据目录也不会互相串角色。
        if AppRole.isTeacher { query.append("role=teacher") }
        let suffix = query.isEmpty ? "/m/" : "/m/?" + query.joined(separator: "&")
        guard let url = URL(string: base + suffix) else {
            NSLog("[shengdong] URL 拼接失败：%@ + %@", base, suffix)
            return
        }
        NSLog("[shengdong] 加载 %@", url.absoluteString)
        lastLoadedBase = base
        errorView.isHidden = true
        emptyView.isHidden = true
        progress.isHidden = false
        progress.doubleValue = 0
        let navigation = webView.load(URLRequest(url: url))
        // load 返回 nil 说明 WebKit 根本没接手这次导航（比如视图还没挂到窗口上）。
        NSLog("[shengdong] webView.load 返回 %@", navigation == nil ? "nil" : "非 nil")
    }

    /// 诊断用：用 URLSession 探一次服务端。
    /// 排除「网络不通 / 服务端没起来」这类与 WebKit 无关的原因。
    private func probeNetwork(_ base: String) {
        guard let url = URL(string: base + "/api/health") else { return }
        var request = URLRequest(url: url)
        request.timeoutInterval = 5
        URLSession.shared.dataTask(with: request) { data, response, error in
            let code = (response as? HTTPURLResponse)?.statusCode ?? 0
            let body = data.flatMap { String(data: $0, encoding: .utf8) } ?? ""
            // 用字符串插值而不是 NSLog 的格式串：code 是 Swift 的 Int（64 位），
            // 配 %d 属于格式不匹配，日志里可能打出半截数字。
            NSLog("%@", "[shengdong] probe /api/health -> code=\(code) error=\(error?.localizedDescription ?? "(nil)") body=\(body)")
        }.resume()
    }

    @objc private func retryTapped() {
        if let base = ServerStore.url {
            load(base)
        } else {
            promptServer()
        }
    }

    @objc private func changeServerTapped() {
        promptServer()
    }

    private func promptServer() {
        let alert = NSAlert()
        alert.messageText = "连接学习服务器"
        alert.informativeText = "输入老师提供的地址，例如 http://192.168.1.10:5180"

        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 300, height: 24))
        field.stringValue = ServerStore.url ?? ""
        field.placeholderString = "http://192.168.1.10:5180"
        field.font = .systemFont(ofSize: 13)
        alert.accessoryView = field

        alert.addButton(withTitle: "连接")
        alert.addButton(withTitle: "取消")

        // 让输入框直接拿到焦点，省得老师还要点一下才能打字。
        alert.window.initialFirstResponder = field

        if alert.runModal() == .alertFirstButtonReturn {
            connect(field.stringValue)
        }
    }

    private func connect(_ raw: String) {
        guard let base = ServerStore.normalize(raw) else {
            showMessage(title: "地址不正确", message: "请填写形如 http://192.168.1.10:5180 的地址。")
            return
        }
        guard let health = URL(string: base + "/api/health") else { return }

        spinner.startAnimation(nil)
        var request = URLRequest(url: health)
        request.timeoutInterval = 5

        URLSession.shared.dataTask(with: request) { [weak self] _, response, error in
            DispatchQueue.main.async {
                self?.spinner.stopAnimation(nil)
                let code = (response as? HTTPURLResponse)?.statusCode ?? 0
                if error == nil && code == 200 {
                    ServerStore.url = base
                    self?.load(base)
                } else {
                    self?.showMessage(
                        title: "连不上服务器",
                        message: "请确认服务端已启动、这台电脑与服务端在同一个局域网。\n\n地址：\(base)"
                    )
                }
            }
        }.resume()
    }

    private func showMessage(title: String, message: String) {
        let alert = NSAlert()
        alert.messageText = title
        alert.informativeText = message
        alert.addButton(withTitle: "修改地址")
        alert.addButton(withTitle: "取消")
        if alert.runModal() == .alertFirstButtonReturn {
            promptServer()
        }
    }

    private func showError(_ message: String) {
        progress.isHidden = true
        spinner.stopAnimation(nil)
        errorDetail.stringValue = "请确认服务端已启动、这台电脑与服务端在同一个局域网。\n\n\(message)"
        errorView.isHidden = false
    }

    // MARK: - 工具

    private func makeButton(title: String, filled: Bool, action: Selector) -> NSButton {
        let button = NSButton(title: title, target: self, action: action)
        button.bezelStyle = .rounded
        button.controlSize = .large
        button.font = .systemFont(ofSize: 14, weight: .semibold)
        if filled {
            button.bezelColor = brand
            button.contentTintColor = .white
        } else {
            button.contentTintColor = brand
        }
        button.translatesAutoresizingMaskIntoConstraints = false
        button.widthAnchor.constraint(greaterThanOrEqualToConstant: 160).isActive = true
        return button
    }

    private func eval(_ script: String) {
        webView.evaluateJavaScript(script, completionHandler: nil)
    }
}

// MARK: - 网页桥

extension MainWindowController: WKScriptMessageHandler {

    func userContentController(_ controller: WKUserContentController, didReceive message: WKScriptMessage) {
        guard let body = message.body as? [String: Any],
              let action = body["action"] as? String else {
            return
        }
        switch action {
        case "speak":
            speech.speak(body["text"] as? String ?? "", rate: body["rate"] as? Double ?? 1)
        case "stopSpeak":
            speech.stopSpeaking()
        case "startSpeech":
            speech.start()
        case "stopSpeech":
            speech.stop()
        case "prepareSpeech":
            speech.prepare()
        case "settings":
            promptServer()
        case "applyTheme":
            // 网页切深色时把窗口标题栏也切过去，免得亮白一条压在上面。
            let dark = body["dark"] as? Bool ?? false
            window?.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
        default:
            break
        }
    }
}

// MARK: - 导航

extension MainWindowController: WKNavigationDelegate {

    func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        errorView.isHidden = true
        progress.isHidden = false
        NSLog("[shengdong] didStartProvisionalNavigation：%@", webView.url?.absoluteString ?? "(nil)")
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        progress.isHidden = true
        NSLog("[shengdong] 页面加载完成：%@", webView.url?.absoluteString ?? "(nil)")
        runDebugScriptIfNeeded(webView)
    }

    /// 调试/自动化：启动参数 -sd_script 传 base64 编码的 JS，页面每次加载完都执行。
    /// 脚本自己负责轮询和退出；不能只跑一次——`/m/` 会 302 一跳，第一次 didFinish 可能还在中间页。
    private func runDebugScriptIfNeeded(_ webView: WKWebView) {
        let encoded = ServerStore.argumentValue(for: "sd_script")
            ?? UserDefaults.standard.string(forKey: "sd_script")
        guard let encoded = encoded,
              let data = Data(base64Encoded: encoded),
              let script = String(data: data, encoding: .utf8) else { return }
        webView.evaluateJavaScript(script) { _, error in
            if let error = error {
                NSLog("sd_script failed: \(error.localizedDescription)")
            }
        }
    }

    func webView(_ webView: WKWebView, didFailProvisionalNavigation navigation: WKNavigation!, withError error: Error) {
        showError(error.localizedDescription)
    }

    func webView(
        _ webView: WKWebView,
        decidePolicyFor navigationAction: WKNavigationAction,
        decisionHandler: @escaping (WKNavigationActionPolicy) -> Void
    ) {
        guard let url = navigationAction.request.url else {
            decisionHandler(.allow)
            return
        }
        // 外链一律交给系统浏览器：青少模式下 Safari 更有判断力，也不至于把应用困在别的网站里。
        let serverHost = ServerStore.url.flatMap { URL(string: $0)?.host }
        if let host = url.host, let serverHost = serverHost, host != serverHost {
            NSWorkspace.shared.open(url)
            decisionHandler(.cancel)
            return
        }
        decisionHandler(.allow)
    }

    /// 内存紧张时 WebKit 会杀掉网页进程，窗口会变一片空白。原地重载一次即可。
    func webViewWebContentProcessDidTerminate(_ webView: WKWebView) {
        NSLog("WebKit process terminated, reloading")
        if let base = lastLoadedBase {
            load(base)
        } else {
            webView.reload()
        }
    }
}

// MARK: - 网页弹窗

extension MainWindowController: WKUIDelegate {

    func webView(
        _ webView: WKWebView,
        runJavaScriptAlertPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping () -> Void
    ) {
        let alert = NSAlert()
        alert.messageText = AppRole.displayName
        alert.informativeText = message
        alert.addButton(withTitle: "知道了")
        alert.runModal()
        completionHandler()
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptConfirmPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (Bool) -> Void
    ) {
        let alert = NSAlert()
        alert.messageText = AppRole.displayName
        alert.informativeText = message
        alert.addButton(withTitle: "确定")
        alert.addButton(withTitle: "取消")
        completionHandler(alert.runModal() == .alertFirstButtonReturn)
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptTextInputPanelWithPrompt prompt: String,
        defaultText: String?,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (String?) -> Void
    ) {
        let alert = NSAlert()
        alert.messageText = AppRole.displayName
        alert.informativeText = prompt
        let field = NSTextField(frame: NSRect(x: 0, y: 0, width: 300, height: 24))
        field.stringValue = defaultText ?? ""
        alert.accessoryView = field
        alert.addButton(withTitle: "确定")
        alert.addButton(withTitle: "取消")
        if alert.runModal() == .alertFirstButtonReturn {
            completionHandler(field.stringValue)
        } else {
            completionHandler(nil)
        }
    }
}
