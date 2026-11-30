package cn.shengdong.app;

/**
 * 构建时注入的端标识。build-apk.ps1 会为家长端重写本文件，
 * 同一个代码库因此能产出包名、名称、图标、入口都不同的两个 APK。
 */
public final class Flavor {

    public static final String ROLE = "student";
    public static final String WEB_PATH = "/m/?role=student";

    private Flavor() {
    }
}
