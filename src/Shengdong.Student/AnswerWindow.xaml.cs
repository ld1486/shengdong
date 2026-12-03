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
