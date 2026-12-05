using System.Text.Json;
using Microsoft.Data.Sqlite;
using Shengdong.Shared;

namespace Shengdong.Server;

public sealed class HomeworkRecord
{
    public int Id { get; set; }
    public int ClassId { get; set; }
    public int TeacherId { get; set; }
    public string ClassName { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime DueAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class SubmissionRecord
{
    public int Id { get; set; }
    public int HomeworkId { get; set; }
    public int StudentId { get; set; }
    public DateTime SubmittedAt { get; set; }
    public double TotalScore { get; set; }
    public double MaxScore { get; set; }
    public bool Late { get; set; }
    public string DetailJson { get; set; } = "";
}

public sealed partial class DataStore
{
    public int CreateHomework(int classId, int teacherId, string title, DateTime dueAt, IReadOnlyList<Question> questions)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO homework (class_id, teacher_id, title, due_at, created_at)
            VALUES ($classId, $teacherId, $title, $dueAt, $createdAt)
            """;
        command.Parameters.AddWithValue("$classId", classId);
        command.Parameters.AddWithValue("$teacherId", teacherId);
        command.Parameters.AddWithValue("$title", title.Trim());
        command.Parameters.AddWithValue("$dueAt", WriteDate(dueAt));
        command.Parameters.AddWithValue("$createdAt", WriteDate(DateTime.UtcNow));
        command.ExecuteNonQuery();

        using var idCommand = connection.CreateCommand();
        idCommand.Transaction = transaction;
        idCommand.CommandText = "SELECT last_insert_rowid()";
        var homeworkId = Convert.ToInt32(idCommand.ExecuteScalar());

        for (var i = 0; i < questions.Count; i++)
        {
            using var itemCommand = connection.CreateCommand();
            itemCommand.Transaction = transaction;
            itemCommand.CommandText = """
                INSERT INTO homework_questions (homework_id, question_id, sort_order)
                VALUES ($homeworkId, $questionId, $sortOrder)
                """;
            itemCommand.Parameters.AddWithValue("$homeworkId", homeworkId);
            itemCommand.Parameters.AddWithValue("$questionId", questions[i].Id);
            itemCommand.Parameters.AddWithValue("$sortOrder", i);
            itemCommand.ExecuteNonQuery();
        }

        transaction.Commit();
        return homeworkId;
    }

    public HomeworkRecord? GetHomeworkRecord(int homeworkId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT h.id, h.class_id, c.name, h.teacher_id, h.title, h.due_at, h.created_at
            FROM homework h
            JOIN classes c ON c.id = h.class_id
            WHERE h.id = $id
            """;
        command.Parameters.AddWithValue("$id", homeworkId);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new HomeworkRecord
        {
            Id = reader.GetInt32(0),
            ClassId = reader.GetInt32(1),
            ClassName = reader.GetString(2),
            TeacherId = reader.GetInt32(3),
            Title = reader.GetString(4),
            DueAt = ReadDate(reader, 5),
            CreatedAt = ReadDate(reader, 6)
        };
    }

    public List<HomeworkSummaryDto> GetHomeworkSummaries(UserRecord user, int? classId)
    {
        using var connection = Open();
        using var command = BuildHomeworkSummaryCommand(connection, user, classId, null);
        using var reader = command.ExecuteReader();
        var items = new List<HomeworkSummaryDto>();
        var now = DateTime.UtcNow;
        var isStudent = user.Role == Roles.Student;
        while (reader.Read())
        {
            items.Add(ReadHomeworkSummary(reader, isStudent, now));
        }

        return items;
    }

    public HomeworkSummaryDto? GetHomeworkSummary(int homeworkId, UserRecord user)
    {
        using var connection = Open();
        using var command = BuildHomeworkSummaryCommand(connection, user, null, homeworkId);
        using var reader = command.ExecuteReader();
        return reader.Read()
            ? ReadHomeworkSummary(reader, user.Role == Roles.Student, DateTime.UtcNow)
            : null;
    }

    private const string HomeworkSummaryColumns = """
        h.id, h.class_id, c.name, h.title, h.due_at, h.created_at,
        (SELECT COUNT(*) FROM homework_questions hq WHERE hq.homework_id = h.id),
        (SELECT COALESCE(SUM(q.points), 0)
           FROM homework_questions hq JOIN questions q ON q.id = hq.question_id
          WHERE hq.homework_id = h.id),
        (SELECT COUNT(*) FROM class_members cm WHERE cm.class_id = h.class_id),
        (SELECT COUNT(*) FROM submissions s2 WHERE s2.homework_id = h.id)
        """;

    private static SqliteCommand BuildHomeworkSummaryCommand(
        SqliteConnection connection,
        UserRecord user,
        int? classId,
        int? homeworkId)
    {
        var command = connection.CreateCommand();
        var conditions = new List<string>();
        if (homeworkId.HasValue)
        {
            conditions.Add("h.id = $homeworkId");
        }

        if (classId.HasValue)
        {
            conditions.Add("h.class_id = $classId");
        }

        var filter = conditions.Count == 0 ? "" : " AND " + string.Join(" AND ", conditions);
        command.CommandText = user.Role == Roles.Teacher
            ? $"""
                SELECT {HomeworkSummaryColumns}
                FROM homework h
                JOIN classes c ON c.id = h.class_id
                WHERE c.teacher_id = $userId{filter}
                ORDER BY h.created_at DESC
                """
            : $"""
                SELECT {HomeworkSummaryColumns},
                       s.id, s.total_score, s.submitted_at, s.late
                FROM homework h
                JOIN classes c ON c.id = h.class_id
                JOIN class_members cm ON cm.class_id = h.class_id AND cm.student_id = $userId
                LEFT JOIN submissions s ON s.homework_id = h.id AND s.student_id = $userId
                WHERE 1 = 1{filter}
                ORDER BY h.created_at DESC
                """;

        command.Parameters.AddWithValue("$userId", user.Id);
        if (classId.HasValue)
        {
            command.Parameters.AddWithValue("$classId", classId.Value);
        }

        if (homeworkId.HasValue)
        {
            command.Parameters.AddWithValue("$homeworkId", homeworkId.Value);
        }

        return command;
    }

    private static HomeworkSummaryDto ReadHomeworkSummary(SqliteDataReader reader, bool isStudent, DateTime now)
    {
        var dueAt = ReadDate(reader, 4);
        var summary = new HomeworkSummaryDto
        {
            Id = reader.GetInt32(0),
            ClassId = reader.GetInt32(1),
            ClassName = reader.GetString(2),
            Title = reader.GetString(3),
            DueAt = dueAt,
            CreatedAt = ReadDate(reader, 5),
            QuestionCount = reader.GetInt32(6),
            TotalPoints = reader.GetDouble(7),
            StudentCount = reader.GetInt32(8),
            SubmissionCount = reader.GetInt32(9)
        };

        if (isStudent)
        {
            summary.Submitted = !reader.IsDBNull(10);
            if (summary.Submitted)
            {
                summary.MyScore = reader.GetDouble(11);
                summary.MySubmittedAt = ReadDate(reader, 12);
                summary.Late = reader.GetInt32(13) == 1;
                summary.Status = "submitted";
            }
            else
            {
                summary.Status = dueAt < now ? "overdue" : "pending";
            }
        }
        else
        {
            summary.Status = "assigned";
        }

        return summary;
    }

    public List<Question> GetHomeworkQuestions(int homeworkId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {QuestionColumns}
            FROM homework_questions hq
            JOIN questions q ON q.id = hq.question_id
            WHERE hq.homework_id = $homeworkId
            ORDER BY hq.sort_order
            """;
        command.Parameters.AddWithValue("$homeworkId", homeworkId);
        using var reader = command.ExecuteReader();
        var questions = new List<Question>();
        while (reader.Read())
        {
            questions.Add(ReadQuestion(reader));
        }

        return questions;
    }

    public double GetHomeworkMaxScore(int homeworkId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COALESCE(SUM(q.points), 0)
            FROM homework_questions hq
            JOIN questions q ON q.id = hq.question_id
            WHERE hq.homework_id = $homeworkId
            """;
        command.Parameters.AddWithValue("$homeworkId", homeworkId);
        return Convert.ToDouble(command.ExecuteScalar());
    }

    public SubmissionRecord? GetSubmissionByHomeworkStudent(int homeworkId, int studentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, homework_id, student_id, submitted_at, total_score, max_score, late, detail_json
            FROM submissions
            WHERE homework_id = $homeworkId AND student_id = $studentId
            """;
        command.Parameters.AddWithValue("$homeworkId", homeworkId);
        command.Parameters.AddWithValue("$studentId", studentId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadSubmission(reader) : null;
    }

    public SubmissionRecord? GetSubmissionRecord(int submissionId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, homework_id, student_id, submitted_at, total_score, max_score, late, detail_json
            FROM submissions WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", submissionId);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadSubmission(reader) : null;
    }

    public SubmissionResultDto BuildSubmissionResult(
        HomeworkRecord homework,
        UserRecord student,
        IReadOnlyList<Question> questions,
        IReadOnlyList<AnswerInput> answers,
        bool late)
    {
        var answerMap = answers
            .GroupBy(answer => answer.QuestionId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var items = new List<ItemResultDto>();
        foreach (var question in questions)
        {
            var answer = answerMap.GetValueOrDefault(question.Id) ?? new AnswerInput { QuestionId = question.Id };
            items.Add(ScoringEngine.Score(question, answer));
        }

        var result = new SubmissionResultDto
        {
            HomeworkId = homework.Id,
            HomeworkTitle = homework.Title,
            ClassName = homework.ClassName,
            StudentId = student.Id,
            StudentName = student.Name,
            SubmittedAt = DateTime.UtcNow,
            TotalScore = ScoringEngine.Round1(items.Sum(item => item.Score)),
            MaxScore = questions.Sum(question => question.Points),
            Late = late,
            Items = items,
            Dimensions = AggregateDimensions(items)
        };
        return result;
    }

    public SubmissionRecord CreateSubmission(SubmissionResultDto result)
    {
        var detailJson = JsonSerializer.Serialize(result, JsonOptions);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO submissions (
                homework_id, student_id, submitted_at, total_score, max_score, late, detail_json
            ) VALUES (
                $homeworkId, $studentId, $submittedAt, $totalScore, $maxScore, $late, $detailJson
            )
            """;
        command.Parameters.AddWithValue("$homeworkId", result.HomeworkId);
        command.Parameters.AddWithValue("$studentId", result.StudentId);
        command.Parameters.AddWithValue("$submittedAt", WriteDate(result.SubmittedAt));
        command.Parameters.AddWithValue("$totalScore", result.TotalScore);
        command.Parameters.AddWithValue("$maxScore", result.MaxScore);
        command.Parameters.AddWithValue("$late", result.Late ? 1 : 0);
        command.Parameters.AddWithValue("$detailJson", detailJson);
        command.ExecuteNonQuery();

        using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid()";
        var id = Convert.ToInt32(idCommand.ExecuteScalar());
        result.Id = id;

        return new SubmissionRecord
        {
            Id = id,
            HomeworkId = result.HomeworkId,
            StudentId = result.StudentId,
            SubmittedAt = result.SubmittedAt,
            TotalScore = result.TotalScore,
            MaxScore = result.MaxScore,
            Late = result.Late,
            DetailJson = detailJson
        };
    }

    public List<SubmissionListItemDto> GetSubmissionsForHomework(HomeworkRecord homework)
    {
        var maxScore = GetHomeworkMaxScore(homework.Id);
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT u.id, u.name, u.phone, s.id, s.total_score, s.submitted_at, s.late
            FROM class_members cm
            JOIN users u ON u.id = cm.student_id
            LEFT JOIN submissions s ON s.homework_id = $homeworkId AND s.student_id = u.id
            WHERE cm.class_id = $classId
            ORDER BY u.name, u.id
            """;
        command.Parameters.AddWithValue("$homeworkId", homework.Id);
        command.Parameters.AddWithValue("$classId", homework.ClassId);
        using var reader = command.ExecuteReader();
        var items = new List<SubmissionListItemDto>();
        while (reader.Read())
        {
            var submitted = !reader.IsDBNull(3);
            items.Add(new SubmissionListItemDto
            {
                StudentId = reader.GetInt32(0),
                StudentName = reader.GetString(1),
                Phone = reader.GetString(2),
                Submitted = submitted,
                SubmissionId = submitted ? reader.GetInt32(3) : null,
                Score = submitted ? reader.GetDouble(4) : null,
                MaxScore = maxScore,
                SubmittedAt = submitted ? ReadDate(reader, 5) : null,
                Late = submitted && reader.GetInt32(6) == 1
            });
        }

        return items;
    }

    public StudentReportDto GetStudentReport(int studentId)
    {
        // 作业和专项练习都计入学习报告，学生看到的是一份完整的学习轨迹。
        var submissions = LoadStudentHistory(studentId, 100);

        var report = new StudentReportDto
        {
            CompletedCount = submissions.Count,
            Submissions = submissions
        };
        if (submissions.Count == 0)
        {
            return report;
        }

        var percents = submissions
            .Where(item => item.MaxScore > 0)
            .Select(item => item.TotalScore / item.MaxScore * 100)
            .ToList();
        if (percents.Count > 0)
        {
            report.AveragePercent = Math.Round(percents.Average(), 1);
            report.BestPercent = Math.Round(percents.Max(), 1);
        }

        report.Dimensions = new DimensionScores
        {
            Listening = Math.Round(submissions.Average(item => item.Dimensions.Listening), 1),
            Accuracy = Math.Round(submissions.Average(item => item.Dimensions.Accuracy), 1),
            Fluency = Math.Round(submissions.Average(item => item.Dimensions.Fluency), 1),
            Completeness = Math.Round(submissions.Average(item => item.Dimensions.Completeness), 1),
            Pronunciation = Math.Round(submissions.Average(item => item.Dimensions.Pronunciation), 1)
        };
        return report;
    }

    private static DimensionScores AggregateDimensions(IReadOnlyList<ItemResultDto> items)
    {
        // 客观题（听力/情景反应/看图选句/对话理解/短文理解）用 Correct 判定听力维度，
        // 口语题（朗读/跟读/看图说话）用 Dimensions 判定其余四个维度。
        // 不能用 "choice" 字面量来分族：题库里没有任何一道题的 type 等于 "choice"，
        // 实际题型是 reaction / picture / dialogue / passage，用字面量比会让
        // choiceItems 永远为空 —— 这就是 listening 恒为 0 的原因。
        var choiceItems = items.Where(item => QuestionTypes.IsChoice(item.Type) && item.Correct.HasValue).ToList();
        var speakingItems = items
            .Where(item => !QuestionTypes.IsChoice(item.Type) && item.Dimensions != null)
            .ToList();

        return new DimensionScores
        {
            Listening = choiceItems.Count == 0
                ? 0
                : Math.Round(choiceItems.Average(item => item.Correct == true ? 100 : 0), 1),
            Accuracy = speakingItems.Count == 0
                ? 0
                : Math.Round(speakingItems.Average(item => item.Dimensions!.Accuracy), 1),
            Fluency = speakingItems.Count == 0
                ? 0
                : Math.Round(speakingItems.Average(item => item.Dimensions!.Fluency), 1),
            Completeness = speakingItems.Count == 0
                ? 0
                : Math.Round(speakingItems.Average(item => item.Dimensions!.Completeness), 1),
            Pronunciation = speakingItems.Count == 0
                ? 0
                : Math.Round(speakingItems.Average(item => item.Dimensions!.Pronunciation), 1)
        };
    }

    private static SubmissionRecord ReadSubmission(SqliteDataReader reader)
    {
        return new SubmissionRecord
        {
            Id = reader.GetInt32(0),
            HomeworkId = reader.GetInt32(1),
            StudentId = reader.GetInt32(2),
            SubmittedAt = ReadDate(reader, 3),
            TotalScore = reader.GetDouble(4),
            MaxScore = reader.GetDouble(5),
            Late = reader.GetInt32(6) == 1,
            DetailJson = reader.GetString(7)
        };
    }
}
