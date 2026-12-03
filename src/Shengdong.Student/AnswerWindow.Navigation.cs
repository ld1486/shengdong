using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Shengdong.Student;

/// <summary>答题窗口的题号导航：分节侧栏、题号条与上一步 / 下一步跳转。</summary>
public partial class AnswerWindow
{
    private void BuildSectionRail()
    {
        SectionRail.Children.Clear();
        _sectionButtons.Clear();

        foreach (var group in _states.GroupBy(state => state.Question.SectionId))
        {
            var first = group.First().Question;
            var index = _states.IndexOf(group.First());
            var button = new Button
            {
                Content = string.IsNullOrWhiteSpace(first.SectionTitle) ? first.Type : first.SectionTitle,
                Tag = index,
                Style = (Style)FindResource("SectionNavItem")
            };
            button.Click += (_, _) =>
            {
                if (button.Tag is int target)
                {
                    GoTo(target);
                }
            };
            _sectionButtons.Add(button);
            SectionRail.Children.Add(button);
        }

        UpdateSectionRail();
    }

    private void UpdateSectionRail()
    {
        var current = Current?.Question.SectionId;
        foreach (var button in _sectionButtons)
        {
            if (button.Tag is not int index || index < 0 || index >= _states.Count)
            {
                continue;
            }

            var active = string.Equals(_states[index].Question.SectionId, current, StringComparison.Ordinal);
            button.Background = active
                ? (Brush)FindResource("BrandSoftBrush")
                : Brushes.Transparent;
            button.Foreground = active
                ? (Brush)FindResource("BrandDarkBrush")
                : (Brush)FindResource("MutedBrush");
            button.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_index < _states.Count - 1)
        {
            GoTo(_index + 1);
        }
    }

    /// <summary>
    /// 题号导航条只在作业加载时创建一次。之后切题、输入文本都只更新颜色，
    /// 避免每敲一个字就重建几十个控件造成输入卡顿。
    /// </summary>
    private void BuildQuestionMap()
    {
        QuestionMap.Children.Clear();
        _questionChips.Clear();
        _questionChipLabels.Clear();

        for (var i = 0; i < _states.Count; i++)
        {
            var label = new TextBlock
            {
                Text = (i + 1).ToString(),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var chip = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(0, 0, 6, 0),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = $"第 {i + 1} 题 · {TypeLabel(_states[i].Question.Type)}",
                Tag = i,
                Child = label
            };
            chip.MouseLeftButtonUp += QuestionChip_Click;
            QuestionMap.Children.Add(chip);
            _questionChips.Add(chip);
            _questionChipLabels.Add(label);
        }

        UpdateQuestionMap();
    }

    private void UpdateQuestionMap()
    {
        if (_questionChips.Count != _states.Count)
        {
            return;
        }

        var brand = (Brush)FindResource("BrandBrush");
        var mintSoft = (Brush)FindResource("MintSoftBrush");
        var surfaceSoft = (Brush)FindResource("SurfaceSoftBrush");
        var line = (Brush)FindResource("LineBrush");
        var green = (Brush)FindResource("GreenBrush");
        var muted = (Brush)FindResource("MutedBrush");

        for (var i = 0; i < _states.Count; i++)
        {
            var isCurrent = i == _index;
            var isAnswered = _states[i].HasContent;
            var chip = _questionChips[i];
            chip.Background = isCurrent ? brand : isAnswered ? mintSoft : surfaceSoft;
            chip.BorderBrush = isCurrent ? brand : line;
            _questionChipLabels[i].Foreground = isCurrent ? Brushes.White : isAnswered ? green : muted;
        }
    }

    private void QuestionChip_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border { Tag: int index })
        {
            GoTo(index);
        }
    }

    private void Previous_Click(object sender, RoutedEventArgs e)
    {
        GoTo(_index - 1);
    }

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        GoTo(_index + 1);
    }

    private void GoTo(int index)
    {
        if (index < 0 || index >= _states.Count || index == _index)
        {
            return;
        }

        if (_recorder.IsRecording)
        {
            MessageBox.Show(this, "正在录音，请先停止录音再切换题目。", "声动 · 学生端",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_recognizing)
        {
            MessageBox.Show(this, "正在识别语音，请稍候。", "声动 · 学生端",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SaveDraft();
        LoadQuestion(index);
    }
}
