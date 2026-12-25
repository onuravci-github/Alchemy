using System.Text;

namespace Alchemy;

/// <summary>Video, audio, GIF and subtitle conversions (ffmpeg).</summary>
public static class MediaEngine
{
    static string F(double v) => Ff.F(v);
    static string Q(string p) => Ff.Q(p);

    static readonly int[] AacKbps = [96, 128, 192, 256];
    static readonly int[] Mp3Kbps = [128, 192, 256, 320];

#if MAC
    [ThreadStatic] static bool _hardware, _processorOnly;
    /// <summary>The Mac's media engine refuses some videos (very large ones, for example): those are encoded by the processor instead.</summary>
    static void OrProcessor(Action run)
    {
        _hardware = false;
        try { run(); }
        catch (UserError e) when (_hardware && !_processorOnly)
        {
            Ff.Log("hardware encoding failed, using the processor: " + e.Message);
            _processorOnly = true;
            try { run(); } finally { _processorOnly = false; }
        }
    }
    static bool Hardware(bool available) => available && Program.S.UseGpu && !_processorOnly && (_hardware = true);
#else
    static void OrProcessor(Action run) => run();
#endif

    // ---------------- single file ----------------
    public static void Convert(Item it, Target t, string outPath, Action<double> progress, CancellationToken ct)
    {
        OrProcessor(() => ConvertOnce(it, t, outPath, progress, ct));
        if (Playlist.Is(it.Path) && Ff.Capture == null) Whole(it, t, outPath);
    }

