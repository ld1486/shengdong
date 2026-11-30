using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Shengdong.Client;
using Shengdong.Client.Ui;
using Shengdong.Shared;

namespace Shengdong.Teacher;

public partial class HomeworkSubmissionsWindow : Window
{
    private readonly HomeworkSummaryDto _homework;
    private List<SubmissionListItemDto> _items = new();

    public HomeworkSubmissionsWindow(HomeworkSummaryDto homework)
    {
        _homework = homework;
        InitializeComponent();
        TitleText.Text = homework.Title;
        ClassText.Text = homework.ClassName;
        DueText.Text = $"截止 {UiText.FormatDateTime(homework.DueAt)}";
        MaxScoreText.Text = homework.TotalPoints.ToString("0.#");
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        try
        {
            _items = await AppServices.Api.GetHomeworkSubmissionsAsync(_homework.Id);
            SubmissionsGrid.ItemsSource = _items;
            var submitted = _items.Where(item => item.Submitted).ToList();
            SubmittedText.Text = $"{submitted.Count} / {_items.Count}";
            AverageText.Text = submitted.Count == 0
                ? "—"
                : $"{submitted.Average(item => item.Score ?? 0):0.#}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "加载提交情况失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    private void SubmissionsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        OpenSelected();
    }

    private void ViewAnswer_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is SubmissionListItemDto item)
        {
            OpenAnswer(item);
        }
    }

    private void OpenSelected()
    {
        if (SubmissionsGrid.SelectedItem is SubmissionListItemDto item)
        {
            OpenAnswer(item);
        }
    }

    private void OpenAnswer(SubmissionListItemDto item)
    {
        if (!item.Submitted || item.SubmissionId is null)
        {
            MessageBox.Show(this, $"{item.StudentName} 还没有提交这份作业。", "答卷详情",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        new AnswerSheetWindow(item.SubmissionId.Value, item.StudentName) { Owner = this }.ShowDialog();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
