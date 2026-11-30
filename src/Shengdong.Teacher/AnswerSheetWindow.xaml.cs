using System.Windows;
using Shengdong.Client;
using Shengdong.Client.Ui;
using Shengdong.Shared;

namespace Shengdong.Teacher;

public partial class AnswerSheetWindow : Window
{
    private readonly int _submissionId;
    private readonly string _studentName;

    public AnswerSheetWindow(int submissionId, string studentName)
    {
        _submissionId = submissionId;
        _studentName = studentName;
        InitializeComponent();
        HeaderText.Text = $"{studentName} 的答卷";
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        await LoadAsync();
    }

    private async Task LoadAsync()
    {
        StatePanel.Visibility = Visibility.Visible;
        LoadingBar.Visibility = Visibility.Visible;
        StateText.Text = "正在加载答卷...";
        try
        {
            var result = await AppServices.Api.GetSubmissionAsync(_submissionId);
            Result.LoadResult(result);
            HeaderSubtitle.Text = $"{result.ClassName} · {result.HomeworkTitle} · {UiText.FormatDateTime(result.SubmittedAt)}";
            Result.Visibility = Visibility.Visible;
            StatePanel.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            LoadingBar.Visibility = Visibility.Collapsed;
            StateText.Text = $"加载失败：{ex.Message}";
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await LoadAsync();
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
