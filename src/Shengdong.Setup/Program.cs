using System.Reflection;

namespace Shengdong.Setup;

internal static class Program
{
    public const string ProductName = "声动";
    public const string Version = "1.0.0";

    /// <summary>安装包对应的端：完整包 / 服务端 / 教师端 / 学生端，来自内嵌的 role.txt。</summary>
    public static string Role { get; } = Installer.ReadRole();

    public static bool IsBundle => Role == "完整包";

    public static string DefaultTarget => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs",
        IsBundle ? ProductName : $"{ProductName}-{Role}");

    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetHighDpiMode(HighDpiMode.SystemAware);

        var silent = args.Any(arg => string.Equals(arg, "/S", StringComparison.OrdinalIgnoreCase));
        var targetArg = args.FirstOrDefault(arg =>
            arg.StartsWith("/D=", StringComparison.OrdinalIgnoreCase) ||
            arg.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase));
        var target = targetArg == null
            ? null
            : targetArg.StartsWith("--dir=", StringComparison.OrdinalIgnoreCase)
                ? targetArg[6..]
                : targetArg[3..];
        target = string.IsNullOrWhiteSpace(target) ? DefaultTarget : target;

        if (silent)
        {
            try
            {
                Installer.Install(target, null, true);
            }
            catch (Exception ex)
            {
                var log = Path.Combine(Path.GetTempPath(), "shengdong-setup-error.log");
                File.WriteAllText(log, ex.ToString());
                Environment.Exit(1);
            }

            return;
        }

        Application.Run(new SetupForm(target));
    }

    public static Stream OpenPayload()
    {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")
            ?? throw new InvalidOperationException("安装包数据缺失，请重新下载完整的安装程序。");
    }
}
