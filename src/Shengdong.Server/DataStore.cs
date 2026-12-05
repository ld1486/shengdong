using System.Text.Json;
using Microsoft.Data.Sqlite;
using Shengdong.Shared;

namespace Shengdong.Server;

public sealed partial class DataStore
{
    private readonly string _connectionString;

    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string QuestionColumns = """
        q.id, q.paper_id, q.paper_code, q.paper_title, q.paper_theme,
        q.section_id, q.section_title, q.section_type, q.section_instruction,
        q.type, q.points, q.script, q.question, q.question_zh, q.options_json,
        q.answer_index, q.sample_answer, q.keywords_json, q.prep_seconds, q.answer_seconds,
        q.tips, q.passage, q.title, q.topic, q.topic_zh, q.prompts_json,
        q.scenario_zh, q.scenario_en, q.explanation, q.sort_order, q.image_url
        """;

    public DataStore(string databasePath)
    {
        var fullPath = Path.GetFullPath(databasePath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = fullPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            DefaultTimeout = 5,
            Pooling = true
        }.ToString();

        Initialize();
    }

    public string DatabasePath => new SqliteConnectionStringBuilder(_connectionString).DataSource;

    /// <summary>
    /// 打开一个连接并统一设置连接级 PRAGMA。
    /// 这些 PRAGMA 都是"每个连接各自生效"的，必须每开一条连接就设一次，
    /// 写在 Initialize 里只对那一条连接有效，别的连接仍然会用默认值。
    /// </summary>
    private SqliteConnection Open()
    {
        // 外键由连接字符串保证（ForeignKeys = true，打开连接时自动启用）。
        // 不使用 Shared Cache：WAL 模式下独立缓存并发表现更好，也避免表级锁冲突。
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        // busy_timeout：DefaultTimeout 不会传给 SQLite，并发写入时没有它就会直接抛
        // "database is locked"，所以必须显式设置。
        // synchronous = NORMAL：在 WAL 下足够安全，写入不必每次 fsync，提交明显更快。
        // temp_store = MEMORY：让临时表/临时索引走内存，避免大批量操作落盘。
        command.CommandText = "PRAGMA busy_timeout = 5000; PRAGMA synchronous = NORMAL; PRAGMA temp_store = MEMORY;";
        command.ExecuteNonQuery();
        return connection;
    }

    private void Initialize()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode = WAL;

