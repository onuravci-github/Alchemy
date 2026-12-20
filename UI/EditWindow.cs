using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Alchemy;

/// <summary>
/// Simple per-file editor: trim start/end (two-handle bar + time fields + preview), volume, mute, normalize, fades,
/// GIF palette settings. Works on copies; "Apply" writes them to the item (Opt.TrimStart/TrimEnd + Item.Edit).
/// </summary>
public sealed class EditWindow : Window
{
    readonly Item _it;
    readonly double _dur;
    readonly bool _video, _audio;
    double _start, _end;               // _end = 0 → to the end
    readonly Edit _e;
    bool _applied;

    // preview
    MediaElement _media;
    Image _frame;
    bool _mediaOk, _playing;
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(60) };
    readonly DispatcherTimer _frameDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
    double _frameAt;
    Button _play;
    TextBlock _posText, _lenText;
    RangeBar _bar;
    TextBox _startBox, _endBox;
    readonly StackPanel _body = new();

    public static bool Open(Window owner, Item it)
    {
        if (it.Info == null) { try { it.Info = Ff.Info(it.Path); } catch { } }
        var w = new EditWindow(it) { Owner = owner };
        w.ShowDialog();
        return w._applied;
    }

#if LOCAL_TESTS
    public static Window ForTest(Window owner, Item it) => new EditWindow(it) { Owner = owner };