    /// <summary>ffmpeg is content with a video that broke off on its way from the internet, even with nothing at all. The user is not.</summary>
    static void Whole(Item it, Target t, string outPath)
    {
        if (t.Group is not (Group.Video or Group.Audio) || t.Id is "gif" or "webp-anim") return;
        var got = Ff.Info(outPath);
        bool ok = got != null && got.Duration > 0 && (t.Group == Group.Audio || got.HasVideo);
        // one video at an address tells its length itself; the lengths in a list can be a guess, and lost parts of a list are noticed while converting
        if (ok && it.Info?.Duration > 0 && !it.Opt.HasTrim && it.Opt.Speed == 1 && t.Id != "m4r" && Playlist.IsOneAtAnAddress(it.Path)) ok = got.Duration > it.Info.Duration * 0.97 - 1;
        if (!ok) throw new UserError(Loc.T("err.playlistLost"));
    }
    static void ConvertOnce(Item it, Target t, string outPath, Action<double> progress, CancellationToken ct)
    {
        Playlist.Check(it.Path);
        var e = it.Edit ?? new Edit();
        var o = Effective(it.Opt, e);
        var info = it.Info ?? Ff.Info(it.Path) ?? (Playlist.Is(it.Path) ? throw new UserError(Loc.T("err.playlistLost")) : new MediaInfo());

        if (it.Kind == Kind.Subtitle)
        {
            Ff.Run($"-i {Q(it.Path)} {Q(outPath)}", 0, null, ct);
            return;
        }

        // a live broadcast has no end: it is recorded for as long as the user says
        if (Playlist.Is(it.Path) && info.Duration <= 0 && o.TrimEnd <= 0) throw new UserError(Loc.T("err.playlistLive"));
        double start = Math.Max(0, o.TrimStart);
        double end = o.TrimEnd > start ? Math.Min(o.TrimEnd, info.Duration > 0 ? info.Duration : o.TrimEnd) : info.Duration;
        double inDur = Math.Max(0.04, end - start);
        double speed = o.Speed is > 0.1 and < 10 ? o.Speed : 1;
        double outDur = inDur / speed;
        if (t.Id == "m4r") outDur = Math.Min(outDur, 40);

        // -ss and -t are input options so the output duration stays correct when the speed changes
        string input = (start > 0 ? $"-ss {F(start)} " : "") + (o.TrimEnd > start ? $"-t {F(inDur)} " : "") + Ff.In(it.Path);
        string limit = t.Id == "m4r" ? " -t 40" : "";

        switch (t.Id)
        {
            case "mp4" or "mp4-hevc" or "mkv" or "mov" or "webm" or "avi" or "wmv" or "ts" or "m3u8":
                VideoOut(it, o, e, info, t, input, outDur, outPath, progress, ct);
                return;
            case "gif" or "webp-anim":
                {
                    var vf = AnimFilter(o, info, t, VideoFilters(o, info, includeScale: false), e);
                    var enc = t.Id == "gif" ? "-loop 0" : $"-c:v libwebp_anim -loop 0 -lossless 0 -compression_level 4 -q:v {new[] { 50, 65, 78, 90 }[o.Quality]}";
                    Ff.Run($"{input} -filter_complex \"{vf}\" -an {enc} {Q(outPath)}", outDur, progress, ct);
                    return;
                }
            case "audio-video":
                {
                    int w = 1280, h = 720;
                    var af = AudioFilters(o, e, outDur);
                    string a = af.Length > 0 ? $"[0:a]{af},asplit[a1][a2]" : "[0:a]asplit[a1][a2]";
                    var fc = $"{a};color=c=0x0E1020:s={w}x{h}:r=30[bg];" +
                             $"[a1]showwaves=s={w}x{h / 2}:mode=cline:rate=30:colors=0xFF4D6D|0x4D8DFF:scale=sqrt:split_channels=0,format=rgba[wv];" +
                             $"[bg][wv]overlay=0:{h / 4}:shortest=1,format=yuv420p[v]";
                    Ff.Run($"{input} -filter_complex \"{fc}\" -map \"[v]\" -map \"[a2]\" {H264(o, false)} -c:a aac -b:a {AacKbps[o.Quality]}k -shortest -movflags +faststart {Q(outPath)}", outDur, progress, ct);
                    return;
                }
            case "frames-png" or "frames-jpg":
                {
                    var vf = new List<string>(VideoFilters(o, info, includeScale: true));
                    if (o.FrameFps > 0) vf.Insert(0, "fps=" + F(o.FrameFps));
                    string q = t.Id == "frames-jpg" ? $"-q:v {new[] { 8, 5, 3, 2 }[o.Quality]}" : "";
                    var f = vf.Count > 0 ? $"-vf \"{string.Join(",", vf)}\"" : "";
                    Ff.Run($"{input} {f} -an -fps_mode vfr {q} {Q(outPath)}", outDur, progress, ct);
                    return;
                }
            case "thumb":
                {
                    double at = info.Duration > 0 ? start + inDur * 0.4 : 0;
                    var vf = VideoFilters(o, info, includeScale: true);
                    var f = vf.Count > 0 ? $"-vf \"{string.Join(",", vf)}\"" : "";
                    Ff.Run($"-ss {F(at)} {Ff.In(it.Path)} {f} -frames:v 1 -update 1 -q:v 2 {Q(outPath)}", 0, null, ct);
                    return;
                }
        }

        // ---- audio outputs ----
        if (!info.HasAudio) throw new UserError(Loc.T("err.noAudio"));
        var afs = AudioFilters(o, e, outDur);
        string afArg = afs.Length > 0 ? $"-af \"{afs}\"" : "";
        bool cover = info.HasCover && it.Kind == Kind.Audio && t.Id is "mp3" or "flac" or "m4a";
        string codec = t.Id switch
        {
            "mp3" => $"-c:a libmp3lame -b:a {Mp3Kbps[o.Quality]}k" + (cover ? " -id3v2_version 3" : ""),
            "m4a" or "m4r" => $"-c:a aac -b:a {AacKbps[o.Quality]}k" + (t.Id == "m4r" ? " -f ipod" : " -movflags +faststart"),
            "aac" => $"-c:a aac -b:a {AacKbps[o.Quality]}k -f adts",
            "wav" => "-c:a pcm_s16le",
            "aiff" => "-c:a pcm_s16be",
            "flac" => "-c:a flac -compression_level 6",
            "ogg" => $"-c:a libvorbis -q:a {new[] { 3, 5, 6, 8 }[o.Quality]}",
            "opus" => $"-c:a libopus -b:a {new[] { 48, 96, 128, 192 }[o.Quality]}k -vbr on",
            "wma" => $"-c:a wmav2 -b:a {new[] { 128, 160, 192, 256 }[o.Quality]}k",
            _ => throw new UserError(Loc.T("err.conversionUnsupported"))
        };
        // opus supports only 48 kHz; other lossy formats do not like anything above 48 kHz (96/192 kHz sources)
        string ar = t.Id == "opus" || (info.SampleRate > 48000 && t.Id is not ("wav" or "flac" or "aiff")) ? "-ar 48000" : "";
        string mono = o.Mono ? "-ac 1" : t.Id is "mp3" or "wma" or "m4r" ? "-ac 2" : "";
        string maps = cover ? "-map 0:a:0 -map 0:v:0 -c:v copy -disposition:v:0 attached_pic" : "-map 0:a:0 -vn";
        try
        {
            Ff.Run($"{input} {maps} -map_metadata 0 {afArg} {codec} {ar} {mono}{limit} {Q(outPath)}", outDur, progress, ct);
        }
        catch (UserError) when (cover)
        {
            // the cover art does not fit this container: retry without it
            Ff.Run($"{input} -map 0:a:0 -vn -map_metadata 0 {afArg} {codec} {ar} {mono}{limit} {Q(outPath)}", outDur, progress, ct);
        }
    }