            CREATE TABLE IF NOT EXISTS users (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                phone TEXT NOT NULL UNIQUE,
                name TEXT NOT NULL,
                role TEXT NOT NULL,
                password_hash TEXT NOT NULL,
                created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS sessions (
                token TEXT PRIMARY KEY,
                user_id INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                expires_at TEXT NOT NULL,
                FOREIGN KEY(user_id) REFERENCES users(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS classes (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                name TEXT NOT NULL,
                join_code TEXT NOT NULL UNIQUE,
                teacher_id INTEGER NOT NULL,
                created_at TEXT NOT NULL,
                FOREIGN KEY(teacher_id) REFERENCES users(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS class_members (
                class_id INTEGER NOT NULL,
                student_id INTEGER NOT NULL,
                joined_at TEXT NOT NULL,
                PRIMARY KEY(class_id, student_id),
                FOREIGN KEY(class_id) REFERENCES classes(id) ON DELETE CASCADE,
                FOREIGN KEY(student_id) REFERENCES users(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS questions (
                id TEXT PRIMARY KEY,
                paper_id TEXT NOT NULL,
                paper_code TEXT NOT NULL,
                paper_title TEXT NOT NULL,
                paper_theme TEXT NOT NULL,
                section_id TEXT NOT NULL,
                section_title TEXT NOT NULL,
                section_type TEXT NOT NULL,
                section_instruction TEXT NOT NULL,
                type TEXT NOT NULL,
                points REAL NOT NULL,
                script TEXT,
                question TEXT NOT NULL,
                question_zh TEXT NOT NULL,
                options_json TEXT NOT NULL,
                answer_index INTEGER,
                sample_answer TEXT,
                keywords_json TEXT NOT NULL,
                prep_seconds INTEGER NOT NULL,
                answer_seconds INTEGER NOT NULL,
                tips TEXT,
                passage TEXT,
                title TEXT,
                topic TEXT,
                topic_zh TEXT,
                prompts_json TEXT NOT NULL,
                scenario_zh TEXT,
                scenario_en TEXT,
                explanation TEXT,
                sort_order INTEGER NOT NULL,
                image_url TEXT
            );

            CREATE TABLE IF NOT EXISTS homework (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                class_id INTEGER NOT NULL,
                teacher_id INTEGER NOT NULL,
                title TEXT NOT NULL,
                due_at TEXT NOT NULL,
                created_at TEXT NOT NULL,
                FOREIGN KEY(class_id) REFERENCES classes(id) ON DELETE CASCADE,
                FOREIGN KEY(teacher_id) REFERENCES users(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS homework_questions (
                homework_id INTEGER NOT NULL,
                question_id TEXT NOT NULL,
                sort_order INTEGER NOT NULL,
                PRIMARY KEY(homework_id, question_id),
                FOREIGN KEY(homework_id) REFERENCES homework(id) ON DELETE CASCADE,
                FOREIGN KEY(question_id) REFERENCES questions(id)
            );

            CREATE TABLE IF NOT EXISTS submissions (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                homework_id INTEGER NOT NULL,
                student_id INTEGER NOT NULL,
                submitted_at TEXT NOT NULL,
                total_score REAL NOT NULL,
                max_score REAL NOT NULL,
                late INTEGER NOT NULL,
                detail_json TEXT NOT NULL,
                UNIQUE(homework_id, student_id),
                FOREIGN KEY(homework_id) REFERENCES homework(id) ON DELETE CASCADE,
                FOREIGN KEY(student_id) REFERENCES users(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS practice_records (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                student_id INTEGER NOT NULL,
                paper_id TEXT NOT NULL,
                practice_type TEXT,
                title TEXT NOT NULL,
                submitted_at TEXT NOT NULL,
                total_score REAL NOT NULL,
                max_score REAL NOT NULL,
                detail_json TEXT NOT NULL,
                FOREIGN KEY(student_id) REFERENCES users(id) ON DELETE CASCADE
            );

            -- 家长端已下线：旧库保留过家长绑定关系。
            -- 注意这里不再 DROP 表：DROP 是不可逆的破坏性操作，而每次启动都执行一遍毫无意义
            -- （第一次启动就删干净了，后面每次都在空跑）。
            -- 旧表如果确实存在，由下方 PurgeLegacyParentData 用 app_meta 迁移标记只清一次。

            -- 键值表：记录题库指纹等启动状态，避免每次启动都全量重写题库。
            CREATE TABLE IF NOT EXISTS app_meta (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS idx_homework_class ON homework(class_id);
            CREATE INDEX IF NOT EXISTS idx_homework_teacher ON homework(teacher_id);
            CREATE INDEX IF NOT EXISTS idx_members_student ON class_members(student_id);
            CREATE INDEX IF NOT EXISTS idx_submissions_homework ON submissions(homework_id);
            CREATE INDEX IF NOT EXISTS idx_submissions_student ON submissions(student_id);
            CREATE INDEX IF NOT EXISTS idx_submissions_student_time ON submissions(student_id, submitted_at DESC);
            CREATE INDEX IF NOT EXISTS idx_practice_student ON practice_records(student_id);
            CREATE INDEX IF NOT EXISTS idx_practice_student_time ON practice_records(student_id, submitted_at DESC);
            CREATE INDEX IF NOT EXISTS idx_questions_paper ON questions(paper_id);
            CREATE INDEX IF NOT EXISTS idx_sessions_user ON sessions(user_id);
            CREATE INDEX IF NOT EXISTS idx_sessions_expires ON sessions(expires_at);
            -- homework_questions 的主键是 (homework_id, question_id)，按 homework_id 前缀可用；
            -- 但 DeleteStaleQuestions 的反向查询是"这道题有没有被任何作业引用"，
            -- 走的是 question_id 单列，没有这个索引就只能全表扫，题库越大越慢。
            CREATE INDEX IF NOT EXISTS idx_homework_questions_question ON homework_questions(question_id);
            """;
        command.ExecuteNonQuery();

        // 旧数据库平滑升级：补充新题型需要的图片列。
        EnsureColumn(connection, "questions", "image_url", "TEXT");

        PurgeLegacyParentData(connection);

        // 写入更快的页缓存与查询计划统计（每进程生效）。
        using var tune = connection.CreateCommand();
        tune.CommandText = "PRAGMA cache_size = -16000; PRAGMA optimize;";
        tune.ExecuteNonQuery();
    }

    /// <summary>
    /// 一次性清理已下线的家长端遗留数据。
    /// 家长角色早已从产品里移除（<see cref="Shengdong.Shared.Roles"/> 只剩 teacher/student），
    /// 早期版本把这段清理写成了"每次启动都 DROP 表 + DELETE 家长账号"：
    /// DROP TABLE 是不可逆操作，一旦哪天误删了还在用的表就恢复不了；
    /// 而且第二次启动起它只是空跑，白白占一次写事务。
    /// 改成用 app_meta 记一个迁移标记，只执行一次，之后永不重复。
    /// 同时把 DROP 换成 DELETE：清数据但不销毁表结构，万一日后需要回溯还能看到骨架构。
    /// </summary>
    private static void PurgeLegacyParentData(SqliteConnection connection)
    {
        const string migrationKey = "migration.parent_data_purged_v1";

        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT value FROM app_meta WHERE key = $key";
            check.Parameters.AddWithValue("$key", migrationKey);
            if (check.ExecuteScalar() is string)
            {
                // 已经迁移过，直接返回，不再碰用户数据。
                return;
            }
        }

        using var transaction = connection.BeginTransaction();

        // 清空遗留绑定关系，但保留表结构（只 DELETE，不 DROP）。
        // 表可能本来就不存在（全新库或旧版已经删过），而 SQLite 对不存在的表
        // 在 prepare 阶段就会报 "no such table"，WHERE EXISTS 拦不住，
        // 所以先用 sqlite_master 探测再决定要不要发 DELETE。
        foreach (var table in new[] { "parent_links", "student_bind_codes" })
        {
            if (!TableExists(connection, transaction, table))
            {
                continue;
            }

            using var cleanup = connection.CreateCommand();
            cleanup.Transaction = transaction;
            cleanup.CommandText = $"DELETE FROM {table};";
            cleanup.ExecuteNonQuery();
        }

        // 家长账号连同其会话一并删除（sessions 有 ON DELETE CASCADE，这里显式删一次更直观）。
        using (var purgeSessions = connection.CreateCommand())
        {
            purgeSessions.Transaction = transaction;
            purgeSessions.CommandText = "DELETE FROM sessions WHERE user_id IN (SELECT id FROM users WHERE role = 'parent');";
            purgeSessions.ExecuteNonQuery();
        }

        using (var purgeUsers = connection.CreateCommand())
        {
            purgeUsers.Transaction = transaction;
            purgeUsers.CommandText = "DELETE FROM users WHERE role = 'parent';";
            purgeUsers.ExecuteNonQuery();
        }

        SetMeta(connection, transaction, migrationKey, "1");
        transaction.Commit();
    }

    /// <summary>
    /// 判断表是否存在。表名只来自内部常量，不会被用户输入污染。
    /// </summary>
    private static bool TableExists(SqliteConnection connection, SqliteTransaction transaction, string table)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = $name";
        command.Parameters.AddWithValue("$name", table);
        return Convert.ToInt32(command.ExecuteScalar()) > 0;
    }

    public string? GetMeta(string key)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value FROM app_meta WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        return command.ExecuteScalar() as string;
    }

    private static void SetMeta(SqliteConnection connection, SqliteTransaction transaction, string key, string value)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO app_meta (key, value) VALUES ($key, $value)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", value);
        command.ExecuteNonQuery();
    }

    /// <summary>
    /// 题库只在内容指纹变化时才重写；服务端重启不再做 50 次 upsert，启动明显更快。
    /// </summary>
    public bool ImportPapersIfChanged(IReadOnlyList<PaperSeed> papers, string fingerprint)
    {
        if (string.Equals(GetMeta("papers_fingerprint"), fingerprint, StringComparison.Ordinal) &&
            CountQuestions() > 0)
        {
            return false;
        }

        ImportPapers(papers, removeStale: true);
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        SetMeta(connection, transaction, "papers_fingerprint", fingerprint);
        transaction.Commit();
        return true;
    }

    private static void EnsureColumn(SqliteConnection connection, string table, string column, string type)
    {
        using var check = connection.CreateCommand();
        check.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $name";
        check.Parameters.AddWithValue("$name", column);
        if (Convert.ToInt32(check.ExecuteScalar()) > 0)
        {
            return;
        }

        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {type}";
        alter.ExecuteNonQuery();
    }

    public int CountQuestions()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM questions";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public int CountUsers()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM users";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    public int ImportPapers(IReadOnlyList<PaperSeed> papers, bool removeStale = false)
    {
        var sortOrder = 0;
        var questions = new List<Question>();
        foreach (var paper in papers)
        {
            foreach (var section in paper.Sections)
            {
                foreach (var seed in section.Questions)
                {
                    questions.Add(new Question
                    {
                        Id = seed.Id,
                        PaperId = paper.Id,
                        PaperCode = paper.Code,
                        PaperTitle = paper.Title,
                        PaperTheme = paper.Theme,
                        SectionId = section.Id,
                        SectionTitle = section.Title,
                        SectionType = section.Type,
                        SectionInstruction = section.Instruction,
                        Type = seed.Type,
                        Points = seed.Points,
                        Script = seed.Script,
                        QuestionText = seed.Question ?? "",
                        QuestionZh = seed.QuestionZh ?? "",
                        Options = seed.Options ?? new List<string>(),
                        AnswerIndex = seed.Answer,
                        SampleAnswer = seed.SampleAnswer,
                        Keywords = seed.Keywords ?? new List<string>(),
                        PrepSeconds = seed.PrepSeconds ?? 0,
                        AnswerSeconds = seed.AnswerSeconds ?? 0,
                        Tips = seed.Tips,
                        Passage = seed.Passage,
                        Title = seed.Title,
                        Topic = seed.Topic,
                        TopicZh = seed.TopicZh,
                        Prompts = seed.Prompts ?? new List<string>(),
                        ScenarioZh = seed.ScenarioZh,
                        ScenarioEn = seed.ScenarioEn,
                        Explanation = seed.Explanation,
                        ImageUrl = seed.ImageUrl,
                        SortOrder = sortOrder++
                    });
                }
            }
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        foreach (var question in questions)
        {
            UpsertQuestion(connection, transaction, question);
        }

        // 全量导入（启动时）顺带清理内置试卷里已被移除的题目；
        // 只处理本次内置试卷的 paper_id，且跳过已被作业引用的题，绝不触碰教师导入的自定义卷。
        if (removeStale && questions.Count > 0)
        {
            DeleteStaleQuestions(connection, transaction, questions);
        }

        transaction.Commit();
        return questions.Count;
    }

    private static void DeleteStaleQuestions(SqliteConnection connection, SqliteTransaction transaction, IReadOnlyList<Question> questions)
    {
        // SQLite 的 SQLITE_MAX_VARIABLE_NUMBER 是 32766，但 Microsoft.Data.Sqlite 内部
        // 对单条语句能绑定的参数个数另有更紧的上限（不同版本从 999 起），
        // 题库一大（175 道题 + 7 套卷）就会踩线报 "too many SQL variables"。
        // 所以不能像原来那样把 175 个 id 全拼进一条 DELETE。
        //
        // 注意：也不能简单地把 questionIds 分批塞进 `id NOT IN (...)` ——
        // NOT IN 一旦分批，某一批 DELETE 时看不到其它批的 id，
        // 就会把那些其实"仍然存在"的题当成过期题删掉。
        // 正确做法是先查出真正的过期题 id，再按批 DELETE ... WHERE id IN (批)。
        var paperIds = questions.Select(question => question.PaperId).Distinct().ToList();
        if (paperIds.Count == 0)
        {
            return;
        }

        // 第一步：求出"本次导入的卷里、已不在题库清单中、且没有被任何作业引用"的题 id。
        var staleIds = new List<string>();
        foreach (var batch in Batch(paperIds, ParameterBatchSize))
        {
            using var select = connection.CreateCommand();
            select.Transaction = transaction;
            var paperParams = string.Join(",", batch.Select((_, i) => $"$p{i}"));
            select.CommandText = $"""
                SELECT id FROM questions
                WHERE paper_id IN ({paperParams})
                  AND NOT EXISTS (SELECT 1 FROM homework_questions hq WHERE hq.question_id = questions.id)
                """;
            for (var i = 0; i < batch.Count; i++)
            {
                select.Parameters.AddWithValue($"$p{i}", batch[i]);
            }

            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                staleIds.Add(reader.GetString(0));
            }
        }

        if (staleIds.Count == 0)
        {
            return;
        }

        // 第二步：本次导入的题号集合，用于排除"仍在题库清单中"的题。
        // 这个集合不再进 SQL，而是在内存里做差集，彻底绕开参数上限。
        var keptIds = questions.Select(question => question.Id).ToHashSet(StringComparer.Ordinal);
        var toDelete = staleIds.Where(id => !keptIds.Contains(id)).Distinct(StringComparer.Ordinal).ToList();

        // 第三步：按批删除，每批不超过 ParameterBatchSize 个参数。
        foreach (var batch in Batch(toDelete, ParameterBatchSize))
        {
            using var delete = connection.CreateCommand();
            delete.Transaction = transaction;
            var idParams = string.Join(",", batch.Select((_, i) => $"$q{i}"));
            delete.CommandText = $"DELETE FROM questions WHERE id IN ({idParams})";
            for (var i = 0; i < batch.Count; i++)
            {
                delete.Parameters.AddWithValue($"$q{i}", batch[i]);
            }

            delete.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// 单条 SQL 允许绑定的参数上限（留出余量，远低于 SQLITE_MAX_VARIABLE_NUMBER）。
    /// </summary>
    private const int ParameterBatchSize = 400;

    /// <summary>
    /// 把序列切成若干批，避免单条 SQL 绑定过多参数。
    /// </summary>
    private static IEnumerable<List<T>> Batch<T>(IReadOnlyList<T> source, int size)
    {
        for (var start = 0; start < source.Count; start += size)
        {
            var length = Math.Min(size, source.Count - start);
            var batch = new List<T>(length);
            for (var i = 0; i < length; i++)
            {
                batch.Add(source[start + i]);
            }

            yield return batch;
        }
    }

    private static void UpsertQuestion(SqliteConnection connection, SqliteTransaction transaction, Question question)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO questions (
                id, paper_id, paper_code, paper_title, paper_theme,
                section_id, section_title, section_type, section_instruction,
                type, points, script, question, question_zh, options_json,
                answer_index, sample_answer, keywords_json, prep_seconds, answer_seconds,
                tips, passage, title, topic, topic_zh, prompts_json,
                scenario_zh, scenario_en, explanation, sort_order, image_url
            ) VALUES (
                $id, $paperId, $paperCode, $paperTitle, $paperTheme,
                $sectionId, $sectionTitle, $sectionType, $sectionInstruction,
                $type, $points, $script, $question, $questionZh, $optionsJson,
                $answerIndex, $sampleAnswer, $keywordsJson, $prepSeconds, $answerSeconds,
                $tips, $passage, $title, $topic, $topicZh, $promptsJson,
                $scenarioZh, $scenarioEn, $explanation, $sortOrder, $imageUrl
            )
            ON CONFLICT(id) DO UPDATE SET
                paper_id = excluded.paper_id,
                paper_code = excluded.paper_code,
                paper_title = excluded.paper_title,
                paper_theme = excluded.paper_theme,
                section_id = excluded.section_id,
                section_title = excluded.section_title,
                section_type = excluded.section_type,
                section_instruction = excluded.section_instruction,
                type = excluded.type,
                points = excluded.points,
                script = excluded.script,
                question = excluded.question,
                question_zh = excluded.question_zh,
                options_json = excluded.options_json,
                answer_index = excluded.answer_index,
                sample_answer = excluded.sample_answer,
                keywords_json = excluded.keywords_json,
                prep_seconds = excluded.prep_seconds,
                answer_seconds = excluded.answer_seconds,
                tips = excluded.tips,
                passage = excluded.passage,
                title = excluded.title,
                topic = excluded.topic,
                topic_zh = excluded.topic_zh,
                prompts_json = excluded.prompts_json,
                scenario_zh = excluded.scenario_zh,
                scenario_en = excluded.scenario_en,
                explanation = excluded.explanation,
                sort_order = excluded.sort_order,
                image_url = excluded.image_url;
            """;
        command.Parameters.AddWithValue("$id", question.Id);
        command.Parameters.AddWithValue("$paperId", question.PaperId);
        command.Parameters.AddWithValue("$paperCode", question.PaperCode);
        command.Parameters.AddWithValue("$paperTitle", question.PaperTitle);
        command.Parameters.AddWithValue("$paperTheme", question.PaperTheme);
        command.Parameters.AddWithValue("$sectionId", question.SectionId);
        command.Parameters.AddWithValue("$sectionTitle", question.SectionTitle);
        command.Parameters.AddWithValue("$sectionType", question.SectionType);
        command.Parameters.AddWithValue("$sectionInstruction", question.SectionInstruction);
        command.Parameters.AddWithValue("$type", question.Type);
        command.Parameters.AddWithValue("$points", question.Points);
        command.Parameters.AddWithValue("$script", (object?)question.Script ?? DBNull.Value);
        command.Parameters.AddWithValue("$question", question.QuestionText);
        command.Parameters.AddWithValue("$questionZh", question.QuestionZh);
        command.Parameters.AddWithValue("$optionsJson", JsonSerializer.Serialize(question.Options, JsonOptions));
        command.Parameters.AddWithValue("$answerIndex", (object?)question.AnswerIndex ?? DBNull.Value);
        command.Parameters.AddWithValue("$sampleAnswer", (object?)question.SampleAnswer ?? DBNull.Value);
        command.Parameters.AddWithValue("$keywordsJson", JsonSerializer.Serialize(question.Keywords, JsonOptions));
        command.Parameters.AddWithValue("$prepSeconds", question.PrepSeconds);
        command.Parameters.AddWithValue("$answerSeconds", question.AnswerSeconds);
        command.Parameters.AddWithValue("$tips", (object?)question.Tips ?? DBNull.Value);
        command.Parameters.AddWithValue("$passage", (object?)question.Passage ?? DBNull.Value);
        command.Parameters.AddWithValue("$title", (object?)question.Title ?? DBNull.Value);
        command.Parameters.AddWithValue("$topic", (object?)question.Topic ?? DBNull.Value);
        command.Parameters.AddWithValue("$topicZh", (object?)question.TopicZh ?? DBNull.Value);
        command.Parameters.AddWithValue("$promptsJson", JsonSerializer.Serialize(question.Prompts, JsonOptions));
        command.Parameters.AddWithValue("$scenarioZh", (object?)question.ScenarioZh ?? DBNull.Value);
        command.Parameters.AddWithValue("$scenarioEn", (object?)question.ScenarioEn ?? DBNull.Value);
        command.Parameters.AddWithValue("$explanation", (object?)question.Explanation ?? DBNull.Value);
        command.Parameters.AddWithValue("$sortOrder", question.SortOrder);
        command.Parameters.AddWithValue("$imageUrl", (object?)question.ImageUrl ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public List<Question> GetAllQuestions()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {QuestionColumns} FROM questions q ORDER BY q.sort_order";
        using var reader = command.ExecuteReader();
        var questions = new List<Question>();
        while (reader.Read())
        {
            questions.Add(ReadQuestion(reader));
        }

        return questions;
    }

    public List<Question> GetQuestionsByIds(IEnumerable<string> ids)
    {
        var idList = ids.Distinct().ToList();
        if (idList.Count == 0)
        {
            return new List<Question>();
        }

        // 老师一次布置整卷时这里会进来 175 个 id，单条 IN 语句会踩 SQL 参数上限，
        // 所以按批查询再合并结果（顺序仍按传入的 id 顺序返回）。
        using var connection = Open();
        var found = new Dictionary<string, Question>(StringComparer.Ordinal);
        foreach (var batch in Batch(idList, ParameterBatchSize))
        {
            using var command = connection.CreateCommand();
            var parameters = new List<string>(batch.Count);
            for (var i = 0; i < batch.Count; i++)
            {
                var name = $"$id{i}";
                parameters.Add(name);
                command.Parameters.AddWithValue(name, batch[i]);
            }

            command.CommandText = $"SELECT {QuestionColumns} FROM questions q WHERE q.id IN ({string.Join(",", parameters)}) ORDER BY q.sort_order";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var question = ReadQuestion(reader);
                found[question.Id] = question;
            }
        }

        return idList.Where(found.ContainsKey).Select(id => found[id]).ToList();
    }

    public static QuestionBankItemDto ToBankItem(Question question)
    {
        return new QuestionBankItemDto
        {
            Id = question.Id,
            PaperId = question.PaperId,
            PaperCode = question.PaperCode,
            PaperTitle = question.PaperTitle,
            PaperTheme = question.PaperTheme,
            SectionId = question.SectionId,
            SectionTitle = question.SectionTitle,
            SectionType = question.SectionType,
            SectionInstruction = question.SectionInstruction,
            Type = question.Type,
            Points = question.Points,
            Script = question.Script,
            Question = question.QuestionText,
            QuestionZh = question.QuestionZh,
            Options = question.Options,
            AnswerIndex = question.AnswerIndex,
            SampleAnswer = question.SampleAnswer,
            Keywords = question.Keywords,
            PrepSeconds = question.PrepSeconds,
            AnswerSeconds = question.AnswerSeconds,
            Tips = question.Tips,
            Passage = question.Passage,
            Title = question.Title,
            Topic = question.Topic,
            TopicZh = question.TopicZh,
            Prompts = question.Prompts,
            ScenarioZh = question.ScenarioZh,
            ScenarioEn = question.ScenarioEn,
            Explanation = question.Explanation,
            ImageUrl = question.ImageUrl,
            SortOrder = question.SortOrder
        };
    }

    public static StudentQuestionDto ToStudentQuestion(Question question)
    {
        return new StudentQuestionDto
        {
            Id = question.Id,
            PaperId = question.PaperId,
            PaperTitle = question.PaperTitle,
            PaperTheme = question.PaperTheme,
            SectionId = question.SectionId,
            SectionTitle = question.SectionTitle,
            Type = question.Type,
            Title = question.Title ?? "",
            Question = question.QuestionText,
            QuestionZh = question.QuestionZh,
            Instructions = question.SectionInstruction,
            Points = question.Points,
            Script = question.Script,
            Options = question.Options,
            Passage = question.Passage,
            Topic = question.Topic,
            TopicZh = question.TopicZh,
            Prompts = question.Prompts,
            ScenarioZh = question.ScenarioZh,
            ScenarioEn = question.ScenarioEn,
            ImageUrl = question.ImageUrl,
            PrepSeconds = question.PrepSeconds,
            AnswerSeconds = question.AnswerSeconds,
            Tips = question.Tips
        };
    }

    private static Question ReadQuestion(SqliteDataReader reader)
    {
        return new Question
        {
            Id = reader.GetString(0),
            PaperId = reader.GetString(1),
            PaperCode = reader.GetString(2),
            PaperTitle = reader.GetString(3),
            PaperTheme = reader.GetString(4),
            SectionId = reader.GetString(5),
            SectionTitle = reader.GetString(6),
            SectionType = reader.GetString(7),
            SectionInstruction = reader.GetString(8),
            Type = reader.GetString(9),
            Points = reader.GetDouble(10),
            Script = GetNullableString(reader, 11),
            QuestionText = reader.GetString(12),
            QuestionZh = reader.GetString(13),
            Options = DeserializeList(reader.GetString(14)),
            AnswerIndex = reader.IsDBNull(15) ? null : reader.GetInt32(15),
            SampleAnswer = GetNullableString(reader, 16),
            Keywords = DeserializeList(reader.GetString(17)),
            PrepSeconds = reader.GetInt32(18),
            AnswerSeconds = reader.GetInt32(19),
            Tips = GetNullableString(reader, 20),
            Passage = GetNullableString(reader, 21),
            Title = GetNullableString(reader, 22),
            Topic = GetNullableString(reader, 23),
            TopicZh = GetNullableString(reader, 24),
            Prompts = DeserializeList(reader.GetString(25)),
            ScenarioZh = GetNullableString(reader, 26),
            ScenarioEn = GetNullableString(reader, 27),
            Explanation = GetNullableString(reader, 28),
            SortOrder = reader.GetInt32(29),
            ImageUrl = GetNullableString(reader, 30)
        };
    }

    internal static string? GetNullableString(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    internal static List<string> DeserializeList(string json)
    {
        return JsonSerializer.Deserialize<List<string>>(json, JsonOptions) ?? new List<string>();
    }

    internal static DateTime ReadDate(SqliteDataReader reader, int ordinal)
    {
        return DateTime.Parse(reader.GetString(ordinal), null, System.Globalization.DateTimeStyles.RoundtripKind);
    }

    internal static string WriteDate(DateTime value)
    {
        return value.ToUniversalTime().ToString("O");
    }
}
