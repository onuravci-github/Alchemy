using System.Diagnostics;

namespace Alchemy;

/// <summary>Opening and showing files with the Mac's own tools. On any other system (development preview) nothing happens.</summary>
public static class Files
{
    static readonly bool Mac = OperatingSystem.IsMacOS();

    static void Run(string exe, params string[] args)
    {
        if (!Mac) return;
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
        }
        catch (Exception e) { Ff.Log(exe + ": " + e.Message); }
    }

    public static void Open(string path) => Run("/usr/bin/open", "--", path);
    public static void OpenApp(string bundleId) => Run("/usr/bin/open", "-b", bundleId);
    public static void OpenUrl(string url) => Run("/usr/bin/open", url);
    public static void Reveal(string path) => Run("/usr/bin/open", "-R", "--", path);
    public static void Ding() => Run("/usr/bin/afplay", "/System/Library/Sounds/Glass.aiff");

    /// <summary>Runs a system tool and returns its output ("" if it can't run).</summary>
    public static async Task<(int exit, string output)> Tool(string exe, int timeoutMs, params string[] args)
    {
        if (!Mac) return (-1, "");
        try
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(timeoutMs);
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } Ff.Log($"{exe} did not end within {timeoutMs / 1000} s"); return (-1, Path.GetFileName(exe) + ": " + Loc.T("mac.tool.stuck")); }
            var rest = TimeSpan.FromSeconds(5);
            return (p.ExitCode, await o.WaitAsync(rest) + await e.WaitAsync(rest));
        }
        catch (Exception e) { return (-1, e.Message); }
    }
}

/// <summary>Mac calls of the runner: Finder and free memory. The Windows counterpart is Engines\Runner.Windows.cs.</summary>
public sealed partial class Runner
{
    /// <summary>Memory that can be used without pushing other apps out (MB).</summary>
    public static long FreeRamMb() => MacNative.FreeMemoryMb() is long mb and > 0 ? mb : GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576 / 4;

    /// <summary>Shows a file in Finder; a folder is opened.</summary>
    public static void OpenFolder(string path)
    {
        if (File.Exists(path)) Files.Reveal(path);
        else if (Directory.Exists(path)) Files.Open(path);
    }

    public static void Open(string path) { if (path != null) Files.Open(path); }
}
