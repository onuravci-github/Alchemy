using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Alchemy;

/// <summary>
/// "Transformation complete" notification: a small card at the bottom right of the screen, above the Dock (the system's own ones are at the top). It is the app's own window:
/// the system's notifications need a signed app. Never takes the focus, stacks, and stays while the pointer is on it.
/// </summary>
public sealed class Notice : Window
{
    static readonly List<Notice> _open = new();
    public static int OpenCount => _open.Count;
    const double Side = 16;   // room for the shadow
    readonly Panel _root = new() { Margin = new Thickness(Side) };
    readonly DispatcherTimer _life = new();
    Action _main;
    bool _closing, _isUpdate;
    public Action ToggleNotes { get; private set; }

    /// <summary>Shows the result of a batch unless notifications are turned off. Returns it (or null).</summary>
    public static Notice Show(NoticeInfo info, bool force = false)
    {
        if (!force && !Program.S.Notifications) return null;
        return Open(new Notice(info));
    }

    /// <summary>"Alchemy 0.0.2 is ready": What's new, Update / Later / Skip this version.</summary>
    public static Notice ShowUpdate(string version, string notes, Action update, Action skip)
    {
        foreach (var o in _open.Where(o => o._isUpdate).ToList()) o.Close();
        return Open(new Notice(version, notes, update, skip));
    }

    static Notice Open(Notice n)
    {
        _open.Add(n);
        n.Closed += (_, _) => { _open.Remove(n); foreach (var o in _open) o.Place(); App.QuitIfIdle(); };
        n.Show();
        return n;
    }

    public static void CloseAll() { foreach (var n in _open.ToList()) n.Close(); }

    // ---------------- building ----------------
    Notice(string version, string notes, Action update, Action skip)
    {
        _isUpdate = true;
        var sp = Body(Loc.F("update.ready", AppPaths.Name, version), Loc.T("update.later"));
        sp.Children.Add(Ui.Text(Loc.T("update.sub"), 13, "Sub", margin: new Thickness(0, 3, 0, 0), wrap: true));
        var text = NoticeInfo.PlainNotes(notes);
        if (text.Length > 0)
        {
            // folded by default so the card stays small
            var box = new ScrollViewer { MaxHeight = 150, IsVisible = false, Margin = new Thickness(0, 6, 0, 0), Content = Ui.Text(text, 13, margin: new Thickness(0, 0, 14, 0), wrap: true) };
            var toggle = Ui.Button("\uE70D", Loc.T("update.whatsNew"), null, "link", glyphSize: 11);
            toggle.Foreground = Ui.Hex("#8FB4FF"); toggle.HorizontalAlignment = HorizontalAlignment.Left; toggle.Margin = new Thickness(-6, 3, 0, 0); toggle.Padding = new Thickness(6, 3);
            var arrow = (GlyphIcon)((StackPanel)toggle.Content).Children[0];
            ToggleNotes = () => { box.IsVisible = !box.IsVisible; arrow.Glyph = box.IsVisible ? "\uE70E" : "\uE70D"; };
            toggle.Click += (_, _) => ToggleNotes();
            sp.Children.Add(toggle); sp.Children.Add(box);
        }
        sp.Children.Add(Buttons(Btn(Loc.T("update.update"), "\uE896", true, () => { Dismiss(); update(); }), Btn(Loc.T("update.later"), null, false, Dismiss), Btn(Loc.T("update.skip"), null, false, () => { skip(); Dismiss(); })));
        Frame(Emblem("Blue", "\uE896"), sp, "Grad", 30);
    }

    Notice(NoticeInfo info)
    {
        bool allBad = info.Ok == 0 && info.Failed > 0;
        string firstOut = info.Outputs.FirstOrDefault();
        _main = firstOut != null ? () => Runner.OpenFolder(firstOut) : null;
        var sp = Body(Loc.T(allBad ? "notice.failedTitle" : "notice.title"), Loc.T("notice.close"));

        // "3 files · 12.4 MB · saved 2 MB" or the single file's name
        if (info.Ok > 0)
        {
            string what = info.Ok == 1 && firstOut != null ? Path.GetFileName(firstOut) : Loc.F("notice.files", info.Ok);
            sp.Children.Add(Ui.Tip(Ui.Text(what + "  ·  " + Fmt.Bytes(info.Bytes) + (info.Saved != null ? "  ·  " + Loc.F("status.saved", info.Saved) : ""), 13, "Sub", margin: new Thickness(0, 3, 0, 0)), firstOut));
        }
        if (info.Failed > 0)
        {
            var f = Ui.Text(Loc.F("notice.failedCount", info.Failed), 13, bold: true, margin: new Thickness(0, 5, 0, 0)); f.Foreground = Ui.Hex("#FF8FA3"); sp.Children.Add(f);
            foreach (var (name, reason) in info.Errors.Take(2))
            {
                var t = Ui.Text(name + " — " + reason, 12, margin: new Thickness(0, 2, 0, 0), wrap: true);
                t.Foreground = Ui.Hex("#E7A3B1"); t.MaxLines = 2; t.TextTrimming = TextTrimming.CharacterEllipsis; sp.Children.Add(t);
            }
            if (info.Errors.Count > 2) sp.Children.Add(Ui.Text(Loc.F("notice.more", info.Errors.Count - 2), 12, "Dim", margin: new Thickness(0, 2, 0, 0)));
        }
        if (firstOut != null)
            sp.Children.Add(Buttons(Btn(Loc.T("quick.showInFolder"), "\uE838", true, () => { Runner.OpenFolder(firstOut); Dismiss(); }),
                info.Outputs.Count == 1 && File.Exists(firstOut) ? Btn(Loc.T("quick.open"), "\uE8E5", false, () => { Runner.Open(firstOut); Dismiss(); }) : null));
        Frame(Emblem(allBad ? "Red" : info.Failed > 0 ? "Amber" : "Green", allBad ? "\uE711" : info.Failed > 0 ? "\uE7BA" : "\uE73E"), sp, allBad ? "Red" : "Grad", info.Failed > 0 ? 12 : firstOut != null ? 8 : 6);
    }

