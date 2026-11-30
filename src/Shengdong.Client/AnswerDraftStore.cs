using System.IO;
using System.Text.Json;

namespace Shengdong.Client;

public sealed class AnswerDraft
{
    public string Key { get; set; } = "";
    public DateTime SavedAt { get; set; }
    public List<AnswerDraftItem> Items { get; set; } = new();
}

public sealed class AnswerDraftItem
{
    public string QuestionId { get; set; } = "";
    public int? SelectedIndex { get; set; }
    public string Transcript { get; set; } = "";
    public int DurationMs { get; set; }
    public List<double> Levels { get; set; } = new();
    public double Confidence { get; set; }
    public string? FilePath { get; set; }
}

/// <summary>
/// 把答题进度保存在本机，学生中途关掉窗口后可以继续作答。
/// 草稿按“学生 + 作业/练习”隔离，避免公用电脑上互相覆盖。
/// </summary>
public static class AnswerDraftStore
{
    private static readonly object Sync = new();
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Shengdong",
        "drafts");

    public static AnswerDraft? Load(string key)
    {
        lock (Sync)
        {
            try
            {
                var path = PathFor(key);
                if (!File.Exists(path))
                {
                    return null;
                }

                var draft = JsonSerializer.Deserialize<AnswerDraft>(File.ReadAllText(path), Options);
                return draft is { Items.Count: > 0 } ? draft : null;
            }
            catch
            {
                return null;
            }
        }
    }

    public static void Save(AnswerDraft draft)
    {
        lock (Sync)
        {
            try
            {
                Directory.CreateDirectory(DirectoryPath);
                var path = PathFor(draft.Key);
                var tempPath = path + ".tmp";
                File.WriteAllText(tempPath, JsonSerializer.Serialize(draft, Options));
                File.Move(tempPath, path, true);
            }
            catch
            {
                // 草稿保存失败不影响正常答题。
            }
        }
    }

    public static void Delete(string key)
    {
        lock (Sync)
        {
            try
            {
                var path = PathFor(key);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // 忽略草稿清理失败。
            }
        }
    }

    private static string PathFor(string key)
    {
        var safe = new string(key.Select(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' ? ch : '_').ToArray());
        return Path.Combine(DirectoryPath, safe + ".json");
    }
}
