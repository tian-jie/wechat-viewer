using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace WechatViewer.Tests;

public sealed class ArchiveTests(ArchiveFixture archive) : IClassFixture<ArchiveFixture>
{
    [Fact]
    public async Task SessionsAndSameSecondPagination()
    {
        var writeTime = archive.DatabaseWriteTime;
        using var client = archive.CreateClient();
        var sessions = await Read<Session[]>(client, "/api/sessions");
        var group = sessions[0];
        Assert.Equal(("周末讨论组", "记得带雨伞。", 5L), (group.Name, group.Text, group.Count));
        Assert.Equal(("friend", "阿青"), (group.Sender, group.SenderName));

        var path = $"/api/messages?talker={Encode(group.Talker)}&limit=2";
        var page = await Read<Page>(client, path);
        Assert.Equal(["three", "four"], Ids(page));
        Assert.True(page.Items[0].IsSelf);
        Assert.Equal("周末集合点", page.Items[0].Quoted);
        Assert.NotNull(page.Next);

        var older = await Read<Page>(client, $"{path}&before={Encode(page.Next)}");
        Assert.Equal(["one", "two"], Ids(older));
        Assert.Equal("photo.png", older.Items[1].MediaName);
        Assert.Equal(writeTime, archive.DatabaseWriteTime);
    }

    [Fact]
    public async Task SearchPaginatesLiteralMatchesAndOpensTheOriginalThread()
    {
        using var client = archive.CreateClient();
        var path = $"/api/search?q={Encode("周末集合点")}&limit=1";
        var results = await Read<Page>(client, path);
        Assert.Equal(["one"], Ids(results));
        Assert.NotNull(results.Next);
        Assert.Equal(["other"], Ids(await Read<Page>(client, $"{path}&before={Encode(results.Next)}")));
        Assert.Equal(["one"], Ids(await Read<Page>(client, $"/api/search?q={Encode("\"北门\"")}")));
        Assert.Equal(["one"], Ids(await Read<Page>(client, $"/api/search?q={Encode("北门")}")));

        var match = results.Items[0];
        var thread = $"/api/messages?talker={Encode(match.Talker)}";
        Assert.Equal(["old", "one"], Ids(await Read<Page>(client, $"{thread}&through={Encode(match.Cursor)}&limit=2")));
        using var invalid = await client.GetAsync($"{thread}&before=invalid");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task MediaSupportsRangesAndForcesUnrecognizedFormatsToDownload()
    {
        using var client = archive.CreateClient();
        using var range = new HttpRequestMessage(HttpMethod.Get, "/api/media/photo.png");
        range.Headers.Range = new RangeHeaderValue(0, 7);
        using var image = await client.SendAsync(range);
        Assert.Equal(HttpStatusCode.PartialContent, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Convert.FromHexString("89504E470D0A1A0A"), await image.Content.ReadAsByteArrayAsync());

        using var download = await client.GetAsync("/api/media/note.html");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
    }

    [Theory]
    [InlineData("/archive.db")]
    [InlineData("/keys.json")]
    [InlineData("/api/media/linked.db")]
    public async Task DoesNotServePrivateFiles(string path)
    {
        using var client = archive.CreateClient();
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ServesBuiltFrontend()
    {
        using var client = archive.CreateClient();
        using var index = await client.GetAsync("/");
        Assert.True(index.IsSuccessStatusCode, "前端未构建。请先运行 npm --prefix frontend run build。");
        var script = Regex.Match(await index.Content.ReadAsStringAsync(), "src=\"(/assets/[^\"]+\\.js)\"");
        Assert.True(script.Success, "入口页面未引用构建后的 JavaScript。");
        using var asset = await client.GetAsync(script.Groups[1].Value);
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
    }

    private static string Encode(string value) => Uri.EscapeDataString(value);
    private static string[] Ids(Page page) => page.Items.Select(item => item.Uid).ToArray();

    private static async Task<T> Read<T>(HttpClient client, string path) where T : class
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        return Assert.IsType<T>(await response.Content.ReadFromJsonAsync<T>());
    }

    private sealed record Session(string Talker, string Name, long Count, string Text, string Sender, string SenderName);
    private sealed record Message(string Uid, string Talker, string Cursor, bool IsSelf, string Quoted, string? MediaName);
    private sealed record Page(Message[] Items, string? Next);
}
