using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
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

    /// <summary>
    /// 试卷 ID 的字符白名单。题库是教师通过 <c>POST /api/questions/import</c> 上传的，
    /// ID 完全来自请求体，必须当成不可信输入；否则 <c>..\..\..\evil</c> 这类 ID
    /// 拼进 <see cref="Path.Combine(string, string)"/> 后会把 zip 写到包目录之外。
    /// </summary>
    private static readonly Regex PackageIdPattern = new("^[A-Za-z0-9._-]{1,64}$", RegexOptions.Compiled);

    /// <summary>试卷 ID 不合法时给教师看的统一提示，接口层与打包层共用同一句话。</summary>
    public const string InvalidPaperIdMessage = "试卷 ID 只能包含字母、数字、点、下划线和短横线。";

    public static IReadOnlyList<PaperPackageEntry> All { get; private set; } = Array.Empty<PaperPackageEntry>();

    public static string? Directory { get; private set; }

    /// <summary>判断试卷 ID 能否安全地当作文件名使用。</summary>
    public static bool IsSafePaperId(string? paperId)
    {
        if (string.IsNullOrWhiteSpace(paperId))
        {
            return false;
        }

        if (!PackageIdPattern.IsMatch(paperId))
        {
            return false;
        }

        // "." 与 ".." 本身能过字符白名单，但语义上是当前目录/上级目录，单独拒掉。
        if (paperId.Trim('.').Length == 0)
        {
            return false;
        }

        // 再挡一次连续点，防止个别文件系统归一化 "a..b" 时把它当上级目录。
        return !paperId.Contains("..", StringComparison.Ordinal);
    }

    /// <summary>
    /// 把试卷 ID 解析成包文件的绝对路径。两道关：先按字符白名单校验 ID，
    /// 再把路径归一化后做一次目录边界检查（兼顾大小写、符号链接、8.3 短名等平台差异）。
    /// ID 不合法时抛 <see cref="ArgumentException"/>，由调用方决定返回 400 还是跳过该卷。
    /// </summary>
    public static string ResolvePackagePath(string directory, string paperId)
    {
        if (!IsSafePaperId(paperId))
        {
            throw new ArgumentException(InvalidPaperIdMessage, nameof(paperId));
        }

        var root = Path.GetFullPath(directory);
        var full = Path.GetFullPath(Path.Combine(root, paperId + ".zip"));

        // Windows 路径大小写不敏感，用 OrdinalIgnoreCase 比较；
        // 末尾必须带目录分隔符，否则 C:\a\packages-evil 会被误判成在 C:\a\packages 之下。
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;

        if (!full.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(InvalidPaperIdMessage, nameof(paperId));
        }

        return full;
    }

    /// <summary>
    /// 生成全部试卷包。<paramref name="rebuild"/> 为 false 时，题库未变、zip 已存在就直接复用，
    /// 只读取大小与 SHA-256，避免每次重启都重新打包写盘。
    /// </summary>
    public static void Build(string directory, IReadOnlyList<PaperSeed> papers, bool rebuild)
    {
        Directory = directory;
        System.IO.Directory.CreateDirectory(directory);
        var list = new List<PaperPackageEntry>();

        foreach (var paper in papers)
        {
            // 内置题库的 ID 是可信的，但打包路径统一走 ResolvePackagePath，
            // 避免以后有人从数据库或导入接口间接把不可信 ID 喂进来。
            string zipPath;
            try
            {
                zipPath = ResolvePackagePath(directory, paper.Id);
            }
            catch (ArgumentException)
            {
                Console.Error.WriteLine($"跳过非法试卷 ID：{paper.Id}");
                continue;
            }

            if (!rebuild && File.Exists(zipPath))
            {
                var existing = new FileInfo(zipPath);
                using var read = File.OpenRead(zipPath);
                var hash = Convert.ToHexString(SHA256.HashData(read)).ToLowerInvariant();
                list.Add(new PaperPackageEntry
                {
                    FilePath = zipPath,
                    Info = BuildInfo(paper, existing.Length, hash)
                });
                continue;
            }

            var dto = ToPackage(paper);
            var json = JsonSerializer.Serialize(dto, JsonOptions);

            using (var stream = File.Create(zipPath))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("paper.json", CompressionLevel.Optimal);
                using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                {
                    writer.Write(json);
                }

                // 图片等素材跟着试卷一起打包，客户端解压后离线可用。
                foreach (var (name, bytes) in ReadAssets(paper))
                {
                    var asset = zip.CreateEntry("assets/" + name, CompressionLevel.Optimal);
                    using var output = asset.Open();
                    output.Write(bytes);
                }
            }

            var info = new FileInfo(zipPath);
            using var readBack = File.OpenRead(zipPath);
            var newHash = Convert.ToHexString(SHA256.HashData(readBack)).ToLowerInvariant();

            list.Add(new PaperPackageEntry
            {
                FilePath = zipPath,
                Info = BuildInfo(paper, info.Length, newHash)
            });
        }

        All = list;
    }

    private static PaperPackageInfoDto BuildInfo(PaperSeed paper, long size, string sha256)
    {
        return new PaperPackageInfoDto
        {
            Id = paper.Id,
            Code = paper.Code,
            Title = paper.Title,
            Theme = paper.Theme,
            Level = paper.Level,
            Duration = paper.Duration,
            TotalScore = paper.TotalScore,
            QuestionCount = paper.Sections.Sum(section => section.Questions.Count),
            Size = size,
            Sha256 = sha256
        };
    }

    /// <summary>把试卷引用到的 assets/xxx.png 从嵌入资源里取出（多套卷可以共用同一批图片）。</summary>
    private static IEnumerable<(string Name, byte[] Bytes)> ReadAssets(PaperSeed paper)
    {
        var needed = paper.Sections
            .SelectMany(section => section.Questions)
            .Select(question => question.ImageUrl)
            .Where(url => !string.IsNullOrWhiteSpace(url) && url.StartsWith("assets/", StringComparison.OrdinalIgnoreCase))
            .Select(url => url!["assets/".Length..])
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var assembly = typeof(PaperPackages).Assembly;
        var resources = assembly.GetManifestResourceNames();

        foreach (var name in needed)
        {
            var resource = resources.FirstOrDefault(item =>
                item.EndsWith("." + name, StringComparison.OrdinalIgnoreCase));
            if (resource == null)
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

    /// <summary>
    /// 教师导入新卷后补生成试卷包，不影响已有包。
    /// 非法试卷 ID 会被跳过（接口层已经先返回 400，这里是兜底）。
    /// </summary>
    public static void Upsert(string directory, IReadOnlyList<PaperSeed> papers)
    {
        Directory = directory;
        System.IO.Directory.CreateDirectory(directory);
        var list = All.ToList();

        foreach (var paper in papers)
        {
            string zipPath;
            try
            {
                zipPath = ResolvePackagePath(directory, paper.Id);
            }
            catch (ArgumentException)
            {
                Console.Error.WriteLine($"跳过非法试卷 ID：{paper.Id}");
                continue;
            }

            var dto = ToPackage(paper);
            var json = JsonSerializer.Serialize(dto, JsonOptions);

            using (var stream = File.Create(zipPath))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("paper.json", CompressionLevel.Optimal);
                using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                {
                    writer.Write(json);
                }

                foreach (var (name, bytes) in ReadAssets(paper))
                {
                    var asset = zip.CreateEntry("assets/" + name, CompressionLevel.Optimal);
                    using var output = asset.Open();
                    output.Write(bytes);
                }
            }

            var info = new FileInfo(zipPath);
            using var read = File.OpenRead(zipPath);
            var hash = Convert.ToHexString(SHA256.HashData(read)).ToLowerInvariant();

            list.RemoveAll(item => string.Equals(item.Info.Id, paper.Id, StringComparison.OrdinalIgnoreCase));
            list.Add(new PaperPackageEntry
            {
                FilePath = zipPath,
                Info = BuildInfo(paper, info.Length, hash)
            });
        }

        All = list;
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
