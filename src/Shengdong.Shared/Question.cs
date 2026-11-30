namespace Shengdong.Shared;

public static class QuestionTypes
{
    public const string Choice = "choice";
    public const string Short = "short";
    public const string Read = "read";
    public const string Situational = "situational";
    public const string Topic = "topic";
    public const string Reaction = "reaction";
    public const string Picture = "picture";
    public const string Dialogue = "dialogue";
    public const string Passage = "passage";
    public const string Imitate = "imitate";
    public const string Describe = "describe";

    public static bool IsChoice(string? type) => type is Choice or Reaction or Picture or Dialogue or Passage;

    public static bool IsReadAloud(string? type) => type is Read or Imitate;

    public static bool IsTopic(string? type) => type is Topic or Describe;

    /// <summary>错题本筛选用的四个大类。</summary>
    public static string Category(string? type) => type switch
    {
        Reaction or Picture or Dialogue or Passage or Choice => "choice",
        Imitate or Read => "read",
        Topic or Describe => "topic",
        _ => "answer"
    };

    public static string Label(string? type) => type switch
    {
        Choice => "听后选择",
        Short => "听后回答",
        Read => "篇章朗读",
        Situational => "情景问答",
        Topic => "话题表达",
        Reaction => "情景反应",
        Picture => "听句子选择图片",
        Dialogue => "对话理解",
        Passage => "短文理解",
        Imitate => "模仿朗读",
        Describe => "看图说话",
        _ => type ?? ""
    };
}

public sealed class Question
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
    public string QuestionText { get; set; } = "";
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
}
