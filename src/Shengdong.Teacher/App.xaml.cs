using System.Windows;
using System.Windows.Threading;
using Shengdong.Client;
using Shengdong.Client.Ui;

namespace Shengdong.Teacher;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppServices.Initialize();
        ThemeService.Initialize();
        WindowTheme.Initialize();
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        // 后台预热连接，不阻塞窗口显示。
        _ = AppServices.Api.WarmupAsync();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"程序遇到未处理的错误：\n\n{e.Exception.Message}",
            "声动 · 教师端",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
