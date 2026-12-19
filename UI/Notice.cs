using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Alchemy;

/// <summary>What a finished conversion reports in the corner notification.</summary>
public sealed class NoticeInfo
{
    public int Ok, Failed;
    public long Bytes;                       // total size of the outputs
    public string Saved;                     // "1.2 MB" saved, or null
    public List<string> Outputs = new();     // produced files/folders
    public List<(string name, string reason)> Errors = new();

    /// <summary>Summary of a finished batch (done and failed items).</summary>
    public static NoticeInfo From(IEnumerable<Item> items)
    {
        var list = items.ToList();
        var done = list.Where(i => i.IsDone).ToList();
        long before = done.Where(i => i.OutputFolder == null).Sum(i => i.Size);
        long after = done.Where(i => i.OutputFolder == null).Sum(i => i.OutSize);
        var outs = done.SelectMany(i => i.OutputFolder != null ? (IEnumerable<string>)[i.OutputFolder] : i.Outputs).Distinct().ToList();
        return new NoticeInfo
        {
            Ok = done.Count,
            Failed = list.Count(i => i.State == State.Error),
            Bytes = outs.Sum(o => File.Exists(o) ? new FileInfo(o).Length : 0) + done.Where(i => i.OutputFolder != null).Sum(i => i.OutSize),
            Saved = before > after * 1.05 && after > 0 ? Fmt.Bytes(before - after) : null,
            Outputs = outs,
            Errors = list.Where(i => i.State == State.Error).Select(i => (i.Name, i.Message ?? Loc.T("state.error"))).ToList(),
        };
    }
}

/// <summary>
/// "Transformation complete" notification: a borderless card at the bottom-right of the active monitor.
/// Never takes focus (WS_EX_NOACTIVATE), stays out of the taskbar and Alt+Tab, stacks, pauses while hovered,
/// and keeps quiet in fullscreen apps / presentation mode (errors still show during Do Not Disturb).
/// </summary>
public sealed class Notice : Window
{
    static readonly List<Notice> _open = new();
    FrameworkElement _slide;
    DispatcherTimer _life;
    Action _main;
    bool _closing;

    /// <summary>Animations off when Windows "show animations" is off.</summary>
    static bool Motion => SystemParameters.ClientAreaAnimation;

    // ---------------- public entry ----------------

    /// <summary>Shows the notification unless turned off or the user should not be disturbed. Returns it (or null).</summary>
    public static Notice Show(NoticeInfo info, bool force = false)
    {
        if (!force)
        {
            if (!Program.S.Notifications) return null;
            var q = Quiet.Now();
            if (q == Quiet.Level.Silent) { Ff.Log("notification skipped: fullscreen/presentation"); return null; }
            if (q == Quiet.Level.ImportantOnly && info.Failed == 0) { Ff.Log("notification skipped: do not disturb"); return null; }
        }
        var n = new Notice(info);
        _open.Add(n);
        n.Closed += (_, _) => { _open.Remove(n); foreach (var o in _open) o.Place(); };
        n.Show();
        return n;
    }

    /// <summary>
    /// "Alchemy 0.0.2 is ready": What's new, Update / Later / Skip this version.
    /// Automatic checks stay quiet in fullscreen and Do Not Disturb (returns null, so the check is repeated later).
    /// </summary>
    public static Notice ShowUpdate(string version, string notes, Action update, Action skip, bool force)
    {
        if (!force && Quiet.Now() != Quiet.Level.Normal) { Ff.Log("update notification postponed: user should not be disturbed"); return null; }
        foreach (var o in _open.Where(o => o._isUpdate).ToList()) o.Close();
        var n = new Notice(version, notes, update, skip);
        _open.Add(n);
        n.Closed += (_, _) => { _open.Remove(n); foreach (var o in _open) o.Place(); };
        n.Show();
        return n;
    }

