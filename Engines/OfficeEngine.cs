using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Alchemy;

/// <summary>
/// Document conversions through Word / Excel / PowerPoint (when Office is installed).
/// Office COM is single-threaded (STA), so all jobs run in order on one background thread.
/// </summary>
public static class OfficeEngine
{
    static bool? _word, _excel, _ppt;
    public static bool HasWord => _word ??= Type.GetTypeFromProgID("Word.Application") != null;
    public static bool HasExcel => _excel ??= Type.GetTypeFromProgID("Excel.Application") != null;
    public static bool HasPowerPoint => _ppt ??= Type.GetTypeFromProgID("PowerPoint.Application") != null;
    public static bool Any => HasWord || HasExcel || HasPowerPoint;

    static readonly BlockingCollection<Action> _jobs = new();
    static Thread _thread;
    static dynamic _wordApp, _excelApp, _pptApp;
    static readonly object M = Type.Missing;
    static System.Threading.Timer _idle;

    static void Ensure()
    {
        lock (_jobs)
        {
            if (_thread != null) return;
            _thread = new Thread(() =>
            {
                MessageFilter.Register();
                foreach (var job in _jobs.GetConsumingEnumerable()) job();
            }) { IsBackground = true, Name = "office" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }
    }

    /// <summary>Runs a job on the Office thread and waits for it to finish.</summary>
    static void Do(Action a, CancellationToken ct)
    {
        Ensure();
        _idle?.Change(Timeout.Infinite, Timeout.Infinite);
        var done = new TaskCompletionSource();
        DialogGuard.Start();
        _jobs.Add(() =>
        {
            if (ct.IsCancellationRequested) { done.SetCanceled(); return; }
            try { a(); done.SetResult(); }
            catch (Exception e) { done.SetException(e); }
        });
        bool finished;
        try { finished = done.Task.Wait(TimeSpan.FromMinutes(4), ct); }
        catch (OperationCanceledException) { KillOurs(); throw; }
        catch (AggregateException ae) when (ae.InnerException != null) { finished = true; }
        finally { DialogGuard.Stop(); }
        if (!finished)
        {
            // Office is stuck in an invisible window: close the instance we started
            KillOurs();
            throw new UserError(Loc.T("err.officeTimeout"));
        }
        try { done.Task.GetAwaiter().GetResult(); }
        catch (COMException e) { Reset(); throw new UserError(Loc.F("err.officeFailed", Short(e.Message))); }
        catch (TargetInvocationException e) when (e.InnerException is COMException ce) { Reset(); throw new UserError(Loc.F("err.officeFailed", Short(ce.Message))); }
        catch (Microsoft.CSharp.RuntimeBinder.RuntimeBinderException e) { throw new UserError(Loc.F("err.officeComm", Short(e.Message))); }
        catch (MissingMemberException e) { Ff.Log("office: " + e.Message); KillOurs(); throw new UserError(Loc.T("err.officeBusy")); }
        finally
        {
            // If idle for 20 s, close Office (so it does not linger in memory)
            _idle ??= new System.Threading.Timer(_ => _jobs.Add(QuitAll));
            _idle.Change(20000, Timeout.Infinite);
        }
    }

    // ---------------- only the Office instances we started ----------------
    static readonly HashSet<int> _ours = new();

    static dynamic Spawn(string progId, string exe, string missing)
    {
        var before = System.Diagnostics.Process.GetProcessesByName(exe).Select(p => p.Id).ToHashSet();
        dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID(progId) ?? throw new UserError(missing));
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(exe))
            if (!before.Contains(p.Id)) lock (_ours) _ours.Add(p.Id);
        return app;
    }

    internal static int[] OurPids() { lock (_ours) return _ours.ToArray(); }

    static void KillOurs()
    {
        lock (_ours)
        {
            foreach (var id in _ours)
                try { System.Diagnostics.Process.GetProcessById(id).Kill(); } catch { }
            _ours.Clear();
        }
        _wordApp = _excelApp = _pptApp = null;
    }

    static string Short(string s) { s = (s ?? "").Trim(); return s.Length > 140 ? s[..140] + "…" : s; }

    static void Reset() => _jobs.Add(QuitAll);

    static void QuitAll()
    {
        try { _wordApp?.Quit(0); } catch { }
        try { _excelApp?.Quit(); } catch { }
        try { if (_pptApp != null && _pptApp.Presentations.Count == 0) _pptApp.Quit(); } catch { }
        foreach (var o in new object[] { _wordApp, _excelApp, _pptApp })
            try { if (o != null) Marshal.FinalReleaseComObject(o); } catch { }
        _wordApp = _excelApp = _pptApp = null;
        // if any remain open (after a few seconds), kill only our own
        int[] ids; lock (_ours) { ids = _ours.ToArray(); _ours.Clear(); }
        if (ids.Length > 0) Task.Run(async () =>
        {
            await Task.Delay(4000);
            foreach (var id in ids) try { var p = System.Diagnostics.Process.GetProcessById(id); if (!p.HasExited) p.Kill(); } catch { }
        });
        GC.Collect(); GC.WaitForPendingFinalizers();
    }

    public static void RegisterFilter() => MessageFilter.Register();

    public static void Shutdown()
    {
        if (_thread == null) return;
        var done = new ManualResetEventSlim();
        var ids = OurPids();
        _jobs.Add(() => { QuitAll(); done.Set(); });
        if (!done.Wait(8000)) KillOurs();
        // kill our own instances that did not close despite Quit
        foreach (var id in ids)
            try { var p = System.Diagnostics.Process.GetProcessById(id); if (!p.WaitForExit(3000)) p.Kill(); } catch { }
    }

    static dynamic Word()
    {
        if (_wordApp != null) return _wordApp;
        _wordApp = Spawn("Word.Application", "WINWORD", Loc.F("err.officeMissing", "Word"));
        _wordApp.Visible = false;
        _wordApp.DisplayAlerts = 0;            // wdAlertsNone
        try { _wordApp.Options.ConfirmConversions = false; } catch { }
        return _wordApp;
    }

    static dynamic Excel()
    {
        if (_excelApp != null) return _excelApp;
        _excelApp = Spawn("Excel.Application", "EXCEL", Loc.F("err.officeMissing", "Excel"));
        _excelApp.Visible = false;
        _excelApp.DisplayAlerts = false;
        _excelApp.ScreenUpdating = false;
        return _excelApp;
    }

    static dynamic PowerPoint()
    {
        if (_pptApp != null) return _pptApp;
        _pptApp = Spawn("PowerPoint.Application", "POWERPNT", Loc.F("err.officeMissing", "PowerPoint"));
        try { _pptApp.DisplayAlerts = 1; } catch { }   // ppAlertsNone
        return _pptApp;
    }

    // ---------------- Word ----------------
    /// <summary>Anything Word can open (docx, doc, rtf, odt, txt, html, PDF!) → target.</summary>
    public static void WordConvert(string src, Target t, string outPath, CancellationToken ct)
    {
        src = Path.GetFullPath(src); outPath = Path.GetFullPath(outPath);
        WordCore(src, t, outPath, ct);
    }

    static void WordCore(string src, Target t, string outPath, CancellationToken ct) => Do(() =>
    {
        var w = Word();
        // Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate, Revert,
        //      WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible, OpenAndRepair, DocumentDirection, NoEncodingDialog)
        // plain text: open as UTF-8 so the encoding dialog does not appear (Runner converts the text to UTF-8 beforehand)
        bool txt = Path.GetExtension(src).Equals(".txt", StringComparison.OrdinalIgnoreCase);
        // When opening a PDF, Word shows a "will convert your PDF to an editable document" notice: dismissed with OK
        DialogGuard.PdfOpening = Path.GetExtension(src).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
        dynamic doc = txt
            ? w.Documents.Open(src, false, true, false, "", "", M, M, M, 5, 65001, false, M, M, true)
            : w.Documents.Open(src, false, true, false, "", "", M, M, M, M, M, false, M, M, true);
        try
        {
            if (t.Id == "pdf") doc.ExportAsFixedFormat(outPath, 17);   // wdExportFormatPDF
            else
            {
                int fmt = t.Id switch { "docx" => 16, "rtf" => 6, "odt" => 23, "html" => 10, "txt" => 7, _ => throw new UserError(Loc.T("err.unsupported")) };
                if (t.Id == "txt") doc.SaveAs2(outPath, fmt, M, M, false, M, M, M, M, M, M, 65001);
                else doc.SaveAs2(outPath, fmt, M, M, false);
            }
        }
        finally { try { doc.Close(0); } catch { } Marshal.FinalReleaseComObject(doc); }
    }, ct);

    // ---------------- Excel ----------------
    /// <summary>xlsx/xls/ods/csv → target. For a CSV target with several sheets, each sheet becomes a separate file.</summary>
    public static List<string> ExcelConvert(string src, Target t, string outPath, CancellationToken ct)
    {
        src = Path.GetFullPath(src); outPath = Path.GetFullPath(outPath);
        var res = new List<string>();
        string open = src;
        string tmp = null;
        bool local = false;
        if (Path.GetExtension(src).Equals(".csv", StringComparison.OrdinalIgnoreCase))
        {
            // Excel reads CSV with the system separator and ANSI: make a UTF-8 BOM copy + guess the separator
            var text = DataEngine.ReadText(src);
            char sep = DataEngine.GuessSep(text);
            local = sep == ';';
            tmp = Temp.File("csv");
            if (sep is '\t') { text = text.Replace('\t', ','); }
            File.WriteAllText(tmp, text, new System.Text.UTF8Encoding(true));
            open = tmp;
        }
        try
        {
            Do(() =>
            {
                var x = Excel();
                // Open(Filename, UpdateLinks, ReadOnly, Format, Password, WriteResPassword, IgnoreReadOnlyRecommended,
                //      Origin, Delimiter, Editable, Notify, Converter, AddToMru, Local)
                dynamic wb = x.Workbooks.Open(open, 0, true, M, "", "", true, M, M, false, false, M, false, local);
                try
                {
                    switch (t.Id)
                    {
                        case "pdf": wb.ExportAsFixedFormat(0, outPath); res.Add(outPath); break;
                        case "xlsx": wb.SaveAs(outPath, 51, M, M, false, false, 1, 2, false); res.Add(outPath); break;
                        case "ods": wb.SaveAs(outPath, 60, M, M, false, false, 1, 2, false); res.Add(outPath); break;
                        case "html": wb.SaveAs(outPath, 44, M, M, false, false, 1, 2, false); res.Add(outPath); break;
                        case "csv" or "json":
                            {
                                int n = wb.Worksheets.Count;
                                for (int i = 1; i <= n; i++)
                                {
                                    dynamic ws = wb.Worksheets[i];
                                    if (x.WorksheetFunction.CountA(ws.UsedRange) == 0 && n > 1) continue;
                                    string name = n == 1 ? outPath : Path.Combine(Path.GetDirectoryName(outPath),
                                        Path.GetFileNameWithoutExtension(outPath) + " - " + Safe((string)ws.Name) + Path.GetExtension(outPath));
                                    string csvPath = t.Id == "csv" ? name : Temp.File("csv");
                                    ws.Copy();
                                    dynamic nb = x.ActiveWorkbook;
                                    nb.SaveAs(csvPath, 62, M, M, false, false, 1, 2, false);   // xlCSVUTF8 (comma-separated)
                                    nb.Close(false);
                                    if (t.Id == "json") { DataEngine.CsvToJson(csvPath, name); Temp.Delete(csvPath); }
                                    res.Add(name);
                                }
                                break;
                            }
                        default: throw new UserError(Loc.T("err.unsupported"));
                    }
                }
                finally { try { wb.Close(false); } catch { } Marshal.FinalReleaseComObject(wb); }
            }, ct);
        }
        finally { if (tmp != null) Temp.Delete(tmp); }
        return res;
    }

    static string Safe(string s) => string.Concat(s.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    // ---------------- PowerPoint ----------------
    public static void PowerPointConvert(string src, Target t, string outPath, CancellationToken ct)
    {
        src = Path.GetFullPath(src); outPath = Path.GetFullPath(outPath);
        PptCore(src, t, outPath, ct);
    }

    static void PptCore(string src, Target t, string outPath, CancellationToken ct) => Do(() =>
    {
        var p = PowerPoint();
        // Open(FileName, ReadOnly, Untitled, WithWindow)
        dynamic pres = p.Presentations.Open(src, -1, 0, 0);
        try
        {
            int fmt = t.Id switch { "pdf" => 32, "pptx" => 24, _ => throw new UserError(Loc.T("err.unsupported")) };
            pres.SaveAs(outPath, fmt);
        }
        finally { try { pres.Close(); } catch { } Marshal.FinalReleaseComObject(pres); }
    }, ct);

    /// <summary>
    /// Office rejects calls while it is busy (RPC_E_CALL_REJECTED). This filter retries the rejected call at short intervals.
    /// </summary>
    [ComImport, Guid("00000016-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOleMessageFilter
    {
        [PreserveSig] int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo);
        [PreserveSig] int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType);
        [PreserveSig] int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType);
    }

    sealed class MessageFilter : IOleMessageFilter
    {
        [DllImport("ole32.dll")] static extern int CoRegisterMessageFilter(IOleMessageFilter newFilter, out IOleMessageFilter oldFilter);
        public static void Register() { try { CoRegisterMessageFilter(new MessageFilter(), out _); } catch { } }
        public int HandleInComingCall(int dwCallType, IntPtr hTaskCaller, int dwTickCount, IntPtr lpInterfaceInfo) => 0;
        // SERVERCALL_RETRYLATER (2) → retry after 150 ms; give up after 60 s
        public int RetryRejectedCall(IntPtr hTaskCallee, int dwTickCount, int dwRejectType) => dwRejectType == 2 && dwTickCount < 20000 ? 150 : -1;
        public int MessagePending(IntPtr hTaskCallee, int dwTickCount, int dwPendingType) => 2;   // PENDINGMSG_WAITDEFPROCESS
    }

    /// <summary>
    /// If an invisible Office instance opens a question dialog (e.g. "Word is not your default program"), it waits for an answer and hangs.
    /// Closes only known dialogs of instances we started: "default program" → No, PDF conversion notice → OK.
    /// </summary>
    static class DialogGuard
    {
        static System.Threading.Timer _t;
        static int _users;
        public static volatile bool PdfOpening;
        public static void Start() { if (Interlocked.Increment(ref _users) == 1) _t = new System.Threading.Timer(_ => Scan(), null, 300, 400); }
        public static void Stop() { if (Interlocked.Decrement(ref _users) == 0) { _t?.Dispose(); _t = null; } }

        static void Scan()
        {
            try
            {
                foreach (var pid in OurPids())
                    EnumWindows((h, _) =>
                    {
                        GetWindowThreadProcessId(h, out int p);
                        if (p != pid || !IsWindowVisible(h) || Cls(h) != "#32770") return true;
                        var texts = new List<string>();
                        var buttons = new List<(IntPtr h, string text)>();
                        EnumChildWindows(h, (k, _) =>
                        {
                            var c = Cls(k); var t = Text(k);
                            if (c == "Button") buttons.Add((k, t.Replace("&", "")));
                            else if (t.Length > 0) texts.Add(t);
                            return true;
                        }, IntPtr.Zero);
                        var all = string.Join(" ", texts);
                        string want = null;
                        // The Turkish strings below match the dialogs of a Turkish Office install; the guard needs them to click the right button.
                        if (all.Contains("varsayılan program", StringComparison.OrdinalIgnoreCase) || all.Contains("default program", StringComparison.OrdinalIgnoreCase))
                            want = "Hayır|No";
                        else if (all.Contains("PDF", StringComparison.Ordinal) && (all.Contains("dönüştür", StringComparison.OrdinalIgnoreCase) || all.Contains("convert", StringComparison.OrdinalIgnoreCase)))
                            want = "Tamam|OK";
                        if (want == null && PdfOpening && buttons.Any(b => b.text is "Tamam" or "OK"))
                            want = "Tamam|OK";   // PDF conversion notice (in an Office box whose text cannot be read)
                        if (want == null) { Ff.Log("Office window (left alone): " + all + " [" + string.Join(", ", buttons.Select(b => b.text)) + "]"); return true; }
                        foreach (var (bh, bt) in buttons)
                            if (want.Split('|').Any(w => bt.Equals(w, StringComparison.OrdinalIgnoreCase)))
                            {
                                Ff.Log($"Office question dismissed ({bt}): {all}");
                                PostMessage(bh, 0x00F5 /* BM_CLICK */, IntPtr.Zero, IntPtr.Zero);
                                break;
                            }
                        return true;
                    }, IntPtr.Zero);
            }
            catch { }
        }

        static string Cls(IntPtr h) { var sb = new System.Text.StringBuilder(256); GetClassName(h, sb, 256); return sb.ToString(); }
        static string Text(IntPtr h) { var sb = new System.Text.StringBuilder(1024); GetWindowText(h, sb, 1024); return sb.ToString(); }

        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr h, EnumProc p, IntPtr l);
        [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    }
}
