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

    private void BuildClassFilter()
    {
        var selectedId = (HomeworkClassFilter.SelectedItem as ClassDto)?.Id ?? 0;
        var items = new List<ClassDto> { new() { Id = 0, Name = "全部班级" } };
        items.AddRange(_classes);
        _suppressFilter = true;
        HomeworkClassFilter.DisplayMemberPath = "Name";
        HomeworkClassFilter.ItemsSource = items;
        var index = items.FindIndex(item => item.Id == selectedId);
        HomeworkClassFilter.SelectedIndex = index >= 0 ? index : 0;
        _suppressFilter = false;
    }

    private void RenderDashboard()
    {
        StatClasses.Text = _classes.Count.ToString();
        StatStudents.Text = _classes.Sum(item => item.StudentCount).ToString();
        StatHomework.Text = _homework.Count.ToString();
        StatSubmissions.Text = _homework.Sum(item => item.SubmissionCount).ToString();

        var recent = _homework.Take(5).ToList();
        RecentHomeworkList.ItemsSource = recent;
        RecentHomeworkEmpty.Visibility = recent.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var classes = _classes.Take(5).ToList();
        DashboardClassList.ItemsSource = classes;
        DashboardClassEmpty.Visibility = classes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderClasses()
    {
        ClassList.ItemsSource = _classes;
        ClassEmpty.Visibility = _classes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderHomework()
    {
        var selected = HomeworkClassFilter.SelectedItem as ClassDto;
        var list = _homework
            .Where(item => selected == null || selected.Id == 0 || item.ClassId == selected.Id)
            .ToList();
        HomeworkList.ItemsSource = list;
        HomeworkEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildAnalysisFilter()
    {
        var selectedId = (AnalysisHomeworkFilter.SelectedItem as HomeworkSummaryDto)?.Id ?? 0;
        _suppressAnalysisFilter = true;
        try
        {
            AnalysisHomeworkFilter.ItemsSource = _homework;
            var index = _homework.FindIndex(item => item.Id == selectedId);
            AnalysisHomeworkFilter.SelectedIndex = index >= 0 ? index : (_homework.Count > 0 ? 0 : -1);
        }
        finally
        {
            _suppressAnalysisFilter = false;
        }
    }

    private async void AnalysisHomeworkFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressAnalysisFilter || !IsLoaded)
        {
            return;
        }

        await LoadAnalysisAsync();
    }

    private async void RefreshAnalysis_Click(object sender, RoutedEventArgs e)
    {
        await LoadAnalysisAsync();
        ShowToast("学情已刷新");
    }

    private async Task LoadAnalysisAsync()
    {
        if (_analysisLoading)
        {
            return;
        }

        if (AnalysisHomeworkFilter.SelectedItem is not HomeworkSummaryDto homework)
        {
            ClearAnalysis(_homework.Count == 0
                ? "还没有布置作业，先创建作业后再查看学情。"
                : "请选择一份作业查看学情。");
            return;
        }

        _analysisLoading = true;
        SetBusy(true, "正在分析学情...");
        try
        {
            var analysis = await AppServices.Api.GetHomeworkAnalysisAsync(homework.Id);
            RenderAnalysis(analysis);
            SetServerState(true, "服务器已连接");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "学情分析加载失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _analysisLoading = false;
            SetBusy(false, null);
        }
    }

    private void RenderAnalysis(HomeworkAnalysisDto analysis)
    {
        var hasSubmissions = analysis.SubmissionCount > 0;
        AnalysisSubmitRate.Text = $"{analysis.SubmitRate:0.#}%";
        AnalysisSubmitDetail.Text = $"{analysis.SubmissionCount}/{analysis.StudentCount} 人已提交";
        AnalysisAverage.Text = hasSubmissions ? $"{analysis.AveragePercent:0.#}%" : "—";
        AnalysisHighest.Text = hasSubmissions ? $"{analysis.HighestPercent:0.#}%" : "—";
        AnalysisLowest.Text = hasSubmissions ? $"{analysis.LowestPercent:0.#}%" : "—";

        AnalysisQuestionGrid.ItemsSource = analysis.Questions
            .OrderBy(question => question.AveragePercent)
            .ToList();
        AnalysisDistribution.ItemsSource = analysis.Distribution;
        AnalysisEmpty.Text = "这份作业还没有学生提交，暂时没有学情数据。";
        AnalysisEmpty.Visibility = hasSubmissions ? Visibility.Collapsed : Visibility.Visible;

        var weak = analysis.Questions
            .Where(question => question.AnsweredCount > 0)
            .OrderBy(question => question.AveragePercent)
            .FirstOrDefault();

        AnalysisTip.Text = !hasSubmissions
            ? "这份作业还没有学生提交，交上来后会自动生成分析。"
            : weak == null
                ? "暂无题目数据。"
                : $"第 {weak.Number} 题（{weak.TypeLabel}）平均得分率 {weak.AveragePercent:0.#}%，建议课堂重点讲评。";
    }

    private void ClearAnalysis(string message)
    {
        AnalysisSubmitRate.Text = "—";
        AnalysisSubmitDetail.Text = "";
        AnalysisAverage.Text = "—";
        AnalysisHighest.Text = "—";
        AnalysisLowest.Text = "—";
        AnalysisQuestionGrid.ItemsSource = null;
        AnalysisDistribution.ItemsSource = null;
        AnalysisEmpty.Visibility = Visibility.Visible;
        AnalysisEmpty.Text = message;
        AnalysisTip.Text = message;
    }

    private async void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressNav || !IsLoaded || sender is not RadioButton radio || radio.Tag is not string page)
        {
            return;
        }

        await ShowPageAsync(page);
    }

    private async Task ShowPageAsync(string page)
    {
        _currentPage = page;
        DashboardPage.Visibility = page == "dashboard" ? Visibility.Visible : Visibility.Collapsed;
        ClassesPage.Visibility = page == "classes" ? Visibility.Visible : Visibility.Collapsed;
        HomeworkPage.Visibility = page == "homework" ? Visibility.Visible : Visibility.Collapsed;
        AnalysisPage.Visibility = page == "analysis" ? Visibility.Visible : Visibility.Collapsed;
        BankPage.Visibility = page == "bank" ? Visibility.Visible : Visibility.Collapsed;

        switch (page)
        {
            case "classes":
                PageTitle.Text = "班级管理";
                PageSubtitle.Text = "创建班级后，把邀请码发给学生，学生即可在客户端加入。";
                break;
            case "homework":
                PageTitle.Text = "作业管理";
                PageSubtitle.Text = "查看每份作业的提交进度、学生得分和答卷详情。";
                break;
            case "analysis":
                PageTitle.Text = "学情分析";
                PageSubtitle.Text = "按题目看掌握情况，快速找到需要讲评的薄弱点。";
                BuildAnalysisFilter();
                await LoadAnalysisAsync();
                break;
            case "bank":
                PageTitle.Text = "题库";
                PageSubtitle.Text = "浏览内置模拟卷、新题型与课文同步题库，也可以导入新的题库 JSON。";
                await LoadBankAsync(false);
                break;
            default:
                PageTitle.Text = "工作台";
                PageSubtitle.Text = "查看班级、作业和提交概况。";
                break;
        }
    }

    private async Task NavigateAsync(string page)
    {
        _suppressNav = true;
        DashboardNav.IsChecked = page == "dashboard";
        ClassesNav.IsChecked = page == "classes";
        HomeworkNav.IsChecked = page == "homework";
        BankNav.IsChecked = page == "bank";
        _suppressNav = false;
        await ShowPageAsync(page);
    }

    private async void GoClasses_Click(object sender, RoutedEventArgs e)
    {
        await NavigateAsync("classes");
    }

    private async void GoHomework_Click(object sender, RoutedEventArgs e)
    {
        await NavigateAsync("homework");
    }

    private async void GoBank_Click(object sender, RoutedEventArgs e)
    {
        await NavigateAsync("bank");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_currentPage == "bank")
        {
            await LoadBankAsync(true);
        }
        else
        {
            await LoadCoreAsync();
            if (_currentPage == "analysis")
            {
                await LoadAnalysisAsync();
            }

            ShowToast("已刷新");
        }
    }

    private void HomeworkClassFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressFilter)
        {
            RenderHomework();
        }
    }

    private async void CreateClass_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new CreateClassDialog { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await LoadCoreAsync();
            ShowToast("班级已创建");
        }
    }

    private void ViewClassStudents_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not ClassDto classroom)
        {
            return;
        }

        new ClassStudentsWindow(classroom) { Owner = this }.ShowDialog();
    }

    private void CopyClassCode_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not ClassDto classroom)
        {
            return;
        }

        try
        {
            Clipboard.SetText(classroom.JoinCode);
            ShowToast($"邀请码 {classroom.JoinCode} 已复制");
        }
        catch
        {
            ShowToast($"邀请码：{classroom.JoinCode}");
        }
    }

    private async void CreateHomework_Click(object sender, RoutedEventArgs e)
    {
        await OpenHomeworkDialogAsync(null);
    }

    private async void AssignToClass_Click(object sender, RoutedEventArgs e)
    {
        var classId = (sender as Button)?.DataContext is ClassDto classroom ? classroom.Id : (int?)null;
        await OpenHomeworkDialogAsync(classId);
    }

    private async Task OpenHomeworkDialogAsync(int? classId)
    {
        if (_busy)
        {
            return;
        }

        if (_classes.Count == 0)
        {
            MessageBox.Show(this, "请先创建班级，再布置作业。", "声动 · 教师端", MessageBoxButton.OK, MessageBoxImage.Information);
            await NavigateAsync("classes");
            return;
        }

        var dialog = new CreateHomeworkDialog(_classes, classId) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            await LoadCoreAsync();
            ShowToast("作业已布置");
        }
    }

    private void ViewSubmissions_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not HomeworkSummaryDto homework)
        {
            return;
        }

        new HomeworkSubmissionsWindow(homework) { Owner = this }.ShowDialog();
    }

    private async Task LoadBankAsync(bool force)
    {
        _searchTimer.Stop();
        if (!force && _questions.Count > 0)
        {
            ApplyBankFilter();
            return;
        }

        SetBusy(true, "正在加载题库...");
        try
        {
            _questions = await AppServices.Api.GetQuestionBankAsync();
            BuildBankFilters();
            ApplyBankFilter();
            SetServerState(true, "服务器已连接");
        }
        catch (ApiException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized)
        {
            AppServices.SignOutLocal();
            OpenLoginWindow();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "题库加载失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private void BuildBankFilters()
    {
        _suppressBankFilter = true;
        try
        {
            var selectedPaper = (PaperFilter.SelectedItem as FilterItem)?.Value ?? "";
            var selectedType = (TypeFilter.SelectedItem as FilterItem)?.Value ?? "";

            var papers = new List<FilterItem> { new("", "全部试卷") };
            papers.AddRange(_questions
                .GroupBy(item => item.PaperId)
                .Select(group => new FilterItem(
                    group.Key,
                    $"{group.First().PaperCode} · {group.First().PaperTitle}")));
            PaperFilter.DisplayMemberPath = "Label";
            PaperFilter.ItemsSource = papers;
            PaperFilter.SelectedItem = papers.FirstOrDefault(item => item.Value == selectedPaper) ?? papers[0];

            var types = new List<FilterItem> { new("", "全部题型") };
            types.AddRange(_questions
                .GroupBy(question => question.Type)
                .Select(group => new FilterItem(group.Key, QuestionTypes.Label(group.Key))));
            TypeFilter.DisplayMemberPath = "Label";
            TypeFilter.ItemsSource = types;
            TypeFilter.SelectedItem = types.FirstOrDefault(item => item.Value == selectedType) ?? types[0];
        }
        finally
        {
            _suppressBankFilter = false;
        }
    }

    private void BankFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressBankFilter)
        {
            ApplyBankFilter();
        }
    }

    private void BankSearch_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressBankFilter || _questions.Count == 0)
        {
            return;
        }

        _searchTimer.Stop();
        _searchTimer.Start();
    }

    private void ApplyBankFilter()
    {
        if (_questions.Count == 0)
        {
            _filteredQuestions = new List<QuestionBankItemDto>();
            QuestionGrid.ItemsSource = _filteredQuestions;
            BankCountText.Text = "共 0 道题";
            ShowEmptyPreview("题库为空，请检查服务器是否已导入题目。");
            return;
        }

        var paper = (PaperFilter.SelectedItem as FilterItem)?.Value ?? "";
        var type = (TypeFilter.SelectedItem as FilterItem)?.Value ?? "";
        var search = BankSearchBox.Text.Trim();

        var query = _questions.AsEnumerable();
        if (paper.Length > 0)
        {
            query = query.Where(item => item.PaperId == paper);
        }

        if (type.Length > 0)
        {
            query = query.Where(item => item.Type == type);
        }

        if (search.Length > 0)
        {
            query = query.Where(item =>
                item.DisplayTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.QuestionZh.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.SectionTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.PaperTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Keywords.Any(keyword => keyword.Contains(search, StringComparison.OrdinalIgnoreCase)));
        }

        _filteredQuestions = query.ToList();
        QuestionGrid.ItemsSource = _filteredQuestions;
        BankCountText.Text = $"共 {_filteredQuestions.Count} 道题";

        if (_filteredQuestions.Count == 0)
        {
            ShowEmptyPreview("没有符合筛选条件的题目。");
            return;
        }

        QuestionGrid.SelectedIndex = 0;
        RenderPreview(_filteredQuestions[0]);
    }

    private void QuestionGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (QuestionGrid.SelectedItem is QuestionBankItemDto question)
        {
            RenderPreview(question);
        }
    }

    private void ShowEmptyPreview(string message)
    {
        PreviewPanel.Children.Clear();
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = message,
            Style = (Style)FindResource("MutedText"),
            TextWrapping = TextWrapping.Wrap
        });
    }

    private void RenderPreview(QuestionBankItemDto question)
    {
        PreviewPanel.Children.Clear();

        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(CreatePill(question.TypeLabel, "BrandSoftBrush", "BrandDarkBrush"));
        top.Children.Add(new TextBlock
        {
            Text = $"{question.Points:0.#} 分",
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        });
        PreviewPanel.Children.Add(top);

        AddPreviewText(question.PaperCode + " · " + question.PaperTitle, "MutedBrush");
        AddPreviewTitle(question.DisplayTitle);

        if (!string.IsNullOrWhiteSpace(question.ImageUrl))
        {
            PreviewPanel.Children.Add(new Image
            {
                Source = new System.Windows.Media.Imaging.BitmapImage(
                    new Uri(new Uri(AppServices.Api.BaseUrl.TrimEnd('/') + "/"), question.ImageUrl!.TrimStart('/'))),
                MaxHeight = 260,
                Stretch = System.Windows.Media.Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 10, 0, 0)
            });
        }
        AddPreviewText(question.SectionTitle, "MutedBrush", new Thickness(0, 4, 0, 0));

        if (!string.IsNullOrWhiteSpace(question.SectionInstruction))
        {
            AddPreviewText(question.SectionInstruction, "MutedBrush", new Thickness(0, 8, 0, 0));
        }

        if (!string.IsNullOrWhiteSpace(question.Question))
        {
            AddPreviewLabel("题目");
            AddPreviewText(question.Question, "InkBrush");
        }

        if (!string.IsNullOrWhiteSpace(question.QuestionZh))
        {
            AddPreviewText(question.QuestionZh, "MutedBrush", new Thickness(0, 5, 0, 0));
        }

        if (!string.IsNullOrWhiteSpace(question.Title))
        {
            AddPreviewLabel("标题");
            AddPreviewText(question.Title!, "InkBrush");
        }

        if (!string.IsNullOrWhiteSpace(question.Topic))
        {
            AddPreviewLabel("话题");
            AddPreviewText(question.Topic!, "InkBrush");
        }

        if (!string.IsNullOrWhiteSpace(question.TopicZh))
        {
            AddPreviewText(question.TopicZh!, "MutedBrush", new Thickness(0, 5, 0, 0));
        }

        if (!string.IsNullOrWhiteSpace(question.ScenarioEn) || !string.IsNullOrWhiteSpace(question.ScenarioZh))
        {
            AddPreviewLabel("情景");
            if (!string.IsNullOrWhiteSpace(question.ScenarioEn))
            {
                AddPreviewSoftBox(question.ScenarioEn!);
            }

            if (!string.IsNullOrWhiteSpace(question.ScenarioZh))
            {
                AddPreviewText(question.ScenarioZh!, "MutedBrush", new Thickness(0, 5, 0, 0));
            }
        }

        if (question.Options.Count > 0)
        {
            AddPreviewLabel("选项");
            var optionsPanel = new StackPanel();
            for (var i = 0; i < question.Options.Count; i++)
            {
                var correct = question.AnswerIndex == i;
                optionsPanel.Children.Add(new Border
                {
                    Background = (Brush)FindResource(correct ? "GreenSoftBrush" : "SurfaceSoftBrush"),
                    BorderBrush = (Brush)FindResource(correct ? "MintBrush" : "LineBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(12, 9, 12, 9),
                    Margin = new Thickness(0, 0, 0, 7),
                    Child = new TextBlock
                    {
                        Text = $"{(char)('A' + i)}. {question.Options[i]}" + (correct ? "    ✓ 正确答案" : ""),
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)FindResource(correct ? "GreenBrush" : "InkBrush")
                    }
                });
            }

            PreviewPanel.Children.Add(optionsPanel);
        }

        if (!string.IsNullOrWhiteSpace(question.Script))
        {
            AddPreviewLabel("听力材料");
            AddPreviewSoftBox(question.Script!);
        }

        if (!string.IsNullOrWhiteSpace(question.Passage))
        {
            AddPreviewLabel("朗读原文");
            AddPreviewSoftBox(question.Passage!);
        }

        if (question.Prompts.Count > 0)
        {
            AddPreviewLabel("表达提示");
            foreach (var prompt in question.Prompts)
            {
                AddPreviewText("• " + prompt, "InkBrush", new Thickness(0, 2, 0, 0));
            }
        }

        if (!string.IsNullOrWhiteSpace(question.SampleAnswer))
        {
            AddPreviewLabel("参考答案");
            AddPreviewText(question.SampleAnswer!, "GreenBrush");
        }

        if (question.Keywords.Count > 0)
        {
            AddPreviewLabel("关键词");
            PreviewPanel.Children.Add(CreatePillPanel(question.Keywords));
        }

        if (!string.IsNullOrWhiteSpace(question.Tips))
        {
            AddPreviewLabel("教学提示");
            AddPreviewText(question.Tips!, "MutedBrush");
        }

        if (!string.IsNullOrWhiteSpace(question.Explanation))
        {
            AddPreviewLabel("解析");
            AddPreviewText(question.Explanation!, "MutedBrush");
        }

        AddPreviewText($"题目 ID：{question.Id}", "MutedBrush", new Thickness(0, 16, 0, 0));
    }

    private void AddPreviewTitle(string text)
    {
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 21,
            FontWeight = FontWeights.Bold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        });
    }

    private void AddPreviewLabel(string text)
    {
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("MutedBrush"),
            Margin = new Thickness(0, 15, 0, 5)
        });
    }

    private void AddPreviewText(string text, string brushKey, Thickness? margin = null)
    {
        // 只接受画刷资源。历史上这里误传过文字样式名（MutedText / SmallMutedText），
        // 强转 Style -> Brush 会让整页预览在选中题目时抛异常，进而被上层误报成"题库加载失败"。
        // 做一次类型兜底：不是画刷就退回次要文字色，任何情况下都不让预览崩掉。
        var foreground = TryFindResource(brushKey) as Brush ?? (Brush)FindResource("MutedBrush");
        PreviewPanel.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            Foreground = foreground,
            Margin = margin ?? new Thickness(0, 2, 0, 0)
        });
    }

    private void AddPreviewSoftBox(string text)
    {
        PreviewPanel.Children.Add(new Border
        {
            Background = (Brush)FindResource("SurfaceSoftBrush"),
            BorderBrush = (Brush)FindResource("LineBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 2, 0, 0),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)FindResource("InkBrush"),
                LineHeight = 21
            }
        });
    }

    private Border CreatePill(string text, string backgroundKey, string foregroundKey)
    {
        return new Border
        {
            Background = (Brush)FindResource(backgroundKey),
            CornerRadius = new CornerRadius(999),
            Padding = new Thickness(10, 4, 10, 4),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource(foregroundKey)
            }
        };
    }

    private WrapPanel CreatePillPanel(IEnumerable<string> values)
    {
        var panel = new WrapPanel();
        foreach (var value in values)
        {
            var pill = CreatePill(value, "LavSoftBrush", "LavBrush");
            pill.Margin = new Thickness(0, 0, 7, 7);
            panel.Children.Add(pill);
        }

        return panel;
    }

    private async void ImportQuestions_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "选择题库 JSON 文件",
            Filter = "JSON 题库 (*.json)|*.json|所有文件 (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(dialog.FileName);
            var papers = JsonSerializer.Deserialize<List<PaperSeed>>(json, ApiClient.JsonOptions);
            if (papers == null || papers.Count == 0)
            {
                MessageBox.Show(this, "题库文件为空或格式不正确。", "导入题库", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true, "正在导入题库...");
            var result = await AppServices.Api.ImportQuestionsAsync(papers);
            ShowToast(result.Message);
            await LoadBankAsync(true);
        }
        catch (JsonException)
        {
            MessageBox.Show(this, "题库 JSON 格式不正确，需要与服务器 Data/papers.json 相同的结构。",
                "导入题库", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (ApiException ex)
        {
            MessageBox.Show(this, ex.Message, "导入题库", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "导入题库", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private async void RefreshBank_Click(object sender, RoutedEventArgs e)
    {
        await LoadBankAsync(true);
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