    // ---------------- video output ----------------
    static void VideoOut(Item it, Options o, Edit e, MediaInfo info, Target t, string input, double outDur, string outPath, Action<double> progress, CancellationToken ct)
    {
        if (!info.HasVideo) throw new UserError(Loc.T("err.noVideo"));

        bool hls = t.Id == "m3u8";
        string folder = hls ? Path.GetDirectoryName(outPath) : null;   // the parts are written next to the list

        // 1) without re-encoding (remux): instant and lossless
        if (o.FastCopy && !o.HasVideoEdits && !o.HasTrim && !o.Normalize && !o.Mono && !e.HasAudio && it.Ext != t.Ext && CanCopy(info, t))
        {
            try
            {
                string mute = o.Mute ? "-an" : "-map 0:a?";
                string extra = t.Ext is "mp4" or "mov" ? "-movflags +faststart" + (info.VCodec == "hevc" ? " -tag:v hvc1" : "") : "";
                if (hls) extra = HlsOut;
                Ff.Run($"{Ff.In(it.Path)} -map 0:v:0 {mute} -c copy -map_metadata 0 {extra} {Q(outPath)}", outDur, progress, ct, folder);
                return;
            }
            catch (UserError) { Ff.Log("remux failed, re-encoding"); }
        }

        // 2) target size: compute the bitrate, lower the resolution if needed
        double kbpsV = 0; int kbpsA = AacKbps[o.Quality];
        var opt = o;
        if (o.SizeLimitMb > 0 && outDur > 0)
        {
            double totalKbps = o.SizeLimitMb * 8 * 1024 * 1024 / 1000.0 / outDur * 0.96;
            kbpsA = o.Mute || !info.HasAudio ? 0 : totalKbps < 600 ? 64 : totalKbps < 1500 ? 96 : 128;
            kbpsV = Math.Max(60, totalKbps - kbpsA);
            if (o.VideoHeight == 0)
            {
                opt = o.Clone();
                int srcH = Math.Min(info.Width, info.Height);
                int auto = kbpsV < 350 ? 360 : kbpsV < 800 ? 480 : kbpsV < 2000 ? 720 : kbpsV < 4500 ? 1080 : 0;
                if (auto > 0 && srcH > auto) opt.VideoHeight = auto;
            }
        }

        for (int attempt = 0; attempt < 3; attempt++)
        {
            if (hls) foreach (var old in HlsParts(folder)) File.Delete(old);   // of an attempt that failed or got too big
            var vf = VideoFilters(opt, info, includeScale: true);
            var af = AudioFilters(opt, e, outDur);
            string vfArg = vf.Count > 0 ? $"-vf \"{string.Join(",", vf)}\"" : "";
            string afArg = !opt.Mute && af.Length > 0 ? $"-af \"{af}\"" : "";
            string vcodec, acodec, extra = "";
            switch (t.Id)
            {
                case "mp4-hevc":
                    vcodec = Hevc(opt, kbpsV); acodec = $"-c:a aac -b:a {kbpsA}k"; extra = "-movflags +faststart -tag:v hvc1"; break;
                case "webm":
                    vcodec = Ff.NvencAv1 && Program.S.UseGpu
                        ? $"-c:v av1_nvenc -preset p5 -rc vbr " + (kbpsV > 0 ? Rate(kbpsV) : $"-cq {new[] { 40, 35, 31, 27 }[opt.Quality]} -b:v 0") + " -pix_fmt yuv420p"
                        : $"-c:v libvpx-vp9 -row-mt 1 -deadline good -cpu-used 4 " + (kbpsV > 0 ? Rate(kbpsV) : $"-crf {new[] { 38, 33, 30, 26 }[opt.Quality]} -b:v 0") + " -pix_fmt yuv420p";
                    acodec = $"-c:a libopus -b:a {Math.Max(48, Math.Min(kbpsA, 160))}k"; break;
                case "avi":
                    vcodec = "-c:v mpeg4 -vtag xvid " + (kbpsV > 0 ? Rate(kbpsV) : $"-q:v {new[] { 7, 5, 3, 2 }[opt.Quality]}");
                    acodec = $"-c:a libmp3lame -b:a {Math.Max(128, kbpsA)}k -ac 2"; break;
                case "wmv":
                    vcodec = "-c:v wmv2 " + (kbpsV > 0 ? Rate(kbpsV) : $"-q:v {new[] { 7, 5, 3, 2 }[opt.Quality]}");
                    acodec = $"-c:a wmav2 -b:a {Math.Max(128, kbpsA)}k -ac 2"; break;
                default: // mp4, mkv, mov, ts, m3u8
                    vcodec = H264(opt, kbpsV > 0, kbpsV); acodec = $"-c:a aac -b:a {kbpsA}k";
                    if (t.Ext is "mp4" or "mov") extra = "-movflags +faststart";
                    // every part has to start with a full picture
                    if (hls) extra = (vcodec.Contains("nvenc") ? "-forced-idr 1 " : "") + $"-force_key_frames \"expr:gte(t,n_forced*{HlsSeconds})\" " + HlsOut;
                    break;
            }
            string audio = opt.Mute || !info.HasAudio ? "-an" : $"-map 0:a:0? {acodec} {afArg}";
            Ff.Run($"{input} -map 0:v:0 {vfArg} {vcodec} {audio} -map_metadata 0 {extra} {Q(outPath)}", outDur, progress, ct, folder);

            if (o.SizeLimitMb <= 0) return;
            long size = new FileInfo(outPath).Length + (hls ? HlsParts(folder).Sum(f => new FileInfo(f).Length) : 0);
            long lim = (long)(o.SizeLimitMb * 1024 * 1024);
            if (size <= lim) return;
            Ff.Log($"target size exceeded ({size} > {lim}), lowering bitrate");
            kbpsV *= (double)lim / size * 0.92;
            progress?.Invoke(0);
        }
        throw new UserError(Loc.T("err.sizeLimit"));
    }

