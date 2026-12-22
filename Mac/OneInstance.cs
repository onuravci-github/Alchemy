using System.IO.Pipes;

namespace Alchemy;

/// <summary>
/// One Alchemy at a time (macOS already takes care of that for the installed app, not for a second copy of it or a start from Terminal).
/// A second start hands its files to the first one, which comes to the front; two at once would also clear each other's temporary files.
/// </summary>
public static class OneInstance
{
    static FileStream _held;
    static string Pipe => AppPaths.Id + "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Environment.UserName + AppPaths.Data)))[..10];

    /// <summary>False: another Alchemy is open and was given the files.</summary>
    public static bool Take(IEnumerable<string> files, double waitSeconds = 3)
    {
        // the first one may just be closing: then this one takes its place
        for (var end = DateTime.UtcNow.AddSeconds(waitSeconds); ; Thread.Sleep(150))
        {
            if (Lock()) return true;
            if (Send(files)) return false;
            if (DateTime.UtcNow >= end) return false;
        }
    }

    public static bool Lock()
    {
        try { Directory.CreateDirectory(AppPaths.Data); _held = new FileStream(Path.Combine(AppPaths.Data, "alchemy.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); return true; }
        catch (IOException) when (Directory.Exists(AppPaths.Data)) { return false; }
        catch (Exception e) { Ff.Log("one instance: " + e.Message); return true; }   // no lock possible: rather two than none
    }
    public static void Release() { _held?.Dispose(); _held = null; }

    static bool Send(IEnumerable<string> files)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", Pipe, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            c.Connect(500);
            using var w = new StreamWriter(c);
            foreach (var f in files) w.WriteLine(Path.GetFullPath(f));
            return true;
        }
        catch { return false; }
    }

    /// <summary>Calls back (on some thread) with the files of a second start; none: it only wanted the window.</summary>
    public static void Listen(Action<List<string>> open) => Task.Run(async () =>
    {
        while (true)
            try
            {
                await using var p = new NamedPipeServerStream(Pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await p.WaitForConnectionAsync();
                using var r = new StreamReader(p);
                using var limit = new CancellationTokenSource(3000);
                var text = await r.ReadToEndAsync(limit.Token);
                open(text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList());
            }
            catch (Exception e) { Ff.Log("one instance: " + e.Message); await Task.Delay(1000); }
    });
}
