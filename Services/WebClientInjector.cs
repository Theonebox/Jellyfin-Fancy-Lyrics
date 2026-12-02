using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.Services;

/// <summary>
/// Adds the Fancy Lyrics script tag to the web client's index.html.
/// </summary>
/// <remarks>
/// Two mechanisms use this so the script loads on as many setups as possible:
/// <see cref="IndexInjectionStartupFilter"/> rewrites index.html as it is served, and
/// <see cref="PatchIndexFile"/> writes the tag into index.html on disk at start-up (covers
/// proxies or clients that cache the page). The tag is marked with <c>data-fancy-lyrics</c> so
/// it is only ever added once, and the script itself guards against running twice.
/// </remarks>
public static partial class WebClientInjector
{
    public const string Marker = "data-fancy-lyrics";

    /// <summary>
    /// Cache-busting token: the module version id changes with every build (embedded files
    /// included), so browsers never keep an old script after an update.
    /// </summary>
    public static string Version { get; } = typeof(WebClientInjector).Assembly.ManifestModule.ModuleVersionId.ToString("N")[..12];

    public static string ScriptTag =>
        $"<script {Marker} defer src=\"../FancyLyrics/Web/fancy-lyrics.js?v={Version}\"></script>";

    /// <summary>Returns <paramref name="html"/> with exactly one current script tag before &lt;/body&gt;.</summary>
    public static string Inject(string html, out bool changed)
    {
        var cleaned = Remove(html);
        var bodyClose = cleaned.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
        if (bodyClose < 0)
        {
            changed = false;
            return html;
        }

        var result = cleaned.Insert(bodyClose, ScriptTag);
        changed = !string.Equals(result, html, StringComparison.Ordinal);
        return result;
    }

    public static string Remove(string html) => ExistingTagRegex().Replace(html, string.Empty);

    public static void PatchIndexFile(string? webPath, ILogger logger)
    {
        var indexPath = GetIndexPath(webPath);
        if (indexPath is null)
        {
            logger.LogInformation("Fancy Lyrics: web client index.html not found; relying on response injection.");
            return;
        }

        try
        {
            var original = File.ReadAllText(indexPath, Encoding.UTF8);
            var updated = Inject(original, out var changed);
            if (changed)
            {
                File.WriteAllText(indexPath, updated, new UTF8Encoding(false));
                logger.LogInformation("Fancy Lyrics: added the client script to {Path}.", indexPath);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogInformation(
                "Fancy Lyrics: index.html at {Path} is read-only ({Message}); relying on response injection.",
                indexPath,
                exception.Message);
        }
    }

    public static void UnpatchIndexFile(string? webPath, ILogger? logger)
    {
        var indexPath = GetIndexPath(webPath);
        if (indexPath is null)
        {
            return;
        }

        try
        {
            var original = File.ReadAllText(indexPath, Encoding.UTF8);
            var updated = Remove(original);
            if (!string.Equals(original, updated, StringComparison.Ordinal))
            {
                File.WriteAllText(indexPath, updated, new UTF8Encoding(false));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger?.LogWarning("Fancy Lyrics: could not remove the client script from {Path}: {Message}", indexPath, exception.Message);
        }
    }

    private static string? GetIndexPath(string? webPath)
    {
        if (string.IsNullOrWhiteSpace(webPath))
        {
            return null;
        }

        var indexPath = Path.Combine(webPath, "index.html");
        return File.Exists(indexPath) ? indexPath : null;
    }

    [GeneratedRegex(@"<script[^>]*data-fancy-lyrics[^>]*>\s*</script>", RegexOptions.IgnoreCase)]
    private static partial Regex ExistingTagRegex();
}
