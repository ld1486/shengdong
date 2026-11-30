using System.IO;
using System.Globalization;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Text.RegularExpressions;

namespace Shengdong.Client.Audio;

public sealed class SpeechRecognitionResult
{
    public bool RecognizerAvailable { get; set; }
    public string Transcript { get; set; } = "";
    public double Confidence { get; set; }
    public string? Error { get; set; }
}

public static class SpeechService
{
    private static readonly Lazy<RecognizerInfo?> EnglishRecognizer = new(FindEnglishRecognizer);
    private static readonly Regex SpeakerPrefix = new(@"^[A-Za-z]{1,3}\s*:\s*", RegexOptions.Compiled);

    public static bool HasEnglishRecognizer => EnglishRecognizer.Value != null;

    public static string PrepareScript(string? script)
    {
        if (string.IsNullOrWhiteSpace(script))
        {
            return "";
        }

        var lines = script
            .Replace("\r", "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => SpeakerPrefix.Replace(line.Trim(), ""))
            .Where(line => line.Length > 0);
        return string.Join("  ", lines);
    }

    public static async Task SpeakAsync(string? text, CancellationToken ct = default, int rate = 0)
    {
        var content = (text ?? "").Trim();
        if (content.Length == 0)
        {
            return;
        }

        using var synthesizer = new SpeechSynthesizer
        {
            Rate = Math.Clamp(rate, -10, 10),
            Volume = 100
        };

        try
        {
            var voice = synthesizer.GetInstalledVoices()
                .Where(item => item.Enabled)
                .Select(item => item.VoiceInfo)
                .FirstOrDefault(info =>
                    info.Culture?.Name?.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true);
            if (voice != null && !string.IsNullOrEmpty(voice.Name))
            {
                synthesizer.SelectVoice(voice.Name);
            }
        }
        catch
        {
            // 没有英文语音时使用系统默认语音。
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        synthesizer.SpeakCompleted += (_, args) =>
        {
            if (args.Error != null)
            {
                completion.TrySetException(args.Error);
            }
            else
            {
                completion.TrySetResult(true);
            }
        };

        using var registration = ct.Register(() =>
        {
            try
            {
                synthesizer.SpeakAsyncCancelAll();
            }
            catch
            {
                // 取消语音时忽略合成器状态错误。
            }

            completion.TrySetCanceled(ct);
        });

        synthesizer.SpeakAsync(content);
        await completion.Task;
    }

    public static Task<SpeechRecognitionResult> RecognizeAsync(string wavPath)
    {
        return Task.Run(() =>
        {
            var info = EnglishRecognizer.Value;
            if (info == null)
            {
                return new SpeechRecognitionResult
                {
                    RecognizerAvailable = false,
                    Error = "本机未安装英语语音识别引擎，本题将按录音完整度评分。"
                };
            }

            if (!File.Exists(wavPath))
            {
                return new SpeechRecognitionResult
                {
                    RecognizerAvailable = true,
                    Error = "录音文件不存在。"
                };
            }

            try
            {
                using var engine = new SpeechRecognitionEngine(info);
                engine.LoadGrammar(new DictationGrammar());
                engine.SetInputToWaveFile(wavPath);
                var pieces = new List<string>();
                var confidences = new List<double>();
                while (true)
                {
                    var result = engine.Recognize();
                    if (result == null)
                    {
                        break;
                    }

                    if (!string.IsNullOrWhiteSpace(result.Text))
                    {
                        pieces.Add(result.Text.Trim());
                        confidences.Add(result.Confidence);
                    }
                }

                return new SpeechRecognitionResult
                {
                    RecognizerAvailable = true,
                    Transcript = string.Join(" ", pieces),
                    Confidence = confidences.Count == 0 ? 0 : confidences.Average()
                };
            }
            catch (Exception ex)
            {
                return new SpeechRecognitionResult
                {
                    RecognizerAvailable = true,
                    Error = $"语音识别失败：{ex.Message}"
                };
            }
        });
    }

    private static RecognizerInfo? FindEnglishRecognizer()
    {
        try
        {
            return SpeechRecognitionEngine.InstalledRecognizers()
                .FirstOrDefault(info => info.Culture.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    public static string DescribeRecognizer()
    {
        var info = EnglishRecognizer.Value;
        return info == null
            ? "未检测到英语语音识别引擎"
            : $"{info.Culture.DisplayName} · {info.Name}";
    }

    public static string CultureName(CultureInfo culture)
    {
        return culture.Name;
    }
}
