using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Shengdong.Shared;

namespace Shengdong.Server;

public static class ApiEndpoints
{
    private static readonly Regex PhoneRegex = new(@"^1[3-9]\d{9}$", RegexOptions.Compiled);
    private static readonly LoginThrottle Throttle = new();

    public static void Map(WebApplication app, DataStore store, IConfiguration config)
    {
        app.MapGet("/", () => Results.Json(new
        {
            name = "声动校园版服务器",
            status = "ok",
            time = DateTime.UtcNow
        }));

        // /api/health 是给运维和客户端探活用的公开接口，
        // 不暴露题库题目数与用户数这类可以推断出使用规模的信息。
        app.MapGet("/api/health", () => Results.Json(new
        {
            status = "ok",
            time = DateTime.UtcNow
        }));

        MapAuth(app, store, config);
        MapQuestions(app, store);
        MapPapers(app);
        MapClasses(app, store);
        MapHomework(app, store);
        MapPractice(app, store);
    }

    private static void MapAuth(WebApplication app, DataStore store, IConfiguration config)
    {
        app.MapPost("/api/auth/register", (RegisterRequest? request) =>
        {
            if (request is null)
            {
                return Error("请求内容不能为空。");
            }

            var phone = (request.Phone ?? "").Trim();
            var name = (request.Name ?? "").Trim();
            var password = request.Password ?? "";
            var role = (request.Role ?? Roles.Student).Trim().ToLowerInvariant();

            if (!PhoneRegex.IsMatch(phone))
            {
                return Error("请输入有效的 11 位手机号。");
            }

            if (name.Length is < 1 or > 30)
            {
                return Error("姓名长度需要在 1 到 30 个字符之间。");
            }

            if (password.Length is < 6 or > 64)
            {
                return Error("密码长度需要在 6 到 64 个字符之间。");
            }

            if (role is not (Roles.Teacher or Roles.Student))
            {
                return Error("账号角色无效。");
            }

            if (role == Roles.Teacher)
            {
                var expected = config["TeacherInviteCode"] ?? "";
                if (string.IsNullOrWhiteSpace(expected) ||
                    !string.Equals((request.InviteCode ?? "").Trim(), expected, StringComparison.Ordinal))
                {
                    return Error("教师邀请码不正确。", 403);
                }
            }

            if (store.GetUserByPhone(phone) != null)
            {
                return Error("该手机号已经注册。", 409);
            }

            var user = store.CreateUser(phone, name, role, PasswordHasher.Hash(password));
            if (user == null)
            {
                return Error("该手机号已经注册。", 409);
            }

            var token = store.CreateSession(user.Id);
            return Results.Ok(new AuthResponse { Token = token, User = user.ToDto() });
        });

        app.MapPost("/api/auth/login", (LoginRequest? request, HttpContext context) =>
        {
            if (request is null)
            {
                return Error("请求内容不能为空。");
            }

            var phone = (request.Phone ?? "").Trim();
            var password = request.Password ?? "";
            var throttleKey = phone.Length > 0 ? phone : "unknown";
            // 手机号维度挡单账号爆破，IP 维度挡同一台机器换号刷。
            // 两者都要查：手机号没锁但 IP 已锁时同样拒绝。
            var throttleAddress = ClientAddressOf(context);

            if (Throttle.IsLocked(ThrottleScope.Phone, throttleKey, out var retryAfterSeconds) ||
                Throttle.IsLocked(ThrottleScope.Ip, throttleAddress, out retryAfterSeconds))
            {
                var minutes = Math.Max(1, (int)Math.Ceiling(retryAfterSeconds / 60.0));
                return Error($"密码错误次数过多，请在 {minutes} 分钟后重试。", 429);
            }

            var user = PhoneRegex.IsMatch(phone) ? store.GetUserByPhone(phone) : null;
            if (user == null || !PasswordHasher.Verify(password, user.PasswordHash))
            {
                Throttle.RecordFailure(ThrottleScope.Phone, throttleKey);
                Throttle.RecordFailure(ThrottleScope.Ip, throttleAddress);
                return Error("手机号或密码错误。", 401);
            }

            // 只清手机号维度；IP 维度的累计失败保留，避免攻击者夹一次正确密码就重置计数。
            Throttle.Reset(ThrottleScope.Phone, throttleKey);
            var token = store.CreateSession(user.Id);
            return Results.Ok(new AuthResponse { Token = token, User = user.ToDto() });
        });

        app.MapPost("/api/auth/logout", (HttpContext context) =>
        {
            var token = context.GetToken();
            if (!string.IsNullOrWhiteSpace(token))
            {
                store.DeleteSession(token);
                // 让会话令牌缓存立即失效，登出后旧令牌不再通过缓存认证。
                context.RequestServices.GetRequiredService<IMemoryCache>().Remove(token);
            }

            return Results.Ok(new { message = "已退出登录。" });
        });

        app.MapGet("/api/me", (HttpContext context) =>
        {
            return Results.Ok(context.GetRequiredUser().ToDto());
        }).RequireAuth();
    }

