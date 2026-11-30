package cn.shengdong.app;

import android.content.Context;
import android.content.SharedPreferences;
import android.net.Uri;

/** 保存在本机的服务器地址。 */
public final class AppConfig {

    private static final String PREFS = "shengdong";
    private static final String KEY_SERVER = "server_url";

    private AppConfig() {
    }

    public static String serverUrl(Context context) {
        return context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
                .getString(KEY_SERVER, "");
    }

    public static void saveServerUrl(Context context, String url) {
        SharedPreferences prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        prefs.edit().putString(KEY_SERVER, url).apply();
    }

    /** 把 "192.168.1.10"、"http://192.168.1.10:5180/" 统一成 "http://192.168.1.10:5180"。 */
    public static String normalize(String raw) {
        String value = raw == null ? "" : raw.trim();
        if (value.isEmpty()) {
            return "";
        }
        if (!value.startsWith("http://") && !value.startsWith("https://")) {
            value = "http://" + value;
        }
        boolean https = value.startsWith("https://");
        Uri uri = Uri.parse(value);
        String host = uri.getHost();
        if (host == null || host.isEmpty()) {
            return "";
        }
        int port = uri.getPort();
        if (port <= 0) {
            port = https ? 443 : 5180;
        }
        return (https ? "https://" : "http://") + host + ":" + port;
    }
}
