using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Alchemy;

/// <summary>Right panel: target tiles and options for the selected files (the whole list if nothing is selected).</summary>
public partial class MainWindow
{
    List<Item> _scope = new();
    bool _building;

    void BuildPanel() => BuildPanel(false);

    /// <summary>keepScroll: keep the scroll position when redrawing the same selection (so choosing a format does not jump to the top).</summary>
    void BuildPanel(bool keepScroll)
    {
        double off = PanelScroll.VerticalOffset;
        _building = true;
        try { BuildPanelCore(); }
        finally { _building = false; }
        if (keepScroll) { PanelScroll.UpdateLayout(); PanelScroll.ScrollToVerticalOffset(off); }
        else PanelScroll.ScrollToTop();
        UpdateGo();
    }

    void BuildPanelCore()
    {
        PanelBody.Children.Clear();
        _scope = Scope();
        bool sel = List.SelectedItems.Count > 0;

        if (_scope.Count == 0)
        {
            PanelTitle.Text = Loc.T("panel.title");
            PanelSub.Text = Loc.T("panel.empty");
            return;
        }
        var groups = _scope.GroupBy(GroupKey).OrderBy(g => g.First().Kind).ToList();
        PanelTitle.Text = Loc.T("panel.title");
        string what = string.Join(", ", _scope.GroupBy(i => Loc.Lower(Formats.KindName(i.Kind))).Select(g => $"{g.Count()} {g.Key}"));
        PanelSub.Text = sel
            ? (_scope.Count == 1 ? _scope[0].Name : Loc.F("panel.selected", _scope.Count, what))
            : (Items.Count == 1 ? Items[0].Name : Loc.F("panel.wholeList", what));

        // ---------- target tiles ----------
        foreach (var g in groups)
        {
            var items = g.ToList();
            var k = items[0];
            if (groups.Count > 1) KindHeader(k, items.Count, top: PanelBody.Children.Count > 0 ? 16 : 0);
            var targets = Formats.TargetsFor(k.Kind, k.Ext, OfficeEngine.Any, items.Count);
            if (targets.Count == 0)
            {
                Note(k.Kind is Kind.Word or Kind.Slides or Kind.Sheet or Kind.Text
                    ? Loc.T("panel.needOffice")
                    : Loc.T("panel.cannotConvert"));
                continue;
            }
            // split into groups (Video / Audio / Image / Document)
            foreach (var tg in targets.GroupBy(t => t.Group))
            {
                if (targets.Select(t => t.Group).Distinct().Count() > 1)
                    SubHeader(Formats.GroupName(tg.Key));
                var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
                foreach (var t in tg)
                {
                    var tile = new ToggleButton
                    {
                        Style = (Style)FindResource("Tile"),
                        Content = TileContent(t),
                        ToolTip = t.Hint + (t.Folder ? "\n" + Loc.T("panel.folderOut") : ""),
                        IsChecked = items.All(i => i.Target == t),
                    };
                    if (!items.All(i => i.Target == t) && items.Any(i => i.Target == t))
                        tile.BorderBrush = (Brush)FindResource("Blue");
                    tile.Click += (_, _) =>
                    {
                        foreach (var i in items) { if (!i.IsRunning) { i.Target = t; if (i.IsDone || i.IsError) i.Reset(); } }
                        S.LastTarget[GroupKey(k)] = t.Id;
                        BuildPanel(true);
                    };
                    wrap.Children.Add(tile);
                }
                PanelBody.Children.Add(wrap);
            }
        }

        // ---------- merging ----------
        var first = _scope[0];
        bool sameTarget = _scope.Count >= 2 && _scope.All(i => i.Target != null && i.Target == first.Target && GroupKey(i) == GroupKey(first));
        if (sameTarget && Formats.CanMerge(first.Kind, first.Target))
        {
            if (Formats.MergeOnly(first.Target))
                Note(Loc.F("panel.slideshowNote", _scope.Count));
            else
            {
                Gap(8);
                Switch(Loc.T("opt.merge"), S.Merge, v => { S.Merge = v; UpdateGo(); },
                    first.Kind == Kind.Image ? Loc.T("opt.merge.tipImage") :
                    first.Kind == Kind.Pdf ? Loc.T("opt.merge.tipPdf") : Loc.T("opt.merge.tipMedia"));
            }
        }

        // ---------- options ----------
        var ts = _scope.Where(i => i.Target != null).Select(i => (i.Kind, t: i.Target)).ToList();
        if (ts.Count == 0) return;
        bool Any(Func<Kind, Target, bool> f) => ts.Any(x => f(x.Kind, x.t));

        bool quality = Any((k, t) => t.UsesQuality && !(t.Id is "thumb"));
        bool videoOut = Any((k, t) => t.Group == Group.Video && k is Kind.Video or Kind.Anim or Kind.Audio && t.Id != "audio-video");
        bool encVideo = Any((k, t) => k is Kind.Video or Kind.Anim && t.Id is "mp4" or "mp4-hevc" or "mkv" or "mov" or "webm" or "avi" or "wmv");
        bool timed = Any((k, t) => k is Kind.Video or Kind.Audio or Kind.Anim && (t.Group is Group.Video or Group.Audio || t.Id.StartsWith("frames")));
        bool audioOut = Any((k, t) => t.Group == Group.Audio || t.Id == "audio-video");
        bool videoAudio = Any((k, t) => k == Kind.Video && t.Id is "mp4" or "mp4-hevc" or "mkv" or "mov" or "webm" or "avi" or "wmv");
        bool imageOut = Any((k, t) => k is Kind.Image or Kind.Anim && t.Group is Group.Image or Group.Document || t.Id is "pages-png" or "pages-jpg" || k == Kind.Image && t.Group == Group.Video);
        bool frames = Any((k, t) => t.Id.StartsWith("frames"));
        bool pages = Any((k, t) => t.Id is "pages-png" or "pages-jpg");
        bool imgPdf = Any((k, t) => k == Kind.Image && t.Id == "pdf");
        bool slide = Any((k, t) => k == Kind.Image && t.Id is "slideshow" or "webp-anim" or "gif-still") && _scope.Count > 1;
        var o = first.Opt;

        if (!(quality || videoOut || timed || audioOut || imageOut || frames || pages)) return;
        Header(Loc.T("opt.header"), top: 22);

        if (quality)
            Segment(Loc.T("opt.quality"), [Loc.T("opt.q0"), Loc.T("opt.q1"), Loc.T("opt.q2"), Loc.T("opt.q3")], o.Quality, v => Set(x => x.Quality = v),
                Loc.T("opt.quality.tip"));

        if (videoOut)
        {
            Combo(Loc.T("opt.resolution"), [(Loc.T("opt.original"), 0), ("4K · 2160p", 2160), ("1440p", 1440), ("1080p", 1080), ("720p", 720), ("480p", 480), ("360p", 360)],
                o.VideoHeight, v => Set(x => x.VideoHeight = v), Loc.T("opt.resolution.tip"));
            Combo(Loc.T("opt.fps"), [(Loc.T("opt.original"), 0), ("60 fps", 60), ("30 fps", 30), ("25 fps", 25), ("24 fps", 24), ("15 fps", 15), ("10 fps", 10)],
                o.Fps, v => Set(x => x.Fps = v));
        }
        if (encVideo)
            ComboD(Loc.T("opt.size"), [(Loc.T("opt.off"), 0), ("8 MB · Discord", 8), ("10 MB", 10), ("16 MB · WhatsApp", 16), ("25 MB · " + Loc.T("opt.email"), 25), ("50 MB", 50), ("100 MB", 100), ("500 MB", 500)],
                o.SizeLimitMb, v => Set(x => x.SizeLimitMb = v), Loc.T("opt.size.tip"));

        if (timed)
        {
            Gap(6);
            TrimRow(o);
            ComboD(Loc.T("opt.speed"), [("0.25×", 0.25), ("0.5×", 0.5), ("0.75×", 0.75), (Loc.T("opt.normal"), 1), ("1.25×", 1.25), ("1.5×", 1.5), ("2×", 2), ("4×", 4)],
                o.Speed, v => Set(x => x.Speed = v));
        }

        if (videoOut || imageOut) RotateRow(o);

        if (imageOut && !videoOut)
        {
            ComboS(Loc.T("opt.imageSize"), [(Loc.T("opt.original"), ""), (Fmt.Pct(0.75), "75%"), (Fmt.Pct(0.5), "50%"), (Fmt.Pct(0.25), "25%"),
                             .. new[] { 3840, 2560, 1920, 1280, 1024, 800, 512, 256 }.Select(n => (Loc.F("opt.longEdge", n), n.ToString()))],
                o.ImageSize, v => Set(x => x.ImageSize = v), Loc.T("opt.imageSize.tip"));
            Switch(Loc.T("opt.grayscale"), o.Grayscale, v => Set(x => x.Grayscale = v));
        }
        if (imgPdf) Switch(Loc.T("opt.a4"), o.PdfA4, v => Set(x => x.PdfA4 = v), Loc.T("opt.a4.tip"));
        if (slide)
            ComboD(Loc.T("opt.slideSec"), new[] { 0.5, 1, 2, 3, 5, 8 }.Select(v => (Loc.F("opt.sec", v), v)).ToArray(), o.SlideSec, v => Set(x => x.SlideSec = v));
        if (frames)
            ComboD(Loc.T("opt.frameRate"), [(Loc.T("opt.everyFrame"), 0), (Loc.F("opt.perSec", 10), 10), (Loc.F("opt.perSec", 5), 5), (Loc.F("opt.perSec", 2), 2), (Loc.F("opt.perSec", 1), 1),
                                              (Loc.F("opt.everyNSec", 2), 0.5), (Loc.F("opt.everyNSec", 5), 0.2), (Loc.F("opt.everyNSec", 10), 0.1)],
                o.FrameFps, v => Set(x => x.FrameFps = v), Loc.T("opt.frameRate.tip"));
        if (pages)
            Combo(Loc.T("opt.dpi"), [(Loc.T("opt.dpi96"), 96), (Loc.T("opt.dpi150"), 150), (Loc.T("opt.dpi200"), 200), (Loc.T("opt.dpi300"), 300), (Loc.T("opt.dpi600"), 600)],
                o.Dpi, v => Set(x => x.Dpi = v));

        if (audioOut || videoAudio)
        {
            Gap(6);
            if (videoAudio) Switch(Loc.T("opt.mute"), o.Mute, v => Set(x => x.Mute = v));
            Switch(Loc.T("opt.normalize"), o.Normalize, v => Set(x => x.Normalize = v), Loc.T("opt.normalize.tip"));
            if (audioOut) Switch(Loc.T("opt.mono"), o.Mono, v => Set(x => x.Mono = v));
        }
        if (encVideo)
            Switch(Loc.T("opt.fastCopy"), o.FastCopy, v => Set(x => x.FastCopy = v), Loc.T("opt.fastCopy.tip"));
    }

