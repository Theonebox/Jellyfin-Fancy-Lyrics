using System.Reflection;
using Jellyfin.Plugin.FancyLyrics.LrcLib;
using Jellyfin.Plugin.FancyLyrics.Services;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FancyLyrics.Controllers;

[ApiController]
[Route("FancyLyrics")]
public sealed class FancyLyricsController : ControllerBase
{
    private static readonly Assembly Assembly = typeof(FancyLyricsController).Assembly;
    private static readonly string Root = typeof(Plugin).Namespace!;

    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly LyricsFetchService _fetchService;
    private readonly OffsetStore _offsets;

    public FancyLyricsController(ILibraryManager libraryManager, IUserManager userManager, LyricsFetchService fetchService, OffsetStore offsets)
    {
        _libraryManager = libraryManager;
        _userManager = userManager;
        _fetchService = fetchService;
        _offsets = offsets;
    }

    public sealed record OffsetDto(int OffsetMs);

    /// <summary>The saved lyric timing offset for a song (0 when none). Positive = lyrics later.</summary>
    [HttpGet("Offsets/{itemId}")]
    [Authorize]
    public ActionResult<OffsetDto> GetOffset([FromRoute] Guid itemId)
    {
        if (VisibleAudio(itemId) is null)
        {
            return NotFound();
        }

        return new OffsetDto(_offsets.Get(itemId));
    }

    /// <summary>Saves a song's lyric timing offset, for everyone (administrators only, if so configured).</summary>
    [HttpPut("Offsets/{itemId}")]
    [Authorize]
    public ActionResult<OffsetDto> SetOffset([FromRoute] Guid itemId, [FromBody] OffsetDto body)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        if (VisibleAudio(itemId) is null)
        {
            return NotFound();
        }

        if (!config.AllowUsersToSetOffsets && !User.IsInRole("Administrator"))
        {
            return Forbid();
        }

        return new OffsetDto(_offsets.Set(itemId, body?.OffsetMs ?? 0));
    }

    private Audio? VisibleAudio(Guid itemId)
    {
        var userId = User.GetUserId();
        var user = userId is null ? null : _userManager.GetUserById(userId.Value);
        return user is not null && _libraryManager.GetItemById(itemId) is Audio audio && audio.IsVisible(user) ? audio : null;
    }

    private static readonly Dictionary<string, (string Resource, string ContentType)> Files =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["fancy-lyrics.js"] = ($"{Root}.Web.fancy-lyrics.js", "application/javascript; charset=utf-8"),
            ["fancy-lyrics.css"] = ($"{Root}.Web.fancy-lyrics.css", "text/css; charset=utf-8")
        };

    /// <summary>
    /// The client script and styles. Anonymous because index.html loads them before sign-in;
    /// they contain no data.
    /// </summary>
    [HttpGet("Web/{fileName}")]
    [AllowAnonymous]
    public IActionResult GetFile(string fileName)
    {
        if (!Files.TryGetValue(fileName, out var file))
        {
            return NotFound();
        }

        using var stream = Assembly.GetManifestResourceStream(file.Resource);
        if (stream is null)
        {
            return NotFound();
        }

        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);

        // URLs carry ?v=<build id>, so a long cache is safe and every new build busts it.
        Response.Headers.CacheControl = Request.Query.ContainsKey("v") ? "public, max-age=86400" : "no-cache";
        return File(bytes, file.ContentType);
    }

    /// <summary>The settings the client script needs, readable by every signed-in user.</summary>
    [HttpGet("ClientConfig")]
    [Authorize]
    public ActionResult<ClientConfig> GetClientConfig()
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        return new ClientConfig(
            config.EnableFancyLyrics,
            config.EnableDynamicBackground,
            config.EnableWordSync,
            config.EnableInterludeDots,
            config.EnableVocalLayout,
            config.EnableLrcLib,
            config.EnableEstimatedWordSync,
            config.EnableRomanization);
    }

    public sealed record ClientConfig(
        bool Enabled,
        bool DynamicBackground,
        bool WordSync,
        bool InterludeDots,
        bool VocalLayout,
        bool LrcLib,
        bool EstimateWords,
        bool Romanization);

    /// <summary>
    /// Lyrics for a song that has none in the library, looked up on LRCLIB. Used by the lyrics
    /// view; any signed-in user who can see the song may ask (only when the administrator has
    /// enabled LRCLIB lookups).
    /// </summary>
    [HttpGet("Lyrics/{itemId}")]
    [Authorize]
    public async Task<ActionResult<LyricsFetchService.FetchResult>> FetchLyrics([FromRoute] Guid itemId)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        if (!config.EnableLrcLib)
        {
            return NotFound();
        }

        var userId = User.GetUserId();
        var user = userId is null ? null : _userManager.GetUserById(userId.Value);
        if (user is null)
        {
            return Forbid();
        }

        if (_libraryManager.GetItemById(itemId) is not Audio audio || !audio.IsVisible(user))
        {
            return NotFound();
        }

        return await _fetchService.FetchAsync(audio, config.SaveLrcLibLyrics).ConfigureAwait(false);
    }
}
