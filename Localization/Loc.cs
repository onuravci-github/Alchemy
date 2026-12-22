using System.Globalization;
using System.Reflection;

namespace Alchemy;

/// <summary>
/// EN/TR texts. Source: embedded Strings.en.txt / Strings.tr.txt (one key=value per line, \n for newline, # for comment).
/// A missing key falls back to English, then to the key itself.
/// </summary>
public static class Loc
{
    static Dictionary<string, string> _cur = new(), _en = new();
    public static string Lang { get; private set; } = "en";
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("en-US");

    public static readonly string[] Languages = ["en", "tr"];

    /// <summary>"tr" if the Windows language is Turkish, otherwise "en".</summary>
    public static string SystemLang() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("tr", StringComparison.OrdinalIgnoreCase) ? "tr" : "en";

    /// <param name="lang">"en", "tr" or empty (follow the Windows language).</param>
    public static void Init(string lang)
    {
        lang = string.IsNullOrWhiteSpace(lang) ? SystemLang() : lang.Trim().ToLowerInvariant();
        if (!Languages.Contains(lang)) lang = "en";
        _en = Read("en");
        _cur = lang == "en" ? _en : Read(lang);
        Lang = lang;
        Culture = CultureInfo.GetCultureInfo(lang == "tr" ? "tr-TR" : "en-US");
        CultureInfo.DefaultThreadCurrentUICulture = Culture;
        Thread.CurrentThread.CurrentUICulture = Culture;
    }

    public static Dictionary<string, string> Read(string lang)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        ReadInto(d, $"Strings.{lang}.txt");
#if MAC
        ReadInto(d, $"Strings.mac.{lang}.txt");   // Finder, ⌘… instead of the Windows words
#endif
        return d;
    }

    static void ReadInto(Dictionary<string, string> d, string resource)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource);
        if (s == null) return;
        using var r = new StreamReader(s, System.Text.Encoding.UTF8);
        string line;
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length == 0 || line[0] == '#') continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            d[line[..eq].Trim()] = line[(eq + 1)..].Replace("\\n", "\n");
        }
    }

    public static bool Has(string key) => _cur.ContainsKey(key) || _en.ContainsKey(key);

    public static string T(string key) =>
        _cur.TryGetValue(key, out var v) ? v : _en.TryGetValue(key, out v) ? v : key;

    public static string F(string key, params object[] args)
    {
        try { return string.Format(Culture, T(key), args); }
        catch (FormatException) { return T(key); }
    }

    /// <summary>Upper/lower case using the selected language's rules (Turkish has a dotted capital I).</summary>
    public static string Upper(string s) => s?.ToUpper(Culture);
    public static string Lower(string s) => s?.ToLower(Culture);
}
