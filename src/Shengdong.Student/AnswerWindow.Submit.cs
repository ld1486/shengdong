using System.ComponentModel;
using System.IO;
using System.Windows;
using Shengdong.Client;
using Shengdong.Shared;

namespace Shengdong.Student;

/// <summary>答题窗口的提交与草稿：交卷评分、断点续做的草稿存取、退出清理。</summary>
public partial class AnswerWindow
{
    private async void Submit_Click(object sender, RoutedEventArgs e)
    {
        if (_submitting || _states.Count == 0)
        {
            return;
        }

        if (_recorder.IsRecording)
        {
            MessageBox.Show(this, "正在录音，请先停止录音再提交。", "声动 · 学生端",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_recognizing)
        {
            MessageBox.Show(this, "正在识别语音，请稍候再提交。", "声动 · 学生端",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var missing = _states
            .Select((state, index) => new { state, index })
            .Where(item => !item.state.HasContent)
            .ToList();

        var noun = _practice != null ? "练习" : "作业";
        var message = missing.Count == 0
            ? $"提交后不能修改，确定要提交这份{noun}吗？"
            : $"还有 {missing.Count} 题没有作答内容（第 {string.Join("、", missing.Select(item => item.index + 1))} 题）。\n\n仍要提交吗？未作答题目会得到较低分数。";
        if (MessageBox.Show(this, message, $"提交{noun}",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            if (missing.Count > 0)
            {
                GoTo(missing[0].index);
            }

            return;
        }

        StopSpeaking();
        StopPlayback();
        _submitting = true;
        SetBusy(true, "正在提交并评分...");
        SubmitButton.IsEnabled = false;
        PreviousButton.IsEnabled = false;
        NextButton.IsEnabled = false;

        try
        {
            var answers = _states.Select(state => BuildAnswer(state)).ToList();
            Result = _practice != null
                ? await AppServices.Api.SubmitPracticeAsync(new SubmitPracticeRequest
                {
                    PaperId = _practice.PaperId,
                    Type = _practice.Type,
                    Answers = answers
                })
                : await AppServices.Api.SubmitHomeworkAsync(_homework!.Id, answers);
            _submitted = true;
            AnswerDraftStore.Delete(_draftKey);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "提交失败", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _submitting = false;
            SetBusy(false, null);
            UpdateNavigation();
        }
    }

    private static AnswerInput BuildAnswer(AnswerState state)
    {
        var question = state.Question;
        if (QuestionTypes.IsChoice(question.Type))
        {
            return new AnswerInput
            {
                QuestionId = question.Id,
                SelectedIndex = state.SelectedIndex,
                Transcript = null,
                DurationMs = 0,
                Levels = new List<double>(),
                Confidence = 0
            };
        }

        var transcript = (state.Transcript ?? "").Trim();
        var duration = state.DurationMs;
        if (duration <= 0 && transcript.Length > 0)
        {
            duration = EstimateDuration(transcript);
        }

        return new AnswerInput
        {
            QuestionId = question.Id,
            SelectedIndex = null,
            Transcript = transcript,
            DurationMs = duration,
            Levels = state.Levels,
            Confidence = state.Confidence
        };
    }

    private static int EstimateDuration(string transcript)
    {
        var words = WordRegex.Matches(transcript).Count;
        return (int)Math.Clamp(words / 110.0 * 60000, 2500, 120000);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_submitted || _forceClose)
        {
            Cleanup();
            return;
        }

        var message = _recorder.IsRecording
            ? "正在录音，退出后这段录音不会保存。已填写的内容会保留，下次可以继续。确定退出吗？"
            : "已填写的内容会自动保存，下次可以继续作答。确定退出吗？";
        if (MessageBox.Show(this, message, _practice != null ? "退出练习" : "退出作业",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        SaveDraft();
        Cleanup();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private bool RestoreDraft()
    {
        var draft = AnswerDraftStore.Load(_draftKey);
        if (draft == null)
        {
            return false;
        }

        var items = draft.Items
            .GroupBy(item => item.QuestionId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var restored = false;
        foreach (var state in _states)
        {
            if (!items.TryGetValue(state.Question.Id, out var item))
            {
                continue;
            }

            state.SelectedIndex = item.SelectedIndex;
            state.Transcript = item.Transcript ?? "";
            state.DurationMs = item.DurationMs;
            state.Levels = item.Levels ?? new List<double>();
            state.Confidence = item.Confidence;
            state.FilePath = !string.IsNullOrWhiteSpace(item.FilePath) && File.Exists(item.FilePath)
                ? item.FilePath
                : null;
            restored |= state.HasContent;
        }

        return restored;
    }

    private void SaveDraft()
    {
        if (_submitted || _forceClose || _states.Count == 0)
        {
            return;
        }

        AnswerDraftStore.Save(new AnswerDraft
        {
            Key = _draftKey,
            SavedAt = DateTime.Now,
            Items = _states.Select(state => new AnswerDraftItem
            {
                QuestionId = state.Question.Id,
                SelectedIndex = state.SelectedIndex,
                Transcript = state.Transcript,
                DurationMs = state.DurationMs,
                Levels = state.Levels,
                Confidence = state.Confidence,
                FilePath = state.FilePath
            }).ToList()
        });
    }

    private void Cleanup()
    {
        _closed = true;
        _recordTimer.Stop();
        try
        {
            if (_recorder.IsRecording)
            {
                _recorder.Stop();
            }

            _recorder.Dispose();
        }
        catch
        {
            // 关闭窗口时忽略音频设备错误。
        }

        StopSpeaking();
        StopPlayback();
    }
}
