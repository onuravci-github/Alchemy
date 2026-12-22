#if LOCAL_TESTS
using System.Diagnostics;
using System.Text;

namespace Alchemy;

/// <summary>
/// Runs the test groups in a second copy of the program and watches it (after Scrapbook's): a group that hangs or crashes counts as failed, is named
/// together with what its threads were doing, and a new copy goes on with the next one. Every line is written to result.txt at once.
/// </summary>
static class TestHost
{
    const string Mark = "@group ", Finished = "@finished";
    public sealed record Group(string Name, int Seconds, Action Run);

    /// <summary>What every thread of a program is doing (macOS' own tool "sample"), the parts that say something.</summary>
    static List<string> Stacks(int pid)
    {
        var lines = new List<string>(); if (!OperatingSystem.IsMacOS()) return lines;
        var file = Path.Combine(Path.GetTempPath(), $"alchemy-sample-{pid}.txt");
        try
        {
            Files.Tool("/usr/bin/sample", 25_000, pid.ToString(), "1", "-mayDie", "-file", file).GetAwaiter().GetResult();
            foreach (var l in File.ReadLines(file).SkipWhile(l => !l.StartsWith("Call graph")).TakeWhile(l => !l.StartsWith("Total number")).Take(170)) lines.Add(l.Length > 190 ? l[..190] : l);
            File.Delete(file);
        }
        catch (Exception e) { lines.Add("no stacks: " + e.Message); }
        // the tools it started, and how busy the machine is
        foreach (var l in Files.Tool("/bin/ps", 10_000, "-axo", "pid,ppid,stat,etime,time,rss,command").GetAwaiter().GetResult().output.Split('\n').Where(l => l.Contains("ffmpeg") || l.Contains("ffprobe") || l.Contains("PPID") || l.Contains("Alchemy")).Take(20)) lines.Add(l.Length > 230 ? l[..230] : l);
        lines.Add(Files.Tool("/usr/bin/uptime", 10_000).GetAwaiter().GetResult().output.Trim());
        return lines;
    }

    /// <summary>Exit code for the whole run: 0 when everything passed.</summary>
    public static int Run(string[] args, string dir, Group[] groups)
    {
        if (args.FirstOrDefault(a => a.StartsWith("--from=")) is string f)   // the copy that tests
        {
            for (int i = int.Parse(f[7..]); i < groups.Length; i++)
            {
                Console.WriteLine(Mark + i);
                try { groups[i].Run(); } catch (Exception e) { Console.WriteLine($"FAIL  {groups[i].Name}: {e}"); }
            }
            Console.WriteLine(Finished); Console.Out.Flush();
            return 0;
        }

        Directory.CreateDirectory(dir);
        using var file = new StreamWriter(Path.Combine(dir, "result.txt"), append: false, new UTF8Encoding(false)) { AutoFlush = true };
        int passed = 0, failed = 0;
        void Line(string l) { if (l.StartsWith("PASS")) passed++; else if (l.StartsWith("FAIL")) failed++; file.WriteLine(l); Console.WriteLine(l); }
        for (int group = 0; group < groups.Length;)
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            foreach (var a in args) psi.ArgumentList.Add(a);
            psi.ArgumentList.Add("--from=" + group);
            using var p = Process.Start(psi);
            var since = Stopwatch.StartNew(); bool finished = false; object gate = new();
            p.ErrorDataReceived += (_, e) => { if (!string.IsNullOrWhiteSpace(e.Data)) lock (gate) Line("     ! " + e.Data); }; p.BeginErrorReadLine();
            // a killed copy may leave children that keep the output open: never wait for its end without a limit
            var read = Task.Run(() =>
            {
                while (p.StandardOutput.ReadLine() is string l)
                    lock (gate)
                    {
                        if (l.StartsWith(Mark)) { group = int.Parse(l[Mark.Length..]); since.Restart(); Line($"---- {groups[group].Name}  ({DateTime.Now:HH:mm:ss}, at most {groups[group].Seconds} s)"); }
                        else if (l == Finished) finished = true;
                        else Line(l);
                    }
            });
            bool late = false;
            while (!p.WaitForExit(200))
            {
                lock (gate) late = since.Elapsed.TotalSeconds > (finished ? 15 : groups[group].Seconds);
                if (!late) continue;
                foreach (var l in Stacks(p.Id)) lock (gate) Line("     | " + l);
                try { p.Kill(true); } catch { }
                break;
            }
            p.WaitForExit(5000); read.Wait(5000);
            lock (gate)
            {
                if (late) Line(finished ? "note: the test program was still there 15 s after the last test; where it waits is shown above" : $"FAIL  {groups[group].Name}: not finished after {groups[group].Seconds} s, ended");
                else if (!finished) Line($"FAIL  {groups[group].Name}: the test program ended with code {(p.HasExited ? p.ExitCode : "?")}");
                if (finished) break;
                group++;
            }
        }
        Line($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }
}
#endif
