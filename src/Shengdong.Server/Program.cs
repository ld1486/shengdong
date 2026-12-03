using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.Caching.Memory;
using Shengdong.Server;
using Shengdong.Shared;

Console.OutputEncoding = Encoding.UTF8;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory
});

// 题库、作业和成绩都是 JSON，压缩后局域网传输量可以降到原来的三分之一左右。
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(
    options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(
    options => options.Level = CompressionLevel.Fastest);
// 会话令牌短时缓存：避免每个请求都查一次数据库，登出时主动失效。
builder.Services.AddMemoryCache();

var listenUrl = builder.Configuration["Urls"] ?? "http://0.0.0.0:5180";
builder.WebHost.UseUrls(listenUrl);

// 配置了 PFX 证书后，把 Urls 改成 https://... 即可直接启用 HTTPS。
var httpsCertificate = builder.Configuration["HttpsCertificate"];
if (!string.IsNullOrWhiteSpace(httpsCertificate))
{
    var certificatePath = Path.IsPathRooted(httpsCertificate)
        ? httpsCertificate
        : Path.Combine(AppContext.BaseDirectory, httpsCertificate);
    if (!File.Exists(certificatePath))
    {
        throw new FileNotFoundException($"HTTPS 证书文件不存在：{certificatePath}", certificatePath);
    }

    var certificate = X509CertificateLoader.LoadPkcs12FromFile(
        certificatePath,
        builder.Configuration["HttpsCertificatePassword"]);
    builder.WebHost.ConfigureKestrel(options =>
        options.ConfigureHttpsDefaults(https => https.ServerCertificate = certificate));
}

var databasePath = builder.Configuration["DatabasePath"] ?? "data/shengdong.db";
if (!Path.IsPathRooted(databasePath))
{
    databasePath = Path.Combine(AppContext.BaseDirectory, databasePath);
}

var store = new DataStore(databasePath);
var papers = SeedLoader.LoadPapers();
var papersUpdated = store.ImportPapersIfChanged(papers, SeedLoader.Fingerprint());

// 题库未变（fingerprint 一致）时跳过重新打包，直接复用已有 zip 的大小与校验和。
var dataDirectory = Path.GetDirectoryName(databasePath) ?? AppContext.BaseDirectory;
PaperPackages.Build(Path.Combine(dataDirectory, "packages"), papers, rebuild: papersUpdated);

var app = builder.Build();

// 统一异常处理：未捕获异常返回 JSON，而不是裸 500 或空响应。
app.UseExceptionHandler(errorApp =>
{
    errorApp.Run(async context =>
    {
        var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
        var statusCode = error is BadHttpRequestException badRequest
            ? badRequest.StatusCode
            : StatusCodes.Status500InternalServerError;
        var message = statusCode == StatusCodes.Status500InternalServerError
            ? "服务器内部错误，请稍后重试。"
            : "请求格式不正确。";
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsJsonAsync(new ApiError { Message = message });
    });
});

app.UseResponseCompression();

// 手机端资源版本号：按 app.css / app.js 的修改时间和大小算指纹，直接注入。
// 以前是手写在 index.html 的 ?v= 和 sw.js 的 CACHE 名里，改了样式忘升版本号，
// WebView / PWA 就会一直拿旧文件（改完没效果，很难查）。
var webRootPath = app.Environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    var isIndex = path.Equals("/m/index.html", StringComparison.OrdinalIgnoreCase)
                  || path.Equals("/m/", StringComparison.OrdinalIgnoreCase);
    var isServiceWorker = path.Equals("/m/sw.js", StringComparison.OrdinalIgnoreCase);
    if (!isIndex && !isServiceWorker)
    {
        await next();
        return;
    }

    var originalBody = context.Response.Body;
    using var buffer = new MemoryStream();
    context.Response.Body = buffer;
    try
    {
        await next();
    }
    finally
    {
        context.Response.Body = originalBody;
    }

    if (context.Response.StatusCode != StatusCodes.Status200OK)
    {
        buffer.Position = 0;
        await buffer.CopyToAsync(originalBody);
        return;
    }

    buffer.Position = 0;
    using var reader = new StreamReader(buffer, Encoding.UTF8);
    var text = await reader.ReadToEndAsync();

    var cssVersion = MobileAssetVersion(webRootPath, "m/app.css");
    var jsVersion = MobileAssetVersion(webRootPath, "m/app.js");
    if (isIndex)
    {
        text = Regex.Replace(text, "(app\\.css)\\?v=[^\"']*", "$1?v=" + cssVersion);
        text = Regex.Replace(text, "(app\\.js)\\?v=[^\"']*", "$1?v=" + jsVersion);
    }
    else
    {
        text = Regex.Replace(text, "const CACHE = 'shengdong-mobile-[^']*'",
            $"const CACHE = 'shengdong-mobile-{cssVersion}-{jsVersion}'");
    }

    var bytes = Encoding.UTF8.GetBytes(text);
    context.Response.ContentLength = bytes.Length;
    context.Response.Headers.CacheControl = "no-cache";
    await originalBody.WriteAsync(bytes);
});

