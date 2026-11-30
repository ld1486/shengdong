using System.Windows;
using System.Windows.Controls;
using Shengdong.Shared;

namespace Shengdong.Client.Ui;

public partial class ResultView : UserControl
{
    public ResultView()
    {
        InitializeComponent();
    }

    public void LoadResult(SubmissionResultDto result)
    {
        DataContext = result;
        ScoreText.Text = result.TotalScore.ToString("0.#");
        ScoreMaxText.Text = $"/ {result.MaxScore:0.#} 分";
        var percent = result.MaxScore <= 0 ? 0 : result.TotalScore / result.MaxScore * 100;
        PercentText.Text = $"得分率 {percent:0.#}%";
        TitleText.Text = result.HomeworkTitle;
        SubtitleText.Text = $"{result.ClassName} · {result.StudentName}";
        SubmittedText.Text = UiText.FormatDateTime(result.SubmittedAt);
        LateBadge.Visibility = result.Late ? Visibility.Visible : Visibility.Collapsed;

        var dimensions = result.Dimensions ?? new DimensionScores();
        var rows = new List<DimensionRow>
        {
            new("听力", dimensions.Listening),
            new("准确度", dimensions.Accuracy),
            new("流利度", dimensions.Fluency),
            new("完整度", dimensions.Completeness),
            new("发音", dimensions.Pronunciation)
        };
        Radar.SetData(rows.Select(row => row.Label).ToList(), rows.Select(row => row.Value).ToList());
        DimensionList.ItemsSource = rows;
        ItemsList.ItemsSource = result.Items;
    }
}

public sealed class DimensionRow
{
    public DimensionRow(string label, double value)
    {
        Label = label;
        Value = Math.Clamp(value, 0, 100);
    }

    public string Label { get; }
    public double Value { get; }
    public string ValueText => $"{Value:0}";
}
