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
        var outs = Batch.Outputs(done);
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
}
