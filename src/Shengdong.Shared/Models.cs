using System.Text.Json.Serialization;

namespace Shengdong.Shared;

public static class Roles
{
    public const string Teacher = "teacher";
    public const string Student = "student";
}

public sealed class UserDto
{
    public int Id { get; set; }
    public string Phone { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public sealed class LoginRequest
{
    public string Phone { get; set; } = "";
    public string Password { get; set; } = "";
}

public sealed class RegisterRequest
{
    public string Phone { get; set; } = "";
    public string Password { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = Roles.Student;
    public string? InviteCode { get; set; }
}

public sealed class AuthResponse
{
    public string Token { get; set; } = "";
    public UserDto User { get; set; } = new();
}

public sealed class ClassDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string JoinCode { get; set; } = "";
    public int TeacherId { get; set; }
    public string TeacherName { get; set; } = "";
    public int StudentCount { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class CreateClassRequest
{
    public string Name { get; set; } = "";
}

public sealed class JoinClassRequest
{
    public string JoinCode { get; set; } = "";
}

public sealed class ClassStudentDto
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public DateTime JoinedAt { get; set; }
}

public sealed class HomeworkSummaryDto
{
    public int Id { get; set; }
    public int ClassId { get; set; }
    public string ClassName { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime DueAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public int QuestionCount { get; set; }
    public double TotalPoints { get; set; }
    public int StudentCount { get; set; }
    public int SubmissionCount { get; set; }
    public bool Submitted { get; set; }
    public double? MyScore { get; set; }
    public DateTime? MySubmittedAt { get; set; }
    public bool Late { get; set; }
    public string Status { get; set; } = "pending";

    [JsonIgnore]
    public string StatusLabel => Status switch
    {
        "submitted" => "已提交",
        "overdue" => "已逾期",
        "pending" => "待完成",
        "assigned" => "进行中",
        _ => "进行中"
    };

    [JsonIgnore]
    public string SubmissionText => $"{SubmissionCount}/{StudentCount}";

    [JsonIgnore]
    public string QuestionText => $"{QuestionCount} 题 · {TotalPoints:0.#} 分";

    [JsonIgnore]
    public string ScoreText => MyScore.HasValue ? $"{MyScore.Value:0.#} / {TotalPoints:0.#}" : "";

    [JsonIgnore]
    public string ActionLabel => Submitted ? "查看成绩" : Status == "overdue" ? "补交作业" : "开始作业";
}

public sealed class HomeworkDetailDto
{
    public HomeworkSummaryDto Homework { get; set; } = new();
    /// <summary>题目内容不再随接口下发，客户端按 PaperId 下载试卷包后本地解压。</summary>
    public List<StudentQuestionDto> Questions { get; set; } = new();
    public string PaperId { get; set; } = "";
    public string PaperCode { get; set; } = "";
    public List<string> QuestionIds { get; set; } = new();
    public long PackageSize { get; set; }
    public string PackageSha256 { get; set; } = "";
    public SubmissionResultDto? MySubmission { get; set; }
}

/// <summary>试卷包列表项：只给名称和统计，不含任何题目内容。</summary>
public sealed class PaperPackageInfoDto
{
    public string Id { get; set; } = "";
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Theme { get; set; } = "";
    public string Level { get; set; } = "";
    public int Duration { get; set; }
    public double TotalScore { get; set; }
    public int QuestionCount { get; set; }
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

/// <summary>解压后的 paper.json：发给学生的版本已去掉答案与解析。</summary>
public sealed class PaperPackageDto
{
    public string Id { get; set; } = "";
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Theme { get; set; } = "";
    public string Level { get; set; } = "";
    public int Duration { get; set; }
    public double TotalScore { get; set; }
    public string Description { get; set; } = "";
    public List<PackageSectionDto> Sections { get; set; } = new();
}

public sealed class PackageSectionDto
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string ShortTitle { get; set; } = "";
    public string Instruction { get; set; } = "";
    public List<PackageQuestionDto> Questions { get; set; } = new();
}

public sealed class PackageQuestionDto
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public double Points { get; set; }
    public string? Script { get; set; }
    public string? Question { get; set; }
    public string? QuestionZh { get; set; }
    public List<string> Options { get; set; } = new();
    public int? PrepSeconds { get; set; }
    public int? AnswerSeconds { get; set; }
    public string? Tips { get; set; }
    public string? Passage { get; set; }
    public string? Title { get; set; }
    public string? Topic { get; set; }
    public string? TopicZh { get; set; }
    public List<string> Prompts { get; set; } = new();
    public string? ScenarioZh { get; set; }
    public string? ScenarioEn { get; set; }
    public string? ImageUrl { get; set; }
}

public sealed class StudentQuestionDto
{
    public string Id { get; set; } = "";
    public string PaperId { get; set; } = "";
    public string PaperTitle { get; set; } = "";
    public string PaperTheme { get; set; } = "";
    public string SectionId { get; set; } = "";
    public string SectionTitle { get; set; } = "";
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string Question { get; set; } = "";
    public string QuestionZh { get; set; } = "";
    public string Instructions { get; set; } = "";
    public double Points { get; set; }
    public string? Script { get; set; }
    public List<string> Options { get; set; } = new();
    public string? Passage { get; set; }
    public string? Topic { get; set; }
    public string? TopicZh { get; set; }
    public List<string> Prompts { get; set; } = new();
    public string? ScenarioZh { get; set; }
    public string? ScenarioEn { get; set; }
    public string? ImageUrl { get; set; }
    public int PrepSeconds { get; set; }
    public int AnswerSeconds { get; set; }
    public string? Tips { get; set; }
}

public sealed class CreateHomeworkRequest
{
    public int ClassId { get; set; }
    public string Title { get; set; } = "";
    public DateTime DueAt { get; set; }
    public List<string> QuestionIds { get; set; } = new();
}

public sealed class AnswerInput
{
    public string QuestionId { get; set; } = "";
    public int? SelectedIndex { get; set; }
    public string? Transcript { get; set; }
    public int DurationMs { get; set; }
    public List<double> Levels { get; set; } = new();
    public double Confidence { get; set; }
}

public sealed class SubmitHomeworkRequest
{
    public List<AnswerInput> Answers { get; set; } = new();
}

public sealed class DimensionScores
{
    public double Listening { get; set; }
    public double Accuracy { get; set; }
    public double Fluency { get; set; }
    public double Completeness { get; set; }
    public double Pronunciation { get; set; }
}

public sealed class ItemResultDto
{
    public string QuestionId { get; set; } = "";
    public string Question { get; set; } = "";
    public string Type { get; set; } = "";
    public double Score { get; set; }
    public double MaxScore { get; set; }
    public bool? Correct { get; set; }
    public int? SelectedIndex { get; set; }
    public int? CorrectIndex { get; set; }
    public List<string> Options { get; set; } = new();
    public string? Transcript { get; set; }
    public List<string> Feedback { get; set; } = new();
    public List<string> MissingKeywords { get; set; } = new();
    public List<string> MissingWords { get; set; } = new();
    public string? SampleAnswer { get; set; }
    public string? Explanation { get; set; }
    public string? Passage { get; set; }
    public string? Script { get; set; }
    public string? ImageUrl { get; set; }
    public int WordCount { get; set; }
    public int Wpm { get; set; }
    public double Coverage { get; set; }
    public DimensionScores? Dimensions { get; set; }

    [JsonIgnore]
    public string TypeLabel => QuestionTypes.Label(Type);

    [JsonIgnore]
    public bool HasDimensions => Dimensions != null && !QuestionTypes.IsChoice(Type);

    [JsonIgnore]
    public List<string> OptionLines
    {
        get
        {
            var lines = new List<string>();
            for (var i = 0; i < Options.Count; i++)
            {
                var marker = "";
                if (CorrectIndex == i && SelectedIndex == i)
                {
                    marker = "   ✓ 你的选择（正确）";
                }
                else if (CorrectIndex == i)
                {
                    marker = "   ✓ 正确答案";
                }
                else if (SelectedIndex == i)
                {
                    marker = "   ← 你的选择";
                }

                lines.Add($"{(char)('A' + i)}. {Options[i]}{marker}");
            }

            return lines;
        }
    }
}

public sealed class SubmissionResultDto
{
    public int Id { get; set; }
    public int HomeworkId { get; set; }
    public string HomeworkTitle { get; set; } = "";
    public string ClassName { get; set; } = "";
    public int StudentId { get; set; }
    public string StudentName { get; set; } = "";
    public DateTime SubmittedAt { get; set; }
    public double TotalScore { get; set; }
    public double MaxScore { get; set; }
    public bool Late { get; set; }
    public DimensionScores Dimensions { get; set; } = new();
    public List<ItemResultDto> Items { get; set; } = new();

    [JsonIgnore]
    public double Percent => MaxScore <= 0 ? 0 : TotalScore / MaxScore * 100;

    [JsonIgnore]
    public string PercentText => $"{Percent:0.#}%";

    [JsonIgnore]
    public string ScoreText => $"{TotalScore:0.#} / {MaxScore:0.#}";
}

public sealed class SubmissionListItemDto
{
    public int StudentId { get; set; }
    public string StudentName { get; set; } = "";
    public string Phone { get; set; } = "";
    public bool Submitted { get; set; }
    public int? SubmissionId { get; set; }
    public double? Score { get; set; }
    public double MaxScore { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public bool Late { get; set; }
}

public sealed class StudentReportDto
{
    public int CompletedCount { get; set; }
    public double AveragePercent { get; set; }
    public double BestPercent { get; set; }
    public DimensionScores Dimensions { get; set; } = new();
    public List<SubmissionResultDto> Submissions { get; set; } = new();
}

public sealed class PracticeCatalogDto
{
    public List<PracticePaperDto> Papers { get; set; } = new();
    public List<PracticeTypeDto> Types { get; set; } = new();
}

public sealed class PracticePaperDto
{
    public string PaperId { get; set; } = "";
    public string PaperCode { get; set; } = "";
    public string PaperTitle { get; set; } = "";
    public string PaperTheme { get; set; } = "";
    public int QuestionCount { get; set; }
    public double TotalPoints { get; set; }

    [JsonIgnore]
    public string SummaryText => $"{QuestionCount} 题 · {TotalPoints:0.#} 分";
}

public sealed class PracticeTypeDto
{
    public string Type { get; set; } = "";
    public string Label { get; set; } = "";
    public int QuestionCount { get; set; }
    public double TotalPoints { get; set; }

    [JsonIgnore]
    public string SummaryText => $"{QuestionCount} 题 · {TotalPoints:0.#} 分";
}

public sealed class StartPracticeRequest
{
    public string PaperId { get; set; } = "";
    public string? Type { get; set; }
}

public sealed class PracticeSessionDto
{
    public string PaperId { get; set; } = "";
    public string? Type { get; set; }
    public string Title { get; set; } = "";
    /// <summary>练习不再下发题目内容，客户端按 PaperId 下载试卷包。</summary>
    public List<StudentQuestionDto> Questions { get; set; } = new();
    public List<string> QuestionIds { get; set; } = new();
    public long PackageSize { get; set; }
    public string PackageSha256 { get; set; } = "";

    /// <summary>
    /// 是否需要按 PaperId 下载试卷包。按题型专项练习是把题库里同类题目临时拼成一组，
    /// 没有对应的试卷实体，因此为 false，客户端应跳过下载、直接使用 Questions 作答。
    /// </summary>
    public bool RequiresPackage { get; set; } = true;
}

public sealed class SubmitPracticeRequest
{
    public string PaperId { get; set; } = "";
    public string? Type { get; set; }
    public List<AnswerInput> Answers { get; set; } = new();
}

public sealed class MistakeBookDto
{
    public int Total { get; set; }
    public List<MistakeItemDto> Items { get; set; } = new();
}

public sealed class MistakeItemDto
{
    public string QuestionId { get; set; } = "";
    public string SourceTitle { get; set; } = "";
    public DateTime OccurredAt { get; set; }
    public string Type { get; set; } = "";
    public string Question { get; set; } = "";
    public string? Passage { get; set; }
    public string? Script { get; set; }
    public string? ImageUrl { get; set; }
    public string? SampleAnswer { get; set; }
    public string? Explanation { get; set; }
    public string? Transcript { get; set; }
    public List<string> Options { get; set; } = new();
    public int? CorrectIndex { get; set; }
    public int? SelectedIndex { get; set; }
    public double Score { get; set; }
    public double MaxScore { get; set; }
    public List<string> Feedback { get; set; } = new();
    public List<string> MissingKeywords { get; set; } = new();
    public List<string> MissingWords { get; set; } = new();
    public int OccurrenceCount { get; set; } = 1;

    [JsonIgnore]
    public string TypeLabel => QuestionTypes.Label(Type);

    [JsonIgnore]
    public string ScoreText => $"{Score:0.#} / {MaxScore:0.#}";

    [JsonIgnore]
    public string OccurredText => OccurredAt.ToLocalTime().ToString("M月d日 HH:mm");

    [JsonIgnore]
    public string YourAnswerText
    {
        get
        {
            if (QuestionTypes.IsChoice(Type))
            {
                if (SelectedIndex is int selected && selected >= 0 && selected < 26)
                {
                    var letter = ((char)('A' + selected)).ToString();
                    return Options.Count > selected ? $"{letter}. {Options[selected]}" : letter;
                }

                return "未作答";
            }

            return string.IsNullOrWhiteSpace(Transcript) ? "未作答" : Transcript;
        }
    }

    [JsonIgnore]
    public string CorrectAnswerText
    {
        get
        {
            if (QuestionTypes.IsChoice(Type))
            {
                if (CorrectIndex is int correct && correct >= 0 && correct < 26)
                {
                    var letter = ((char)('A' + correct)).ToString();
                    return Options.Count > correct ? $"{letter}. {Options[correct]}" : letter;
                }

                return "";
            }

            return SampleAnswer ?? "";
        }
    }

    [JsonIgnore]
    public bool HasCorrectAnswer => !string.IsNullOrWhiteSpace(CorrectAnswerText);
}

public sealed class HomeworkAnalysisDto
{
    public int HomeworkId { get; set; }
    public string HomeworkTitle { get; set; } = "";
    public string ClassName { get; set; } = "";
    public int StudentCount { get; set; }
    public int SubmissionCount { get; set; }
    public double AveragePercent { get; set; }
    public double HighestPercent { get; set; }
    public double LowestPercent { get; set; }
    public List<QuestionAnalysisDto> Questions { get; set; } = new();
    public List<ScoreBucketDto> Distribution { get; set; } = new();

    [JsonIgnore]
    public double SubmitRate => StudentCount == 0 ? 0 : SubmissionCount / (double)StudentCount * 100;
}

public sealed class QuestionAnalysisDto
{
    public int Number { get; set; }
    public string QuestionId { get; set; } = "";
    public string Type { get; set; } = "";
    public string Question { get; set; } = "";
    public double Points { get; set; }
    public int AnsweredCount { get; set; }
    public double AverageScore { get; set; }
    public double AveragePercent { get; set; }
    public double? CorrectRate { get; set; }

    [JsonIgnore]
    public string TypeLabel => QuestionTypes.Label(Type);

    [JsonIgnore]
    public string PercentText => $"{AveragePercent:0.#}%";

    [JsonIgnore]
    public string CorrectRateText => CorrectRate.HasValue ? $"{CorrectRate.Value:0.#}%" : "—";
}

public sealed class ScoreBucketDto
{
    public string Label { get; set; } = "";
    public int Count { get; set; }
    public double Percent { get; set; }
}

public sealed class QuestionBankItemDto
{
    public string Id { get; set; } = "";
    public string PaperId { get; set; } = "";
    public string PaperCode { get; set; } = "";
    public string PaperTitle { get; set; } = "";
    public string PaperTheme { get; set; } = "";
    public string SectionId { get; set; } = "";
    public string SectionTitle { get; set; } = "";
    public string SectionType { get; set; } = "";
    public string SectionInstruction { get; set; } = "";
    public string Type { get; set; } = "";
    public double Points { get; set; }
    public string? Script { get; set; }
    public string Question { get; set; } = "";
    public string QuestionZh { get; set; } = "";
    public List<string> Options { get; set; } = new();
    public int? AnswerIndex { get; set; }
    public string? SampleAnswer { get; set; }
    public List<string> Keywords { get; set; } = new();
    public int PrepSeconds { get; set; }
    public int AnswerSeconds { get; set; }
    public string? Tips { get; set; }
    public string? Passage { get; set; }
    public string? Title { get; set; }
    public string? Topic { get; set; }
    public string? TopicZh { get; set; }
    public List<string> Prompts { get; set; } = new();
    public string? ScenarioZh { get; set; }
    public string? ScenarioEn { get; set; }
    public string? Explanation { get; set; }
    public string? ImageUrl { get; set; }
    public int SortOrder { get; set; }

    [JsonIgnore]
    public string TypeLabel => QuestionTypes.Label(Type);

    [JsonIgnore]
    public string DisplayTitle
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Question))
            {
                return Question;
            }

            if (!string.IsNullOrWhiteSpace(Title))
            {
                return Title!;
            }

            if (!string.IsNullOrWhiteSpace(Topic))
            {
                return Topic!;
            }

            return Id;
        }
    }

