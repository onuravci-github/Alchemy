using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Alchemy;

public partial class App : Application
{
    static MainWindow _main;
    static readonly List<QuickWindow> _quick = new();
    static bool _quitting, _started;
    /// <summary>The main window, or null while only the small window is open.</summary>
    public static MainWindow Main => _main;
    public static bool Quitting => _quitting;
#if LOCAL_TESTS
    public static Action Started;
#endif
    /// <summary>Is anything being converted, in any window?</summary>
    public static bool AnyRunning => _main?.Running == true || _quick.Any(q => q.Busy);

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        SetupMenu();   // must be here: Avalonia builds the app menu right after this and ignores a later one
    }

    static IClassicDesktopStyleApplicationLifetime Life => Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;

    public override void OnFrameworkInitializationCompleted()
    {
        if (Life is { } life)
        {
            Dispatcher.UIThread.UnhandledException += (_, e) => { Ff.Log("ERROR (UI): " + e.Exception); e.Handled = true; };
            TaskScheduler.UnobservedTaskException += (_, e) => { Ff.Log("ERROR (task): " + e.Exception); e.SetObserved(); };
            life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            life.Exit += (_, _) => { Program.S.Save(); Temp.Clean(); };
            // ⌘Q, log out: ask first if anything is being converted, also in a small window that was closed meanwhile
            life.ShutdownRequested += (_, e) => { if (!_quitting && AnyRunning) { e.Cancel = true; ShowMain(null); _main.AskQuit(); } };
            Ff.Warm();
            Dispatcher.UIThread.Post(NameSystemItems);
            // Finder hands files over as an event right after the start: only if none came, the main window opens
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime act) act.Activated += (_, e) =>
            {
                if (e is FileActivatedEventArgs f) FromFinder(f.Files.Select(x => x.TryGetLocalPath()).Where(p => p != null).ToList());
                else if (e.Kind == ActivationKind.Reopen && _started)   // a click on the Dock icon
                {
                    if (_main == null && _quick.LastOrDefault(q => q.IsVisible) is { } q) q.Activate(); else ShowMain(null);
                }
            };
            OneInstance.Listen(paths => Dispatcher.UIThread.Post(() => { if (paths.Count > 0) FromFinder(paths); else ShowMain(null); }));
            var args = life.Args?.Where(a => !a.StartsWith('-') && (File.Exists(a) || Directory.Exists(a))).ToList() ?? [];
            if (args.Count > 0) FromFinder(args);
            DispatcherTimer.RunOnce(() => {
                _started = true; if (_quick.Count == 0) ShowMain(null);
#if LOCAL_TESTS
                Started?.Invoke();
#endif
            }, TimeSpan.FromMilliseconds(OperatingSystem.IsMacOS() ? 350 : 10));
            DispatcherTimer.RunOnce(() => { Finder.Refresh(); MacUpdate.ReportFailed(); _ = MacUpdate.Check(false); }, TimeSpan.FromSeconds(6));
        }
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Files from Finder: into the open list if the main window is there, otherwise the small window.</summary>
    public static void FromFinder(List<string> paths)
    {
        if (paths.Count == 0) return;
        if (_main is { IsVisible: true }) { ShowMain(paths); return; }
        if (_quick.LastOrDefault() is { } open && open.Add(paths)) { open.Activate(); return; }
        var q = new QuickWindow();
        _quick.Add(q);
        q.Add(paths); q.Show(); q.Activate();
    }

    public static void ShowMain(List<string> paths)
    {
        if (_main == null)
        {
            _main = new MainWindow();
            _main.Closed += MainClosed;
        }
        _main.BringToFront();
        if (paths?.Count > 0) _main.AddPaths(paths);
    }

    static void MainClosed(object sender, EventArgs e) { if (sender == _main) { _main = null; QuitIfIdle(); } }
    public static void QuickClosed(QuickWindow q) { _quick.Remove(q); QuitIfIdle(); }

    /// <summary>Like on Windows, the app ends with its last window (a running conversion and a visible notification still count).</summary>
    public static void QuitIfIdle() => Dispatcher.UIThread.Post(() => { if (_main == null && _quick.Count == 0 && Notice.OpenCount == 0 && !MacUpdate.Installing) Quit(); });

    /// <summary>Opens the main window again in the other language; the list stays.</summary>
    public static void ChangeLanguage()
    {
        Loc.Init(Program.S.Language);
        Finder.Refresh();
        var old = _main; if (old == null) return;
        _main = new MainWindow(old.Items);
        _main.Closed += MainClosed;
        NameSystemItems();
        _main.Show(); _main.ShowSettings();
        old.Close();
    }

    readonly static List<(NativeMenuItem item, Func<string> text)> _menu = new();
    /// <summary>The app's own menu at the top left of the screen.</summary>
    void SetupMenu()
    {
        var m = new NativeMenu();
        NativeMenuItem Add(Func<string> text, Action act) { var i = new NativeMenuItem(text()); i.Click += (_, _) => act(); m.Add(i); _menu.Add((i, text)); return i; }
        Add(() => Loc.T("mac.bar.about"), MacNative.ShowAbout);
        m.Add(new NativeMenuItemSeparator());
        Add(() => Loc.T("settings.title") + "…", () => { ShowMain(null); _main.ShowSettings(); }).Gesture = new KeyGesture(Key.OemComma, Ui.CmdKey);
        if (MacUpdate.CanUpdate) Add(() => Loc.T("mac.bar.check"), () => { ShowMain(null); _ = MacUpdate.Check(true); });
        NativeMenu.SetMenu(this, m);
    }

    /// <summary>Avalonia adds Services, Hide, Hide Others, Show All and Quit to the same menu, always in English: found once, then named like the rest.</summary>
    public static void NameSystemItems()
    {
        foreach (var i in NativeMenu.GetMenu(Current)?.Items.OfType<NativeMenuItem>().Where(i => _menu.All(m => m.item != i)).ToList() ?? [])
        {
            string key = i.Header switch { "Services" => "services", "Hide Others" => "hideOthers", "Show All" => "showAll", "Quit" or "Quit Alchemy" => "quit", "Hide Alchemy" => "hide", _ => null };
            if (key == null) continue;
            if (key == "hideOthers") i.Gesture = new KeyGesture(Key.H, KeyModifiers.Meta | KeyModifiers.Alt);   // Avalonia gives it ⌥⌘Q
            _menu.Add((i, () => Loc.T("mac.bar." + key)));
        }
        foreach (var (item, text) in _menu) item.Header = text();
    }

    // ---------- running conversions ----------
    static readonly List<Task> _work = new();

    /// <summary>Runs a batch: the Mac stays awake meanwhile, and quitting waits until half-written files are cleaned up.</summary>
    public static async Task Track(Task batch)
    {
        _work.Add(batch);
        using var awake = MacNative.KeepAwake();
        try { await batch; }
        finally { _work.Remove(batch); }
    }

    public static async void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        try
        {
            _main?.StopWork();
            foreach (var q in _quick.ToList()) q.ForceClose();
            Notice.CloseAll();
            if (_work.Count > 0) await Task.WhenAny(Task.WhenAll(_work), Task.Delay(3000));
        }
        catch (Exception e) { Ff.Log("quit: " + e.Message); }
        Life?.Shutdown();
    }
}
