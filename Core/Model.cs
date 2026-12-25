using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
#if MAC
using Brush = Avalonia.Media.IBrush;
using ImageSource = Avalonia.Media.IImage;
#else
using System.Windows.Media;
#endif

namespace Alchemy;

/// <summary>Conversion options of a file (each file has its own copy; the panel writes to all selected ones).</summary>
public sealed class Options
{
    public int Quality { get; set; } = 2;           // 0 small file · 1 balanced · 2 high · 3 best
    public int VideoHeight { get; set; }            // 0 = original, else 2160/1440/1080/720/480/360
    public int Fps { get; set; }                    // 0 = original
    public double SizeLimitMb { get; set; }         // 0 = off; target file size
    public double TrimStart { get; set; }           // sec
    public double TrimEnd { get; set; }             // sec; 0 = until the end
    public double Speed { get; set; } = 1;
    public int Rotate { get; set; }                 // 0/90/180/270 clockwise
    public bool FlipH { get; set; }
    public bool Mute { get; set; }
    public bool Normalize { get; set; }             // equalize loudness (EBU R128)
    public bool Mono { get; set; }
    public bool FastCopy { get; set; } = true;      // without re-encoding when possible (lossless, instant)
    public double FrameFps { get; set; } = 1;       // frames: frames per second (0 = all)
    public double SlideSec { get; set; } = 3;       // slideshow: seconds per image

    public string ImageSize { get; set; } = "";     // "" original, "50%", "1920" (long edge)
    public bool Grayscale { get; set; }
    public bool PdfA4 { get; set; }                 // image→PDF: A4 page (otherwise image size)
    public int Dpi { get; set; } = 150;             // PDF→image

    public Options Clone() => (Options)MemberwiseClone();

    /// <summary>Is there an edit that requires re-encoding (trim/speed/rotate etc.)?</summary>
    [JsonIgnore] public bool HasVideoEdits => VideoHeight > 0 || Fps > 0 || Speed != 1 || Rotate != 0 || FlipH || SizeLimitMb > 0;
    [JsonIgnore] public bool HasAudioEdits => Speed != 1 || Normalize || Mono || Mute;
    [JsonIgnore] public bool HasTrim => TrimStart > 0 || TrimEnd > 0;
}

/// <summary>
/// Per-file edits made in the edit window (never remembered for the next files).
/// Trimming lives in <see cref="Options.TrimStart"/>/<see cref="Options.TrimEnd"/> so the panel and the editor share it.
/// </summary>
public sealed class Edit
{
    public double VolumeDb;            // 0 = unchanged; e.g. +6 or -10
    public bool Mute;                  // remove the audio track (video outputs)
    public bool Normalize;             // loudnorm (EBU R128)
    public double FadeIn, FadeOut;     // seconds of audio fade at the start / end (0 = off)
    public int GifColors;              // 0 = automatic, else 256/128/64/32
    public int GifFps;                 // 0 = automatic
    public int GifWidth;               // 0 = automatic (px)
    public bool GifDither = true;

    public Edit Clone() => (Edit)MemberwiseClone();
    public bool HasAudio => VolumeDb != 0 || Normalize || FadeIn > 0 || FadeOut > 0;
    public bool HasGif => GifColors > 0 || GifFps > 0 || GifWidth > 0 || !GifDither;
    public bool IsEmpty => !HasAudio && !Mute && !HasGif;

    /// <summary>dB → volume percent (100 = unchanged).</summary>
    public static double DbToPct(double db) => Math.Pow(10, db / 20) * 100;
    public static double PctToDb(double pct) => pct <= 0 ? -60 : 20 * Math.Log10(pct / 100);
}

public sealed class MediaInfo
{
    public double Duration;
    public int Width, Height;          // displayed size (rotation metadata applied)
    public bool HasVideo, HasAudio, HasCover;
    public string VCodec, ACodec;
    public double Fps;
    public int Frames;
    public int SampleRate;
    public long Bitrate;
}

