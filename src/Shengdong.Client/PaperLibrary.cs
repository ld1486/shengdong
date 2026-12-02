using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Shengdong.Shared;

namespace Shengdong.Client;

/// <summary>
/// 本地试卷仓库：题目不进程序、也不常驻内存，只有真正要做时
/// 才从服务器下载 zip、校验 SHA-256、解压到本机缓存，再读 paper.json。
/// </summary>
public static class PaperLibrary
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Shengdong",
        "papers");

    public static async Task<PaperPackageDto> EnsureAsync(
        PaperPackageInfoDto info,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        var directory = Path.Combine(Root, Sanitize(info.Id));
        var paperJson = Path.Combine(directory, "paper.json");
        var marker = Path.Combine(directory, ".sha256");

        if (File.Exists(paperJson) && File.Exists(marker))
        {
            try
            {
                if (string.Equals(File.ReadAllText(marker).Trim(), info.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    return Read(paperJson);
                }
            }
            catch
            {
                // 缓存坏了就重新下载。
            }
        }

        var bytes = await AppServices.Api.DownloadPaperPackageAsync(info.Id, progress, ct);
        var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(info.Sha256) &&
            !string.Equals(actual, info.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("试卷包校验失败，请检查网络后重试。");
        }

        Directory.CreateDirectory(Root);
        var temp = Path.Combine(Root, Sanitize(info.Id) + ".tmp");
        if (Directory.Exists(temp))
        {
            Directory.Delete(temp, true);
        }

        Directory.CreateDirectory(temp);
        using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
        {
            foreach (var entry in zip.Entries)
            {
                var relative = entry.FullName.Replace('\\', '/');
                if (relative.Contains("..", StringComparison.Ordinal) || relative.StartsWith('/'))
                {
                    throw new InvalidDataException("试卷包内容异常。");
                }

                var target = Path.GetFullPath(Path.Combine(temp, relative));
                if (!target.StartsWith(Path.GetFullPath(temp), StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("试卷包内容异常。");
                }

                if (entry.Name.Length == 0)
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, true);
            }
        }

        File.WriteAllText(Path.Combine(temp, ".sha256"), info.Sha256 ?? actual);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }

        Directory.Move(temp, directory);
        return Read(Path.Combine(directory, "paper.json"));
    }

    /// <summary>把包内相对路径（assets/xxx.png）解析成本机绝对地址；外部 URL 原样返回。</summary>
    public static string ResolveAsset(string paperId, string? imageUrl)
    {
        if (string.IsNullOrWhiteSpace(imageUrl))
        {
            return "";
        }

        if (imageUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) ||
            imageUrl.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            return imageUrl;
        }

        if (string.IsNullOrWhiteSpace(paperId))
        {
            return imageUrl;
        }

        var path = Path.Combine(Root, Sanitize(paperId), imageUrl.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(path) ? new Uri(path).AbsoluteUri : imageUrl;
    }

    /// <summary>把试卷包还原成答题窗口熟悉的结构，只保留老师布置到的题号。</summary>
    public static HomeworkDetailDto ToDetail(
        PaperPackageDto paper,
        HomeworkSummaryDto homework,
        IReadOnlyList<string> questionIds)
    {
        var wanted = new HashSet<string>(questionIds, StringComparer.Ordinal);
        var questions = new List<StudentQuestionDto>();

        foreach (var section in paper.Sections)
        {
            foreach (var question in section.Questions)
            {
                if (wanted.Count > 0 && !wanted.Contains(question.Id))
                {
                    continue;
                }

                questions.Add(new StudentQuestionDto
                {
                    Id = question.Id,
                    PaperId = paper.Id,
                    PaperTitle = paper.Title,
                    PaperTheme = paper.Theme,
                    SectionId = section.Id,
                    SectionTitle = section.Title,
                    Type = question.Type,
                    Title = question.Title ?? "",
                    Question = question.Question ?? "",
                    QuestionZh = question.QuestionZh ?? "",
                    Instructions = section.Instruction,
                    Points = question.Points,
                    Script = question.Script,
                    Options = question.Options,
                    Passage = question.Passage,
                    Topic = question.Topic,
                    TopicZh = question.TopicZh,
                    Prompts = question.Prompts,
                    ScenarioZh = question.ScenarioZh,
                    ScenarioEn = question.ScenarioEn,
                    ImageUrl = question.ImageUrl,
                    PrepSeconds = question.PrepSeconds is > 0 ? question.PrepSeconds.Value : DefaultPrepSeconds(question.Type),
                    AnswerSeconds = question.AnswerSeconds is > 0 ? question.AnswerSeconds.Value : DefaultAnswerSeconds(question.Type),
                    Tips = question.Tips
                });
            }
        }

        // 老作业可能还引用改版前的题号；一个都对不上时退回整卷，避免整份作业打不开。
        if (questions.Count == 0 && wanted.Count > 0)
        {
            return ToDetail(paper, homework, Array.Empty<string>());
        }

        return new HomeworkDetailDto
        {
            Homework = homework,
            Questions = questions,
            PaperId = paper.Id,
            PaperCode = paper.Code,
            QuestionIds = questionIds.ToList()
        };
    }

    public static int DefaultPrepSeconds(string type) => type switch
    {
        "read" => 30,
        "imitate" => 5,
        "topic" or "describe" => 120,
        "short" or "situational" => 5,
        _ => 3
    };

    public static int DefaultAnswerSeconds(string type) => type switch
    {
        "read" => 50,
        "imitate" => 15,
        "topic" or "describe" => 60,
        "short" or "situational" => 10,
        _ => 3
    };

    private static PaperPackageDto Read(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<PaperPackageDto>(json, JsonOptions)
               ?? throw new InvalidDataException("试卷包缺少 paper.json。");
    }

    private static string Sanitize(string value)
    {
        var chars = value.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray();
        return chars.Length == 0 ? "paper" : new string(chars);
    }
}
