using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Alchemy;

/// <summary>The main window on a Mac: the file list, adding files, running the conversions.</summary>
public partial class MainWindow : Window
{
    public readonly ObservableCollection<Item> Items;
    static Settings S => Program.S;
    readonly Runner _runner;
    CancellationTokenSource _cts;
    bool _running;
    List<Item> _batch = new();
    readonly Stopwatch _clock = new();
    readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(250) };
    readonly DispatcherTimer _panelDelay = new() { Interval = TimeSpan.FromMilliseconds(60) };

    readonly Grid Root = new() { Focusable = true, RowDefinitions = new RowDefinitions("52,*,38") };
    readonly ListBox List = new() { SelectionMode = SelectionMode.Multiple };
    readonly TextBlock TxtCount = Ui.Text("", 14, bold: true), TxtCountSub = Ui.Text("", 13, "Sub"), TxtStatus = Ui.Text("", 13, "Sub"), TxtEngine = Ui.Text("", 12, "Dim");
    readonly WrapPanel KindChips = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly Border StatusFill = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 0, Opacity = 0.22 };
    readonly Border DropHint;
    readonly Control Empty;
    readonly Button BtnClearAll, BtnGo, BtnSettings, BtnHelp;
    readonly GlyphIcon GoIcon = Ui.Icon("\uE895", 18);
    readonly TextBlock GoText = new() { VerticalAlignment = VerticalAlignment.Center };
    readonly ComboBox CmbOut = new();

    /// <param name="items">The list of a window this one replaces (after a language change).</param>
    public MainWindow(ObservableCollection<Item> items = null)
    {
        Items = items ?? new();
        _runner = new Runner(S);
        Title = AppPaths.Name;
        MinWidth = 1020; MinHeight = 600; Width = Math.Max(MinWidth, S.W); Height = Math.Max(MinHeight, S.H);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaTitleBarHeightHint = BarHeight;
        AttachTitleBar();
        if (S.Maximized) WindowState = WindowState.Maximized;

        BtnClearAll = Ui.Button("\uE74D", null, ClearAll, "icon", Loc.T("main.clearAll.tip"), 17);
        BtnSettings = Ui.Button("\uE713", null, ShowSettings, "icon", Loc.T("main.settings.tip"), 18);
        BtnHelp = Ui.Button("\uE897", null, ShowHelp, "icon", Loc.T("main.help.tip"), 18);
        BtnGo = new Button { Content = Ui.Row(10, GoIcon, GoText), Height = 48, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Stretch };
        BtnGo.Classes.Add("big"); BtnGo.Click += (_, _) => Go();
        Empty = BuildEmpty();
        DropHint = BuildDropHint();

        Root.Children.Add(BuildTitleBar());
        var main = Ui.Grid("*,392", "*", (BuildList(), 0, 0), (BuildPanelFrame(), 1, 0));
        Grid.SetRow(main, 1); Root.Children.Add(main);
        Root.Children.Add(BuildStatusBar());
        Root.Children.Add(BuildToast());
        Content = Root;

        DragDrop.SetAllowDrop(this, true);
        DragDrop.AddDragEnterHandler(this, (_, e) => { if (e.DataTransfer.Contains(DataFormat.File)) DropHint.IsVisible = true; });
        DragDrop.AddDragOverHandler(this, (_, e) => e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        DragDrop.AddDragLeaveHandler(this, (_, _) => DropHint.IsVisible = false);
        DragDrop.AddDropHandler(this, (_, e) => { DropHint.IsVisible = false; AddFiles(e.DataTransfer.TryGetFiles()); });
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        // buttons don't take the focus here: a click outside a text field ends the typing first, so the value counts for what the click does
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (FocusManager?.GetFocusedElement() is TextBox tb && (e.Source as Visual)?.FindAncestorOfType<TextBox>(true) != tb) { if (_layer != null) _layer.Focus(); else Root.Focus(); }
        }, RoutingStrategies.Tunnel);
        Closing += OnClosing;
        Opened += (_, _) => FitToScreen();
        SizeChanged += (_, _) => { if (WindowState == WindowState.Normal) { S.W = Width; S.H = Height; } };

        _tick.Tick += (_, _) => UpdateProgress();
        _panelDelay.Tick += (_, _) => { _panelDelay.Stop(); BuildPanel(); };
        BuildOutCombo(); BuildMenu();
        Refresh(); BuildPanel(); UpdateEngineText();
    }

    void OnClosing(object s, WindowClosingEventArgs e)
    {
        if (_running && !App.Quitting) { e.Cancel = true; AskQuit(); return; }
        CloseLayer();   // also stops the sound of the edit preview
        _cts?.Cancel();
        S.Maximized = WindowState == WindowState.Maximized;
        S.Save();
    }

    /// <summary>"A conversion is running. Stop it and quit?"</summary>
    public async void AskQuit()
    {
        BringToFront();   // the question is inside the window
        if (!await Ask(Loc.T("main.closeRunning"), Loc.T("mac.quit.stop"), Loc.T("mac.quit.keep"), danger: true)) return;
        App.Quit();
    }
    public void StopWork() => _cts?.Cancel();
    public bool Running => _running;

    public void BringToFront()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = S.Maximized ? WindowState.Maximized : WindowState.Normal;
        Activate();
    }

    // ================= frame =================
    Control BuildTitleBar()
    {
        var name = Ui.Text(AppPaths.Name, 16, bold: true);
        var left = Ui.Row(0, Ui.LogoImage(28), name, new Border { Width = 1, Height = 22, Background = Ui.Res("Line"), Margin = new Thickness(18, 0, 12, 0) },
            Ui.Button("\uE710", Loc.T("main.addFiles"), PickFiles, tip: Loc.T("main.addFiles.tip"), glyphSize: 13), Ui.Button("\uE8B7", Loc.T("main.addFolder"), PickFolder, tip: Loc.T("main.addFolder.tip")));
        name.Margin = new Thickness(10, 0, 0, 0); left.Children[^1].Margin = new Thickness(6, 0, 0, 0);
        var bar = Ui.Grid("Auto,*,Auto", "*", (left, 0, 0), (Ui.Row(4, BtnHelp, BtnSettings), 2, 0));
        _bar = bar; BarMargin();
        var host = new Border { Background = Ui.Res("Bar"), Child = bar };
        host.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(host).Properties.IsLeftButtonPressed || e.Handled) return;
            if (e.ClickCount == 2) Zoom(); else BeginMoveDrag(e);
        };
        return host;
    }

    const double BarHeight = 52;
    Grid _bar;
    void Zoom() { if (WindowState != WindowState.FullScreen) WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }

    /// <summary>The Mac's window buttons are on the left (on the right in the development preview); in full screen they are gone.</summary>
    void BarMargin() { bool mac = OperatingSystem.IsMacOS(); _bar.Margin = new Thickness(mac && WindowState != WindowState.FullScreen ? 92 : 16, 0, mac ? 12 : 150, 0); }

    /// <summary>The window buttons in line with the logo; macOS moves them back when the window changes, so this is done again then.</summary>
    void AttachTitleBar()
    {
        void Now() { if (IsVisible && WindowState != WindowState.FullScreen && TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } h) MacNative.CenterWindowButtons(h.Handle, BarHeight, 20); }
        void Place()
        {
            if (!OperatingSystem.IsMacOS()) return;
            try { Now(); Dispatcher.UIThread.Post(Now, DispatcherPriority.Background); }   // once more after macOS has laid out its part
            catch (Exception e) { Ff.Log("window buttons: " + e.Message); }
        }
        Opened += (_, _) => Place(); SizeChanged += (_, _) => Place(); Activated += (_, _) => Place(); Deactivated += (_, _) => Place();
        PropertyChanged += (_, e) => { if (e.Property != WindowStateProperty || _bar == null) return; BarMargin(); Place(); DispatcherTimer.RunOnce(Place, TimeSpan.FromSeconds(1.2)); };   // again after the full-screen animation
    }

    /// <summary>The last size, but never larger than the screen without menu bar and Dock.</summary>
    void FitToScreen()
    {
        if (WindowState != WindowState.Normal || Screens.ScreenFromWindow(this) is not { } s) return;
        double k = DesktopScaling, w = s.WorkingArea.Width / k, h = s.WorkingArea.Height / k;
        if (w < 200 || h < 200 || Width <= w && Height <= h) return;
        MinWidth = Math.Min(MinWidth, w); MinHeight = Math.Min(MinHeight, h);
        Width = Math.Min(Width, w); Height = Math.Min(Height, h);
        Position = new PixelPoint(s.WorkingArea.X + (int)((s.WorkingArea.Width - Width * k) / 2), s.WorkingArea.Y + (int)((s.WorkingArea.Height - Height * k) / 2));
    }

    Control BuildList()
    {
        List.ItemsSource = Items;
        List.ItemTemplate = new FuncDataTemplate<Item>((_, _) => new ItemRow(this), supportsRecycling: true);
        ScrollViewer.SetHorizontalScrollBarVisibility(List, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        List.SelectionChanged += (_, _) => { _panelDelay.Stop(); _panelDelay.Start(); };
        List.DoubleTapped += (_, e) =>
        {
            if (ItemAt(e.Source) is not Item it) return;
            if (it.IsDone && it.Outputs.Count > 0) Runner.Open(it.OutputFolder ?? it.Outputs[0]);
            else Runner.Open(it.Path);
        };
        List.ContextRequested += RowMenu;
        // clicking empty space clears the selection (the panel goes back to the whole list)
        List.PointerPressed += (_, e) => { if (ItemAt(e.Source) == null) List.UnselectAll(); };

        var bar = Ui.Grid("Auto,*,Auto", "Auto", (Ui.Row(10, TxtCount, TxtCountSub), 0, 0), (KindChips, 1, 0),
            (Ui.Row(0, Ui.Button("\uE8B3", null, () => { List.SelectAll(); FocusRow(); }, "icon", Loc.T("main.selectAll.tip"), 17),
                Ui.Button("\uE73E", null, ClearDone, "icon", Loc.T("main.clearDone.tip"), 17), BtnClearAll), 2, 0));
        KindChips.Margin = new Thickness(16, 0); bar.Margin = new Thickness(2, 0, 0, 10);
        var frame = new Border
        {
            Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(14), BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(1), ClipToBounds = true,
            Child = new Panel { Children = { List, Empty, DropHint } },
        };
        var g = Ui.Grid("*", "Auto,*", (bar, 0, 0), (frame, 0, 1)); g.Margin = new Thickness(16, 12, 12, 0);
        return g;
    }

    static Item ItemAt(object source) => (source as Visual)?.FindAncestorOfType<ListBoxItem>(true)?.DataContext as Item;

    Control BuildEmpty()
    {
        var kinds = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 570, Margin = new Thickness(0, 30, 0, 0) };
        foreach (var (kind, name, list) in new[]
                 {
                     (Kind.Video, Loc.T("empty.kind.video"), "MP4 · MKV · MOV · WEBM · GIF"), (Kind.Audio, Loc.T("empty.kind.audio"), "MP3 · WAV · FLAC · M4A · OGG"),
                     (Kind.Image, Loc.T("empty.kind.image"), "PNG · JPG · WEBP · AVIF · HEIC · SVG · ICO"), (Kind.Pdf, "PDF", Loc.T("empty.kind.pdf.list")),
                     (Kind.Sheet, Loc.T("mac.empty.data"), "CSV ↔ JSON"), (Kind.Subtitle, Loc.T("empty.kind.subtitle"), "SRT · VTT · ASS"),
                 })
        {
            var (gl, c) = Look.Of(kind);
            var title = Ui.Text(name, 13, bold: true); title.HorizontalAlignment = HorizontalAlignment.Center;
            var sub = Ui.Text(list, 12, "Dim", margin: new Thickness(0, 3, 0, 0), wrap: true); sub.TextAlignment = TextAlignment.Center;
            var sp = Ui.Col(0, new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = Look.Tint(c, 0x30), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8), Child = Ui.Icon(gl, 19, c) }, title, sub);
            sp.Width = 168; sp.Margin = new Thickness(8, 0, 8, 14); kinds.Children.Add(sp);
        }
        var logo = Ui.LogoImage(112); logo.HorizontalAlignment = HorizontalAlignment.Center;
        var head = Ui.Text(Loc.T("empty.title"), 24, bold: true, margin: new Thickness(0, 18, 0, 0)); head.HorizontalAlignment = HorizontalAlignment.Center;
        var subt = Ui.Text(Loc.T("empty.sub"), 13.5, "Sub", margin: new Thickness(0, 8, 0, 0)); subt.HorizontalAlignment = HorizontalAlignment.Center;
        var buttons = Ui.Row(8, Ui.Button("\uE710", Loc.T("empty.pickFiles"), PickFiles, glyphSize: 13), Ui.Button("\uE8B7", Loc.T("empty.pickFolder"), PickFolder));
        foreach (var b in buttons.Children.OfType<Button>()) b.Padding = new Thickness(16, 9);
        buttons.HorizontalAlignment = HorizontalAlignment.Center; buttons.Margin = new Thickness(0, 22, 0, 0);
        var center = Ui.Col(0, logo, head, subt, buttons, kinds); center.VerticalAlignment = VerticalAlignment.Center; center.HorizontalAlignment = HorizontalAlignment.Center;
        return new Panel { Background = Ui.Res("Panel"), Children = { new Border { Margin = new Thickness(22), CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(2), BorderBrush = Ui.Res("Edge") }, center } };
    }

    static Border BuildDropHint()
    {
        var text = Ui.Text(Loc.T("drop.hint"), 20, bold: true); text.HorizontalAlignment = HorizontalAlignment.Center;
        var col = Ui.Col(14, Ui.Icon("\uE896", 46, Ui.Res("GradH")), text); col.VerticalAlignment = VerticalAlignment.Center;
        return new Border { IsVisible = false, IsHitTestVisible = false, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(2), BorderBrush = Ui.Res("Grad"), Background = Ui.Hex("#CC0E1016"), Child = col };
    }

    Control BuildStatusBar()
    {
        StatusFill.Background = Ui.Res("GradH");
        var g = Ui.Grid("*,Auto", "*", (TxtStatus, 0, 0), (TxtEngine, 1, 0)); g.Margin = new Thickness(16, 0);
        var b = new Panel { Background = Ui.Res("Bar"), Children = { StatusFill, g } };
        Grid.SetRow(b, 2);
        return b;
    }

    /// <summary>The menus at the top of the screen, beside the app's own one (App.SetupMenu).</summary>
    void BuildMenu()
    {
        NativeMenuItem I(string text, Action act, Key key = Key.None, KeyModifiers mods = 0) { var i = new NativeMenuItem(text); if (key != Key.None) i.Gesture = new KeyGesture(key, Ui.CmdKey | mods); i.Click += (_, _) => act(); return i; }
        NativeMenuItem M(string key, params NativeMenuItemBase[] items) { var m = new NativeMenu(); foreach (var i in items) m.Add(i); return new NativeMenuItem(Loc.T("mac.bar." + key)) { Menu = m }; }
        // on a text field if one has the keyboard, otherwise on the list; nothing while a card is open
        void Edit(Action<TextBox> field, Action list = null) { if (FocusManager?.GetFocusedElement() is TextBox t) field(t); else if (_layer == null) list?.Invoke(); }
        void Page(Action a) { if (_layer == null) a(); }
        NativeMenu.SetMenu(this, new NativeMenu
        {
            M("file", I(Loc.T("empty.pickFiles"), () => Page(PickFiles), Key.O), I(Loc.T("empty.pickFolder"), () => Page(PickFolder), Key.O, KeyModifiers.Shift), new NativeMenuItemSeparator(),
                I(Loc.T("out.open"), OpenOutFolder), new NativeMenuItemSeparator(), I(Loc.T("notice.close"), Close, Key.W)),
            M("edit", I(Loc.T("mac.bar.cut"), () => Edit(t => t.Cut()), Key.X), I(Loc.T("mac.bar.copy"), () => Edit(t => t.Copy()), Key.C), I(Loc.T("mac.bar.paste"), () => Edit(t => t.Paste(), Paste), Key.V),
                I(Loc.T("mac.bar.all"), () => Edit(t => t.SelectAll(), () => { List.SelectAll(); FocusRow(); }), Key.A), new NativeMenuItemSeparator(),
                I(Loc.T("main.clearDone.tip"), () => Page(ClearDone)), I(Loc.T("main.clearAll.tip"), () => Page(ClearAll))),
            M("window", I(Loc.T("mac.bar.minimize"), () => WindowState = WindowState.Minimized, Key.M), I(Loc.T("mac.bar.zoom"), Zoom)),
            M("help", I(Loc.T("mac.bar.appHelp"), ShowHelp)),
        });
    }

    void ClearAll() { if (_running) return; Items.Clear(); Refresh(); BuildPanel(); }
    void ClearDone() { foreach (var it in Items.Where(i => i.IsDone).ToList()) Items.Remove(it); Refresh(); BuildPanel(true); }

    void UpdateEngineText() => Task.Run(() =>
    {
        bool ok = Ff.Available, gpu = ok && Ff.Gpu;
        Dispatcher.UIThread.Post(() => TxtEngine.Text = Loc.T(ok ? "engine.ffmpegReady" : "engine.ffmpegMissing") + (gpu ? "  ·  " + Loc.T("engine.nvidia") : ""));
    });

    // ================= adding files =================
    bool _picking;
    async void PickFiles()
    {
        if (_picking) return; _picking = true;
        try { AddFiles(await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = Loc.T("dlg.pickFiles"), AllowMultiple = true })); }
        finally { _picking = false; }
    }

    async void PickFolder()
    {
        if (_picking) return; _picking = true;
        try { AddFiles(await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("dlg.pickFolder"), AllowMultiple = true })); }
        finally { _picking = false; }
    }

    void AddFiles(IEnumerable<IStorageItem> files)
    {
        var paths = files?.Select(f => f.TryGetLocalPath()).Where(p => p != null).ToList();
        if (paths?.Count > 0) AddPaths(paths);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        bool cmd = Ui.Cmd(e.KeyModifiers);
        // the menus at the top of the screen have these keys: not twice
        if (cmd && e.Key is Key.O or Key.V or Key.A or Key.X or Key.C or Key.W or Key.M or Key.OemComma && NativeMenu.GetIsNativeMenuExported(this)) return;
        if (e.Key is Key.Escape or Key.Enter or Key.Up or Key.Down or Key.Space && Ui.ListOpen(this)) return;   // the open drop-down list gets them
        if (cmd && e.Key == Key.W) { Close(); e.Handled = true; return; }
        if (cmd && e.Key == Key.M) { WindowState = WindowState.Minimized; e.Handled = true; return; }
        var focus = FocusManager?.GetFocusedElement();
        if (_layer != null)
        {
            if (e.Key == Key.Escape) { CloseLayer(); e.Handled = true; }
            else if (e.Key is Key.Enter or Key.Space && focus is not (TextBox or ComboBox) && _layerKey?.Invoke(e.Key) == true) e.Handled = true;
            return;
        }
        if (focus is TextBox) return;
        if (e.Key is Key.Up or Key.Down && focus is not ListBoxItem && Items.Count > 0) { if (List.SelectedIndex < 0) List.SelectedIndex = 0; FocusRow(true); e.Handled = true; return; }
        if (e.Key is Key.Delete or Key.Back && List.SelectedItems.Count > 0) RemoveSelected();
        else if (cmd && e.Key == Key.O) { if ((e.KeyModifiers & KeyModifiers.Shift) != 0) PickFolder(); else PickFiles(); }
        else if (cmd && e.Key == Key.V) Paste();
        else if (cmd && e.Key == Key.A) { List.SelectAll(); FocusRow(); }
        else if (cmd && e.Key == Key.OemComma) ShowSettings();
        else if (e.Key == Key.Enter && !_running) Go();
        else if (e.Key == Key.Escape && !_running) List.UnselectAll();
        else return;
        e.Handled = true;
    }

    async void Paste()
    {
        try
        {
            if (Clipboard == null) return;
            var files = await Clipboard.TryGetFilesAsync();
            if (files?.Length > 0) { AddFiles(files); return; }
            using var img = await Clipboard.TryGetBitmapAsync();
            if (img == null) return;
            using var ms = new MemoryStream();
            img.Save(ms, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            using var sk = SkiaSharp.SKBitmap.Decode(ms.ToArray());
            AddPaths([Batch.SaveClipboard(sk)]);
            if (S.OutputMode == 0) ShowToast(Loc.T("toast.clipboardAdded"));
        }
        catch (Exception ex) { Ff.Log("paste: " + ex.Message); }
    }

    /// <summary>Adds files and folders to the list (folders are scanned with their subfolders).</summary>
    public async void AddPaths(IEnumerable<string> paths)
    {
        var input = paths.ToList();
        var known = new HashSet<string>(Items.Select(i => i.Path), StringComparer.OrdinalIgnoreCase);
        var (found, skipped) = await Task.Run(() => Batch.Scan(input, known));
        var added = found.Select(f => Batch.NewItem(f.path, f.size, f.kind, S)).ToList();
        foreach (var it in added) Items.Add(it);
        if (added.Count > 0)
        {
            Refresh();
            LoadInfo(added);
            if (Items.Count == added.Count) BuildPanel();
            else Select(added);
            List.ScrollIntoView(added[0]);
        }
        if (skipped > 0) ShowToast(added.Count > 0 ? Loc.F("toast.addedSkipped", added.Count, skipped) : Loc.F("toast.unsupported", skipped), kind: ToastKind.Warning);
        else if (added.Count > 20) ShowToast(Loc.F("toast.added", added.Count));
    }

    void Select(IEnumerable<Item> items)
    {
        List.Selection.BeginBatchUpdate();
        List.Selection.Clear();
        foreach (var it in items) List.Selection.Select(Items.IndexOf(it));
        List.Selection.EndBatchUpdate();
    }

    void LoadInfo(List<Item> items) => Task.Run(() =>
    {
        Batch.LoadInfo(items, S, a => Dispatcher.UIThread.Invoke(a));
        Dispatcher.UIThread.Post(() => { Refresh(); BuildPanel(true); });
    });

    public void ShowResult(Item it) { if ((it.OutputFolder ?? it.Outputs.FirstOrDefault()) is string p) Runner.OpenFolder(p); }

    public void Remove(Item it) { if (it.IsRunning) return; Items.Remove(it); Refresh(); BuildPanel(true); FocusRow(); }

    /// <summary>
    /// Gives the keyboard to a row (a list itself can't have it): the selected one, otherwise one that is on screen, so the list doesn't jump.
    /// Without rows the window has it.
    /// </summary>
    void FocusRow(bool scroll = false)
    {
        int i = List.SelectedIndex;
        if (scroll && i >= 0) { List.ScrollIntoView(i); List.UpdateLayout(); }
        bool OnScreen(Control c) => c.TranslatePoint(default, List) is { } p && p.Y >= 0 && p.Y + c.Bounds.Height <= List.Bounds.Height;
        var row = i >= 0 && List.ContainerFromIndex(i) is { } sel && OnScreen(sel) ? sel : List.GetRealizedContainers().FirstOrDefault(OnScreen);
        if (row == null || !row.Focus()) Root.Focus();
    }

    List<Item> Selected => List.SelectedItems.Cast<Item>().ToList();

    void RemoveSelected()
    {
        foreach (var it in Selected.Where(i => !i.IsRunning)) Items.Remove(it);
        Refresh(); BuildPanel(true); FocusRow();
    }

    // ================= list header =================
    void Refresh()
    {
        Empty.IsVisible = Items.Count == 0;
        TxtCount.Text = Items.Count == 0 ? Loc.T("list.empty") : Loc.F("list.count", Items.Count);
        TxtCountSub.Text = Items.Count == 0 ? "" : Fmt.Bytes(Items.Sum(i => i.Size));
        KindChips.Children.Clear();
        foreach (var g in Items.GroupBy(i => i.Kind).OrderBy(g => g.Key))
        {
            var kind = g.Key;
            var (gl, c) = Look.Of(kind, g.First().Ext);
            var b = new Button { Content = Ui.Row(7, Ui.Icon(gl, 13, c), new TextBlock { Text = $"{Formats.KindName(kind)}  {g.Count()}" }), FontSize = 13, Padding = new Thickness(10, 5), Margin = new Thickness(0, 2, 6, 2) };
            b.Click += (_, _) => { Select(Items.Where(i => i.Kind == kind).ToList()); FocusRow(); };
            KindChips.Children.Add(Ui.Tip(b, Loc.F("chip.selectKind", Loc.Lower(Formats.KindName(kind)))));
        }
        BtnClearAll.IsEnabled = !_running && Items.Count > 0;
        if (!_running) UpdateGo();
    }

    // ================= row menu =================
    void RowMenu(object sender, ContextRequestedEventArgs e)
    {
        e.Handled = true;
        if (ItemAt(e.Source) is not Item it) return;
        if (!List.SelectedItems.Contains(it)) Select([it]);
        var outp = it.OutputFolder ?? it.Outputs.FirstOrDefault();
        var m = new ContextMenu();
        m.Items.Add(Ui.Menu(Loc.T("menu.openResult"), "\uE8E5", () => Runner.Open(outp), it.IsDone && outp != null));
        m.Items.Add(Ui.Menu(Loc.T("row.showResult"), "\uE838", () => Runner.OpenFolder(outp), it.IsDone && outp != null));
        m.Items.Add(new Separator());
        m.Items.Add(Ui.Menu(Loc.T("menu.openOriginal"), "\uE8A7", () => Runner.Open(it.Path)));
        m.Items.Add(Ui.Menu(Loc.T("menu.showOriginal"), "\uEC50", () => Runner.OpenFolder(it.Path)));
        m.Items.Add(new Separator());
        m.Items.Add(Ui.Menu(Loc.T("menu.markAgain"), "\uE72C", () => { foreach (var x in Selected.Where(x => !x.IsRunning)) x.Reset(); UpdateGo(); }, !_running));
        m.Items.Add(Ui.Menu(List.SelectedItems.Count > 1 ? Loc.F("menu.removeMany", List.SelectedItems.Count) : Loc.T("row.remove"), "\uE711", RemoveSelected, !it.IsRunning));
        m.Open(List);
    }

    // ================= output location =================
    bool _outGuard;
    void BuildOutCombo()
    {
        _outGuard = true;
        CmbOut.Items.Clear();
        CmbOut.Items.Add(Loc.T("out.besideSource"));
        CmbOut.Items.Add(Loc.F("out.subfolder", Runner.SubFolder));
        CmbOut.Items.Add(string.IsNullOrWhiteSpace(S.CustomDir) ? Loc.T("out.pickFolder") : "→ " + Ui.Short(S.CustomDir));
        if (!string.IsNullOrWhiteSpace(S.CustomDir)) CmbOut.Items.Add(Loc.T("out.pickOther"));
        CmbOut.SelectedIndex = Math.Clamp(S.OutputMode, 0, 2);
        _outGuard = false;
        ToolTip.SetTip(CmbOut, S.OutputMode == 2 && !string.IsNullOrWhiteSpace(S.CustomDir) ? S.CustomDir : Loc.T("out.where"));
        CmbOut.SelectionChanged -= OutChanged;
        CmbOut.SelectionChanged += OutChanged;
    }

    async void OutChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_outGuard || CmbOut.SelectedIndex < 0) return;
        int i = CmbOut.SelectedIndex;
        if (i == 3 || i == 2 && string.IsNullOrWhiteSpace(S.CustomDir))
        {
            var r = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = Loc.T("out.where") });
            if (r.Count > 0 && r[0].TryGetLocalPath() is string dir) { S.CustomDir = dir; S.OutputMode = 2; }
        }
        else S.OutputMode = i;
        S.Save();
        Dispatcher.UIThread.Post(BuildOutCombo);
    }

    void OpenOutFolder()
    {
        if (S.OutputMode == 2 && Directory.Exists(S.CustomDir)) { Runner.OpenFolder(S.CustomDir); return; }
        if (Items.FirstOrDefault(i => i.IsDone && i.Outputs.Count > 0) is Item it) { ShowResult(it); return; }
        var src = (List.SelectedItem as Item ?? Items.FirstOrDefault())?.Path;
        if (src == null) return;
        var dir = Path.GetDirectoryName(src);
        if (S.OutputMode == 1 && Directory.Exists(Path.Combine(dir, Runner.SubFolder))) dir = Path.Combine(dir, Runner.SubFolder);
        Runner.OpenFolder(dir);
    }

    // ================= conversion =================
    /// <summary>Scope of the panel and the button: the selected files, or the whole list if nothing is selected.</summary>
    List<Item> Scope() => List.SelectedItems.Count > 0 ? Selected.OrderBy(Items.IndexOf).ToList() : Items.ToList();

    List<Item> ToRun() => List.SelectedItems.Count > 0 ? Scope().Where(i => !i.IsRunning).ToList() : Items.Where(i => i.State is State.Waiting or State.Error or State.Cancelled).ToList();

    void UpdateGo()
    {
        if (_running) return;
        var run = ToRun();
        BtnGo.IsEnabled = run.Count > 0;
        GoIcon.Glyph = "\uE895";
        if (run.Count == 0) GoText.Text = Items.Count == 0 ? Loc.T("go.convert") : Loc.T("go.allDone");
        else if (Batch.MergeActive(run, S.Merge)) GoText.Text = Loc.F("go.merge", run.Count);
        else GoText.Text = run.Count == 1 ? Loc.T("go.convert") : Loc.F("go.convertMany", run.Count);
    }

    async void Go()
    {
        if (_running) { _cts?.Cancel(); GoText.Text = Loc.T("go.stopping"); return; }
        var run = ToRun();
        if (run.Count == 0) return;
        if (run.Any(i => i.Target == null)) { ShowToast(Loc.T("toast.noTarget"), kind: ToastKind.Warning); return; }
        if (S.OutputMode == 2 && !Directory.Exists(S.CustomDir)) { ShowToast(Loc.T("toast.outMissing"), kind: ToastKind.Warning); return; }

        bool merge = Batch.MergeActive(run, S.Merge);
        foreach (var it in run) it.Reset();
        _batch = run; _running = true;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        GoIcon.Glyph = "\uE71A"; GoText.Text = Loc.T("go.stop");
        BtnClearAll.IsEnabled = false;
        _clock.Restart(); _tick.Start();
        S.Save();
        try
        {
            await App.Track(merge ? Batch.RunMerge(_runner, run, ct) : Batch.RunAll(_runner, run, ct));
        }
        catch (Exception e) { Ff.Log("batch: " + e); }
        _tick.Stop(); _running = false;
        Finish(run, ct.IsCancellationRequested);
    }

    void UpdateProgress()
    {
        var (p, done) = Batch.Progress(_batch);
        if (!_running || _batch.Count == 0) return;
        StatusFill.Width = Bounds.Width * p;
        MacNative.DockBadge(Fmt.Pct(p));
        var el = _clock.Elapsed.TotalSeconds;
        TxtStatus.Text = Loc.F("status.progress", done, _batch.Count, Fmt.Pct(p), Fmt.Time(el)) + Batch.Eta(p, el);
    }

    void Finish(List<Item> run, bool cancelled)
    {
        StatusFill.Width = 0; MacNative.DockBadge(null);
        if (App.Quitting) return;
        var sum = Batch.Summarize(run, cancelled, _clock.Elapsed.TotalSeconds);
        TxtStatus.Text = sum.Status;
        bool away = !IsActive || WindowState == WindowState.Minimized || !IsVisible;
        if (!cancelled)
        {
            if (sum.Ok > 0 && S.Sound) Files.Ding();
            if (sum.Failed > 0 && !Ff.Available && run.Any(i => i.State == State.Error && Runner.NeedsFfmpeg(i, i.Target))) ShowFfmpegError();
            else if (sum.Ok > 0)
            {
                if (S.OpenWhenDone && sum.Outputs.Count > 0) Runner.OpenFolder(sum.Outputs[0]);
                ShowToast(sum.Toast, Loc.T("toast.show"), () => Runner.OpenFolder(sum.Outputs[0]), sum.Failed > 0 ? ToastKind.Warning : ToastKind.Success);
            }
            else if (sum.Failed > 0) ShowToast(Loc.F("toast.failed", sum.Failed), kind: ToastKind.Error);
            // working in another app: tell them in the corner (the toast in the window is not visible)
            if (away && (sum.Ok > 0 || sum.Failed > 0)) { MacNative.DockBounce(); Notice.Show(NoticeInfo.From(run)); }
        }
        Refresh(); BuildPanel(true);
    }

    void ShowFfmpegError() => ShowToast(FfmpegSetup.LastError, Loc.T("ffmpeg.retry"), () =>
    {
        if (FfmpegSetup.Ensure(true) == null) { ShowFfmpegError(); return; }
        UpdateEngineText(); LoadInfo(Items.Where(i => i.Info == null).ToList());
    }, ToastKind.Error);
}