public enum State { Waiting, Running, Done, Error, Cancelled, Skipped }

/// <summary>A single file in the queue.</summary>
public sealed class Item : INotifyPropertyChanged
{
    public string Path { get; init; }
    public string Name => System.IO.Path.GetFileName(Path);
    public string Ext => System.IO.Path.GetExtension(Path).TrimStart('.').ToLowerInvariant();
    public string SourceTitle => Ext.ToUpperInvariant();
    public string Base => System.IO.Path.GetFileNameWithoutExtension(Path);
    Kind _kind; public Kind Kind { get => _kind; set { _kind = value; On(); On(nameof(CanEdit)); On(nameof(KindGlyph)); On(nameof(KindBrush)); On(nameof(KindTint)); On(nameof(Details)); } }
    public string KindGlyph => Look.Of(_kind, Ext).glyph;
    public Brush KindBrush => Look.Of(_kind, Ext).color;
    public Brush KindTint => Look.Tint(Look.Of(_kind, Ext).color, 0x26);
    public string TargetGlyph => Look.Of(_target).glyph;
    public Brush TargetBrush => Look.Of(_target).color;
    public Brush TargetTint => Look.Tint(Look.Of(_target).color);
    public long Size { get; init; }
    public Options Opt { get; set; } = new();
    Edit _edit = new(); public Edit Edit { get => _edit; set { _edit = value ?? new(); EditChanged(); } }
    /// <summary>Video, audio and animations have an edit window.</summary>
    public bool CanEdit => _kind is Kind.Video or Kind.Audio or Kind.Anim;
    public bool IsEdited => Opt.HasTrim || !_edit.IsEmpty;
    /// <summary>Compact parts of the edit, e.g. ["0:03–0:12", "+6 dB", "64 colors"].</summary>
    List<string> EditParts(bool full)
    {
        var l = new List<string>();
        if (Opt.HasTrim) l.Add((full ? Loc.T("edit.sum.trim") + " " : "") + Fmt.Time(Opt.TrimStart) + "–" + (Opt.TrimEnd > 0 ? Fmt.Time(Opt.TrimEnd) : Info?.Duration > 0 ? Fmt.Time(Info.Duration) : "…"));
        if (_edit.Mute) l.Add(Loc.T("edit.sum.mute"));
        else if (_edit.VolumeDb != 0) l.Add((full ? Loc.T("edit.sum.volume") + " " : "") + (_edit.VolumeDb > 0 ? "+" : "−") + Math.Abs(_edit.VolumeDb).ToString("0.#", Loc.Culture) + " dB");
        if (_edit.Normalize) l.Add(Loc.T("edit.sum.normalize"));
        if (_edit.FadeIn > 0 || _edit.FadeOut > 0) l.Add(Loc.T("edit.sum.fade"));
        if (_edit.GifColors > 0) l.Add(Loc.F("edit.colors", _edit.GifColors));
        if (_edit.GifFps > 0) l.Add(_edit.GifFps + " fps");
        if (_edit.GifWidth > 0) l.Add(_edit.GifWidth + " px");
        if (!_edit.GifDither) l.Add(Loc.T("edit.sum.noDither"));
        return l;
    }
    /// <summary>Shown on the row: "0:03–0:12 · +6 dB · 64 colors".</summary>
    public string EditShort => IsEdited ? string.Join(" · ", EditParts(false)) : null;
    /// <summary>Tooltip: every edit with labels.</summary>
    public string EditSummary => IsEdited ? Loc.T("edit.edited") + ": " + string.Join(" · ", EditParts(true)) : null;
    /// <summary>Call after Opt trim or Edit changed (refreshes the "edited" badge).</summary>
    public void EditChanged() { On(nameof(Edit)); On(nameof(IsEdited)); On(nameof(EditSummary)); On(nameof(EditShort)); }

