import AVFoundation
import Speech

/// 系统朗读与语音识别。WKWebView 里没有可用的 Web Speech API，因此由原生接管。
///
/// 识别优先用设备端离线模型：iOS 13+ 自带 en-US 离线包，没有网络也能答题；
/// 设备确实不支持时才回退到 Apple 的在线识别（和安卓端“优先本机识别”的策略一致）。
final class SpeechBridge: NSObject {

    var onResult: ((String) -> Void)?
    var onError: ((String) -> Void)?
    /// 给页面的状态提示，对齐安卓端的 window.__sdSpeechState。
    var onState: ((String) -> Void)?

    private let synthesizer = AVSpeechSynthesizer()
    private let recognizer = SFSpeechRecognizer(locale: Locale(identifier: "en-US"))
    private let audioEngine = AVAudioEngine()
    private var request: SFSpeechAudioBufferRecognitionRequest?
    private var task: SFSpeechRecognitionTask?
    private var tapInstalled = false
    private var timeoutWork: DispatchWorkItem?
    /// 每开一次录音就自增，旧会话的迟到回调直接丢弃。
    private var sessionId = 0

    var isRecording: Bool { audioEngine.isRunning }

    // MARK: - 朗读

    func speak(_ text: String, rate: Double) {
        guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { return }
        if synthesizer.isSpeaking {
            synthesizer.stopSpeaking(at: .immediate)
        }
        let utterance = AVSpeechUtterance(string: text)
        utterance.voice = AVSpeechSynthesisVoice(language: "en-US")
        utterance.rate = AVSpeechUtteranceDefaultSpeechRate * Float(rate <= 0 ? 1 : rate)
        synthesizer.speak(utterance)
    }

    func stopSpeaking() {
        synthesizer.stopSpeaking(at: .immediate)
    }

    // MARK: - 语音识别

    /// 提前把两个权限问掉，学生进答题页时就不用现等弹窗。
    func prepare() {
        SFSpeechRecognizer.requestAuthorization { _ in }
        AVAudioSession.sharedInstance().requestRecordPermission { _ in }
    }

    func start() {
        guard let recognizer = recognizer else {
            onError?("这台设备暂时无法使用语音识别，请直接输入英文。")
            return
        }
        guard recognizer.isAvailable else {
            onError?("语音识别服务暂时不可用，请稍后重试或直接输入英文。")
            return
        }

        SFSpeechRecognizer.requestAuthorization { [weak self] status in
            guard let self = self else { return }
            guard status == .authorized else {
                DispatchQueue.main.async {
                    self.onError?("请在“设置 → 声动 → 语音识别”里允许访问。")
                }
                return
            }

            AVAudioSession.sharedInstance().requestRecordPermission { granted in
                guard granted else {
                    DispatchQueue.main.async {
                        self.onError?("没有麦克风权限，语音输入不可用，请直接输入英文。")
                    }
                    return
                }
                DispatchQueue.main.async {
                    do {
                        try self.begin(recognizer)
                    } catch {
                        self.cleanup()
                        self.onError?("语音识别启动失败，请直接输入英文。")
                    }
                }
            }
        }
    }

    private func begin(_ recognizer: SFSpeechRecognizer) throws {
        // 只清资源，不动 sessionId：下面马上要开一个新会话。
        cleanup()
        sessionId += 1
        let session = sessionId

        let audioSession = AVAudioSession.sharedInstance()
        try audioSession.setCategory(.record, mode: .measurement, options: .duckOthers)
        try audioSession.setActive(true, options: .notifyOthersOnDeactivation)

        let request = SFSpeechAudioBufferRecognitionRequest()
        request.shouldReportPartialResults = false
        // 有离线包就强制本机识别，避免走 Apple 服务器（慢，且网络差会直接失败）。
        if recognizer.supportsOnDeviceRecognition {
            request.requiresOnDeviceRecognition = true
        }
        self.request = request

        let input = audioEngine.inputNode
        let format = input.outputFormat(forBus: 0)
        input.installTap(onBus: 0, bufferSize: 1024, format: format) { buffer, _ in
            request.append(buffer)
        }
        tapInstalled = true

        audioEngine.prepare()
        try audioEngine.start()

        onState?("请开始说英语…")
        scheduleTimeout(session)

        task = recognizer.recognitionTask(with: request) { [weak self] result, error in
            guard let self = self, session == self.sessionId else { return }

            if let result = result, result.isFinal {
                let text = result.bestTranscription.formattedString
                    .trimmingCharacters(in: .whitespacesAndNewlines)
                self.stop()
                DispatchQueue.main.async {
                    if text.isEmpty {
                        self.onError?("没有听清，请再说一次。")
                    } else {
                        self.onResult?(text)
                    }
                }
            } else if error != nil {
                self.stop()
                DispatchQueue.main.async {
                    self.onError?("没有听清，请再说一次。")
                }
            }
        }
    }

    /// SFSpeechRecognizer 偶尔会一直不出结果，加个兜底，否则界面会卡在“请开始说英语…”。
    private func scheduleTimeout(_ session: Int) {
        timeoutWork?.cancel()
        let work = DispatchWorkItem { [weak self] in
            guard let self = self, session == self.sessionId else { return }
            self.stop()
            DispatchQueue.main.async {
                self.onError?("没有听到语音，请靠近麦克风重试。")
            }
        }
        timeoutWork = work
        DispatchQueue.main.asyncAfter(deadline: .now() + 20, execute: work)
    }

    func stop() {
        sessionId += 1
        cleanup()
    }

    private func cleanup() {
        timeoutWork?.cancel()
        timeoutWork = nil

        if tapInstalled {
            audioEngine.inputNode.removeTap(onBus: 0)
            tapInstalled = false
        }
        if audioEngine.isRunning {
            audioEngine.stop()
        }
        request?.endAudio()
        task?.cancel()
        task = nil
        request = nil
        try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
    }
}
