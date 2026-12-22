using System.Runtime.InteropServices;

namespace Alchemy;

/// <summary>The few macOS system calls Alchemy needs. On any other system (development preview) they answer with safe defaults.</summary>
public static unsafe class MacNative
{
    static readonly bool Mac = OperatingSystem.IsMacOS();

    // ---------- free memory ----------
    // vm_statistics64: the first fields are all that is needed; the system fills as much as "count" allows (38 numbers of 4 bytes)
    [StructLayout(LayoutKind.Explicit, Size = 152)]
    struct VmStats
    {
        [FieldOffset(0)] public uint Free;       // includes the speculative pages
        [FieldOffset(8)] public uint Inactive;
        [FieldOffset(88)] public uint Purgeable;
    }

    [DllImport("libSystem.dylib")] static extern uint mach_host_self();
    [DllImport("libSystem.dylib")] static extern int host_statistics64(uint host, int flavor, VmStats* stats, ref uint count);
    static uint _host;

    /// <summary>Free + quickly reclaimable memory in MB; 0 if unknown.</summary>
    public static long FreeMemoryMb()
    {
        if (!Mac) return 0;
        try
        {
            if (_host == 0) _host = mach_host_self();
            VmStats s = default; uint count = 38;
            if (host_statistics64(_host, 4 /* HOST_VM_INFO64 */, &s, ref count) != 0) return 0;
            return (long)(s.Free + (ulong)s.Inactive + s.Purgeable) * Environment.SystemPageSize / 1048576;
        }
        catch (Exception e) { Ff.Log("free memory: " + e.Message); return 0; }
    }

    // ---------- iCloud ----------
    // struct stat (64-bit inodes), the same layout on Apple Silicon and Intel
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    struct StatBuf { [FieldOffset(116)] public uint Flags; }
    const uint SF_DATALESS = 0x40000000;   // the content is not on this disk

