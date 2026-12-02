using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MaterialDesignThemes.Wpf;
using Shengdong.Client;
using Shengdong.Client.Audio;
using Shengdong.Client.Ui;
using Shengdong.Shared;

namespace Shengdong.Student;

public partial class AnswerWindow : Window
{
    private static readonly Regex WordRegex = new(@"[A-Za-z][A-Za-z']*", RegexOptions.Compiled);

    private readonly HomeworkSummaryDto? _homework;
    private readonly PracticeSessionDto? _practice;
    private readonly PaperPackageDto? _paper;
    private readonly IReadOnlyList<string>? _assignedIds;
    private readonly string _draftKey;
    private readonly List<AnswerState> _states = new();
    private readonly List<Border> _questionChips = new();
    private readonly List<TextBlock> _questionChipLabels = new();
    private readonly AudioRecorder _recorder = new();
    private readonly DispatcherTimer _recordTimer;
    private readonly DispatcherTimer _examTimer;
    private readonly List<Button> _sectionButtons = new();
    private int _timerRemaining;
    private bool _timerPaused;
    private bool _timerAnswerPhase;
    private string _timerPhase = "answer";
    private string? _lastSectionId;
    private StudentQuestionDto? _timerQuestion;
    private HomeworkDetailDto? _detail;
    private int _index;
    private int _maxRecordSeconds = 60;
    private Stopwatch _recordStopwatch = new();
    private CancellationTokenSource? _speakCts;
    private CancellationTokenSource? _playCts;
    private bool _loadingQuestion;
    private bool _suppressTranscript;
    private bool _submitting;
    private bool _submitted;
    private bool _recognizing;
    private CancellationTokenSource? _autoPlayCts;
    private bool _autoPlayStarted;
    private bool _autoPlayRunning;
    private bool _closed;
    private bool _forceClose;
    private string _playLabel = "播放";

    public AnswerWindow(HomeworkSummaryDto homework) : this(homework, null)
    {
    }

    public AnswerWindow(PracticeSessionDto practice) : this(null, practice)
    {
    }

    /// <summary>用已经下载并解压好的本地试卷包答题，不再向服务器要题目内容。</summary>
    public AnswerWindow(HomeworkSummaryDto homework, PaperPackageDto paper, IReadOnlyList<string> questionIds)
        : this(homework, null)
    {
        _paper = paper;
        _assignedIds = questionIds;
    }

    private AnswerWindow(HomeworkSummaryDto? homework, PracticeSessionDto? practice)
    {
        _homework = homework;
        _practice = practice;
        var userId = AppServices.CurrentUser?.Id ?? 0;
        _draftKey = practice != null
            ? $"user-{userId}-practice-{practice.PaperId}-{practice.Type ?? "all"}"
            : $"user-{userId}-homework-{homework!.Id}";

        InitializeComponent();
        _recordTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        _recordTimer.Tick += RecordTimer_Tick;
        _examTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _examTimer.Tick += (_, _) => TickTimer();
        Loaded += OnLoaded;

        var speechRate = AppServices.SpeechRate;
        if (speechRate <= -1)
        {
            SpeedSlow.IsChecked = true;
        }
        else if (speechRate >= 1)
        {
            SpeedFast.IsChecked = true;
        }
        else
        {
            SpeedNormal.IsChecked = true;
        }
    }

    public SubmissionResultDto? Result { get; private set; }

