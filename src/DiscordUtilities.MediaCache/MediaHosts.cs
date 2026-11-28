namespace DiscordUtilities.MediaCache;

public static class MediaHosts
{
    private static readonly HashSet<string> Hosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "media.discordapp.net",
        "cdn.discordapp.com",
        "cdn.discordapp.net",
        "media.tenor.com",
        "c.tenor.com",
        "tenor.com",
        "i.giphy.com",
        "media.giphy.com",
        "media0.giphy.com",
        "media1.giphy.com",
        "media2.giphy.com",
        "media3.giphy.com",
        "media4.giphy.com",
        "images-ext-1.discordapp.net",
        "images-ext-2.discordapp.net"
    };

    private static readonly string[] Extensions =
    [
        ".gif", ".webp", ".png", ".jpg", ".jpeg", ".mp4", ".webm", ".gifv"
    ];

    public static bool IsMediaHost(string host)
    {
        if (Hosts.Contains(host))
            return true;

        // *.tenor.com / *.discordapp.net style
        return host.EndsWith(".tenor.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".discordapp.net", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".discordapp.com", StringComparison.OrdinalIgnoreCase)
               || host.EndsWith(".giphy.com", StringComparison.OrdinalIgnoreCase);
    }

    public static bool LooksLikeMediaPath(string path)
    {
        var clean = path.Split('?', 2)[0];
        return Extensions.Any(ext => clean.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
    }

    public static string BuildCacheKey(Uri uri)
    {
        // Signed Discord CDN URLs change query params — key by host + path only.
        return $"{uri.Host.ToLowerInvariant()}{uri.AbsolutePath}".ToLowerInvariant();
    }
}
