import Foundation

/// 服务器地址保存在 UserDefaults，和安卓端一样自动补协议与默认端口。
enum ServerStore {

    private static let key = "server_url"

    static var url: String? {
        get { UserDefaults.standard.string(forKey: key) }
        set { UserDefaults.standard.set(newValue, forKey: key) }
    }

    static func normalize(_ raw: String) -> String? {
        var value = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !value.isEmpty else { return nil }

        let lower = value.lowercased()
        if !lower.hasPrefix("http://") && !lower.hasPrefix("https://") {
            value = "http://" + value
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