    /// <summary>Format tile content: small colored icon box + name.</summary>
    public static FrameworkElement TileContent(Target t)
    {
        var (g, c) = Look.Of(t);
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(6), Background = c, Margin = new Thickness(0, 0, 8, 0),
            Child = new TextBlock { Text = g, FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 11, Foreground = Brushes.White,
                                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
        });
        sp.Children.Add(new TextBlock { Text = t.Title, VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    /// <summary>Writes to the options of the selected (or all) files and remembers them for the next files.</summary>
    void Set(Action<Options> a)
    {
        if (_building) return;
        foreach (var i in _scope)
        {
            if (i.IsRunning) continue;
            a(i.Opt);
            i.EditChanged();
            if (i.IsDone || i.IsError) i.Reset();
        }
        a(S.Last);
        S.Last.TrimStart = 0; S.Last.TrimEnd = 0;
        UpdateGo();
    }

    // ---------------- building blocks ----------------
    Brush Br(string k) => (Brush)FindResource(k);

    void Header(string text, double top = 0) =>
        PanelBody.Children.Add(new TextBlock { Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, top, 0, 10) });

    void KindHeader(Item k, int count, double top)
    {
        var (g, c) = Look.Of(k.Kind, k.Ext);
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, top, 0, 10) };
        sp.Children.Add(new TextBlock { Text = g, FontFamily = (FontFamily)FindResource("Icons"), Foreground = c, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        sp.Children.Add(new TextBlock { Text = Loc.F("panel.kindFiles", Formats.KindName(k.Kind), count), FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        PanelBody.Children.Add(sp);
    }

    void SubHeader(string text) =>
        PanelBody.Children.Add(new TextBlock { Text = Loc.Upper(text), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Br("Dim"), Margin = new Thickness(1, 4, 0, 6) });

    void Note(string text) =>
        PanelBody.Children.Add(new TextBlock { Text = text, Foreground = Br("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8), FontSize = 12.5 });

    void Gap(double h) => PanelBody.Children.Add(new Border { Height = h });

    Grid Row(string label, UIElement control, string tip = null)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 9) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(128) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var tb = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Foreground = Br("Sub"), ToolTip = tip };
        g.Children.Add(tb);
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        if (tip != null) g.ToolTip = tip;
        PanelBody.Children.Add(g);
        return g;
    }

    void Segment(string label, string[] names, int value, Action<int> set, string tip = null)
    {
        var border = new Border { Background = Br("Card"), CornerRadius = new CornerRadius(9), BorderBrush = Br("Line"), BorderThickness = new Thickness(1) };
        var ug = new UniformGrid { Rows = 1 };
        string grp = "seg" + Guid.NewGuid().ToString("N");
        for (int i = 0; i < names.Length; i++)
        {
            int v = i;
            var rb = new RadioButton { Style = (Style)FindResource("Seg"), Content = names[i], GroupName = grp, IsChecked = i == value };
            rb.Checked += (_, _) => set(v);
            ug.Children.Add(rb);
        }
        border.Child = ug;
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        sp.Children.Add(new TextBlock { Text = label, Foreground = Br("Sub"), Margin = new Thickness(0, 0, 0, 6) });
        sp.Children.Add(border);
        if (tip != null) sp.ToolTip = tip;
        PanelBody.Children.Add(sp);
    }

    void Combo(string label, (string, int)[] items, int value, Action<int> set, string tip = null) =>
        ComboAny(label, items.Select(x => (x.Item1, (object)x.Item2)).ToArray(), value, v => set((int)v), tip);
    void ComboD(string label, (string, double)[] items, double value, Action<double> set, string tip = null) =>
        ComboAny(label, items.Select(x => (x.Item1, (object)x.Item2)).ToArray(), value, v => set((double)v), tip);
    void ComboS(string label, (string, string)[] items, string value, Action<string> set, string tip = null) =>
        ComboAny(label, items.Select(x => (x.Item1, (object)x.Item2)).ToArray(), value ?? "", v => set((string)v), tip);

    void ComboAny(string label, (string name, object val)[] items, object value, Action<object> set, string tip)
    {
        var cb = new ComboBox();
        int sel = 0;
        for (int i = 0; i < items.Length; i++)
        {
            cb.Items.Add(items[i].name);
            if (Equals(items[i].val, value)) sel = i;
        }
        // value not in the list (old): show it
        if (!items.Any(x => Equals(x.val, value)) && value is double d && d > 0) { cb.Items.Add(Ff.F(d)); sel = items.Length; }
        cb.SelectedIndex = sel;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedIndex >= 0 && cb.SelectedIndex < items.Length) set(items[cb.SelectedIndex].val); };
        Row(label, cb, tip);
    }

    void Switch(string label, bool value, Action<bool> set, string tip = null)
    {
        var c = new CheckBox { Style = (Style)FindResource("Switch"), Content = label, IsChecked = value, ToolTip = tip, Margin = new Thickness(0, 3, 0, 7) };
        c.Checked += (_, _) => set(true);
        c.Unchecked += (_, _) => set(false);
        PanelBody.Children.Add(c);
    }

    void TrimRow(Options o)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var a = new TextBox { Style = (Style)FindResource("Field"), Text = Fmt.TimeField(o.TrimStart), ToolTip = Loc.T("opt.trimStart.tip") };
        var b = new TextBox { Style = (Style)FindResource("Field"), Text = Fmt.TimeField(o.TrimEnd), ToolTip = Loc.T("opt.trimEnd.tip") };
        Placeholder(a, Loc.T("opt.fromStart")); Placeholder(b, Loc.T("opt.toEnd"));
        var dash = new TextBlock { Text = "–", Foreground = Br("Sub"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        Grid.SetColumn(dash, 1); Grid.SetColumn(b, 2);
        g.Children.Add(a); g.Children.Add(dash); g.Children.Add(b);
        void Commit(TextBox tb, bool start)
        {
            var v = Fmt.ParseTime(tb.Text);
            if (v < 0) { tb.BorderBrush = Br("Red"); return; }
            tb.ClearValue(Control.BorderBrushProperty);
            Set(x => { if (start) x.TrimStart = v; else x.TrimEnd = v; });
        }
        a.LostFocus += (_, _) => Commit(a, true);
        b.LostFocus += (_, _) => Commit(b, false);
        a.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(a, true); };
        b.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(b, false); };
        Row(Loc.T("opt.trim"), g, Loc.T("opt.trim.tip"));
    }

