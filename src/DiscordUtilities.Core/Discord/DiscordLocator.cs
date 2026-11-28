using System.Diagnostics;
using System.Text.RegularExpressions;

namespace DiscordUtilities.Core.Discord;

public static class DiscordLocator
{
    private static readonly Regex AppFolderRegex = new(@"^app-(\d+\.\d+\.\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string? FindDiscordExecutable()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roots = new[]
        {
            Path.Combine(local, "Discord"),
            Path.Combine(local, "DiscordCanary"),
            Path.Combine(local, "DiscordPTB")
        };

        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
                continue;

            var latest = Directory.GetDirectories(root)
                .Select(dir => new
                {
                    Dir = dir,
                    Match = AppFolderRegex.Match(Path.GetFileName(dir) ?? string.Empty)
                })
                .Where(x => x.Match.Success)
                .Select(x => new
                {
                    x.Dir,
                    Version = Version.TryParse(x.Match.Groups[1].Value, out var v) ? v : new Version(0, 0)
                })
                .OrderByDescending(x => x.Version)
                .FirstOrDefault();

            if (latest is null)
                continue;

            var exeName = Path.GetFileName(root) + ".exe";
            var exe = Path.Combine(latest.Dir, exeName);
            if (File.Exists(exe))
                return exe;
        }

        return null;
    }

    public static bool IsDiscordRunning() =>
        Process.GetProcesses().Any(p =>
        {
            try
            {
                return p.ProcessName.StartsWith("Discord", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
            finally
            {
                p.Dispose();
            }
        });

    public static Process? LaunchWithProxy(string proxyHost, int proxyPort, long diskCacheBytes = 1_073_741_824)
    {
        var exe = FindDiscordExecutable();
        if (exe is null)
            return null;

        var start = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = $"--proxy-server={proxyHost}:{proxyPort} --disk-cache-size={diskCacheBytes}",
            UseShellExecute = true
        };

        return Process.Start(start);
    }
}
