using Jellyfin.Plugin.FancyLyrics.Services;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics;

/// <summary>
/// Fancy Lyrics: an Apple Music / Spicy Lyrics style lyric view for the Jellyfin web client.
/// The client script (Web/fancy-lyrics.js) is added to the web client's index.html and takes
/// over the built-in lyrics page.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    private readonly IApplicationPaths _applicationPaths;
    private readonly ILogger<Plugin> _logger;

    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer, ILogger<Plugin> logger)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
        _applicationPaths = applicationPaths;
        _logger = logger;

        // Also covers setups where the response middleware can't run (e.g. a cached index.html).
        WebClientInjector.PatchIndexFile(applicationPaths.WebPath, logger);
    }

    public static Plugin? Instance { get; private set; }

    public override string Name => "Fancy Lyrics";

    public override string Description => "Apple Music style, word-by-word animated lyrics for Jellyfin.";

    public override Guid Id => Guid.Parse("B2E65112-C37D-4629-B41E-B0AA23693933");

    public override void OnUninstalling()
    {
        WebClientInjector.UnpatchIndexFile(_applicationPaths.WebPath, _logger);
        base.OnUninstalling();
    }

    public IEnumerable<PluginPageInfo> GetPages()
    {
        return new[]
        {
            new PluginPageInfo
            {
                Name = "FancyLyricsConfiguration",
                DisplayName = "Fancy Lyrics",
                EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.html"
            },
            new PluginPageInfo
            {
                // Loaded as an ES module via data-controller="__plugin/FancyLyricsConfigurationjs".
                Name = "FancyLyricsConfigurationjs",
                EmbeddedResourcePath = $"{GetType().Namespace}.Configuration.configPage.js"
            }
        };
    }
}
