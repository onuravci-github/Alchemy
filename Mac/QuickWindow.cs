using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Alchemy;

/// <summary>
/// Files that come from Finder (right click → "Convert with Alchemy", Open With, a drop on the Dock icon): a small window with only the formats that fit.
/// Clicking a format starts the conversion immediately.
/// </summary>
public sealed class QuickWindow : Window
{
    readonly List<Item> _items = new();
    readonly StackPanel _body = new();
    readonly Runner _runner = new(Program.S);
    CancellationTokenSource _cts;
    bool _busy, _background, _showAll, _finished;
    public bool Busy => _busy;
    public bool Hidden => _background;
    static Settings S => Program.S;
    TextBlock _detail;

    public QuickWindow()
    {
        Title = AppPaths.Name;
        WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        CanResize = false; Width = 500; Height = 420; WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var name = Ui.Text(AppPaths.Name, 14, bold: true);
        var full = Ui.Button("\uE740", null, OpenFull, "icon", Loc.T("quick.openFull.tip"), 15); full.Width = 34; full.Height = 32;
        var close = Ui.Button("\uE8BB", null, Close, "icon", Loc.T("quick.close.tip"), 12); close.Width = 34; close.Height = 32;
        var head = Ui.Grid("Auto,*,Auto", "Auto", (Ui.Row(8, Ui.LogoImage(24), name), 0, 0), (Ui.Row(0, full, close), 2, 0));
        head.Background = Brushes.Transparent; head.Margin = new Thickness(0, 0, 0, 12);
        head.PointerPressed += (_, e) => { if (!e.Handled && e.GetCurrentPoint(head).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };
        var card = new Border
        {
            Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(16), BorderBrush = Ui.Hex("#2E3448"), BorderThickness = new Thickness(1), Margin = new Thickness(18), Padding = new Thickness(20, 14, 20, 18),
            BoxShadow = BoxShadows.Parse("0 5 16 0 #80000000"), Child = Ui.Col(0, head, _body),
        };
        Content = new TallHost { Child = card, HeightChanged = h => Height = h };

        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Escape || Ui.Cmd(e.KeyModifiers) && e.Key == Key.W) { e.Handled = true; Close(); } }, RoutingStrategies.Tunnel);
        // closing while converting: keep working in the background, the corner notification reports the result
        Closing += (_, e) =>
        {
            if (!_busy || _background || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
            e.Cancel = true; _background = true;
            Hide();
        };
        Closed += (_, _) => { _cts?.Cancel(); App.QuickClosed(this); };
    }

    /// <summary>Adds files; false if a conversion is running or finished here (they belong in a new window).</summary>
    public bool Add(IEnumerable<string> paths)
    {
        if (_busy || _finished) return false;
        var (found, _) = Batch.Scan(paths, new HashSet<string>(_items.Select(i => i.Path), StringComparer.OrdinalIgnoreCase));
        var added = found.Select(f => Batch.NewItem(f.path, f.size, f.kind, S)).ToList();
        _items.AddRange(added);
        if (added.Count > 0)
            Task.Run(() =>
            {
                Batch.LoadInfo(added, S, a => Dispatcher.UIThread.Invoke(a), retarget: false);   // the user picks the target here, maybe already while this runs
                Dispatcher.UIThread.Post(() => { if (!_busy && !_finished) Build(); });
            });
        Build();
        return true;
    }

    // ---------------- selection screen ----------------
    string Summary() => _items.Count == 1 ? _items[0].Details : Batch.KindSummary(_items) + "  ·  " + Fmt.Bytes(_items.Sum(i => i.Size));

    public void Build()
    {
        _finished = false;
        _body.Children.Clear();
        void Add(Control c) => _body.Children.Add(c);
        if (_items.Count == 0) { Add(Ui.Text(Loc.T("panel.cannotConvert"), 13, "Sub", margin: new Thickness(0, 4, 0, 8), wrap: true)); return; }
        Add(FileCard());

        var targets = Batch.Common(_items);
        if (targets.Count == 0)
        {
            Add(Ui.Text(Loc.T("quick.noCommon"), 13, "Sub", margin: new Thickness(0, 14, 0, 10), wrap: true));
            var b = Ui.Button(null, Loc.T("quick.openFull"), OpenFull); b.HorizontalAlignment = HorizontalAlignment.Left; Add(b);
            return;
        }
        var title = Ui.Text(Loc.T("panel.title"), 15, bold: true, margin: new Thickness(0, 16, 0, 10)); title.HorizontalAlignment = HorizontalAlignment.Left; Add(title);
        var lastId = S.LastTarget.TryGetValue(Batch.GroupKey(_items[0]), out var id) ? id : null;
        // most used first; the rest via "All formats"
        var popular = targets.Where(t => Batch.Popular.Contains(t.Id) || t.Id == lastId).ToList();
        bool collapse = !_showAll && targets.Count > 10 && popular.Count >= 3;
        var groups = (collapse ? popular : targets).GroupBy(t => t.Group).ToList();
        foreach (var grp in groups)
        {
            if (groups.Count > 1) Add(Ui.Heading(Formats.GroupName(grp.Key), new Thickness(1, 2, 0, 6)));
            var wrap = new WrapPanel();
            foreach (var t in grp)
            {
                var tile = Ui.Tile(t, () => Start(t), t.Hint + (t.Id == lastId ? "\n" + Loc.T("quick.lastUsed") : ""));
                if (t.Id == lastId) tile.Classes.Add("some");
                wrap.Children.Add(tile);
            }
            Add(wrap);
        }
        if (collapse)
        {
            var more = Ui.Button("\uE70D", Loc.F("quick.allFormats", targets.Count), () => { _showAll = true; Build(); }, glyphSize: 11);
            more.HorizontalAlignment = HorizontalAlignment.Left; more.Margin = new Thickness(0, 2, 0, 0); Add(more);
        }
        if (targets.Any(t => t.UsesQuality))
        {
            var seg = Ui.Segment([Loc.T("quick.q0"), Loc.T("opt.q1"), Loc.T("quick.q2"), Loc.T("opt.q3")], _items[0].Opt.Quality, v => { foreach (var it in _items) it.Opt.Quality = v; });
            seg.Margin = new Thickness(0, 10, 0, 0); Add(seg);
        }
        Add(Ui.Text(S.OutputMode switch
        {
            1 => Loc.F("quick.saveSub", Runner.SubFolder),
            2 when Directory.Exists(S.CustomDir) => Loc.F("quick.saveDir", Ui.Short(S.CustomDir)),
            _ => Loc.T("quick.saveBeside")
        }, 12, "Dim", margin: new Thickness(1, 12, 0, 0)));
    }

    Control FileCard()
    {
        var first = _items[0];
        var (gl, c) = Look.Of(first.Kind, first.Ext);
        var img = new Image { Stretch = Stretch.UniformToFill, Source = first.Thumb };
        first.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Item.Thumb)) Dispatcher.UIThread.Post(() => img.Source = first.Thumb); };
        Thumbs.Request(first);
        var box = new Panel { Width = 52, Height = 52, Children = { new Border { CornerRadius = new CornerRadius(10), Background = Look.Tint(c, 0x30), ClipToBounds = true, Child = new Panel { Children = { Ui.Icon(gl, 23, c), img } } } } };
        if (_items.Count > 1)
            box.Children.Add(new Border { Background = Ui.Res("GradH"), CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -4, -4),
                Child = new TextBlock { Text = _items.Count.ToString(), Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeight.SemiBold } });
        var name = Ui.Text(_items.Count == 1 ? first.Name : Loc.F("list.count", _items.Count), 14, bold: true);
        Ui.Tip(name, string.Join("\n", _items.Take(30).Select(i => i.Name)) + (_items.Count > 30 ? "\n…" : ""));
        _detail = Ui.Text(Summary(), 12, "Sub", margin: new Thickness(0, 3, 0, 0));
        var sp = Ui.Col(0, name, _detail); sp.VerticalAlignment = VerticalAlignment.Center; sp.Margin = new Thickness(14, 0, 0, 0);
        return Ui.Grid("Auto,*", "Auto", (box, 0, 0), (sp, 1, 0));
    }

    // ---------------- conversion ----------------
    public async void Start(Target t)
    {
        if (_busy) return;
        _busy = true;
        S.LastTarget[Batch.GroupKey(_items[0])] = t.Id; S.Save();
        foreach (var it in _items) { it.Reset(); it.Target = t; }

        _body.Children.Clear();
        _body.Children.Add(FileCard());
        var arrow = Ui.Icon("\uE72A", 14, Ui.Res("Dim"));
        var row = Ui.Row(10, arrow, new Border { Background = Look.Tint(Look.Of(t).color, 0x40), CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6, 12, 6), Child = Ui.TileContent(t) }); row.Margin = new Thickness(2, 18, 0, 10);
        _body.Children.Add(row);
        var fill = new Border { CornerRadius = new CornerRadius(3), Background = Ui.Res("GradH"), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var bar = new Panel { Height = 6, Children = { new Border { CornerRadius = new CornerRadius(3), Background = Ui.Res("Line") }, fill } };
        _body.Children.Add(bar);
        var status = Ui.Text(Loc.T("state.starting"), 13, "Sub");
        Button cancel = null; cancel = Ui.Button(null, Loc.T("go.stop"), () => { _cts?.Cancel(); cancel.IsEnabled = false; });
        var foot = Ui.Grid("*,Auto", "Auto", (status, 0, 0), (cancel, 1, 0)); foot.Margin = new Thickness(0, 10, 0, 0);
        _body.Children.Add(foot);

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var sw = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            var (p, done) = Batch.Progress(_items);
            fill.Width = bar.Bounds.Width * p;
            double el = sw.Elapsed.TotalSeconds;
            var msg = _items.Count == 1 && _items[0].IsRunning ? _items[0].Message : null;
            status.Text = (_items.Count > 1 ? $"{done} / {_items.Count}  ·  " : "") + $"{Fmt.Pct(p)}  ·  {Fmt.Time(el)}{Batch.Eta(p, el)}" + (msg != null ? "  ·  " + msg : "");
        };
        timer.Start();
        try { await App.Track(Batch.RunAll(_runner, _items, ct)); }
        catch (Exception e) { Ff.Log("quick: " + e); }
        timer.Stop();
        bool cancelled = ct.IsCancellationRequested;
        _busy = false; _finished = true;
        if (_background)
        {
            // the user closed the window: the notification is the only feedback
            if (!cancelled) Notice.Show(NoticeInfo.From(_items));
            Close();
            return;
        }
        Finished(cancelled, sw.Elapsed.TotalSeconds);
        if (!IsActive && !cancelled) { MacNative.DockBounce(); Notice.Show(NoticeInfo.From(_items)); }
    }

    void Finished(bool cancelled, double sec)
    {
        _body.Children.Clear();
        _body.Children.Add(FileCard());
        int ok = _items.Count(i => i.IsDone), bad = _items.Count(i => i.State == State.Error);
        var outs = Batch.Outputs(_items);

        var sp = new StackPanel();
        var box = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12), Margin = new Thickness(0, 16, 0, 0), Child = sp, Background = cancelled ? Ui.Res("Card") : Ui.Hex(ok > 0 ? "#2234D399" : "#22FF3D63") };
        TextBlock Left(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Left; return t; }
        if (cancelled) sp.Children.Add(Left(Ui.Text(Loc.T("quick.stopped"), 13, bold: true)));
        else if (ok > 0)
        {
            sp.Children.Add(Ui.Row(10, Ui.Icon("\uE73E", 17, Ui.Res("Green")), Ui.Text(ok == 1 && _items.Count == 1 ? Loc.T("quick.readyOne") : bad > 0 ? Loc.F("toast.doneErrors", ok, bad) : Loc.F("toast.doneMany", ok), 15, bold: true)));
            long before = _items.Where(i => i.IsDone && i.OutputFolder == null).Sum(i => i.Size), after = _items.Where(i => i.IsDone).Sum(i => i.OutSize);
            string res = outs.Count == 1 ? Path.GetFileName(outs[0]) + "  ·  " + Fmt.Bytes(after) : Fmt.Bytes(after);
            if (before > 0 && after > 0 && Math.Abs(after / (double)before - 1) >= 0.01)
                res += "  ·  " + (after < before ? Loc.F("quick.smaller", Fmt.Pct(1 - after / (double)before)) : Loc.F("quick.bigger", Fmt.Pct(after / (double)before - 1)));
            sp.Children.Add(Ui.Text(res + $"  ·  {Fmt.Time(sec)}", 13, "Sub", margin: new Thickness(27, 4, 0, 0)));
        }
        foreach (var e in _items.Where(i => i.State == State.Error).Take(4))
        {
            var t = Ui.Text((_items.Count > 1 ? e.Name + ": " : "") + e.Message, 13, margin: new Thickness(ok > 0 ? 27 : 0, ok > 0 ? 6 : 2, 0, 2), wrap: true); t.Foreground = Ui.Hex("#FF8FA3"); sp.Children.Add(t);
        }
        _body.Children.Add(box);

        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        void B(string text, string glyph, bool primary, Action a) { var b = Ui.Button(glyph, text, a, primary ? "primary" : "", glyphSize: 13); b.Margin = new Thickness(0, 0, 8, 8); b.Padding = new Thickness(14, 8); buttons.Children.Add(b); }
        if (outs.Count == 1) B(Loc.T("quick.open"), "\uE8E5", true, () => { Runner.Open(outs[0]); Close(); });
        if (outs.Count > 0) B(Loc.T("quick.showInFolder"), "\uE838", outs.Count > 1, () => { Runner.OpenFolder(outs[0]); Close(); });
        B(Loc.T("quick.otherFormat"), "\uE72C", false, Build);
        _body.Children.Add(buttons);
        if (ok > 0 && S.Sound) Files.Ding();
    }

    void OpenFull()
    {
        App.ShowMain(_items.Select(i => i.Path).ToList());
        if (!_busy) Close();
    }

    /// <summary>Quitting the app: stop and close for real.</summary>
    public void ForceClose() { _background = true; _cts?.Cancel(); Close(); }
}
