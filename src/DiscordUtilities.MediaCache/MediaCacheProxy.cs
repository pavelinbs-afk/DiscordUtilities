using System.Buffers;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using DiscordUtilities.Core.Network;

namespace DiscordUtilities.MediaCache;

public sealed class MediaCacheProxy : IAsyncDisposable
{
    private readonly int _port;
    private readonly DiskMediaCache _cache;
    private readonly CertificateAuthority _ca;
    private readonly NetworkQualityMonitor _network;
    private readonly bool _prefetchWhenGood;
    private readonly HttpClient _upstream;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private Task? _acceptLoop;

    public bool IsRunning { get; private set; }
    public int Port => _port;
    public DiskMediaCache Cache => _cache;
    public CertificateAuthority Authority => _ca;
    public long ProxiedRequests { get; private set; }
    public long CachedResponses { get; private set; }

    public MediaCacheProxy(
        int port,
        DiskMediaCache cache,
        CertificateAuthority ca,
        NetworkQualityMonitor network,
        bool prefetchWhenGood)
    {
        _port = port;
        _cache = cache;
        _ca = ca;
        _network = network;
        _prefetchWhenGood = prefetchWhenGood;
        _listener = new TcpListener(IPAddress.Loopback, port);
        _upstream = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        })
        {
            Timeout = TimeSpan.FromSeconds(60)
        };
        _upstream.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) DiscordUtilities/1.0");
    }

    public void Start()
    {
        if (!_ca.IsRootInstalled())
            _ca.InstallRoot();

        _listener.Start();
        IsRunning = true;
        _acceptLoop = AcceptLoopAsync(_cts.Token);
    }

    public async Task StopAsync()
    {
        IsRunning = false;
        _cts.Cancel();
        _listener.Stop();
        if (_acceptLoop is not null)
        {
            try { await _acceptLoop; } catch { /* ignore */ }
        }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(token);
            }
            catch when (token.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(client, token), token);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                var header = await ReadHttpHeaderAsync(stream, token);
                if (header is null)
                    return;

                if (header.Method.Equals("CONNECT", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleConnectAsync(stream, header.Target, token);
                    return;
                }

                // Plain HTTP (rare for Discord media) — forward with cache when possible.
                await HandlePlainHttpAsync(stream, header, token);
            }
            catch
            {
                // client disconnected / TLS errors — ignore
            }
        }
    }

    private async Task HandleConnectAsync(NetworkStream clientStream, string target, CancellationToken token)
    {
        var host = target;
        var port = 443;
        var colon = target.LastIndexOf(':');
        if (colon > 0)
        {
            host = target[..colon];
            _ = int.TryParse(target[(colon + 1)..], out port);
        }

        var ok = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
        await clientStream.WriteAsync(ok, token);

        if (!MediaHosts.IsMediaHost(host))
        {
            await TunnelAsync(clientStream, host, port, token);
            return;
        }

        var cert = _ca.GetCertificateForHost(host);
        await using var sslClient = new SslStream(clientStream, leaveInnerStreamOpen: false);
        await sslClient.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
        {
            ServerCertificate = cert,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            ApplicationProtocols = [SslApplicationProtocol.Http11]
        }, token);

        while (!token.IsCancellationRequested)
        {
            var request = await ReadHttpHeaderAsync(sslClient, token);
            if (request is null)
                break;

            ProxiedRequests++;
            await ServeMediaAsync(sslClient, host, port, request, token);

            if (request.Headers.TryGetValue("Connection", out var conn) &&
                conn.Equals("close", StringComparison.OrdinalIgnoreCase))
                break;
        }
    }

    private async Task ServeMediaAsync(
        Stream clientSsl,
        string host,
        int port,
        HttpHeaderBlock request,
        CancellationToken token)
    {
        var path = request.Target;
        if (!path.StartsWith('/'))
            path = "/" + path;

        var uri = new Uri($"https://{host}:{port}{path}");
        var cacheKey = MediaHosts.BuildCacheKey(uri);
        var isMedia = MediaHosts.LooksLikeMediaPath(path) || MediaHosts.IsMediaHost(host);

        // On poor network: prefer cache, skip re-download when possible.
        if (isMedia && _cache.TryGet(cacheKey, out var cached))
        {
            CachedResponses++;
            await WriteCachedResponseAsync(clientSsl, cached, token);
            return;
        }

        // Good network + miss: fetch and store (precache).
        // Poor network + miss: still fetch once (user opened it), then cache.
        try
        {
            using var upstreamRequest = new HttpRequestMessage(new HttpMethod(request.Method), uri);
            foreach (var (key, value) in request.Headers)
            {
                if (IsHopByHop(key) || key.Equals("Host", StringComparison.OrdinalIgnoreCase))
                    continue;
                upstreamRequest.Headers.TryAddWithoutValidation(key, value);
            }

            using var response = await _upstream.SendAsync(
                upstreamRequest,
                HttpCompletionOption.ResponseHeadersRead,
                token);

            var body = await response.Content.ReadAsByteArrayAsync(token);
            var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
            var status = (int)response.StatusCode;

            if (isMedia)
                _cache.Put(cacheKey, body, contentType, status);

            await WriteRawResponseAsync(clientSsl, status, response.ReasonPhrase ?? "OK", contentType, body, token);

            // Prefetch warm: on good network, touch is enough — already cached above.
            if (_prefetchWhenGood && _network.Current == NetworkQuality.Good && isMedia)
            {
                // already stored; future opens hit disk
            }
        }
        catch
        {
            // Last resort: stale cache if any
            if (_cache.TryGet(cacheKey, out var stale))
            {
                CachedResponses++;
                await WriteCachedResponseAsync(clientSsl, stale, token);
                return;
            }

            var fail = Encoding.ASCII.GetBytes("HTTP/1.1 502 Bad Gateway\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
            await clientSsl.WriteAsync(fail, token);
        }
    }

    private async Task HandlePlainHttpAsync(NetworkStream stream, HttpHeaderBlock request, CancellationToken token)
    {
        // Absolute-form URI expected for proxy HTTP requests.
        if (!Uri.TryCreate(request.Target, UriKind.Absolute, out var uri))
        {
            var bad = Encoding.ASCII.GetBytes("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n");
            await stream.WriteAsync(bad, token);
            return;
        }

        ProxiedRequests++;
        var cacheKey = MediaHosts.BuildCacheKey(uri);
        if (MediaHosts.IsMediaHost(uri.Host) && _cache.TryGet(cacheKey, out var cached))
        {
            CachedResponses++;
            await WriteCachedResponseAsync(stream, cached, token);
            return;
        }

        using var upstreamRequest = new HttpRequestMessage(new HttpMethod(request.Method), uri);
        using var response = await _upstream.SendAsync(upstreamRequest, token);
        var body = await response.Content.ReadAsByteArrayAsync(token);
        var contentType = response.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
        if (MediaHosts.IsMediaHost(uri.Host))
            _cache.Put(cacheKey, body, contentType, (int)response.StatusCode);

        await WriteRawResponseAsync(stream, (int)response.StatusCode, response.ReasonPhrase ?? "OK", contentType, body, token);
    }

    private static async Task TunnelAsync(NetworkStream clientStream, string host, int port, CancellationToken token)
    {
        using var remote = new TcpClient();
        await remote.ConnectAsync(host, port, token);
        await using var remoteStream = remote.GetStream();

        var c2s = clientStream.CopyToAsync(remoteStream, token);
        var s2c = remoteStream.CopyToAsync(clientStream, token);
        await Task.WhenAny(c2s, s2c);
    }

    private static async Task WriteCachedResponseAsync(Stream stream, CachedMedia cached, CancellationToken token)
    {
        await WriteRawResponseAsync(stream, cached.StatusCode, "OK", cached.ContentType, cached.Body, token);
    }

    private static async Task WriteRawResponseAsync(
        Stream stream,
        int status,
        string reason,
        string contentType,
        byte[] body,
        CancellationToken token)
    {
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {reason}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: public, max-age=31536000, immutable\r\n" +
            "Connection: keep-alive\r\n" +
            "\r\n");

        await stream.WriteAsync(header, token);
        await stream.WriteAsync(body, token);
        await stream.FlushAsync(token);
    }

    private static bool IsHopByHop(string key) =>
        key.Equals("Connection", StringComparison.OrdinalIgnoreCase)
        || key.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase)
        || key.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase)
        || key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
        || key.Equals("TE", StringComparison.OrdinalIgnoreCase)
        || key.Equals("Trailer", StringComparison.OrdinalIgnoreCase)
        || key.Equals("Upgrade", StringComparison.OrdinalIgnoreCase)
        || key.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase)
        || key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase);

    private static async Task<HttpHeaderBlock?> ReadHttpHeaderAsync(Stream stream, CancellationToken token)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), token);
                if (read == 0)
                    return total == 0 ? null : null;

                total += read;
                var span = buffer.AsSpan(0, total);
                var end = IndexOfHeaderEnd(span);
                if (end < 0)
                    continue;

                var text = Encoding.ASCII.GetString(span[..end]);
                var lines = text.Split("\r\n", StringSplitOptions.None);
                if (lines.Length == 0)
                    return null;

                var parts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2)
                    return null;

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (var i = 1; i < lines.Length; i++)
                {
                    var line = lines[i];
                    if (string.IsNullOrEmpty(line))
                        break;
                    var idx = line.IndexOf(':');
                    if (idx <= 0)
                        continue;
                    headers[line[..idx].Trim()] = line[(idx + 1)..].Trim();
                }

                // Discard any accidental body bytes for GET-like proxy use (media GETs).
                return new HttpHeaderBlock(parts[0], parts[1], headers);
            }

            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static int IndexOfHeaderEnd(ReadOnlySpan<byte> data)
    {
        for (var i = 0; i < data.Length - 3; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                return i + 4;
        }
        return -1;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        _upstream.Dispose();
        _cache.Dispose();
        _ca.Dispose();
        _cts.Dispose();
    }

    private sealed record HttpHeaderBlock(
        string Method,
        string Target,
        Dictionary<string, string> Headers);
}