    private AnswerState? Current => _index >= 0 && _index < _states.Count ? _states[_index] : null;

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        SetBusy(true, _practice != null ? "正在准备练习..." : "正在加载作业...");
        try
        {
            if (_practice != null)
            {
                _detail = await BuildPracticeDetailAsync(_practice);
            }
            else if (_paper != null)
            {
                _detail = PaperLibrary.ToDetail(_paper, _homework!, _assignedIds ?? Array.Empty<string>());
            }
            else
            {
                _detail = await AppServices.Api.GetHomeworkDetailAsync(_homework!.Id);
                if (_detail.MySubmission != null)
                {
                    Result = _detail.MySubmission;
                    _submitted = true;
                    MessageBox.Show(this, "这份作业已经提交过了。", "声动 · 学生端",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                    DialogResult = true;
                    return;
                }
            }

            if (_detail.Questions.Count == 0)
            {
                MessageBox.Show(this, _practice != null ? "这套练习暂时没有题目。" : "这份作业没有题目，请联系老师。",
                    "声动 · 学生端", MessageBoxButton.OK, MessageBoxImage.Warning);
                _forceClose = true;
                Close();
                return;
            }

            HeaderTitle.Text = _detail.Homework.Title;
            HeaderSubtitle.Text = _practice != null
                ? $"专项练习 · {_detail.Questions.Count} 题 / {_detail.Homework.TotalPoints:0.#} 分 · 完成后计入学习报告"
                : $"{_detail.Homework.ClassName} · 截止 {UiText.FormatDateTime(_detail.Homework.DueAt)} · {_detail.Questions.Count} 题 / {_detail.Homework.TotalPoints:0.#} 分";

            foreach (var question in _detail.Questions)
            {
                _states.Add(new AnswerState { Question = question });
            }

            BuildQuestionMap();
            BuildSectionRail();
            var restored = RestoreDraft();

            _index = _states.FindIndex(state => !state.HasContent);
            if (_index < 0)
            {
                _index = 0;
            }

            LoadQuestion(_index);
            if (restored)
            {
                HeaderSubtitle.Text += " · 已恢复上次作答";
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"加载失败：{ex.Message}", "声动 · 学生端",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            _forceClose = true;
            Close();
        }
        finally
        {
            SetBusy(false, null);
        }
    }

    private static async Task<HomeworkDetailDto> BuildPracticeDetailAsync(PracticeSessionDto practice)
    {
        // 练习同样只拿题号，题目从试卷包里解压。
        var info = new PaperPackageInfoDto
        {
            Id = practice.PaperId,
            Title = practice.Title,
            Sha256 = practice.PackageSha256,
            Size = practice.PackageSize
        };
        var paper = await PaperLibrary.EnsureAsync(info);
        var detail = PaperLibrary.ToDetail(paper, new HomeworkSummaryDto
        {
            Id = 0,
            ClassName = "专项练习",
            Title = practice.Title,
            DueAt = DateTime.Now,
            CreatedAt = DateTime.Now,
            Status = "assigned"
        }, practice.QuestionIds);

        detail.Homework.QuestionCount = detail.Questions.Count;
        detail.Homework.TotalPoints = detail.Questions.Sum(question => question.Points);
        return detail;
    }

    private void LoadQuestion(int index)
    {
        _autoPlayCts?.Cancel();

        if (index < 0 || index >= _states.Count)
        {
            return;
        }

        StopSpeaking();
        StopPlayback();
        _loadingQuestion = true;
        _index = index;
        var state = _states[index];
        var question = state.Question;

        TypeText.Text = TypeLabel(question.Type);
        PointsText.Text = $"{question.Points:0.#} 分";
        SectionText.Text = question.SectionTitle;
        var heading = QuestionHeading(question);
        // 情景反应/图片题的“题干”只是重复说明，隐藏掉避免同一句话出现两遍。
        var genericHeading = question.Type is "reaction" or "picture"
                             && !heading.TrimEnd().EndsWith('?');
        QuestionTitleText.Text = heading;
        QuestionTitleText.Visibility = genericHeading ? Visibility.Collapsed : Visibility.Visible;
        InstructionText.Text = question.Instructions;
        InstructionText.Visibility = string.IsNullOrWhiteSpace(question.Instructions)
            ? Visibility.Collapsed
            : Visibility.Visible;

        PromptText.Text = QuestionPrompt(question);
        PromptText.Visibility = genericHeading || string.IsNullOrWhiteSpace(PromptText.Text)
            ? Visibility.Collapsed
            : Visibility.Visible;
        PromptZhText.Text = question.QuestionZh;
        PromptZhText.Visibility = genericHeading || string.IsNullOrWhiteSpace(question.QuestionZh)
            ? Visibility.Collapsed
            : Visibility.Visible;

        var hasImage = !string.IsNullOrWhiteSpace(question.ImageUrl);
        ImagePanel.Visibility = hasImage ? Visibility.Visible : Visibility.Collapsed;
        // 图片题的五张图在素材里已经带 A-E 标注，不再叠加角标。
        ImageBadgeGrid.Visibility = Visibility.Collapsed;
        if (hasImage)
        {
            var resolved = PaperLibrary.ResolveAsset(_detail?.PaperId ?? "", question.ImageUrl);
            QuestionImage.Source = new BitmapImage(BuildMediaUri(resolved));
        }

        var hasAudio = question.Type is "choice" or "short" or "read" or "situational"
            or "reaction" or "picture" or "dialogue" or "passage" or "imitate";
        // 听力题自动播三遍，学生不能手动点。
        var autoListen = hasAudio && QuestionTypes.IsChoice(question.Type);
        PlayPromptButton.Visibility = autoListen ? Visibility.Collapsed : Visibility.Visible;
        if (SpeedSlow.Parent is FrameworkElement speedRow)
        {
            speedRow.Visibility = autoListen ? Visibility.Collapsed : Visibility.Visible;
        }
        // 听力材料没有可交互内容，整块不展示，自动播放即可。
        AudioPanel.Visibility = Visibility.Collapsed;
        _playLabel = question.Type switch
        {
            "choice" or "short" => "播放材料",
            "read" or "imitate" => "听示范",
            "situational" => "听情景",
            "reaction" or "picture" => "播放句子",
            "dialogue" => "播放对话",
            "passage" => "播放短文",
            _ => "播放"
        };
        PlayPromptButton.Content = _playLabel;
        PlayPromptButton.Background = (Brush)FindResource("BrandBrush");
        AudioHintText.Text = autoListen
            ? "听力材料会自动播放三遍，不能手动播放。"
            : question.Type switch
        {
            "choice" => "听对话，然后从左侧选择最佳选项。可以反复播放。",
            "short" => "听材料中的问题，然后用英语口头回答。可以反复播放。",
            "read" or "imitate" => "先听一遍示范朗读，再点击右侧开始录音。",
            "situational" => "听英文情景与问题，再根据情景用英语回答。",
            "reaction" => "听句子，选择最恰当的应答。可以反复播放。",
            "picture" => "听句子，对照上方图片选择对应的一项。",
            "dialogue" => "听对话，再回答下面的问题。",
            "passage" => "听短文，再回答下面的问题。",
            _ => "点击播放听力材料。"
        };

        PassagePanel.Visibility = question.Type == "read" && !string.IsNullOrWhiteSpace(question.Passage)
            ? Visibility.Visible
            : Visibility.Collapsed;
        PassageText.Text = question.Passage ?? "";

        var hasScenario = question.Type == "situational" &&
                          (!string.IsNullOrWhiteSpace(question.ScenarioEn) ||
                           !string.IsNullOrWhiteSpace(question.ScenarioZh));
        ScenarioPanel.Visibility = hasScenario ? Visibility.Visible : Visibility.Collapsed;
        ScenarioEnText.Text = question.ScenarioEn ?? "";
        ScenarioEnText.Visibility = string.IsNullOrWhiteSpace(question.ScenarioEn)
            ? Visibility.Collapsed
            : Visibility.Visible;
        ScenarioZhText.Text = question.ScenarioZh ?? "";
        ScenarioZhText.Visibility = string.IsNullOrWhiteSpace(question.ScenarioZh)
            ? Visibility.Collapsed
            : Visibility.Visible;

        PromptsPanel.Visibility = question.Prompts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PromptsList.ItemsSource = question.Prompts;

        TipsPanel.Visibility = string.IsNullOrWhiteSpace(question.Tips) ? Visibility.Collapsed : Visibility.Visible;
        TipsText.Text = question.Tips ?? "";

        BuildOptions(state);

        var isChoice = QuestionTypes.IsChoice(question.Type);
        ChoiceSummaryPanel.Visibility = isChoice ? Visibility.Visible : Visibility.Collapsed;
        RecordingPanel.Visibility = isChoice ? Visibility.Collapsed : Visibility.Visible;
        AnswerHintText.Text = question.Type switch
        {
            "choice" => "在左侧选项中点击选择，选中后会自动保存。",
            "reaction" => "先听句子，再选择最恰当的应答。",
            "picture" => "先听句子，再对照图片选择对应的一项。",
            "dialogue" or "passage" => "先听材料，再回答问题。",
            "read" => "点击录音，按原文完整朗读。可以听示范后跟读。",
            "imitate" => "先听示范，再模仿语音语调朗读。",
            "short" => "点击录音，用完整的英语句子回答问题。",
            "situational" => "根据情景回答问题，信息尽量完整。",
            "topic" => "围绕话题连续表达，注意结构和衔接。",
            "describe" => "先观察图片，再按提示连续表达。",
            _ => "点击录音开始作答。"
        };

        _maxRecordSeconds = question.AnswerSeconds > 0
            ? Math.Clamp(question.AnswerSeconds, 10, 180)
            : 60;

        _suppressTranscript = true;
        TranscriptBox.Text = state.Transcript;
        _suppressTranscript = false;
        TranscriptBox.IsReadOnly = true;
        RecordButton.Content = state.DurationMs > 0 ? "● 重新录音" : "● 开始录音";
        RecordButton.Background = (Brush)FindResource("BrandBrush");
        RecordButton.IsEnabled = !_recognizing;
        RecordStatusText.Text = state.DurationMs > 0
            ? "本题已有录音，可以重新录音。"
            : "进入作答会自动录音，点左下角圆形按钮可停止或重录。";

        PrepPanel.Visibility = question.PrepSeconds > 0 || question.AnswerSeconds > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        PrepText.Text = question.PrepSeconds > 0
            ? $"建议准备 {question.PrepSeconds} 秒，作答最长 {_maxRecordSeconds} 秒。录音超时会自动停止。"
            : $"本题作答最长 {_maxRecordSeconds} 秒。录音超时会自动停止。";

        UpdateChoiceSummary();
        UpdateRecordingUi();
        UpdateAnswerUi();
        UpdateNavigation();
        UpdateProgress();
        // 只有最后一题能提交，避免中途交卷跳过题目。
        SubmitButton.Visibility = _index == _states.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSectionRail();
        StartQuestionTimer(question);

        TranscriptBox.CaretIndex = TranscriptBox.Text.Length;
        _loadingQuestion = false;
    }

    private void BuildOptions(AnswerState state)
    {
        OptionsPanel.Children.Clear();
        var isChoice = QuestionTypes.IsChoice(state.Question.Type);
        OptionsPanel.Visibility = isChoice && state.Question.Options.Count > 0
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (!isChoice)
        {
            return;
        }

        var group = $"question-{_index}";
        for (var i = 0; i < state.Question.Options.Count; i++)
        {
            var option = state.Question.Options[i];
            var radio = new RadioButton
            {
                Style = (Style)FindResource("ChoiceRadio"),
                GroupName = group,
                Content = $"{(char)('A' + i)}. {option}",
                Tag = i,
                IsChecked = state.SelectedIndex == i
            };
            radio.Checked += Option_Checked;
            OptionsPanel.Children.Add(radio);
        }
    }

    /// <summary>点完选项或说完一句就自动进入下一题；最后一题不跳。</summary>
    private void AutoAdvance(int delayMs)
    {
        if (_submitted || _index >= _states.Count - 1)
        {
            return;
        }

        var from = _index;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(delayMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_closed || _submitted || _index != from)
            {
                return;
            }

            LogAudio($"auto-next {from + 1} -> {from + 2}");
            GoTo(from + 1);
        };
        timer.Start();
    }

