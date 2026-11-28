using System.Diagnostics;
using System.Net.NetworkInformation;

namespace DiscordUtilities.Core.Network;

public enum NetworkQuality
{
    Unknown,
    Poor,
    Good
}

public sealed class NetworkQualityMonitor : IDisposable
{
    private readonly double _goodLatencyMs;
    private readonly double _goodDownloadMbps;
    private readonly HttpClient _http;
    private readonly PeriodicTimer _timer;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public NetworkQuality Current { get; private set; } = NetworkQuality.Unknown;
    public double LastLatencyMs { get; private set; }
    public double LastMbps { get; private set; }

    public event Action<NetworkQuality>? QualityChanged;

    public NetworkQualityMonitor(double goodLatencyMs = 80, double goodDownloadMbps = 5)
    {
        _goodLatencyMs = goodLatencyMs;
        _goodDownloadMbps = goodDownloadMbps;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("DiscordUtilities/1.0");
        _timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
    }

    public void Start()
    {
        _loop = RunAsync(_cts.Token);
    }

    private async Task RunAsync(CancellationToken token)
    {
        await MeasureAsync(token);
        while (await _timer.WaitForNextTickAsync(token))
            await MeasureAsync(token);
    }

    public async Task MeasureAsync(CancellationToken token = default)
    {
        try
        {
            var latency = await MeasureLatencyAsync(token);
            var mbps = await MeasureThroughputAsync(token);

            LastLatencyMs = latency;
            LastMbps = mbps;

            var next = latency <= _goodLatencyMs && mbps >= _goodDownloadMbps
                ? NetworkQuality.Good
                : NetworkQuality.Poor;

            if (next != Current)
            {
                Current = next;
                QualityChanged?.Invoke(next);
            }
            else
            {
                Current = next;
            }
        }
        catch
        {
            if (Current != NetworkQuality.Poor)
            {
                Current = NetworkQuality.Poor;
                QualityChanged?.Invoke(Current);
            }
        }
    }

    private static async Task<double> MeasureLatencyAsync(CancellationToken token)
    {
        using var ping = new Ping();
        var reply = await ping.SendPingAsync("1.1.1.1", 2000);
        token.ThrowIfCancellationRequested();
        return reply.Status == IPStatus.Success ? reply.RoundtripTime : 9999;
    }

    private async Task<double> MeasureThroughputAsync(CancellationToken token)
    {
        // ~100KB sample from a fast CDN endpoint
        var url = "https://speed.cloudflare.com/__down?bytes=100000";
        var sw = Stopwatch.StartNew();
        await using var stream = await _http.GetStreamAsync(url, token);
        var buffer = new byte[8192];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, token)) > 0)
            total += read;
        sw.Stop();

        if (sw.Elapsed.TotalSeconds <= 0)
            return 0;

        return total * 8.0 / sw.Elapsed.TotalSeconds / 1_000_000.0;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _timer.Dispose();
        _http.Dispose();
        _cts.Dispose();
    }
}