    // ---- streams (.m3u8): the list and its parts; the parts have plain names, because a name in a list is a web address
    const int HlsSeconds = 6;
    static readonly string HlsOut = $"-f hls -hls_time {HlsSeconds} -hls_playlist_type vod -hls_segment_filename part_%05d.ts";
    static string[] HlsParts(string folder) => Directory.Exists(folder) ? Directory.GetFiles(folder, "part_*.ts") : [];

    static string Rate(double kbps) => $"-b:v {kbps:0}k -maxrate {kbps * 1.4:0}k -bufsize {kbps * 2:0}k";

    static string H264(Options o, bool rated, double kbps = 0)
    {
#if MAC
        // Apple's media engine: constant quality 1…100 (higher is better), or a bitrate for the target size
        if (Hardware(Ff.VideoToolbox))
            return "-c:v h264_videotoolbox " + (rated ? Rate(kbps) : $"-q:v {new[] { 42, 55, 65, 76 }[o.Quality]}") + " -pix_fmt yuv420p -profile:v high";
#else
        if (Ff.Nvenc && Program.S.UseGpu)
            return "-c:v h264_nvenc -preset p5 -tune hq -spatial-aq 1 -rc vbr " +
                   (rated ? Rate(kbps) + " -multipass fullres" : $"-cq {new[] { 30, 26, 22, 19 }[o.Quality]} -b:v 0") + " -pix_fmt yuv420p -profile:v high";
#endif
        return $"-c:v libx264 -preset {(o.Quality == 3 ? "slow" : o.Quality == 0 ? "faster" : "medium")} " +
               (rated ? Rate(kbps) : $"-crf {new[] { 28, 23, 20, 17 }[o.Quality]}") + " -pix_fmt yuv420p";
    }

