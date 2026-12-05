import UIKit
import WebKit

final class MainViewController: UIViewController {

    private let speech = SpeechBridge()
    private let progress = UIProgressView(progressViewStyle: .bar)
    private let spinner = UIActivityIndicatorView(style: .large)
    private let errorDetail = UILabel()
    private var progressObservation: NSKeyValueObservation?

    /// 记住上次加载的地址，WebKit 进程被系统回收时用它原地恢复。
    private var lastLoadedBase: String?

    private let brand = UIColor(red: 0.294, green: 0.275, blue: 0.871, alpha: 1)

    // MARK: - 视图

    private lazy var webView: WKWebView = {
        let config = WKWebViewConfiguration()
        config.allowsInlineMediaPlayback = true
        config.mediaTypesRequiringUserActionForPlayback = []
        config.userContentController.add(self, name: "shengdong")
        // 自动化调试：用启动参数 -sd_token 直接带上登录态，省去在模拟器里手打账号。
        // token 只有十六进制字符，直接拼进脚本是安全的。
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

    private lazy var errorView: UIView = {
        let container = UIView()
        container.backgroundColor = .systemBackground
        container.isHidden = true
        container.translatesAutoresizingMaskIntoConstraints = false

        let stack = UIStackView()
        stack.axis = .vertical
        stack.alignment = .center
        stack.spacing = 12
        stack.translatesAutoresizingMaskIntoConstraints = false

        let title = UILabel()
        title.text = "连不上服务器"
        title.font = .systemFont(ofSize: 20, weight: .bold)

        errorDetail.text = "请确认服务端已启动，手机与电脑在同一个 Wi-Fi。"
        errorDetail.font = .systemFont(ofSize: 14)
        errorDetail.textColor = .secondaryLabel
        errorDetail.numberOfLines = 0
        errorDetail.textAlignment = .center

        stack.addArrangedSubview(title)
        stack.addArrangedSubview(errorDetail)
        stack.setCustomSpacing(20, after: errorDetail)
        stack.addArrangedSubview(makeButton(title: "重新连接", filled: true, action: #selector(retryTapped)))
        stack.addArrangedSubview(makeButton(title: "修改服务器地址", filled: false, action: #selector(changeServerTapped)))

        container.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.centerXAnchor.constraint(equalTo: container.centerXAnchor),
            stack.centerYAnchor.constraint(equalTo: container.centerYAnchor),
            stack.leadingAnchor.constraint(greaterThanOrEqualTo: container.leadingAnchor, constant: 28),
            stack.trailingAnchor.constraint(lessThanOrEqualTo: container.trailingAnchor, constant: -28)
        ])
        return container
    }()

    private lazy var emptyView: UIView = {
        let container = UIView()
        container.backgroundColor = .systemBackground
        container.isHidden = true
        container.translatesAutoresizingMaskIntoConstraints = false

        let stack = UIStackView()
        stack.axis = .vertical
        stack.alignment = .center
        stack.spacing = 10
        stack.translatesAutoresizingMaskIntoConstraints = false

        let name = UILabel()
        name.text = "声动"
        name.font = .systemFont(ofSize: 30, weight: .bold)

        let subtitle = UILabel()
        subtitle.text = "英语听说练习 · 手机端"
        subtitle.font = .systemFont(ofSize: 14)
        subtitle.textColor = .secondaryLabel

        stack.addArrangedSubview(name)
        stack.addArrangedSubview(subtitle)
        stack.setCustomSpacing(22, after: subtitle)
        stack.addArrangedSubview(makeButton(title: "填写服务器地址", filled: true, action: #selector(changeServerTapped)))

        container.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.centerXAnchor.constraint(equalTo: container.centerXAnchor),
            stack.centerYAnchor.constraint(equalTo: container.centerYAnchor)
        ])
        return container
    }()

    // MARK: - 生命周期

    override func viewDidLoad() {
        super.viewDidLoad()
        view.backgroundColor = .systemBackground
        setupUI()
        bindSpeech()

        progressObservation = webView.observe(\.estimatedProgress, options: [.new]) { [weak self] view, _ in
            let value = Float(view.estimatedProgress)
            self?.progress.progress = value
            if value >= 1 {
                self?.progress.isHidden = true
            }
        }

        if let base = ServerStore.url {
            load(base)
        } else {
            emptyView.isHidden = false
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.35) { [weak self] in
                self?.promptServer()
            }
        }
    }

    private func setupUI() {
        progress.progressTintColor = brand
        progress.trackTintColor = .clear
        progress.isHidden = true
        progress.translatesAutoresizingMaskIntoConstraints = false

        spinner.color = brand
        spinner.hidesWhenStopped = true
        spinner.translatesAutoresizingMaskIntoConstraints = false

        view.addSubview(webView)
        view.addSubview(progress)
        view.addSubview(spinner)
        view.addSubview(errorView)
        view.addSubview(emptyView)

        NSLayoutConstraint.activate([
            webView.topAnchor.constraint(equalTo: view.topAnchor),
            webView.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            webView.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            webView.bottomAnchor.constraint(equalTo: view.bottomAnchor),

            progress.topAnchor.constraint(equalTo: view.safeAreaLayoutGuide.topAnchor),
            progress.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            progress.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            progress.heightAnchor.constraint(equalToConstant: 2),

            spinner.centerXAnchor.constraint(equalTo: view.centerXAnchor),
            spinner.centerYAnchor.constraint(equalTo: view.centerYAnchor),

            errorView.topAnchor.constraint(equalTo: view.topAnchor),
            errorView.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            errorView.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            errorView.bottomAnchor.constraint(equalTo: view.bottomAnchor),

            emptyView.topAnchor.constraint(equalTo: view.topAnchor),
            emptyView.leadingAnchor.constraint(equalTo: view.leadingAnchor),
            emptyView.trailingAnchor.constraint(equalTo: view.trailingAnchor),
            emptyView.bottomAnchor.constraint(equalTo: view.bottomAnchor)
        ])
    }

    private func bindSpeech() {
        // 学生说的话里可能有引号、反斜杠、换行，交给 JSBridge 做转义，别手拼字符串。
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
        // 调试：启动参数 -sd_tab 可直接落到某个页签，方便无 UI 操作时截图验证。
        // 自己解析命令行，不依赖 NSArgumentDomain——它在 open --args 等写法下读不到。
        let tab = ServerStore.argumentValue(for: "sd_tab")
            ?? UserDefaults.standard.string(forKey: "sd_tab")
            ?? ""
        var query: [String] = []
        if !tab.isEmpty { query.append("tab=\(tab)") }
        // 角色必须走 URL 参数：app.js 里 URL 的优先级高于原生桥，
        // 这样同一个网页在两端的身份不会串（也压住了 localStorage 里的旧值）。
        if AppRole.isTeacher { query.append("role=teacher") }
        let suffix = query.isEmpty ? "/m/" : "/m/?" + query.joined(separator: "&")
        guard let url = URL(string: base + suffix) else { return }
        lastLoadedBase = base
        errorView.isHidden = true
        emptyView.isHidden = true
        progress.isHidden = false
        progress.progress = 0
        webView.load(URLRequest(url: url))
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
        let alert = UIAlertController(
            title: "连接学习服务器",
            message: "输入老师提供的地址，例如 http://192.168.1.10:5180",
            preferredStyle: .alert
        )
        alert.addTextField { field in
            field.placeholder = "http://192.168.1.10:5180"
            field.text = ServerStore.url
            field.keyboardType = .URL
            field.autocapitalizationType = .none
            field.autocorrectionType = .no
            field.clearButtonMode = .whileEditing
        }
        alert.addAction(UIAlertAction(title: "取消", style: .cancel))
        alert.addAction(UIAlertAction(title: "连接", style: .default) { [weak self, weak alert] _ in
            let raw = alert?.textFields?.first?.text ?? ""
            self?.connect(raw)
        })
        present(alert, animated: true)
    }

    private func connect(_ raw: String) {
        guard let base = ServerStore.normalize(raw) else {
            showMessage(title: "地址不正确", message: "请填写形如 http://192.168.1.10:5180 的地址。")
            return
        }
        guard let health = URL(string: base + "/api/health") else { return }

        spinner.startAnimating()
        var request = URLRequest(url: health)
        request.timeoutInterval = 5

        URLSession.shared.dataTask(with: request) { [weak self] _, response, error in
            DispatchQueue.main.async {
                self?.spinner.stopAnimating()
                let code = (response as? HTTPURLResponse)?.statusCode ?? 0
                if error == nil && code == 200 {
                    ServerStore.url = base
                    self?.load(base)
                } else {
                    self?.showMessage(
                        title: "连不上服务器",
                        message: "请确认服务端已启动、手机与电脑在同一个 Wi-Fi。\n\n地址：\(base)"
                    )
                }
            }
        }.resume()
    }

    private func showMessage(title: String, message: String) {
        let alert = UIAlertController(title: title, message: message, preferredStyle: .alert)
        alert.addAction(UIAlertAction(title: "修改地址", style: .default) { [weak self] _ in
            self?.promptServer()
        })
        alert.addAction(UIAlertAction(title: "取消", style: .cancel))
        present(alert, animated: true)
    }

    private func showError(_ message: String) {
        progress.isHidden = true
        spinner.stopAnimating()
        errorDetail.text = "请确认服务端已启动、手机与电脑在同一个 Wi-Fi。\n\n\(message)"
        errorView.isHidden = false
    }

    // MARK: - 工具

    private func makeButton(title: String, filled: Bool, action: Selector) -> UIButton {
        let button = UIButton(type: .system)
        button.setTitle(title, for: .normal)
        button.titleLabel?.font = .systemFont(ofSize: 16, weight: .semibold)
        button.layer.cornerRadius = 13
        button.layer.masksToBounds = true
        button.contentEdgeInsets = UIEdgeInsets(top: 13, left: 24, bottom: 13, right: 24)
        if filled {
            button.backgroundColor = brand
            button.setTitleColor(.white, for: .normal)
        } else {
            button.backgroundColor = .secondarySystemBackground
            button.setTitleColor(brand, for: .normal)
        }
        button.addTarget(self, action: action, for: .touchUpInside)
        return button
    }

    private func eval(_ script: String) {
        webView.evaluateJavaScript(script, completionHandler: nil)
    }
}

// MARK: - 网页桥

extension MainViewController: WKScriptMessageHandler {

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
        default:
            break
        }
    }
}

