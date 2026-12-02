using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.LrcLib;

/// <summary>
/// Minimal client for the LRCLIB lyrics database (https://lrclib.net).
/// </summary>
/// <remarks>
/// LRCLIB asks clients to identify themselves, to send requests one at a time when fetching in
/// bulk, and to back off when it answers 429 with Retry-After. Requests here go out one at a time
/// with a short gap, a 429 pauses all requests for the time it asks, and answers are cached
/// briefly so the lyrics view and Jellyfin's own lyric search don't ask twice for the same song.
/// </remarks>
public sealed class LrcLibClient
{
    private const string BaseUrl = "https://lrclib.net/api/";
    // ~85 requests a minute at most: under LRCLIB's stated ~90/min for identified clients, even
    // when the library task runs for hours.
    private static readonly TimeSpan MinimumGap = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(30);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly string UserAgent =
        $"Jellyfin-FancyLyrics/{typeof(LrcLibClient).Assembly.GetName().Version?.ToString(3) ?? "0"} (Jellyfin plugin)";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<LrcLibClient> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, (DateTime Expires, object? Value)> _cache = new(StringComparer.Ordinal);
    private DateTime _lastRequest = DateTime.MinValue;
    private DateTime _pausedUntil = DateTime.MinValue;

    public LrcLibClient(IHttpClientFactory httpClientFactory, ILogger<LrcLibClient> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    /// <summary>Exact lookup: LRCLIB only answers when the duration is within about 2 seconds.</summary>
    public Task<LrcLibRecord?> GetAsync(string track, string artist, string? album, double durationSeconds, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string>
        {
            ["track_name"] = track,
            ["artist_name"] = artist,
            ["duration"] = Math.Round(durationSeconds).ToString(CultureInfo.InvariantCulture)
        };
        if (!string.IsNullOrWhiteSpace(album))
        {
            query["album_name"] = album;
        }

        return SendAsync<LrcLibRecord>("get" + QueryString(query), cancellationToken);
    }

    public async Task<IReadOnlyList<LrcLibRecord>> SearchAsync(string track, string? artist, CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string> { ["track_name"] = track };
        if (!string.IsNullOrWhiteSpace(artist))
        {
            query["artist_name"] = artist;
        }

        return await SendAsync<LrcLibRecord[]>("search" + QueryString(query), cancellationToken).ConfigureAwait(false)
            ?? Array.Empty<LrcLibRecord>();
    }

    public Task<LrcLibRecord?> GetByIdAsync(long id, CancellationToken cancellationToken)
        => SendAsync<LrcLibRecord>("get/" + id.ToString(CultureInfo.InvariantCulture), cancellationToken);

    private static string QueryString(Dictionary<string, string> query)
        => "?" + string.Join('&', query.Select(pair => pair.Key + "=" + Uri.EscapeDataString(pair.Value)));

    private async Task<T?> SendAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        if (_cache.TryGetValue(path, out var cached) && cached.Expires > DateTime.UtcNow)
        {
            return cached.Value as T;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Another caller may have fetched it while this one waited.
            if (_cache.TryGetValue(path, out cached) && cached.Expires > DateTime.UtcNow)
            {
                return cached.Value as T;
            }

            if (DateTime.UtcNow < _pausedUntil)
            {
                _logger.LogDebug("LRCLIB: skipping {Path}, rate limited until {Until}.", path, _pausedUntil);
                return null;
            }

            var wait = _lastRequest + MinimumGap - DateTime.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, BaseUrl + path);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.Accept.ParseAdd("application/json");

            var client = _httpClientFactory.CreateClient(NamedClient.Default);
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            _lastRequest = DateTime.UtcNow;

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
                // Some jitter, as LRCLIB asks.
                _pausedUntil = DateTime.UtcNow + retry + TimeSpan.FromMilliseconds(Random.Shared.Next(0, (int)(retry.TotalMilliseconds * 0.3) + 1));
                _logger.LogWarning("LRCLIB: rate limited; pausing requests for {Seconds:0} s.", (_pausedUntil - DateTime.UtcNow).TotalSeconds);
                return null;
            }

            T? value = null;
            if (response.StatusCode != HttpStatusCode.NotFound)
            {
                response.EnsureSuccessStatusCode();
                value = await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken).ConfigureAwait(false);
            }

            // Not found is cached too, so a song without lyrics isn't looked up again right away.
            _cache[path] = (DateTime.UtcNow + CacheTime, value);
            TrimCache();
            return value;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("LRCLIB: request {Path} failed: {Message}", path, exception.Message);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private void TrimCache()
    {
        if (_cache.Count < 500)
        {
            return;
        }

        var now = DateTime.UtcNow;
        foreach (var pair in _cache)
        {
            if (pair.Value.Expires <= now)
            {
                _cache.TryRemove(pair.Key, out _);
            }
        }
    }
}

/// <summary>An LRCLIB record (the fields this plugin uses).</summary>
public sealed class LrcLibRecord
{
    public long Id { get; set; }

    public string? TrackName { get; set; }

    public string? ArtistName { get; set; }

    public string? AlbumName { get; set; }

    /// <summary>Duration in seconds.</summary>
    public double? Duration { get; set; }

    public bool Instrumental { get; set; }

    /// <summary>True when <see cref="Lyricsfile"/> has word-level timing.</summary>
    public bool HasWordSync { get; set; }

    public string? PlainLyrics { get; set; }

    public string? SyncedLyrics { get; set; }

    /// <summary>LRCLIB's YAML "Lyricsfile"; carries word timing when <see cref="HasWordSync"/>.</summary>
    [JsonPropertyName("lyricsfile")]
    public string? Lyricsfile { get; set; }
}