    static string Hevc(Options o, double kbps)
    {
#if MAC
        if (Hardware(Ff.VideoToolboxHevc))
            return "-c:v hevc_videotoolbox " + (kbps > 0 ? Rate(kbps) : $"-q:v {new[] { 38, 50, 60, 72 }[o.Quality]}") + " -pix_fmt yuv420p";
#else
        if (Ff.NvencHevc && Program.S.UseGpu)
            return "-c:v hevc_nvenc -preset p5 -tune hq -spatial-aq 1 -rc vbr " +
                   (kbps > 0 ? Rate(kbps) + " -multipass fullres" : $"-cq {new[] { 32, 28, 24, 21 }[o.Quality]} -b:v 0") + " -pix_fmt yuv420p";
#endif
        return "-c:v libx265 -preset medium " + (kbps > 0 ? Rate(kbps) : $"-crf {new[] { 30, 26, 23, 20 }[o.Quality]}") + " -pix_fmt yuv420p";
    }

    static bool CanCopy(MediaInfo i, Target t)
    {
        string v = i.VCodec ?? "", a = i.ACodec ?? "";
        bool aOk(params string[] ok) => !i.HasAudio || ok.Contains(a);
        return t.Id switch
        {
            "mp4" or "mov" => v is "h264" or "hevc" or "av1" or "mpeg4" && aOk("aac", "mp3", "alac", "ac3", "eac3", "opus"),
            "mkv" => true,
            "ts" => v is "h264" or "hevc" or "mpeg2video" && aOk("aac", "mp3", "mp2", "ac3", "eac3"),
            "m3u8" => v is "h264" && aOk("aac", "mp3", "ac3", "eac3"),
            "webm" => v is "vp8" or "vp9" or "av1" && aOk("opus", "vorbis"),
            _ => false
        };
    }

    // ---------------- filters ----------------
    /// <summary>Speed, rotation, mirroring, resolution, fps.</summary>
    static List<string> VideoFilters(Options o, MediaInfo info, bool includeScale)
    {
        var l = new List<string>();
        if (o.Speed is > 0.1 and < 10 && o.Speed != 1) l.Add($"setpts=PTS/{F(o.Speed)}");
        switch (o.Rotate)
        {
            case 90: l.Add("transpose=1"); break;
            case 180: l.Add("transpose=1,transpose=1"); break;
            case 270: l.Add("transpose=2"); break;
        }
        if (o.FlipH) l.Add("hflip");
        if (includeScale && o.VideoHeight > 0)
        {
            // short edge matches the target height (for portrait video too, 1080p = 1080 width)
            bool portrait = info.Height > info.Width ^ (o.Rotate % 180 == 90);
            int shortSide = Math.Min(info.Width, info.Height);
            if (shortSide == 0 || shortSide > o.VideoHeight)
                l.Add(portrait ? $"scale={o.VideoHeight}:-2:flags=lanczos" : $"scale=-2:{o.VideoHeight}:flags=lanczos");
        }
        if (includeScale && (info.Width % 2 == 1 || info.Height % 2 == 1) && o.VideoHeight == 0) l.Add("scale=trunc(iw/2)*2:trunc(ih/2)*2");
        if (o.Fps > 0) l.Add("fps=" + o.Fps);
        return l;
    }

