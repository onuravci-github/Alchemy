using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace Alchemy;

/// <summary>
/// Simple per-file editor: trim start/end (two-handle bar + time fields + preview), volume, mute, normalize, fades, GIF palette settings.
/// Works on copies; "Apply" writes them to the item (Opt.TrimStart/TrimEnd + Item.Edit).
/// </summary>
public sealed class EditView : DockPanel
{
    readonly Item _it;
    readonly double _dur;
    readonly bool _video, _audio;
    double _start, _end;               // _end = 0 → to the end
    readonly Edit _e;

    readonly Player _player;
    readonly Image _picture = new() { Stretch = Stretch.Uniform };
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(60) }, _frameDelay = new() { Interval = TimeSpan.FromMilliseconds(160) }, _soundDelay = new() { Interval = TimeSpan.FromMilliseconds(300) };
    double _at;                        // the second shown in the preview
    int _grab;
    Button _play;
    TextBlock _posText, _lenText;
    RangeBar _bar;
    TextBox _startBox, _endBox;
    readonly StackPanel _body = new() { Margin = new Thickness(0, 0, 14, 0) };

    /// <summary>True: the edits were applied (or reset).</summary>
    public event Action<bool> Closed;

    public EditView(Item it, double maxBody)
    {
        _it = it;
        var info = it.Info ?? new MediaInfo();
        _dur = info.Duration;
        _video = info.HasVideo && it.Kind != Kind.Audio;
        _audio = info.HasAudio;
        _at = _start = it.Opt.TrimStart; _end = it.Opt.TrimEnd;
        _e = (it.Edit ?? new Edit()).Clone();
        _player = new Player(it.Path, info, _video, _audio)
        {
            FrameReady = () => { _picture.Source = _player.Picture; _picture.InvalidateVisual(); },
            Ended = () => { ShowPosition(_player.Position); Playing(false); },
            AudioFilter = PreviewSound,
        };

        var titles = Ui.Col(2, Ui.Text(Loc.T("edit.title"), 16, bold: true), Ui.Text(it.Name, 12, "Sub"));
        foreach (var t in titles.Children) t.HorizontalAlignment = HorizontalAlignment.Left;
        var close = Ui.Button("\uE8BB", null, () => Closed?.Invoke(false), "icon", Loc.T("edit.cancel"), 12); close.Width = 32; close.Height = 30;
        var head = Ui.Grid("*,Auto", "Auto", (titles, 0, 0), (close, 1, 0)); head.Margin = new Thickness(0, 0, 0, 12);
        var foot = Footer();
        SetDock(head, Dock.Top); SetDock(foot, Dock.Bottom);
        Children.Add(head); Children.Add(foot);
        Children.Add(new ScrollViewer { Content = _body, MaxHeight = maxBody });
        Build();

        _tick.Tick += (_, _) => ShowPosition(_player.Position);
        _frameDelay.Tick += (_, _) => { _frameDelay.Stop(); GrabFrame(_at); };
        // the sound file is made with the edit in it: changing the volume while playing starts again from the same place
        _soundDelay.Tick += (_, _) => { _soundDelay.Stop(); if (_player.Playing) _player.Play(_player.Position, EndOrDur); };
    }

    double EndOrDur => _end > 0 ? _end : _dur;
    public bool IsPlaying => _player.Playing;
    public bool HasPicture => _picture.Source != null;

    public void Stop() { _tick.Stop(); _frameDelay.Stop(); _soundDelay.Stop(); _player.Stop(); }

    // ---------------- layout ----------------
    void Build()
    {
        if (_dur > 0.05)
        {
            Section(Loc.T("edit.trim"));
            if (_video) _body.Children.Add(Preview());
            if (_video || _audio) _body.Children.Add(Transport());
            _bar = new RangeBar(_dur, _start, EndOrDur) { Margin = new Thickness(0, 4, 0, 6) };
            _bar.Changed += (handle, s, e) =>
            {
                _start = s < 0.01 ? 0 : s;
                _end = e > _dur - 0.01 ? 0 : e;
                ShowTimes();
                Seek(handle == 1 ? EndOrDur : _start);
            };
            _body.Children.Add(_bar);
            _body.Children.Add(TimeFields());
        }
        else _body.Children.Add(Note(Loc.T("edit.noDuration")));

        if (_audio)
        {
            Section(Loc.T("edit.audio"));
            if (_video) _body.Children.Add(Ui.Switch(Loc.T("edit.mute"), _e.Mute, v => { _e.Mute = v; SoundChanged(); }));
            _body.Children.Add(VolumeRow());
            _body.Children.Add(Ui.Switch(Loc.T("opt.normalize"), _e.Normalize, v => _e.Normalize = v, Loc.T("opt.normalize.tip")));
            Combo(Loc.T("edit.fadeIn"), Choices.Fades, _e.FadeIn, v => { _e.FadeIn = (double)v; SoundChanged(); }, Loc.T("edit.fade.tip"));
            Combo(Loc.T("edit.fadeOut"), Choices.Fades, _e.FadeOut, v => { _e.FadeOut = (double)v; SoundChanged(); }, Loc.T("edit.fade.tip"));
        }
        if (_video)
        {
            Section(Loc.T("edit.gif"));
            _body.Children.Add(Note(Loc.T("edit.gif.note")));
            Combo(Loc.T("edit.gifColors"), Choices.GifColors, _e.GifColors, v => _e.GifColors = (int)v, Loc.T("edit.gifColors.tip"));
            Combo(Loc.T("opt.fps"), Choices.GifFps, _e.GifFps, v => _e.GifFps = (int)v);
            Combo(Loc.T("edit.gifWidth"), Choices.GifWidths, _e.GifWidth, v => _e.GifWidth = (int)v);
            _body.Children.Add(Ui.Switch(Loc.T("edit.dither"), _e.GifDither, v => _e.GifDither = v, Loc.T("edit.dither.tip")));
        }
        ShowTimes();
    }

    void Section(string text) => _body.Children.Add(Ui.Heading(text, new Thickness(1, _body.Children.Count == 0 ? 0 : 14, 0, 8)));
    static TextBlock Note(string text) => Ui.Text(text, 12, "Sub", margin: new Thickness(0, 0, 0, 8), wrap: true);
    void Combo(string label, (string, object)[] items, object value, Action<object> set, string tip = null) => _body.Children.Add(Ui.Labeled(label, Ui.Combo(items, value, set), 150, tip));

    Control Footer()
    {
        var reset = Ui.Button(null, Loc.T("edit.reset"), () =>
        {
            _it.Opt.TrimStart = 0; _it.Opt.TrimEnd = 0;
            _it.Edit = new Edit();
            Closed?.Invoke(true);
        }, tip: Loc.T("edit.reset.tip"));
        var cancel = Ui.Button(null, Loc.T("edit.cancel"), () => Closed?.Invoke(false)); cancel.MinWidth = 90;
        var ok = Ui.Button(null, Loc.T("edit.apply"), Apply, "big"); ok.Height = 36; ok.MinWidth = 120;
        var g = Ui.Grid("Auto,*,Auto", "Auto", (reset, 0, 0), (Ui.Row(8, cancel, ok), 2, 0)); g.Margin = new Thickness(0, 16, 0, 0);
        return g;
    }

    public void Apply()
    {
        // commit a field that is still being typed in
        if (_startBox != null && !CommitField(_startBox, true)) return;
        if (_endBox != null && !CommitField(_endBox, false)) return;
        _it.Opt.TrimStart = _start; _it.Opt.TrimEnd = _end;
        _it.Edit = _e;
        Closed?.Invoke(true);
    }

    // ---------------- volume ----------------
    Control VolumeRow()
    {
        // −30 … +20 dB in 0.5 dB steps
        var bar = new RangeBar(50, 0, _e.VolumeDb + 30, single: true) { Step = 0.5, Center = 30 };
        var lbl = Ui.Text(Choices.Volume(_e.VolumeDb), 12.5); lbl.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Changed += (_, _, v) => { _e.VolumeDb = Math.Round(v - 30, 1); lbl.Text = Choices.Volume(_e.VolumeDb); SoundChanged(); };
        bar.DoubleTapped += (_, _) => { _e.VolumeDb = 0; bar.Set(0, 30); lbl.Text = Choices.Volume(0); SoundChanged(); };
        return Ui.Labeled(Loc.T("edit.volume"), Ui.Grid("*,128", "Auto", (bar, 0, 0), (lbl, 1, 0)), 150, Loc.T("edit.volume.tip"));
    }

    void SoundChanged() { _soundDelay.Stop(); if (_player.Playing) _soundDelay.Start(); }

    /// <summary>Volume, mute and fades for the part that is about to be played (evening out the volume is only done in the result: it needs the whole file).</summary>
    string PreviewSound(double from, double until)
    {
        if (_e.Mute) return "volume=0";
        var l = new List<string>();
        if (_e.VolumeDb != 0) l.Add($"volume={Ff.F(_e.VolumeDb)}dB");
        if (_e.FadeIn > 0 && Math.Abs(from - _start) < 0.05) l.Add($"afade=t=in:st=0:d={Ff.F(_e.FadeIn)}");
        double fadeAt = EndOrDur - _e.FadeOut - from;
        if (_e.FadeOut > 0 && fadeAt >= 0 && until > EndOrDur - _e.FadeOut) l.Add($"afade=t=out:st={Ff.F(fadeAt)}:d={Ff.F(_e.FadeOut)}");
        return string.Join(",", l);
    }

    // ---------------- trim ----------------
    Control TimeFields()
    {
        TextBox Field(bool start)
        {
            var tb = new TextBox { Width = 110 }; tb.Classes.Add("field");
            tb.LostFocus += (_, _) => CommitField(tb, start);
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitField(tb, start); e.Handled = true; } };
            return Ui.Tip(tb, Loc.T(start ? "opt.trimStart.tip" : "opt.trimEnd.tip"));
        }
        _startBox = Field(true); _endBox = Field(false);
        _lenText = Ui.Text("", 12.5, "Sub"); _lenText.HorizontalAlignment = HorizontalAlignment.Right;
        var end = Ui.Text(Loc.T("edit.end"), 13, "Sub", margin: new Thickness(8, 0, 0, 0));
        var g = Ui.Grid("Auto,*", "Auto", (Ui.Row(8, Ui.Text(Loc.T("edit.start"), 13, "Sub"), _startBox, end, _endBox), 0, 0), (_lenText, 1, 0)); g.Margin = new Thickness(0, 4);
        return g;
    }

    bool CommitField(TextBox tb, bool start)
    {
        var v = Fmt.ParseTime(tb.Text);
        bool bad = v < 0 || _dur > 0 && v > _dur + 0.05 || start && v > 0 && v >= EndOrDur - 0.05 || !start && v > 0 && v <= _start + 0.05;
        tb.Classes.Set("bad", bad);
        if (bad) return false;
        // the field shows tenths: text that still says the same must not round the value the bar set
        if (tb.Text == Shown(start)) return true;
        if (start) _start = v; else _end = v >= _dur - 0.01 ? 0 : v;
        _bar?.Set(_start, EndOrDur);
        ShowTimes(); Seek(start ? _start : EndOrDur);
        return true;
    }

    string Shown(bool start) => Fmt.TimeField(start ? _start : EndOrDur) is { Length: > 0 } s ? s : "0:00";

    void ShowTimes()
    {
        if (_startBox == null) return;
        if (!_startBox.IsFocused) { _startBox.Text = Shown(true); _startBox.Classes.Set("bad", false); }
        if (!_endBox.IsFocused) { _endBox.Text = Shown(false); _endBox.Classes.Set("bad", false); }
        _lenText.Text = Loc.F("edit.length", Fmt.Time(Math.Max(0, EndOrDur - _start)), Fmt.Time(_dur));
    }

    // ---------------- preview ----------------
    Control Preview()
    {
        double w = 582, h = 300;
        if (_it.Info is { Width: > 0, Height: > 0 } i) h = Math.Clamp(w * i.Height / i.Width, 160, 320);
        var box = new Border { Height = h, CornerRadius = new CornerRadius(10), Background = Brushes.Black, ClipToBounds = true, Margin = new Thickness(0, 0, 0, 8), Child = _picture };
        box.PointerReleased += (_, e) => { if (e.InitialPressMouseButton == MouseButton.Left) TogglePlay(); };
        GrabFrame(_at);
        return box;
    }

    Control Transport()
    {
        _play = Ui.Button("\uE768", null, TogglePlay, "icon", Loc.T("edit.play.tip"), 15); _play.Classes.Add("card"); _play.Width = 34; _play.Height = 30;
        _posText = Ui.Text(Fmt.Time(_at), 12.5, "Sub");
        return Ui.Row(10, _play, _posText);
    }

    void Playing(bool on)
    {
        if (_play != null) ((GlyphIcon)_play.Content).Glyph = on ? "\uE769" : "\uE768";
        if (on) _tick.Start(); else _tick.Stop();
    }

    public void TogglePlay()
    {
        if (_play == null || !Ff.Available) return;
        if (_player.Playing) { _player.Stop(); ShowPosition(_player.Position); Playing(false); return; }
        if (_at < _start - 0.05 || _at >= EndOrDur - 0.1) _at = _start;
        _frameDelay.Stop(); _grab++;
        _player.Play(_at, EndOrDur);
        Playing(true);
    }

    void ShowPosition(double t) { _at = t; if (_posText != null) _posText.Text = Fmt.Time(t); _bar?.SetPlayhead(t); }

    void Seek(double t)
    {
        if (_player.Playing) { _player.Stop(); Playing(false); }
        ShowPosition(t);
        if (_video) { _frameDelay.Stop(); _frameDelay.Start(); }
    }

    /// <summary>The picture at one moment. The very end has no picture, so a little earlier is used.</summary>
    void GrabFrame(double t)
    {
        int mine = ++_grab;
        double at = Math.Clamp(t, 0, Math.Max(0, _dur - 0.12));
        Task.Run(() =>
        {
            var b = Thumbs.Grab(_it.Path, at, 960);
            if (b != null) Dispatcher.UIThread.Post(() => { if (mine == _grab && !_player.Playing) _picture.Source = b; });
        });
    }
}

