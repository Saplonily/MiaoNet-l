using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MiaoNet.ClientShared;

public sealed class AvatarCacheManager
{
    private const int HashLength = 16;
    private const int MaximumRequestAttempts = 3;
    private static readonly TimeSpan MaximumRetryDelay = TimeSpan.FromSeconds(30);
    private const string LegacyStateFileName = ".json";
    private const string VersionFileName = "v2";

    private readonly string cacheDirectory;
    private readonly HttpClient httpClient;
    private readonly AvatarCacheManagerCallbacks callbacks;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly Task cacheMigration;
    private readonly ConcurrentDictionary<Uri, Lazy<Task<string>>> runningFetches = new();
    private readonly SemaphoreSlim slots = new(4);

    public AvatarCacheManager(
        string cacheDirectory,
        HttpClient httpClient,
        AvatarCacheManagerCallbacks callbacks = default
    )
    {
        this.cacheDirectory = cacheDirectory;
        this.httpClient = httpClient;
        this.callbacks = callbacks;
        delayAsync = callbacks.DelayAsync ?? Task.Delay;
        cacheMigration = Task.Run(MigrateLegacyCache);
    }

    public Task<string> GetAsync(Uri uri)
    {
        if (!AvatarDownloadPolicy.IsAllowedUri(uri))
            throw new InvalidDataException(ClientSharedSR.AvatarUrlMustBeAbsoluteHttpsWithoutCredentials);

        return runningFetches.GetOrAdd(uri, key => new Lazy<Task<string>>(() => LoadAsync(key))).Value;
    }

    private async Task<string> LoadAsync(Uri uri)
    {
        await slots.WaitAsync().ConfigureAwait(false);
        try
        {
            // Even a fresh cache hit can require synchronous file I/O and image decoding.
            await cacheMigration.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            return await FetchAsync(uri);
        }
        finally
        {
            slots.Release();
            runningFetches.TryRemove(uri, out _);
        }
    }

    private async Task<string> FetchAsync(Uri uri)
    {
        Directory.CreateDirectory(cacheDirectory);

        string imagePath = Path.Combine(cacheDirectory, HashUri(uri) + ".png");
        CacheInfo? cache = ReadCache(imagePath);
        if (cache is CacheInfo cached && cached.CacheControlMaxAge is TimeSpan maxAge
            && DateTimeOffset.UtcNow - cached.FetchTime < maxAge)
        {
            callbacks.Event?.Invoke(new(AvatarCacheManagerEventKind.CacheHit, uri));
            return imagePath;
        }

        try
        {
            CacheInfo? revalidate = cache is { ETag: not null } or { LastModified: not null } ? cache : null;
            await DownloadAsync(uri, imagePath, revalidate);
        }
        catch (Exception e) when (cache is not null &&
            e is HttpRequestException or OperationCanceledException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            if (ReadCache(imagePath) is null)
                throw;
            callbacks.RefreshError?.Invoke(e);
        }
        return imagePath;
    }

    private CacheInfo? ReadCache(string imagePath)
    {
        if (!File.Exists(imagePath) || !CacheInfo.TryRead(imagePath + ".meta", out CacheInfo cache, callbacks.CacheReadError))
            return null;

        try
        {
            byte[] data;
            using (FileStream stream = File.OpenRead(imagePath))
            {
                long length = stream.Length;
                if (length is 0 or > AvatarDownloadPolicy.MaxDownloadBytes)
                    return null;

                if (callbacks.NormalizeImage is null || cache.PngStamp == GetPngStamp(imagePath, length))
                {
                    Span<byte> header = stackalloc byte[24];
                    stream.ReadExactly(header);
                    return AvatarDownloadPolicy.HasSupportedPngHeader(header) ? cache : null;
                }

                // A migrated .png may contain the original WebP response, even on a fresh hit.
                data = new byte[length];
                stream.ReadExactly(data);
            }
            return SaveImage(imagePath, data, cache);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            callbacks.CacheReadError?.Invoke(e);
            return null;
        }
    }

    private static string GetPngStamp(string imagePath, long length)
        => FormattableString.Invariant($"{length}:{File.GetLastWriteTimeUtc(imagePath).Ticks}");