    /// <summary>Panel options with the edit window's mute / normalize folded in (a copy; the item is not changed).</summary>
    public static Options Effective(Options opt, Edit e)
    {
        var o = opt.Clone();
        if (e == null) return o;
        if (e.Mute) o.Mute = true;
        if (e.Normalize) o.Normalize = true;
        return o;
    }

    /// <summary>Speed, normalize, volume, fades (<paramref name="outDur"/> = output length, needed for the fade-out).</summary>
    public static string AudioFilters(Options o, Edit e = null, double outDur = 0)
    {
        var l = new List<string>();
        if (o.Speed is > 0.1 and < 10 && o.Speed != 1)
        {
            double s = o.Speed;
            while (s > 2.0) { l.Add("atempo=2.0"); s /= 2; }
            while (s < 0.5) { l.Add("atempo=0.5"); s /= 0.5; }
            l.Add("atempo=" + F(s));
        }
        if (o.Normalize) l.Add("loudnorm=I=-16:TP=-1.5:LRA=11");
        if (e != null)
        {
            // after loudnorm, so a level change still applies on top of the even level
            if (e.VolumeDb != 0) l.Add($"volume={F(Math.Clamp(e.VolumeDb, -60, 30))}dB");
            double fi = Math.Max(0, e.FadeIn), fo = Math.Max(0, e.FadeOut);
            if (outDur > 0 && fi + fo > outDur) { double k = outDur / (fi + fo); fi *= k; fo *= k; }
            if (fi > 0) l.Add($"afade=t=in:st=0:d={F(fi)}");
            if (fo > 0 && outDur > 0) l.Add($"afade=t=out:st={F(Math.Max(0, outDur - fo))}:d={F(fo)}");
        }
        return string.Join(",", l);
    }

    /// <summary>GIF / animated WEBP: frame rate + width depend on quality; palette-based for GIF.</summary>
    public static string AnimFilter(Options o, MediaInfo info, Target t, List<string> pre, Edit e = null)
    {
        int fps = e?.GifFps > 0 ? e.GifFps : o.Fps > 0 ? o.Fps : new[] { 10, 12, 15, 20 }[o.Quality];
        if (info.Fps > 0 && fps > info.Fps) fps = (int)Math.Round(info.Fps);
        int w = o.VideoHeight > 0 ? o.VideoHeight * 16 / 9 : new[] { 320, 400, 480, 640 }[o.Quality];
        if (o.VideoHeight > 0 && info.Width > 0 && info.Height > 0) w = (int)(o.VideoHeight * (double)info.Width / info.Height);
        if (e?.GifWidth > 0) w = e.GifWidth;
        if (info.Width > 0 && w > info.Width) w = info.Width;
        var l = new List<string>(pre) { $"fps={fps}", $"scale={w}:-2:flags=lanczos" };
        string chain = "[0:v]" + string.Join(",", l);
        return t.Id == "gif"
            ? chain + ",split[a][b];[a]palettegen=stats_mode=diff:max_colors=" + (e?.GifColors is int c && c is >= 2 and <= 256 ? c : o.Quality == 0 ? 128 : 256) +
              "[p];[b][p]paletteuse=dither=" + (e?.GifDither == false ? "none" : "sierra2_4a") + ":diff_mode=rectangle"
            : chain;
    }