    private static void MapPapers(WebApplication app)
    {
        // 只返回名称与统计，题目内容不在这里下发。
        app.MapGet("/api/papers", () =>
        {
            return Results.Ok(PaperPackages.All.Select(entry => entry.Info));
        }).RequireAuth();

        app.MapGet("/api/papers/{id}/package", (string id) =>
        {
            var entry = PaperPackages.Find(id);
            if (entry == null)
            {
                return Error("试卷包不存在。", 404);
            }

            return Results.File(entry.FilePath, "application/zip", $"{entry.Info.Id}.zip", enableRangeProcessing: true);
        }).RequireAuth();
    }

    private static void MapQuestions(WebApplication app, DataStore store)
    {
        app.MapGet("/api/questions", () =>
        {
            return Results.Ok(store.GetAllQuestions().Select(DataStore.ToBankItem));
        }).RequireRole(Roles.Teacher, "只有教师可以查看完整题库。");

        app.MapPost("/api/questions/import", (List<PaperSeed> papers) =>
        {
            if (papers == null || papers.Count == 0)
            {
                return Error("题库不能为空。");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var paper in papers)
            {
                if (string.IsNullOrWhiteSpace(paper.Id) || string.IsNullOrWhiteSpace(paper.Title))
                {
                    return Error("每套试卷都需要 id 和 title。");
                }

                // 试卷 ID 会拼成 <包目录>\<id>.zip 的磁盘路径，必须当成不可信输入校验：
                // 否则 id 写成 "..\..\..\evil" 就能把文件写到包目录之外。
                if (!PaperPackages.IsSafePaperId(paper.Id))
                {
                    return Error(PaperPackages.InvalidPaperIdMessage);
                }

                foreach (var section in paper.Sections)
                {
                    if (string.IsNullOrWhiteSpace(section.Id) || string.IsNullOrWhiteSpace(section.Title))
                    {
                        return Error("每个分节都需要 id 和 title。");
                    }

                    foreach (var question in section.Questions)
                    {
                        if (string.IsNullOrWhiteSpace(question.Id))
                        {
                            return Error("每道题都需要 id。");
                        }

                        if (!ids.Add(question.Id))
                        {
                            return Error($"题目 ID 重复：{question.Id}");
                        }

                        if (question.Points <= 0)
                        {
                            return Error($"题目 {question.Id} 的分值必须大于 0。");
                        }
                    }
                }
            }

            var count = store.ImportPapers(papers);
            // 新导入的卷也要有试卷包，否则学生下载不到。
            if (PaperPackages.Directory != null && store.GetMeta("papers_fingerprint") != null)
            {
                PaperPackages.Upsert(PaperPackages.Directory, papers);
            }
            var total = store.CountQuestions();
            return Results.Ok(new
            {
                message = $"已导入 {count} 道题，当前题库共 {total} 道题。",
                count,
                total
            });
        }).RequireRole(Roles.Teacher, "只有教师可以更新题库。");
    }

