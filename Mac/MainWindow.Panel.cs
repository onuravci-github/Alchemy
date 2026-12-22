using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Alchemy;

/// <summary>Right panel: target tiles and options for the selected files (the whole list if nothing is selected).</summary>
public partial class MainWindow
{
    readonly TextBlock PanelTitle = Ui.Text("", 18, bold: true), PanelSub = Ui.Text("", 13, "Sub", margin: new Thickness(0, 4, 0, 0), wrap: true);
    readonly StackPanel PanelBody = new() { Margin = new Thickness(22, 0, 22, 10) };
    readonly ScrollViewer PanelScroll = new();
    List<Item> _scope = new();
    bool _building;

    Control BuildPanelFrame()
    {
        PanelScroll.Content = PanelBody;
        PanelTitle.Text = Loc.T("panel.title");
        var head = Ui.Col(0, PanelTitle, PanelSub); head.Margin = new Thickness(22, 18, 22, 10);
        Ui.Tip(CmbOut, Loc.T("out.where"));
        var open = Ui.Button("\uE838", null, OpenOutFolder, "icon", Loc.T("out.open"), 16); open.Margin = new Thickness(6, 0, 0, 0);
        var icon = Ui.Icon("\uE8B7", 16, Ui.Res("Sub")); icon.Margin = new Thickness(0, 0, 10, 0);
        var foot = new Border { BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(22, 14, 22, 18), Child = Ui.Col(12, Ui.Grid("Auto,*,Auto", "Auto", (icon, 0, 0), (CmbOut, 1, 0), (open, 2, 0)), BtnGo) };
        return new Border { Background = Ui.Res("Panel"), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1, 0, 0, 0), Child = Ui.Grid("*", "Auto,*,Auto", (head, 0, 0), (PanelScroll, 0, 1), (foot, 0, 2)) };
    }

    /// <summary>keepScroll: keep the scroll position when redrawing the same selection (so choosing a format does not jump to the top).</summary>
    void BuildPanel(bool keepScroll = false)
    {
        var off = PanelScroll.Offset;
        _building = true;
        try { BuildPanelCore(); }
        finally { _building = false; }
        if (keepScroll) Dispatcher.UIThread.Post(() => PanelScroll.Offset = off, DispatcherPriority.Loaded); else PanelScroll.Offset = default;
        UpdateGo();
    }

    void BuildPanelCore()
    {
        PanelBody.Children.Clear();
        _scope = Scope();
        if (_scope.Count == 0) { PanelSub.Text = Loc.T("panel.empty"); return; }
        var groups = _scope.GroupBy(Batch.GroupKey).OrderBy(g => g.First().Kind).ToList();
        string what = Batch.KindSummary(_scope);
        PanelSub.Text = _scope.Count == 1 ? _scope[0].Name : List.SelectedItems.Count > 0 ? Loc.F("panel.selected", _scope.Count, what) : Loc.F("panel.wholeList", what);

        // ---------- target tiles ----------
        foreach (var g in groups)
        {
            var items = g.ToList();
            var k = items[0];
            if (groups.Count > 1)
            {
                var (gl, c) = Look.Of(k.Kind, k.Ext);
                var h = Ui.Row(8, Ui.Icon(gl, 16, c), Ui.Text(Loc.F("panel.kindFiles", Formats.KindName(k.Kind), items.Count), 14, bold: true));
                h.Margin = new Thickness(0, PanelBody.Children.Count > 0 ? 16 : 0, 0, 10); Add(h);
            }
            var targets = Formats.TargetsFor(k.Kind, k.Ext, OfficeEngine.Any, items.Count);
            if (targets.Count == 0) { Note(Loc.T("panel.cannotConvert")); continue; }
            // split into groups (Video / Audio / Image / Document)
            var parts = targets.GroupBy(t => t.Group).ToList();
            foreach (var tg in parts)
            {
                if (parts.Count > 1) Add(Ui.Heading(Formats.GroupName(tg.Key), new Thickness(1, 4, 0, 6)));
                var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
                foreach (var t in tg)
                {
                    bool all = items.All(i => i.Target == t);
                    var tile = Ui.Tile(t, () =>
                    {
                        foreach (var i in items) { if (!i.IsRunning) { i.Target = t; if (i.IsDone || i.IsError) i.Reset(); } }
                        S.LastTarget[Batch.GroupKey(k)] = t.Id;
                        BuildPanel(true);
                    }, t.Hint + (t.Folder ? "\n" + Loc.T("panel.folderOut") : ""));
                    tile.IsChecked = all;
                    if (!all && items.Any(i => i.Target == t)) tile.Classes.Add("some");
                    wrap.Children.Add(tile);
                }
                Add(wrap);
            }
        }

        // ---------- merging ----------
        var first = _scope[0];
        bool sameTarget = _scope.Count >= 2 && _scope.All(i => i.Target != null && i.Target == first.Target && Batch.GroupKey(i) == Batch.GroupKey(first));
        if (sameTarget && Formats.CanMerge(first.Kind, first.Target))
        {
            if (Formats.MergeOnly(first.Target)) Note(Loc.F("panel.slideshowNote", _scope.Count));
            else
            {
                Gap(8);
                Switch(Loc.T("opt.merge"), S.Merge, v => { S.Merge = v; UpdateGo(); },
                    first.Kind == Kind.Image ? Loc.T("opt.merge.tipImage") : first.Kind == Kind.Pdf ? Loc.T("opt.merge.tipPdf") : Loc.T("opt.merge.tipMedia"));
            }
        }

        // ---------- options ----------
        var plan = OptionPlan.For(_scope);
        if (!plan.Any) return;
        var o = first.Opt;
        var head = Ui.Text(Loc.T("opt.header"), 14, bold: true, margin: new Thickness(0, 22, 0, 10)); head.HorizontalAlignment = HorizontalAlignment.Left; Add(head);

        if (plan.Quality)
        {
            var q = Ui.Col(6, Ui.Text(Loc.T("opt.quality"), 13, "Sub"), Ui.Segment([Loc.T("opt.q0"), Loc.T("opt.q1"), Loc.T("opt.q2"), Loc.T("opt.q3")], o.Quality, v => Set(x => x.Quality = v)));
            q.Margin = new Thickness(0, 0, 0, 10); q.Background = Brushes.Transparent; Add(Ui.Tip(q, Loc.T("opt.quality.tip")));
        }
        if (plan.VideoOut)
        {
            Combo(Loc.T("opt.resolution"), Choices.Heights, o.VideoHeight, v => Set(x => x.VideoHeight = v), Loc.T("opt.resolution.tip"));
            Combo(Loc.T("opt.fps"), Choices.Fps, o.Fps, v => Set(x => x.Fps = v));
        }
        if (plan.EncVideo) Combo(Loc.T("opt.size"), Choices.SizeLimits, o.SizeLimitMb, v => Set(x => x.SizeLimitMb = v), Loc.T("opt.size.tip"));
        if (plan.Timed)
        {
            Gap(6);
            TrimRow(o);
            Combo(Loc.T("opt.speed"), Choices.Speeds, o.Speed, v => Set(x => x.Speed = v));
        }
        if (plan.VideoOut || plan.ImageOut) RotateRow();
        if (plan.ImageOut && !plan.VideoOut)
        {
            Combo(Loc.T("opt.imageSize"), Choices.ImageSizes, o.ImageSize ?? "", v => Set(x => x.ImageSize = v), Loc.T("opt.imageSize.tip"));
            Switch(Loc.T("opt.grayscale"), o.Grayscale, v => Set(x => x.Grayscale = v));
        }
        if (plan.ImagePdf) Switch(Loc.T("opt.a4"), o.PdfA4, v => Set(x => x.PdfA4 = v), Loc.T("opt.a4.tip"));
        if (plan.Slides) Combo(Loc.T("opt.slideSec"), Choices.SlideSeconds, o.SlideSec, v => Set(x => x.SlideSec = v));
        if (plan.Frames) Combo(Loc.T("opt.frameRate"), Choices.FrameRates, o.FrameFps, v => Set(x => x.FrameFps = v), Loc.T("opt.frameRate.tip"));
        if (plan.Pages) Combo(Loc.T("opt.dpi"), Choices.Dpis, o.Dpi, v => Set(x => x.Dpi = v));
        if (plan.AudioOut || plan.VideoAudio)
        {
            Gap(6);
            if (plan.VideoAudio) Switch(Loc.T("opt.mute"), o.Mute, v => Set(x => x.Mute = v));
            Switch(Loc.T("opt.normalize"), o.Normalize, v => Set(x => x.Normalize = v), Loc.T("opt.normalize.tip"));
            if (plan.AudioOut) Switch(Loc.T("opt.mono"), o.Mono, v => Set(x => x.Mono = v));
        }
        if (plan.EncVideo) Switch(Loc.T("opt.fastCopy"), o.FastCopy, v => Set(x => x.FastCopy = v), Loc.T("opt.fastCopy.tip"));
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
    void Add(Control c) => PanelBody.Children.Add(c);
    void Gap(double h) => Add(new Border { Height = h });
    void Note(string text) => Add(Ui.Text(text, 12.5, "Sub", margin: new Thickness(0, 2, 0, 8), wrap: true));
    void Switch(string label, bool value, Action<bool> set, string tip = null) => Add(Ui.Switch(label, value, set, tip));
    void Combo<T>(string label, (string, T)[] items, T value, Action<T> set, string tip = null) => Add(Ui.Labeled(label, Ui.Combo(items, value, set), 128, tip));

    void TrimRow(Options o)
    {
        TextBox Field(double value, string hint, string tip, Action<Options, double> set)
        {
            var tb = new TextBox { Text = Fmt.TimeField(value), PlaceholderText = hint }; tb.Classes.Add("field");
            void Commit()
            {
                var v = Fmt.ParseTime(tb.Text);
                tb.Classes.Set("bad", v < 0);
                if (v >= 0) Set(x => set(x, v));
            }
            tb.LostFocus += (_, _) => Commit();
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
            return Ui.Tip(tb, tip);
        }
        var g = Ui.Grid("*,Auto,*", "Auto", (Field(o.TrimStart, Loc.T("opt.fromStart"), Loc.T("opt.trimStart.tip"), (x, v) => x.TrimStart = v), 0, 0), (Ui.Text("–", 13, "Sub", margin: new Thickness(8, 0)), 1, 0),
            (Field(o.TrimEnd, Loc.T("opt.toEnd"), Loc.T("opt.trimEnd.tip"), (x, v) => x.TrimEnd = v), 2, 0));
        Add(Ui.Labeled(Loc.T("opt.trim"), g, 128, Loc.T("opt.trim.tip")));
    }

    void RotateRow()
    {
        var lbl = Ui.Text("", 12, "Sub");
        void Show()
        {
            var o = _scope.FirstOrDefault()?.Opt; if (o == null) return;
            lbl.Text = string.Join(" · ", new[] { o.Rotate != 0 ? o.Rotate + "°" : null, o.FlipH ? Loc.T("opt.mirrored") : null }.Where(x => x != null));
        }
        Button B(string glyph, string tip, Action<Options> a) { var b = Ui.Button(glyph, null, () => { Set(a); Show(); }, "icon", tip, 16); b.Classes.Add("card"); return b; }
        var row = Ui.Row(6, B("\uE7AD", Loc.T("opt.rotate90"), x => x.Rotate = (x.Rotate + 90) % 360), B("\uE8AB", Loc.T("opt.flip"), x => x.FlipH = !x.FlipH), B("\uE777", Loc.T("opt.rotateReset"), x => { x.Rotate = 0; x.FlipH = false; }), lbl);
        Show();
        Add(Ui.Labeled(Loc.T("opt.rotate"), row, 128));
    }
}
