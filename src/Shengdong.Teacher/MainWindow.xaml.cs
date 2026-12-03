using System.Globalization;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using MaterialDesignThemes.Wpf;
using Shengdong.Client;
using Shengdong.Client.Ui;
using Shengdong.Shared;

namespace Shengdong.Teacher;

public partial class MainWindow : Window
{
    private List<ClassDto> _classes = new();
    private List<HomeworkSummaryDto> _homework = new();
    private List<QuestionBankItemDto> _questions = new();
    private List<QuestionBankItemDto> _filteredQuestions = new();
    private readonly DispatcherTimer _toastTimer;
    private readonly DispatcherTimer _searchTimer;
    private bool _busy;
    private bool _suppressNav;
    private bool _suppressFilter;
    private bool _suppressBankFilter;
    private bool _suppressAnalysisFilter;
    private bool _analysisLoading;
    private string _currentPage = "dashboard";

    public MainWindow()
    {
        InitializeComponent();
        ThemeIcon.Kind = ThemeService.IsDark ? PackIconKind.WeatherSunny : PackIconKind.WeatherNight;
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            Toast.Visibility = Visibility.Collapsed;
        };

        // 题库搜索框逐字过滤会不停重建右侧预览面板，做一次 220ms 防抖让输入更顺滑。
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            ApplyBankFilter();
        };
    }

    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        ThemeService.Toggle();
        ThemeIcon.Kind = ThemeService.IsDark ? PackIconKind.WeatherSunny : PackIconKind.WeatherNight;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var user = AppServices.CurrentUser;
        if (user == null)
        {
            OpenLoginWindow();
            return;
        }

        UserNameText.Text = user.Name;
        UserPhoneText.Text = user.Phone;
        UserAvatarText.Text = UiText.Initial(user.Name);
        GreetingText.Text = $"{UiText.Greeting()}，{user.Name}";
        TodayText.Text = DateTime.Now.ToString("yyyy年M月d日 dddd", CultureInfo.GetCultureInfo("zh-CN"));

        await LoadCoreAsync();
        await ShowPageAsync("dashboard");
    }

    private async Task LoadCoreAsync()
    {
        SetBusy(true, "正在同步班级和作业...");
        try
        {
            var classesTask = AppServices.Api.GetClassesAsync();
            var homeworkTask = AppServices.Api.GetHomeworkAsync();
            await Task.WhenAll(classesTask, homeworkTask);
            _classes = await classesTask;
            _homework = await homeworkTask;
            BuildClassFilter();
            RenderDashboard();
            RenderClasses();
            RenderHomework();
            BuildAnalysisFilter();
            SetServerState(true, "服务器已连接");
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            SetBusy(false, null);
            AppServices.SignOutLocal();
            MessageBox.Show(this, "登录已失效，请重新登录。", "声动 · 教师端", MessageBoxButton.OK, MessageBoxImage.Information);
            OpenLoginWindow();
        }
        catch (Exception ex)
        {
            SetServerState(false, "服务器连接失败");
            MessageBox.Show(this, ex.Message, "加载失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void SetServerState(bool online, string text)
    {
        ServerBadgeText.Text = text;
        // 动态资源：换肤时状态点与文字一起变色。
        ServerDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, online ? "GreenBrush" : "RedBrush");
        ServerBadgeText.SetResourceReference(TextBlock.ForegroundProperty, online ? "GreenBrush" : "RedBrush");
    }

    private void SetBusy(bool busy, string? message)
    {
        _busy = busy;
        BusyOverlay.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (message != null)
        {
            BusyText.Text = message;
        }
    }

    private void ShowToast(string message)
    {
        ToastText.Text = message;
        Toast.Visibility = Visibility.Visible;
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private async void Logout_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "确定要退出登录吗？", "声动 · 教师端",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        AppServices.SignOutLocal();
        OpenLoginWindow();
    }

    private void OpenLoginWindow()
    {
        var login = new LoginWindow();
        Application.Current.MainWindow = login;
        login.Show();
        Close();
    }

    private sealed class FilterItem
    {
        public FilterItem(string value, string label)
        {
            Value = value;
            Label = label;
        }

        public string Value { get; }
        public string Label { get; }
    }
}
