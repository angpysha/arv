using System.Diagnostics;

namespace Arv.Cli.Daemon;

/// <summary>Opens the daemon's page in the default browser for <c>arv serve --open</c> (research R-PLAT-1).</summary>
internal static class BrowserLauncher
{
    private const string LoopbackPrefix = "http://127.0.0.1:";

    /// <summary>
    /// Starts the platform opener without waiting for it. Only loopback daemon URLs are accepted.
    /// Any failure is a warning on <paramref name="err"/>, never fatal.
    /// </summary>
    public static bool TryOpen(string url, TextWriter err)
    {
        if (!url.StartsWith(LoopbackPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            ProcessStartInfo info;
            if (OperatingSystem.IsWindows())
            {
                // Assumption (not run): the shell hands an http URL to the default browser.
                info = new ProcessStartInfo(url) { UseShellExecute = true };
            }
            else
            {
                info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { UseShellExecute = false };
                info.ArgumentList.Add(url);
            }

            using var process = Process.Start(info);
            return true;
        }
        catch (Exception e)
        {
            err.Write("arv: could not open a browser: " + e.Message + "\n");
            return false;
        }
    }
}
