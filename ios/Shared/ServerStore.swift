import Foundation

/// 服务器地址保存在 UserDefaults，和安卓端一样自动补协议与默认端口。
enum ServerStore {

    private static let key = "server_url"

    static var url: String? {
        get {
            // 启动参数 -server_url 会落到 NSArgumentDomain 里，调试与 CI 用它免去手填。
            let value = UserDefaults.standard.string(forKey: key)?
                .trimmingCharacters(in: .whitespacesAndNewlines)
            guard let value = value, !value.isEmpty else { return nil }
            return value
        }
        set {
            let cleaned = newValue?.trimmingCharacters(in: .whitespacesAndNewlines)
            if let cleaned = cleaned, !cleaned.isEmpty {
                UserDefaults.standard.set(cleaned, forKey: key)
            } else {
                UserDefaults.standard.removeObject(forKey: key)
            }
        }
    }

    static func normalize(_ raw: String) -> String? {
        var value = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !value.isEmpty else { return nil }

        let lower = value.lowercased()
        if !lower.hasPrefix("http://") && !lower.hasPrefix("https://") {
            value = "http://" + value
        }
        // 老师经常直接抄 "192.168.1.10:5180/"，尾巴上的斜杠会让拼接出现双斜杠。
        while value.hasSuffix("/") {
            value.removeLast()
        }

        guard let components = URLComponents(string: value),
              let host = components.host,
              !host.isEmpty else {
            return nil
        }

        let scheme = components.scheme?.lowercased() == "https" ? "https" : "http"
        let port = components.port ?? (scheme == "https" ? 443 : 5180)
        return "\(scheme)://\(host):\(port)"
    }
}