    MediaInfo _info; public MediaInfo Info { get => _info; set { _info = value; On(); On(nameof(Details)); } }
    Target _target; public Target Target { get => _target; set { _target = value; On(); On(nameof(TargetTitle)); On(nameof(TargetGlyph)); On(nameof(TargetBrush)); On(nameof(TargetTint)); } }
    public string TargetTitle => _target?.Title ?? "—";
    State _state; public State State { get => _state; set { _state = value; On(); On(nameof(StateText)); On(nameof(IsRunning)); On(nameof(IsDone)); On(nameof(IsError)); } }
    double _progress; public double Progress { get => _progress; set { if (Math.Abs(_progress - value) < 0.002 && value is > 0 and < 1) return; _progress = value; On(); On(nameof(StateText)); } }
    string _message; public string Message { get => _message; set { _message = value; On(); On(nameof(StateText)); } }
    long _outSize; public long OutSize { get => _outSize; set { _outSize = value; On(); On(nameof(Result)); } }
    ImageSource _thumb; public ImageSource Thumb { get => _thumb; set { _thumb = value; On(); } }
    bool _thumbIsIcon; public bool ThumbIsIcon { get => _thumbIsIcon; set { _thumbIsIcon = value; On(); } }
    public List<string> Outputs { get; } = new();
    public string OutputFolder;        // for folder outputs
    public DateTime Started;

    public bool IsRunning => _state == State.Running;
    public bool IsDone => _state == State.Done;
    public bool IsError => _state is State.Error or State.Cancelled;

    public string Details
    {
        get
        {
            var parts = new List<string> { Formats.KindName(Kind) + " · " + Ext.ToUpperInvariant(), Fmt.Bytes(Size) };
            if (_info != null)
            {
                if (_info.HasVideo && _info.Width > 0 && Kind != Kind.Audio) parts.Add($"{_info.Width}×{_info.Height}");
                if (_info.Duration > 0.05 && Kind is Kind.Video or Kind.Audio or Kind.Anim) parts.Add(Fmt.Time(_info.Duration));
                if (Kind == Kind.Video && _info.VCodec != null) parts.Add(Fmt.Codec(_info.VCodec));
                if (Kind == Kind.Audio && _info.ACodec != null) parts.Add(Fmt.Codec(_info.ACodec));
            }
            return string.Join("  ·  ", parts);
        }
    }

    public string StateText => _state switch
    {
        State.Waiting => Loc.T("state.ready"),
        State.Running => _progress > 0 ? Fmt.Pct(_progress) + (_message != null ? "  " + _message : "") : _message ?? Loc.T("state.starting"),
        State.Done => Loc.T("state.done"),
        State.Error => _message ?? Loc.T("state.error"),
        State.Cancelled => Loc.T("state.cancelled"),
        State.Skipped => _message ?? Loc.T("state.skipped"),
        _ => ""
    };

    public string Result
    {
        get
        {
            if (_outSize <= 0) return "";
            var s = Fmt.Bytes(_outSize);
            if (Size > 0 && OutputFolder == null && !Playlist.Is(Path))   // the size of a list says nothing when its parts are on the internet
            {
                double r = (double)_outSize / Size - 1;
                if (Math.Abs(r) >= 0.01) s += "  " + (r < 0 ? "−" : "+") + Fmt.Pct(Math.Abs(r));
            }
            return s;
        }
    }

    public void Reset()
    {
        Outputs.Clear(); OutputFolder = null; OutSize = 0; Progress = 0; Message = null; State = State.Waiting;
    }

