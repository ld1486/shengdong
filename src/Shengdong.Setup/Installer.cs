using System.Diagnostics;
using System.IO.Compression;
using System.Text;

namespace Shengdong.Setup;

internal static class Installer
{
    /// <summary>读取安装包内嵌的端标记，缺省按完整包处理。</summary>
    public static string ReadRole()
    {
        try
        {
            using var payload = Program.OpenPayload();
            using var archive = new ZipArchive(payload, ZipArchiveMode.Read);
            var entry = archive.GetEntry("role.txt");
            if (entry == null)
            {
                return "完整包";
            }

            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            var text = reader.ReadToEnd().Trim();
            return string.IsNullOrEmpty(text) ? "完整包" : text;
        }
        catch
        {
            return "完整包";
        }
    }

    public static void Install(string target, IProgress<int>? progress, bool createDesktopShortcuts)
    {
        var fullTarget = Path.GetFullPath(target);
        using var payload = Program.OpenPayload();
        using var archive = new ZipArchive(payload, ZipArchiveMode.Read);

        progress?.Report(8);
        Directory.CreateDirectory(fullTarget);

        var total = Math.Max(1, archive.Entries.Count);
        var done = 0;
        foreach (var entry in archive.Entries)
        {
            // role.txt 只用于安装器识别端类型，不落到安装目录。
            if (string.Equals(entry.FullName, "role.txt", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var destination = Path.GetFullPath(Path.Combine(fullTarget, entry.FullName));
            if (!destination.StartsWith(fullTarget + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("安装包内容异常。");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(destination);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                entry.ExtractToFile(destination, true);
            }

            done++;
            if (done % 4 == 0 || done == total)
            {
                progress?.Report(10 + (int)(done / (double)total * 68));
            }
        }

        progress?.Report(82);
        CreateShortcuts(fullTarget, createDesktopShortcuts);
        progress?.Report(100);
    }

    private static void CreateShortcuts(string target, bool createDesktopShortcuts)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null)
        {
            return;
        }

        dynamic shell = Activator.CreateInstance(shellType)!;
        var startMenu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "声动");
        Directory.CreateDirectory(startMenu);

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var icon = Path.Combine(target, "app.ico");

        var items = new[]
        {
            new Shortcut("声动 · 教师端", Path.Combine(target, "Teacher", "Shengdong.Teacher.exe"),
                Path.Combine(target, "Teacher"), Path.Combine(target, "Teacher", "Shengdong.Teacher.exe"), "声动教师端"),
            new Shortcut("声动 · 学生端", Path.Combine(target, "Student", "Shengdong.Student.exe"),
                Path.Combine(target, "Student"), Path.Combine(target, "Student", "Shengdong.Student.exe"), "声动学生端"),
            new Shortcut("声动 · 服务端", Path.Combine(target, "Server", "启动服务器.cmd"),
                Path.Combine(target, "Server"), Path.Combine(target, "Server", "Shengdong.Server.exe"), "声动服务端"),
            new Shortcut("声动 · 使用说明", Path.Combine(target, "使用说明.txt"),
                target, icon, "声动使用说明"),
            new Shortcut("声动 · 安卓安装包", Path.Combine(target, "Mobile"),
                target, icon, "把手机安装包发给学生")
        };

        foreach (var item in items)
        {
            if (!File.Exists(item.Target) && !Directory.Exists(item.Target))
            {
                continue;
            }

            CreateShortcut(shell, Path.Combine(startMenu, item.Name + ".lnk"), item);
            if (createDesktopShortcuts)
            {
                CreateShortcut(shell, Path.Combine(desktop, item.Name + ".lnk"), item);
            }
        }
    }

    private static void CreateShortcut(dynamic shell, string linkPath, Shortcut item)
    {
        try
        {
            dynamic link = shell.CreateShortcut(linkPath);
            link.TargetPath = item.Target;
            link.WorkingDirectory = item.WorkingDirectory;
            link.IconLocation = item.Icon + ",0";
            link.Description = item.Description;
            link.Save();
        }
        catch
        {
            // 快捷方式创建失败不影响程序本体安装。
        }
    }

    private sealed record Shortcut(
        string Name,
        string Target,
        string WorkingDirectory,
        string Icon,
        string Description);
}
