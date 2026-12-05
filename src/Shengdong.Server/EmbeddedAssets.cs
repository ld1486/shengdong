using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Shengdong.Server;

/// <summary>
/// 题库插图（<c>assets/xxx.png</c>）只存在于程序集嵌入资源里，磁盘上没有任何物理文件。
/// 正常流程是随试卷包一起打包下发，客户端从 zip 里解出来；但“按题型专项练习”是按题型
/// 从 7 套卷里抽题临时拼一组，没有对应的试卷实体，也就没有试卷包可下 —— 此时学生端拿到的
/// 仍是 <c>assets/xxx.png</c> 相对地址，请求必然 404。
///
/// 这不是小瑕疵：<c>picture</c> 题（35 道）的选项就是 5 张图，<c>describe</c> 题（7 道）
/// 是看图说话，取不到图学生根本无从作答。所以这里给嵌入图片开一个只读出口，
/// 由 <c>GET /m/assets/{name}</c> 反代出去。
/// </summary>
public static class EmbeddedAssets
{
    /// <summary>
    /// 文件名白名单，与试卷 ID 用同一套规则。名字来自题库 JSON（教师可导入），
    /// 属于不可信输入，且要拼进资源名查找里，必须挡掉路径分隔符与上跳。
    /// </summary>
    private static readonly Regex NamePattern = new("^[A-Za-z0-9._-]{1,64}$", RegexOptions.Compiled);

    /// <summary>
    /// 匹配嵌入资源名里的插图部分。资源名的目录段会把 <c>-</c> 换成 <c>_</c>、
    /// 分隔符换成 <c>.</c>，因此 <c>paper-assets/cc-01/x.png</c> 落成
    /// <c>...Data.paper_assets.cc_01.x.png</c>。两种写法都接受，免得依赖 MSBuild 的
    /// 资源命名细节（不同 SDK 版本对非法标识符字符的处理曾有过差异）。
    /// </summary>
    private static readonly Regex AssetResourcePattern =
        new(@"paper[-_]assets\.(.+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>图片一旦被读出来就常驻内存：全库只有两张图，合计约 300KB。</summary>
    private static readonly ConcurrentDictionary<string, byte[]> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>对外文件名（<c>pictures-ae.png</c>）→ 嵌入资源全名。</summary>
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Index = new(BuildIndex);

    /// <summary>判断文件名能否安全地当作嵌入资源名使用。</summary>
    public static bool IsSafeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !NamePattern.IsMatch(name))
        {
            return false;
        }

        // 白名单放行了点号，但连续点在某些平台上仍有目录语义，单独拒掉。
        return !name.Contains("..", StringComparison.Ordinal);
    }

    /// <summary>按对外文件名取图片字节；找不到返回 false（调用方回 404）。</summary>
    public static bool TryGet(string? name, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();

        if (!IsSafeName(name) || !Index.Value.TryGetValue(name!, out var resource))
        {
            return false;
        }

        if (Cache.TryGetValue(resource, out var cached))
        {
            bytes = cached;
            return true;
        }

        using var stream = typeof(EmbeddedAssets).Assembly.GetManifestResourceStream(resource);
        if (stream == null)
        {
            return false;
        }

        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        bytes = buffer.ToArray();
        Cache[resource] = bytes;
        return true;
    }

    /// <summary>
    /// 嵌入资源名形如 <c>Shengdong.Server.Data.paper_assets.cc_01.pictures-ae.png</c>
    /// —— 资源名把目录分隔符换成点，并把目录名里的连字符换成下划线（<c>paper-assets</c>
    /// 因此变成 <c>paper_assets</c>），所以标记要兼容两种写法。
    /// 文件名本身不含点，取末尾两段拼回来就是「名字 + 扩展名」。
    /// </summary>
    private static IReadOnlyDictionary<string, string> BuildIndex()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var resource in typeof(EmbeddedAssets).Assembly.GetManifestResourceNames())
        {
            var match = AssetResourcePattern.Match(resource);
            if (!match.Success)
            {
                continue;
            }

            var parts = match.Groups[1].Value.Split('.');
            if (parts.Length < 2)
            {
                continue;
            }

            var fileName = parts[^2] + "." + parts[^1];

            // 同名文件出现在多套卷里时取第一个即可：它们是同一张图。
            map.TryAdd(fileName, resource);
        }

        return map;
    }
}
