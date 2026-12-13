using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.FileProviders;

sealed class DesktopSession(string archivePath)
{
    private const string Cookie = "wechat-viewer-session";
    private readonly string bootstrapToken = RandomNumberGenerator.GetHexString(64);
    private readonly string sessionToken = RandomNumberGenerator.GetHexString(64);
    private int bootstrapped;

    public string ArchivePath { get; } = archivePath;

    public static DesktopSession? Create(string[] args)
    {
#if DESKTOP_BUNDLE
        if (args is not ["--desktop", var path] || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("桌面后端需要由微信聊天归档应用启动。");
        return new(path);
#else
        return null;
#endif
    }

    public IFileProvider Frontend => new ManifestEmbeddedFileProvider(typeof(DesktopSession).Assembly, "desktop-web");

    public WebApplicationBuilder CreateBuilder()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        // Suppress routine request logging so the one-time bootstrap URL is not logged.
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
        builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
        builder.WebHost.ConfigureKestrel(options =>
        {
            // Ignore configured endpoints so the desktop listener cannot be exposed by ambient settings.
            options.Configure(new ConfigurationBuilder().Build(), reloadOnChange: false);
            options.Listen(IPAddress.Loopback, 0);
        });
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(2));
        return builder;
    }

    public async Task Authorize(HttpContext context, RequestDelegate next)
    {
        context.Response.Headers.CacheControl = "no-store";
        var request = context.Request;
        if (request.Host.Host != "127.0.0.1" || request.Host.Port != context.Connection.LocalPort)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (HttpMethods.IsGet(request.Method) && request.Path.Value == $"/_desktop/{bootstrapToken}" &&
            Interlocked.Exchange(ref bootstrapped, 1) == 0)
        {
            context.Response.Cookies.Append(Cookie, sessionToken, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
            });
            context.Response.Redirect("/");
            return;
        }

        if (!request.Cookies.TryGetValue(Cookie, out var supplied) || supplied != sessionToken)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next(context);
    }

    public async Task<int> RunAsync(WebApplication app)
    {
        await using (app)
        {
            try
            {
                await app.StartAsync();
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException)
            {
                app.Logger.LogCritical(exception, "无法启动本机归档服务。");
                ReportError("无法启动本机归档服务。");
                return 1;
            }

            Console.WriteLine($"WV_READY {app.Urls.Single()}/_desktop/{bootstrapToken}");
            Console.Out.Flush();
            _ = WatchParentAsync(app.Lifetime, app.Logger);
            await app.WaitForShutdownAsync();
            return 0;
        }
    }

    public static void ReportError(string message) => Console.WriteLine($"WV_ERROR {message}");

    private static async Task WatchParentAsync(IHostApplicationLifetime lifetime, ILogger logger)
    {
        try
        {
            using var input = Console.OpenStandardInput();
            await input.CopyToAsync(Stream.Null);
        }
        catch (IOException exception)
        {
            logger.LogWarning(exception, "无法读取桌面应用的控制管道。");
        }
        finally
        {
            lifetime.StopApplication();
        }
    }
}
