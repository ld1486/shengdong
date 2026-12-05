import Foundation

/// 把 Swift 字符串安全地塞进 JS 表达式。
///
/// 语音识别结果是学生说的话，里面可能有引号、反斜杠、换行、甚至 emoji；
/// 直接字符串拼接会把整段脚本变成语法错误，所以一律走 JSON 编码再剥掉外层方括号。
enum JSBridge {

    /// 返回一个可直接拼进 JS 的字符串字面量（含两侧引号）。
    static func literal(_ value: String) -> String {
        guard let data = try? JSONSerialization.data(withJSONObject: [value]),
              let json = String(data: data, encoding: .utf8) else {
            return "\"\""
        }
        return String(json.dropFirst().dropLast())
    }

    /// 生成 `window.fn&&window.fn("...")`，页面没有这个回调时静默跳过。
    static func callback(_ function: String, _ value: String) -> String {
        "window.\(function)&&window.\(function)(\(literal(value)))"
    }
}