#endif

    EditWindow(Item it)
    {
        _it = it;
        var info = it.Info ?? new MediaInfo();
        _dur = info.Duration;
        _video = info.HasVideo && it.Kind != Kind.Audio;
        _audio = info.HasAudio;
        _start = it.Opt.TrimStart;
        _end = it.Opt.TrimEnd;
        _e = (it.Edit ?? new Edit()).Clone();

        Title = Loc.T("edit.title") + " · " + it.Name;
        Icon = Brand.WindowIcon;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        Foreground = Br("Text");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        var card = new Border
        {
            Background = Br("Panel"), CornerRadius = new CornerRadius(16), BorderBrush = (Brush)new BrushConverter().ConvertFromString("#2E3448"),
            BorderThickness = new Thickness(1), Margin = new Thickness(18), Padding = new Thickness(22, 14, 22, 18),
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.55 },
        };
        var root = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Background = Brushes.Transparent };
        head.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        var close = new Button { Style = (Style)Application.Current.FindResource("IconBtn"), Content = "\uE8BB", FontSize = 11, Width = 32, Height = 30, ToolTip = Loc.T("edit.cancel") };
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var ttl = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        ttl.Children.Add(new TextBlock { Text = Loc.T("edit.title"), FontSize = 16, FontWeight = FontWeights.SemiBold });
        ttl.Children.Add(new TextBlock { Text = it.Name, Foreground = Br("Sub"), FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        head.Children.Add(ttl);
        root.Children.Add(head);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = SystemParameters.WorkArea.Height - 200, Content = _body };
        root.Children.Add(scroll);
        root.Children.Add(Footer());
        card.Child = root;
        Content = card;

        Build();

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) Close();
            else if (e.Key == Key.Space && Keyboard.FocusedElement is not TextBox) { TogglePlay(); e.Handled = true; }
        };
        _tick.Tick += (_, _) => OnTick();
        _frameDelay.Tick += (_, _) => { _frameDelay.Stop(); GrabFrame(_frameAt); };
        Closed += (_, _) => { _tick.Stop(); _frameDelay.Stop(); try { _media?.Close(); } catch { } };
    }

    Brush Br(string k) => (Brush)Application.Current.FindResource(k);
    double EndOrDur => _end > 0 ? _end : _dur;

    // ---------------- layout ----------------
    void Build()
    {
        bool timed = _dur > 0.05;
        if (timed)
        {
            Section(Loc.T("edit.trim"));
            if (_video) _body.Children.Add(Preview());
            _body.Children.Add(Transport());
            _bar = new RangeBar(_dur, _start, EndOrDur) { Margin = new Thickness(0, 4, 0, 6) };
            _bar.Changed += (handle, s, e) =>
            {
                _start = s < 0.01 ? 0 : s;
                _end = e > _dur - 0.01 ? 0 : e;
                ShowTimes(handle);
                Seek(handle == 1 ? EndOrDur : _start, play: false);
            };
            _body.Children.Add(_bar);
            _body.Children.Add(TimeFields());
        }
        else
            Note(Loc.T("edit.noDuration"));

        if (_audio)
        {
            Section(Loc.T("edit.audio"));
            if (_video) Switch(Loc.T("edit.mute"), _e.Mute, v => { _e.Mute = v; ApplyPreviewVolume(); });
            _body.Children.Add(VolumeRow());
            Switch(Loc.T("opt.normalize"), _e.Normalize, v => _e.Normalize = v, Loc.T("opt.normalize.tip"));
            var fades = new double[] { 0, 0.5, 1, 2, 3, 5 };
            Combo(Loc.T("edit.fadeIn"), fades.Select(f => (f == 0 ? Loc.T("opt.off") : Loc.F("opt.sec", f), (object)f)).ToArray(), _e.FadeIn, v => _e.FadeIn = (double)v, Loc.T("edit.fade.tip"));
            Combo(Loc.T("edit.fadeOut"), fades.Select(f => (f == 0 ? Loc.T("opt.off") : Loc.F("opt.sec", f), (object)f)).ToArray(), _e.FadeOut, v => _e.FadeOut = (double)v, Loc.T("edit.fade.tip"));
        }

        if (_video)
        {
            Section(Loc.T("edit.gif"));
            Note(Loc.T("edit.gif.note"));
            Combo(Loc.T("edit.gifColors"), new[] { 0, 256, 128, 64, 32 }.Select(c => (c == 0 ? Loc.T("edit.auto") : Loc.F("edit.colors", c), (object)c)).ToArray(), _e.GifColors, v => _e.GifColors = (int)v, Loc.T("edit.gifColors.tip"));
            Combo(Loc.T("opt.fps"), new[] { 0, 30, 25, 20, 15, 12, 10, 8, 5 }.Select(c => (c == 0 ? Loc.T("edit.auto") : c + " fps", (object)c)).ToArray(), _e.GifFps, v => _e.GifFps = (int)v);
            Combo(Loc.T("edit.gifWidth"), new[] { 0, 1280, 960, 800, 640, 480, 400, 320, 240 }.Select(c => (c == 0 ? Loc.T("edit.auto") : c + " px", (object)c)).ToArray(), _e.GifWidth, v => _e.GifWidth = (int)v);
            Switch(Loc.T("edit.dither"), _e.GifDither, v => _e.GifDither = v, Loc.T("edit.dither.tip"));
        }
        ShowTimes(-1);
    }

    UIElement Footer()
    {
        var g = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var reset = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = Loc.T("edit.reset"), ToolTip = Loc.T("edit.reset.tip"), HorizontalAlignment = HorizontalAlignment.Left };
        reset.Click += (_, _) =>
        {
            _it.Opt.TrimStart = 0; _it.Opt.TrimEnd = 0;
            _it.Edit = new Edit();
            _applied = true;
            Close();
        };
        g.Children.Add(reset);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        var cancel = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = Loc.T("edit.cancel"), Margin = new Thickness(0, 0, 8, 0), MinWidth = 90 };
        cancel.Click += (_, _) => Close();
        var ok = new Button { Style = (Style)Application.Current.FindResource("BigBtn"), Content = Loc.T("edit.apply"), Height = 36, MinWidth = 120, FontSize = 13.5, IsDefault = true };
        ok.Click += (_, _) => Apply();
        right.Children.Add(cancel); right.Children.Add(ok);
        Grid.SetColumn(right, 1);
        g.Children.Add(right);
        return g;
    }

    void Apply()
    {
        // commit a field that still has focus
        if (_startBox != null && !CommitField(_startBox, true)) return;
        if (_endBox != null && !CommitField(_endBox, false)) return;
        _it.Opt.TrimStart = _start;
        _it.Opt.TrimEnd = _end;
        _it.Edit = _e;
        _applied = true;
        Close();
    }

    void Section(string text) =>
        _body.Children.Add(new TextBlock { Text = Loc.Upper(text), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Br("Dim"), Margin = new Thickness(1, _body.Children.Count == 0 ? 0 : 14, 0, 8) });

    void Note(string text) =>
        _body.Children.Add(new TextBlock { Text = text, Foreground = Br("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), FontSize = 12 });

    Grid Row(string label, UIElement control, string tip = null)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = Br("Sub") });
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        if (tip != null) g.ToolTip = tip;
        _body.Children.Add(g);
        return g;
    }

    void Combo(string label, (string name, object val)[] items, object value, Action<object> set, string tip = null)
    {
        var cb = new ComboBox();
        int sel = 0;
        for (int i = 0; i < items.Length; i++) { cb.Items.Add(items[i].name); if (Equals(items[i].val, value)) sel = i; }
        cb.SelectedIndex = sel;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedIndex >= 0) set(items[cb.SelectedIndex].val); };
        Row(label, cb, tip);
    }

    void Switch(string label, bool value, Action<bool> set, string tip = null)
    {
        var c = new CheckBox { Style = (Style)Application.Current.FindResource("Switch"), Content = label, IsChecked = value, ToolTip = tip, Margin = new Thickness(0, 3, 0, 9) };
        c.Checked += (_, _) => set(true);
        c.Unchecked += (_, _) => set(false);
        _body.Children.Add(c);
    }

    // ---------------- volume ----------------
    UIElement VolumeRow()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
        // −30 … +20 dB, 0 in the middle-ish; 0.5 dB steps
        var bar = new RangeBar(50, 0, _e.VolumeDb + 30, single: true) { VerticalAlignment = VerticalAlignment.Center, Step = 0.5, Center = 30 };
        var lbl = new TextBlock { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Foreground = Br("Text"), FontSize = 12.5 };
        void Show()
        {
            lbl.Text = _e.VolumeDb == 0 ? Loc.T("edit.volume.same")
                : (_e.VolumeDb > 0 ? "+" : "−") + Math.Abs(_e.VolumeDb).ToString("0.#", Loc.Culture) + " dB  (" + Fmt.Pct(Edit.DbToPct(_e.VolumeDb) / 100) + ")";
        }
        bar.Changed += (_, _, v) => { _e.VolumeDb = Math.Round(v - 30, 1); Show(); ApplyPreviewVolume(); };
        bar.PreviewMouseLeftButtonDown += (_, e) => { if (e.ClickCount < 2) return; e.Handled = true; _e.VolumeDb = 0; bar.Set(0, 30); Show(); ApplyPreviewVolume(); };
        bar.ToolTip = Loc.T("edit.volume.tip");
        g.Children.Add(bar);
        Grid.SetColumn(lbl, 1);
        g.Children.Add(lbl);
        Show();
        var row = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.Children.Add(new TextBlock { Text = Loc.T("edit.volume"), VerticalAlignment = VerticalAlignment.Center, Foreground = Br("Sub") });
        Grid.SetColumn(g, 1);
        row.Children.Add(g);
        return row;
    }

    // ---------------- trim ----------------
    UIElement TimeFields()
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        TextBlock L(string t, int col, double left)
        {
            var tb = new TextBlock { Text = t, Foreground = Br("Sub"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(left, 0, 8, 0) };
            Grid.SetColumn(tb, col); g.Children.Add(tb); return tb;
        }
        L(Loc.T("edit.start"), 0, 0);
        _startBox = new TextBox { Style = (Style)Application.Current.FindResource("Field"), ToolTip = Loc.T("opt.trimStart.tip") };
        Grid.SetColumn(_startBox, 1); g.Children.Add(_startBox);
        L(Loc.T("edit.end"), 2, 16);
        _endBox = new TextBox { Style = (Style)Application.Current.FindResource("Field"), ToolTip = Loc.T("opt.trimEnd.tip") };
        Grid.SetColumn(_endBox, 3); g.Children.Add(_endBox);
        _lenText = new TextBlock { Foreground = Br("Sub"), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, FontSize = 12.5 };
        Grid.SetColumn(_lenText, 4); g.Children.Add(_lenText);
        foreach (var (tb, start) in new[] { (_startBox, true), (_endBox, false) })
        {
            tb.LostFocus += (_, _) => CommitField(tb, start);
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitField(tb, start); e.Handled = true; } };
        }
        return g;
    }

    bool CommitField(TextBox tb, bool start)
    {
        var v = Fmt.ParseTime(tb.Text);
        if (v < 0 || (_dur > 0 && v > _dur + 0.05)) { tb.BorderBrush = Br("Red"); return false; }
        if (start && v >= EndOrDur - 0.05 && v > 0) { tb.BorderBrush = Br("Red"); return false; }
        if (!start && v > 0 && v <= _start + 0.05) { tb.BorderBrush = Br("Red"); return false; }
        tb.ClearValue(Control.BorderBrushProperty);
        if (start) _start = v; else _end = v >= _dur - 0.01 ? 0 : v;
        _bar?.Set(_start, EndOrDur);
        ShowTimes(start ? 0 : 1);
        return true;
    }

    void ShowTimes(int handle)
    {
        if (_startBox != null && (handle != -2) && !_startBox.IsKeyboardFocused) _startBox.Text = Fmt.TimeField(_start) is { Length: > 0 } s ? s : "0:00";
        if (_endBox != null && !_endBox.IsKeyboardFocused) _endBox.Text = Fmt.TimeField(EndOrDur);
        if (_lenText != null) _lenText.Text = Loc.F("edit.length", Fmt.Time(Math.Max(0, EndOrDur - _start)), Fmt.Time(_dur));
    }

    // ---------------- preview ----------------
    UIElement Preview()
    {
        double w = 594, h = 300;
        var info = _it.Info;
        if (info?.Width > 0 && info.Height > 0) h = Math.Clamp(w * info.Height / info.Width, 160, 320);
        var box = new Border { Height = h, CornerRadius = new CornerRadius(10), Background = Brushes.Black, ClipToBounds = true, Margin = new Thickness(0, 0, 0, 8) };
        var grid = new Grid();
        _frame = new Image { Stretch = Stretch.Uniform };
        _media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, ScrubbingEnabled = true, Stretch = Stretch.Uniform, Volume = 0.5 };
        _media.MediaOpened += (_, _) => { _mediaOk = true; _frame.Visibility = Visibility.Collapsed; _media.Pause(); Seek(_start, false); ApplyPreviewVolume(); };
        _media.MediaFailed += (_, e) => { Ff.Log("edit preview: " + e.ErrorException?.Message); _mediaOk = false; _media.Visibility = Visibility.Collapsed; RequestFrame(_start); };
        grid.Children.Add(_frame);
        grid.Children.Add(_media);
        box.Child = grid;
        box.MouseLeftButtonUp += (_, _) => TogglePlay();
        try { _media.Source = new Uri(_it.Path); _media.Play(); _media.Pause(); }
        catch { _media.Visibility = Visibility.Collapsed; }
        RequestFrame(_start);   // shown until the player opens (or instead of it)
        return box;
    }

    UIElement Transport()
    {
        var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
        _play = new Button { Style = (Style)Application.Current.FindResource("IconBtn"), Content = "\uE768", ToolTip = Loc.T("edit.play.tip"), Background = Br("Card"), Width = 34, Height = 30 };
        _play.Click += (_, _) => TogglePlay();
        if (!_video)
        {
            // audio only: play through a hidden player
            _media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Manual, Volume = 0.5, Width = 0, Height = 0 };
            _media.MediaOpened += (_, _) => { _mediaOk = true; ApplyPreviewVolume(); };
            _media.MediaFailed += (_, _) => { _mediaOk = false; _play.IsEnabled = false; };
            try { _media.Source = new Uri(_it.Path); _media.Play(); _media.Pause(); } catch { _play.IsEnabled = false; }
            dp.Children.Add(_media);
        }
        dp.Children.Add(_play);
        _posText = new TextBlock { Foreground = Br("Sub"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), FontSize = 12.5 };
        dp.Children.Add(_posText);
        return dp;
    }

    void TogglePlay()
    {
        if (_media == null || !_mediaOk) return;
        if (_playing) { _media.Pause(); _playing = false; _tick.Stop(); _play.Content = "\uE768"; return; }
        var pos = _media.Position.TotalSeconds;
        if (pos < _start - 0.05 || pos >= EndOrDur - 0.1) _media.Position = TimeSpan.FromSeconds(_start);
        ApplyPreviewVolume();
        _media.Play();
        _playing = true; _play.Content = "\uE769";
        _tick.Start();
    }

    void OnTick()
    {
        if (_media == null) return;
        var pos = _media.Position.TotalSeconds;
        _bar?.SetPlayhead(pos);
        if (_posText != null) _posText.Text = Fmt.Time(pos);
        if (_playing && pos >= EndOrDur - 0.03) { _media.Pause(); _playing = false; _tick.Stop(); _play.Content = "\uE768"; }
    }

    void Seek(double t, bool play)
    {
        if (_posText != null) _posText.Text = Fmt.Time(t);
        _bar?.SetPlayhead(t);
        if (_media != null && _mediaOk)
        {
            if (_playing) { _media.Pause(); _playing = false; _tick.Stop(); _play.Content = "\uE768"; }
            _media.Position = TimeSpan.FromSeconds(t);
        }
        else if (_video) RequestFrame(t);
    }

    /// <summary>Preview volume follows the edit (the player cannot go above 100%, the result can).</summary>
    void ApplyPreviewVolume()
    {
        if (_media == null) return;
        _media.IsMuted = _e.Mute;
        _media.Volume = Math.Clamp(0.5 * Edit.DbToPct(_e.VolumeDb) / 100, 0, 1);
    }

    // frame from ffmpeg (when the built-in player cannot open the file)
    void RequestFrame(double t) { _frameAt = t; _frameDelay.Stop(); _frameDelay.Start(); }

    void GrabFrame(double t)
    {
        if (_frame == null || !Ff.Available) return;
        var path = _it.Path;
        Task.Run(() =>
        {
            try
            {
                var tmp = Path.Combine(Path.GetTempPath(), "alchemy-edit-" + Environment.ProcessId + ".jpg");
                var r = Ff.RunSimple($"-hide_banner -loglevel error -y -ss {Ff.F(Math.Max(0, t))} -i \"{path}\" -frames:v 1 -vf scale=640:-2 -q:v 4 \"{tmp}\"", 15000);
                if (r.code != 0 || !File.Exists(tmp)) return;
                var bytes = File.ReadAllBytes(tmp);
                try { File.Delete(tmp); } catch { }
                Dispatcher.BeginInvoke(() =>
                {
                    if (Math.Abs(_frameAt - t) > 0.001 && _frameDelay.IsEnabled) return;
                    var bi = new BitmapImage();
                    bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.StreamSource = new MemoryStream(bytes); bi.EndInit(); bi.Freeze();
                    _frame.Source = bi;
                });
            }
            catch (Exception e) { Ff.Log("edit frame: " + e.Message); }
        });
    }
}

