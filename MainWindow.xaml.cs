using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Alchemy;

public partial class MainWindow : Window
{
    public readonly ObservableCollection<Item> Items = new();
    Settings S => Program.S;
    readonly Runner _runner;
    CancellationTokenSource _cts;
    bool _running;
    List<Item> _batch = new();
    readonly Stopwatch _clock = new();
    readonly DispatcherTimer _tick;
    readonly DispatcherTimer _panelDelay;

    public MainWindow()
    {
        InitializeComponent();
        _runner = new Runner(S);
        List.ItemsSource = Items;
        Icon = Brand.WindowIcon;
        LogoHost.Content = IconViewbox();
        EmptyLogo.Content = IconViewbox();

        Width = Math.Max(MinWidth, S.W); Height = Math.Max(MinHeight, S.H);
        if (S.Maximized) WindowState = WindowState.Maximized;

        BtnMin.Click += (_, _) => WindowState = WindowState.Minimized;
        BtnMax.Click += (_, _) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        BtnClose.Click += (_, _) => Close();
        StateChanged += (_, _) =>
        {
            BtnMax.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        };

        BtnAddFiles.Click += (_, _) => PickFiles();
        BtnEmptyFiles.Click += (_, _) => PickFiles();
        BtnAddFolder.Click += (_, _) => PickFolder();
        BtnEmptyFolder.Click += (_, _) => PickFolder();
        BtnSelectAll.Click += (_, _) => { List.SelectAll(); List.Focus(); };
        BtnClearDone.Click += (_, _) => { foreach (var it in Items.Where(i => i.IsDone).ToList()) Items.Remove(it); Refresh(); };
        BtnClearAll.Click += (_, _) => { if (_running) return; Items.Clear(); Refresh(); };
        BtnGo.Click += (_, _) => Go();
        BtnSettings.Click += (_, _) => ShowSettings();
        BtnHelp.Click += (_, _) => ShowHelp();
        BtnOpenOut.Click += (_, _) => OpenOutFolder();

        List.SelectionChanged += (_, _) => { _panelDelay.Stop(); _panelDelay.Start(); };
        List.MouseDoubleClick += (_, e) =>
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is not Item it) return;
            if (it.IsDone && it.Outputs.Count > 0) Runner.Open(it.OutputFolder ?? it.Outputs[0]);
            else Runner.Open(it.Path);
        };
        List.ContextMenuOpening += RowMenu;
        List.ContextMenu = new ContextMenu();
        List.PreviewMouseLeftButtonDown += (_, e) =>
        {
            // clicking empty space clears the selection (the panel goes back to the whole list)
            if (e.OriginalSource is ScrollViewer || (e.OriginalSource as FrameworkElement)?.TemplatedParent is ScrollViewer) List.UnselectAll();
        };

        Drop += OnDrop;
        DragEnter += (_, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) DropHint.Visibility = Visibility.Visible; };
        DragLeave += (_, e) => { var p = e.GetPosition(this); if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth || p.Y >= ActualHeight) DropHint.Visibility = Visibility.Collapsed; };
        PreviewKeyDown += OnKey;
        Closing += (_, e) =>
        {
            if (_running && !_quitting && MessageBox.Show(this, Loc.T("main.closeRunning"), AppPaths.Name, MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            { e.Cancel = true; return; }
            _cts?.Cancel();
            S.Maximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal) { S.W = Width; S.H = Height; }
            S.Save();
        };

        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => UpdateProgress();
        _panelDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _panelDelay.Tick += (_, _) => { _panelDelay.Stop(); BuildPanel(); };

        BuildOutCombo();
        BuildEmptyKinds();
        Refresh();
        BuildPanel();
        Loaded += (_, _) => UpdateEngineText();
        FfmpegSetup.Changed += OnFfmpegChanged;
        Closed += (_, _) => FfmpegSetup.Changed -= OnFfmpegChanged;
    }

    // ================= ffmpeg status =================
    void OnFfmpegChanged(bool finished) => Dispatcher.BeginInvoke(() =>
    {
        if (!finished) { if (FfmpegSetup.Busy) TxtEngine.Text = FfmpegSetup.StatusText; return; }
        if (Ff.Available)
        {
            ShowToast(Loc.T("ffmpeg.ready.toast"), kind: ToastKind.Success);
            // duration/resolution info for media added before ffmpeg arrived
            var missing = Items.Where(i => i.Info == null && i.Kind is Kind.Video or Kind.Audio or Kind.Anim).ToList();
            if (missing.Count > 0) LoadInfo(missing);
        }
        else ShowFfmpegError();
        UpdateEngineText();
    });

    void ShowFfmpegError() =>
        ShowToast(FfmpegSetup.LastError ?? Loc.T("ffmpeg.missing"), Loc.T("ffmpeg.retry"), () => FfmpegSetup.Ensure(force: true), ToastKind.Error);

    void UpdateEngineText() => Task.Run(() =>
    {
        if (FfmpegSetup.Busy) { Dispatcher.BeginInvoke(() => TxtEngine.Text = FfmpegSetup.StatusText); return; }
        bool ok = Ff.Available, gpu = ok && Ff.Nvenc;
        Dispatcher.BeginInvoke(() =>
        {
            if (FfmpegSetup.Busy) return;
            TxtEngine.Text = Loc.T(ok ? "engine.ffmpegReady" : "engine.ffmpegMissing") +
                (gpu ? "  ·  " + Loc.T("engine.nvidia") : "") + (OfficeEngine.Any ? "  ·  " + Loc.T("engine.office") : "");
        });
    });

    public static FrameworkElement IconViewbox() => Brand.LogoImage();

    bool _quitting;
    /// <summary>Close at once without questions (the installer is updating or uninstalling).</summary>
    public void QuitNow()
    {
        _quitting = true;
        _cts?.Cancel();
        Notice.CloseAll();
        Close();
    }

    public void BringToFront()
    {
        if (WindowState == WindowState.Minimized) WindowState = S.Maximized ? WindowState.Maximized : WindowState.Normal;
        Activate(); Topmost = true; Topmost = false; Focus();
    }

    // ================= adding files =================
    void PickFiles()
    {
        var d = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = Loc.T("dlg.pickFiles") };
        if (d.ShowDialog(this) == true) AddPaths(d.FileNames);
    }

    void PickFolder()
    {
        var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("dlg.pickFolder"), Multiselect = true };
        if (d.ShowDialog(this) == true) AddPaths(d.FolderNames);
    }

    void OnDrop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) AddPaths(paths);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (e.Key == Key.Delete && List.IsKeyboardFocusWithin) { RemoveSelected(); e.Handled = true; }
        else if (ctrl && e.Key == Key.O) { PickFiles(); e.Handled = true; }
        else if (ctrl && e.Key == Key.V) { Paste(); e.Handled = true; }
        else if (ctrl && e.Key == Key.A) { List.SelectAll(); List.Focus(); e.Handled = true; }
        else if (e.Key == Key.Enter && !_running) { Go(); e.Handled = true; }
        else if (e.Key == Key.Escape) { if (_running) return; List.UnselectAll(); e.Handled = true; }
    }

    void Paste()
    {
        try
        {
            if (Clipboard.ContainsFileDropList()) { AddPaths(Clipboard.GetFileDropList().Cast<string>()); return; }
            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img == null) return;
                var dir = Path.Combine(AppPaths.TempRoot, "clipboard");
                Directory.CreateDirectory(dir);
                var p = Path.Combine(dir, Loc.F("name.clipboard", DateTime.Now) + ".png");
                using (var sk = ImageEngine.FromWpf(img))
                {
                    // clipboard images often report transparency wrongly: treat as opaque
                    using var flat = new SkiaSharp.SKBitmap(new SkiaSharp.SKImageInfo(sk.Width, sk.Height, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque));
                    using (var c = new SkiaSharp.SKCanvas(flat)) { c.Clear(SkiaSharp.SKColors.White); c.DrawBitmap(sk, 0, 0); }
                    ImageEngine.Write(flat, SkiaSharp.SKEncodedImageFormat.Png, 100, p);
                }
                AddPaths([p]);
                if (S.OutputMode == 0) ShowToast(Loc.T("toast.clipboardAdded"));
            }
        }
        catch (Exception ex) { Ff.Log("paste: " + ex.Message); }
    }

    /// <summary>Adds files and folders to the list (folders are scanned with their subfolders).</summary>
    public async void AddPaths(IEnumerable<string> paths)
    {
        var input = paths.Select(p => { try { return Path.GetFullPath(p); } catch { return p; } }).ToList();
        var known = new HashSet<string>(Items.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        int skipped = 0;
        var found = await Task.Run(() =>
        {
            var res = new List<(string path, long size, Kind kind)>();
            void Consider(string f)
            {
                // skip half-written outputs; ".simya-yaziliyor." is the marker the old Simya build used
                if (f.Contains(Runner.WritingMark) || f.Contains(".simya-yaziliyor.")) return;
                var k = Formats.KindOf(f);
                if (k == Kind.Unknown) { skipped++; return; }
                if (k is Kind.Word or Kind.Slides && !OfficeEngine.Any) { skipped++; return; }
                if (known.Contains(f)) return;
                long size = 0;
                try { size = new FileInfo(f).Length; } catch { }
                res.Add((f, size, k));
                known.Add(f);
            }
            foreach (var p in input)
            {
                try
                {
                    if (Directory.Exists(p))
                    {
                        var opt = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System };
                        foreach (var f in Directory.EnumerateFiles(p, "*", opt).OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) Consider(f);
                    }
                    else if (File.Exists(p)) Consider(p);
                }
                catch { }
            }
            return res;
        });

        var added = new List<Item>();
        foreach (var (path, size, kind0) in found)
        {
            var it = new Item { Path = path, Size = size, Kind = kind0, Opt = S.Last.Clone() };
            it.Opt.TrimStart = 0; it.Opt.TrimEnd = 0;   // trimming is per file, not remembered
            it.Target = DefaultTarget(it);
            Items.Add(it);
            added.Add(it);
        }
        if (added.Count > 0)
        {
            Refresh();
            LoadInfo(added);
            if (Items.Count == added.Count) BuildPanel();
            else { List.SelectedItems.Clear(); foreach (var a in added) List.SelectedItems.Add(a); }
            List.ScrollIntoView(added[0]);
        }
        if (skipped > 0) ShowToast(added.Count > 0 ? Loc.F("toast.addedSkipped", added.Count, skipped) : Loc.F("toast.unsupported", skipped), kind: ToastKind.Warning);
        else if (added.Count > 20) ShowToast(Loc.F("toast.added", added.Count));
    }

    Target DefaultTarget(Item it)
    {
        var list = Formats.TargetsFor(it.Kind, it.Ext, OfficeEngine.Any);
        if (S.LastTarget.TryGetValue(GroupKey(it), out var id) && list.FirstOrDefault(t => t.Id == id) is Target last) return last;
        // first suggestion: video → MP4 (shrinks if already MP4), others: the first target that does not convert to the same format
        if (it.Kind == Kind.Video) return Formats.Mp4;
        return list.FirstOrDefault(t => t.Ext != it.Ext && !t.Folder) ?? list.FirstOrDefault();
    }

    /// <summary>Files sharing the same target list get the same key.</summary>
    public static string GroupKey(Item it) => it.Kind switch
    {
        Kind.Text => it.Ext == "json" ? "Text-json" : "Text",
        Kind.Sheet => it.Ext == "csv" ? "Sheet-csv" : "Sheet",
        _ => it.Kind.ToString()
    };

    /// <summary>Duration/resolution info and thumbnails (in the background).</summary>
    void LoadInfo(List<Item> items)
    {
        foreach (var it in items)
            Thumbs.Request(it.Path, 96, 48, true, pic =>
            {
                // real preview or the Office/PDF program's icon; keep the colored kind icon instead of plain white page icons
                if (pic.IsIcon && it.Kind is not (Kind.Word or Kind.Sheet or Kind.Slides or Kind.Pdf)) return;
                it.Thumb = pic.Image; it.ThumbIsIcon = pic.IsIcon;
            });
        Task.Run(() =>
        {
            Parallel.ForEach(items.Where(i => i.Kind is Kind.Video or Kind.Audio or Kind.Anim or Kind.Image),
                new ParallelOptions { MaxDegreeOfParallelism = 4 }, it =>
                {
                    try
                    {
                        if (it.Kind == Kind.Image)
                        {
                            using var codec = SkiaSharp.SKCodec.Create(it.Path);
                            if (codec != null)
                            {
                                bool swap = codec.EncodedOrigin is SkiaSharp.SKEncodedOrigin.LeftTop or SkiaSharp.SKEncodedOrigin.RightTop
                                            or SkiaSharp.SKEncodedOrigin.RightBottom or SkiaSharp.SKEncodedOrigin.LeftBottom;
                                it.Info = new MediaInfo { HasVideo = true, Width = swap ? codec.Info.Height : codec.Info.Width, Height = swap ? codec.Info.Width : codec.Info.Height };
                            }
                            return;
                        }
                        var info = Ff.Info(it.Path);
                        if (info == null) return;
                        // treat a single-frame GIF like an image
                        if (it.Kind == Kind.Anim && info.Frames == 1) Dispatcher.Invoke(() => { it.Kind = Kind.Image; it.Target = DefaultTarget(it); });
                        // a video mistaken for an audio file (e.g. .mp4 with audio only) or vice versa
                        if (it.Kind == Kind.Video && !info.HasVideo && info.HasAudio) Dispatcher.Invoke(() => { it.Kind = Kind.Audio; it.Target = DefaultTarget(it); });
                        it.Info = info;
                    }
                    catch (Exception e) { Ff.Log("info: " + it.Path + " " + e.Message); }
                });
            Dispatcher.BeginInvoke(() => { Refresh(); BuildPanel(); });
        });
    }

    void RowShow_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Item it && (it.OutputFolder ?? it.Outputs.FirstOrDefault()) is string p) Runner.OpenFolder(p);
    }

    void RowEdit_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Item it) OpenEditor(it);
    }

    void RowEditBadge_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Item it) { e.Handled = true; OpenEditor(it); }
    }

    void OpenEditor(Item it)
    {
        if (it.IsRunning || !it.CanEdit) return;
        if (EditWindow.Open(this, it))
        {
            if (it.IsDone || it.IsError) it.Reset();
            BuildPanel();   // the trim fields in the panel show the new range
            UpdateGo();
        }
    }

    void RowRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not Item it || it.IsRunning) return;
        Items.Remove(it);
        Refresh();
    }

    void RemoveSelected()
    {
        if (List.SelectedItems.Count == 0) return;
        foreach (var it in List.SelectedItems.Cast<Item>().Where(i => !i.IsRunning).ToList()) Items.Remove(it);
        Refresh();
    }

    // ================= list header =================
    void Refresh()
    {
        Empty.Visibility = Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TxtCount.Text = Items.Count == 0 ? Loc.T("list.empty") : Loc.F("list.count", Items.Count);
        TxtCountSub.Text = Items.Count == 0 ? "" : Fmt.Bytes(Items.Sum(i => i.Size));
        KindChips.Children.Clear();
        foreach (var g in Items.GroupBy(i => i.Kind).OrderBy(g => g.Key))
        {
            var kind = g.Key;
            var b = new Button
            {
                Style = (Style)FindResource("Btn"), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 2, 6, 2),
                Content = ChipContent(kind, g.First().Ext, $"{Formats.KindName(kind)}  {g.Count()}"), FontSize = 12,
                ToolTip = Loc.F("chip.selectKind", Loc.Lower(Formats.KindName(kind)))
            };
            b.Click += (_, _) =>
            {
                List.SelectedItems.Clear();
                foreach (var it in Items.Where(i => i.Kind == kind)) List.SelectedItems.Add(it);
                List.Focus();
            };
            KindChips.Children.Add(b);
        }
        BtnClearAll.IsEnabled = !_running && Items.Count > 0;
        if (!_running) UpdateGo();
    }

    FrameworkElement ChipContent(Kind k, string ext, string text)
    {
        var (gl, c) = Look.Of(k, ext);
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = gl, FontFamily = (FontFamily)FindResource("Icons"), Foreground = c, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    void BuildEmptyKinds()
    {
        var kinds = new[] { (Kind.Video, Loc.T("empty.kind.video"), "MP4 · MKV · MOV · WEBM · GIF"), (Kind.Audio, Loc.T("empty.kind.audio"), "MP3 · WAV · FLAC · M4A · OGG"), (Kind.Image, Loc.T("empty.kind.image"), "PNG · JPG · WEBP · AVIF · HEIC · SVG · ICO"),
                            (Kind.Pdf, "PDF", Loc.T("empty.kind.pdf.list")), (Kind.Word, Loc.T("empty.kind.docs"), "Word · Excel · PowerPoint → PDF"), (Kind.Subtitle, Loc.T("empty.kind.subtitle"), "SRT · VTT · ASS") };
        foreach (var (kind, name, list) in kinds)
        {
            var (gl, c) = Look.Of(kind);
            var sp = new StackPanel { Margin = new Thickness(8, 0, 8, 14), Width = 168 };
            sp.Children.Add(new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = Look.Tint(c, 0x30), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8),
                Child = new TextBlock { Text = gl, FontFamily = (FontFamily)FindResource("Icons"), Foreground = c, FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
            sp.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = list, Foreground = (Brush)FindResource("Dim"), FontSize = 11.5, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            EmptyKinds.Children.Add(sp);
        }
    }

    // ================= row menu =================
    void RowMenu(object sender, ContextMenuEventArgs e)
    {
        var it = (e.OriginalSource as FrameworkElement)?.DataContext as Item;
        if (it == null) { e.Handled = true; return; }
        if (!List.SelectedItems.Contains(it)) { List.SelectedItems.Clear(); List.SelectedItems.Add(it); }
        var m = List.ContextMenu;
        m.Items.Clear();
        MenuItem Mi(string text, string glyph, Action a, bool enabled = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = enabled, Icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("Icons"), FontSize = 13, Foreground = (Brush)FindResource("Sub") } };
            mi.Click += (_, _) => a();
            m.Items.Add(mi);
            return mi;
        }
        var outp = it.OutputFolder ?? it.Outputs.FirstOrDefault();
        Mi(Loc.T("menu.openResult"), "\uE8E5", () => Runner.Open(outp), it.IsDone && outp != null);
        Mi(Loc.T("row.showResult"), "\uE838", () => Runner.OpenFolder(it.OutputFolder ?? outp), it.IsDone && outp != null);
        m.Items.Add(new Separator());
        Mi(Loc.T("menu.openOriginal"), "\uE8A7", () => Runner.Open(it.Path));
        Mi(Loc.T("menu.showOriginal"), "\uEC50", () => Runner.OpenFolder(it.Path));
        m.Items.Add(new Separator());
        Mi(Loc.T("menu.markAgain"), "\uE72C", () => { foreach (var x in List.SelectedItems.Cast<Item>().Where(x => !x.IsRunning)) x.Reset(); UpdateGo(); }, !_running);
        Mi(List.SelectedItems.Count > 1 ? Loc.F("menu.removeMany", List.SelectedItems.Count) : Loc.T("row.remove"), "\uE711", RemoveSelected, !_running || !it.IsRunning);
    }

    // ================= output location =================
    bool _outGuard;
    void BuildOutCombo()
    {
        _outGuard = true;
        CmbOut.Items.Clear();
        CmbOut.Items.Add(Loc.T("out.besideSource"));
        CmbOut.Items.Add(Loc.F("out.subfolder", Runner.SubFolder));
        CmbOut.Items.Add(string.IsNullOrWhiteSpace(S.CustomDir) ? Loc.T("out.pickFolder") : "→ " + S.CustomDir);
        if (!string.IsNullOrWhiteSpace(S.CustomDir)) CmbOut.Items.Add(Loc.T("out.pickOther"));
        CmbOut.SelectedIndex = Math.Clamp(S.OutputMode, 0, 2);
        _outGuard = false;
        CmbOut.SelectionChanged -= OutChanged;
        CmbOut.SelectionChanged += OutChanged;
    }

    void OutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_outGuard) return;
        int i = CmbOut.SelectedIndex;
        if (i == 3 || i == 2 && string.IsNullOrWhiteSpace(S.CustomDir))
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = Loc.T("out.where") };
            if (d.ShowDialog(this) == true) { S.CustomDir = d.FolderName; S.OutputMode = 2; }
        }
        else S.OutputMode = i;
        S.Save();
        Dispatcher.BeginInvoke(BuildOutCombo);
    }

    void OpenOutFolder()
    {
        if (S.OutputMode == 2 && Directory.Exists(S.CustomDir)) { Runner.OpenFolder(S.CustomDir); return; }
        var it = Items.FirstOrDefault(i => i.IsDone && i.Outputs.Count > 0);
        if (it != null) { Runner.OpenFolder(it.OutputFolder ?? it.Outputs[0]); return; }
        var src = (List.SelectedItem as Item ?? Items.FirstOrDefault())?.Path;
        if (src == null) return;
        var dir = Path.GetDirectoryName(src);
        if (S.OutputMode == 1 && Directory.Exists(Path.Combine(dir, Runner.SubFolder))) dir = Path.Combine(dir, Runner.SubFolder);
        Runner.OpenFolder(dir);
    }

    // ================= conversion =================
    /// <summary>Scope of the panel and the button: the selected files, or the whole list if nothing is selected.</summary>
    List<Item> Scope() => List.SelectedItems.Count > 0 ? List.SelectedItems.Cast<Item>().ToList() : Items.ToList();

    List<Item> ToRun()
    {
        if (List.SelectedItems.Count > 0) return List.SelectedItems.Cast<Item>().Where(i => !i.IsRunning).OrderBy(i => Items.IndexOf(i)).ToList();
        return Items.Where(i => i.State is State.Waiting or State.Error or State.Cancelled).ToList();
    }

    bool MergeActive(List<Item> run) =>
        run.Count >= 2 && run.All(i => i.Target != null && i.Target.Id == run[0].Target?.Id && GroupKey(i) == GroupKey(run[0]))
        && Formats.CanMerge(run[0].Kind, run[0].Target) && (S.Merge || Formats.MergeOnly(run[0].Target));

    void UpdateGo()
    {
        if (_running) return;
        var run = ToRun();
        BtnGo.IsEnabled = run.Count > 0;
        GoIcon.Text = "\uE895";
        if (run.Count == 0) GoText.Text = Items.Count == 0 ? Loc.T("go.convert") : Loc.T("go.allDone");
        else if (MergeActive(run)) GoText.Text = Loc.F("go.merge", run.Count);
        else GoText.Text = run.Count == 1 ? Loc.T("go.convert") : Loc.F("go.convertMany", run.Count);
    }

    async void Go()
    {
        if (_running) { _cts?.Cancel(); GoText.Text = Loc.T("go.stopping"); return; }
        var run = ToRun();
        if (run.Count == 0) return;
        if (run.Any(i => i.Target == null)) { ShowToast(Loc.T("toast.noTarget"), kind: ToastKind.Warning); return; }
        if (S.OutputMode == 2 && !Directory.Exists(S.CustomDir)) { ShowToast(Loc.T("toast.outMissing"), kind: ToastKind.Warning); return; }

        bool merge = MergeActive(run);
        foreach (var it in run) it.Reset();
        _batch = run;
        _running = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        GoIcon.Text = "\uE71A"; GoText.Text = Loc.T("go.stop");
        BtnClearAll.IsEnabled = false;
        _clock.Restart();
        _tick.Start();
        Taskbar.ProgressState = TaskbarItemProgressState.Normal;
        S.Save();

        try
        {
            if (merge) await RunMerge(run, ct);
            else await RunAll(run, ct);
        }
        finally
        {
            _tick.Stop();
            _running = false;
            UpdateProgress();
            Finish(run, ct.IsCancellationRequested);
        }
    }

    async Task RunAll(List<Item> run, CancellationToken ct)
    {
        var (heavy, light) = _runner.Slots();
        var semH = new SemaphoreSlim(heavy);
        var semL = new SemaphoreSlim(light);
        var mem = new MemoryGate(Runner.LightBudgetMb(Runner.FreeRamMb()));
        Ff.Log($"batch: {run.Count} files, concurrently {heavy} video / {light} other, memory budget {Runner.LightBudgetMb(Runner.FreeRamMb())} MB");
        var tasks = run.Select(async it =>
        {
            bool isHeavy = Runner.IsHeavy(it);
            var sem = isHeavy ? semH : semL;
            try { await sem.WaitAsync(ct); }
            catch (OperationCanceledException) { it.State = State.Cancelled; return; }
            IDisposable lease = null;
            try
            {
                if (!isHeavy) lease = await mem.EnterAsync(Runner.EstimateMb(it), ct);
                it.State = State.Running; it.Started = DateTime.Now;
                await Task.Run(() => _runner.Run(it, ct));
                it.Progress = 1; it.Message = null; it.State = State.Done;
            }
            catch (OperationCanceledException) { it.State = State.Cancelled; }
            catch (UserError e) { it.Message = e.Message; it.State = State.Error; }
            catch (Exception e) when (ct.IsCancellationRequested) { _ = e; it.State = State.Cancelled; }
            catch (Exception e) { Ff.Log("ERROR " + it.Path + ": " + e); it.Message = Short(e.Message); it.State = State.Error; }
            finally { lease?.Dispose(); sem.Release(); }
        }).ToList();
        await Task.WhenAll(tasks);
    }

    async Task RunMerge(List<Item> run, CancellationToken ct)
    {
        foreach (var it in run) { it.State = State.Running; it.Message = Loc.T("state.merging"); }
        try
        {
            var outPath = await Task.Run(() => _runner.Merge(run, ct, v => { foreach (var it in run) it.Progress = v; }));
            var size = new FileInfo(outPath).Length;
            foreach (var it in run) { it.Outputs.Add(outPath); it.Message = null; it.Progress = 1; it.State = State.Done; }
            run[0].OutSize = size;
            for (int i = 1; i < run.Count; i++) { run[i].Message = Loc.T("state.merged"); }
        }
        catch (Exception e)
        {
            bool c = ct.IsCancellationRequested || e is OperationCanceledException;
            if (!c) Ff.Log("merge: " + e);
            foreach (var it in run) { it.Message = c ? null : e is UserError ? e.Message : Short(e.Message); it.State = c ? State.Cancelled : State.Error; }
        }
    }

    static string Short(string s) => s.Length > 120 ? s[..120] + "…" : s;

    void UpdateProgress()
    {
        var b = _batch;
        if (b.Count == 0) return;
        double p = b.Average(i => i.State is State.Done or State.Error or State.Cancelled ? 1 : i.Progress);
        int done = b.Count(i => i.State is State.Done or State.Error or State.Cancelled);
        StatusBarFill.Width = ActualWidth * (_running ? p : 0);
        Taskbar.ProgressValue = p;
        if (_running)
        {
            var el = _clock.Elapsed.TotalSeconds;
            string eta = p > 0.03 && el > 3 ? "  ·  " + Loc.F("status.eta", Fmt.Time(el / p - el)) : "";
            TxtStatus.Text = Loc.F("status.progress", done, b.Count, Fmt.Pct(p), Fmt.Time(el)) + eta;
        }
    }

    void Finish(List<Item> run, bool cancelled)
    {
        Taskbar.ProgressState = TaskbarItemProgressState.None;
        StatusBarFill.Width = 0;
        int ok = run.Count(i => i.IsDone), bad = run.Count(i => i.State == State.Error);
        long before = run.Where(i => i.IsDone && i.OutputFolder == null).Sum(i => i.Size);
        long after = run.Where(i => i.IsDone && i.OutputFolder == null).Sum(i => i.OutSize);
        var outs = run.Where(i => i.IsDone).SelectMany(i => i.OutputFolder != null ? (IEnumerable<string>)new[] { i.OutputFolder } : i.Outputs).Distinct().ToList();
        string saved = before > after * 1.05 && after > 0 ? "  ·  " + Loc.F("status.saved", Fmt.Bytes(before - after)) : "";
        TxtStatus.Text = cancelled ? Loc.F("status.stopped", ok) :
            (bad > 0 ? Loc.F("status.doneWithErrors", ok, bad) : Loc.F("status.done", ok)) + $"  ·  {Fmt.Time(_clock.Elapsed.TotalSeconds)}" + saved;
        bool ffFailed = bad > 0 && !Ff.Available && !FfmpegSetup.Busy && run.Any(i => i.State == State.Error && Runner.NeedsFfmpeg(i, i.Target));
        if (ffFailed && !cancelled)
        {
            if (ok > 0 && S.Sound) System.Media.SystemSounds.Asterisk.Play();
            ShowFfmpegError();   // so the "Try again" button is not hidden under the completion notification
        }
        else if (!cancelled && ok > 0)
        {
            if (S.Sound) System.Media.SystemSounds.Asterisk.Play();
            if (S.OpenWhenDone && outs.Count > 0) Runner.OpenFolder(outs[0]);
            ShowToast((bad > 0 ? Loc.F("toast.doneErrors", ok, bad) : ok == 1 ? Loc.T("toast.doneOne") : Loc.F("toast.doneMany", ok)) + saved, Loc.T("toast.show"),
                      () => Runner.OpenFolder(outs[0]), bad > 0 ? ToastKind.Warning : ToastKind.Success);
            if (!IsActive) FlashTaskbar();
        }
        else if (bad > 0 && !cancelled) ShowToast(Loc.F("toast.failed", bad), kind: ToastKind.Error);
        // working in another window: tell them in the corner (the in-app toast is not visible)
        if (!cancelled && (ok > 0 || bad > 0) && (!IsActive || WindowState == WindowState.Minimized)) Notice.Show(NoticeInfo.From(run));
        Refresh();
        BuildPanel();
    }

    // ================= notification =================
    DispatcherTimer _toastTimer;
    public enum ToastKind { Info, Success, Warning, Error }

    /// <summary>In-app toast in the same style as the corner notification: badge + text + optional action.</summary>
    public void ShowToast(string text, string button = null, Action action = null, ToastKind kind = ToastKind.Info)
    {
        ToastText.Text = text;
        (ToastGlyph.Text, ToastBadge.Background, ToastAccent.Background) = kind switch
        {
            ToastKind.Success => ("\uE73E", Br("Green"), Br("Grad")),
            ToastKind.Warning => ("\uE7BA", Br("Amber"), Br("Amber")),
            ToastKind.Error => ("\uE783", Br("Red"), Br("Red")),
            _ => ("\uE946", Br("Grad"), Br("Grad")),
        };
        ToastBtn.Visibility = button != null ? Visibility.Visible : Visibility.Collapsed;
        ToastBtn.Content = button;
        ToastBtn.Click -= ToastClick;
        _toastAction = action;
        if (button != null) ToastBtn.Click += ToastClick;
        Toast.Visibility = Visibility.Visible;
        if (SystemParameters.ClientAreaAnimation)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
            ToastShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
            var pop = new DoubleAnimation(0.3, 1, TimeSpan.FromMilliseconds(360)) { EasingFunction = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut } };
            ToastPop.BeginAnimation(ScaleTransform.ScaleXProperty, pop); ToastPop.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        }
        else Toast.Opacity = 1;
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(button != null ? 7 : 4) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.Visibility = Visibility.Collapsed; };
        _toastTimer.Start();
    }
    Action _toastAction;
    void ToastClick(object s, RoutedEventArgs e) { Toast.Visibility = Visibility.Collapsed; _toastAction?.Invoke(); }

    void FlashTaskbar()
    {
        try
        {
            var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            var fi = new FLASHWINFO { cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<FLASHWINFO>(), hwnd = h, dwFlags = 3 | 12, uCount = 3 };
            FlashWindowEx(ref fi);
        }
        catch { }
    }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags, uCount, dwTimeout; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO fi);
}
