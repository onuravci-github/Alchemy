using System.Diagnostics;

namespace Alchemy;

/// <summary>
/// Time limits for everything that can wait for ever: system calls (ImageIO asks other programs of macOS to decode HEIC, AVIF…; those have been seen to
/// never answer) and PDF pages. The call runs on a thread of its own; if it takes too long, the caller goes on without it.
/// </summary>
public static class Limit
{
    /// <summary>
    /// The result of <paramref name="call"/>, or the default after <paramref name="seconds"/>. A result that comes later goes to <paramref name="late"/>
    /// (to free it). Exceptions of the call are passed on.
    /// </summary>
    public static T Call<T>(string what, double seconds, Func<T> call, Action<T> late, out bool tooLong)
    {
        T result = default; System.Runtime.ExceptionServices.ExceptionDispatchInfo error = null;
        var gate = new object(); bool done = false, left = false;
        var t = new Thread(() =>
        {
            T r = default; System.Runtime.ExceptionServices.ExceptionDispatchInfo x = null;
            try { r = call(); } catch (Exception e) { x = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e); }
            lock (gate)
            {
                if (!left) { result = r; error = x; done = true; Monitor.PulseAll(gate); return; }
            }
            Ff.Log($"{what}: answered after the limit");
            try { if (x == null) late?.Invoke(r); } catch { }
        }) { IsBackground = true, Name = what };
        t.Start();
        lock (gate)
        {
            for (var end = Stopwatch.StartNew(); !done;)
            {
                var rest = TimeSpan.FromSeconds(seconds) - end.Elapsed;
                if (rest <= TimeSpan.Zero) break;
                Monitor.Wait(gate, rest);
            }
            left = !done;
        }
        tooLong = left;
        if (left) { Ff.Log($"{what}: no answer after {seconds:0.#} s, going on without it"); return default; }
        error?.Throw();
        return result;
    }
}

public static partial class Ff
{
    /// <summary>ffmpeg counts as hanging when it has used no processor time for so long (tests make it shorter).</summary>
    public static double StallSeconds = 180;
    /// <summary>Set by the runner for its thread: true while macOS still downloads the file from iCloud. Waiting for that is not hanging.</summary>
    [ThreadStatic] public static Func<bool> InputLoading;

    /// <summary>
    /// Reads ffmpeg's progress until it ends. Ends it when the user stops, or when it hangs; then the user gets a clear message instead of a
    /// row that never finishes. Doesn't depend on ffmpeg really going away: a program stuck in the system can't be ended.
    /// </summary>
    static void Watch(Process p, Action<string> line, CancellationToken ct)
    {
        var loading = InputLoading;
        using var over = new ManualResetEventSlim();
        p.OutputDataReceived += (_, e) => { if (e.Data == null) { try { over.Set(); } catch (ObjectDisposedException) { } } else line(e.Data); };
        p.BeginOutputReadLine();
        var idle = Stopwatch.StartNew(); double used = -1, looked = 0;
        while (!over.Wait(100))
        {
            if (ct.IsCancellationRequested) { End(p, over); ct.ThrowIfCancellationRequested(); }
            if (idle.Elapsed.TotalSeconds - looked < Math.Min(2, StallSeconds / 4)) continue;
            looked = idle.Elapsed.TotalSeconds;
            double now;
            try { p.Refresh(); if (p.HasExited) { over.Wait(3000); break; } now = p.TotalProcessorTime.TotalSeconds; }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { continue; }
            if (now > used + 0.02 || loading?.Invoke() == true) { used = now; idle.Restart(); looked = 0; continue; }
            if (looked < StallSeconds) continue;
            Log($"ffmpeg did nothing for {looked:0} s and was ended");
            End(p, over);
            throw new UserError(Loc.T("mac.ffmpeg.stuck"));
        }
        if (!p.WaitForExit(10_000)) { End(p, over); throw new UserError(Loc.T("mac.ffmpeg.stuck")); }
        Task.Run(p.WaitForExit).Wait(5000);   // this one also waits for the last error lines
    }

    static void End(Process p, ManualResetEventSlim over)
    {
        try { p.Kill(true); } catch { }
        if (!over.Wait(5000)) Log("ffmpeg could not be ended (process " + p.Id + ")");
    }
}
