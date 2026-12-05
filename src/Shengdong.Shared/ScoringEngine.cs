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

    // 口头表达题（short / situational / topic / describe）的评分骨架：
    //   综合分 = 表达力(delivery) × 内容闸门(content gate) × 复读惩罚
    // 之所以用乘法而不是把「内容」当成一个加权分量，是因为加法模型下
    // 「说得很流利但完全离题」仍然能靠流利度+结构拿到 50% 以上。
    // 乘法闸门让「离题」直接压低整体得分，而「切题但简短」只损失一部分。
    private const double TopicContentFloor = 0.35;
    private const double ShortContentFloor = 0.40;

    // 表达力内部权重（各自归一化到 1）
    private const double TopicDeliveryCompletenessWeight = 0.42;
    private const double TopicDeliveryFluencyWeight = 0.38;
    private const double TopicDeliveryStructureWeight = 0.20;
    private const double ShortDeliveryCompletenessWeight = 0.35;
    private const double ShortDeliveryFluencyWeight = 0.45;
    private const double ShortDeliveryStructureWeight = 0.20;

    // 完整度：词数达标只解释其中一部分，其余看要点覆盖。
    // 只按词数算会让「背一段无关的话凑满字数」拿满分。
    private const double TopicCompletenessWordMix = 0.55;
    private const double ShortCompletenessWordMix = 0.50;

    // 内容相关性：关键词覆盖与参考答案重合度按此比例合成（两者都有时才混合）
    private const double KeywordContentBlendWeight = 0.6;
    private const double SampleContentBlendWeight = 0.4;

    // Accuracy 维度的展示口径
    private const double AccuracyContentWeight = 0.8;
    private const double AccuracyVarietyWeight = 0.2;

    // 没有配置任何参考要点 / 参考答案时，内容无法核对：允许给分但封顶，
    // 避免「无参考题」变成送分题。
    private const double UnverifiedSpeakingCap = 72;

    // 复读惩罚：把同一两句话重复多遍凑时长不是有效作答。
    // 惩罚值 = 0.35 + 0.65 × 不重复句占比，最低压到 0.35。
    private const double RepetitionFloor = 0.35;

    private const double ShortPronunciationBase = 70;
    private const double ShortPronunciationConfidenceWeight = 0.22;
    private const double ShortPronunciationCoverageWeight = 8;
    private const int ShortTargetWords = 9;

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
    // 带外衰减的下限。旧实现里带内最低 92、带外却从 60 起算，
    // 语速只要跌破容差下界（120-36=84 wpm）分数就从 92 断崖到 60，
    // 学生语速稍慢就丢一大截分。现在改成从 92 连续衰减到下限。
    private const double SpeedBelowFloor = 40;
    private const double SpeedAboveFloor = 45;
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

    // 空作答（无转写）兜底：分数直接为 0，这里只保留判定"录音是不是根本没形成"的阈值。
    private const double TooShortThresholdSeconds = 1.2;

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
        if (actualWords.Count == 0 || IsTooShortToCount(answer))
        {
            return EmptyResult(question, answer);
        }

        // 朗读题（read）的 passage 与示范音 script 内容一致；跟读题（imitate）
        // 只有一句 script、没有 passage。旧实现一律取 passage，imitate 的
        // 比对基准就是空的，分母被兜成 1，于是逐字完美朗读也只拿 0 分。
        // 这里按 passage → script → 题干 的顺序取第一个非空基准。
        var reference = FirstNonEmpty(question.Passage, question.Script, question.QuestionText);
        var expectedWords = Words(reference);
        var fluency = FluencyScore(answer, transcript, "read");
        var missingWords = MissingWordSamples(reference, transcript);

        double wordAccuracy;
        double completeness;
        var hasReference = expectedWords.Count > 0;
        if (hasReference)
        {
            var lcs = LcsLength(expectedWords, actualWords);
            wordAccuracy = Clamp(lcs / (double)expectedWords.Count * 100, 0, 100);
            completeness = Clamp(actualWords.Count / (double)expectedWords.Count * 100, 0, 100);
        }
        else
        {
            // 题库若没有提供任何比对文本，内容无从核对，不能当作读对了给满分。
            wordAccuracy = 0;
            completeness = Clamp(actualWords.Count / (double)Math.Max(1, question.AnswerSeconds) * 100, 0, 100);
        }

        var pronunciation = PronunciationScore(answer, wordAccuracy);
        var composite = wordAccuracy * ReadAccuracyWeight + completeness * ReadCompletenessWeight
            + fluency.Score * ReadFluencyWeight + pronunciation * ReadPronunciationWeight;
        if (!hasReference)
        {
            composite = Math.Min(composite, UnverifiedSpeakingCap);
        }

        var metrics = new SpeakingMetrics
        {
            WordAccuracy = (int)Math.Round(wordAccuracy),
            Completeness = (int)Math.Round(completeness),
            Wpm = fluency.Wpm,
            WordCount = actualWords.Count,
            CoverageRatio = wordAccuracy / 100,
            MissingWords = missingWords,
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
        if (actualWords.Count == 0 || IsTooShortToCount(answer))
        {
            return EmptyResult(question, answer);
        }

        var coverage = KeywordCoverage(question.Keywords, transcript);
        var hasKeywords = question.Keywords.Count > 0;
        var hasSample = !string.IsNullOrWhiteSpace(question.SampleAnswer);
        var relevance = hasSample ? OverlapRatio(question.SampleAnswer!, transcript) : 0;

        // 内容分：能核对就用核对结果，两个参考源都有时按权重混合；
        // 一个都没有（题库未配置 keywords / sampleAnswer）时内容无从判断，
        // 这种情况不允许当作"内容满分"，走下面的 unverified 封顶分支。
        double contentRatio;
        bool contentVerifiable;
        if (hasKeywords && hasSample)
        {
            contentRatio = coverage.Ratio * KeywordContentBlendWeight + relevance * SampleContentBlendWeight;
            contentVerifiable = true;
        }
        else if (hasKeywords)
        {
            contentRatio = coverage.Ratio;
            contentVerifiable = true;
        }
        else if (hasSample)
        {
            contentRatio = relevance;
            contentVerifiable = true;
        }
        else
        {
            contentRatio = 0;
            contentVerifiable = false;
        }

        var fluency = FluencyScore(answer, transcript, isTopic ? "topic" : question.Type);
        var confidence = ConfidenceScore(answer);
        var targetWords = isTopic ? TopicTargetWords : ShortTargetWords;
        var wordRatio = Clamp(actualWords.Count / (double)targetWords * 100, 0, 100);
        var wordMix = isTopic ? TopicCompletenessWordMix : ShortCompletenessWordMix;
        var completeness = contentVerifiable
            ? wordRatio * wordMix + coverage.Ratio * 100 * (1 - wordMix)
            : wordRatio;
        completeness = Clamp(completeness, 0, 100);

        var variety = LexicalVariety(transcript);
        var structure = isTopic
            ? Clamp(SentenceCount(transcript) * TopicStructureSentenceWeight + ConnectorCount(transcript) * TopicStructureConnectorWeight + TopicStructureBase, 20, 100)
            : Clamp(ShortStructureBase + ConnectorCount(transcript) * ShortStructureConnectorWeight + Math.Min(SentenceCount(transcript), 3) * ShortStructureSentenceWeight, 45, 100);

        var delivery = isTopic
            ? completeness * TopicDeliveryCompletenessWeight + fluency.Score * TopicDeliveryFluencyWeight + structure * TopicDeliveryStructureWeight
            : completeness * ShortDeliveryCompletenessWeight + fluency.Score * ShortDeliveryFluencyWeight + structure * ShortDeliveryStructureWeight;

        // 内容闸门：内容分越低，整体得分被压得越狠，但保留一个下限，
        // 让"切题但说得很差"和"完全不沾边"之间仍有区分度。
        var floor = isTopic ? TopicContentFloor : ShortContentFloor;
        var gate = contentVerifiable ? floor + (1 - floor) * Clamp(contentRatio, 0, 1) : 1.0;

        var repetition = RepetitionPenalty(transcript);
        var composite = delivery * gate * repetition;
        if (!contentVerifiable)
        {
            composite = Math.Min(composite, UnverifiedSpeakingCap);
        }

        var accuracy = contentVerifiable
            ? Clamp((contentRatio * 100) * AccuracyContentWeight + variety * 100 * AccuracyVarietyWeight, 0, 100)
            : Clamp(variety * 100, 0, 100);
        var pronunciation = isTopic
            ? Clamp(TopicPronunciationBase + confidence * TopicPronunciationConfidenceWeight + coverage.Ratio * TopicPronunciationCoverageWeight, 0, 100)
            : Clamp(ShortPronunciationBase + confidence * ShortPronunciationConfidenceWeight + coverage.Ratio * ShortPronunciationCoverageWeight, 0, 100);

        var metrics = new SpeakingMetrics
        {
            CoverageRatio = contentVerifiable ? contentRatio : 0,
            Wpm = fluency.Wpm,
            WordCount = actualWords.Count,
            StructureScore = structure,
            MissingKeywords = coverage.Missing,
        };

        return new ItemResultDto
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
            Coverage = contentVerifiable ? contentRatio : 0,
            Dimensions = new DimensionScores
            {
                Accuracy = (int)Math.Round(accuracy),
                Fluency = fluency.Score,
                Completeness = (int)Math.Round(completeness),
                Pronunciation = (int)Math.Round(pronunciation)
            }
        };
    }

    private static ItemResultDto EmptyResult(Question question, AnswerInput answer)
    {
        // 过短判定按录音时长走，而不是看有没有转写：1 秒的录音即便被识别出
        // 一个单词（"hello"），也构不成有效作答，旧实现会照常算出 0.5/3。
        var feedback = IsTooShortToCount(answer)
            ? "作答时间过短，没有形成有效录音。请重新作答，并在提示音后开始说话。"
            : "没有获取到可用的语音转写。录音已保存，但本题无法进行内容评分。建议检查麦克风和英语语音识别引擎后重试。";

        // 没有转写就没有内容，分数必须是 0。
        // 旧实现按"录音时长 + 语音活跃度"给分（0.5×流利 + 0.5×完整），
        // 实测空着不答、只按住麦克风 40 秒的朗读题能拿 50%，
        // 而逐字朗读跟读题只有 30%——完全不答反而比答了高分，必须去掉。
        const double emptyScore = 0;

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
            Score = Round1(emptyScore),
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
                // 没有转写时各项能力都无法评估，维度分一律 0，
                // 不再用"录音时长/活跃度"伪造流利度与完整度。
                Accuracy = 0,
                Fluency = 0,
                Completeness = 0,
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

        // 无转写的情况由 EmptyResult 直接给出文案，到这里一定是有转写的，
        // 所以不再保留 "NoTranscript" 分支（旧实现里它恒为 false，是死代码）。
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

    // 录音时长低于阈值时，无论识别出了什么，都按"没有有效作答"处理。
    private static bool IsTooShortToCount(AnswerInput answer)
    {
        var durationSec = Math.Max(0, answer.DurationMs / 1000.0);
        return durationSec < TooShortThresholdSeconds;
    }

    // 复读惩罚：把同一两句话重复多遍凑时长不算有效作答。
    // 旧实现里"把 I am happy. 重复 20 遍"能拿满分，因为词数、句子数、
    // 去重后的词量各自都达标。这里按不重复句子占比打折，最低压到 RepetitionFloor。
    private static double RepetitionPenalty(string transcript)
    {
        var sentences = SentenceRegex.Split((transcript ?? "").Trim())
            .Select(value => Normalize(value))
            .Where(value => value.Length > 0)
            .ToList();
        if (sentences.Count < 3)
        {
            return 1.0;
        }

        var uniqueRatio = new HashSet<string>(sentences).Count / (double)sentences.Count;
        return Clamp(RepetitionFloor + (1 - RepetitionFloor) * uniqueRatio, RepetitionFloor, 1.0);
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return "";
    }

    private static KeywordResult KeywordCoverage(IReadOnlyList<string> keywords, string transcript)
    {
        // 题库没有配置关键词时不能返回"覆盖 100%"——那等于给所有题白送满分。
        // 返回 HasReference = false，由调用方决定降级口径。
        if (keywords.Count == 0)
        {
            return new KeywordResult { Ratio = 0, HasReference = false };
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
            Missing = missing,
            HasReference = true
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

        // 带外保持连续：从带边的 edgeScore(92) 线性衰减到各自的 floor。
        const double edgeScore = 100 - SpeedInBandWeight;
        if (wpm < target - tolerance)
        {
            var span = Math.Max(1, target - tolerance);
            var slope = (edgeScore - SpeedBelowFloor) / span;
            return Clamp(edgeScore - (target - tolerance - wpm) * slope, SpeedBelowFloor, edgeScore);
        }

        var aboveSpan = Math.Max(1, target + tolerance);
        var aboveSlope = (edgeScore - SpeedAboveFloor) / aboveSpan;
        return Clamp(edgeScore - (wpm - target - tolerance) * aboveSlope, SpeedAboveFloor, edgeScore);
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
        public int WordAccuracy { get; set; }
        public int Completeness { get; set; }
    }

    private sealed class KeywordResult
    {
        public double Ratio { get; set; }
        public bool HasReference { get; set; }
        public List<string> Hits { get; set; } = new();
        public List<string> Missing { get; set; } = new();
    }

    private sealed class FluencyResult
    {
        public int Score { get; set; }
        public int Wpm { get; set; }
    }
}
