using System.IO;
using DiscordUtilities.Core.Network;
using DiscordUtilities.Core.Options;
using DiscordUtilities.MediaCache;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DiscordUtilities.App.Services;

public sealed class MediaCacheHostedService : IHostedService, IAsyncDisposable
{
    private readonly MediaCacheOptions _options;
    private readonly NetworkQualityMonitor _network;
    private readonly ILogger<MediaCacheHostedService> _logger;
    private MediaCacheProxy? _proxy;

    public MediaCacheProxy? Proxy => _proxy;
    public NetworkQualityMonitor Network => _network;

    public MediaCacheHostedService(
        MediaCacheOptions options,
        NetworkQualityMonitor network,
        ILogger<MediaCacheHostedService> logger)
    {
        _options = options;
        _network = network;
        _logger = logger;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _network.Start();

        if (!_options.Enabled)
            return Task.CompletedTask;

        try
        {
            var cache = new DiskMediaCache(_options.CacheDirectory, _options.MaxCacheSizeBytes);
            var certDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DiscordUtilities",
                "Certs");
            var ca = new CertificateAuthority(certDir);
            _proxy = new MediaCacheProxy(
                _options.ProxyPort,
                cache,
                ca,
                _network,
                _options.PrefetchWhenGoodNetwork);
            _proxy.Start();
            _logger.LogInformation("Media cache proxy listening on 127.0.0.1:{Port}", _options.ProxyPort);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Не удалось запустить media cache proxy.");
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_proxy is not null)
            await _proxy.StopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_proxy is not null)
            await _proxy.DisposeAsync();
        _network.Dispose();
    }
}