    void Placeholder(TextBox tb, string text)
    {
        var hint = new VisualBrush
        {
            Stretch = Stretch.None, AlignmentX = AlignmentX.Left,
            Visual = new TextBlock { Text = text, Foreground = Br("Dim"), FontSize = 12.5, Margin = new Thickness(9, 0, 0, 0) }
        };
        void Upd() => tb.Background = string.IsNullOrEmpty(tb.Text) && !tb.IsKeyboardFocused ? hint : Br("Card");
        tb.TextChanged += (_, _) => Upd();
        tb.GotKeyboardFocus += (_, _) => Upd();
        tb.LostKeyboardFocus += (_, _) => Upd();
        Upd();
    }

    void RotateRow(Options o)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        Button B(string glyph, string tip, Action a)
        {
            var b = new Button { Style = (Style)FindResource("IconBtn"), Content = glyph, ToolTip = tip, Background = Br("Card"), Margin = new Thickness(0, 0, 6, 0) };
            b.Click += (_, _) => a();
            sp.Children.Add(b);
            return b;
        }
        var lbl = new TextBlock { Foreground = Br("Sub"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), FontSize = 12 };
        void Show() => lbl.Text = (_scope.FirstOrDefault()?.Opt.Rotate ?? 0) is int r && r != 0 ? $"{r}°" + (_scope.FirstOrDefault()?.Opt.FlipH == true ? " · " + Loc.T("opt.mirrored") : "")
                                 : _scope.FirstOrDefault()?.Opt.FlipH == true ? Loc.T("opt.mirrored") : "";
        B("\uE7AD", Loc.T("opt.rotate90"), () => { Set(x => x.Rotate = (x.Rotate + 90) % 360); Show(); });
        B("\uE8AB", Loc.T("opt.flip"), () => { Set(x => x.FlipH = !x.FlipH); Show(); });
        B("\uE777", Loc.T("opt.rotateReset"), () => { Set(x => { x.Rotate = 0; x.FlipH = false; }); Show(); });
        sp.Children.Add(lbl);
        Show();
        Row(Loc.T("opt.rotate"), sp);
    }
}
