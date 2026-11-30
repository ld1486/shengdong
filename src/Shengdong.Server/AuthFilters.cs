using Shengdong.Shared;

namespace Shengdong.Server;

/// <summary>
/// 统一的接口鉴权过滤器：先确认已登录，再按需检查角色。
/// 让各路由只关心业务逻辑，不再重复写“取用户、判空、判角色”。
/// </summary>
internal sealed class RoleGuardFilter : IEndpointFilter
{
    private readonly string? _requiredRole;
    private readonly string _forbiddenMessage;

    public RoleGuardFilter(string? requiredRole, string forbiddenMessage)
    {
        _requiredRole = requiredRole;
        _forbiddenMessage = forbiddenMessage;
    }

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var user = context.HttpContext.GetUser();
        if (user == null)
        {
            return ApiResults.Unauthorized();
        }

        if (_requiredRole != null && !string.Equals(user.Role, _requiredRole, StringComparison.Ordinal))
        {
            return ApiResults.Forbidden(_forbiddenMessage);
        }

        return await next(context);
    }
}

internal static class EndpointAuthExtensions
{
    public static RouteHandlerBuilder RequireAuth(this RouteHandlerBuilder builder)
    {
        return builder.AddEndpointFilter(new RoleGuardFilter(null, ""));
    }

    public static RouteHandlerBuilder RequireRole(
        this RouteHandlerBuilder builder,
        string role,
        string forbiddenMessage)
    {
        return builder.AddEndpointFilter(new RoleGuardFilter(role, forbiddenMessage));
    }
}

internal static class ApiResults
{
    public static IResult Error(string message, int statusCode = StatusCodes.Status400BadRequest)
    {
        return Results.Json(new ApiError { Message = message }, statusCode: statusCode);
    }

    public static IResult Unauthorized()
    {
        return Error("请先登录。", StatusCodes.Status401Unauthorized);
    }

    public static IResult Forbidden(string message)
    {
        return Error(message, StatusCodes.Status403Forbidden);
    }
}
