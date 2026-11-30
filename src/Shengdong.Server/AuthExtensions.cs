namespace Shengdong.Server;

public static class AuthExtensions
{
    public const string UserItemKey = "shengdong.user";
    public const string TokenItemKey = "shengdong.token";

    public static UserRecord? GetUser(this HttpContext context)
    {
        return context.Items.TryGetValue(UserItemKey, out var value) ? value as UserRecord : null;
    }

    /// <summary>
    /// 取得当前登录用户。仅用于已经挂载 RequireAuth/RequireRole 过滤器的路由。
    /// </summary>
    public static UserRecord GetRequiredUser(this HttpContext context)
    {
        return context.GetUser()
            ?? throw new InvalidOperationException("当前请求没有登录用户，接口缺少鉴权过滤器。");
    }

    public static string? GetToken(this HttpContext context)
    {
        return context.Items.TryGetValue(TokenItemKey, out var value) ? value as string : null;
    }
}