    // ---------------- merging ----------------
    /// <summary>Joins videos (or audio) end to end; sizes are matched to the first video.</summary>
    public static void Merge(List<Item> items, Target t, string outPath, Action<double> progress, CancellationToken ct) => OrProcessor(() => MergeOnce(items, t, outPath, progress, ct));
    static void MergeOnce(List<Item> items, Target t, string outPath, Action<double> progress, CancellationToken ct)
    {
        var infos = items.Select(i => i.Info ?? Ff.Info(i.Path) ?? new MediaInfo()).ToList();
        var o = items[0].Opt;
        bool audioOnly = t.Group == Group.Audio;
        bool noAudio = t.Id == "gif";
        var sb = new StringBuilder();
        var inputs = new StringBuilder();
        double total = 0;
        int n = items.Count, idx = 0;
        var first = infos.FirstOrDefault(i => i.HasVideo) ?? new MediaInfo { Width = 1280, Height = 720 };
        int W = first.Width / 2 * 2, H = first.Height / 2 * 2;
        if (o.VideoHeight > 0 && Math.Min(W, H) > o.VideoHeight)
        {
            double k = (double)o.VideoHeight / Math.Min(W, H);
            W = (int)(W * k) / 2 * 2; H = (int)(H * k) / 2 * 2;
        }
        int fps = o.Fps > 0 ? o.Fps : (int)Math.Round(first.Fps is > 1 and < 121 ? first.Fps : 30);
        var segs = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            var info = infos[i];
            double d = info.Duration > 0 ? info.Duration : 1;
            total += d;
            Playlist.Check(items[i].Path);
            inputs.Append(" " + Ff.In(items[i].Path));
            int vi = idx++;
            if (!audioOnly)
            {
                if (!info.HasVideo) throw new UserError(Loc.F("err.mergeNoVideo", items[i].Name));
                sb.Append($"[{vi}:v:0]scale={W}:{H}:force_original_aspect_ratio=decrease:flags=lanczos,pad={W}:{H}:(ow-iw)/2:(oh-ih)/2:color=black,setsar=1,fps={fps},format=yuv420p[v{i}];");
            }
            if (noAudio) { segs.Append($"[v{i}]"); continue; }
            if (info.HasAudio)
                sb.Append($"[{vi}:a:0]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo[a{i}];");
            else
            {
                if (audioOnly) throw new UserError(Loc.F("err.mergeNoAudio", items[i].Name));
                inputs.Append($" -f lavfi -t {F(d)} -i anullsrc=r=48000:cl=stereo");
                sb.Append($"[{idx++}:a]aformat=sample_fmts=fltp:channel_layouts=stereo[a{i}];");
            }
            segs.Append(audioOnly ? $"[a{i}]" : $"[v{i}][a{i}]");
        }
        sb.Append(segs).Append($"concat=n={n}:v={(audioOnly ? 0 : 1)}:a={(noAudio ? 0 : 1)}");
        sb.Append(audioOnly ? "[ao]" : noAudio ? "[vo]" : "[vo][ao]");

