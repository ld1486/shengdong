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

// 本项目是控制台自托管的小型服务端，校园机上普通用户没有写 Windows 事件日志的权限。
// 默认的 EventLog 提供程序一旦写日志失败，会把异常处理本身也带崩（响应写一半断连），
// 因此这里只保留控制台输出。
builder.Logging.ClearProviders();
builder.Logging.AddSimpleConsole(options =>
{
    options.SingleLine = true;
    options.TimestampFormat = "HH:mm:ss ";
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

// /ios/profile.mobileconfig 里的 URL 是用请求的 Host 头拼出来的，而 Host 头完全由客户端决定。
// 不校验的话，任何人带一个伪造的 Host 请求这个接口，就能拿到一份把主屏幕图标指向
// 外部站点的描述文件，再诱导学生去装。这里启动时先算好「本机认可的地址」白名单：
// localhost、监听地址本身、以及本机所有局域网 IPv4；请求 Host 不在名单内就回退到第一个局域网 IP。
var lanAddresses = GetLanAddresses();
var trustedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "localhost", "127.0.0.1", "::1" };
if (Uri.TryCreate(listenUrl.Replace("0.0.0.0", "localhost").Replace("*", "localhost"), UriKind.Absolute, out var listenUri)
    && !string.IsNullOrWhiteSpace(listenUri.Host))
{
    trustedHosts.Add(listenUri.Host);
}

foreach (var address in lanAddresses)
{
    trustedHosts.Add(address);
}

// 安全响应头：放在最前面，保证静态页、API、异常响应都带上。
// CSP 取值说明（先看过 wwwroot/m/index.html 和 app.js 才定的）：
//   - index.html 里有一段内联脚本（加载样式前定明暗主题），所以 script-src 必须放 'unsafe-inline'；
//   - ios/app 两个说明页有内联 <style> 和 style= 属性，所以 style-src 也要 'unsafe-inline'；
//   - 页面资源全部同源（app.css / app.js / icons、接口都是 /api），不加载任何 CDN，所以不需要放开外部源；
//   - connect-src 'self' 覆盖 app.js 里的 fetch('/api/...')；worker-src 缺省回落到 default-src，sw.js 同源可用。
// 不加 Strict-Transport-Security：本项目是校园局域网 HTTP 部署，加了只会让浏览器以后强制 https 反而打不开。
const string SecurityPolicy =
    "default-src 'self'; " +
    "base-uri 'self'; " +
    "object-src 'none'; " +
    "frame-ancestors 'self'; " +
    "form-action 'self'; " +
    "script-src 'self' 'unsafe-inline'; " +
    "style-src 'self' 'unsafe-inline'; " +
    "img-src 'self' data:; " +
    "font-src 'self' data:; " +
    "media-src 'self' blob: data:; " +
    "connect-src 'self'";

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    // 禁止浏览器猜 MIME（上传/下载的 .zip、.mobileconfig 被当成 HTML 执行是常见 XSS 入口）。
    headers["X-Content-Type-Options"] = "nosniff";
    // 允许同源内嵌（安卓壳 WebView 用 file:// 加载本地壳、再同源请求页面；iOS 描述文件页也用得上），
    // 但不允许被外部站点套 iframe（防点击劫持）。
    headers["X-Frame-Options"] = "SAMEORIGIN";
    // 不把完整 URL（含查询串里的 role/tab、接口路径）带到外部站点。
    headers["Referrer-Policy"] = "no-referrer";
    // 听说训练只要麦克风；摄像头、定位、支付、USB 等一律不给，避免被页面里的第三方脚本利用。
    headers["Permissions-Policy"] = "microphone=(self), camera=(), geolocation=(), payment=(), usb=(), magnetometer=(), gyroscope=(), accelerometer=()";
    headers["Content-Security-Policy"] = SecurityPolicy;
    await next();
});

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
    // 这个分支自己接管了响应体写入，必须把压缩中间件可能留下的痕迹清掉：
    //   1) ContentLength 不能留着上层算出的旧值，否则长度对不上，页面会被截断或一直等到超时；
    //   2) Content-Encoding 若仍是 gzip/br，但下面写的是未压缩字节，浏览器解压会直接报错白屏。
    // 两个头都归零/删除后，ResponseCompression 在写回包时不会再套一层，页面内容与版本注入都保持完整。
    context.Response.ContentLength = null;
    context.Response.Headers.Remove("Content-Encoding");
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