    private static void MapClasses(WebApplication app, DataStore store)
    {
        app.MapPost("/api/classes", (CreateClassRequest? request, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            if (request is null)
            {
                return Error("请求内容不能为空。");
            }

            var name = (request.Name ?? "").Trim();
            if (name.Length is < 1 or > 40)
            {
                return Error("班级名称长度需要在 1 到 40 个字符之间。");
            }

            var created = store.CreateClass(name, user.Id);
            return Results.Created($"/api/classes/{created.Id}", created);
        }).RequireRole(Roles.Teacher, "只有教师可以创建班级。");

        app.MapGet("/api/classes", (HttpContext context) =>
        {
            return Results.Ok(store.GetClassesForUser(context.GetRequiredUser()));
        }).RequireAuth();

        app.MapPost("/api/classes/join", (JoinClassRequest? request, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            if (request is null)
            {
                return Error("请求内容不能为空。");
            }

            var code = (request.JoinCode ?? "").Trim().ToUpperInvariant();
            if (code.Length == 0)
            {
                return Error("请输入班级邀请码。");
            }

            // 班级码只有 6 位，不限制尝试次数就能被脚本逐码试出别人的班。
            // 按 IP 计数：同机房整班轮流输码，正常错几次不应被锁，所以阈值放到 20。
            var joinAddress = ClientAddressOf(context);
            if (Throttle.IsLocked(ThrottleScope.Join, joinAddress, out var joinRetryAfter))
            {
                var joinMinutes = Math.Max(1, (int)Math.Ceiling(joinRetryAfter / 60.0));
                return Error($"邀请码错误次数过多，请在 {joinMinutes} 分钟后重试。", 429);
            }

            var classroom = store.GetClassByCode(code);
            if (classroom == null)
            {
                Throttle.RecordFailure(ThrottleScope.Join, joinAddress);
                // 刻意不区分「码不存在」与「已加入」，避免枚举探测成员关系。
                return Error("班级不存在或邀请码错误。", 404);
            }

            store.AddClassMember(classroom.Id, user.Id);
            // 输对就清零：班级码不是密钥，学生知道正确码本身不构成攻击面；
            // 反之若不清零，同一机房的出口 IP 一学期累积下来迟早把整班锁死。
            Throttle.Reset(ThrottleScope.Join, joinAddress);
            return Results.Ok(classroom);
        }).RequireRole(Roles.Student, "只有学生可以加入班级。");

        app.MapGet("/api/classes/{classId:int}/students", (int classId, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            if (!store.IsTeacherOfClass(classId, user.Id))
            {
                return Forbidden("没有权限查看该班级。");
            }

            return Results.Ok(store.GetClassStudents(classId));
        }).RequireRole(Roles.Teacher, "没有权限查看该班级。");
    }

