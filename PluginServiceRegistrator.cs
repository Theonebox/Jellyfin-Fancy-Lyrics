using Jellyfin.Plugin.FancyLyrics.LrcLib;
using Jellyfin.Plugin.FancyLyrics.Romanization;
using Jellyfin.Plugin.FancyLyrics.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.FancyLyrics;

public sealed class PluginServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<IStartupFilter, IndexInjectionStartupFilter>();
        serviceCollection.AddSingleton<LrcLibClient>();
        serviceCollection.AddSingleton<LyricsFetchService>();
        serviceCollection.AddSingleton<JapaneseDictionary>();
        serviceCollection.AddSingleton<Romanizer>();
        serviceCollection.AddSingleton<OffsetStore>();
        serviceCollection.AddSingleton<LyricsScanStore>();
        // DownloadBestLyricsTask is not registered here either: Jellyfin finds IScheduledTask
        // implementations in plugin assemblies itself.
        // LrcLibLyricProvider is not registered here: Jellyfin finds ILyricProvider
        // implementations in plugin assemblies itself.
    }
}