    private void Option_Checked(object sender, RoutedEventArgs e)
    {
        if (_loadingQuestion || Current == null)
        {
            return;
        }

        if (sender is RadioButton radio && radio.Tag is int selected)
        {
            Current.SelectedIndex = selected;
            UpdateChoiceSummary();
            UpdateAnswerUi();
            SaveDraft();
            AutoAdvance(350);
        }
    }

    private void UpdateChoiceSummary()
    {
        var state = Current;
        if (state == null)
        {
            return;
        }

        if (!QuestionTypes.IsChoice(state.Question.Type))
        {
            return;
        }

        ChoiceSummaryText.Text = state.SelectedIndex is int selected &&
                                 selected >= 0 && selected < state.Question.Options.Count
            ? $"{(char)('A' + selected)}. {state.Question.Options[selected]}"
            : "尚未选择";
    }

    private void UpdateRecordingUi()
    {
        var state = Current;
        if (state == null)
        {
            return;
        }

        var hasFile = !string.IsNullOrWhiteSpace(state.FilePath) && File.Exists(state.FilePath);
        PlayRecordingButton.IsEnabled = hasFile && !_recognizing;
        RecordTimeText.Text = $"{FormatSeconds(state.DurationMs / 1000.0)} / {FormatSeconds(_maxRecordSeconds)}";
        RecordProgress.Value = state.DurationMs <= 0
            ? 0
            : Math.Clamp(state.DurationMs / 1000.0 / _maxRecordSeconds * 100, 0, 100);
        LevelBar.Value = 0;
    }

