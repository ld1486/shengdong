using System.Text.RegularExpressions;

namespace Shengdong.Shared;

public static class ScoringEngine
{
    // ------------------------------------------------------------------
    // 评分权重与阈值集中在此，便于按年级 / 题型 / 考试要求统一调优。
    // 修改这里即可全局生效，不用到各评分方法里翻魔法数字。
    // ------------------------------------------------------------------

    // 朗读题（read / imitate）综合分权重
    private const double ReadAccuracyWeight = 0.5;
    private const double ReadCompletenessWeight = 0.18;
    private const double ReadFluencyWeight = 0.2;
    private const double ReadPronunciationWeight = 0.12;

    // 短答 / 情景题（short / situational / 其它非话题题）各维度权重
    private const double ShortCoverageWeight = 44;
    private const double ShortRelevanceWeight = 16;
    private const double ShortCompletenessWeight = 14;
    private const double ShortFluencyWeight = 20;
    private const double ShortStructureWeight = 6;
    private const double ShortAccuracyCoverageWeight = 65;
    private const double ShortAccuracyRelevanceWeight = 35;
    private const double ShortPronunciationBase = 70;
    private const double ShortPronunciationConfidenceWeight = 0.22;
    private const double ShortPronunciationCoverageWeight = 8;
    private const int ShortTargetWords = 9;

    // 话题表达题（topic / describe）各维度权重
    private const double TopicCoverageWeight = 32;
    private const double TopicCompletenessWeight = 24;
    private const double TopicFluencyWeight = 22;
    private const double TopicStructureWeight = 12;
    private const double TopicAccuracyWeight = 10;
    private const double TopicAccuracyCoverageWeight = 55;
    private const double TopicAccuracyRelevanceWeight = 25;
    private const double TopicAccuracyVarietyWeight = 20; // 原 variety * 100 * 0.2
    private const double TopicPronunciationBase = 68;
    private const double TopicPronunciationConfidenceWeight = 0.24;
    private const double TopicPronunciationCoverageWeight = 8;
    private const int TopicTargetWords = 58;

    // 结构分（句数 / 连接词）
    private const double TopicStructureSentenceWeight = 14;
    private const double TopicStructureConnectorWeight = 10;
    private const double TopicStructureBase = 20;
    private const double ShortStructureSentenceWeight = 6;
    private const double ShortStructureConnectorWeight = 8;
    private const double ShortStructureBase = 55;

    // 语速（wpm）评分
    private const double DefaultTargetWpm = 120;
    private const double DefaultTolerance = 36;
    private const double ShortTargetWpm = 112;
    private const double ShortTolerance = 34;
    private const double TopicTargetWpm = 118;
    private const double TopicTolerance = 40;
    private const double SpeedInBandWeight = 8;
    private const double SpeedBelowBase = 60;
    private const double SpeedBelowWeight = 0.65;
    private const double SpeedAboveBase = 92;
    private const double SpeedAboveWeight = 0.55;
    private const double SpeedNoData = 28;

    // 流利度
    private const double MinDurationForWpm = 0.5;
    private const double FluencyActiveWeight = 120;
    private const double FluencySpeedMixWeight = 0.7;
    private const double FluencyActiveMixWeight = 0.3;
    private const double FluencyEmptyCap = 30;

    // 置信度 / 发音
    private const double ConfidenceThreshold = 0.12;
    private const double ConfidenceDefault = 82;
    private const double PronunciationAccuracyWeight = 0.78;
    private const double PronunciationConfidenceWeight = 0.22;

    // 空作答（无转写）兜底
    private const double TooShortThresholdSeconds = 1.2;
    private const double EmptyFluencyDefaultActive = 0.5;
    private const double EmptyFluencyActiveWeight = 75;
    private const double EmptyCompletenessMinDuration = 12;
    private const double EmptyCompletenessAnswerRatio = 0.55;
    private const double EmptyCompletenessWeight = 55;