    public event PropertyChangedEventHandler PropertyChanged;
    void On([CallerMemberName] string n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

/// <summary>Persistent settings: %APPDATA%\Creaps\Alchemy\settings.json</summary>
public sealed class Settings
{
    public string Language { get; set; } = "";      // "" = follow Windows language · "en" · "tr"
    public int OutputMode { get; set; }             // 0 next to the source · 1 "Alchemy" subfolder · 2 chosen folder
    public string CustomDir { get; set; } = "";
    public bool OpenWhenDone { get; set; }
    public bool Sound { get; set; } = true;
    public bool Notifications { get; set; } = true;
    public bool? ContextMenu { get; set; }             // null = never chosen (on after install), else the user's choice
    public bool AutoUpdateCheck { get; set; } = true;  // check GitHub for a new version once a day
    public DateTime LastUpdateCheckUtc { get; set; }
    public string SkippedVersion { get; set; } = "";    // corner notification when a conversion finishes in the background
    public bool UseGpu { get; set; } = true;
    public bool KeepDates { get; set; } = true;
    public bool Overwrite { get; set; }
    public int Parallel { get; set; }               // 0 = automatic
    public bool Merge { get; set; }
    public Options Last { get; set; } = new();
    public Dictionary<string, string> LastTarget { get; set; } = new();   // kind → last chosen target
    public double W { get; set; } = 1280;
    public double H { get; set; } = 800;
    public bool Maximized { get; set; }

    static string Dir => AppPaths.Data;
    static string File => System.IO.Path.Combine(Dir, "settings.json");
    static string OldFile => System.IO.Path.Combine(Dir, "ayarlar.json");   // legacy file name, copied from the old Simya app
    public static bool NoSave;   // in test mode

    public static Settings Load()
    {
        try
        {
            var f = System.IO.File.Exists(File) ? File : System.IO.File.Exists(OldFile) ? OldFile : null;
            if (f != null) return JsonSerializer.Deserialize<Settings>(System.IO.File.ReadAllText(f)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save()
    {
        if (NoSave) return;
        try
        {
            Directory.CreateDirectory(Dir);
            System.IO.File.WriteAllText(File, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

public static class Fmt
{
    /// <summary>Percent: TR "%42", EN "42%".</summary>
    public static string Pct(double v) => Loc.F("fmt.pct", Math.Round(v * 100));

    public static string Bytes(long b) => b switch
    {
        < 1024 => b + " B",
        < 1024 * 1024 => (b / 1024.0).ToString("0.#", Loc.Culture) + " KB",
        < 1024L * 1024 * 1024 => (b / 1048576.0).ToString(b < 100L * 1048576 ? "0.0" : "0", Loc.Culture) + " MB",
        _ => (b / 1073741824.0).ToString("0.00", Loc.Culture) + " GB"
    };

    public static string Time(double s)
    {
        if (s < 0) s = 0;
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";
    }

    /// <summary>"1:23", "1:02:03", "83", "83.5" → seconds. Empty → 0. Invalid → -1.</summary>
    public static double ParseTime(string s)
    {
        s = (s ?? "").Trim().Replace(',', '.');
        if (s == "") return 0;
        double total = 0;
        foreach (var p in s.Split(':'))
        {
            if (!double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) || v < 0) return -1;
            total = total * 60 + v;
        }
        return total;
    }

    public static string TimeField(double s)
    {
        if (s <= 0) return "";
        var whole = Time(Math.Floor(s));
        double frac = s - Math.Floor(s);
        return frac > 0.05 ? whole + (frac).ToString(".0", System.Globalization.CultureInfo.InvariantCulture) : whole;
    }

    public static string Codec(string c) => c switch
    {
        "h264" => "H.264", "hevc" => "H.265", "av1" => "AV1", "vp9" => "VP9", "vp8" => "VP8", "mpeg4" => "MPEG-4",
        "aac" => "AAC", "mp3" => "MP3", "opus" => "Opus", "vorbis" => "Vorbis", "flac" => "FLAC",
        "prores" => "ProRes", "mjpeg" => "MJPEG", "wmv2" => "WMV", "wmav2" => "WMA",
        _ when c.StartsWith("pcm") => "PCM",
        _ => c.ToUpperInvariant()
    };
}

/// <summary>Error shown to the user as-is.</summary>
public sealed class UserError(string message) : Exception(message);
