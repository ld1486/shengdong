using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Shengdong.Shared;

namespace Shengdong.Client;

public sealed class ApiException : Exception
{
    public ApiException(string message, HttpStatusCode statusCode) : base(message)
    {
        StatusCode = statusCode;
    }

    public HttpStatusCode StatusCode { get; }
}

public sealed class ApiClient
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly HttpClient _http = new(new SocketsHttpHandler
    {
        // 服务端开启了 Brotli/Gzip 压缩，客户端需要主动声明并自动解压。
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        // 局域网内建链应当是毫秒级，5 秒连不上就直接给出提示，不让用户干等。
        ConnectTimeout = TimeSpan.FromSeconds(5)
    })
    {
        // 原来 30 秒会让“服务器没开”看起来像卡死，改成 12 秒快速失败。
        Timeout = TimeSpan.FromSeconds(12)
    };

    public string BaseUrl { get; private set; } = "http://localhost:5180";
    public string? Token { get; private set; }
    public UserDto? User { get; private set; }

    public void Configure(string baseUrl)
    {
        BaseUrl = NormalizeBaseUrl(baseUrl);
    }

    public static string NormalizeBaseUrl(string? value)
    {
        var url = (value ?? "").Trim();
        if (url.Length == 0)
        {
            url = "http://localhost:5180";
        }

        if (!url.Contains("://", StringComparison.Ordinal))
        {
            url = "http://" + url;
        }

        url = url.TrimEnd('/');
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("服务器地址格式不正确，例如 http://192.168.1.10:5180");
        }

        return url;
    }

    public void SetSession(AuthResponse auth)
    {
        Token = auth.Token;
        User = auth.User;
    }

    public void RestoreSession(string token, UserDto user)
    {
        Token = token;
        User = user;
    }

    public void SetToken(string? token)
    {
        Token = token;
    }

    public void ClearSession()
    {
        Token = null;
        User = null;
    }

    /// <summary>
    /// 启动时预热一次连接：提前完成 DNS、TCP 握手与首个请求的 JIT，
    /// 用户点登录/切页面时不再等首次建链。
    /// </summary>
    public async Task WarmupAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var response = await _http.GetAsync($"{BaseUrl}/api/health", timeout.Token);
        }
        catch
        {
            // 服务器未启动也不影响本地界面。
        }
    }

    public async Task<AuthResponse> LoginAsync(string phone, string password, CancellationToken ct = default)
    {
        return await PostAsync<AuthResponse>("/api/auth/login", new LoginRequest
        {
            Phone = phone,
            Password = password
        }, ct);
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        return await PostAsync<AuthResponse>("/api/auth/register", request, ct);
    }

    public async Task<UserDto> GetMeAsync(CancellationToken ct = default)
    {
        return await GetAsync<UserDto>("/api/me", ct);
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            await PostAsync<JsonElement>("/api/auth/logout", new { }, ct);
        }
        catch
        {
            // 本地退出不依赖服务器是否可达。
        }
        finally
        {
            ClearSession();
        }
    }

    public async Task<List<ClassDto>> GetClassesAsync(CancellationToken ct = default)
    {
        return await GetAsync<List<ClassDto>>("/api/classes", ct);
    }

    public async Task<ClassDto> CreateClassAsync(string name, CancellationToken ct = default)
    {
        return await PostAsync<ClassDto>("/api/classes", new CreateClassRequest { Name = name }, ct);
    }

    public async Task<ClassDto> JoinClassAsync(string joinCode, CancellationToken ct = default)
    {
        return await PostAsync<ClassDto>("/api/classes/join", new JoinClassRequest { JoinCode = joinCode }, ct);
    }

    public async Task<List<ClassStudentDto>> GetClassStudentsAsync(int classId, CancellationToken ct = default)
    {
        return await GetAsync<List<ClassStudentDto>>($"/api/classes/{classId}/students", ct);
    }

    public async Task<List<QuestionBankItemDto>> GetQuestionBankAsync(CancellationToken ct = default)
    {
        return await GetAsync<List<QuestionBankItemDto>>("/api/questions", ct);
    }

    public async Task<ImportResultDto> ImportQuestionsAsync(List<PaperSeed> papers, CancellationToken ct = default)
    {
        return await PostAsync<ImportResultDto>("/api/questions/import", papers, ct);
    }

    /// <summary>服务器只返回试卷名称与统计，题目内容需要下载试卷包。</summary>
    public Task<List<PaperPackageInfoDto>> GetPapersAsync(CancellationToken ct = default)
    {
        return GetAsync<List<PaperPackageInfoDto>>("/api/papers", ct);
    }

    /// <summary>下载整套试卷的 zip 包，progress 按字节回报。</summary>
    public async Task<byte[]> DownloadPaperPackageAsync(string paperId, IProgress<double>? progress, CancellationToken ct)
    {
        using var response = await SendAsync(
            HttpMethod.Get,
            $"/api/papers/{Uri.EscapeDataString(paperId)}/package",
            null,
            ct);

        var total = response.Content.Headers.ContentLength ?? 0;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream(total > 0 ? (int)total : 0);
        var chunk = new byte[81920];
        long read = 0;
        int count;
        while ((count = await stream.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, count);
            read += count;
            if (total > 0)
            {
                progress?.Report((double)read / total);
            }
        }

        progress?.Report(1);
        return buffer.ToArray();
    }

    public async Task<List<HomeworkSummaryDto>> GetHomeworkAsync(int? classId = null, CancellationToken ct = default)
    {
        var path = classId.HasValue ? $"/api/homework?classId={classId.Value}" : "/api/homework";
        return await GetAsync<List<HomeworkSummaryDto>>(path, ct);
    }

    public async Task<HomeworkDetailDto> GetHomeworkDetailAsync(int homeworkId, CancellationToken ct = default)
    {
        return await GetAsync<HomeworkDetailDto>($"/api/homework/{homeworkId}", ct);
    }

    public async Task<int> CreateHomeworkAsync(CreateHomeworkRequest request, CancellationToken ct = default)
    {
        var result = await PostAsync<JsonElement>("/api/homework", request, ct);
        return result.TryGetProperty("id", out var id) ? id.GetInt32() : 0;
    }

    public async Task<SubmissionResultDto> SubmitHomeworkAsync(
        int homeworkId,
        List<AnswerInput> answers,
        CancellationToken ct = default)
    {
        return await PostAsync<SubmissionResultDto>(
            $"/api/homework/{homeworkId}/submit",
            new SubmitHomeworkRequest { Answers = answers },
            ct);
    }

    public async Task<List<SubmissionListItemDto>> GetHomeworkSubmissionsAsync(int homeworkId, CancellationToken ct = default)
    {
        return await GetAsync<List<SubmissionListItemDto>>($"/api/homework/{homeworkId}/submissions", ct);
    }

    public async Task<SubmissionResultDto> GetSubmissionAsync(int submissionId, CancellationToken ct = default)
    {
        return await GetAsync<SubmissionResultDto>($"/api/submissions/{submissionId}", ct);
    }

    public async Task<StudentReportDto> GetReportAsync(CancellationToken ct = default)
    {
        return await GetAsync<StudentReportDto>("/api/student/report", ct);
    }

    public async Task<MistakeBookDto> GetMistakesAsync(CancellationToken ct = default)
    {
        return await GetAsync<MistakeBookDto>("/api/student/mistakes", ct);
    }

    public async Task<PracticeCatalogDto> GetPracticeCatalogAsync(CancellationToken ct = default)
    {
        return await GetAsync<PracticeCatalogDto>("/api/practice/catalog", ct);
    }

    public async Task<PracticeSessionDto> StartPracticeAsync(StartPracticeRequest request, CancellationToken ct = default)
    {
        return await PostAsync<PracticeSessionDto>("/api/practice/start", request, ct);
    }

    public async Task<SubmissionResultDto> SubmitPracticeAsync(SubmitPracticeRequest request, CancellationToken ct = default)
    {
        return await PostAsync<SubmissionResultDto>("/api/practice/submit", request, ct);
    }

    public async Task<HomeworkAnalysisDto> GetHomeworkAnalysisAsync(int homeworkId, CancellationToken ct = default)
    {
        return await GetAsync<HomeworkAnalysisDto>($"/api/homework/{homeworkId}/analysis", ct);
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, ct);
        return await ReadAsync<T>(response, ct);
    }

    private async Task<T> PostAsync<T>(string path, object body, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Post, path, body, ct);
        return await ReadAsync<T>(response, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        object? body,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, $"{BaseUrl}{path}");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(Token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        }

        if (body != null)
        {
            request.Content = JsonContent.Create(body, options: JsonOptions);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new ApiException("连接服务器超时，请检查服务器地址和网络。", HttpStatusCode.RequestTimeout);
        }
        catch (HttpRequestException)
        {
            throw new ApiException("无法连接服务器，请确认服务器已启动，并检查地址和防火墙。", HttpStatusCode.ServiceUnavailable);
        }

        if (!response.IsSuccessStatusCode)
        {
            var statusCode = response.StatusCode;
            var message = await ReadErrorAsync(response, ct);
            response.Dispose();
            throw new ApiException(message, statusCode);
        }

        return response;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        var stream = await response.Content.ReadAsStreamAsync(ct);
        var value = await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, ct);
        if (value == null)
        {
            throw new ApiException("服务器返回了空数据。", response.StatusCode);
        }

        return value;
    }

    private static async Task<string> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                var error = JsonSerializer.Deserialize<ApiError>(text, JsonOptions);
                if (!string.IsNullOrWhiteSpace(error?.Message))
                {
                    return error.Message;
                }
            }
            catch (JsonException)
            {
                // 非 JSON 错误响应，使用状态码兜底。
            }
        }

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "登录已失效，请重新登录。",
            HttpStatusCode.Forbidden => "没有权限执行此操作。",
            HttpStatusCode.NotFound => "请求的内容不存在。",
            HttpStatusCode.Conflict => "数据已存在或已被提交。",
            _ => $"服务器返回错误（{(int)response.StatusCode}）。"
        };
    }
}