    bool _isUpdate;
    Action _expand;
    /// <summary>Opens/closes "What's new" (same as clicking it).</summary>
    public void ToggleNotes() => _expand?.Invoke();

    Notice(string version, string notes, Action update, Action skip)
    {
        Setup();
        _isUpdate = true;
        var grid = new Grid { Margin = new Thickness(16, 14, 12, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(Emblem(Br("Blue"), "\uE896"));

        var sp = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(sp, 1);
        var head = new Grid();
        head.Children.Add(new TextBlock { Text = Loc.F("update.ready", AppPaths.Name, version), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 30, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        var close = new Button { Style = (Style)Application.Current.FindResource("IconBtn"), Content = "\uE8BB", FontSize = 10, Width = 26, Height = 24,
                                 HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, -2, 0),
                                 Focusable = false, ToolTip = Loc.T("update.later") };
        close.Click += (_, _) => Dismiss();
        head.Children.Add(close);
        sp.Children.Add(head);
        sp.Children.Add(new TextBlock { Text = Loc.T("update.sub"), Foreground = Br("Sub"), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });

        // What's new: folded by default so the card stays small
        var notesText = PlainNotes(notes);
        if (notesText.Length > 0)
        {
            var box = new ScrollViewer
            {
                MaxHeight = 150, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0), Focusable = false,
                Content = new TextBlock { Text = notesText, Foreground = Br("Text"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 6, 0) }
            };
            var arrow = new TextBlock { Text = "\uE70D", FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 7, 0) };
            var toggle = new StackPanel { Orientation = Orientation.Horizontal, Cursor = Cursors.Hand, Margin = new Thickness(0, 7, 0, 0), Background = Brushes.Transparent };
            toggle.Children.Add(arrow);
            toggle.Children.Add(new TextBlock { Text = Loc.T("update.whatsNew"), VerticalAlignment = VerticalAlignment.Center });
            TextElement.SetForeground(toggle, Hex("#8FB4FF"));
            _expand = () =>
            {
                bool open = box.Visibility != Visibility.Visible;
                box.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                arrow.Text = open ? "\uE70E" : "\uE70D";
                Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
            };
            toggle.MouseLeftButtonUp += (_, e) => { e.Handled = true; _expand(); };
            sp.Children.Add(toggle);
            sp.Children.Add(box);
        }

        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(Btn(Loc.T("update.update"), "\uE896", true, () => { Dismiss(); update(); }));
        row.Children.Add(Btn(Loc.T("update.later"), null, false, Dismiss));
        row.Children.Add(Btn(Loc.T("update.skip"), null, false, () => { skip(); Dismiss(); }));
        sp.Children.Add(row);
        grid.Children.Add(sp);
        Frame(grid, Br("Grad"), 30);
    }

    /// <summary>Release notes (Markdown) as plain text: headings and emphasis dropped, list items as bullets.</summary>
    public static string PlainNotes(string md)
    {
        var lines = new List<string>();
        foreach (var raw in (md ?? "").Replace("\r", "").Split('\n'))
        {
            var l = raw.Trim();
            if (l.StartsWith("#")) l = l.TrimStart('#').Trim();
            if (l.StartsWith("- ") || l.StartsWith("* ")) l = "•  " + l[2..];
            l = l.Replace("**", "").Replace("`", "");
            if (l.Length == 0 && (lines.Count == 0 || lines[^1].Length == 0)) continue;
            lines.Add(l);
        }
        return string.Join("\n", lines).Trim();
    }

    public static void CloseAll() { foreach (var n in _open.ToList()) n.Close(); }

    // ---------------- building ----------------

    /// <summary>Window basics shared by both kinds of notice.</summary>
    void Setup()
    {
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false;
        SizeToContent = SizeToContent.Height; Width = 420;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13;
        Foreground = Br("Text");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Title = AppPaths.Name;
    }

    Notice(NoticeInfo info)
    {
        Setup();
        bool allBad = info.Ok == 0 && info.Failed > 0;
        string firstOut = info.Outputs.FirstOrDefault();
        _main = firstOut != null ? () => Runner.OpenFolder(firstOut) : null;

        var grid = new Grid { Margin = new Thickness(16, 14, 12, 14) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(58) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.Children.Add(Emblem(allBad ? Br("Red") : info.Failed > 0 ? Br("Amber") : Br("Green"), allBad ? "\uE783" : info.Failed > 0 ? "\uE7BA" : "\uE73E"));

        var sp = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(sp, 1);
        var head = new Grid();
        head.Children.Add(new TextBlock
        {
            Text = Loc.T(allBad ? "notice.failedTitle" : "notice.title"), FontSize = 15, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 30, 0), TextTrimming = TextTrimming.CharacterEllipsis
        });
        var close = new Button { Style = (Style)Application.Current.FindResource("IconBtn"), Content = "\uE8BB", FontSize = 10, Width = 26, Height = 24,
                                 HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, -4, -2, 0),
                                 Focusable = false, ToolTip = Loc.T("notice.close") };
        close.Click += (_, _) => Dismiss();
        head.Children.Add(close);
        sp.Children.Add(head);

        // "3 files · 12.4 MB · saved 2 MB" or the single file's name
        if (info.Ok > 0)
        {
            string what = info.Ok == 1 && firstOut != null ? Path.GetFileName(firstOut) : Loc.F("notice.files", info.Ok);
            string line = what + "  ·  " + Fmt.Bytes(info.Bytes) + (info.Saved != null ? "  ·  " + Loc.F("status.saved", info.Saved) : "");
            sp.Children.Add(new TextBlock { Text = line, Foreground = Br("Sub"), Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = firstOut });
        }
        if (info.Failed > 0)
        {
            sp.Children.Add(new TextBlock { Text = Loc.F("notice.failedCount", info.Failed), Foreground = Hex("#FF8FA3"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 5, 0, 0) });
            foreach (var (name, reason) in info.Errors.Take(2))
                sp.Children.Add(new TextBlock
                {
                    Text = name + " — " + reason, Foreground = Hex("#E7A3B1"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
                    MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0)
                });
            if (info.Errors.Count > 2)
                sp.Children.Add(new TextBlock { Text = Loc.F("notice.more", info.Errors.Count - 2), Foreground = Br("Dim"), FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
        }

        if (firstOut != null)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            row.Children.Add(Btn(Loc.T("quick.showInFolder"), "\uE838", true, () => { Runner.OpenFolder(firstOut); Dismiss(); }));
            if (info.Outputs.Count == 1 && File.Exists(firstOut))
                row.Children.Add(Btn(Loc.T("quick.open"), "\uE8E5", false, () => { Runner.Open(firstOut); Dismiss(); }));
            sp.Children.Add(row);
        }
        grid.Children.Add(sp);

        Frame(grid, allBad ? Br("Red") : Br("Grad"), info.Failed > 0 ? 12 : firstOut != null ? 8 : 6);
    }

    /// <summary>Card around the content: dark panel, gradient hairline, soft shadow; life time paused while hovered.</summary>
    void Frame(Grid grid, Brush accentBrush, int seconds)
    {
        // card: dark panel, gradient hairline on the left, soft shadow
        var accent = new Border { Width = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 14),
                                  Background = accentBrush };
        var inner = new Grid();
        inner.Children.Add(accent);
        inner.Children.Add(grid);
        var card = new Border
        {
            Background = Br("Panel"), CornerRadius = new CornerRadius(16), BorderBrush = Hex("#2E3448"), BorderThickness = new Thickness(1),
            Child = inner, Cursor = _main != null ? Cursors.Hand : null,
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Opacity = 0.5 }
        };
        if (_main != null) card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
            _main?.Invoke(); Dismiss();
        };
        var root = new Grid { Margin = new Thickness(16, 16, 16, 16) };
        root.Children.Add(card);
        Content = root;
        _slide = root;
        root.RenderTransform = new TranslateTransform(Motion ? 70 : 0, 0);
        Opacity = Motion ? 0 : 1;

        // life time: longer with actions/errors, paused while hovered
        _life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
        _life.Tick += (_, _) => Dismiss();
        MouseEnter += (_, _) => _life.Stop();
        MouseLeave += (_, _) => { if (!_closing) { _life.Stop(); _life.Start(); } };

        SourceInitialized += (_, _) => NoActivate();
        Loaded += (_, _) => { Place(); Appear(); _life.Start(); };
    }

    static T FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null && d is not T) d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    static Brush Br(string key) => (Brush)Application.Current.FindResource(key);
    static SolidColorBrush Hex(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }

    Button Btn(string text, string glyph, bool primary, Action a)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph != null) sp.Children.Add(new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = (Style)Application.Current.FindResource("Btn"), Content = sp, Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), Focusable = false };
        if (primary) { b.Background = Br("GradH"); b.BorderBrush = Brushes.Transparent; b.Foreground = Brushes.White; }
        b.Click += (_, _) => a();
        return b;
    }

    /// <summary>
    /// The Alchemy mark makes one swirl (the "transmutation"), a glow pulses out, then a badge pops in:
    /// green check = done, amber = done with errors, red = failed.
    /// </summary>
    static FrameworkElement Emblem(Brush badgeColor, string badgeGlyph)
    {
        var host = new Grid { Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        var glow = new Border { Width = 56, Height = 56, CornerRadius = new CornerRadius(28), Background = Hex("#309B5CFF"), RenderTransformOrigin = new Point(0.5, 0.5),
                                RenderTransform = new ScaleTransform(0.6, 0.6), Opacity = 0 };
        host.Children.Add(glow);
        var mark = new ContentControl { Content = Brand.LogoImage(), Width = 48, Height = 48, RenderTransformOrigin = new Point(0.5, 0.5), Focusable = false };
        var rot = new RotateTransform(0); var sc = new ScaleTransform(1, 1);
        mark.RenderTransform = new TransformGroup { Children = { sc, rot } };
        host.Children.Add(mark);
        var badge = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = badgeColor, BorderBrush = (Brush)Application.Current.FindResource("Panel"), BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 0),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(1, 1),
            Child = new TextBlock { Text = badgeGlyph, FontFamily = (FontFamily)Application.Current.FindResource("Icons"), FontSize = 10, Foreground = Brushes.White,
                                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.Bold }
        };
        host.Children.Add(badge);
        if (!Motion) return host;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        host.Loaded += (_, _) =>
        {
            // swirl: 1.5 turns with a slight shrink-and-grow, like something being transmuted
            rot.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-540, 0, TimeSpan.FromMilliseconds(950)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
            var s = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(950) };
            s.KeyFrames.Add(new EasingDoubleKeyFrame(0.55, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            s.KeyFrames.Add(new EasingDoubleKeyFrame(0.8, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(500))));
            s.KeyFrames.Add(new EasingDoubleKeyFrame(1.08, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(800))) { EasingFunction = ease });
            s.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(950))));
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, s);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, s);
            // glow ring pulses out when the swirl lands
            var gs = (ScaleTransform)glow.RenderTransform;
            var grow = new DoubleAnimation(0.6, 1.25, TimeSpan.FromMilliseconds(650)) { BeginTime = TimeSpan.FromMilliseconds(650), EasingFunction = ease };
            gs.BeginAnimation(ScaleTransform.ScaleXProperty, grow); gs.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            var fade = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(650) };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(650))));
            glow.BeginAnimation(OpacityProperty, fade);
            // badge pops in
            var bs = (ScaleTransform)badge.RenderTransform;
            var pop = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { BeginTime = TimeSpan.FromMilliseconds(820), EasingFunction = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut } };
            bs.ScaleX = bs.ScaleY = 0;
            bs.BeginAnimation(ScaleTransform.ScaleXProperty, pop); bs.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        };
        return host;
    }

    // ---------------- placement / animation ----------------

    /// <summary>Bottom-right of the work area of the monitor that holds the foreground window; stacked upward.</summary>
    void Place()
    {
        var wa = ActiveWorkArea();
        double y = wa.Bottom;
        foreach (var n in _open.TakeWhile(n => n != this)) y -= n.ActualHeight - 14;
        Left = wa.Right - ActualWidth;
        Top = y - ActualHeight;
    }

    Rect ActiveWorkArea()
    {
        try
        {
            var mon = MonitorFromWindow(GetForegroundWindow(), 2 /* MONITOR_DEFAULTTONEAREST */);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref mi))
            {
                var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
                var tl = m.Transform(new Point(mi.rcWork.Left, mi.rcWork.Top));
                var br = m.Transform(new Point(mi.rcWork.Right, mi.rcWork.Bottom));
                return new Rect(tl, br);
            }
        }
        catch { }
        return SystemParameters.WorkArea;
    }

    void Appear()
    {
        if (!Motion) return;
        BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(240)));
        ((TranslateTransform)_slide.RenderTransform).BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        _life.Stop();
        if (!Motion) { Close(); return; }
        var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        a.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, a);
        ((TranslateTransform)_slide.RenderTransform).BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(40, TimeSpan.FromMilliseconds(220)));
    }

    /// <summary>Clicking never activates the window (focus stays where the user is typing).</summary>
    void NoActivate()
    {
        var h = new WindowInteropHelper(this).Handle;
        int ex = GetWindowLong(h, GWL_EXSTYLE);
        SetWindowLong(h, GWL_EXSTYLE, ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW);
        HwndSource.FromHwnd(h)?.AddHook((IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled) =>
        {
            if (msg == WM_MOUSEACTIVATE) { handled = true; return (IntPtr)MA_NOACTIVATE; }
            return IntPtr.Zero;
        });
    }

    const int GWL_EXSTYLE = -20, WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }
}

