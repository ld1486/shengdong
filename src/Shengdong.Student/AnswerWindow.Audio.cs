using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Shengdong.Client;
using Shengdong.Client.Audio;
using Shengdong.Shared;

namespace Shengdong.Student;

/// <summary>答题窗口的音频交互：听力播放、录音、语音识别与语速设置。</summary>
public partial class AnswerWindow
{
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        SettingsPopup.IsOpen = !SettingsPopup.IsOpen;
    }

    private void SettingsSpeed_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var rate))
        {
            AppServices.SpeechRate = rate;
            if (rate <= -1)
            {
                SpeedSlow.IsChecked = true;
            }
            else if (rate >= 1)
            {
                SpeedFast.IsChecked = true;
            }
            else
            {
                SpeedNormal.IsChecked = true;
            }
        }

        SettingsPopup.IsOpen = false;
    }

    private async void PlayPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (_speakCts != null)
        {
            _speakCts.Cancel();
            return;
        }

        var state = Current;
        if (state == null)
        {
            return;
        }

        var text = BuildSpeechText(state.Question);
        if (string.IsNullOrWhiteSpace(text))
        {
            MessageBox.Show(this, "这道题没有可播放的听力材料。", "声动 · 学生端",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var cts = new CancellationTokenSource();
        _speakCts = cts;
        PlayPromptButton.Content = "停止播放";
        PlayPromptButton.Background = (Brush)FindResource("NavyBrush");
        try
        {
            await SpeechService.SpeakAsync(text, cts.Token, AppServices.SpeechRate);
        }
        catch (OperationCanceledException)
        {
            // 用户主动停止播放。
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                MessageBox.Show(this, $"播放失败：{ex.Message}\n\n可以在系统“语音”设置中安装英语语音。",
                    "声动 · 学生端", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (ReferenceEquals(_speakCts, cts))
            {
                _speakCts = null;
            }

            cts.Dispose();
            if (!_closed)
            {
                PlayPromptButton.Content = _playLabel;
                PlayPromptButton.Background = (Brush)FindResource("BrandBrush");
            }
        }
    }

    private void SpeechRate_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && int.TryParse(tag, out var rate))
        {
            AppServices.SpeechRate = rate;
        }
    }

    private static string BuildSpeechText(StudentQuestionDto question)
    {
        var script = SpeechService.PrepareScript(question.Script);
        return question.Type switch
        {
            "choice" or "short" or "reaction" => $"{script} {question.Question}".Trim(),
            "picture" or "dialogue" or "passage" => script,
            "read" or "imitate" => question.Passage ?? script,
            "situational" => $"{question.ScenarioEn} {question.Question}".Trim(),
            "topic" or "describe" => $"{question.Topic}. {string.Join(" ", question.Prompts)}".Trim(),
            _ => question.Question
        };
    }

    private static Uri BuildMediaUri(string path)
    {
        if (Uri.TryCreate(path, UriKind.Absolute, out var absolute))
        {
            return absolute;
        }

        var baseUri = new Uri(AppServices.Api.BaseUrl.TrimEnd('/') + "/");
        return new Uri(baseUri, path.TrimStart('/'));
    }

    private async void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_recognizing)
        {
            return;
        }

        if (_recorder.IsRecording)
        {
            await StopRecordingAsync();
            return;
        }

        StartRecording();
    }

    private void StartRecording(bool silent = false)
    {
        var state = Current;
        if (state == null)
        {
            return;
        }

        StopSpeaking();
        StopPlayback();

        if (!AudioRecorder.HasMicrophone)
        {
            if (!silent)
            {
                MessageBox.Show(this, "未检测到麦克风，请插好耳麦后重新进入本题。",
                    "声动 · 学生端", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                RecordStatusText.Text = "未检测到麦克风，无法自动录音。";
            }
            return;
        }

        try
        {
            // 先启动录音，成功后再清空旧作答。麦克风被占用时不会把学生已输入的内容弄丢。
            _recorder.Start();

            if (!string.IsNullOrWhiteSpace(state.FilePath) && File.Exists(state.FilePath))
            {
                try
                {
                    File.Delete(state.FilePath);
                }
                catch
                {
                    // 旧录音删除失败不影响新录音。
                }
            }

            state.FilePath = null;
            state.DurationMs = 0;
            state.Levels = new List<double>();
            state.Confidence = 0;
            SetTranscriptInternal("");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"无法开始录音：{ex.Message}", "声动 · 学生端",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _recordStopwatch = Stopwatch.StartNew();
        _recordTimer.Start();
        RecordButton.Content = "■ 停止录音";
        RecordButton.Background = (Brush)FindResource("RedBrush");
        RecordStatusText.Text = "正在录音... 请自然表达，录音结束后会自动识别。";
        PlayRecordingButton.IsEnabled = false;
        PreviousButton.IsEnabled = false;
        NextButton.IsEnabled = false;
        SubmitButton.IsEnabled = false;
        RecordTimeText.Text = $"{FormatSeconds(0)} / {FormatSeconds(_maxRecordSeconds)}";
        RecordProgress.Value = 0;
        UpdateCircleIcon();
        UpdateAnswerUi();
    }

    private async Task StopRecordingAsync()
    {
        if (!_recorder.IsRecording)
        {
            return;
        }

        _recordTimer.Stop();
        _recordStopwatch.Stop();
        RecordButton.IsEnabled = false;
        RecordButton.Content = "正在保存...";
        RecordButton.Background = (Brush)FindResource("MutedBrush");

        var result = _recorder.Stop();
        LevelBar.Value = 0;
        var state = Current;
        if (state != null)
        {
            state.FilePath = result.FilePath;
            state.DurationMs = result.DurationMs;
            state.Levels = result.Levels;
        }

        UpdateRecordingUi();
        UpdateCircleIcon();
        RecordButton.Content = "● 重新录音";
        RecordButton.Background = (Brush)FindResource("BrandBrush");
        RecordStatusText.Text = "录音完成，正在识别语音...";
        PreviousButton.IsEnabled = false;
        NextButton.IsEnabled = false;
        SubmitButton.IsEnabled = false;
        _recognizing = true;
        RecordButton.IsEnabled = false;


        try
        {
            var recognition = await SpeechService.RecognizeAsync(result.FilePath);
            if (_closed)
            {
                return;
            }

            if (!recognition.RecognizerAvailable)
            {
                RecordStatusText.Text = recognition.Error ?? "本机未安装英语识别引擎，请手动输入或修改识别文本。";
            }
            else if (!string.IsNullOrWhiteSpace(recognition.Transcript))
            {
                state = Current;
                if (state != null)
                {
                    state.Confidence = recognition.Confidence;
                }

                // 识别文本只提交给评分，界面上不展示。
                SetTranscriptInternal(recognition.Transcript);
                RecordStatusText.Text = _index < _states.Count - 1 ? "录音已完成，正在进入下一题…" : "录音已完成。";
                AutoAdvance(900);
            }
            else
            {
                RecordStatusText.Text = recognition.Error ??
                                        "没有识别到清晰语音，请重新录音。";
            }
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                RecordStatusText.Text = $"语音识别失败：{ex.Message}。可以手动输入作答内容。";
            }
        }
        finally
        {
            _recognizing = false;
            if (!_closed)
            {
                RecordButton.IsEnabled = true;

                PlayRecordingButton.IsEnabled = !string.IsNullOrWhiteSpace(state?.FilePath) &&
                                               File.Exists(state?.FilePath);
                UpdateNavigation();
                UpdateRecordingUi();
                UpdateAnswerUi();
                SaveDraft();
            }
        }
    }

    private void RecordTimer_Tick(object? sender, EventArgs e)
    {
        var elapsed = _recordStopwatch.Elapsed.TotalSeconds;
        if (elapsed >= _maxRecordSeconds)
        {
            _ = StopRecordingAsync();
            return;
        }

        RecordTimeText.Text = $"{FormatSeconds(elapsed)} / {FormatSeconds(_maxRecordSeconds)}";
        RecordProgress.Value = Math.Clamp(elapsed / _maxRecordSeconds * 100, 0, 100);
        LevelBar.Value = Math.Clamp(_recorder.CurrentLevel * 2.6, 0, 1);
        if (_maxRecordSeconds - elapsed <= 5)
        {
            RecordStatusText.Text = $"即将到达录音上限，还剩 {Math.Ceiling(_maxRecordSeconds - elapsed)} 秒。";
        }
    }

    private async void PlayRecording_Click(object sender, RoutedEventArgs e)
    {
        var state = Current;
        if (state == null || string.IsNullOrWhiteSpace(state.FilePath) || !File.Exists(state.FilePath))
        {
            return;
        }

        if (_playCts != null)
        {
            _playCts.Cancel();
            return;
        }

        var cts = new CancellationTokenSource();
        _playCts = cts;
        PlayRecordingButton.IsEnabled = false;
        try
        {
            await AudioPlayer.PlayAsync(state.FilePath, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // 用户主动停止回放。
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                MessageBox.Show(this, $"播放录音失败：{ex.Message}", "声动 · 学生端",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            if (ReferenceEquals(_playCts, cts))
            {
                _playCts = null;
            }

            cts.Dispose();
            if (!_closed)
            {
                var current = Current;
                PlayRecordingButton.IsEnabled = current != null &&
                                                !string.IsNullOrWhiteSpace(current.FilePath) &&
                                                File.Exists(current.FilePath);
            }
        }
    }

    private void Transcript_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressTranscript || Current == null)
        {
            return;
        }

        Current.Transcript = TranscriptBox.Text;
        if (string.IsNullOrWhiteSpace(Current.Transcript))
        {
            Current.Confidence = 0;
        }

        UpdateAnswerUi();
    }

    private void SetTranscriptInternal(string text)
    {
        _suppressTranscript = true;
        TranscriptBox.Text = text;
        TranscriptBox.CaretIndex = text.Length;
        _suppressTranscript = false;
        if (Current != null)
        {
            Current.Transcript = text;
        }

        UpdateAnswerUi();
    }

    private async void ClearAnswer_Click(object sender, RoutedEventArgs e)
    {
        var state = Current;
        if (state == null)
        {
            return;
        }

        if (MessageBox.Show(this, "确定清空本题的录音和文本吗？", "声动 · 学生端",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        if (_recorder.IsRecording)
        {
            await StopRecordingAsync();
        }

        state.SelectedIndex = null;
        state.Transcript = "";
        state.DurationMs = 0;
        state.Levels = new List<double>();
        state.Confidence = 0;
        if (!string.IsNullOrWhiteSpace(state.FilePath) && File.Exists(state.FilePath))
        {
            try
            {
                File.Delete(state.FilePath);
            }
            catch
            {
                // 清理失败不影响重新作答。
            }
        }

        state.FilePath = null;
        SetTranscriptInternal("");
        BuildOptions(state);
        UpdateChoiceSummary();
        UpdateRecordingUi();
        UpdateAnswerUi();
        RecordStatusText.Text = "本题已清空，可以重新录音或输入文本。";
        SaveDraft();
    }
}
