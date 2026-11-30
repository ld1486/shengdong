using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Shengdong.Shared;

namespace Shengdong.Server;

public sealed partial class DataStore
{
    private const string JoinCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public ClassDto? GetClassById(int id)
    {
        using var connection = Open();
        return ReadClassById(connection, id);
    }

    public ClassDto? GetClassByCode(string joinCode)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.id, c.name, c.join_code, c.teacher_id, u.name,
                   (SELECT COUNT(*) FROM class_members cm WHERE cm.class_id = c.id),
                   c.created_at
            FROM classes c
            JOIN users u ON u.id = c.teacher_id
            WHERE c.join_code = $code
            """;
        command.Parameters.AddWithValue("$code", joinCode.Trim().ToUpperInvariant());
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadClass(reader) : null;
    }

    public List<ClassDto> GetClassesForUser(UserRecord user)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        if (user.Role == Roles.Teacher)
        {
            command.CommandText = """
                SELECT c.id, c.name, c.join_code, c.teacher_id, u.name,
                       (SELECT COUNT(*) FROM class_members cm WHERE cm.class_id = c.id),
                       c.created_at
                FROM classes c
                JOIN users u ON u.id = c.teacher_id
                WHERE c.teacher_id = $userId
                ORDER BY c.created_at DESC
                """;
        }
        else
        {
            command.CommandText = """
                SELECT c.id, c.name, c.join_code, c.teacher_id, u.name,
                       (SELECT COUNT(*) FROM class_members cm WHERE cm.class_id = c.id),
                       c.created_at
                FROM classes c
                JOIN users u ON u.id = c.teacher_id
                JOIN class_members m ON m.class_id = c.id AND m.student_id = $userId
                ORDER BY c.created_at DESC
                """;
        }

        command.Parameters.AddWithValue("$userId", user.Id);
        using var reader = command.ExecuteReader();
        var classes = new List<ClassDto>();
        while (reader.Read())
        {
            classes.Add(ReadClass(reader));
        }

        return classes;
    }

    public ClassDto CreateClass(string name, int teacherId)
    {
        using var connection = Open();
        for (var attempt = 0; attempt < 20; attempt++)
        {
            var code = GenerateJoinCode();
            using var check = connection.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM classes WHERE join_code = $code";
            check.Parameters.AddWithValue("$code", code);
            if (Convert.ToInt32(check.ExecuteScalar()) > 0)
            {
                continue;
            }

            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO classes (name, join_code, teacher_id, created_at)
                VALUES ($name, $code, $teacherId, $createdAt)
                """;
            command.Parameters.AddWithValue("$name", name.Trim());
            command.Parameters.AddWithValue("$code", code);
            command.Parameters.AddWithValue("$teacherId", teacherId);
            command.Parameters.AddWithValue("$createdAt", WriteDate(DateTime.UtcNow));
            try
            {
                command.ExecuteNonQuery();
                using var idCommand = connection.CreateCommand();
                idCommand.CommandText = "SELECT last_insert_rowid()";
                var id = Convert.ToInt32(idCommand.ExecuteScalar());
                return ReadClassById(connection, id)!;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                // Extremely unlikely join-code collision: try another code.
            }
        }

        throw new InvalidOperationException("无法生成唯一的班级邀请码，请稍后重试。");
    }

    public bool AddClassMember(int classId, int studentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT OR IGNORE INTO class_members (class_id, student_id, joined_at)
            VALUES ($classId, $studentId, $joinedAt)
            """;
        command.Parameters.AddWithValue("$classId", classId);
        command.Parameters.AddWithValue("$studentId", studentId);
        command.Parameters.AddWithValue("$joinedAt", WriteDate(DateTime.UtcNow));
        return command.ExecuteNonQuery() == 1;
    }

    public List<ClassStudentDto> GetClassStudents(int classId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT u.id, u.name, u.phone, cm.joined_at
            FROM class_members cm
            JOIN users u ON u.id = cm.student_id
            WHERE cm.class_id = $classId
            ORDER BY cm.joined_at, u.name
            """;
        command.Parameters.AddWithValue("$classId", classId);
        using var reader = command.ExecuteReader();
        var students = new List<ClassStudentDto>();
        while (reader.Read())
        {
            students.Add(new ClassStudentDto
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                Phone = reader.GetString(2),
                JoinedAt = ReadDate(reader, 3)
            });
        }

        return students;
    }

    public bool IsTeacherOfClass(int classId, int teacherId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM classes WHERE id = $classId AND teacher_id = $teacherId";
        command.Parameters.AddWithValue("$classId", classId);
        command.Parameters.AddWithValue("$teacherId", teacherId);
        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    public bool IsStudentInClass(int classId, int studentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM class_members WHERE class_id = $classId AND student_id = $studentId";
        command.Parameters.AddWithValue("$classId", classId);
        command.Parameters.AddWithValue("$studentId", studentId);
        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    private static string GenerateJoinCode()
    {
        var chars = new char[6];
        for (var i = 0; i < chars.Length; i++)
        {
            chars[i] = JoinCodeAlphabet[RandomNumberGenerator.GetInt32(JoinCodeAlphabet.Length)];
        }

        return new string(chars);
    }

    private static ClassDto? ReadClassById(SqliteConnection connection, int id)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.id, c.name, c.join_code, c.teacher_id, u.name,
                   (SELECT COUNT(*) FROM class_members cm WHERE cm.class_id = c.id),
                   c.created_at
            FROM classes c
            JOIN users u ON u.id = c.teacher_id
            WHERE c.id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadClass(reader) : null;
    }

    private static ClassDto ReadClass(SqliteDataReader reader)
    {
        return new ClassDto
        {
            Id = reader.GetInt32(0),
            Name = reader.GetString(1),
            JoinCode = reader.GetString(2),
            TeacherId = reader.GetInt32(3),
            TeacherName = reader.GetString(4),
            StudentCount = reader.GetInt32(5),
            CreatedAt = ReadDate(reader, 6)
        };
    }
}
