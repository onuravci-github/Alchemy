using System.Diagnostics;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace Alchemy;

/// <summary>
/// Plays a part of a file for the edit window, with the ffmpeg that is there anyway: pictures come as raw frames through a pipe,
/// the sound is written to a small temporary file (with the volume and fades of the edit, so they can be heard) and played by the Mac's afplay.
/// </summary>
public sealed class Player(string path, MediaInfo info, bool video, bool audio)
{
    const int Fps = 25;
    const double Part = 180;            // seconds prepared at once; longer ranges go on by themselves
    const double AfplayDelay = 0.12;    // afplay needs a moment before the first sound

    /// <summary>Extra seconds of ffmpeg audio filters for a part: (part start, part end) → "volume=…,afade=…" or "".</summary>
    public Func<double, double, string> AudioFilter = (_, _) => "";
    /// <summary>UI thread: a new picture is in <see cref="Picture"/>.</summary>
    public Action FrameReady;
    /// <summary>UI thread: playing ended by itself (or could not start).</summary>
    public Action Ended;
    public WriteableBitmap Picture { get; private set; }
    public bool Playing => _run != null;

    sealed class Run
    {
        public readonly CancellationTokenSource Stop = new();
        public readonly Stopwatch Clock = new();
        public readonly List<Process> Tools = new();
        public double From, Until, End;
        public string Sound;
    }
    Run _run;

    /// <summary>Second in the file that is being shown.</summary>
    public double Position => _run is not { } r ? _last : Math.Clamp(r.From + r.Clock.Elapsed.TotalSeconds - (r.Sound != null ? AfplayDelay : 0), r.From, r.Until);
    double _last;

    public void Play(double from, double end)
    {
        Stop();
        var r = new Run { From = from, End = end, Until = Math.Min(end, from + Part) };
        _run = r; _last = from;
        Task.Run(() => Work(r));
    }

    public void Stop()
    {
        if (_run is not { } r) return;
        _last = Position; _run = null;
        r.Clock.Stop(); r.Stop.Cancel();
        lock (r.Tools) foreach (var p in r.Tools) Kill(p);
    }

    static void Kill(Process p) { try { if (!p.HasExited) p.Kill(); } catch { } }

    Process Start(Run r, string exe, string args, bool pipe)
    {
        lock (r.Tools)
        {
            r.Stop.Token.ThrowIfCancellationRequested();
            var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = pipe });
            r.Tools.Add(p);
            return p;
        }
    }

    void Work(Run r)
    {
        string wav = null; bool ok = true;
        try
        {
            if (audio) wav = MakeSound(r);
            r.Stop.Token.ThrowIfCancellationRequested();
            if (wav != null && OperatingSystem.IsMacOS()) { Start(r, "/usr/bin/afplay", Ff.Q(wav), false); r.Sound = wav; }
            r.Clock.Start();
            if (video) ShowFrames(r);
            while (r.Clock.Elapsed.TotalSeconds < r.Until - r.From) { if (r.Stop.Token.WaitHandle.WaitOne(30)) break; }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ok = false; Ff.Log("preview: " + e.Message); }
        finally
        {
            lock (r.Tools) foreach (var p in r.Tools) { Kill(p); p.Dispose(); }
            if (wav != null) Temp.Delete(wav);
        }
        Dispatcher.UIThread.Post(() =>
        {
            if (_run != r) return;
            if (ok && r.Until < r.End - 0.1) { Play(r.Until, r.End); return; }
            _last = r.Until; _run = null; Ended?.Invoke();
        });
    }

    string MakeSound(Run r)
    {
        var wav = Temp.File("wav");
        var f = AudioFilter(r.From, r.Until);
        var p = Start(r, Ff.FFmpeg, $"-hide_banner -loglevel error -nostdin -y -ss {Ff.F(r.From)} -t {Ff.F(r.Until - r.From)} -i {Ff.Q(path)} -map 0:a:0 -vn {(f.Length > 0 ? $"-af \"{f}\"" : "")} -c:a pcm_s16le -ar 48000 -ac 2 {Ff.Q(wav)}", false);
        if (!p.WaitForExit(60_000)) { Ff.Log("preview: the sound took too long"); Kill(p); return null; }
        if (p.ExitCode == 0 && File.Exists(wav)) return wav;
        Temp.Delete(wav); return null;
    }

    void ShowFrames(Run r)
    {
        // at most 960×540: sharp enough for the preview, light enough to keep up
        double k = Math.Min(1, Math.Min(960.0 / Math.Max(1, info.Width), 540.0 / Math.Max(1, info.Height)));
        int w = Math.Max(2, (int)(info.Width * k) / 2 * 2), h = Math.Max(2, (int)(info.Height * k) / 2 * 2);
        // the Mac's own decoder saves power, but for some formats (AV1 on most Macs) ffmpeg doesn't fall back to its own when it isn't there
        var p = Start(r, Ff.FFmpeg, $"-hide_banner -loglevel error -nostdin {(info.VCodec is "h264" or "hevc" or "prores" ? "-hwaccel auto " : "")}-ss {Ff.F(r.From)} -t {Ff.F(r.Until - r.From)} -i {Ff.Q(path)} -map 0:v:0 -an -vf \"fps={Fps},scale={w}:{h},format=bgra\" -f rawvideo pipe:1", true);
        var s = p.StandardOutput.BaseStream;
        var buf = new byte[w * h * 4];
        double lag = r.Sound != null ? AfplayDelay : 0;
        for (int n = 0; !r.Stop.IsCancellationRequested; n++)
        {
            if (s.ReadAtLeast(buf, buf.Length, false) < buf.Length) break;
            double wait = n / (double)Fps + lag - r.Clock.Elapsed.TotalSeconds;
            if (wait > 0) { if (r.Stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(wait))) break; }
            else if (wait < -2.0 / Fps && n % 5 != 0) continue;   // too late: skip pictures instead of falling behind
            Dispatcher.UIThread.Invoke(() => { if (_run == r) Put(buf, w, h); });
        }
    }

    unsafe void Put(byte[] buf, int w, int h)
    {
        if (Picture == null || Picture.PixelSize != new PixelSize(w, h)) Picture = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = Picture.Lock())
            for (int y = 0; y < h; y++) new ReadOnlySpan<byte>(buf, y * w * 4, w * 4).CopyTo(new Span<byte>((byte*)fb.Address + (long)y * fb.RowBytes, w * 4));
        FrameReady?.Invoke();
    }
}