/// <summary>Bar with one or two draggable handles (trim range, volume). Values are 0…Max.</summary>
public sealed class RangeBar : Control
{
    readonly double _max;
    readonly bool _single;
    double _a, _b, _play = -1;
    int _drag = -1;
    public double Step = 0.1;
    public double Center = -1;   // single mode: the fill starts here (e.g. 0 dB)
    /// <summary>(handle 0/1, start, end) — in single mode end is the value.</summary>
    public event Action<int, double, double> Changed;

    static readonly IBrush Track = Ui.Res("Line"), Fill = Ui.Res("GradH"), Knob = Ui.Hex("#ECEEF5"), Mark = Ui.Res("Dim");
    static readonly IPen Edge = new Pen(Ui.Hex("#7B5CFF"), 2);

    public RangeBar(double max, double a, double b, bool single = false)
    {
        _max = Math.Max(0.001, max); _single = single;
        Set(a, !single && b <= 0 ? _max : b);
        Height = 30; Cursor = new Cursor(StandardCursorType.SizeWestEast);
    }

    double W => Math.Max(1, Bounds.Width - 14);
    double ToX(double v) => 7 + v / _max * W;
    double ToVal(double x) => Math.Clamp((x - 7) / W * _max, 0, _max);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        // the nearest handle comes to the pointer; if both are in the same place, the side decides
        double v = ToVal(e.GetPosition(this).X), da = Math.Abs(v - _a), db = Math.Abs(v - _b);
        _drag = _single || db < da || db == da && v > _a ? 1 : 0;
        e.Pointer.Capture(this); e.Handled = true;
        // grabbing a handle must not move it
        if (Math.Abs(e.GetPosition(this).X - ToX(_drag == 0 ? _a : _b)) > 7) Move(_drag, v);
    }
    protected override void OnPointerMoved(PointerEventArgs e) { if (_drag >= 0) Move(_drag, ToVal(e.GetPosition(this).X)); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { _drag = -1; e.Pointer.Capture(null); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _drag = -1;

    void Move(int which, double v)
    {
        v = Math.Min(_max, Math.Round(v / Step) * Step);
        double gap = Math.Min(Step, _max / 100);
        if (which == 0) _a = Math.Clamp(v, 0, Math.Max(0, _b - gap));
        else _b = Math.Clamp(v, _single ? 0 : Math.Min(_max, _a + gap), _max);
        InvalidateVisual();
        Changed?.Invoke(which, _a, _b);
    }

    /// <summary>From outside; also ends a drag (double-click puts the handle back while the button is still down).</summary>
    public void Set(double a, double b) { _drag = -1; _a = Math.Clamp(a, 0, _max); _b = Math.Clamp(b, 0, _max); InvalidateVisual(); }
    public void SetPlayhead(double t) { _play = t; InvalidateVisual(); }

    public override void Render(DrawingContext dc)
    {
        double mid = Bounds.Height / 2;
        dc.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        dc.DrawRectangle(Track, null, new RoundedRect(new Rect(7, mid - 3, W, 6), 3));
        double from = ToX(_single ? Math.Min(Math.Max(0, Center), _b) : _a), to = ToX(_single ? Math.Max(Math.Max(0, Center), _b) : _b);
        if (_single && Center >= 0) dc.FillRectangle(Mark, new Rect(ToX(Center) - 1, mid - 6, 2, 12));
        if (to > from) dc.DrawRectangle(Fill, null, new RoundedRect(new Rect(from, mid - 3, to - from, 6), 3));
        if (!_single && _play >= 0) dc.FillRectangle(Brushes.White, new Rect(ToX(Math.Min(_play, _max)) - 1, mid - 11, 2, 22));
        void Handle(double v) => dc.DrawRectangle(Knob, Edge, new RoundedRect(new Rect(ToX(v) - 6, mid - 10, 12, 20), 4));
        if (!_single) Handle(_a);
        Handle(_b);
    }
}
