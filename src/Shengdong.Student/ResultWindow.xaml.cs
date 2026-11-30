using System.Windows;
using Shengdong.Shared;

namespace Shengdong.Student;

public partial class ResultWindow : Window
{
    public ResultWindow(SubmissionResultDto result)
    {
        InitializeComponent();
        Result.LoadResult(result);
        HeaderSubtitle.Text = $"{result.ClassName} · {result.HomeworkTitle}";
        Title = $"{result.HomeworkTitle} · 成绩报告";
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