    private static void MapHomework(WebApplication app, DataStore store)
    {
        app.MapPost("/api/homework", (CreateHomeworkRequest? request, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            if (request is null)
            {
                return Error("请求内容不能为空。");
            }

            if (!store.IsTeacherOfClass(request.ClassId, user.Id))
            {
                return Forbidden("没有权限给该班级布置作业。");
            }

            var title = (request.Title ?? "").Trim();
            if (title.Length is < 1 or > 80)
            {
                return Error("作业标题长度需要在 1 到 80 个字符之间。");
            }

            var questionIds = request.QuestionIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
            if (questionIds.Count == 0)
            {
                return Error("请至少选择一道题。");
            }

            var dueAt = NormalizeToUtc(request.DueAt);
            if (dueAt <= DateTime.UtcNow)
            {
                return Error("截止时间必须晚于当前时间。");
            }

            var questions = store.GetQuestionsByIds(questionIds);
            if (questions.Count != questionIds.Count)
            {
                return Error("部分题目不存在，请刷新题库后重试。");
            }

            var id = store.CreateHomework(request.ClassId, user.Id, title, dueAt, questions);
            return Results.Created($"/api/homework/{id}", new { id });
        }).RequireRole(Roles.Teacher, "只有教师可以布置作业。");

        app.MapGet("/api/homework", (int? classId, HttpContext context) =>
        {
            return Results.Ok(store.GetHomeworkSummaries(context.GetRequiredUser(), classId));
        }).RequireAuth();

        app.MapGet("/api/homework/{homeworkId:int}", (int homeworkId, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            var homework = store.GetHomeworkRecord(homeworkId);
            if (homework == null)
            {
                return Error("作业不存在。", 404);
            }

            if (user.Role == Roles.Teacher)
            {
                if (homework.TeacherId != user.Id)
                {
                    return Forbidden("没有权限查看该作业。");
                }
            }
            else if (!store.IsStudentInClass(homework.ClassId, user.Id))
            {
                return Forbidden("你不在该作业所属班级中。");
            }

            var summary = store.GetHomeworkSummary(homeworkId, user);
            if (summary == null)
            {
                return Error("作业不存在。", 404);
            }

            SubmissionResultDto? mySubmission = null;
            if (user.Role == Roles.Student)
            {
                var record = store.GetSubmissionByHomeworkStudent(homeworkId, user.Id);
                if (record != null)
                {
                    mySubmission = JsonSerializer.Deserialize<SubmissionResultDto>(record.DetailJson, DataStore.JsonOptions);
                    if (mySubmission != null)
                    {
                        mySubmission.Id = record.Id;
                    }
                }
            }

            // 只给试卷编号和题号；题目内容由客户端下载试卷包后本地解压。
            var questionRows = store.GetHomeworkQuestions(homeworkId);
            var first = questionRows.FirstOrDefault();
            var package = first == null ? null : PaperPackages.Find(first.PaperId);

            return Results.Ok(new HomeworkDetailDto
            {
                Homework = summary,
                PaperId = first?.PaperId ?? "",
                PaperCode = first?.PaperCode ?? "",
                QuestionIds = questionRows.Select(item => item.Id).ToList(),
                PackageSize = package?.Info.Size ?? 0,
                PackageSha256 = package?.Info.Sha256 ?? "",
                MySubmission = mySubmission
            });
        }).RequireAuth();

        app.MapPost("/api/homework/{homeworkId:int}/submit", (int homeworkId, SubmitHomeworkRequest? request, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            if (request is null)
            {
                return Error("请求内容不能为空。");
            }

            var homework = store.GetHomeworkRecord(homeworkId);
            if (homework == null)
            {
                return Error("作业不存在。", 404);
            }

            if (!store.IsStudentInClass(homework.ClassId, user.Id))
            {
                return Forbidden("你不在该作业所属班级中。");
            }

            if (store.GetSubmissionByHomeworkStudent(homeworkId, user.Id) != null)
            {
                return Error("你已经提交过这份作业。", 409);
            }

            var questions = store.GetHomeworkQuestions(homeworkId);
            var questionIds = questions.Select(question => question.Id).ToHashSet(StringComparer.Ordinal);
            if (request.Answers.Any(answer => !questionIds.Contains(answer.QuestionId)))
            {
                return Error("提交内容包含不属于该作业的题目。");
            }

            var result = store.BuildSubmissionResult(
                homework,
                user,
                questions,
                request.Answers,
                DateTime.UtcNow > NormalizeToUtc(homework.DueAt));

            try
            {
                store.CreateSubmission(result);
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 19)
            {
                return Error("你已经提交过这份作业。", 409);
            }

            return Results.Ok(result);
        }).RequireRole(Roles.Student, "只有学生可以提交作业。");

        app.MapGet("/api/homework/{homeworkId:int}/submissions", (int homeworkId, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            var homework = store.GetHomeworkRecord(homeworkId);
            if (homework == null)
            {
                return Error("作业不存在。", 404);
            }

            if (homework.TeacherId != user.Id)
            {
                return Forbidden("没有权限查看该作业。");
            }

            return Results.Ok(store.GetSubmissionsForHomework(homework));
        }).RequireRole(Roles.Teacher, "只有教师可以查看提交情况。");

        app.MapGet("/api/submissions/{submissionId:int}", (int submissionId, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            var record = store.GetSubmissionRecord(submissionId);
            if (record == null)
            {
                return Error("提交记录不存在。", 404);
            }

            var homework = store.GetHomeworkRecord(record.HomeworkId);
            if (homework == null)
            {
                return Error("作业不存在。", 404);
            }

            var allowed = user.Role == Roles.Teacher
                ? homework.TeacherId == user.Id
                : record.StudentId == user.Id;
            if (!allowed)
            {
                return Forbidden("没有权限查看该提交记录。");
            }

            var result = JsonSerializer.Deserialize<SubmissionResultDto>(record.DetailJson, DataStore.JsonOptions);
            if (result == null)
            {
                return Error("提交记录损坏。", 500);
            }

            result.Id = record.Id;
            return Results.Ok(result);
        }).RequireAuth();

        app.MapGet("/api/student/report", (HttpContext context) =>
        {
            return Results.Ok(store.GetStudentReport(context.GetRequiredUser().Id));
        }).RequireRole(Roles.Student, "只有学生可以查看学习报告。");

        app.MapGet("/api/student/mistakes", (HttpContext context) =>
        {
            return Results.Ok(store.GetStudentMistakes(context.GetRequiredUser().Id));
        }).RequireRole(Roles.Student, "只有学生可以查看错题本。");

        app.MapGet("/api/homework/{homeworkId:int}/analysis", (int homeworkId, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            var homework = store.GetHomeworkRecord(homeworkId);
            if (homework == null)
            {
                return Error("作业不存在。", 404);
            }

            if (homework.TeacherId != user.Id)
            {
                return Forbidden("没有权限查看该作业的学情。");
            }

            var analysis = store.GetHomeworkAnalysis(homeworkId);
            return analysis == null ? Error("作业不存在。", 404) : Results.Ok(analysis);
        }).RequireRole(Roles.Teacher, "只有教师可以查看学情分析。");
    }

