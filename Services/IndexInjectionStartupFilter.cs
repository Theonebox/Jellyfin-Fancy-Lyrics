using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.Services;

/// <summary>Adds the Fancy Lyrics script tag to the web client's index.html as it is served.</summary>
public sealed class IndexInjectionStartupFilter : IStartupFilter
{
    private readonly ILogger<IndexInjectionStartupFilter> _logger;

    public IndexInjectionStartupFilter(ILogger<IndexInjectionStartupFilter> logger)
    {
        _logger = logger;
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(InjectAsync);
            next(app);
        };
    }

    private async Task InjectAsync(HttpContext context, Func<Task> next)
    {
        if (!HttpMethods.IsGet(context.Request.Method) || !IsWebIndex(context.Request.Path.Value))
        {
            await next().ConfigureAwait(false);
            return;
        }

        // Compression runs later in the pipeline: ask for plain text so it can be rewritten, and
        // drop conditional headers so the static file middleware always returns a full 200 body.
        context.Request.Headers.Remove("Accept-Encoding");
        context.Request.Headers.Remove("If-None-Match");
        context.Request.Headers.Remove("If-Modified-Since");

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;

        try
        {
            await next().ConfigureAwait(false);
            context.Response.Body = originalBody;
            buffer.Position = 0;

            if (context.Response.StatusCode != StatusCodes.Status200OK
                || context.Response.Headers.ContainsKey("Content-Encoding")
                || !(context.Response.ContentType?.Contains("text/html", StringComparison.OrdinalIgnoreCase) ?? false))
            {
                await buffer.CopyToAsync(originalBody).ConfigureAwait(false);
                return;
            }

            using var reader = new StreamReader(buffer, Encoding.UTF8, leaveOpen: true);
            var html = WebClientInjector.Inject(await reader.ReadToEndAsync().ConfigureAwait(false), out _);
            if (!html.Contains(WebClientInjector.Marker, StringComparison.Ordinal))
            {
                _logger.LogWarning("Fancy Lyrics: could not find </body> in the web client index; the script was not injected.");
            }

            var bytes = Encoding.UTF8.GetBytes(html);
            context.Response.ContentType = "text/html;charset=utf-8";
            context.Response.ContentLength = bytes.Length;
            context.Response.Headers.Remove("ETag");
            context.Response.Headers.Remove("Last-Modified");
            context.Response.Headers.CacheControl = "no-cache";
            await originalBody.WriteAsync(bytes).ConfigureAwait(false);
        }
        catch
        {
            context.Response.Body = originalBody;
            throw;
        }
    }

    private static bool IsWebIndex(string? path)
    {
        return !string.IsNullOrEmpty(path)
            && (path.EndsWith("/web", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith("/web/", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase));
    }
}
