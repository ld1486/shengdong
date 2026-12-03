using System.Windows;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;
using Shengdong.Client;
using Shengdong.Client.Audio;
using Shengdong.Shared;

namespace Shengdong.Student;

/// <summary>答题窗口的计时与自动推进：分节计时、听力自动播放三遍、口语题自动录音。</summary>
public partial class AnswerWindow
{
    private void StartAutoPlayIfNeeded()
    {
        if (_autoPlayStarted || _timerQuestion == null || !QuestionTypes.IsChoice(_timerQuestion.Type))
        {
            return;
        }

        _autoPlayStarted = true;
        LogAudio($"start type={_timerQuestion.Type} index={_index}");
        AutoPlayListening();
    }

    private async void AutoPlayListening()
    {
        var question = _timerQuestion;
        if (question == null)
        {
            return;
        }

        var text = BuildSpeechText(question);
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        _autoPlayCts?.Cancel();
        var cts = new CancellationTokenSource();
        _autoPlayCts = cts;
        _autoPlayRunning = true;
        UpdateTimerLabel();

        for (var round = 0; round < 3 && !cts.IsCancellationRequested; round++)
        {
            if (round > 0)
            {
                try
                {
                    await Task.Delay(700, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            try
            {
                LogAudio($"round {round + 1} begin len={text.Length}");
                await SpeechService.SpeakAsync(text, cts.Token, AppServices.SpeechRate);
                LogAudio($"round {round + 1} end");
            }
            catch (OperationCanceledException)
            {
                LogAudio("cancelled");
                _autoPlayRunning = false;
                return;
            }
            catch (Exception ex)
            {
                LogAudio($"error {ex.GetType().Name}: {ex.Message}");
                _autoPlayRunning = false;
                AudioHintText.Text = "语音播放失败，请在系统“语音”设置中安装英语语音后重试。";
                return;
            }
        }

        _autoPlayRunning = false;
        if (!cts.IsCancellationRequested && _timerQuestion != null)
        {
            // 三遍听完再给准备和作答时间。
            _timerPhase = _timerQuestion.PrepSeconds > 0 ? "prep" : "answer";
            _timerAnswerPhase = _timerPhase == "answer";
            _timerRemaining = _timerPhase == "prep"
                ? Math.Max(1, _timerQuestion.PrepSeconds)
                : Math.Max(1, _timerQuestion.AnswerSeconds);
            UpdateTimerLabel();
        }
    }

    private void AutoStartRecording()
    {
        if (_timerQuestion == null || QuestionTypes.IsChoice(_timerQuestion.Type) || _submitted || _recognizing)
        {
            return;
        }

        if (!_recorder.IsRecording)
        {
            RecordStatusText.Text = "正在自动录音，请直接开口作答…";
            StartRecording(silent: true);
        }
    }

    private void StartQuestionTimer(StudentQuestionDto question)
    {
        _timerQuestion = question;
        _timerPaused = false;
        LogAudio($"Q{_index + 1}/{_states.Count} {question.Type} phase={(question.PrepSeconds > 0 ? "prep" : "answer")}");
        _autoPlayStarted = false;
        _autoPlayRunning = false;
        _autoPlayCts?.Cancel();
        _autoPlayCts = null;

        // 换节时先给一段阅读题目说明的时间，再进入准备/作答。
        var newSection = !string.Equals(_lastSectionId, question.SectionId, StringComparison.Ordinal);
        _lastSectionId = question.SectionId;
        var hasIntro = newSection && !string.IsNullOrWhiteSpace(question.Instructions);

        if (hasIntro)
        {
            _timerPhase = "intro";
            _timerRemaining = 8;
        }
        else if (question.PrepSeconds > 0)
        {
            _timerPhase = "prep";
            _timerRemaining = Math.Max(1, question.PrepSeconds);
        }
        else
        {
            _timerPhase = "answer";
            _timerRemaining = Math.Max(1, question.AnswerSeconds);
        }

        _timerAnswerPhase = _timerPhase == "answer";
        UpdateCircleIcon();
        UpdateTimerLabel();
        _examTimer.Start();

        if (!hasIntro)
        {
            StartAutoPlayIfNeeded();
            if (_timerPhase == "answer")
            {
                AutoStartRecording();
            }
        }
    }

    private async void TickTimer()
    {
        if (_timerPaused || _timerQuestion == null || _autoPlayRunning)
        {
            if (_autoPlayRunning)
            {
                UpdateTimerLabel();
            }
            return;
        }

        if (_timerRemaining > 0)
        {
            _timerRemaining--;
            UpdateTimerLabel();
            return;
        }

        if (_timerPhase == "intro")
        {
            StartAutoPlayIfNeeded();
            if (_timerQuestion.PrepSeconds > 0)
            {
                _timerPhase = "prep";
                _timerRemaining = Math.Max(1, _timerQuestion.PrepSeconds);
            }
            else
            {
                _timerPhase = "answer";
                _timerAnswerPhase = true;
                _timerRemaining = Math.Max(1, _timerQuestion.AnswerSeconds);
            }

            UpdateTimerLabel();
            return;
        }

        if (_timerPhase == "prep")
        {
            _timerPhase = "answer";
            _timerAnswerPhase = true;
            _timerRemaining = Math.Max(1, _timerQuestion.AnswerSeconds);
            UpdateTimerLabel();
            AutoStartRecording();
            return;
        }

        // 时间到：口语题先停止录音（识别完再自动跳），其余直接跳。
        _examTimer.Stop();
        if (_recorder.IsRecording)
        {
            await StopRecordingAsync();
            return;
        }

        if (_index < _states.Count - 1)
        {
            AutoAdvance(200);
        }
        else
        {
            TimerText.Text = "本题时间到";
        }
    }

    private void UpdateTimerLabel()
    {
        if (_autoPlayRunning)
        {
            TimerText.Text = "听语音…";
            return;
        }

        var type = _timerQuestion?.Type ?? "";
        var prefix = _timerPhase switch
        {
            "intro" => "阅读说明",
            "prep" => "准备",
            _ => type is "read" or "imitate" ? "朗读" : QuestionTypes.IsChoice(type) ? "答题" : "作答"
        };
        TimerText.Text = $"{prefix} {_timerRemaining / 60:00}:{_timerRemaining % 60:00}";
    }

    private void SetTimerIcon(PackIconKind kind)
    {
        if (TimerButton.Template?.FindName("TimerIcon", TimerButton) is PackIcon icon)
        {
            icon.Kind = kind;
        }
    }

    private async void TimerToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_timerQuestion == null)
        {
            return;
        }

        // 口语题：圆形按钮就是录音键；选择题：暂停 / 继续计时。
        if (!QuestionTypes.IsChoice(_timerQuestion.Type))
        {
            if (_recorder.IsRecording)
            {
                await StopRecordingAsync();
            }
            else if (!_recognizing)
            {
                StartRecording();
            }
            return;
        }

        _timerPaused = !_timerPaused;
        SetTimerIcon(_timerPaused ? PackIconKind.Play : PackIconKind.Pause);
    }

    private void UpdateCircleIcon()
    {
        if (_timerQuestion == null)
        {
            return;
        }

        if (!QuestionTypes.IsChoice(_timerQuestion.Type))
        {
            SetTimerIcon(_recorder.IsRecording ? PackIconKind.Stop : PackIconKind.Microphone);
            return;
        }

        SetTimerIcon(_timerPaused ? PackIconKind.Play : PackIconKind.Pause);
    }
}