// 题库插图只存在于程序集嵌入资源里，磁盘上没有物理文件。
// 下载过试卷包的练习用的是包内副本（客户端已换成 dataURL），但按题型专项练习没有试卷包，
// 题目里仍是 assets/xxx.png 相对地址 —— 不从这里兜住就是一片碎图，picture 题直接没法答。
app.MapGet("/m/assets/{name}", (string name, HttpContext context) =>
{
    if (!EmbeddedAssets.TryGet(name, out var bytes))
    {
        return Results.NotFound();
    }

    // 图片内容随题库走，改了题库文件名也多半跟着变；给一天缓存足够，头部已不允许被缓存劫持。
    context.Response.Headers.CacheControl = "public, max-age=86400";
    return Results.File(bytes, "image/png");
});

// 安卓安装包下载页：/app 直接打开。
app.MapGet("/app", (HttpRequest request) => Results.Redirect("/app/index.html" + request.QueryString.Value));

// iPhone 安装说明页：/ios 直接打开。
app.MapGet("/ios", (HttpRequest request) => Results.Redirect("/ios/index.html" + request.QueryString.Value));

// iOS Web Clip 描述文件：按访问地址生成，装完主屏幕出现“声动”图标并全屏打开手机端。
// 不需要 Mac 或签名，iOS 直接在 Safari 里安装即可。
app.MapGet("/ios/profile.mobileconfig", (HttpContext context, IWebHostEnvironment env) =>
{
    var baseUrl = $"{context.Request.Scheme}://{ResolveProfileHost(context.Request, trustedHosts, lanAddresses, GetPort(listenUrl))}";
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
        : $"教师注册邀请码：{MaskSecret(inviteCode)}（已配置；完整值只在 appsettings.json / 环境变量里看，不写日志）");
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

// 打印邀请码时只留首尾各 2 位：控制台横幅会被截图、贴进班级群、写进运维记录，
// 明文邀请码出现在这些地方等于教师注册开关被公开。长度不足 6 位就整体打星，避免露太多。
static string MaskSecret(string secret)
{
    if (string.IsNullOrEmpty(secret))
    {
        return "";
    }

    if (secret.Length < 6)
    {
        return new string('*', secret.Length);
    }

    return secret[..2] + new string('*', secret.Length - 4) + secret[^2..];
}

// 校验 Host 头：只接受启动时认定的本机/局域网地址，
// 不在白名单里就退回第一个局域网 IP；连局域网 IP 都没探测到时，用 localhost。
// 端口一律用服务器实际监听的端口，不采信 Host 头里的端口 —— 客户端指定别的端口没有意义，
// 只会生成一个打不开的下载地址。
static string ResolveProfileHost(HttpRequest request, HashSet<string> trustedHosts, List<string> lanAddresses, int listenPort)
{
    var fallback = lanAddresses.Count > 0 ? lanAddresses[0] : "localhost";
    var host = request.Host;
    if (!host.HasValue || string.IsNullOrWhiteSpace(host.Host))
    {
        return $"{fallback}:{listenPort}";
    }

    // HostString.Host 对 IPv6 会去掉方括号，这里按去掉括号后再比对。
    var hostName = host.Host.Trim('[', ']');
    if (!trustedHosts.Contains(hostName))
    {
        return $"{fallback}:{listenPort}";
    }

    return $"{hostName}:{listenPort}";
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
