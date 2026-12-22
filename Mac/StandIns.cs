namespace Alchemy;

/// <summary>There is no Microsoft Office automation on a Mac: these conversions don't exist here, and the formats that need them are not offered.</summary>
public static class OfficeEngine
{
    public static bool Any => false;
    static UserError Missing() => new(Loc.T("err.unsupported"));
    public static void WordConvert(string src, Target t, string dst, CancellationToken ct) => throw Missing();
    public static List<string> ExcelConvert(string src, Target t, string dst, CancellationToken ct) => throw Missing();
    public static void PowerPointConvert(string src, Target t, string dst, CancellationToken ct) => throw Missing();
}

/// <summary>ffmpeg is part of the app package on a Mac, so nothing is downloaded; "Try again" only looks for it once more.</summary>
public static class FfmpegSetup
{
    public static bool Busy => false;
    public static string StatusText => null;
    public static string LastError => Loc.T("ffmpeg.missing");
    public static Task<bool> Ensure(bool force = false)
    {
        if (force) Ff.Reset();
        return Ff.Available ? Task.FromResult(true) : null;
    }
}
