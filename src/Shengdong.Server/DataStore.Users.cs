using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Shengdong.Shared;

namespace Shengdong.Server;

public sealed class UserRecord
{
    public int Id { get; set; }
    public string Phone { get; set; } = "";
    public string Name { get; set; } = "";
    public string Role { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public DateTime CreatedAt { get; set; }

    public UserDto ToDto()
    {
        return new UserDto
        {
            Id = Id,
            Phone = Phone,
            Name = Name,
            Role = Role,
            CreatedAt = CreatedAt
        };
    }
}

public sealed partial class DataStore
{
    public UserRecord? GetUserByPhone(string phone)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, phone, name, role, password_hash, created_at
            FROM users WHERE phone = $phone
            """;
        command.Parameters.AddWithValue("$phone", phone);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadUser(reader) : null;
    }

    public UserRecord? GetUserById(int id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, phone, name, role, password_hash, created_at
            FROM users WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadUser(reader) : null;
    }

    public UserRecord? CreateUser(string phone, string name, string role, string passwordHash)
    {
        var createdAt = DateTime.UtcNow;
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO users (phone, name, role, password_hash, created_at)
            VALUES ($phone, $name, $role, $passwordHash, $createdAt)
            """;
        command.Parameters.AddWithValue("$phone", phone);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$role", role);
        command.Parameters.AddWithValue("$passwordHash", passwordHash);
        command.Parameters.AddWithValue("$createdAt", WriteDate(createdAt));

        try
        {
            if (command.ExecuteNonQuery() != 1)
            {
                return null;
            }
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
        {
            // 并发注册同一手机号时由唯一索引兜底，返回 null 让接口给出 409。
            return null;
        }

        using var idCommand = connection.CreateCommand();
        idCommand.CommandText = "SELECT last_insert_rowid()";
        var id = Convert.ToInt32(idCommand.ExecuteScalar());

        return new UserRecord
        {
            Id = id,
            Phone = phone,
            Name = name,
            Role = role,
            PasswordHash = passwordHash,
            CreatedAt = createdAt
        };
    }

    public string CreateSession(int userId)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var now = DateTime.UtcNow;
        using var connection = Open();
        using var cleanup = connection.CreateCommand();
        cleanup.CommandText = "DELETE FROM sessions WHERE expires_at <= $now";
        cleanup.Parameters.AddWithValue("$now", WriteDate(now));
        cleanup.ExecuteNonQuery();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sessions (token, user_id, created_at, expires_at)
            VALUES ($token, $userId, $createdAt, $expiresAt)
            """;
        command.Parameters.AddWithValue("$token", token);
        command.Parameters.AddWithValue("$userId", userId);
        command.Parameters.AddWithValue("$createdAt", WriteDate(now));
        command.Parameters.AddWithValue("$expiresAt", WriteDate(now.AddDays(30)));
        command.ExecuteNonQuery();
        return token;
    }

    public UserRecord? GetUserByToken(string token)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT u.id, u.phone, u.name, u.role, u.password_hash, u.created_at
            FROM sessions s
            JOIN users u ON u.id = s.user_id
            WHERE s.token = $token AND s.expires_at > $now
            """;
        command.Parameters.AddWithValue("$token", token);
        command.Parameters.AddWithValue("$now", WriteDate(DateTime.UtcNow));
        using var reader = command.ExecuteReader();
        return reader.Read() ? ReadUser(reader) : null;
    }

    public void DeleteSession(string token)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM sessions WHERE token = $token";
        command.Parameters.AddWithValue("$token", token);
        command.ExecuteNonQuery();
    }

    private static UserRecord ReadUser(SqliteDataReader reader)
    {
        return new UserRecord
        {
            Id = reader.GetInt32(0),
            Phone = reader.GetString(1),
            Name = reader.GetString(2),
            Role = reader.GetString(3),
            PasswordHash = reader.GetString(4),
            CreatedAt = ReadDate(reader, 5)
        };
    }
}
