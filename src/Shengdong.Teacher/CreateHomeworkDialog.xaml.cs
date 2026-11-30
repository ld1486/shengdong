using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Shengdong.Client;
using Shengdong.Client.Ui;
using Shengdong.Shared;

namespace Shengdong.Teacher;

public partial class CreateHomeworkDialog : Window
{
    private readonly IReadOnlyList<ClassDto> _classes;
    private readonly int? _preselectedClassId;
    private List<QuestionSelection> _selections = new();
    private bool _busy;
    private bool _suppressFilters;

    public CreateHomeworkDialog(IReadOnlyList<ClassDto> classes, int? preselectedClassId)
    {
        _classes = classes;
        _preselectedClassId = preselectedClassId;
        InitializeComponent();

        ClassBox.DisplayMemberPath = "Name";
        ClassBox.ItemsSource = _classes;
        ClassBox.SelectedItem = _classes.FirstOrDefault(item => item.Id == preselectedClassId) ?? _classes.FirstOrDefault();
        DueDate.SelectedDate = DateTime.Today.AddDays(7);
        DueTimeBox.Text = "20:00";
        TitleBox.Text = "英语听说作业";
        UpdateDeadlineHint();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await LoadQuestionsAsync();
        TitleBox.Focus();
    }

    private async Task LoadQuestionsAsync()
    {
        SetBusy(true, "正在加载题库...");
        try
        {
            var questions = await AppServices.Api.GetQuestionBankAsync();
            _selections = questions
                .Select(question => new QuestionSelection { Question = question })
                .ToList();
            BuildFilters();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "加载题库失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void BuildFilters()
    {
        _suppressFilters = true;
        try
        {
            var papers = new List<FilterItem> { new("", "全部试卷") };
            papers.AddRange(_selections
                .Select(item => item.Question)
                .GroupBy(question => question.PaperId)
                .Select(group => new FilterItem(
                    group.Key,
                    $"{group.First().PaperCode} · {group.First().PaperTitle}")));
            PaperFilter.DisplayMemberPath = "Label";
            PaperFilter.ItemsSource = papers;
            PaperFilter.SelectedIndex = 0;

            var types = new List<FilterItem>
            {
                new("", "全部题型"),
                new("choice", "听后选择"),
                new("short", "听后回答"),
                new("read", "朗读短文"),
                new("situational", "情景问答"),
                new("topic", "话题表达")
            };
            TypeFilter.DisplayMemberPath = "Label";
            TypeFilter.ItemsSource = types;
            TypeFilter.SelectedIndex = 0;
        }
        finally
        {
            _suppressFilters = false;
        }
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressFilters)
        {
            ApplyFilter();
        }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_suppressFilters && _selections.Count > 0)
        {
            ApplyFilter();
        }
    }

    private void ApplyFilter()
    {
        var paper = (PaperFilter.SelectedItem as FilterItem)?.Value ?? "";
        var type = (TypeFilter.SelectedItem as FilterItem)?.Value ?? "";
        var search = SearchBox.Text.Trim();

        var query = _selections.AsEnumerable();
        if (paper.Length > 0)
        {
            query = query.Where(item => item.Question.PaperId == paper);
        }

        if (type.Length > 0)
        {
            query = query.Where(item => item.Question.Type == type);
        }

        if (search.Length > 0)
        {
            query = query.Where(item =>
                item.Question.DisplayTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Question.QuestionZh.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Question.SectionTitle.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                item.Question.Keywords.Any(keyword => keyword.Contains(search, StringComparison.OrdinalIgnoreCase)));
        }

        var list = query.ToList();
        QuestionList.ItemsSource = list;
        AvailableText.Text = $"共 {list.Count} 道题可选";
    }

    private void QuestionCheck_Changed(object sender, RoutedEventArgs e)
    {
        if ((sender as CheckBox)?.DataContext is QuestionSelection selection)
        {
            selection.IsSelected = (sender as CheckBox)?.IsChecked == true;
            UpdateSummary();
        }
    }

    private void UpdateSummary()
    {
        var selected = _selections.Where(item => item.IsSelected).ToList();
        SelectedList.ItemsSource = selected;
        SelectedCountText.Text = $"{selected.Count} 题";
        SelectedPointsText.Text = $"/ {selected.Sum(item => item.Question.Points):0.#} 分";
        SelectedEmpty.Visibility = selected.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        AssignButton.IsEnabled = selected.Count > 0;
        UpdateDeadlineHint();
    }

    private void UpdateDeadlineHint()
    {
        if (DeadlineHint == null || DueDate == null)
        {
            return;
        }

        DeadlineHint.Text = DueDate.SelectedDate.HasValue
            ? $"截止：{DueDate.SelectedDate.Value:M月d日} {DueTimeBox.Text}"
            : "请选择截止日期和时间。";
    }

    private void Deadline_Changed(object sender, SelectionChangedEventArgs e)
    {
        UpdateDeadlineHint();
    }

    private void Deadline_TextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateDeadlineHint();
    }

    private async void Assign_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            return;
        }

        HideError();
        if (ClassBox.SelectedItem is not ClassDto classroom)
        {
            ShowError("请选择要布置的班级。");
            return;
        }

        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            ShowError("请输入作业标题。");
            TitleBox.Focus();
            return;
        }

        if (title.Length > 80)
        {
            ShowError("作业标题不能超过 80 个字符。");
            return;
        }

        if (!DueDate.SelectedDate.HasValue)
        {
            ShowError("请选择截止日期。");
            return;
        }

        if (!TimeSpan.TryParse(DueTimeBox.Text.Trim(), CultureInfo.InvariantCulture, out var time) ||
            time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
        {
            ShowError("截止时间格式不正确，请使用 20:00 这样的格式。");
            DueTimeBox.Focus();
            return;
        }

        var dueLocal = DateTime.SpecifyKind(DueDate.SelectedDate.Value.Date + time, DateTimeKind.Local);
        var dueUtc = dueLocal.ToUniversalTime();
        if (dueUtc <= DateTime.UtcNow)
        {
            ShowError("截止时间必须晚于当前时间。");
            return;
        }

        var questionIds = _selections.Where(item => item.IsSelected).Select(item => item.Question.Id).ToList();
        if (questionIds.Count == 0)
        {
            ShowError("请至少选择一道题。");
            return;
        }

        SetBusy(true, "正在布置作业...");
        try
        {
            await AppServices.Api.CreateHomeworkAsync(new CreateHomeworkRequest
            {
                ClassId = classroom.Id,
                Title = title,
                DueAt = dueUtc,
                QuestionIds = questionIds
            });
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }

    private void SetBusy(bool busy, string? message = null)
    {
        _busy = busy;
        BusyOverlay.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (message != null)
        {
            BusyText.Text = message;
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
        if (e.Key == Key.Escape && !_busy)
        {
            DialogResult = false;
        }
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

    private sealed class QuestionSelection : ObservableObject
    {
        private bool _isSelected;

        public QuestionBankItemDto Question { get; set; } = new();

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}
