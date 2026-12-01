using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using MaterialDesignThemes.Wpf;
using Shengdong.Client;
using Shengdong.Client.Ui;
using Shengdong.Shared;

namespace Shengdong.Teacher;

public partial class LoginWindow : Window
{
    private static readonly Regex PhoneRegex = new(@"^1[3-9]\d{9}$", RegexOptions.Compiled);
    private bool _busy;

    public LoginWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        ThemeIcon.Kind = ThemeService.IsDark ? PackIconKind.WeatherSunny : PackIconKind.WeatherNight;
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        ThemeService.Toggle();
        ThemeIcon.Kind = ThemeService.IsDark ? PackIconKind.WeatherSunny : PackIconKind.WeatherNight;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ServerBox.Text = AppServices.Settings.ServerUrl;
        LoginPhone.Focus();

        if (string.IsNullOrWhiteSpace(AppServices.Settings.TeacherToken))
        {
            return;
        }

        StatusText.Text = "正在恢复登录状态...";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var restored = await AppServices.TryRestoreSessionAsync(Roles.Teacher, timeout.Token);
        if (restored)
        {
            OpenMainWindow();
        }
        else
        {
            StatusText.Text = "首次使用请先启动 Shengdong.Server。";
        }
    }

    private void Mode_Changed(object sender, RoutedEventArgs e)
    {
        if (RegisterPanel == null || LoginPanel == null || WelcomeTitle == null)
        {
            return;
        }

        var register = RegisterTab.IsChecked == true;
        LoginPanel.Visibility = register ? Visibility.Collapsed : Visibility.Visible;
        RegisterPanel.Visibility = register ? Visibility.Visible : Visibility.Collapsed;
        WelcomeTitle.Text = register ? "创建教师账号" : "教师登录";
        WelcomeSubtitle.Text = register
            ? "注册后即可创建班级、布置作业和查看学情。"
            : "登录后管理班级、布置作业并查看学生提交。";
        HideError();
    }

    private async void Login_Click(object sender, RoutedEventArgs e)
    {
        await AuthenticateAsync(false);
    }

    private async void Register_Click(object sender, RoutedEventArgs e)
    {
        await AuthenticateAsync(true);
    }

    private async Task AuthenticateAsync(bool register)
    {
        if (_busy)
        {
            return;
        }

        HideError();
        var phone = (register ? RegisterPhone.Text : LoginPhone.Text).Trim();
        var password = register ? RegisterPassword.Password : LoginPassword.Password;
        var name = RegisterNameBox.Text.Trim();
        var invite = RegisterInvite.Text.Trim();

        if (register && name.Length == 0)
        {
            ShowError("请输入姓名。");
            RegisterNameBox.Focus();
            return;
        }

        if (!PhoneRegex.IsMatch(phone))
        {
            ShowError("请输入有效的 11 位手机号。");
            (register ? RegisterPhone : LoginPhone).Focus();
            return;
        }

        if (password.Length < 6)
        {
            ShowError("密码至少需要 6 位。");
            (register ? RegisterPassword : LoginPassword).Focus();
            return;
        }

        if (register && invite.Length == 0)
        {
            ShowError("请输入教师邀请码。");
            RegisterInvite.Focus();
            return;
        }

        try
        {
            AppServices.RememberServer(ServerBox.Text);
        }
        catch (ArgumentException ex)
        {
            ShowError(ex.Message);
            ServerBox.Focus();
            return;
        }

        SetBusy(true, register ? "正在注册..." : "正在登录...");
        try
        {
            var auth = register
                ? await AppServices.Api.RegisterAsync(new RegisterRequest
                {
                    Phone = phone,
                    Password = password,
                    Name = name,
                    Role = Roles.Teacher,
                    InviteCode = invite
                })
                : await AppServices.Api.LoginAsync(phone, password);

            if (!string.Equals(auth.User.Role, Roles.Teacher, StringComparison.Ordinal))
            {
                ShowError("该手机号不是教师账号，请使用教师端注册或换用学生端登录。");
                return;
            }

            AppServices.SaveLogin(auth, Roles.Teacher);
            OpenMainWindow();
        }
        catch (ApiException ex)
        {
            ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            ShowError($"登录失败：{ex.Message}");
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void OpenMainWindow()
    {
        var main = new MainWindow();
        Application.Current.MainWindow = main;
        main.Show();
        Close();
    }

    private void SetBusy(bool busy, string? message)
    {
        _busy = busy;
        LoginButton.IsEnabled = !busy;
        RegisterButton.IsEnabled = !busy;
        LoginButton.Content = busy && LoginTab.IsChecked == true ? "正在登录..." : "登录";
        RegisterButton.Content = busy && RegisterTab.IsChecked == true ? "正在注册..." : "注册并登录";
        if (message != null)
        {
            StatusText.Text = message;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void HideError()
    {
        ErrorText.Text = "";
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _busy)
        {
            return;
        }

        e.Handled = true;
        if (RegisterTab.IsChecked == true)
        {
            Register_Click(sender, new RoutedEventArgs());
        }
        else
        {
            Login_Click(sender, new RoutedEventArgs());
        }
    }
}