    private void UpdateAnswerUi()
    {
        var state = Current;
        if (state == null)
        {
            return;
        }

        var answered = state.HasContent;
        AnswerStatusText.Text = answered ? "已作答" : "未作答";
        AnswerStatusPill.SetResourceReference(Border.BackgroundProperty, answered ? "MintSoftBrush" : "SurfaceSoftBrush");
        AnswerStatusText.SetResourceReference(TextBlock.ForegroundProperty, answered ? "GreenBrush" : "MutedBrush");
        UpdateQuestionMap();
    }

    private void UpdateNavigation()
    {
        PreviousButton.IsEnabled = _index > 0 && !_recognizing;
        NextButton.IsEnabled = _index < _states.Count - 1 && !_recognizing;
        SubmitButton.IsEnabled = !_recognizing && !_submitting;
    }

    private void UpdateProgress()
    {
        ProgressText.Text = $"第 {_index + 1} / {_states.Count} 题";
        QuestionProgress.Maximum = Math.Max(1, _states.Count);
        QuestionProgress.Value = _index + 1;
    }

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

    private static void LogAudio(string message)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(Path.GetTempPath(), "sd-audio.log"),
                $"{DateTime.Now:HH:mm:ss} {message}\n");
        }
        catch
        {
            // 日志失败不影响作答。
        }
    }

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

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_index < _states.Count - 1)
        {
            GoTo(_index + 1);
        }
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

    private void StopSpeaking()
    {
        try
        {
            _speakCts?.Cancel();
        }
        catch
        {
            // 忽略取消错误。
        }
    }

    private void StopPlayback()
    {
        try
        {
            _playCts?.Cancel();
        }
        catch
        {
            // 忽略取消错误。
        }
    }

    private void SetBusy(bool busy, string? message)
    {
        BusyOverlay.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (message != null)
        {
            BusyText.Text = message;
        }
    }

    private static string FormatSeconds(double seconds)
    {
        var total = Math.Max(0, (int)Math.Round(seconds));
        return $"{total / 60:00}:{total % 60:00}";
    }

    private static string TypeLabel(string type) => QuestionTypes.Label(type);

    private static string QuestionHeading(StudentQuestionDto question) => question.Type switch
    {
        "choice" => "听材料，选择正确答案",
        "short" => "听问题，口头回答",
        "read" => "朗读下面的短文",
        "imitate" => question.Title.Length > 0 ? question.Title : "模仿朗读",
        "situational" => "根据情景回答问题",
        "reaction" => "听句子，选择最恰当的应答",
        "picture" => "听句子，选择与内容相符的图片",
        "dialogue" => "听对话，回答问题",
        "passage" => "听短文，回答问题",
        "topic" => question.Topic ?? "话题表达",
        "describe" => question.Topic ?? "看图说话",
        _ => string.IsNullOrWhiteSpace(question.Title) ? TypeLabel(question.Type) : question.Title
    };

    private static string QuestionPrompt(StudentQuestionDto question) => question.Type switch
    {
        "read" => question.Title,
        "imitate" => question.Question,
        "picture" or "topic" or "describe" => "",
        _ => question.Question
    };

    private sealed class AnswerState
    {
        public StudentQuestionDto Question { get; set; } = new();
        public int? SelectedIndex { get; set; }
        public string Transcript { get; set; } = "";
        public int DurationMs { get; set; }
        public List<double> Levels { get; set; } = new();
        public double Confidence { get; set; }
        public string? FilePath { get; set; }

        public bool HasContent => QuestionTypes.IsChoice(Question.Type)
            ? SelectedIndex.HasValue
            : !string.IsNullOrWhiteSpace(Transcript);
    }
}
