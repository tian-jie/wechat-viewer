using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.FileProviders;

var desktop = DesktopSession.Create(args);
var builder = desktop is null ? WebApplication.CreateBuilder(args) : desktop.CreateBuilder();
builder.Services.AddProblemDetails();
if (desktop is null)
    WebLogin.AddServices(builder.Services);

var app = builder.Build();
var password = desktop is null ? app.Configuration["password"] : null;
var passwordSwitch = Array.FindIndex(args, arg => arg.Equals("--password", StringComparison.OrdinalIgnoreCase));
var missingPasswordValue = passwordSwitch >= 0 &&
    (passwordSwitch == args.Length - 1 || args[passwordSwitch + 1].StartsWith("--", StringComparison.Ordinal));
if (desktop is null && (missingPasswordValue ||
    ((password is not null || app.Configuration.GetValue<bool>("WebLogin:Required")) && string.IsNullOrWhiteSpace(password))))
{
    app.Logger.LogCritical("请通过 --password <密码> 设置非空的网页登录密码。");
    return 1;
}

var archive = new Archive(Path.GetFullPath(
    desktop?.ArchivePath ?? app.Configuration["Archive:Path"] ?? "../../wechat-archive/wxarchive_data",
    app.Environment.ContentRootPath));

var contentTypes = new FileExtensionContentTypeProvider();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    if (context.Request.Path.StartsWithSegments("/api"))
        context.Response.Headers.CacheControl = "no-store";
    await next();
});
if (desktop is not null)
    app.Use(desktop.Authorize);
else if (password is not null)
    WebLogin.Use(app, password);

app.MapGet("/api/sessions", () => archive.Sessions());
app.MapGet("/api/messages", (string talker, string? before, string? through, int? limit) =>
{
    if ((before is not null && through is not null) ||
        !Cursor.TryParse(before ?? through, out var cursor) || string.IsNullOrWhiteSpace(talker))
        return Results.Problem("会话或分页参数无效。", statusCode: 400);
    return Results.Ok(archive.Messages(talker, cursor, through is not null, Math.Clamp(limit ?? 50, 1, 100)));
});
app.MapGet("/api/search", (string q, string? before, int? limit) =>
{
    q = q.Trim();
    if (q.Length is < 1 or > 100 || q.Contains('\0') || !Cursor.TryParse(before, out var cursor))
        return Results.Problem("请输入 1–100 个字符，且使用有效的分页参数。", statusCode: 400);
    return Results.Ok(archive.Search(q, cursor, Math.Clamp(limit ?? 30, 1, 100)));
});
app.MapGet("/api/media/{name}", (string name) =>
{
    var path = archive.MediaPath(name);
    if (path is null)
        return Results.Problem("归档媒体不存在或不可访问。", statusCode: 404);
    var inline = Path.GetExtension(name).ToLowerInvariant() is
        ".jpg" or ".jpeg" or ".png" or ".gif" or ".webp" or ".bmp" or ".mp4" or ".mov" or ".webm"
        or ".m4a" or ".mp3" or ".wav" or ".ogg" or ".aac";
    var mime = inline && contentTypes.TryGetContentType(name, out var type)
        ? type : "application/octet-stream";
    return Results.File(path, mime, inline ? null : name, enableRangeProcessing: true);
});

var webRoot = desktop is null ? Path.GetFullPath("../frontend/dist", app.Environment.ContentRootPath) : null;
using var physicalFrontend = webRoot is not null && Directory.Exists(webRoot) ? new PhysicalFileProvider(webRoot) : null;
IFileProvider? frontend = desktop is null ? physicalFrontend : desktop.Frontend;
if (frontend is not null)
{
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = frontend });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = frontend });
}

try
{
    SQLitePCL.Batteries_V2.Init();
    archive.Verify();
}
catch (SqliteException exception)
{
    app.Logger.LogCritical(exception, "无法打开微信归档。请检查 Archive:Path 和 archive.db：{ArchivePath}", archive.Root);
    if (desktop is not null)
        DesktopSession.ReportError("无法打开微信归档。请确认所选目录包含可读且格式兼容的 archive.db。");
    return 1;
}

if (desktop is not null)
    return await desktop.RunAsync(app);

app.Run();
return 0;

public partial class Program;