/// <summary>Whether Windows says the user should not be disturbed right now.</summary>
public static class Quiet
{
    public enum Level { Normal, ImportantOnly, Silent }

    /// <summary>Test hook: forces a level (null = ask Windows).</summary>
    public static Level? Override;

    public static Level Now()
    {
        if (Override is Level o) return o;
        try
        {
            // fullscreen game/video, presentation mode, "busy" fullscreen app → nothing pops up
            if (SHQueryUserNotificationState(out int s) == 0 && s is 2 or 3 or 4) return Level.Silent;
        }
        catch { }
        return FocusAssistOn() ? Level.ImportantOnly : Level.Normal;
    }

    /// <summary>
    /// Do Not Disturb / Focus Assist (Windows 10/11). Windows has no public API for it; this reads the shell's
    /// WNF state "quiet hours profile" (0 = off, 1 = priority only, 2 = alarms only). Any failure counts as off.
    /// </summary>
    static bool FocusAssistOn()
    {
        try
        {
            var state = new WNF_STATE_NAME { Data0 = 0xA3BF1C75, Data1 = 0x0D83063E };
            int size = 4; int value = 0;
            int r = NtQueryWnfStateData(ref state, IntPtr.Zero, IntPtr.Zero, out _, ref value, ref size);
            return r == 0 && value > 0;
        }
        catch { return false; }
    }

    [StructLayout(LayoutKind.Sequential)] struct WNF_STATE_NAME { public uint Data0, Data1; }
    [DllImport("ntdll.dll")] static extern int NtQueryWnfStateData(ref WNF_STATE_NAME name, IntPtr typeId, IntPtr scope, out uint changeStamp, ref int buffer, ref int bufferSize);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
}
