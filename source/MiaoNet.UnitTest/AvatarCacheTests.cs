// 用隔离的临时目录和内存 HTTP 响应验证旧缓存、重验证与并发。
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Celeste.Mod.MiaoNet;
using MiaoNet.ClientShared;

namespace MiaoNet.UnitTest;

[TestClass]
public sealed class AvatarCacheTests
{
    private readonly DirectoryInfo temp = Directory.CreateTempSubdirectory("MiaoNet-avatars-");
    private static readonly Uri Avatar = new("https://example.invalid/avatar.png");
    private static readonly byte[] Webp = Convert.FromBase64String(AvatarImageTests.Lossless);

    [TestCleanup]
    public void Cleanup() => temp.Delete(recursive: true);

    [TestMethod]
    public async Task OldCachedWebpIsFixedWithoutNetwork()
    {
        Seed(Webp, TimeSpan.FromHours(1));
        using HttpClient http = new(new Handler(_ => throw new AssertFailedException()));
        var cache = CreateCache(http);
        string path = await cache.GetAsync(Avatar);
        AssertPng(path);
        var reopened = CreateCache(http);
        Assert.AreEqual(path, await reopened.GetAsync(Avatar));
        AssertPng(path);
    }

    [TestMethod]
    public async Task MissingValidatorsOn304DoNotEraseOldValidators()
    {
        Seed(Webp, TimeSpan.Zero);
        int calls = 0;
        using HttpClient http = new(new Handler(request =>
        {
            calls++;
            Assert.AreEqual("\"old\"", request.Headers.IfNoneMatch.Single().Tag);
            Assert.IsNotNull(request.Headers.IfModifiedSince);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
        }));
        var cache = CreateCache(http);
        AssertPng(await cache.GetAsync(Avatar));
        AssertPng(await cache.GetAsync(Avatar));
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public async Task DownloadedWebpKeepsWeakETagAfterReopening()
    {
        int calls = 0;
        using HttpClient http = new(new Handler(request =>
        {
            if (++calls == 1)
            {
                var response = Ok();
                response.Headers.CacheControl = new() { MaxAge = TimeSpan.Zero };
                response.Headers.ETag = new EntityTagHeaderValue("\"version\"", isWeak: true);
                return Task.FromResult(response);
            }

            Assert.AreEqual("W/\"version\"", request.Headers.IfNoneMatch.Single().ToString());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
        }));
        AssertPng(await CreateCache(http).GetAsync(Avatar));
        AssertPng(await CreateCache(http).GetAsync(Avatar));
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public async Task DamagedFileForcesUnconditionalFetch()
    {
        Seed([1, 2, 3], TimeSpan.FromHours(2));
        int calls = 0;
        using HttpClient http = new(new Handler(request =>
        {
            calls++;
            Assert.IsEmpty(request.Headers.IfNoneMatch);
            Assert.IsNull(request.Headers.IfModifiedSince);
            return Task.FromResult(Ok());
        }));
        var cache = CreateCache(http, _ => { });
        AssertPng(await cache.GetAsync(Avatar));
        Assert.AreEqual(1, calls);
    }

    [TestMethod]
    public async Task TruncatedPngWithIntactHeaderIsRefetchedEvenWhileFresh()
    {
        int calls = 0;
        using HttpClient http = new(new Handler(_ =>
        {
            calls++;
            return Task.FromResult(Ok());
        }));
        var cache = CreateCache(http, _ => { });
        string path = await cache.GetAsync(Avatar);
        using (var file = File.OpenWrite(path))
            file.SetLength(24);

        AssertPng(await cache.GetAsync(Avatar));
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public async Task DisappearingFileOn304IsRetriedOnlyOnce()
    {
        Seed(Webp, TimeSpan.Zero);
        int calls = 0;
        using HttpClient http = new(new Handler(request =>
        {
            if (++calls == 1)
            {
                Assert.AreEqual("\"old\"", request.Headers.IfNoneMatch.Single().Tag);
                File.Delete(temp.GetFiles("*.png").Single().FullName);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            }
            Assert.IsEmpty(request.Headers.IfNoneMatch);
            Assert.IsNull(request.Headers.IfModifiedSince);
            return Task.FromResult(Ok());
        }));
        var cache = CreateCache(http);
        AssertPng(await cache.GetAsync(Avatar));
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    public async Task InvalidDownloadNeverOverwritesGoodPng()
    {
        Seed(Webp, TimeSpan.Zero);
        using HttpClient http = new(new Handler(_ => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("error") })));
        Exception? warning = null;
        var cache = CreateCache(http, e => warning = e);
        AssertPng(await cache.GetAsync(Avatar));
        Assert.IsInstanceOfType<InvalidDataException>(warning);
    }

    [TestMethod]
    public async Task ConcurrentCallsShareDownloadAndCacheByUri()
    {
        TaskCompletionSource<HttpResponseMessage> response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        using HttpClient http = new(new Handler(_ =>
        {
            Interlocked.Increment(ref calls);
            return response.Task;
        }));
        var cache = CreateCache(http);
        Task<string>[] requests = [.. Enumerable.Range(0, 20).Select(_ => cache.GetAsync(Avatar))];
        response.SetResult(Ok());
        string[] paths = await Task.WhenAll(requests);
        string path = paths.Distinct().Single();
        AssertPng(path);
        Assert.AreEqual(path, await cache.GetAsync(Avatar));
        Assert.AreEqual(1, calls);
        Assert.HasCount(1, temp.GetFiles("*.png"));
    }

    [TestMethod]
    public async Task ErrorResponseIsNotCachedAndCanBeRetried()
    {
        int calls = 0;
        using HttpClient http = new(new Handler(_ => Task.FromResult(
            ++calls == 1 ? new HttpResponseMessage(HttpStatusCode.NotFound) : Ok())));
        var cache = CreateCache(http);
        await Assert.ThrowsExactlyAsync<HttpRequestException>(() => cache.GetAsync(Avatar));
        Assert.IsEmpty(temp.GetFiles());
        AssertPng(await cache.GetAsync(Avatar));
        Assert.AreEqual(2, calls);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RejectsOversizedResponseEvenWithoutContentLength(bool knownLength)
    {
        using HttpClient http = new(new Handler(_ =>
        {
            var result = Ok();
            result.Content = new ByteArrayContent(new byte[AvatarDownloadPolicy.MaxDownloadBytes + 1]);
            if (!knownLength)
                result.Content.Headers.ContentLength = null;
            return Task.FromResult(result);
        }));
        var cache = CreateCache(http);
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => cache.GetAsync(Avatar));
        Assert.IsEmpty(temp.GetFiles());
    }

    private AvatarCacheManager CreateCache(HttpClient http, Action<Exception>? warn = null)
        => new(temp.FullName, http, new AvatarCacheManagerCallbacks
        {
            NormalizeImage = AvatarImage.ToPng,
            ResolveHostAsync = (_, _) => Task.FromResult(new[] { IPAddress.Parse("1.1.1.1") }),
            MigrationError = Fail,
            CacheReadError = warn ?? Fail,
            RefreshError = warn ?? Fail
        });

    private void Seed(byte[] bytes, TimeSpan age)
    {
        string path = Path.Combine(temp.FullName, "1.png");
        File.WriteAllBytes(path, bytes);
        var entry = new
        {
            FileName = "1.png",
            FetchTime = DateTime.UtcNow,
            CacheControlMaxAge = age,
            ETag = "\"old\"",
            LastModified = DateTimeOffset.UtcNow.AddDays(-1)
        };
        var clone = new Dictionary<Uri, object> { [Avatar] = entry };
        File.WriteAllText(Path.Combine(temp.FullName, ".json"), JsonSerializer.Serialize(new { id = 1, clone }));
    }

    private static void Fail(Exception error) => Assert.Fail(error.ToString());

    private static void AssertPng(string path)
    {
        byte[] data = File.ReadAllBytes(path);
        Assert.IsTrue(data.AsSpan().StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }));
        Assert.AreEqual(2, OneImage.Image.Load(data).Width);
    }

    private static HttpResponseMessage Ok()
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Webp) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromHours(1) };
        return response;
    }

    private sealed class Handler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> send;

        public Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> send)
            => this.send = send;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => send(request);
    }
}