// MARK: - 导航

extension MainViewController: WKNavigationDelegate {

    func webView(_ webView: WKWebView, didStartProvisionalNavigation navigation: WKNavigation!) {
        errorView.isHidden = true
        progress.isHidden = false
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        progress.isHidden = true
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
        let serverHost = ServerStore.url.flatMap { URL(string: $0)?.host }
        if let host = url.host, let serverHost = serverHost, host != serverHost {
            UIApplication.shared.open(url)
            decisionHandler(.cancel)
            return
        }
        decisionHandler(.allow)
    }

    /// 系统内存紧张时 WebKit 会直接把网页进程杀掉，界面会变成一片空白。
    /// 这里原地重新加载一次，学生只会看到进度条闪一下，不用重进 App。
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

extension MainViewController: WKUIDelegate {

    func webView(
        _ webView: WKWebView,
        runJavaScriptAlertPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping () -> Void
    ) {
        let alert = UIAlertController(title: "声动", message: message, preferredStyle: .alert)
        alert.addAction(UIAlertAction(title: "知道了", style: .default) { _ in completionHandler() })
        present(alert, animated: true)
    }

    func webView(
        _ webView: WKWebView,
        runJavaScriptConfirmPanelWithMessage message: String,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (Bool) -> Void
    ) {
        let alert = UIAlertController(title: "声动", message: message, preferredStyle: .alert)
        alert.addAction(UIAlertAction(title: "取消", style: .cancel) { _ in completionHandler(false) })
        alert.addAction(UIAlertAction(title: "确定", style: .default) { _ in completionHandler(true) })
        present(alert, animated: true)
    }

    /// 网页目前不用 window.prompt，但缺了这个回调时 WKWebView 会静默吞掉并立刻回调空串，
    /// 将来网页加了输入框会表现为「点了没反应」，所以提前补上。
    func webView(
        _ webView: WKWebView,
        runJavaScriptTextInputPanelWithPrompt prompt: String,
        defaultText: String?,
        initiatedByFrame frame: WKFrameInfo,
        completionHandler: @escaping (String?) -> Void
    ) {
        let alert = UIAlertController(title: "声动", message: prompt, preferredStyle: .alert)
        alert.addTextField { field in
            field.text = defaultText
        }
        alert.addAction(UIAlertAction(title: "取消", style: .cancel) { _ in completionHandler(nil) })
        alert.addAction(UIAlertAction(title: "确定", style: .default) { [weak alert] _ in
            completionHandler(alert?.textFields?.first?.text ?? "")
        })
        present(alert, animated: true)
    }
}