    // Intel Macs export the 64-bit-inode version under a suffixed name
    [DllImport("libc", EntryPoint = "lstat")] static extern int lstatArm([MarshalAs(UnmanagedType.LPUTF8Str)] string path, StatBuf* s);
    [DllImport("libc", EntryPoint = "lstat$INODE64")] static extern int lstatX64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, StatBuf* s);

    /// <summary>Is the file only in iCloud (or another cloud) right now? Reading it would download it.</summary>
    public static bool IsCloudOnly(string path)
    {
        if (!Mac) return false;
        StatBuf b = default;
        try { return (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? lstatArm(path, &b) : lstatX64(path, &b)) == 0 && (b.Flags & SF_DATALESS) != 0; }
        catch { return false; }
    }

    // ---------- staying awake ----------
    /// <summary>While a conversion runs, the Mac neither falls asleep by itself nor slows Alchemy down in the background (App Nap). Ends when disposed.</summary>
    public static IDisposable KeepAwake() => new Activity();

    sealed class Activity : IDisposable
    {
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Begin(IntPtr obj, IntPtr sel, ulong options, IntPtr reason);
        IntPtr _token;
        static IntPtr Info => Send(objc_getClass("NSProcessInfo"), sel_registerName("processInfo"));

        public Activity()
        {
            if (!Mac) return;
            try
            {
                NativeLibrary.TryLoad("/System/Library/Frameworks/Foundation.framework/Foundation", out _);
                var why = SendStr(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), "Alchemy: converting files");
                var t = Begin(Info, sel_registerName("beginActivityWithOptions:reason:"), 0x00FFFFFF /* user initiated, no idle sleep */, why);
                if (t != IntPtr.Zero) _token = Send(t, sel_registerName("retain"));
            }
            catch (Exception e) { Ff.Log("stay awake: " + e.Message); }
        }

        public void Dispose()
        {
            var t = Interlocked.Exchange(ref _token, IntPtr.Zero); if (t == IntPtr.Zero) return;
            try { SendPtr(Info, sel_registerName("endActivity:"), t); Send(t, sel_registerName("release")); } catch { }
        }
    }

    // ---------- in-app update ----------
    [DllImport("libc", SetLastError = true)] static extern int setxattr([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte* value, nint size, uint position, int options);
    [DllImport("libc")] static extern IntPtr* _NSGetEnviron();
    [DllImport("libc")] static extern int posix_spawnattr_init(IntPtr* attr);
    [DllImport("libc")] static extern int posix_spawnattr_setflags(IntPtr* attr, short flags);
    [DllImport("libc")] static extern int posix_spawnattr_destroy(IntPtr* attr);
    [DllImport("libc")] static extern int posix_spawn(int* pid, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, IntPtr fileActions, IntPtr* attr, IntPtr* argv, IntPtr envp);

    /// <summary>Marks a downloaded package like a browser does, so macOS asks the user before the new version opens for the first time.
    /// 0181 as Homebrew writes it: with it the app is not run from a temporary copy.</summary>
    public static void MarkDownloaded(string bundle)
    {
        if (!Mac) return;
        var mark = System.Text.Encoding.UTF8.GetBytes($"0181;{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x8};Alchemy;{Guid.NewGuid().ToString().ToUpperInvariant()}");
        fixed (byte* p = mark)
            foreach (var f in Directory.EnumerateFileSystemEntries(bundle, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }).Prepend(bundle))
                if (setxattr(f, "com.apple.quarantine", p, mark.Length, 0, 1 /* not through links */) != 0) throw new IOException("The download could not be marked: " + Path.GetFileName(f));
    }

    /// <summary>Starts a program in a session of its own, so it goes on when Alchemy ends, however Alchemy was started.</summary>
    public static void SpawnDetached(string exe, params string[] args)
    {
        if (!Mac) throw new PlatformNotSupportedException();
        var texts = args.Prepend(exe).Select(Marshal.StringToCoTaskMemUTF8).ToArray();
        try
        {
            var argv = stackalloc IntPtr[texts.Length + 1];
            for (int i = 0; i < texts.Length; i++) argv[i] = texts[i];
            argv[texts.Length] = IntPtr.Zero;
            IntPtr attr; int pid, error = posix_spawnattr_init(&attr);
            if (error == 0)
            {
                error = posix_spawnattr_setflags(&attr, 0x0400 /* POSIX_SPAWN_SETSID */);
                if (error == 0) error = posix_spawn(&pid, exe, IntPtr.Zero, &attr, argv, *_NSGetEnviron());
                posix_spawnattr_destroy(&attr);
            }
            if (error != 0) throw new IOException($"{exe} could not be started (error {error})");
        }
        finally { foreach (var t in texts) Marshal.FreeCoTaskMem(t); }
    }

    // ---------- Dock ----------
    const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] static extern IntPtr objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC)] static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr obj, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr SendStr(IntPtr obj, IntPtr sel, [MarshalAs(UnmanagedType.LPUTF8Str)] string arg);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr SendPtr(IntPtr obj, IntPtr sel, IntPtr arg);
    static IntPtr App => Send(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));

    static string _badge;
    /// <summary>Small text on the Dock icon ("42%"); null removes it. UI thread only.</summary>
    public static void DockBadge(string text)
    {
        if (!Mac || text == _badge) return;
        _badge = text;
        try { SendPtr(Send(App, sel_registerName("dockTile")), sel_registerName("setBadgeLabel:"), text == null ? IntPtr.Zero : SendStr(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), text)); }
        catch (Exception e) { Ff.Log("dock: " + e.Message); }
    }

    /// <summary>The Dock icon jumps once if another app is in front.</summary>
    public static void DockBounce()
    {
        if (!Mac) return;
        try { SendPtr(App, sel_registerName("requestUserAttention:"), 10 /* NSInformationalRequest */); }
        catch (Exception e) { Ff.Log("dock: " + e.Message); }
    }
}