        string args;
        if (audioOnly)
        {
            var af = AudioFilters(o);
            if (af.Length > 0) sb.Append($";[ao]{af}[ao2]");
            string amap = af.Length > 0 ? "[ao2]" : "[ao]";
            string codec = t.Id switch
            {
                "mp3" => $"-c:a libmp3lame -b:a {Mp3Kbps[o.Quality]}k",
                "m4a" => $"-c:a aac -b:a {AacKbps[o.Quality]}k",
                "wav" => "-c:a pcm_s16le", "flac" => "-c:a flac",
                "ogg" => $"-c:a libvorbis -q:a {new[] { 3, 5, 6, 8 }[o.Quality]}",
                "opus" => $"-c:a libopus -b:a {new[] { 48, 96, 128, 192 }[o.Quality]}k",
                _ => throw new UserError(Loc.T("err.mergeUnsupported"))
            };
            args = $"{inputs} -filter_complex \"{sb}\" -map \"{amap}\" {codec} {Q(outPath)}";
        }
        else if (t.Id == "gif")
        {
            int gfps = new[] { 10, 12, 15, 20 }[o.Quality], gw = Math.Min(W, new[] { 320, 400, 480, 640 }[o.Quality]);
            sb.Append($";[vo]fps={gfps},scale={gw}:-2:flags=lanczos,split[x][y];[x]palettegen=stats_mode=diff[p];[y][p]paletteuse=dither=sierra2_4a");
            args = $"{inputs} -filter_complex \"{sb}\" -loop 0 {Q(outPath)}";
        }
        else
        {
            string vcodec = t.Id switch
            {
                "mp4-hevc" => Hevc(o, 0) + " -tag:v hvc1",
                "webm" => Ff.NvencAv1 && Program.S.UseGpu ? $"-c:v av1_nvenc -preset p5 -rc vbr -cq {new[] { 40, 35, 31, 27 }[o.Quality]} -b:v 0" : $"-c:v libvpx-vp9 -row-mt 1 -cpu-used 4 -crf {new[] { 38, 33, 30, 26 }[o.Quality]} -b:v 0",
                _ => H264(o, false)
            };
            string acodec = t.Id == "webm" ? "-c:a libopus -b:a 128k" : $"-c:a aac -b:a {AacKbps[o.Quality]}k";
            string mux = t.Ext is "mp4" or "mov" ? "-movflags +faststart" : "";
            args = $"{inputs} -filter_complex \"{sb}\" -map \"[vo]\" -map \"[ao]\" {vcodec} {acodec} {mux} {Q(outPath)}";
        }
        Ff.Run(args, total, progress, ct);
    }

    /// <summary>Slideshow video or animated GIF/WEBP from images (images must already be converted to PNG).</summary>
    public static void Slideshow(List<string> pngs, Options o, Target t, string outPath, int W, int H, Action<double> progress, CancellationToken ct) =>
        OrProcessor(() => SlideshowOnce(pngs, o, t, outPath, W, H, progress, ct));
    static void SlideshowOnce(List<string> pngs, Options o, Target t, string outPath, int W, int H, Action<double> progress, CancellationToken ct)
    {
        bool video = t.Id == "slideshow";
        double dur = video ? Math.Max(0.5, o.SlideSec) : Math.Max(0.1, o.SlideSec > 0 ? Math.Min(o.SlideSec, 2) : 1);
        double fade = video && pngs.Count > 1 ? Math.Min(0.6, dur / 3) : 0;
        int fps = video ? 30 : 10;
        var inputs = new StringBuilder();
        var sb = new StringBuilder();
        for (int i = 0; i < pngs.Count; i++)
        {
            inputs.Append($" -loop 1 -framerate {fps} -t {F(dur + fade)} -i {Q(pngs[i])}");
            string bg = t.Id == "gif-still" || t.Id == "webp-anim" ? "black@0" : "black";
            sb.Append($"[{i}:v]scale={W}:{H}:force_original_aspect_ratio=decrease:flags=lanczos,pad={W}:{H}:(ow-iw)/2:(oh-ih)/2:color={bg},setsar=1,format={(video ? "yuv420p" : "rgba")}[s{i}];");
        }
        string last = "[s0]";
        if (fade > 0)
        {
            double off = 0;
            for (int i = 1; i < pngs.Count; i++)
            {
                off += dur;
                sb.Append($"{last}[s{i}]xfade=transition=fade:duration={F(fade)}:offset={F(off)}[x{i}];");
                last = $"[x{i}]";
            }
        }
        else
        {
            for (int i = 0; i < pngs.Count; i++) sb.Append($"[s{i}]");
            sb.Append($"concat=n={pngs.Count}:v=1:a=0[x];");
            last = "[x]";
        }
        double total = video ? dur * pngs.Count + fade : dur * pngs.Count;
        string args;
        if (video)
            args = $"{inputs} -filter_complex \"{sb.ToString().TrimEnd(';')}\" -map \"{last}\" {H264(o, false)} -r {fps} -t {F(total)} -movflags +faststart {Q(outPath)}";
        else if (t.Id == "webp-anim")
            args = $"{inputs} -filter_complex \"{sb.ToString().TrimEnd(';')}\" -map \"{last}\" -c:v libwebp_anim -loop 0 -q:v {new[] { 50, 65, 78, 90 }[o.Quality]} {Q(outPath)}";
        else
            args = $"{inputs} -filter_complex \"{sb}{last}split[a][b];[a]palettegen=reserve_transparent=1[p];[b][p]paletteuse=dither=sierra2_4a\" -loop 0 {Q(outPath)}";
        Ff.Run(args, total, progress, ct);
    }
}
