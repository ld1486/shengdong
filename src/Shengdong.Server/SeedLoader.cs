using System.Security.Cryptography;
using System.Text.Json;
using Shengdong.Shared;

namespace Shengdong.Server;

public static class SeedLoader
{
    private static readonly string[] Resources =
    {
        "Shengdong.Server.Data.papers.json",
        "Shengdong.Server.Data.extra-papers.json"
    };

    /// <summary>内置题库内容的 SHA-256 指纹，用来判断是否需要重写数据库。</summary>
    public static string Fingerprint()
    {
        var assembly = typeof(SeedLoader).Assembly;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var resource in Resources)
        {
            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"内置题库 {resource} 未找到。");
            var buffer = new byte[64 * 1024];
            int read;
            while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                hash.AppendData(buffer, 0, read);
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static List<PaperSeed> LoadPapers()
    {
        var assembly = typeof(SeedLoader).Assembly;
        var papers = new List<PaperSeed>();
        foreach (var resource in Resources)
        {
            using var stream = assembly.GetManifestResourceStream(resource)
                ?? throw new InvalidOperationException($"内置题库 {resource} 未找到。");
            var items = JsonSerializer.Deserialize<List<PaperSeed>>(
                stream, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            if (items is { Count: > 0 })
            {
                papers.AddRange(items);
            }
        }

        if (papers.Count == 0)
        {
            throw new InvalidOperationException("内置题库为空。");
        }

        return papers;
    }
}