    [JsonIgnore]
    public string SourceText => $"{PaperCode} · {SectionTitle}";
}

public sealed class PaperSeed
{
    public string Id { get; set; } = "";
    public string Code { get; set; } = "";
    public string Title { get; set; } = "";
    public string Theme { get; set; } = "";
    public string Level { get; set; } = "";
    public string LevelKey { get; set; } = "";
    public int Duration { get; set; }
    public double TotalScore { get; set; }
    public string Description { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public List<SectionSeed> Sections { get; set; } = new();
}

public sealed class SectionSeed
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public string Title { get; set; } = "";
    public string ShortTitle { get; set; } = "";
    public string Instruction { get; set; } = "";
    public List<QuestionSeed> Questions { get; set; } = new();
}

public sealed class QuestionSeed
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    public double Points { get; set; }
    public string? Script { get; set; }
    public string? Question { get; set; }
    public string? QuestionZh { get; set; }
    public List<string>? Options { get; set; }
    public int? Answer { get; set; }
    public string? Explanation { get; set; }
    public string? SampleAnswer { get; set; }
    public List<string>? Keywords { get; set; }
    public int? PrepSeconds { get; set; }
    public int? AnswerSeconds { get; set; }
    public string? Tips { get; set; }
    public string? Passage { get; set; }
    public string? Title { get; set; }
    public string? Topic { get; set; }
    public string? TopicZh { get; set; }
    public List<string>? Prompts { get; set; }
    public string? ScenarioZh { get; set; }
    public string? ScenarioEn { get; set; }
    public string? ImageUrl { get; set; }
}

public sealed class ApiError
{
    public string Message { get; set; } = "";
}

public sealed class ImportResultDto
{
    public string Message { get; set; } = "";
    public int Count { get; set; }
    public int Total { get; set; }
}
