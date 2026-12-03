using System.Windows;
using System.Windows.Controls;
using Shengdong.Client;
using Shengdong.Shared;

namespace Shengdong.Teacher;

/// <summary>教师端主窗口的学情分析：作业筛选、加载与逐题 / 分布渲染。</summary>
public partial class MainWindow
{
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
}
