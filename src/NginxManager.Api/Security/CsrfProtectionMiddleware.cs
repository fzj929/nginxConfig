using System.Security.Cryptography;

namespace NginxManager.Api.Security;

public sealed class CsrfProtectionMiddleware(RequestDelegate next)
{
    public const string CookieName = "XSRF-TOKEN";

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.User.Identity?.IsAuthenticated == true && !HttpMethods.IsGet(context.Request.Method) &&
            !HttpMethods.IsHead(context.Request.Method) && !HttpMethods.IsOptions(context.Request.Method))
        {
            var cookie = context.Request.Cookies[CookieName];
            var header = context.Request.Headers["X-CSRF-TOKEN"].FirstOrDefault();
            if (string.IsNullOrWhiteSpace(cookie) || string.IsNullOrWhiteSpace(header) ||
                !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(cookie), System.Text.Encoding.UTF8.GetBytes(header)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new { message = "CSRF 校验失败，请刷新页面后重试。" });
                return;
            }
        }
        await next(context);
    }

    public static void IssueToken(HttpResponse response, bool secure)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = false, Secure = secure, SameSite = SameSiteMode.Strict, IsEssential = true, Path = "/"
        });
    }
}

