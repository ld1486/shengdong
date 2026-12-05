import Foundation
import AVFoundation
import Speech

/// 朗读（TTS）+ 英语语音识别（ASR）。
///
/// 两个平台差别只在「录音这一侧」：
/// - iOS 必须先激活 `AVAudioSession` 并申请录音权限，否则引擎起不来；
/// - macOS 没有 `AVAudioSession`，权限走 `AVCaptureDevice.requestAccess(for: .audio)`。
/// 识别结果与错误的回调格式两边完全一致，网页端只认 `__sdSpeech*` 三个函数。
final class SpeechBridge: NSObject {

    var onResult: ((String) -> Void)?
    var onError: ((String) -> Void)?
    var onState: ((String) -> Void)?

    private let synthesizer = AVSpeechSynthesizer()
    private let recognizer = SFSpeechRecognizer(locale: Locale(identifier: "en-US"))
    private let audioEngine = AVAudioEngine()
    private var request: SFSpeechAudioBufferRecognitionRequest?
    private var task: SFSpeechRecognitionTask?
    private var tapInstalled = false
    private var timeoutWork: DispatchWorkItem?

    /// 每开一次识别就自增。迟到的识别回调发现 sessionId 变了就丢弃，
    /// 否则「上一题刚说完」和「这一题刚开始」的文本会串到一起。
    private var sessionId = 0

    var isRecording: Bool { audioEngine.isRunning }

    /// 单次录音的上限。学生卡住不说话时不能让麦克风一直开着。
    private let recordTimeout: TimeInterval = 20

    // MARK: - 朗读

    func speak(_ text: String, rate: Double) {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return }
        if synthesizer.isSpeaking {
            synthesizer.stopSpeaking(at: .immediate)
        }
        let utterance = AVSpeechUtterance(string: trimmed)
        utterance.voice = AVSpeechSynthesisVoice(language: "en-US")
        // rate 传 0 表示用系统默认语速；1.2 就是快 20%。
        utterance.rate = AVSpeechUtteranceDefaultSpeechRate * Float(rate <= 0 ? 1 : rate)
        synthesizer.speak(utterance)
    }

    func stopSpeaking() {
        synthesizer.stopSpeaking(at: .immediate)
    }

    // MARK: - 语音识别

    /// 提前把两个权限问掉，学生点麦克风时才不会愣一下。
    func prepare() {
        SFSpeechRecognizer.requestAuthorization { _ in }
        requestRecordPermission { _ in }
    }

    func start() {
        guard let recognizer = recognizer else {
            report("这台设备暂时无法使用语音识别，请直接输入英文。")
            return
        }
        guard recognizer.isAvailable else {
            report("语音识别服务暂时不可用，请稍后重试或直接输入英文。")
            return
        }

        SFSpeechRecognizer.requestAuthorization { [weak self] status in
            guard status == .authorized else {
                self?.report("请在“设置 → 声动 → 语音识别”里允许访问。")
                return
            }
            self?.requestRecordPermission { granted in
                guard granted else {
                    self?.report("没有麦克风权限，语音输入不可用，请直接输入英文。")
                    return
                }
                DispatchQueue.main.async {
                    do {
                        try self?.begin(recognizer)
                    } catch {
                        self?.cleanup()
                        self?.report("语音识别启动失败，请直接输入英文。")
                    }
                }
            }
        }
    }

    func stop() {
        sessionId += 1
        cleanup()
    }

    private func begin(_ recognizer: SFSpeechRecognizer) throws {
        cleanup()
        // 注意：只清资源，不动 sessionId —— 本次识别的编号在上面自增过了。
        sessionId += 1
        let currentSession = sessionId

        try activateAudio()
        if audioEngine.isRunning {
            audioEngine.stop()
        }

        let request = SFSpeechAudioBufferRecognitionRequest()
        request.shouldReportPartialResults = false
        // 本地识别能省一次网络往返，但老设备上不一定支持，支持了才开。
        if recognizer.supportsOnDeviceRecognition {
            request.requiresOnDeviceRecognition = true
        }
        self.request = request

        let input = audioEngine.inputNode
        if tapInstalled {
            input.removeTap(onBus: 0)
            tapInstalled = false
        }
        input.installTap(onBus: 0, bufferSize: 1024, format: input.outputFormat(forBus: 0)) { buffer, _ in
            request.append(buffer)
        }
        tapInstalled = true

        audioEngine.prepare()
        try audioEngine.start()
        onState?("请开始说英语…")

        scheduleTimeout(currentSession)

        task = recognizer.recognitionTask(with: request) { [weak self] result, error in
            guard let self = self, currentSession == self.sessionId else { return }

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
                return
            }

            if error != nil {
                self.stop()
                DispatchQueue.main.async {
                    self.onError?("没有听清，请再说一次。")
                }
            }
        }
    }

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
        DispatchQueue.main.asyncAfter(deadline: .now() + recordTimeout, execute: work)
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
        request = nil
        task?.cancel()
        task = nil

        deactivateAudio()
    }

    private func report(_ message: String) {
        DispatchQueue.main.async { [weak self] in
            self?.onError?(message)
        }
    }

    // MARK: - 平台差异

    #if os(iOS)
    private func requestRecordPermission(_ completion: @escaping (Bool) -> Void) {
        AVAudioSession.sharedInstance().requestRecordPermission { granted in
            completion(granted)
        }
    }

    private func activateAudio() throws {
        let session = AVAudioSession.sharedInstance()
        // .measurement 关掉系统降噪，识别准确度比 .record 略高；duckOthers 让背景音乐别压着人声。
        try session.setCategory(.record, mode: .measurement, options: .duckOthers)
        try session.setActive(true, options: .notifyOthersOnDeactivation)
    }

    private func deactivateAudio() {
        try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
    }
    #endif

    #if os(macOS)
    private func requestRecordPermission(_ completion: @escaping (Bool) -> Void) {
        switch AVCaptureDevice.authorizationStatus(for: .audio) {
        case .authorized:
            completion(true)
        case .notDetermined:
            AVCaptureDevice.requestAccess(for: .audio) { granted in
                completion(granted)
            }
        default:
            completion(false)
        }
    }

    /// macOS 没有 AVAudioSession，录音权限在 requestRecordPermission 里已经问过，
    /// 这里只要确保已经授权且输入设备存在即可。
    ///
    /// 注意顺序：必须先查授权状态再碰 `audioEngine.inputNode`。没授权时访问 inputNode
    /// 拿到的格式是 0 声道，AVAudioEngine 会直接抛 Objective-C 异常（不是 Swift 的
    /// throw），那个异常接不住，进程会崩。
    private func activateAudio() throws {
        guard AVCaptureDevice.authorizationStatus(for: .audio) == .authorized else {
            throw SpeechError.noInputDevice
        }
        guard audioEngine.inputNode.inputFormat(forBus: 0).channelCount > 0 else {
            throw SpeechError.noInputDevice
        }
    }

    private func deactivateAudio() {}
    #endif
}

private enum SpeechError: Error {
    case noInputDevice
}
