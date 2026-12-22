using Avalonia;
using Avalonia.Media;

namespace Alchemy;

public static class Program
{
    public static Settings S = new();

    [STAThread]
    static int Main(string[] args)
    {
#if LOCAL_TESTS
        if (MacTests.TryRun(args, out int code)) return code;
#endif
        if (!OneInstance.Take(args.Where(a => File.Exists(a) || Directory.Exists(a)))) return 0;
        S = Settings.Load();
        Loc.Init(S.Language);
        return Build().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder Build() => Font(AppBuilder.Configure<App>().UsePlatformDetect());

    /// <summary>Inter for the interface: without a font of its own Avalonia takes Helvetica on a Mac. The test pictures use the same.</summary>
    public static AppBuilder Font(AppBuilder b) => b.WithInterFont().With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" });
}
