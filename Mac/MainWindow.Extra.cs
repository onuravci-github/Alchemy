using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace Alchemy;

/// <summary>Cards over the window (settings, help, edit, questions) and the toast.</summary>
public partial class MainWindow
{
    // ================= cards over the window =================
    Panel _layer;
    Action _layerClosed;
    Func<Key, bool> _layerKey;   // Return and Space while the card is open; true: used

    /// <summary>Shows a card over the window; Esc or a click outside closes it. Only one at a time.</summary>
    void ShowLayer(Control content, double width, bool corner, Action closed = null, Func<Key, bool> key = null)
    {
        CloseLayer();
        var card = new Border
        {
            Background = Ui.Res(corner ? "CardHi" : "Panel"), BorderBrush = Ui.Res("EdgeHi"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(corner ? 14 : 16), Width = width,
            Padding = corner ? new Thickness(20, 16, 6, 16) : new Thickness(22, 16, 22, 18), Child = content, BoxShadow = BoxShadows.Parse("0 8 32 0 #90000000"),
            Margin = corner ? new Thickness(0, 56, 12, 20) : new Thickness(24, 20), HorizontalAlignment = corner ? HorizontalAlignment.Right : HorizontalAlignment.Center, VerticalAlignment = corner ? VerticalAlignment.Top : VerticalAlignment.Center,
        };
        var ov = new Panel { Background = corner ? Brushes.Transparent : Ui.Hex("#B0000000"), Focusable = true, Children = { card } };
        Grid.SetRowSpan(ov, 3);
        ov.PointerPressed += (_, e) => { if (e.Source == ov) CloseLayer(); };
        _layer = ov; _layerClosed = closed; _layerKey = key;
        Root.Children.Add(ov);
        Dispatcher.UIThread.Post(() => ov.Focus());
    }

#if LOCAL_TESTS
    public bool CardOpen => _layer != null;
    public void CloseCard() => CloseLayer();
#endif

    void CloseLayer()
    {
        if (_layer == null) return;
        Root.Children.Remove(_layer); _layer = null; _layerKey = null;
        FocusRow();
        var c = _layerClosed; _layerClosed = null; c?.Invoke();
    }

    /// <summary>
    /// A question with Cancel (left) and one more button (right); true if that was chosen. Return presses it, except where something is lost
    /// for good (<paramref name="danger"/>): then it has to be clicked. Esc always cancels.
    /// </summary>
    public Task<bool> Ask(string text, string ok, string cancel = null, bool danger = false)
    {
        var done = new TaskCompletionSource<bool>(); bool yes = false;
        var no = Ui.Button(null, cancel ?? Loc.T("edit.cancel"), CloseLayer); no.MinWidth = 90; no.Height = 34;
        var go = Ui.Button(null, ok, () => { yes = true; CloseLayer(); }, danger ? "danger" : "big"); go.Height = 34; go.MinWidth = 110;
        var row = Ui.Row(8, no, go); row.HorizontalAlignment = HorizontalAlignment.Right; row.Margin = new Thickness(0, 18, 0, 0);
        ShowLayer(Ui.Col(6, Ui.Text(AppPaths.Name, 16, bold: true), Ui.Text(text, 13, "Sub", wrap: true), row), 420, false, () => done.TrySetResult(yes), k => { if (k != Key.Enter || danger) return false; yes = true; CloseLayer(); return true; });
        return done.Task;
    }

    // ================= settings =================
    static Border Line(double top = 6) => new() { Height = 1, Background = Ui.Res("Line"), Margin = new Thickness(0, top, 0, 12) };
    static TextBlock Head(string text, double size = 13, double bottom = 8) { var t = Ui.Text(text, size, bold: true, margin: new Thickness(0, 0, 0, bottom)); t.HorizontalAlignment = HorizontalAlignment.Left; return t; }

    public void ShowSettings()
    {
        var b = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        void Add(Control c) => b.Children.Add(c);
        CheckBox Sw(string text, bool v, Action<bool> set, string tip = null) { var c = Ui.Switch(text, v, x => { set(x); S.Save(); }, tip); Add(c); return c; }

        Add(Head(Loc.T("settings.title"), 16, 12));
        Add(Ui.Labeled("Language / Dil", Ui.Combo([("macOS (" + (Loc.SystemLang() == "tr" ? "Türkçe" : "English") + ")", ""), ("English", "en"), ("Türkçe", "tr")], S.Language ?? "", v =>
        {
            S.Language = v; S.Save();
            if ((v == "" ? Loc.SystemLang() : v) == Loc.Lang) return;
            if (_running) { ShowToast(Loc.T("settings.restartLater")); return; }
            Dispatcher.UIThread.Post(App.ChangeLanguage);
        }), 110));

        bool gpu = Ff.Available && Ff.Gpu;
        Sw(Loc.T("settings.gpu"), S.UseGpu && gpu, v => S.UseGpu = v, Loc.T(gpu ? "settings.gpu.tipOn" : "settings.gpu.tipOff")).IsEnabled = gpu;
        Sw(Loc.T("settings.keepDates"), S.KeepDates, v => S.KeepDates = v, Loc.T("settings.keepDates.tip"));
        Sw(Loc.T("settings.overwrite"), S.Overwrite, v => S.Overwrite = v, Loc.T("settings.overwrite.tip"));
        Sw(Loc.T("settings.openWhenDone"), S.OpenWhenDone, v => S.OpenWhenDone = v);
        Sw(Loc.T("settings.sound"), S.Sound, v => S.Sound = v);
        Sw(Loc.T("settings.notifications"), S.Notifications, v => S.Notifications = v, Loc.T("settings.notifications.tip"));
        var par = Ui.Combo([(Loc.T("settings.parallelAuto"), 0), .. new[] { 1, 2, 4, 8 }.Select(n => (Loc.F("settings.parallelN", n), n))], S.Parallel, v => { S.Parallel = v; S.Save(); });
        par.Margin = new Thickness(0, 0, 0, 10); Add(Ui.Tip(par, Loc.T("settings.parallel.tip")));

        Add(Line());
        Add(Head(Loc.T("mac.finder")));
        var qa = Sw(Loc.F("settings.contextMenu", Loc.T("shell.convertWith")), Finder.On, v => { if (Finder.Set(v)) S.ContextMenu = v; else ShowToast(Loc.T("mac.finder.failed"), kind: ToastKind.Warning); }, Loc.T("settings.contextMenu.tip"));
        Add(Ui.Text(Loc.T("mac.finder.more"), 12, "Dim", margin: new Thickness(0, -2, 0, 8), wrap: true));

        Add(Line());
        if (MacUpdate.CanUpdate) Sw(Loc.T("update.auto"), S.AutoUpdateCheck, v => S.AutoUpdateCheck = v, Loc.T("update.auto.tip"));
        var row = Ui.Row(8, MacUpdate.CanUpdate ? Ui.Button(null, Loc.T("update.check"), () => { CloseLayer(); _ = MacUpdate.Check(true); }) : null, Ui.Button(null, Loc.T("settings.openLog"), () => Runner.Open(Ff.LogPath)));
        Add(row);

        Add(Line(14));
        Add(Head("Creaps", bottom: 4));
        // the Hub's Mac version is offered here once it is installed
        if (new[] { "/Applications", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications") }.Any(d => Directory.Exists(Path.Combine(d, "Creaps Hub.app"))))
        {
            var hub = Ui.Button("\uE71D", Loc.T("creaps.hubOpen"), () => { Files.OpenApp("Creaps.Hub"); CloseLayer(); }, "link", Loc.T("creaps.hubAbout")); hub.HorizontalAlignment = HorizontalAlignment.Left; hub.Margin = new Thickness(-6, 0, 0, 0); Add(hub);
        }
        var fb = Ui.Button("\uE715", Loc.T("creaps.feedback"), () => { SendFeedback(); CloseLayer(); }, "link", Loc.T("creaps.feedbackTip")); fb.HorizontalAlignment = HorizontalAlignment.Left; fb.Margin = new Thickness(-6, 0, 0, 0);
        Add(fb);
        Add(Ui.Tip(Ui.Text($"ffmpeg: {FfmpegWhere()}\n{AppPaths.Name} {MacUpdate.Version} · © 2026 Onur AVCI · Creaps", 12, "Dim", margin: new Thickness(0, 10, 0, 0), wrap: true), Ff.FFmpeg));
        ShowLayer(new ScrollViewer { Content = b }, 400, true);
    }

    /// <summary>Where ffmpeg comes from, in words (no path on screen).</summary>
    static string FfmpegWhere()
    {
        if (!Ff.Available) return Loc.T("settings.none");
        var dir = Path.GetDirectoryName(Ff.FFmpeg) ?? "";
        if (dir == Ff.BundleDir || dir.StartsWith(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return Loc.T("settings.ffBundled");
        return Loc.T(dir.Equals(AppPaths.SharedFfmpeg, StringComparison.OrdinalIgnoreCase) ? "settings.ffShared" : "settings.ffPath");
    }

    static void SendFeedback()
    {
        var subject = Loc.F("mac.feedback.subject", MacUpdate.Version);
        var body = Loc.F("mac.feedback.body", MacUpdate.Version, Environment.OSVersion.Version, RuntimeInformation.OSArchitecture);
        Files.OpenUrl("mailto:creapsgame@gmail.com?subject=" + Uri.EscapeDataString(subject) + "&body=" + Uri.EscapeDataString(body));
    }

    // ================= help =================
    public void ShowHelp()
    {
        var b = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
        b.Children.Add(Head(Loc.T("help.title"), 16, 10));
        foreach (var k in new[] { "video", "audio", "image", "pdf", "data", "batch", "finder", "keys" })
        {
            string key = k is "data" or "finder" ? "mac.help." + k : "help." + k;
            var h = Ui.Text(Loc.T(key), 13, bold: true, wrap: true); h.VerticalAlignment = VerticalAlignment.Top;
            var g = Ui.Grid("96,*", "Auto", (h, 0, 0), (Ui.Text(Loc.T(key + ".text"), 13, "Sub", wrap: true), 1, 0));
            g.Margin = new Thickness(0, 0, 0, 10); b.Children.Add(g);
        }
        ShowLayer(new ScrollViewer { Content = b }, 500, true);
    }

    // ================= edit =================
    public void OpenEditor(Item it)
    {
        if (it == null || it.IsRunning || !it.CanEdit) return;
        if (it.Info == null) { try { it.Info = Ff.Info(it.Path); } catch { } }
        var view = new EditView(it, Math.Max(300, Bounds.Height - 190));
        view.Closed += applied =>
        {
            CloseLayer();
            if (!applied) return;
            if (it.IsDone || it.IsError) it.Reset();
            BuildPanel(true);   // the trim fields in the panel show the new range
        };
        ShowLayer(view, 640, false, view.Stop, k => { if (k == Key.Enter) view.Apply(); else view.TogglePlay(); return true; });
        Editor = view;
    }
    public EditView Editor { get; private set; }

    // ================= toast =================
    readonly Border Toast = new(), ToastBadge = new() { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), VerticalAlignment = VerticalAlignment.Center }, ToastAccent = new() { Width = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10) };
    readonly GlyphIcon ToastGlyph = Ui.Icon("\uE946", 13, Brushes.White);
    readonly TextBlock ToastText = Ui.Text("", 13);
    Button ToastBtn;
    DispatcherTimer _toastTimer;
    Action _toastAction;
    public enum ToastKind { Info, Success, Warning, Error }

    Control BuildToast()
    {
        ToastBadge.Child = ToastGlyph; ToastText.TextWrapping = TextWrapping.Wrap; ToastText.MaxWidth = 430;
        ToastBtn = Ui.Button(null, "", () => { Toast.IsVisible = false; _toastAction?.Invoke(); }); ToastBtn.Padding = new Thickness(11, 5);
        var row = Ui.Row(12, ToastBadge, ToastText, ToastBtn); row.Margin = new Thickness(16, 10, 12, 10);
        Toast.Child = new Panel { Children = { ToastAccent, row } };
        Toast.IsVisible = false; Toast.HorizontalAlignment = HorizontalAlignment.Center; Toast.VerticalAlignment = VerticalAlignment.Bottom; Toast.Margin = new Thickness(12, 0, 404, 22);
        Toast.Background = Ui.Res("Panel"); Toast.CornerRadius = new CornerRadius(14); Toast.BorderBrush = Ui.Hex("#2E3448"); Toast.BorderThickness = new Thickness(1); Toast.BoxShadow = BoxShadows.Parse("0 6 26 0 #80000000");
        Toast.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }, new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(260) }];
        Grid.SetRow(Toast, 1);
        return Toast;
    }

