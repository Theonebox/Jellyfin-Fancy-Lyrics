using Jellyfin.Plugin.FancyLyrics.Romanization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.FancyLyrics.Controllers;

[ApiController]
[Route("FancyLyrics/Romanization")]
public sealed class RomanizationController : ControllerBase
{
    private const int MaxLines = 1000;
    private const int MaxCharacters = 40000;

    private readonly Romanizer _romanizer;
    private readonly JapaneseDictionary _dictionary;

    public RomanizationController(Romanizer romanizer, JapaneseDictionary dictionary)
    {
        _romanizer = romanizer;
        _dictionary = dictionary;
    }

    public sealed class RomanizeRequest
    {
        public List<RowRequest> Rows { get; set; } = new();
    }

    public sealed class RowRequest
    {
        public string Text { get; set; } = string.Empty;

        /// <summary>For timed rows: where each timed word is in <see cref="Text"/>, as [from, to).</summary>
        public List<int[]>? Segments { get; set; }
    }

    /// <summary>Romanizes a song's lyrics for the lyrics view (any signed-in user).</summary>
    [HttpPost]
    [Authorize]
    public ActionResult<Romanizer.Result> Romanize([FromBody] RomanizeRequest request)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        if (!config.EnableRomanization)
        {
            return NotFound();
        }

        var rows = request.Rows ?? new List<RowRequest>();
        if (rows.Count > MaxLines || rows.Sum(row => row?.Text?.Length ?? 0) > MaxCharacters)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var clean = rows
            .Select(row => new Romanizer.Row(
                row?.Text ?? string.Empty,
                row?.Segments?
                    .Where(pair => pair is { Length: 2 })
                    .Select(pair => (pair[0], pair[1]))
                    .ToList()))
            .ToList();
        return _romanizer.Romanize(clean);
    }

    public sealed record DictionaryStatus(bool Installed, bool Installing, string? Error, long SizeBytes);

    [HttpGet("Dictionary")]
    [Authorize(Policy = "RequiresElevation")]
    public DictionaryStatus GetDictionary()
        => new(_dictionary.IsInstalled, _dictionary.IsInstalling, _dictionary.LastError, _dictionary.SizeOnDisk);

    /// <summary>Starts downloading the Japanese dictionary (administrators only).</summary>
    [HttpPost("Dictionary")]
    [Authorize(Policy = "RequiresElevation")]
    public ActionResult<DictionaryStatus> InstallDictionary()
    {
        if (!_dictionary.IsInstalled && !_dictionary.IsInstalling)
        {
            // Runs in the background; the settings page polls the status.
            _ = Task.Run(() => _dictionary.InstallAsync(CancellationToken.None));
        }

        return Accepted(GetDictionary());
    }

    [HttpDelete("Dictionary")]
    [Authorize(Policy = "RequiresElevation")]
    public DictionaryStatus RemoveDictionary()
    {
        if (!_dictionary.IsInstalling)
        {
            _dictionary.Remove();
        }

        return GetDictionary();
    }
}
