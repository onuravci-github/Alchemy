using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Windows;

namespace Alchemy;

public static class Program
{
    public static Settings S = new();
}

public partial class App : Application
{
    const string MutexName = AppPaths.Id + ".SingleInstance", PipeName = AppPaths.Id + ".Files";
    Mutex _mutex;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;
        try { SetCurrentProcessExplicitAppUserModelID(AppPaths.Id); } catch { }
        DispatcherUnhandledException += (_, ex) => { Ff.Log("ERROR (UI): " + ex.Exception); ex.Handled = true; };
        AppPaths.Migrate();
        // language for test modes: --lang=en|tr (otherwise the saved setting / Windows language)
        string langArg = args.FirstOrDefault(a => a.StartsWith("--lang="))?[7..];

#if LOCAL_TESTS
        if (TestModes.Handle(this, args, langArg)) return;
#endif

        // installer hooks and the installer's polite "quit" (no window)
        if (args.Contains("--register") || args.Contains("--unregister"))
        {
            Program.S = Settings.Load();
            Loc.Init(Program.S.Language);
            Shell.Register(args.Contains("--register"));
            Shutdown(); return;
        }
        if (args.Contains("--quit"))
        {
            SendQuit(PipeName); SendQuit(QuickWindow.PipeName);
            Shutdown(); return;
        }

        // Explorer right-click → small quick window
        if (args.Contains("--quick"))
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            var qf = args.Where(a => !a.StartsWith("--")).ToArray();
            if (!QuickWindow.Launch(this, qf)) Shutdown();
            return;
        }

        var files = args.Where(a => !a.StartsWith("--")).ToArray();
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // already running: send the files to it and exit
            try
            {
                using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                c.Connect(6000);
                using var w = new StreamWriter(c);
                w.WriteLine("ONE");
                foreach (var f in files) w.WriteLine(Path.GetFullPath(f));
            }
            catch { }
            Shutdown(); return;
        }
        Program.S = Settings.Load();
        Loc.Init(langArg ?? Program.S.Language);
        StartPipe();
        StartMainWindow(files);
    }

    /// <summary>Asks a running instance (main or quick window) to close; nothing happens if none listens.</summary>
    static void SendQuit(string pipe)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", pipe, PipeDirection.Out);
            c.Connect(800);
            using var w = new StreamWriter(c);
            w.WriteLine(QuitCommand);
        }
        catch { }
    }
    public const string QuitCommand = "\u0001QUIT";

    /// <summary>Opens the main window; starts a background ffmpeg download if it is missing.</summary>
    public void StartMainWindow(string[] files, Action<MainWindow> ready = null)
    {
        Ff.Warm();
        if (!Ff.Available) FfmpegSetup.Ensure();
        var win = new MainWindow();
        MainWindow = win;
        win.Show();
        if (files.Length > 0) win.AddPaths(files);
        ready?.Invoke(win);
        AppUpdates.StartAutomatic();
    }

    /// <summary>Restarts the application (after a language change).</summary>
    public static void Restart()
    {
        try
        {
            var app = (App)Current;
            app._mutex?.ReleaseMutex();
            app._mutex?.Dispose();
            app._mutex = null;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false });
        }
        catch (Exception e) { Ff.Log("restart: " + e.Message); }
        Current.Shutdown();
    }

    void StartPipe()
    {
        var t = new Thread(() =>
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
                    while ((line = r.ReadLine()) != null) if (line != "ONE") list.Add(line);
                    if (list.Contains(QuitCommand))
                    {
                        // the installer is about to update/uninstall: close without asking (a running batch is stopped)
                        Dispatcher.BeginInvoke(() => { if (MainWindow is MainWindow q) q.QuitNow(); else Shutdown(); });
                        continue;
                    }
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (MainWindow is MainWindow mw) { mw.AddPaths(list); mw.BringToFront(); }
                    });
                }
                catch { Thread.Sleep(200); }
            }
        }) { IsBackground = true, Name = "pipe" };
        t.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        OfficeEngine.Shutdown();
        Temp.Clean();
        base.OnExit(e);
    }
}
