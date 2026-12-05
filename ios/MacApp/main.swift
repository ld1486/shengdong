import AppKit

// 不用 @main / storyboard：AppKit 的入口就这么几行，反而比 SwiftUI 的
// @main 生命周期更好控制（我们要在窗口出现前装好菜单和网页配置）。
let application = NSApplication.shared
let controller = AppDelegate()
application.delegate = controller
// setActivationPolicy 返回 Bool，不关心结果但要显式丢掉，否则编译会报未使用返回值的警告。
_ = application.setActivationPolicy(.regular)
application.run()