var contentTypeProvider = new FileExtensionContentTypeProvider();
contentTypeProvider.Mappings[".webmanifest"] = "application/manifest+json";
contentTypeProvider.Mappings[".apk"] = "application/vnd.android.package-archive";
app.UseStaticFiles(new StaticFileOptions { ContentTypeProvider = contentTypeProvider });

// 手机端入口：/m 直接打开 PWA（/m 与 /m/ 由路由统一处理）。
// 重定向必须带上原始查询串，否则 /m/?role=teacher、?tab=me 这类入口会丢参数。
app.MapGet("/m", (HttpRequest request) => Results.Redirect("/m/index.html" + request.QueryString.Value));

// 安卓安装包下载页：/app 直接打开。
app.MapGet("/app", (HttpRequest request) => Results.Redirect("/app/index.html" + request.QueryString.Value));

// iPhone 安装说明页：/ios 直接打开。
app.MapGet("/ios", (HttpRequest request) => Results.Redirect("/ios/index.html" + request.QueryString.Value));

// iOS Web Clip 描述文件：按访问地址生成，装完主屏幕出现“声动”图标并全屏打开手机端。
// 不需要 Mac 或签名，iOS 直接在 Safari 里安装即可。
app.MapGet("/ios/profile.mobileconfig", (HttpContext context, IWebHostEnvironment env) =>
{
    var baseUrl = $"{context.Request.Scheme}://{context.Request.Host}";
    var webRoot = env.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
    var icon = ReadIcon(Path.Combine(webRoot, "m", "icons", "icon-512.png"));
    var profile = BuildWebClipProfile(baseUrl, icon);
    return Results.File(
        Encoding.UTF8.GetBytes(profile),
        "application/x-apple-aspen-config",
        "shengdong.mobileconfig");
});

app.Use(async (context, next) =>
{
    var header = context.Request.Headers.Authorization.ToString();
    if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
    {
        var token = header[7..].Trim();
        if (token.Length > 0)
        {
            var cache = context.RequestServices.GetRequiredService<IMemoryCache>();
            if (!cache.TryGetValue(token, out UserRecord? user))
            {
                user = store.GetUserByToken(token);
                if (user != null)
                {
                    cache.Set(token, user, new MemoryCacheEntryOptions
                    {
                        SlidingExpiration = TimeSpan.FromMinutes(5),
                        AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30)
                    });
                }
            }

            if (user != null)
            {
                context.Items[AuthExtensions.UserItemKey] = user;
                context.Items[AuthExtensions.TokenItemKey] = token;
            }
        }
    }

    await next();
});

ApiEndpoints.Map(app, store, builder.Configuration);

