using System.Diagnostics;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Alchemy;

/// <summary>
/// Right-click in Explorer → "Convert with Alchemy": a small window showing only the formats that fit the file.
/// Clicking a format starts the conversion immediately.
/// </summary>
public sealed partial class QuickWindow : Window
{
    const string MutexName = AppPaths.Id + ".Quick";
    public const string PipeName = AppPaths.Id + ".QuickFiles";
    readonly List<Item> _items = new();
    readonly StackPanel _body = new();
    readonly Runner _runner;
    CancellationTokenSource _cts;
    bool _busy;
    bool _background;   // window closed during conversion; finish quietly and notify
    Settings S => Program.S;

    // ---------------- single window: several selected files are collected in one window ----------------
    static Mutex _mutex;
    public static bool Launch(Application app, string[] files)
    {
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try
            {
                using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                c.Connect(4000);
                using var w = new StreamWriter(c);
                foreach (var f in files) w.WriteLine(Path.GetFullPath(f));
            }
            catch { }
            return false;
        }
        Program.S = Settings.Load();
        Loc.Init(Program.S.Language);
        Settings.NoSave = true;   // so the quick window does not overwrite the main app's settings
        var win = new QuickWindow();
        app.MainWindow = win;
        win.Add(files);
        win.StartPipe();
        // Explorer sends multiple files one by one: collect for a short time, then show
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += (_, _) => { t.Stop(); win.Build(); win.ShowNearMouse(); };
        t.Start();
        Ff.Warm();
        if (!Ff.Available) FfmpegSetup.Ensure();
        return true;
    }

    void StartPipe()
    {
        new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1);
                    s.WaitForConnection();
                    using var r = new StreamReader(s);
                    var list = new List<string>();
                    string line;
                    while ((line = r.ReadLine()) != null) list.Add(line);
                    if (list.Contains(App.QuitCommand))
                    {
                        // installer: stop any conversion and close for real (no background mode)
                        Dispatcher.BeginInvoke(() => { _cts?.Cancel(); _busy = false; _background = true; Notice.CloseAll(); Close(); });
                        continue;
                    }
                    Dispatcher.BeginInvoke(() => { if (!_busy) { Add(list); if (IsVisible) Build(); } });
                }
                catch { Thread.Sleep(200); }
            }
        }) { IsBackground = true }.Start();
    }

    QuickWindow()
    {
        _runner = new Runner(Program.S);
        Title = AppPaths.Name;
        Icon = Brand.WindowIcon;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Height;
        Width = 500;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 13;
        Foreground = Br("Text");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        ShowActivated = true;

        var card = new Border
        {
            Background = Br("Panel"), CornerRadius = new CornerRadius(16), BorderBrush = (Brush)new BrushConverter().ConvertFromString("#2E3448"),
            BorderThickness = new Thickness(1), Margin = new Thickness(18), Padding = new Thickness(20, 14, 20, 18),
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.55 },
        };
        var root = new StackPanel();
        // title
        var head = new Grid { Margin = new Thickness(0, 0, 0, 12), Background = Brushes.Transparent };
        head.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        var logo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        logo.Children.Add(new ContentControl { Content = MainWindow.IconViewbox(), Width = 22, Height = 22 });
        logo.Children.Add(new TextBlock { Text = AppPaths.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, Margin = new Thickness(8, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center });
        head.Children.Add(logo);
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var full = IconButton("\uE740", Loc.T("quick.openFull.tip"));
        full.Click += (_, _) => OpenFull();
        var close = IconButton("\uE8BB", Loc.T("quick.close.tip"));
        close.FontSize = 11;
        close.Click += (_, _) => Close();
        right.Children.Add(full); right.Children.Add(close);
        head.Children.Add(right);
        root.Children.Add(head);
        root.Children.Add(_body);
        card.Child = root;
        Content = card;

        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        // closing while converting: keep working in the background, the corner notification reports the result
        Closing += (_, e) =>
        {
            if (!_busy || _background) return;
            e.Cancel = true;
            _background = true;
            Hide();
        };
    }

    Brush Br(string k) => (Brush)Application.Current.FindResource(k);
    FontFamily Icons => (FontFamily)Application.Current.FindResource("Icons");

    Button IconButton(string glyph, string tip) =>
        new() { Style = (Style)Application.Current.FindResource("IconBtn"), Content = glyph, ToolTip = tip, Width = 32, Height = 30 };

    void ShowNearMouse()
    {
        Show();
        UpdateLayout();
        var p = GetCursorPos(out var pt) ? new Point(pt.X, pt.Y) : new Point(SystemParameters.PrimaryScreenWidth / 2, SystemParameters.PrimaryScreenHeight / 2);
        var src = PresentationSource.FromVisual(this);
        double k = src?.CompositionTarget?.TransformFromDevice.M11 ?? 1;
        double x = p.X * k - 60, y = p.Y * k - 40;
        var wa = SystemParameters.WorkArea;
        Left = Math.Clamp(x, wa.Left, Math.Max(wa.Left, wa.Right - ActualWidth));
        Top = Math.Clamp(y, wa.Top, Math.Max(wa.Top, wa.Bottom - ActualHeight));
        Activate();
        Topmost = true; Topmost = false;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    struct POINT { public int X, Y; }

    void Add(IEnumerable<string> files)
    {
        foreach (var f0 in files)
        {
            string f;
            try { f = Path.GetFullPath(f0); } catch { continue; }
            if (Directory.Exists(f))
            {
                foreach (var x in Directory.EnumerateFiles(f, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                    AddOne(x);
            }
            else AddOne(f);
        }
    }

    void AddOne(string f)
    {
        if (!File.Exists(f) || _items.Any(i => i.Path.Equals(f, StringComparison.OrdinalIgnoreCase))) return;
        var k = Formats.KindOf(f);
        if (k == Kind.Unknown) return;
        var it = new Item { Path = f, Size = new FileInfo(f).Length, Kind = k, Opt = S.Last.Clone() };
        it.Opt.TrimStart = it.Opt.TrimEnd = 0;
        _items.Add(it);
        if (k is Kind.Video or Kind.Audio or Kind.Anim)
            Task.Run(() =>
            {
                var info = Ff.Info(f);
                Dispatcher.BeginInvoke(() =>
                {
                    if (info != null && it.Kind == Kind.Anim && info.Frames == 1) it.Kind = Kind.Image;
                    if (info != null && it.Kind == Kind.Video && !info.HasVideo && info.HasAudio) { it.Kind = Kind.Audio; if (!_busy) Build(); }
                    it.Info = info;
                    if (!_busy && _detail != null) _detail.Text = Summary();
                });
            });
    }

    // ---------------- selection screen ----------------
    TextBlock _detail;
    bool _showAll;
    static readonly HashSet<string> Popular = ["mp4", "mp4-hevc", "gif", "mp3", "m4a", "wav", "flac", "thumb", "audio-video", "png", "jpg", "webp", "pdf", "ico"];

    string Summary()
    {
        if (_items.Count == 1) return _items[0].Details;
        var kinds = _items.GroupBy(i => Loc.Lower(Formats.KindName(i.Kind))).Select(g => $"{g.Count()} {g.Key}");
        return string.Join(", ", kinds) + "  ·  " + Fmt.Bytes(_items.Sum(i => i.Size));
    }

    /// <summary>Targets common to all files.</summary>
    List<Target> Common()
    {
        List<Target> res = null;
        foreach (var g in _items.GroupBy(MainWindow.GroupKey))
        {
            var f = g.First();
            var l = Formats.TargetsFor(f.Kind, f.Ext, OfficeEngine.Any, 1).Where(t => !Formats.MergeOnly(t)).ToList();
            res = res == null ? l : res.Where(t => l.Contains(t)).ToList();
        }
        return res ?? [];
    }

    void Build()
    {
        _body.Children.Clear();
        if (_items.Count == 0)
        {
            _body.Children.Add(new TextBlock { Text = Loc.T("panel.cannotConvert"), Foreground = Br("Sub"), Margin = new Thickness(0, 4, 0, 8) });
            return;
        }
        _body.Children.Add(FileCard());

        var targets = Common();
        if (targets.Count == 0)
        {
            _body.Children.Add(new TextBlock { Text = Loc.T("quick.noCommon"), Foreground = Br("Sub"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 10) });
            var b = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = Loc.T("quick.openFull"), HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => OpenFull();
            _body.Children.Add(b);
            return;
        }

        _body.Children.Add(new TextBlock { Text = Loc.T("panel.title"), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 10) });
        var lastId = S.LastTarget.TryGetValue(MainWindow.GroupKey(_items[0]), out var id) ? id : null;
        // most used first; the rest via "All formats"
        var popular = targets.Where(t => Popular.Contains(t.Id) || t.Id == lastId).ToList();
        bool collapse = !_showAll && targets.Count > 10 && popular.Count >= 3;
        var shown = collapse ? popular : targets;
        foreach (var grp in shown.GroupBy(t => t.Group))
        {
            if (shown.Select(t => t.Group).Distinct().Count() > 1)
                _body.Children.Add(new TextBlock
                {
                    Text = Loc.Upper(Formats.GroupName(grp.Key)),
                    FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Br("Dim"), Margin = new Thickness(1, 2, 0, 6)
                });
            var wrap = new WrapPanel();
            foreach (var t in grp)
            {
                var tile = new ToggleButton { Style = (Style)Application.Current.FindResource("Tile"), Content = MainWindow.TileContent(t), ToolTip = t.Hint };
                if (t.Id == lastId) { tile.BorderBrush = Br("Blue"); tile.ToolTip = t.Hint + "\n" + Loc.T("quick.lastUsed"); }
                tile.Click += (_, _) => Start(t);
                wrap.Children.Add(tile);
            }
            _body.Children.Add(wrap);
        }
        if (collapse)
        {
            var more = new Button { Style = (Style)Application.Current.FindResource("Btn"), HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 2, 0, 0) };
            var msp = new StackPanel { Orientation = Orientation.Horizontal };
            msp.Children.Add(new TextBlock { Text = "\uE70D", FontFamily = Icons, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            msp.Children.Add(new TextBlock { Text = Loc.F("quick.allFormats", targets.Count) });
            more.Content = msp;
            more.Click += (_, _) => { _showAll = true; Build(); };
            _body.Children.Add(more);
        }

        if (targets.Any(t => t.UsesQuality))
        {
            var seg = new Border { Background = Br("Card"), CornerRadius = new CornerRadius(9), BorderBrush = Br("Line"), BorderThickness = new Thickness(1), Margin = new Thickness(0, 10, 0, 0) };
            var ug = new UniformGrid { Rows = 1 };
            string[] names = [Loc.T("quick.q0"), Loc.T("opt.q1"), Loc.T("quick.q2"), Loc.T("opt.q3")];
            for (int i = 0; i < 4; i++)
            {
                int v = i;
                var rb = new RadioButton { Style = (Style)Application.Current.FindResource("Seg"), Content = names[i], GroupName = "q", IsChecked = _items[0].Opt.Quality == i };
                rb.Checked += (_, _) => { foreach (var it in _items) it.Opt.Quality = v; };
                ug.Children.Add(rb);
            }
            seg.Child = ug;
            _body.Children.Add(seg);
        }
        _body.Children.Add(new TextBlock
        {
            Text = S.OutputMode switch
            {
                1 => Loc.F("quick.saveSub", Runner.SubFolder),
                2 when Directory.Exists(S.CustomDir) => Loc.F("quick.saveDir", S.CustomDir),
                _ => Loc.T("quick.saveBeside")
            },
            Foreground = Br("Dim"), FontSize = 11.5, Margin = new Thickness(1, 12, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis
        });
    }

    FrameworkElement FileCard()
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        var first = _items[0];
        var (gl, c) = Look.Of(first.Kind, first.Ext);
        var thumbBox = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(10), Background = Look.Tint(c, 0x30), ClipToBounds = true };
        var tg = new Grid();
        tg.Children.Add(new TextBlock { Text = gl, FontFamily = Icons, Foreground = c, FontSize = 21, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        var img = new Border { CornerRadius = new CornerRadius(10) };
        tg.Children.Add(img);
        thumbBox.Child = tg;
        Thumbs.Request(first.Path, 104, 48, true, pic =>
        {
            if (pic.IsIcon && first.Kind is not (Kind.Word or Kind.Sheet or Kind.Slides or Kind.Pdf)) return;
            img.Background = new ImageBrush(pic.Image) { Stretch = pic.IsIcon ? Stretch.Uniform : Stretch.UniformToFill };
        });
        if (_items.Count > 1)
        {
            var badge = new Border { Background = Br("GradH"), CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 1, 6, 1), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -4, -4) };
            badge.Child = new TextBlock { Text = _items.Count.ToString(), Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold };
            var host = new Grid();
            host.Children.Add(thumbBox); host.Children.Add(badge);
            g.Children.Add(host);
        }
        else g.Children.Add(thumbBox);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        sp.Children.Add(new TextBlock
        {
            Text = _items.Count == 1 ? first.Name : Loc.F("list.count", _items.Count),
            FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = string.Join("\n", _items.Take(30).Select(i => i.Name)) + (_items.Count > 30 ? "\n…" : "")
        });
        _detail = new TextBlock { Text = Summary(), Foreground = Br("Sub"), FontSize = 12, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        sp.Children.Add(_detail);
        Grid.SetColumn(sp, 1);
        g.Children.Add(sp);
        return g;
    }

    // ---------------- conversion ----------------
    ProgressBar _bar;
    TextBlock _status;

    async void Start(Target t)
    {
        if (_busy) return;
        _busy = true;
        S.LastTarget[MainWindow.GroupKey(_items[0])] = t.Id;
        foreach (var it in _items) { it.Reset(); it.Target = t; }

        _body.Children.Clear();
        _body.Children.Add(FileCard());
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 18, 0, 10) };
        row.Children.Add(new TextBlock { Text = "\uE72A", FontFamily = Icons, Foreground = Br("Dim"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 10, 0) });
        row.Children.Add(new Border { Background = Look.Tint(Look.Of(t).color, 0x40), CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 6, 12, 6), Child = MainWindow.TileContent(t) });
        _body.Children.Add(row);
        _bar = new ProgressBar { Height = 6, Maximum = 1, Foreground = Br("GradH"), Background = Br("Line"), BorderThickness = new Thickness(0) };
        _bar.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
            "<ControlTemplate TargetType='ProgressBar' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
            "<Grid><Border x:Name='PART_Track' CornerRadius='3' Background='{TemplateBinding Background}' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'/>" +
            "<Border x:Name='PART_Indicator' HorizontalAlignment='Left' CornerRadius='3' Background='{TemplateBinding Foreground}' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'/></Grid></ControlTemplate>");
        _body.Children.Add(_bar);
        var foot = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        _status = new TextBlock { Text = Loc.T("state.starting"), Foreground = Br("Sub"), VerticalAlignment = VerticalAlignment.Center };
        foot.Children.Add(_status);
        var cancel = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = Loc.T("go.stop"), HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 5, 12, 5) };
        cancel.Click += (_, _) => { _cts?.Cancel(); cancel.IsEnabled = false; };
        foot.Children.Add(cancel);
        _body.Children.Add(foot);

        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        var sw = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        timer.Tick += (_, _) =>
        {
            double p = _items.Average(i => i.State is State.Done or State.Error or State.Cancelled ? 1 : i.Progress);
            _bar.Value = p;
            int done = _items.Count(i => i.State is State.Done or State.Error);
            double el = sw.Elapsed.TotalSeconds;
            string eta = p > 0.03 && el > 3 ? "  ·  " + Loc.F("status.eta", Fmt.Time(el / p - el)) : "";
            var msg = _items.FirstOrDefault(i => i.IsRunning)?.Message;
            if (FfmpegSetup.Busy && p <= 0) { _status.Text = FfmpegSetup.StatusText; return; }
            _status.Text = (_items.Count > 1 ? $"{done} / {_items.Count}  ·  " : "") + $"{Fmt.Pct(p)}  ·  {Fmt.Time(el)}{eta}" + (msg != null && _items.Count == 1 ? "  ·  " + msg : "");
        };
        timer.Start();

        var (heavy, light) = _runner.Slots();
        var semH = new SemaphoreSlim(heavy); var semL = new SemaphoreSlim(light);
        var mem = new MemoryGate(Runner.LightBudgetMb(Runner.FreeRamMb()));
        await Task.WhenAll(_items.Select(async it =>
        {
            bool isHeavy = Runner.IsHeavy(it);
            var sem = isHeavy ? semH : semL;
            try { await sem.WaitAsync(ct); } catch { it.State = State.Cancelled; return; }
            IDisposable lease = null;
            try
            {
                if (!isHeavy) lease = await mem.EnterAsync(Runner.EstimateMb(it), ct);
                it.State = State.Running;
                await Task.Run(() => _runner.Run(it, ct));
                it.Progress = 1; it.State = State.Done;
            }
            catch (Exception) when (ct.IsCancellationRequested) { it.State = State.Cancelled; }
            catch (UserError e) { it.Message = e.Message; it.State = State.Error; }
            catch (Exception e) { Ff.Log("quick: " + e); it.Message = e.Message.Length > 120 ? e.Message[..120] + "…" : e.Message; it.State = State.Error; }
            finally { lease?.Dispose(); sem.Release(); }
        }));
        timer.Stop();
        _busy = false;
        if (_background)
        {
            // the user closed the window: the notification is the only feedback
            Notice n = null;
            try { n = ct.IsCancellationRequested ? null : Notice.Show(NoticeInfo.From(_items)); }
            catch (Exception e) { Ff.Log("quick: notification failed: " + e); }
            Ff.Log($"quick: finished in the background, notification {(n != null ? "shown" : "not shown")}");
            if (n == null) { try { Close(); } catch (InvalidOperationException) { } }
            else n.Closed += (_, _) => Close();
            return;
        }
        Finished(t, ct.IsCancellationRequested, sw.Elapsed.TotalSeconds);
        if (!IsActive && !ct.IsCancellationRequested) Notice.Show(NoticeInfo.From(_items));
    }

    void Finished(Target t, bool cancelled, double sec)
    {
        _body.Children.Clear();
        _body.Children.Add(FileCard());
        int ok = _items.Count(i => i.IsDone), bad = _items.Count(i => i.State == State.Error);
        var outs = _items.Where(i => i.IsDone).SelectMany(i => i.OutputFolder != null ? (IEnumerable<string>)[i.OutputFolder] : i.Outputs).Distinct().ToList();

        var box = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 16, 0, 0) };
        var sp = new StackPanel();
        box.Child = sp;
        if (cancelled)
        {
            box.Background = Br("Card");
            sp.Children.Add(new TextBlock { Text = Loc.T("quick.stopped"), FontWeight = FontWeights.SemiBold });
        }
        else if (ok > 0)
        {
            box.Background = Look.Tint((SolidColorBrush)Br("Green"), 0x22);
            var h = new StackPanel { Orientation = Orientation.Horizontal };
            h.Children.Add(new TextBlock { Text = "\uE73E", FontFamily = Icons, Foreground = Br("Green"), FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
            h.Children.Add(new TextBlock { Text = ok == 1 && _items.Count == 1 ? Loc.T("quick.readyOne") : (bad > 0 ? Loc.F("toast.doneErrors", ok, bad) : Loc.F("toast.doneMany", ok)), FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(h);
            long before = _items.Where(i => i.IsDone && i.OutputFolder == null).Sum(i => i.Size);
            long after = _items.Where(i => i.IsDone).Sum(i => i.OutSize);
            string res = outs.Count == 1 ? Path.GetFileName(outs[0]) + "  ·  " + Fmt.Bytes(after) : Fmt.Bytes(after);
            if (before > 0 && after > 0 && Math.Abs(after / (double)before - 1) >= 0.01)
                res += "  ·  " + (after < before ? Loc.F("quick.smaller", Fmt.Pct(1 - after / (double)before)) : Loc.F("quick.bigger", Fmt.Pct(after / (double)before - 1)));
            sp.Children.Add(new TextBlock { Text = res + $"  ·  {Fmt.Time(sec)}", Foreground = Br("Sub"), Margin = new Thickness(26, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        }
        if (bad > 0)
        {
            if (ok == 0) box.Background = Look.Tint((SolidColorBrush)Br("Red"), 0x22);
            foreach (var e in _items.Where(i => i.State == State.Error).Take(4))
                sp.Children.Add(new TextBlock { Text = (_items.Count > 1 ? e.Name + ": " : "") + e.Message, Foreground = (Brush)new BrushConverter().ConvertFromString("#FF8FA3"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(ok > 0 ? 26 : 0, 6, 0, 0) });
        }
        _body.Children.Add(box);

        var buttons = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        Button B(string text, string glyph, bool primary, Action a)
        {
            var sp2 = new StackPanel { Orientation = Orientation.Horizontal };
            sp2.Children.Add(new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            sp2.Children.Add(new TextBlock { Text = text });
            var b = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = sp2, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(14, 8, 14, 8) };
            if (primary) { b.Background = Br("GradH"); b.BorderBrush = Brushes.Transparent; b.Foreground = Brushes.White; }
            b.Click += (_, _) => a();
            buttons.Children.Add(b);
            return b;
        }
        if (outs.Count > 0)
        {
            if (outs.Count == 1) B(Loc.T("quick.open"), "\uE8E5", true, () => { Runner.Open(outs[0]); Close(); });
            B(Loc.T("quick.showInFolder"), "\uE838", outs.Count > 1, () => { Runner.OpenFolder(outs[0]); Close(); });
        }
        B(Loc.T("quick.otherFormat"), "\uE72C", false, Build);
        _body.Children.Add(buttons);
        if (ok > 0 && S.Sound) System.Media.SystemSounds.Asterisk.Play();
        // do not steal focus at the end: the corner notification covers the "working elsewhere" case
    }

    void OpenFull()
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
            foreach (var it in _items) psi.ArgumentList.Add(it.Path);
            Process.Start(psi);
        }
        catch { }
        if (!_busy) Close();
    }
}