    // 语音活跃度阈值
    private const double ActiveLevelThreshold = 0.055;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "a", "an", "the", "and", "or", "but", "so", "to", "of", "in", "on", "at", "for",
        "with", "from", "by", "as", "is", "are", "was", "were", "be", "been", "being",
        "am", "do", "does", "did", "have", "has", "had", "i", "you", "he", "she", "it",
        "we", "they", "my", "your", "his", "her", "its", "our", "their", "this", "that",
        "these", "those", "there", "here", "can", "could", "will", "would", "should",
        "may", "might", "must", "not", "no", "yes", "very", "also", "just", "about",
        "after", "before", "when", "what", "where", "why", "how", "who", "which", "than",
        "then", "them", "me", "us", "him", "one", "some", "any", "all", "more", "most"
    };

    private static readonly string[] Connectors =
    {
        "because", "although", "however", "also", "besides", "first", "second", "third",
        "finally", "for example", "in my opinion", "as a result", "on the other hand",
        "not only", "but also", "so that", "such as", "in addition", "therefore"
    };

    private static readonly Regex SentenceRegex = new(@"[.!?]+", RegexOptions.Compiled);
    private static readonly Regex NonWordRegex = new(@"[^a-z0-9'\s]", RegexOptions.Compiled);
    private static readonly Regex MultiSpaceRegex = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex ClockRegex = new(@"(\d):(\d{2})", RegexOptions.Compiled);

    // 连接词在每次评分时都要做归一化比对，启动时预处理一次即可。
    private static readonly string[] NormalizedConnectors = Connectors.Select(Normalize).ToArray();

    public static ItemResultDto Score(Question question, AnswerInput answer)
    {
        if (QuestionTypes.IsChoice(question.Type))
        {
            return ScoreChoice(question, answer);
        }

        if (QuestionTypes.IsReadAloud(question.Type))
        {
            return ScoreRead(question, answer);
        }

        return ScoreAnswer(question, answer, QuestionTypes.IsTopic(question.Type));
    }

    public static string Normalize(string? text)
    {
        var value = (text ?? "").ToLowerInvariant();
        value = value.Replace('’', '\'').Replace('‘', '\'');
        value = value.Replace('“', ' ').Replace('”', ' ');
        value = value.Replace("&", " and ");
        value = ClockRegex.Replace(value, "$1 $2");
        value = NonWordRegex.Replace(value, " ");
        value = MultiSpaceRegex.Replace(value, " ").Trim();
        return value;
    }

    public static List<string> Words(string? text)
    {
        var normalized = Normalize(text);
        return normalized.Length == 0
            ? new List<string>()
            : normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    public static List<string> ContentWords(string? text)
    {
        return Words(text).Where(word => !StopWords.Contains(word)).ToList();
    }

    public static int LcsLength(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count == 0 || b.Count == 0)
        {
            return 0;
        }

        var previous = new int[b.Count + 1];
        var current = new int[b.Count + 1];
        for (var i = 1; i <= a.Count; i++)
        {
            for (var j = 1; j <= b.Count; j++)
            {
                current[j] = a[i - 1] == b[j - 1]
                    ? previous[j - 1] + 1
                    : Math.Max(previous[j], current[j - 1]);
            }

            Array.Copy(current, previous, current.Length);
        }

        return previous[b.Count];
    }

    public static double Clamp(double value, double min, double max)
    {
        return Math.Max(min, Math.Min(max, value));
    }

    public static double Round1(double value)
    {
        return Math.Floor(value * 10 + 0.5) / 10;
    }

    private static ItemResultDto ScoreChoice(Question question, AnswerInput answer)
    {
        var correct = answer.SelectedIndex.HasValue && answer.SelectedIndex.Value == question.AnswerIndex;
        var feedback = new List<string>();
        if (correct)
        {
            feedback.Add("回答正确。");
        }
        else if (question.AnswerIndex.HasValue)
        {
            feedback.Add($"正确答案是 {OptionLetter(question.AnswerIndex.Value)}。");
        }

        return new ItemResultDto
        {
            QuestionId = question.Id,
            Question = question.QuestionText,
            Type = question.Type,
            Score = correct ? question.Points : 0,
            MaxScore = question.Points,
            Correct = correct,
            SelectedIndex = answer.SelectedIndex,
            CorrectIndex = question.AnswerIndex,
            Options = question.Options,
            Feedback = feedback,
            Explanation = question.Explanation,
            Script = question.Script,
            ImageUrl = question.ImageUrl
        };
    }

    private static ItemResultDto ScoreRead(Question question, AnswerInput answer)
    {
        var transcript = answer.Transcript ?? "";
        var actualWords = Words(transcript);
        if (actualWords.Count == 0)
        {
            return EmptyResult(question, answer);
        }

        var expectedWords = Words(question.Passage);
        var lcs = LcsLength(expectedWords, actualWords);
        var wordAccuracy = Clamp(lcs / (double)Math.Max(1, expectedWords.Count) * 100, 0, 100);
        var completeness = Clamp(actualWords.Count / (double)Math.Max(1, expectedWords.Count) * 100, 0, 100);
        var fluency = FluencyScore(answer, transcript, "read");
        var pronunciation = PronunciationScore(answer, wordAccuracy);
        var composite = wordAccuracy * ReadAccuracyWeight + completeness * ReadCompletenessWeight
            + fluency.Score * ReadFluencyWeight + pronunciation * ReadPronunciationWeight;
        var missingWords = MissingWordSamples(question.Passage, transcript);

        var metrics = new SpeakingMetrics
        {
            WordAccuracy = (int)Math.Round(wordAccuracy),
            Completeness = (int)Math.Round(completeness),
            Wpm = fluency.Wpm,
            WordCount = actualWords.Count,
            CoverageRatio = wordAccuracy / 100,
            MissingWords = missingWords,
            NoTranscript = false
        };

        return new ItemResultDto
        {
            QuestionId = question.Id,
            Question = string.IsNullOrWhiteSpace(question.Title) ? question.QuestionText : question.Title,
            Type = question.Type,
            Score = Round1(composite / 100 * question.Points),
            MaxScore = question.Points,
            Transcript = transcript,
            Feedback = SpeakingFeedback(question, metrics),
            MissingKeywords = new List<string>(),
            MissingWords = missingWords,
            SampleAnswer = question.SampleAnswer,
            Explanation = question.Explanation,
            Passage = question.Passage,
            Script = question.Script,
            ImageUrl = question.ImageUrl,
            WordCount = actualWords.Count,
            Wpm = fluency.Wpm,
            Coverage = wordAccuracy / 100,
            Dimensions = new DimensionScores
            {
                Accuracy = (int)Math.Round(wordAccuracy),
                Fluency = fluency.Score,
                Completeness = (int)Math.Round(completeness),
                Pronunciation = (int)Math.Round(pronunciation)
            }
        };
    }

    private static ItemResultDto ScoreAnswer(Question question, AnswerInput answer, bool isTopic)
    {
        var transcript = answer.Transcript ?? "";
        var actualWords = Words(transcript);
        if (actualWords.Count == 0)
        {
            return EmptyResult(question, answer);
        }

        var coverage = KeywordCoverage(question.Keywords, transcript);
        var relevance = OverlapRatio(question.SampleAnswer ?? "", transcript);
        var fluency = FluencyScore(answer, transcript, isTopic ? "topic" : question.Type);
        var confidence = ConfidenceScore(answer);
        var targetWords = isTopic ? TopicTargetWords : ShortTargetWords;
        var completeness = Clamp(actualWords.Count / (double)targetWords * 100, 0, 100);
        var variety = LexicalVariety(transcript);
        var structure = isTopic
            ? Clamp(SentenceCount(transcript) * TopicStructureSentenceWeight + ConnectorCount(transcript) * TopicStructureConnectorWeight + TopicStructureBase, 20, 100)
            : Clamp(ShortStructureBase + ConnectorCount(transcript) * ShortStructureConnectorWeight + Math.Min(SentenceCount(transcript), 3) * ShortStructureSentenceWeight, 45, 100);

        double accuracy;
        double pronunciation;
        double composite;

        if (isTopic)
        {
            accuracy = coverage.Ratio * TopicAccuracyCoverageWeight + relevance * TopicAccuracyRelevanceWeight + variety * TopicAccuracyVarietyWeight;
            pronunciation = Clamp(TopicPronunciationBase + confidence * TopicPronunciationConfidenceWeight + coverage.Ratio * TopicPronunciationCoverageWeight, 0, 100);
            composite = coverage.Ratio * TopicCoverageWeight + completeness * TopicCompletenessWeight + fluency.Score * TopicFluencyWeight + structure * TopicStructureWeight + accuracy * TopicAccuracyWeight;
        }
        else
        {
            accuracy = coverage.Ratio * ShortAccuracyCoverageWeight + relevance * ShortAccuracyRelevanceWeight;
            pronunciation = Clamp(ShortPronunciationBase + confidence * ShortPronunciationConfidenceWeight + coverage.Ratio * ShortPronunciationCoverageWeight, 0, 100);
            composite = coverage.Ratio * ShortCoverageWeight + relevance * ShortRelevanceWeight + completeness * ShortCompletenessWeight + fluency.Score * ShortFluencyWeight + structure * ShortStructureWeight;
        }

        var metrics = new SpeakingMetrics
        {
            CoverageRatio = coverage.Ratio,
            Wpm = fluency.Wpm,
            WordCount = actualWords.Count,
            StructureScore = structure,
            MissingKeywords = coverage.Missing,
            NoTranscript = false
        };

        var result = new ItemResultDto
        {
            QuestionId = question.Id,
            Question = isTopic && !string.IsNullOrWhiteSpace(question.Topic)
                ? question.Topic!
                : question.QuestionText,
            Type = question.Type,
            Score = Round1(Clamp(composite, 0, 100) / 100 * question.Points),
            MaxScore = question.Points,
            Transcript = transcript,
            Feedback = SpeakingFeedback(question, metrics),
            MissingKeywords = coverage.Missing,
            MissingWords = new List<string>(),
            SampleAnswer = question.SampleAnswer,
            Explanation = question.Explanation,
            Passage = question.Passage,
            Script = question.Script,
            ImageUrl = question.ImageUrl,
            WordCount = actualWords.Count,
            Wpm = fluency.Wpm,
            Coverage = coverage.Ratio,
            Dimensions = new DimensionScores
            {
                Accuracy = (int)Math.Round(accuracy),
                Fluency = fluency.Score,
                Completeness = (int)Math.Round(completeness),
                Pronunciation = (int)Math.Round(pronunciation)
            }
        };

        return result;
    }

    private static ItemResultDto EmptyResult(Question question, AnswerInput answer)
    {
        var durationSec = Math.Max(0, answer.DurationMs / 1000.0);
        var isTooShort = durationSec < TooShortThresholdSeconds;
        var active = ActiveRatio(answer);
        var fluency = isTooShort
            ? 0
            : Clamp(Math.Round((active ?? EmptyFluencyDefaultActive) * EmptyFluencyActiveWeight), 0, 72);
        var completeness = isTooShort
            ? 0
            : Clamp(Math.Round(durationSec / Math.Max(EmptyCompletenessMinDuration, question.AnswerSeconds * EmptyCompletenessAnswerRatio) * EmptyCompletenessWeight), 0, 60);
        var feedback = isTooShort
            ? "作答时间过短，没有形成有效录音。请重新作答，并在提示音后开始说话。"
            : "没有获取到可用的语音转写。录音已保存，但本题无法进行内容评分。建议检查麦克风和英语语音识别引擎后重试。";

        return new ItemResultDto
        {
            QuestionId = question.Id,
            Question = question.Type switch
            {
                _ when QuestionTypes.IsReadAloud(question.Type) => question.Title ?? question.QuestionText,
                _ when QuestionTypes.IsTopic(question.Type) => question.Topic ?? question.QuestionText,
                _ => question.QuestionText
            },
            Type = question.Type,
            Score = Round1((fluency * 0.5 + completeness * 0.5) / 100 * question.Points),
            MaxScore = question.Points,
            Transcript = "",
            Feedback = new List<string> { feedback },
            MissingKeywords = new List<string>(),
            MissingWords = new List<string>(),
            SampleAnswer = question.SampleAnswer,
            Explanation = question.Explanation,
            Passage = question.Passage,
            Script = question.Script,
            ImageUrl = question.ImageUrl,
            WordCount = 0,
            Wpm = 0,
            Coverage = 0,
            Dimensions = new DimensionScores
            {
                Accuracy = 0,
                Fluency = (int)fluency,
                Completeness = (int)completeness,
                Pronunciation = 0
            }
        };
    }

    private static List<string> SpeakingFeedback(Question question, SpeakingMetrics metrics)
    {
        var messages = new List<string>();
        var coverage = metrics.CoverageRatio;
        var wpm = metrics.Wpm;
        var wordCount = metrics.WordCount;

        if (metrics.NoTranscript)
        {
            messages.Add("没有获取到语音转写，本题评分主要参考录音时长与语音活跃度。建议检查麦克风权限后重试。");
        }

        if (QuestionTypes.IsReadAloud(question.Type))
        {
            if (metrics.WordAccuracy >= 90)
            {
                messages.Add("朗读完整，绝大多数内容都被清晰识别。");
            }
            else if (metrics.WordAccuracy >= 72)
            {
                messages.Add("整体完成度不错，个别单词可能漏读或发音不够清晰。");
            }
            else
            {
                messages.Add("部分句子没有被完整识别，可以放慢速度并注意单词重音。");
            }

            if (wpm > 0 && wpm < 75)
            {
                messages.Add("语速偏慢，试着按意群连读，减少逐词停顿。");
            }
            else if (wpm > 175)
            {
                messages.Add("语速偏快，适当放慢才能让重音和句末语调更清楚。");
            }

            if (metrics.MissingWords.Count > 0)
            {
                messages.Add($"可以重点跟读：{string.Join("、", metrics.MissingWords.Take(6))}。");
            }
        }
        else
        {
            if (coverage >= 0.85)
            {
                messages.Add("关键信息覆盖完整，回答切题。");
            }
            else if (coverage >= 0.55)
            {
                messages.Add("回答了主要信息，还可以补充一两个关键细节。");
            }
            else
            {
                messages.Add("关键信息覆盖不足，建议先直接回答核心问题，再补充理由。");
            }

            if (wordCount > 0 && wordCount < 6)
            {
                messages.Add("回答略短，尝试用完整句子并增加一个细节。");
            }

            if (wpm > 0 && wpm < 65)
            {
                messages.Add("表达中停顿较多，可以先用短句把意思说连贯。");
            }
            else if (wpm > 180)
            {
                messages.Add("语速偏快，注意句末停顿和清晰度。");
            }

            if (QuestionTypes.IsTopic(question.Type) && metrics.StructureScore < 60)
            {
                messages.Add("话题表达的结构还可以更清楚，试试“观点—例子—总结”的顺序。");
            }

            if (metrics.MissingKeywords.Count > 0)
            {
                messages.Add($"可补充这些关键词：{string.Join("、", metrics.MissingKeywords.Take(5))}。");
            }
        }

        if (messages.Count == 0)
        {
            messages.Add("完成度不错，继续保持自然、连贯的表达。");
        }

        return messages;
    }

    private static KeywordResult KeywordCoverage(IReadOnlyList<string> keywords, string transcript)
    {
        if (keywords.Count == 0)
        {
            return new KeywordResult { Ratio = 1 };
        }

        var haystack = $" {Normalize(transcript)} ";
        var hits = new List<string>();
        var missing = new List<string>();
        foreach (var keyword in keywords)
        {
            var variants = keyword.Split('|', StringSplitOptions.RemoveEmptyEntries)
                .Select(Normalize)
                .Where(value => value.Length > 0)
                .ToList();
            var found = variants.Any(variant => haystack.Contains($" {variant} ", StringComparison.Ordinal));
            if (found)
            {
                hits.Add(keyword);
            }
            else
            {
                missing.Add(keyword.Split('|')[0]);
            }
        }

        return new KeywordResult
        {
            Ratio = hits.Count / (double)keywords.Count,
            Hits = hits,
            Missing = missing
        };
    }

    private static double OverlapRatio(string expected, string actual)
    {
        var expectedSet = new HashSet<string>(ContentWords(expected));
        var actualSet = new HashSet<string>(ContentWords(actual));
        if (expectedSet.Count == 0)
        {
            return 0;
        }

        var overlap = expectedSet.Count(word => actualSet.Contains(word));
        return overlap / (double)expectedSet.Count;
    }

    private static double SpeedScore(double wpm, string taskType)
    {
        if (double.IsNaN(wpm) || double.IsInfinity(wpm) || wpm <= 0)
        {
            return SpeedNoData;
        }

        var target = DefaultTargetWpm;
        var tolerance = DefaultTolerance;
        if (taskType is "short" or "situational")
        {
            target = ShortTargetWpm;
            tolerance = ShortTolerance;
        }
        else if (taskType == "topic")
        {
            target = TopicTargetWpm;
            tolerance = TopicTolerance;
        }

        var distance = Math.Abs(wpm - target);
        if (distance <= tolerance)
        {
            return 100 - distance / tolerance * SpeedInBandWeight;
        }

        return wpm < target - tolerance
            ? Clamp(SpeedBelowBase - (target - tolerance - wpm) * SpeedBelowWeight, 32, 92)
            : Clamp(SpeedAboveBase - (wpm - target - tolerance) * SpeedAboveWeight, 38, 92);
    }

    private static double? ActiveRatio(AnswerInput answer)
    {
        var levels = answer.Levels;
        if (levels.Count < 6)
        {
            return null;
        }

        var active = levels.Count(level => level > ActiveLevelThreshold);
        return active / (double)levels.Count;
    }

    private static FluencyResult FluencyScore(AnswerInput answer, string transcript, string taskType)
    {
        var wordCount = Words(transcript).Count;
        var durationSec = Math.Max(MinDurationForWpm, answer.DurationMs / 1000.0);
        var wpm = wordCount / durationSec * 60;
        var score = SpeedScore(wpm, taskType);
        var active = ActiveRatio(answer);
        if (active.HasValue)
        {
            var activeScore = Clamp(active.Value * FluencyActiveWeight, 42, 100);
            score = score * FluencySpeedMixWeight + activeScore * FluencyActiveMixWeight;
        }

        if (wordCount == 0)
        {
            score = Math.Min(score, FluencyEmptyCap);
        }

        return new FluencyResult
        {
            Score = (int)Clamp(Math.Round(score), 0, 100),
            Wpm = (int)Math.Round(wpm)
        };
    }

    private static double ConfidenceScore(AnswerInput answer)
    {
        return answer.Confidence > ConfidenceThreshold ? Clamp(answer.Confidence * 100, 0, 100) : ConfidenceDefault;
    }

    private static double PronunciationScore(AnswerInput answer, double accuracy)
    {
        var confidence = ConfidenceScore(answer);
        return Clamp(Math.Round(accuracy * PronunciationAccuracyWeight + confidence * PronunciationConfidenceWeight), 0, 100);
    }

    private static int SentenceCount(string? text)
    {
        var value = (text ?? "").Trim();
        if (value.Length == 0)
        {
            return 0;
        }

        return Math.Max(1, SentenceRegex.Matches(value).Count);
    }

    private static double LexicalVariety(string? text)
    {
        var tokens = Words(text);
        if (tokens.Count == 0)
        {
            return 0;
        }

        return new HashSet<string>(tokens).Count / (double)tokens.Count;
    }

    private static int ConnectorCount(string? text)
    {
        var normalized = $" {Normalize(text)} ";
        return NormalizedConnectors.Count(connector => normalized.Contains($" {connector} ", StringComparison.Ordinal));
    }

    private static List<string> MissingWordSamples(string? expected, string? actual, int limit = 7)
    {
        var actualSet = new HashSet<string>(Words(actual));
        var seen = new HashSet<string>();
        var missing = new List<string>();
        foreach (var word in Words(expected))
        {
            if (StopWords.Contains(word) || actualSet.Contains(word) || seen.Contains(word))
            {
                continue;
            }

            seen.Add(word);
            if (missing.Count < limit)
            {
                missing.Add(word);
            }
        }

        return missing;
    }

    private static string OptionLetter(int index)
    {
        return index is >= 0 and < 26 ? ((char)('A' + index)).ToString() : "?";
    }

    private sealed class SpeakingMetrics
    {
        public double CoverageRatio { get; set; }
        public int Wpm { get; set; }
        public int WordCount { get; set; }
        public double StructureScore { get; set; }
        public List<string> MissingKeywords { get; set; } = new();
        public List<string> MissingWords { get; set; } = new();
        public bool NoTranscript { get; set; }
        public int WordAccuracy { get; set; }
        public int Completeness { get; set; }
    }

    private sealed class KeywordResult
    {
        public double Ratio { get; set; }
        public List<string> Hits { get; set; } = new();
        public List<string> Missing { get; set; } = new();
    }

    private sealed class FluencyResult
    {
        public int Score { get; set; }
        public int Wpm { get; set; }
    }
}
