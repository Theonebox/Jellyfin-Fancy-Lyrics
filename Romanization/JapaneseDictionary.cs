using System.IO.Compression;
using System.Security.Cryptography;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Net;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.Romanization;

/// <summary>
/// The optional Japanese dictionary (IPADIC, packaged for NMeCab), needed to read kanji.
/// </summary>
/// <remarks>
/// It's ~50 MB, so it isn't bundled: an administrator downloads it from the settings page. It
/// comes from the official NuGet package (LibNMeCab.IpaDicBin 0.10.0), is checked against the
/// package's published SHA-512 before anything is unpacked, and is kept in the plugin's
/// configuration folder so plugin updates don't remove it.
/// </remarks>
public sealed class JapaneseDictionary
{
    private const string PackageUrl = "https://api.nuget.org/v3-flatcontainer/libnmecab.ipadicbin/0.10.0/libnmecab.ipadicbin.0.10.0.nupkg";
    private const string PackageSha512 = "CukNVMXtamKYeTz5nUAaN5AV9AYkGRWQgFStL4rK+8135bScKsArRBP3QGnBCqou91aWmxMqy8i+brs0Ex1SOw==";
    private const string EntryPrefix = "content/IpaDic/";
    private static readonly string[] RequiredFiles = { "sys.dic", "matrix.bin", "char.bin", "unk.dic" };

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<JapaneseDictionary> _logger;
    private readonly SemaphoreSlim _installGate = new(1, 1);

    public JapaneseDictionary(IApplicationPaths applicationPaths, IHttpClientFactory httpClientFactory, ILogger<JapaneseDictionary> logger)
    {
        _httpClientFactory = httpClientFactory;
        _logger = logger;
        Folder = Path.Combine(applicationPaths.PluginConfigurationsPath, "FancyLyrics", "ipadic");
    }

    /// <summary>Raised after the dictionary is installed or removed, so the tagger reloads.</summary>
    public event EventHandler? Changed;

    public string Folder { get; }

    public bool IsInstalled => RequiredFiles.All(file => File.Exists(Path.Combine(Folder, file)));

    public bool IsInstalling { get; private set; }

    public string? LastError { get; private set; }

    public long SizeOnDisk => Directory.Exists(Folder)
        ? new DirectoryInfo(Folder).EnumerateFiles().Sum(file => file.Length)
        : 0;

    public async Task InstallAsync(CancellationToken cancellationToken)
    {
        if (!await _installGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return; // Already installing.
        }

        IsInstalling = true;
        LastError = null;
        var staging = Folder + ".download";
        try
        {
            _logger.LogInformation("Fancy Lyrics: downloading the Japanese dictionary from {Url}.", PackageUrl);
            var client = _httpClientFactory.CreateClient(NamedClient.Default);
            var bytes = await client.GetByteArrayAsync(PackageUrl, cancellationToken).ConfigureAwait(false);

            var hash = Convert.ToBase64String(SHA512.HashData(bytes));
            if (!string.Equals(hash, PackageSha512, StringComparison.Ordinal))
            {
                throw new InvalidDataException("The downloaded dictionary doesn't match the published checksum.");
            }

            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, true);
            }

            Directory.CreateDirectory(staging);
            using (var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    if (!entry.FullName.StartsWith(EntryPrefix, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // Only plain file names directly in the folder (no paths from the archive).
                    var name = Path.GetFileName(entry.FullName);
                    if (string.IsNullOrEmpty(name) || name != entry.FullName[EntryPrefix.Length..])
                    {
                        continue;
                    }

                    entry.ExtractToFile(Path.Combine(staging, name), overwrite: true);
                }
            }

            if (!RequiredFiles.All(file => File.Exists(Path.Combine(staging, file))))
            {
                throw new InvalidDataException("The dictionary package is missing files.");
            }

            if (Directory.Exists(Folder))
            {
                Directory.Delete(Folder, true);
            }

            Directory.Move(staging, Folder);
            _logger.LogInformation("Fancy Lyrics: Japanese dictionary installed in {Folder}.", Folder);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TaskCanceledException)
        {
            LastError = exception.Message;
            _logger.LogWarning("Fancy Lyrics: installing the Japanese dictionary failed: {Message}", exception.Message);
            TryDelete(staging);
        }
        finally
        {
            IsInstalling = false;
            _installGate.Release();
        }
    }

    public void Remove()
    {
        Changed?.Invoke(this, EventArgs.Empty); // Let the tagger close its files first.
        TryDelete(Folder);
        LastError = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Fancy Lyrics: could not delete {Folder}: {Message}", folder, exception.Message);
        }
    }
}