    StackPanel Body(string title, string closeTip)
    {
        var close = Ui.Button("\uE8BB", null, Dismiss, "icon", closeTip, 11); close.Width = 28; close.Height = 28; close.Margin = new Thickness(0, -6, -4, -4);
        var t = Ui.Text(title, 15, bold: true);
        var sp = Ui.Col(0, Ui.Grid("*,Auto", "Auto", (t, 0, 0), (close, 1, 0)));
        sp.Margin = new Thickness(12, 0, 0, 0); sp.VerticalAlignment = VerticalAlignment.Center;
        return sp;
    }

    static WrapPanel Buttons(params Control[] c) { var w = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) }; w.Children.AddRange(c.Where(x => x != null)); return w; }
    static Button Btn(string text, string glyph, bool primary, Action a) { var b = Ui.Button(glyph, text, a, primary ? "primary" : "", glyphSize: 13); b.Padding = new Thickness(12, 6); b.Margin = new Thickness(0, 0, 8, 4); return b; }

    void Frame(Control emblem, Control text, string accent, int seconds)
    {
        Title = AppPaths.Name;
        WindowDecorations = WindowDecorations.None; Background = Brushes.Transparent; TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Topmost = true; ShowInTaskbar = false; ShowActivated = false; CanResize = false; Focusable = false; Width = 424; Height = 130;

        var grid = Ui.Grid("58,*", "Auto", (emblem, 0, 0), (text, 1, 0)); grid.Margin = new Thickness(16, 14, 12, 12);
        var card = new Border
        {
            Background = Ui.Res("Panel"), CornerRadius = new CornerRadius(16), BorderBrush = Ui.Hex("#2E3448"), BorderThickness = new Thickness(1), BoxShadow = BoxShadows.Parse("0 4 14 0 #80000000"),
            Child = new Panel { Children = { new Border { Width = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14), Background = Ui.Res(accent) }, grid } },
        };
        if (_main != null)
        {
            card.Cursor = new Cursor(StandardCursorType.Hand);
            // buttons handle their own clicks, so this is the rest of the card
            card.PointerPressed += (_, e) => { if (!e.Handled && e.GetCurrentPoint(card).Properties.IsLeftButtonPressed) { _main(); Dismiss(); } };
        }
        _root.Children.Add(card);
        var host = new TallHost { Child = _root, HeightChanged = h => { Height = h; Place(); } };
        Content = host;

        // longer with actions or errors, paused while the pointer is on it
        _life.Interval = TimeSpan.FromSeconds(seconds);
        _life.Tick += (_, _) => Dismiss();
        PointerEntered += (_, _) => _life.Stop();
        PointerExited += (_, _) => { if (!_closing) _life.Start(); };
        Opened += (_, _) => { Place(); Appear(); _life.Start(); };
        Closed += (_, _) => _life.Stop();
    }

    /// <summary>The Alchemy mark with a small badge: green check = done, amber = done with errors, red = failed.</summary>
    static Control Emblem(string color, string glyph)
    {
        var logo = Ui.LogoImage(48);
        // one swirl, like something being transmuted
        var spin = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(950), Easing = new QuarticEaseOut(), FillMode = FillMode.Both,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RotateTransform.AngleProperty, -540d), new Setter(ScaleTransform.ScaleXProperty, 0.55), new Setter(ScaleTransform.ScaleYProperty, 0.55) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RotateTransform.AngleProperty, 0d), new Setter(ScaleTransform.ScaleXProperty, 1d), new Setter(ScaleTransform.ScaleYProperty, 1d) } },
            },
        };
        logo.AttachedToVisualTree += (_, _) => _ = spin.RunAsync(logo);
        var badge = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Ui.Res(color), BorderBrush = Ui.Res("Panel"), BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Child = Ui.Icon(glyph, 11, Brushes.White) };
        return new Panel { Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0), Children = { logo, badge } };
    }

    // ---------------- placement / animation ----------------
    /// <summary>Bottom right above the Dock, on the screen of the main window; more than one: on top of each other.</summary>
    void Place()
    {
        var scr = (App.Main is { IsVisible: true } m ? m.Screens.ScreenFromWindow(m) : null) ?? Screens.Primary ?? Screens.All.FirstOrDefault();
        if (scr == null) return;
        double k = DesktopScaling, y = scr.WorkingArea.Bottom;
        foreach (var n in _open.TakeWhile(n => n != this)) y -= (n.Height - 14) * k;
        Position = new PixelPoint((int)(scr.WorkingArea.Right - Width * k), (int)(y - Height * k));
    }

    void Appear()
    {
        _root.Opacity = 0; _root.RenderTransform = TransformOperations.Parse("translateX(70px)");
        _root.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(240) }, new TransformOperationsTransition { Property = RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(420), Easing = new CubicEaseOut() }];
        Dispatcher.UIThread.Post(() => { _root.Opacity = 1; _root.RenderTransform = TransformOperations.Parse("translateX(0px)"); }, DispatcherPriority.Loaded);
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true; _life.Stop();
        _root.Opacity = 0; _root.RenderTransform = TransformOperations.Parse("translateX(40px)");
        DispatcherTimer.RunOnce(Close, TimeSpan.FromMilliseconds(240));
    }
}
