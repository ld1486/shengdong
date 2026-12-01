using System.IO;
using System.Text.Json;
using Shengdong.Client.Security;

namespace Shengdong.Client;

public sealed class ClientSettings
{
    public string ServerUrl { get; set; } = "http://localhost:5180";
    public string? TeacherToken { get; set; }
    public string? StudentToken { get; set; }

    /// <summary>听力播放速度，对应 SpeechSynthesizer.Rate（-10 ~ 10）。</summary>
    public int SpeechRate { get; set; }

    /// <summary>界面主题：Light / Dark。</summary>
    public string Theme { get; set; } = "Light";
}

public static class LocalStore
{
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static string SettingsPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Shengdong",
        "client-settings.json");

    public static ClientSettings Load()
    {
        lock (Sync)
        {
            try
            {
                if (!File.Exists(SettingsPath))
                {
                    return new ClientSettings();
                }

                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<ClientSettings>(json, Options);
                if (settings == null)
                {
                    return new ClientSettings();
                }

                var migrated = false;
                settings.TeacherToken = DecryptToken(settings.TeacherToken, ref migrated);
                settings.StudentToken = DecryptToken(settings.StudentToken, ref migrated);
                settings.SpeechRate = Math.Clamp(settings.SpeechRate, -4, 4);

                if (migrated)
                {
                    // 旧版本是明文令牌，读取后立即换成 DPAPI 密文。
                    SaveInternal(settings);
                }

                return settings;
            }
            catch
            {
                // 配置损坏或换了 Windows 用户时回退默认值，不阻塞启动。
                return new ClientSettings();
            }
        }
    }

    public static void Save(ClientSettings settings)
    {
        lock (Sync)
        {
            try
            {
                SaveInternal(settings);
            }
            catch
            {
                // 本地配置写入失败（磁盘权限、DPAPI 等）不应阻塞登录或答题。
            }
        }
    }

    private static void SaveInternal(ClientSettings settings)
    {
        var directory = Path.GetDirectoryName(SettingsPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var snapshot = new ClientSettings
        {
            ServerUrl = settings.ServerUrl,
            TeacherToken = EncryptToken(settings.TeacherToken),
            StudentToken = EncryptToken(settings.StudentToken),
            SpeechRate = Math.Clamp(settings.SpeechRate, -4, 4),
            Theme = settings.Theme
        };

        var json = JsonSerializer.Serialize(snapshot, Options);
        var tempPath = SettingsPath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, SettingsPath, true);
    }

    private static string? EncryptToken(string? token)
    {
        return string.IsNullOrWhiteSpace(token) ? null : DpapiProtector.Protect(token);
    }

    private static string? DecryptToken(string? token, ref bool migrated)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        if (!DpapiProtector.IsProtected(token))
        {
            migrated = true;
            return token;
        }

        try
        {
            return DpapiProtector.Unprotect(token);
        }
        catch
        {
            // 解密失败（换了用户或配置被拷贝）视为未登录。
            migrated = true;
            return null;
        }
    }
}