/// <summary>Bar with one or two draggable handles (trim range, volume). Values are 0…Max.</summary>
public sealed class RangeBar : Grid
{
    readonly double _max;
    readonly bool _single;
    double _a, _b, _play = -1;
    readonly Canvas _c = new() { Height = 30, ClipToBounds = false };
    readonly Border _track, _sel, _head, _centerMark;
    readonly Thumb _ta, _tb;
    public double Step = 0.1;
    public double Center = -1;   // single mode: the fill starts here (e.g. 0 dB)
    /// <summary>(handle 0/1, start, end) — in single mode end is the value.</summary>
    public event Action<int, double, double> Changed;

    public RangeBar(double max, double a, double b, bool single = false)
    {
        _max = Math.Max(0.001, max); _single = single;
        _a = Math.Clamp(a, 0, _max); _b = Math.Clamp(!single && b <= 0 ? _max : b, 0, _max);
        Height = 30;
        Background = Brushes.Transparent;
        var brush = (Brush)Application.Current.FindResource("GradH");
        _track = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = (Brush)new BrushConverter().ConvertFromString("#262B3B") };
        _sel = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = brush };
        _head = new Border { Width = 2, Height = 22, Background = Brushes.White, Opacity = 0.8, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        _centerMark = new Border { Width = 2, Height = 12, Background = (Brush)Application.Current.FindResource("Dim"), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        _c.Children.Add(_track); _c.Children.Add(_centerMark); _c.Children.Add(_sel); _c.Children.Add(_head);
        if (!single) { _ta = MakeThumb(0); _c.Children.Add(_ta); }
        _tb = MakeThumb(1); _c.Children.Add(_tb);
        Children.Add(_c);
        SizeChanged += (_, _) => Layout();
        MouseLeftButtonDown += (_, e) =>
        {
            // click on the bar: move the nearest handle there
            if (e.OriginalSource is Thumb || ActualWidth <= 0) return;
            double v = ToVal(e.GetPosition(_c).X);
            if (_single || Math.Abs(v - _b) < Math.Abs(v - _a)) Move(1, v); else Move(0, v);
        };
    }

    Thumb MakeThumb(int which)
    {
        var f = new FrameworkElementFactory(typeof(Border));
        f.SetValue(Border.WidthProperty, 14.0);
        f.SetValue(Border.HeightProperty, 22.0);
        f.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        f.SetValue(Border.BackgroundProperty, (Brush)new BrushConverter().ConvertFromString("#ECEEF5"));
        f.SetValue(Border.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString("#7B5CFF"));
        f.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        var t = new Thumb { Template = new ControlTemplate(typeof(Thumb)) { VisualTree = f }, Cursor = Cursors.SizeWE, Width = 14, Height = 22 };
        t.DragDelta += (_, e) =>
        {
            double px = Canvas.GetLeft(t) + 7 + e.HorizontalChange;
            Move(which, ToVal(px));
        };
        return t;
    }

    double W => Math.Max(1, ActualWidth - 14);
    double ToX(double v) => 7 + v / _max * W;
    double ToVal(double x) => Math.Clamp((x - 7) / W * _max, 0, _max);

    void Move(int which, double v)
    {
        v = Math.Round(v / Step) * Step;
        double gap = Math.Min(Step, _max / 100);
        if (which == 0) _a = Math.Clamp(v, 0, _b - gap);
        else _b = Math.Clamp(v, _single ? 0 : _a + gap, _max);
        Layout();
        Changed?.Invoke(which, _a, _b);
    }

    public void Set(double a, double b) { _a = Math.Clamp(a, 0, _max); _b = Math.Clamp(b, 0, _max); Layout(); }
    public void SetPlayhead(double t) { _play = t; Layout(); }

    void Layout()
    {
        if (ActualWidth <= 0) return;
        double top = (Height - 6) / 2;
        Canvas.SetLeft(_track, 7); Canvas.SetTop(_track, top); _track.Width = W;
        double x1, x2;
        if (_single)
        {
            double c = Center >= 0 ? Center : 0;
            x1 = ToX(Math.Min(c, _b)); x2 = ToX(Math.Max(c, _b));
            if (Center >= 0) { _centerMark.Visibility = Visibility.Visible; Canvas.SetLeft(_centerMark, ToX(Center) - 1); Canvas.SetTop(_centerMark, (Height - 12) / 2); }
        }
        else { x1 = ToX(_a); x2 = ToX(_b); }
        Canvas.SetLeft(_sel, x1); Canvas.SetTop(_sel, top); _sel.Width = Math.Max(0, x2 - x1);
        if (_ta != null) { Canvas.SetLeft(_ta, ToX(_a) - 7); Canvas.SetTop(_ta, (Height - 22) / 2); }
        Canvas.SetLeft(_tb, ToX(_b) - 7); Canvas.SetTop(_tb, (Height - 22) / 2);
        if (_play >= 0 && !_single) { _head.Visibility = Visibility.Visible; Canvas.SetLeft(_head, ToX(Math.Min(_play, _max)) - 1); Canvas.SetTop(_head, (Height - 22) / 2); }
    }
}
