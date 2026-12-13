using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

static class WebLogin
{
    private const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    private const string LoginPath = "/login";

    public static void AddServices(IServiceCollection services)
    {
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddAuthentication(Scheme).AddCookie(options =>
        {
            options.Cookie.Name = "wechat-viewer-web";
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.ExpireTimeSpan = TimeSpan.FromHours(12);
            options.SlidingExpiration = false;
        });
        services.AddAntiforgery();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
        });
    }

    public static void Use(WebApplication app, string password)
    {
        var expectedHash = Hash(password);
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            var isLogin = context.Request.Path == LoginPath;
            context.Response.Headers.CacheControl = isLogin ? "no-cache, no-store" : "no-store";
            if (isLogin || context.User.Identity?.IsAuthenticated == true)
                await next();
            else if (context.Request.Path.StartsWithSegments("/api"))
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            else
                context.Response.Redirect(LoginPath);
        });
        app.UseRateLimiter();

        app.MapGet(LoginPath, (HttpContext context, IAntiforgery antiforgery) =>
            context.User.Identity?.IsAuthenticated == true ? Results.Redirect("/") : ShowForm(context, antiforgery));
        app.MapPost(LoginPath, async (HttpContext context, IAntiforgery antiforgery) =>
        {
            if (!context.Request.HasFormContentType || !await antiforgery.IsRequestValidAsync(context))
                return Results.Problem("登录请求无效，请刷新登录页面后重试。", statusCode: 400);

            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            if (form["password"].Count != 1 ||
                !CryptographicOperations.FixedTimeEquals(Hash(form["password"].ToString()), expectedHash))
                return ShowForm(context, antiforgery, failed: true);

            await context.SignInAsync(Scheme, new ClaimsPrincipal(new ClaimsIdentity(Scheme)));
            return Results.Redirect("/");
        }).RequireRateLimiting("login");
    }

    private static byte[] Hash(string password) => SHA256.HashData(Encoding.UTF8.GetBytes(password));

    private static IResult ShowForm(HttpContext context, IAntiforgery antiforgery, bool failed = false)
    {
        var tokens = antiforgery.GetAndStoreTokens(context);
        var field = HtmlEncoder.Default.Encode(tokens.FormFieldName);
        var token = HtmlEncoder.Default.Encode(tokens.RequestToken!);
        var error = failed ? "<p role=\"alert\">密码错误，请重试。</p>" : "";
        return Results.Content($"""
            <!doctype html>
            <html lang="zh-CN">
            <head>
              <meta charset="utf-8">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>登录 - 微信聊天归档</title>
            </head>
            <body>
              <main>
                <h1>微信聊天归档</h1>
                {error}
                <form action="{LoginPath}" method="post">
                  <input type="hidden" name="{field}" value="{token}">
                  <label for="password">访问密码</label>
                  <input id="password" name="password" type="password" autocomplete="current-password" required>
                  <button type="submit">登录</button>
                </form>
              </main>
            </body>
            </html>
            """, "text/html; charset=utf-8", statusCode: failed ? 401 : 200);
    }
}