// 等 Kestrel 真正开始监听后再打印地址，端口被占用时不会给出误导性的“监听成功”。
app.Lifetime.ApplicationStarted.Register(() =>
{
    Console.WriteLine("========================================");
    Console.WriteLine("  声动校园版 · 服务器");
    Console.WriteLine("========================================");
    Console.WriteLine($"题库题目：{store.CountQuestions()} 道{(papersUpdated ? "（已同步内置题库）" : "")}");
    Console.WriteLine($"数据库：{store.DatabasePath}");
    var scheme = listenUrl.StartsWith("https", StringComparison.OrdinalIgnoreCase) ? "https" : "http";
    Console.WriteLine($"监听地址：{listenUrl}");
    Console.WriteLine($"本机访问：{scheme}://localhost:{GetPort(listenUrl)}");
    var lanAddresses = GetLanAddresses();
    if (lanAddresses.Count > 0)
    {
        Console.WriteLine("局域网访问：");
        foreach (var address in lanAddresses)
        {
            Console.WriteLine($"  {scheme}://{address}:{GetPort(listenUrl)}");
        }
    }
    else
    {
        Console.WriteLine("局域网访问：未检测到可用 IPv4 地址");
    }
    var inviteCode = builder.Configuration["TeacherInviteCode"];
    Console.WriteLine(string.IsNullOrWhiteSpace(inviteCode)
        ? "教师注册邀请码：未配置（教师注册已禁用，请设置 TeacherInviteCode）"
        : $"教师注册邀请码：{inviteCode}");
    Console.WriteLine("按 Ctrl+C 停止服务器。");
    Console.WriteLine("========================================");
});

app.Run();

static int GetPort(string url)
{
    return Uri.TryCreate(url.Replace("0.0.0.0", "localhost"), UriKind.Absolute, out var uri)
        ? uri.Port
        : 5180;
}

static List<string> GetLanAddresses()
{
    try
    {
        return Dns.GetHostAddresses(Dns.GetHostName())
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address))
            .Select(address => address.ToString())
            .Distinct()
            .ToList();
    }
    catch
    {
        return new List<string>();
    }
}

// Web Clip 描述文件：安装后主屏幕生成图标，点击即全屏打开 /m/，不需要 Mac 或企业签名。
static string BuildWebClipProfile(string baseUrl, byte[] icon)
{
    var iconData = icon.Length == 0 ? string.Empty : Convert.ToBase64String(icon);
    var url = $"{baseUrl}/m/";
    return $"""
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>PayloadContent</key>
	<array>
		<dict>
			<key>FullScreen</key>
			<true/>
			<key>Icon</key>
			<data>{iconData}</data>
			<key>IgnoreManifestScope</key>
			<true/>
			<key>IsRemovable</key>
			<true/>
			<key>Label</key>
			<string>声动</string>
			<key>PayloadDescription</key>
			<string>把声动放到主屏幕，像 App 一样全屏使用。</string>
			<key>PayloadDisplayName</key>
			<string>声动</string>
			<key>PayloadIdentifier</key>
			<string>cn.shengdong.app.webclip</string>
			<key>PayloadType</key>
			<string>com.apple.webClip.managed</string>
			<key>PayloadUUID</key>
			<string>7A4D2C3B-1F5E-4C88-9D2F-2B3C4D5E6F70</string>
			<key>PayloadVersion</key>
			<integer>1</integer>
			<key>URL</key>
			<string>{url}</string>
		</dict>
	</array>
	<key>PayloadDisplayName</key>
	<string>声动</string>
	<key>PayloadIdentifier</key>
	<string>cn.shengdong.app</string>
	<key>PayloadOrganization</key>
	<string>声动</string>
	<key>PayloadRemovalDisallowed</key>
	<false/>
	<key>PayloadType</key>
	<string>Configuration</string>
	<key>PayloadUUID</key>
	<string>6F3C1B2A-9E4D-4B77-8C1E-1A2B3C4D5E6F</string>
	<key>PayloadVersion</key>
	<integer>1</integer>
</dict>
</plist>
""";
}

static byte[] ReadIcon(string path)
{
    try
    {
        return File.Exists(path) ? File.ReadAllBytes(path) : Array.Empty<byte>();
    }
    catch
    {
        return Array.Empty<byte>();
    }
}

/// <summary>
/// 用文件的修改时间与大小算一个短指纹，改了内容指纹就变。
/// 比读文件内容算哈希便宜，开发时反复请求也不心疼。
/// </summary>
static string MobileAssetVersion(string webRoot, params string[] relativePaths)
{
    var sb = new StringBuilder();
    foreach (var relative in relativePaths)
    {
        var path = Path.Combine(webRoot, relative.Replace('/', Path.DirectorySeparatorChar));
        var info = new FileInfo(path);
        sb.Append(relative).Append(':')
          .Append(info.Exists ? info.LastWriteTimeUtc.Ticks : 0).Append(':')
          .Append(info.Exists ? info.Length : 0).Append(';');
    }
    var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
    return Convert.ToHexString(hash)[..8].ToLowerInvariant();
}