    private CacheInfo SaveImage(string imagePath, byte[] data, CacheInfo cache)
    {
        if (callbacks.NormalizeImage is not null)
            data = callbacks.NormalizeImage(data);
        if (data.Length > AvatarDownloadPolicy.MaxDownloadBytes)
            throw new InvalidDataException(ClientSharedSR.AvatarMustNotExceedMaximumDownloadSize);
        if (!AvatarDownloadPolicy.HasSupportedPngHeader(data))
            throw new InvalidDataException(ClientSharedSR.AvatarMustBeSupportedPngWithinDimensionLimit);

        WriteFileAtomic(imagePath, data);
        if (callbacks.NormalizeImage is not null)
            cache = cache with { PngStamp = GetPngStamp(imagePath, data.Length) };
        cache.Write(imagePath + ".meta");
        return cache;
    }

    private async Task DownloadAsync(Uri uri, string imagePath, CacheInfo? revalidate)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
        while (true)
        {
            using HttpResponseMessage response = await SendWithRetryAsync(uri, revalidate, timeout.Token);
            DateTimeOffset fetchTime = DateTimeOffset.UtcNow;
            TimeSpan? maxAge = response.Headers.CacheControl?.MaxAge;
            DateTimeOffset? lastModified = response.Content.Headers.LastModified;
            string? eTag = response.Headers.ETag?.ToString();

            if (revalidate is not null && response.StatusCode == HttpStatusCode.NotModified)
            {
                if (ReadCache(imagePath) is not CacheInfo valid)
                {
                    // A 304 cannot restore a lost or damaged file. Retry once without validators.
                    revalidate = null;
                    continue;
                }

                CacheInfo refreshed = valid with
                {
                    FetchTime = fetchTime,
                    CacheControlMaxAge = maxAge ?? valid.CacheControlMaxAge,
                    LastModified = lastModified ?? valid.LastModified,
                    ETag = eTag ?? valid.ETag
                };
                refreshed.Write(imagePath + ".meta");
                callbacks.Event?.Invoke(new(AvatarCacheManagerEventKind.NotModified, uri));
                return;
            }

            response.EnsureSuccessStatusCode();
            byte[] data = await ReadImageAsync(response.Content, timeout.Token);
            SaveImage(imagePath, data, new CacheInfo(fetchTime, maxAge, lastModified, eTag));
            if (revalidate is not null)
                callbacks.Event?.Invoke(new(AvatarCacheManagerEventKind.Updated, uri));
            return;
        }
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(Uri uri, CacheInfo? revalidate, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            if (attempt == 1)
            {
                callbacks.Event?.Invoke(new(
                    revalidate is null ? AvatarCacheManagerEventKind.RequestStarted : AvatarCacheManagerEventKind.Revalidating,
                    uri
                ));
            }

            HttpResponseMessage response;
            try
            {
                response = await SendWithRedirectsAsync(uri, revalidate, cancellationToken);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested && attempt < MaximumRequestAttempts && e is HttpRequestException or TaskCanceledException)
            {
                TimeSpan delay = GetRetryDelay(attempt, null);
                callbacks.Retry?.Invoke(attempt + 1, delay);
                await delayAsync(delay, cancellationToken);
                continue;
            }

            if (attempt == MaximumRequestAttempts || !IsTransientStatusCode(response.StatusCode))
                return response;

            TimeSpan retryDelay = GetRetryDelay(attempt, response.Headers.RetryAfter);
            response.Dispose();
            callbacks.Retry?.Invoke(attempt + 1, retryDelay);
            await delayAsync(retryDelay, cancellationToken);
        }
    }

    private async Task<HttpResponseMessage> SendWithRedirectsAsync(Uri initialUri, CacheInfo? revalidate, CancellationToken cancellationToken)
    {
        Uri uri = initialUri;
        for (int redirects = 0; ; redirects++)
        {
            if (!AvatarDownloadPolicy.IsAllowedUri(uri))
                throw new InvalidDataException(ClientSharedSR.AvatarRedirectMustBeAbsoluteHttpsWithoutCredentials);

            IPAddress[] addresses = callbacks.ResolveHostAsync is null
                ? await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken)
                : await callbacks.ResolveHostAsync(uri.DnsSafeHost, cancellationToken);
            if (addresses.Length == 0 || addresses.Any(address => !AvatarDownloadPolicy.IsPublicAddress(address)))
                throw new InvalidDataException(ClientSharedSR.AvatarHostMustResolveToPublicAddress);

            using HttpRequestMessage request = new(HttpMethod.Get, uri);
            if (revalidate is CacheInfo cached && redirects == 0)
            {
                if (EntityTagHeaderValue.TryParse(cached.ETag, out var tag))
                    request.Headers.IfNoneMatch.Add(tag);
                if (cached.LastModified is not null)
                    request.Headers.IfModifiedSince = cached.LastModified;
            }

            HttpResponseMessage response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!IsRedirect(response.StatusCode))
                return response;

            Uri? location = response.Headers.Location;
            response.Dispose();
            if (location is null || redirects >= AvatarDownloadPolicy.MaxRedirects)
                throw new InvalidDataException(ClientSharedSR.AvatarRedirectChainMustBeValidAndWithinLimit);

            uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
        }
    }

    private static bool IsRedirect(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.Moved
            or HttpStatusCode.Redirect
            or HttpStatusCode.RedirectMethod
            or HttpStatusCode.MultipleChoices
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static async Task<byte[]> ReadImageAsync(HttpContent content, CancellationToken cancellationToken)
    {
        if (content.Headers.ContentLength > AvatarDownloadPolicy.MaxDownloadBytes)
            throw new InvalidDataException(ClientSharedSR.AvatarMustNotExceedMaximumDownloadSize);

        await using Stream source = await content.ReadAsStreamAsync(cancellationToken);
        using MemoryStream destination = new();
        byte[] buffer = new byte[16 * 1024];
        int total = 0;
        while (true)
        {
            int read = await source.ReadAsync(buffer, cancellationToken);
            if (read == 0)
                break;

            total = checked(total + read);
            if (total > AvatarDownloadPolicy.MaxDownloadBytes)
                throw new InvalidDataException(ClientSharedSR.AvatarMustNotExceedMaximumDownloadSize);

            destination.Write(buffer, 0, read);
        }

        return destination.ToArray();
    }

    private static bool IsTransientStatusCode(HttpStatusCode statusCode)
        => statusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests ||
           (int)statusCode is >= 500 and <= 599;

    private static TimeSpan GetRetryDelay(int attempt, RetryConditionHeaderValue? retryAfter)
    {
        TimeSpan delay;
        if (retryAfter?.Delta is TimeSpan retryDelay)
            delay = retryDelay;
        else if (retryAfter?.Date is DateTimeOffset retryDate)
            delay = retryDate - DateTimeOffset.UtcNow;
        else
            delay = TimeSpan.FromSeconds(1 << (attempt - 1));

        if (delay <= TimeSpan.Zero)
            return TimeSpan.Zero;
        return delay > MaximumRetryDelay ? MaximumRetryDelay : delay;
    }

    private static string HashUri(Uri uri)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(uri.AbsoluteUri), digest);
        return Convert.ToHexString(digest[..8]);
    }

    private static void WriteFileAtomic(string path, byte[] contents)
    {
        string tmpPath = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tmpPath, contents);
            File.Move(tmpPath, path, true);
        }
        finally
        {
            File.Delete(tmpPath);
        }
    }

    private void MigrateLegacyCache()
    {
        try
        {
            string legacyStatePath = Path.Combine(cacheDirectory, LegacyStateFileName);
            if (!File.Exists(legacyStatePath))
                return;

            callbacks.Event?.Invoke(new(AvatarCacheManagerEventKind.MigrationStarted));
            if (TryReadLegacyCache(legacyStatePath, out Dictionary<string, LegacyCacheInfo> legacy))
            {
                foreach ((string uriText, LegacyCacheInfo info) in legacy)
                {
                    try
                    {
                        MigrateLegacyEntry(uriText, info);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        callbacks.MigrationError?.Invoke(e);
                    }
                }
            }

            RemoveLegacyCacheFiles();
            File.WriteAllBytes(Path.Combine(cacheDirectory, VersionFileName), []);
            callbacks.Event?.Invoke(new(AvatarCacheManagerEventKind.MigrationCompleted));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            callbacks.MigrationError?.Invoke(e);
        }
    }

    private void MigrateLegacyEntry(string uriText, LegacyCacheInfo info)
    {
        if (!Uri.TryCreate(uriText, UriKind.Absolute, out Uri? uri) || !AvatarDownloadPolicy.IsAllowedUri(uri))
            return;
        if (info?.FileName is not string name || !IsLegacyImageName(name))
            return;

        string legacyImagePath = Path.Combine(cacheDirectory, name);
        string imagePath = Path.Combine(cacheDirectory, HashUri(uri) + ".png");
        if (!File.Exists(legacyImagePath) || File.Exists(imagePath))
            return;

        File.Move(legacyImagePath, imagePath);

        new CacheInfo(
            new DateTimeOffset(info.FetchTime),
            info.CacheControlMaxAge,
            info.LastModified,
            info.ETag
        ).Write(imagePath + ".meta");
    }

    private bool TryReadLegacyCache(string path, out Dictionary<string, LegacyCacheInfo> legacy)
    {
        legacy = [];
        try
        {
            using FileStream stream = File.OpenRead(path);
            using JsonDocument document = JsonDocument.Parse(stream);
            if (document.RootElement.ValueKind != JsonValueKind.Object || !document.RootElement.TryGetProperty("clone", out JsonElement clone))
                return false;

            legacy = clone.Deserialize<Dictionary<string, LegacyCacheInfo>>() ?? [];
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            callbacks.MigrationError?.Invoke(e);
            return false;
        }
    }

    private void RemoveLegacyCacheFiles()
    {
        foreach (string path in Directory.EnumerateFiles(cacheDirectory))
        {
            string name = Path.GetFileName(path);
            if (name != LegacyStateFileName && name != LegacyStateFileName + ".tmp" && !IsLegacyImageName(name))
                continue;

            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
                callbacks.MigrationError?.Invoke(new IOException(string.Format(
                    CultureInfo.InvariantCulture,
                    ClientSharedSR.FailedToRemoveLegacyAvatarCacheFile,
                    path
                )));
            }
            catch (UnauthorizedAccessException)
            {
                callbacks.MigrationError?.Invoke(new UnauthorizedAccessException(string.Format(
                    CultureInfo.InvariantCulture,
                    ClientSharedSR.FailedToRemoveLegacyAvatarCacheFile,
                    path
                )));
            }
        }
    }

    private static bool IsLegacyImageName(string name)
    {
        if (!name.EndsWith(".png", StringComparison.Ordinal))
            return false;

        string baseName = name[..^4];
        return baseName.Length is not 0 and not HashLength && baseName.All(static c => c is >= '0' and <= '9');
    }

    private sealed class LegacyCacheInfo
    {
        public DateTime FetchTime { get; set; }
        public string FileName { get; set; } = string.Empty;
        public TimeSpan? CacheControlMaxAge { get; set; }
        public DateTimeOffset? LastModified { get; set; }
        public string? ETag { get; set; }
    }

    private readonly record struct CacheInfo(
        DateTimeOffset FetchTime,
        TimeSpan? CacheControlMaxAge,
        DateTimeOffset? LastModified,
        string? ETag,
        string? PngStamp = null
    )
    {
        private const int LegacyLineCount = 4;
        private const int LineCount = 5;

        public static bool TryRead(string path, out CacheInfo cache, Action<Exception>? onReadError)
        {
            cache = default;
            try
            {
                if (!File.Exists(path))
                    return false;

                string[] lines = File.ReadAllLines(path);
                if (lines.Length is not (LegacyLineCount or LineCount)
                    || !DateTimeOffset.TryParse(lines[0], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset fetchTime))
                    return false;

                TimeSpan? maxAge = TimeSpan.TryParse(lines[1], CultureInfo.InvariantCulture, out TimeSpan parsedMaxAge) ? parsedMaxAge : null;
                DateTimeOffset? lastModified = DateTimeOffset.TryParse(lines[2], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset parsedLastModified) ? parsedLastModified : null;
                cache = new(
                    fetchTime, maxAge, lastModified,
                    lines[3].Length == 0 ? null : lines[3],
                    lines.Length == LineCount ? lines[4] : null
                );
                return true;
            }
            catch (IOException e)
            {
                onReadError?.Invoke(e);
                return false;
            }
            catch (UnauthorizedAccessException e)
            {
                onReadError?.Invoke(e);
                return false;
            }
        }

        public void Write(string path)
        {
            string content = string.Join('\n',
                FetchTime.ToString("O", CultureInfo.InvariantCulture),
                CacheControlMaxAge?.ToString("c", CultureInfo.InvariantCulture),
                LastModified?.ToString("O", CultureInfo.InvariantCulture),
                ETag
            ) + '\n';
            if (PngStamp is not null)
                content += PngStamp + '\n';
            WriteFileAtomic(path, Encoding.UTF8.GetBytes(content));
        }
    }
}
