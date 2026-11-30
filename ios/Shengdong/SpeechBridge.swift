import AVFoundation
import Speech

/// 系统朗读与语音识别。WKWebView 里没有可用的 Web Speech API，因此由原生接管。
final class SpeechBridge: NSObject {

    var onResult: ((String) -> Void)?
    var onError: ((String) -> Void)?

    private let synthesizer = AVSpeechSynthesizer()
    private let recognizer = SFSpeechRecognizer(locale: Locale(identifier: "en-US"))
    private let audioEngine = AVAudioEngine()
    private var request: SFSpeechAudioBufferRecognitionRequest?
    private var task: SFSpeechRecognitionTask?
    private var tapInstalled = false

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

    func start() {
        guard let recognizer = recognizer, recognizer.isAvailable else {
            onError?("这台设备暂时无法使用语音识别，请直接输入英文。")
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
                        self.onError?("语音识别启动失败，请直接输入英文。")
                    }
                }
            }
        }
    }

    private func begin(_ recognizer: SFSpeechRecognizer) throws {
        stop()

        let session = AVAudioSession.sharedInstance()
        try session.setCategory(.record, mode: .measurement, options: .duckOthers)
        try session.setActive(true, options: .notifyOthersOnDeactivation)

        let request = SFSpeechAudioBufferRecognitionRequest()
        request.shouldReportPartialResults = false
        self.request = request

        let input = audioEngine.inputNode
        let format = input.outputFormat(forBus: 0)
        input.installTap(onBus: 0, bufferSize: 1024, format: format) { buffer, _ in
            request.append(buffer)
        }
        tapInstalled = true

        audioEngine.prepare()
        try audioEngine.start()

        task = recognizer.recognitionTask(with: request) { [weak self] result, error in
            guard let self = self else { return }
            if let result = result, result.isFinal {
                let text = result.bestTranscription.formattedString
                self.stop()
                DispatchQueue.main.async { self.onResult?(text) }
            } else if error != nil {
                self.stop()
                DispatchQueue.main.async { self.onError?("没有听清，请再说一次。") }
            }
        }
    }

    func stop() {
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
