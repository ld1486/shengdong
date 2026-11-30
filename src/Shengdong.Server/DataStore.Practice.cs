using System.Text.Json;
using Microsoft.Data.Sqlite;
using Shengdong.Shared;

namespace Shengdong.Server;

public sealed partial class DataStore
{
    public PracticeCatalogDto GetPracticeCatalog()
    {
        using var connection = Open();
        var catalog = new PracticeCatalogDto();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT paper_id, paper_code, paper_title, paper_theme, COUNT(*), COALESCE(SUM(points), 0)
                FROM questions
                GROUP BY paper_id, paper_code, paper_title, paper_theme
                ORDER BY MIN(sort_order)
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                catalog.Papers.Add(new PracticePaperDto
                {
                    PaperId = reader.GetString(0),
                    PaperCode = reader.GetString(1),
                    PaperTitle = reader.GetString(2),
                    PaperTheme = reader.GetString(3),
                    QuestionCount = reader.GetInt32(4),
                    TotalPoints = reader.GetDouble(5)
                });
            }
        }

        using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                SELECT type, COUNT(*), COALESCE(SUM(points), 0)
                FROM questions
                GROUP BY type
                ORDER BY MIN(sort_order)
                """;
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var type = reader.GetString(0);
                catalog.Types.Add(new PracticeTypeDto
                {
                    Type = type,
                    Label = QuestionTypes.Label(type),
                    QuestionCount = reader.GetInt32(1),
                    TotalPoints = reader.GetDouble(2)
                });
            }
        }

        return catalog;
    }

    public PracticeSessionDto? GetPracticeSession(string paperId, string? type)
    {
        var questions = GetPracticeQuestions(paperId, type);
        if (questions.Count == 0)
        {
            return null;
        }

        var isTypePractice = !string.IsNullOrWhiteSpace(type);
        var title = isTypePractice
            ? $"{QuestionTypes.Label(type)} · 专项练习"
            : $"{questions[0].PaperCode} · {questions[0].PaperTitle}";

        return new PracticeSessionDto
        {
            PaperId = isTypePractice ? "" : questions[0].PaperId,
            Type = isTypePractice ? type!.Trim() : null,
            Title = title,
            Questions = questions.Select(ToStudentQuestion).ToList()
        };
    }

    public List<Question> GetPracticeQuestions(string paperId, string? type)
    {
        return string.IsNullOrWhiteSpace(type)
            ? GetQuestionsByPaper((paperId ?? "").Trim())
            : GetQuestionsByType(type.Trim());
    }

    public SubmissionResultDto SavePracticeRecord(
        int studentId,
        string paperId,
        string? type,
        string title,
        SubmissionResultDto result)
    {
        var detailJson = JsonSerializer.Serialize(result, JsonOptions);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO practice_records (
                student_id, paper_id, practice_type, title, submitted_at,
                total_score, max_score, detail_json
            ) VALUES (
                $studentId, $paperId, $practiceType, $title, $submittedAt,
                $totalScore, $maxScore, $detailJson
            )
            """;
        command.Parameters.AddWithValue("$studentId", studentId);
        command.Parameters.AddWithValue("$paperId", paperId);
        command.Parameters.AddWithValue("$practiceType", (object?)type ?? DBNull.Value);
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$submittedAt", WriteDate(result.SubmittedAt));
        command.Parameters.AddWithValue("$totalScore", result.TotalScore);
        command.Parameters.AddWithValue("$maxScore", result.MaxScore);
        command.Parameters.AddWithValue("$detailJson", detailJson);
        command.ExecuteNonQuery();

        using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid()";
        result.Id = Convert.ToInt32(idCommand.ExecuteScalar());
        return result;
    }

    public MistakeBookDto GetStudentMistakes(int studentId, int limit = 80)
    {
        var latest = new Dictionary<string, (MistakeItemDto Item, DateTime OccurredAt)>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var result in LoadStudentHistory(studentId, 200))
        {
            foreach (var item in result.Items)
            {
                if (!IsMistake(item))
                {
                    continue;
                }

                counts[item.QuestionId] = counts.GetValueOrDefault(item.QuestionId) + 1;
                if (latest.ContainsKey(item.QuestionId))
                {
                    continue;
                }

                latest[item.QuestionId] = (new MistakeItemDto
                {
                    QuestionId = item.QuestionId,
                    SourceTitle = result.HomeworkTitle,
                    OccurredAt = result.SubmittedAt,
                    Type = item.Type,
                    Question = item.Question,
                    Passage = item.Passage,
                    Script = item.Script,
                    ImageUrl = item.ImageUrl,
                    SampleAnswer = item.SampleAnswer,
                    Explanation = item.Explanation,
                    Transcript = item.Transcript,
                    Options = item.Options,
                    CorrectIndex = item.CorrectIndex,
                    SelectedIndex = item.SelectedIndex,
                    Score = item.Score,
                    MaxScore = item.MaxScore,
                    Feedback = item.Feedback,
                    MissingKeywords = item.MissingKeywords,
                    MissingWords = item.MissingWords
                }, result.SubmittedAt);
            }
        }

        var items = latest.Values
            .Select(entry =>
            {
                entry.Item.OccurrenceCount = counts[entry.Item.QuestionId];
                return entry.Item;
            })
            .OrderByDescending(item => item.OccurredAt)
            .Take(limit)
            .ToList();

        return new MistakeBookDto { Total = items.Count, Items = items };
    }

    public HomeworkAnalysisDto? GetHomeworkAnalysis(int homeworkId)
    {
        var homework = GetHomeworkRecord(homeworkId);
        if (homework == null)
        {
            return null;
        }

        var questions = GetHomeworkQuestions(homeworkId);
        var results = LoadSubmissionsForHomework(homeworkId);
        var studentCount = GetClassStudentCount(homework.ClassId);

        var percents = results
            .Where(result => result.MaxScore > 0)
            .Select(result => result.TotalScore / result.MaxScore * 100)
            .ToList();

        var analysis = new HomeworkAnalysisDto
        {
            HomeworkId = homework.Id,
            HomeworkTitle = homework.Title,
            ClassName = homework.ClassName,
            StudentCount = studentCount,
            SubmissionCount = results.Count,
            AveragePercent = percents.Count == 0 ? 0 : Math.Round(percents.Average(), 1),
            HighestPercent = percents.Count == 0 ? 0 : Math.Round(percents.Max(), 1),
            LowestPercent = percents.Count == 0 ? 0 : Math.Round(percents.Min(), 1)
        };

        var itemsByQuestion = results
            .SelectMany(result => result.Items)
            .GroupBy(item => item.QuestionId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        for (var i = 0; i < questions.Count; i++)
        {
            var question = questions[i];
            var items = itemsByQuestion.GetValueOrDefault(question.Id) ?? new List<ItemResultDto>();
            var answeredPercents = items
                .Where(item => item.MaxScore > 0)
                .Select(item => item.Score / item.MaxScore * 100)
                .ToList();

            var displayQuestion = items.Count > 0 && !string.IsNullOrWhiteSpace(items[0].Question)
                ? items[0].Question
                : question.QuestionText;

            analysis.Questions.Add(new QuestionAnalysisDto
            {
                Number = i + 1,
                QuestionId = question.Id,
                Type = question.Type,
                Question = displayQuestion,
                Points = question.Points,
                AnsweredCount = items.Count,
                AverageScore = items.Count == 0 ? 0 : Math.Round(items.Average(item => item.Score), 1),
                AveragePercent = answeredPercents.Count == 0 ? 0 : Math.Round(answeredPercents.Average(), 1),
                CorrectRate = !QuestionTypes.IsChoice(question.Type) || items.Count == 0
                    ? null
                    : Math.Round(items.Count(item => item.Correct == true) / (double)items.Count * 100, 1)
            });
        }

        var buckets = new[] { ("0-59", 0, 60), ("60-69", 60, 70), ("70-79", 70, 80), ("80-89", 80, 90), ("90-100", 90, 101) };
        foreach (var (label, min, max) in buckets)
        {
            var count = percents.Count(percent => percent >= min && percent < max);
            analysis.Distribution.Add(new ScoreBucketDto
            {
                Label = label,
                Count = count,
                Percent = percents.Count == 0 ? 0 : Math.Round(count / (double)percents.Count * 100, 1)
            });
        }

        return analysis;
    }

    private List<Question> GetQuestionsByPaper(string paperId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {QuestionColumns}
            FROM questions q
            WHERE q.paper_id = $paperId
            ORDER BY q.sort_order
            """;
        command.Parameters.AddWithValue("$paperId", paperId);
        return ReadQuestions(command);
    }

    private List<Question> GetQuestionsByType(string type)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {QuestionColumns}
            FROM questions q
            WHERE q.type = $type
            ORDER BY q.sort_order
            """;
        command.Parameters.AddWithValue("$type", type);
        return ReadQuestions(command);
    }

    private static List<Question> ReadQuestions(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var questions = new List<Question>();
        while (reader.Read())
        {
            questions.Add(ReadQuestion(reader));
        }

        return questions;
    }

    private List<SubmissionResultDto> LoadStudentHistory(int studentId, int limit)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, detail_json FROM (
                SELECT id, submitted_at, detail_json FROM submissions WHERE student_id = $studentId
                UNION ALL
                SELECT id, submitted_at, detail_json FROM practice_records WHERE student_id = $studentId
            )
            ORDER BY submitted_at DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$studentId", studentId);
        command.Parameters.AddWithValue("$limit", limit);

        using var reader = command.ExecuteReader();
        var results = new List<SubmissionResultDto>();
        while (reader.Read())
        {
            var result = JsonSerializer.Deserialize<SubmissionResultDto>(reader.GetString(1), JsonOptions);
            if (result != null)
            {
                result.Id = reader.GetInt32(0);
                results.Add(result);
            }
        }

        return results;
    }

    private List<SubmissionResultDto> LoadSubmissionsForHomework(int homeworkId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT detail_json FROM submissions
            WHERE homework_id = $homeworkId
            ORDER BY submitted_at
            """;
        command.Parameters.AddWithValue("$homeworkId", homeworkId);

        using var reader = command.ExecuteReader();
        var results = new List<SubmissionResultDto>();
        while (reader.Read())
        {
            var result = JsonSerializer.Deserialize<SubmissionResultDto>(reader.GetString(0), JsonOptions);
            if (result != null)
            {
                results.Add(result);
            }
        }

        return results;
    }

    private int GetClassStudentCount(int classId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM class_members WHERE class_id = $classId";
        command.Parameters.AddWithValue("$classId", classId);
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static bool IsMistake(ItemResultDto item)
    {
        if (item.Type == QuestionTypes.Choice)
        {
            return item.Correct == false;
        }

        return item.MaxScore > 0 && item.Score / item.MaxScore < 0.6;
    }
}
