import Foundation

/// 当前端扮演的角色。
///
/// 教师端与学生端共用同一套网页（`/m/`），区别只有两件事：
/// ① 打开的 URL 带 `?role=teacher`，② 原生桥的 `role()` 要如实回答。
/// 所以外壳把自己的角色写进 Info.plist 的 `SDRole`，运行时读出来即可。
///
/// 这样同一个工程能产出三种壳：iOS 学生端、macOS 学生端、macOS 教师端。
enum AppRole {

    static let infoKey = "SDRole"

    /// 只认 `teacher`，其它任何值（缺键、拼错、空串）都当学生端，避免误把学生当老师。
    static var current: String {
        let raw = (Bundle.main.object(forInfoDictionaryKey: infoKey) as? String) ?? ""
        return raw.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() == "teacher"
            ? "teacher"
            : "student"
    }

    static var isTeacher: Bool { current == "teacher" }

    /// 窗口标题 / 关于面板里用的名字。
    static var displayName: String {
        #if os(macOS)
        return isTeacher ? "声动教师端" : "声动学生端"
        #else
        return "声动"
        #endif
    }
}
