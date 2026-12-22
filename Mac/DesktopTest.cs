#if LOCAL_TESTS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Alchemy;

/// <summary>
/// On a real Mac with a desktop: the real app with its real window. Are the red, yellow and green buttons in the middle of the bar, does a click reach
/// the app's own buttons in it, are the menus there and in one language? Ends the program itself, also when something hangs (exit code 124).
/// </summary>
static class DesktopTest
{
    static int _failed;
    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "_exit")] static extern void EndNow(int code);
    static void Check(string name, bool ok, object info = null) { if (!ok) _failed++; Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name + (info == null ? "" : "  [" + info + "]")); Console.Out.Flush(); }

    public static int Run()
    {
        if (!OperatingSystem.IsMacOS()) { Console.WriteLine("only on a Mac"); return 2; }
        new Thread(() => { Thread.Sleep(90_000); Console.WriteLine("FAIL  desktop test: not finished after 90 s"); Console.Out.Flush(); EndNow(124); }) { IsBackground = true }.Start();
        App.Started = () => DispatcherTimer.RunOnce(async () =>
        {
            try { await Test(); } catch (Exception e) { Check("no exception", false, e); }
            Console.WriteLine($"desktop: {(_failed == 0 ? "all passed" : _failed + " failed")}"); Console.Out.Flush();
            EndNow(_failed == 0 ? 0 : 1);   // the result is printed; how the app ends is tested with the packed app
        }, TimeSpan.FromSeconds(3));
        return Program.Build().StartWithClassicDesktopLifetime([]);
    }

    static async Task Test()
    {
        var w = App.Main; Check("main window is open", w is { IsVisible: true }); if (w == null) return;
        var h = w.TryGetPlatformHandle(); Check("it is an NSWindow", h?.HandleDescriptor == "NSWindow", h?.HandleDescriptor); if (h == null) return;
        void Buttons(string when) { var (x, y, _) = MacNative.WindowButtonPlace(h.Handle, 0, 0); Check("window buttons in the middle of the bar, " + when, Math.Abs(y - 26) <= 1.5 && x is > 24 and < 32, $"{x:0.#}, {y:0.#}"); }
        Buttons("at the start");
        w.Width = 1100; await Task.Delay(800); Buttons("after a change of size");
        Button settings = w.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == Loc.T("main.settings.tip"));
        var c = settings.TranslatePoint(new Point(settings.Bounds.Width / 2, settings.Bounds.Height / 2), w).Value;
        Check("logo, names and icons are on the same line", Math.Abs(c.Y - 26) <= 1.5, c);
        MacNative.Click(h.Handle, c.X, c.Y); await Task.Delay(700); Check("a click in the bar reaches the settings button", w.CardOpen, MacNative.WindowButtonPlace(h.Handle, c.X, c.Y).hit);
        w.CloseCard(); await Task.Delay(300);
        foreach (var (state, name) in new[] { (WindowState.Maximized, "zoomed"), (WindowState.Normal, "back to normal") }) { w.WindowState = state; await Task.Delay(2000); Buttons(name); }
        w.WindowState = WindowState.FullScreen; await Task.Delay(3500); w.WindowState = WindowState.Normal; await Task.Delay(3500); Buttons("after full screen");
        Check("the menus are at the top of the screen", NativeMenu.GetIsNativeMenuExported(w));
        var app = NativeMenu.GetMenu(Application.Current).Items.OfType<NativeMenuItem>().Select(i => i.Header).ToList(); Check("app menu", app.Contains(Loc.T("mac.bar.quit")) && app.Contains(Loc.T("mac.bar.about")) && app.Contains(Loc.T("mac.bar.hideOthers")), string.Join(" | ", app));
        var scr = w.Screens.ScreenFromWindow(w); Check("the window fits the screen", scr != null && w.Position.Y >= scr.WorkingArea.Y && w.Position.Y + w.Height * w.DesktopScaling <= scr.WorkingArea.Bottom + 1, $"{w.Position} {w.Width}×{w.Height} in {scr?.WorkingArea}");
        var n = Notice.Show(new NoticeInfo { Ok = 2, Bytes = 1000 }, true); await Task.Delay(1200); Check("notification: bottom right above the Dock", n.Position.X + n.Width * n.DesktopScaling <= scr.WorkingArea.Right + 1 && n.Position.Y + n.Height * n.DesktopScaling <= scr.WorkingArea.Bottom + 1 && n.Position.Y > scr.WorkingArea.Height / 2, $"{n.Position} {n.Width}×{n.Height}");
    }
}
#endif
