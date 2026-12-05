import Foundation

/// 服务器地址保存在 UserDefaults，和安卓端一样自动补协议与默认端口。
///
/// 调试/自动化还可以用启动参数指定：
///   -server_url http://192.168.1.10:5180
/// 这里刻意自己解析 CommandLine.arguments，而不是只靠 UserDefaults 的
/// NSArgumentDomain：后者要求参数严格是 "-键 值" 两个 token，CI 里用
/// open --args 或带 = 的写法时会静默读不到，表现为 app 一启动就停在
/// 「填写服务器地址」框上，看日志完全查不出原因。
enum ServerStore {

    private static let key = "server_url"

    static var url: String? {
        get {
            if let argument = argumentValue(for: "server_url") {
                let cleaned = argument.trimmingCharacters(in: .whitespacesAndNewlines)
                if !cleaned.isEmpty { return cleaned }
            }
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

    /// 支持三种写法，都是命令行里常见的：
    ///   -server_url http://a:5180
    ///   --server_url http://a:5180
    ///   -server_url=http://a:5180
    static func argumentValue(for name: String) -> String? {
        let arguments = CommandLine.arguments
        var index = 1
        while index < arguments.count {
            let current = arguments[index]
            for prefix in ["--", "-"] where current.hasPrefix(prefix) {
                let body = String(current.dropFirst(prefix.count))
                if body == name {
                    let next = index + 1
                    if next < arguments.count {
                        return arguments[next]
                    }
                    return nil
                }
                if body.hasPrefix(name + "=") {
                    return String(body.dropFirst(name.count + 1))
                }
            }
            index += 1
        }
        return nil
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
