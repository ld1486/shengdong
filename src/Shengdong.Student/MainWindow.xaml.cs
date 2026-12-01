using System.Globalization;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;
using Shengdong.Client;
using Shengdong.Client.Ui;
using Shengdong.Shared;

namespace Shengdong.Student;

public partial class MainWindow : Window
{
    private List<ClassDto> _classes = new();
    private List<HomeworkSummaryDto> _homework = new();
    private StudentReportDto _report = new();
    private PracticeCatalogDto? _practiceCatalog;
    private List<MistakeItemDto> _mistakes = new();
    private readonly DispatcherTimer _toastTimer;
    private bool _busy;
    private string _currentPage = "homework";
    private string _mistakeType = "";

    public MainWindow()
    {
        InitializeComponent();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            Toast.Visibility = Visibility.Collapsed;
        };
        ThemeIcon.Kind = ThemeService.IsDark ? PackIconKind.WeatherSunny : PackIconKind.WeatherNight;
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

        await LoadAllAsync();
        await ShowPageAsync("homework");
    }

    private async Task LoadAllAsync()
    {
        SetBusy(true, "正在同步作业和报告...");
        try
        {
            var classesTask = AppServices.Api.GetClassesAsync();
            var homeworkTask = AppServices.Api.GetHomeworkAsync();
            var reportTask = AppServices.Api.GetReportAsync();
            await Task.WhenAll(classesTask, homeworkTask, reportTask);
            _classes = await classesTask;
            _homework = await homeworkTask;
            _report = await reportTask;
            RenderHomework();
            RenderClasses();
            RenderReport();
            SetServerState(true, "服务器已连接");
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            SetBusy(false, null);
            AppServices.SignOutLocal();
            MessageBox.Show(this, "登录已失效，请重新登录。", "声动 · 学生端", MessageBoxButton.OK, MessageBoxImage.Information);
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

    private void RenderHomework()
    {
        var completed = _homework.Count(item => item.Submitted);
        var pending = _homework.Count - completed;
        StatPending.Text = pending.ToString();
        StatCompleted.Text = completed.ToString();

        var percents = _homework
            .Where(item => item.Submitted && item.MyScore.HasValue && item.TotalPoints > 0)
            .Select(item => item.MyScore!.Value / item.TotalPoints * 100)
            .ToList();
        StatAverage.Text = percents.Count == 0 ? "—" : $"{percents.Average():0.#}%";

        ApplyHomeworkFilter();
    }

    private void ApplyHomeworkFilter()
    {
        var showAll = FilterAll.IsChecked == true;
        var showPending = FilterPending.IsChecked == true;
        var list = showAll
            ? _homework
            : showPending
                ? _homework.Where(item => !item.Submitted).ToList()
                : _homework.Where(item => item.Submitted).ToList();

        HomeworkList.ItemsSource = list;
        HomeworkEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HomeworkEmpty.Text = _homework.Count == 0
            ? "暂时没有作业。加入班级后，老师布置的作业会显示在这里。"
            : showPending
                ? "太棒了，当前没有待完成的作业。"
                : showAll
                    ? "暂时没有作业。"
                    : "还没有已完成的作业，先选一份作业开始练习吧。";
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            ApplyHomeworkFilter();
        }
    }

    private void RenderClasses()
    {
        ClassList.ItemsSource = _classes;
        ClassEmpty.Visibility = _classes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderReport()
    {
        ReportCompleted.Text = _report.CompletedCount.ToString();
        ReportAverage.Text = _report.CompletedCount == 0 ? "—" : $"{_report.AveragePercent:0.#}%";
        ReportBest.Text = _report.CompletedCount == 0 ? "—" : $"{_report.BestPercent:0.#}%";

        var dimensions = _report.Dimensions ?? new DimensionScores();
        var rows = new List<DimensionRow>
        {
            new("听力", dimensions.Listening),
            new("准确度", dimensions.Accuracy),
            new("流利度", dimensions.Fluency),
            new("完整度", dimensions.Completeness),
            new("发音", dimensions.Pronunciation)
        };
        ReportRadar.SetData(rows.Select(row => row.Label).ToList(), rows.Select(row => row.Value).ToList());
        ReportDimensions.ItemsSource = rows;

        var submissions = _report.Submissions ?? new List<SubmissionResultDto>();
        ReportHistory.ItemsSource = submissions;
        ReportEmpty.Visibility = submissions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var trend = submissions
            .OrderBy(item => item.SubmittedAt)
            .TakeLast(12)
            .ToList();
        ReportTrend.SetData(
            trend.Select(item => item.SubmittedAt.ToLocalTime().ToString("M/d")).ToList(),
            trend.Select(item => item.Percent).ToList());
        TrendHint.Visibility = trend.Count < 2 ? Visibility.Visible : Visibility.Collapsed;

        ReportHint.Text = submissions.Count == 0
            ? "完成作业后，这里会显示你的能力分析。"
            : dimensions.Listening < 60
                ? "听力维度还有提升空间，做选择题前可以先多听两遍材料。"
                : dimensions.Fluency < 60
                    ? "流利度可以通过每天朗读短文来提升，注意语速和停顿。"
                    : dimensions.Pronunciation < 60
                        ? "发音维度可以多跟读示范音频，关注关键词的重音。"
                        : "整体表现不错，继续保持每天开口练习的习惯。";
    }

    private async void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || sender is not RadioButton radio || radio.Tag is not string page)
        {
            return;
        }

        await ShowPageAsync(page);
    }

    private async Task ShowPageAsync(string page)
    {
        _currentPage = page;
        HomeworkPage.Visibility = page == "homework" ? Visibility.Visible : Visibility.Collapsed;
        PracticePage.Visibility = page == "practice" ? Visibility.Visible : Visibility.Collapsed;
        MistakesPage.Visibility = page == "mistakes" ? Visibility.Visible : Visibility.Collapsed;
        ReportPage.Visibility = page == "report" ? Visibility.Visible : Visibility.Collapsed;
        ClassesPage.Visibility = page == "classes" ? Visibility.Visible : Visibility.Collapsed;

        switch (page)
        {
            case "practice":
                PageTitle.Text = "专项练习";
                PageSubtitle.Text = "整套模拟、课文同步或按题型突破，练习成绩同样计入学习报告。";
                await LoadPracticeAsync();
                break;
            case "mistakes":
                PageTitle.Text = "错题本";
                PageSubtitle.Text = "把失分题目集中起来，考前复习更有针对性。";
                await LoadMistakesAsync();
                break;
            case "report":
                PageTitle.Text = "学习报告";
                PageSubtitle.Text = "查看听说能力变化和每一次提交的详细反馈。";
                break;
            case "classes":
                PageTitle.Text = "我的班级";
                PageSubtitle.Text = "管理已加入的班级，或使用邀请码加入新班级。";
                break;
            default:
                PageTitle.Text = "我的作业";
                PageSubtitle.Text = "查看待完成作业和历史成绩。";
                break;
        }
    }

    private async Task LoadPracticeAsync(bool force = false)
    {
        if (_practiceCatalog != null && !force)
        {
            return;
        }

        SetBusy(true, "正在准备练习...");
        try
        {
            _practiceCatalog = await AppServices.Api.GetPracticeCatalogAsync();
            var papers = _practiceCatalog.Papers.Where(paper => paper.PaperTheme != "课文同步").ToList();
            var syncPapers = _practiceCatalog.Papers.Where(paper => paper.PaperTheme == "课文同步").ToList();
            PracticePaperList.ItemsSource = papers;
            SyncPaperList.ItemsSource = syncPapers;
            PracticeTypeList.ItemsSource = _practiceCatalog.Types;
            SyncEmpty.Visibility = syncPapers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            PracticeEmpty.Visibility = papers.Count == 0 && syncPapers.Count == 0 && _practiceCatalog.Types.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            SetServerState(true, "服务器已连接");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "练习加载失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private async Task LoadMistakesAsync()
    {
        SetBusy(true, "正在整理错题...");
        try
        {
            _mistakes = (await AppServices.Api.GetMistakesAsync()).Items;
            ApplyMistakeFilter();
            SetServerState(true, "服务器已连接");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "错题本加载失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void ApplyMistakeFilter()
    {
        var list = string.IsNullOrEmpty(_mistakeType)
            ? _mistakes
            : _mistakes.Where(item => QuestionTypes.Category(item.Type) == _mistakeType).ToList();

        MistakeList.ItemsSource = list;
        MistakeCountText.Text = $"共 {list.Count} 道错题";
        MistakeEmpty.Text = _mistakes.Count == 0
            ? "暂时没有错题。完成作业或专项练习后，失分题目会自动出现在这里。"
            : "这个题型暂时没有错题，换个筛选看看。";
        MistakeEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MistakeFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string type })
        {
            _mistakeType = type;
        }

        if (IsLoaded)
        {
            ApplyMistakeFilter();
        }
    }

    private async void StartPaperPractice_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is PracticePaperDto paper)
        {
            await StartPracticeAsync(new StartPracticeRequest { PaperId = paper.PaperId });
        }
    }

    private async void StartTypePractice_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is PracticeTypeDto type)
        {
            await StartPracticeAsync(new StartPracticeRequest { Type = type.Type });
        }
    }

    private async Task StartPracticeAsync(StartPracticeRequest request)
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true, "正在准备练习...");
        try
        {
            var session = await AppServices.Api.StartPracticeAsync(request);
            SetBusy(false, null);

            var window = new AnswerWindow(session) { Owner = this };
            if (window.ShowDialog() == true && window.Result != null)
            {
                new ResultWindow(window.Result) { Owner = this }.ShowDialog();
                await LoadAllAsync();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "练习加载失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await LoadAllAsync();
        if (_currentPage == "practice")
        {
            await LoadPracticeAsync(true);
        }
        else if (_currentPage == "mistakes")
        {
            await LoadMistakesAsync();
        }

        ShowToast("已刷新");
    }

    private async void OpenHomework_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || (sender as Button)?.DataContext is not HomeworkSummaryDto homework)
        {
            return;
        }

        if (homework.Submitted)
        {
            await ShowHomeworkResultAsync(homework);
            return;
        }

        if (homework.Status == "overdue")
        {
            var result = MessageBox.Show(this,
                "这份作业已经过了截止时间，现在提交会被标记为迟交。仍然继续吗？",
                "补交作业", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (result != MessageBoxResult.Yes)
            {
                return;
            }
        }

        SetBusy(true, "正在获取试卷信息...");
        try
        {
            // 先拿“试卷编号 + 大小 + 校验和”，题目内容不在接口里。
            var detail = await AppServices.Api.GetHomeworkDetailAsync(homework.Id);
            if (detail.MySubmission != null)
            {
                SetBusy(false, null);
                new ResultWindow(detail.MySubmission) { Owner = this }.ShowDialog();
                return;
            }

            if (string.IsNullOrWhiteSpace(detail.PaperId))
            {
                throw new InvalidOperationException("这份作业没有关联试卷，请联系老师重新布置。");
            }

            var info = new PaperPackageInfoDto
            {
                Id = detail.PaperId,
                Code = detail.PaperCode,
                Title = homework.Title,
                Size = detail.PackageSize,
                Sha256 = detail.PackageSha256
            };

            var progress = new Progress<double>(value =>
                SetBusy(true, $"正在下载试卷 {value:P0}"));
            var paper = await PaperLibrary.EnsureAsync(info, progress);
            SetBusy(false, null);

            var window = new AnswerWindow(homework, paper, detail.QuestionIds) { Owner = this };
            if (window.ShowDialog() == true && window.Result != null)
            {
                await LoadAllAsync();
                new ResultWindow(window.Result) { Owner = this }.ShowDialog();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "打开试卷失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private async Task ShowHomeworkResultAsync(HomeworkSummaryDto homework)
    {
        SetBusy(true, "正在加载成绩...");
        try
        {
            var detail = await AppServices.Api.GetHomeworkDetailAsync(homework.Id);
            if (detail.MySubmission == null)
            {
                MessageBox.Show(this, "没有找到这份作业的提交记录。", "查看成绩",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            new ResultWindow(detail.MySubmission) { Owner = this }.ShowDialog();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "加载成绩失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void ViewReportItem_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is SubmissionResultDto submission)
        {
            new ResultWindow(submission) { Owner = this }.ShowDialog();
        }
    }

    private async void JoinClass_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new JoinClassDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await LoadAllAsync();
            ShowToast("已加入班级");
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

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "确定要退出登录吗？", "声动 · 学生端",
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
}