    private static void MapPractice(WebApplication app, DataStore store)
    {
        app.MapGet("/api/practice/catalog", () =>
        {
            return Results.Ok(store.GetPracticeCatalog());
        }).RequireRole(Roles.Student, "只有学生可以进行专项练习。");

        app.MapPost("/api/practice/start", (StartPracticeRequest? request) =>
        {
            if (request is null)
            {
                return Error("请求内容不能为空。");
            }

            var session = store.GetPracticeSession(request.PaperId ?? "", request.Type);
            if (session == null)
            {
                return Error("没有找到对应的练习题目。", 404);
            }

            // 与作业一致：只给题号和包信息，题目走试卷包下载。
            var package = PaperPackages.Find(session.PaperId);
            return Results.Ok(new PracticeSessionDto
            {
                PaperId = session.PaperId,
                Type = session.Type,
                Title = session.Title,
                QuestionIds = session.Questions.Select(question => question.Id).ToList(),
                PackageSize = package?.Info.Size ?? 0,
                PackageSha256 = package?.Info.Sha256 ?? "",
                // 按题型专项练习没有对应试卷包（同题型题目散落在 7 套卷里，每套各 1~5 题），
                // 没有包就不能让客户端去下载 /api/papers//package（那会拿到 404 "试卷包不存在"）。
                RequiresPackage = package != null,
                // 无需下载包时题目必须随会话一起下发，否则客户端无题可做。
                Questions = package != null ? new List<StudentQuestionDto>() : session.Questions
            });
        }).RequireRole(Roles.Student, "只有学生可以进行专项练习。");

        app.MapPost("/api/practice/submit", (SubmitPracticeRequest? request, HttpContext context) =>
        {
            var user = context.GetRequiredUser();
            if (request is null)
            {
                return Error("请求内容不能为空。");
            }

            var session = store.GetPracticeSession(request.PaperId ?? "", request.Type);
            if (session == null)
            {
                return Error("练习题目已更新，请重新开始。", 409);
            }

            var answers = request.Answers ?? new List<AnswerInput>();
            var questionIds = session.Questions.Select(question => question.Id).ToHashSet(StringComparer.Ordinal);
            if (answers.Any(answer => !questionIds.Contains(answer.QuestionId)))
            {
                return Error("提交内容包含不属于该练习的题目。");
            }

            var questions = store.GetPracticeQuestions(request.PaperId ?? "", request.Type);
            var homework = new HomeworkRecord
            {
                Id = 0,
                Title = session.Title,
                ClassName = "专项练习"
            };

            var result = store.BuildSubmissionResult(homework, user, questions, answers, false);
            result.HomeworkTitle = session.Title;
            result.ClassName = "专项练习";
            store.SavePracticeRecord(user.Id, session.PaperId, session.Type, session.Title, result);
            return Results.Ok(result);
        }).RequireRole(Roles.Student, "只有学生可以进行专项练习。");
    }

    private static IResult Error(string message, int statusCode = 400)
    {
        return ApiResults.Error(message, statusCode);
    }

    private static IResult Forbidden(string message)
    {
        return ApiResults.Forbidden(message);
    }

    /// <summary>
    /// 把请求体里来的时间统一成 UTC。
    /// JSON 里 "2025-03-01T08:00:00" 这种不带时区后缀的字符串反序列化出来是
    /// <see cref="DateTimeKind.Unspecified"/>，如果直接 ToUniversalTime()，
    /// .NET 会把它当成本机时区（校园服务器一般是东八区）再减 8 小时，
    /// 结果截止时间比老师填的早 8 小时，学生被判迟到。
    /// 约定：不带时区的时间按 UTC 解释，带 Z/偏移的按其自身偏移换算。
    /// </summary>
    private static DateTime NormalizeToUtc(DateTime value)
    {
        return value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };
    }

    /// <summary>
    /// 取用于 IP 维度节流的来源地址。
    /// 校园网是纯局域网 HTTP 部署，不经过受信任的反向代理，
    /// 所以只认 TCP 连接的对端地址，不读 X-Forwarded-For —— 那个头客户端可以随便伪造，
    /// 读了等于把限流开关交给攻击者。
    /// </summary>
    private static string ClientAddressOf(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        if (address == null)
        {
            return "unknown";
        }

        // IPv4-mapped IPv6 归一成 IPv4，否则同一台机器可能被算成两个键。
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return address.ToString();
    }
}