    /// <summary>Message in the window, in the same style as the corner notification: badge + text + optional action.</summary>
    public void ShowToast(string text, string button = null, Action action = null, ToastKind kind = ToastKind.Info)
    {
        ToastText.Text = text;
        (ToastGlyph.Glyph, ToastBadge.Background, ToastAccent.Background) = kind switch
        {
            ToastKind.Success => ("\uE73E", Ui.Res("Green"), Ui.Res("Grad")),
            ToastKind.Warning => ("\uE7BA", Ui.Res("Amber"), Ui.Res("Amber")),
            ToastKind.Error => ("\uE783", Ui.Res("Red"), Ui.Res("Red")),
            _ => ("\uE946", Ui.Res("Grad"), Ui.Res("Grad")),
        };
        ToastBtn.IsVisible = button != null; ToastBtn.Content = button; _toastAction = action;
        Toast.Opacity = 0; Toast.RenderTransform = TransformOperations.Parse("translateY(16px)"); Toast.IsVisible = true;
        Dispatcher.UIThread.Post(() => { Toast.Opacity = 1; Toast.RenderTransform = TransformOperations.Parse("translateY(0px)"); }, DispatcherPriority.Loaded);
        _toastTimer?.Stop();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(button != null ? 7 : 4) };
        _toastTimer.Tick += (_, _) => { _toastTimer.Stop(); Toast.IsVisible = false; };
        _toastTimer.Start();
    }
}
