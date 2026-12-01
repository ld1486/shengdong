using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Shengdong.Shared;

namespace Shengdong.Server;

/// <summary>
/// 试卷包：把整套题（含分节、图片地址、准备/作答时长）打成一个 zip。
/// 客户端只拿到「名称 + 大小 + 校验和」，下载解压后才能答题；
/// 包里已经去掉了标准答案与解析，本地看不到答案。
/// </summary>
public sealed class PaperPackageEntry
{
    public PaperPackageInfoDto Info { get; init; } = new();
    public string FilePath { get; init; } = "";
}

public static class PaperPackages
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    public static IReadOnlyList<PaperPackageEntry> All { get; private set; } = Array.Empty<PaperPackageEntry>();

    public static void Build(string directory, IReadOnlyList<PaperSeed> papers)
    {
        Directory.CreateDirectory(directory);
        var list = new List<PaperPackageEntry>();

        foreach (var paper in papers)
        {
            var dto = ToPackage(paper);
            var json = JsonSerializer.Serialize(dto, JsonOptions);
            var zipPath = Path.Combine(directory, paper.Id + ".zip");

            using (var stream = File.Create(zipPath))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("paper.json", CompressionLevel.Optimal);
                using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                {
                    writer.Write(json);
                }

                // 图片等素材跟着试卷一起打包，客户端解压后离线可用。
                foreach (var (name, bytes) in ReadAssets(paper.Id))
                {
                    var asset = zip.CreateEntry("assets/" + name, CompressionLevel.Optimal);
                    using var output = asset.Open();
                    output.Write(bytes);
                }
            }

            var info = new FileInfo(zipPath);
            using var read = File.OpenRead(zipPath);
            var hash = Convert.ToHexString(SHA256.HashData(read)).ToLowerInvariant();

            list.Add(new PaperPackageEntry
            {
                FilePath = zipPath,
                Info = new PaperPackageInfoDto
                {
                    Id = paper.Id,
                    Code = paper.Code,
                    Title = paper.Title,
                    Theme = paper.Theme,
                    Level = paper.Level,
                    Duration = paper.Duration,
                    TotalScore = paper.TotalScore,
                    QuestionCount = paper.Sections.Sum(section => section.Questions.Count),
                    Size = info.Length,
                    Sha256 = hash
                }
            });
        }

        All = list;
    }

    private static IEnumerable<(string Name, byte[] Bytes)> ReadAssets(string paperId)
    {
        var assembly = typeof(PaperPackages).Assembly;
        // 资源名会把目录里的连字符换成下划线：Data.paper-assets.cc-01 → Data.paper_assets.cc_01
        var marker = $".Data.paper_assets.{paperId.Replace('-', '_')}.";
        foreach (var resource in assembly.GetManifestResourceNames())
        {
            var index = resource.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                continue;
            }

            var name = resource[(index + marker.Length)..];
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            using var stream = assembly.GetManifestResourceStream(resource);
            if (stream == null)
            {
                continue;
            }

            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            yield return (name, buffer.ToArray());
        }
    }

    public static PaperPackageEntry? Find(string idOrCode)
    {
        return All.FirstOrDefault(entry =>
            string.Equals(entry.Info.Id, idOrCode, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(entry.Info.Code, idOrCode, StringComparison.OrdinalIgnoreCase));
    }

    private static PaperPackageDto ToPackage(PaperSeed paper)
    {
        return new PaperPackageDto
        {
            Id = paper.Id,
            Code = paper.Code,
            Title = paper.Title,
            Theme = paper.Theme,
            Level = paper.Level,
            Duration = paper.Duration,
            TotalScore = paper.TotalScore,
            Description = paper.Description,
            Sections = paper.Sections.Select(section => new PackageSectionDto
            {
                Id = section.Id,
                Type = section.Type,
                Title = section.Title,
                ShortTitle = section.ShortTitle,
                Instruction = section.Instruction,
                Questions = section.Questions.Select(question => new PackageQuestionDto
                {
                    Id = question.Id,
                    Type = question.Type,
                    Points = question.Points,
                    Script = question.Script,
                    Question = question.Question,
                    QuestionZh = question.QuestionZh,
                    Options = question.Options ?? new List<string>(),
                    PrepSeconds = question.PrepSeconds,
                    AnswerSeconds = question.AnswerSeconds,
                    Tips = question.Tips,
                    Passage = question.Passage,
                    Title = question.Title,
                    Topic = question.Topic,
                    TopicZh = question.TopicZh,
                    Prompts = question.Prompts ?? new List<string>(),
                    ScenarioZh = question.ScenarioZh,
                    ScenarioEn = question.ScenarioEn,
                    ImageUrl = question.ImageUrl
                }).ToList()
            }).ToList()
        };
    }
}
