using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Alchemy;

/// <summary>CSV ↔ JSON (no Office needed).</summary>
public static class DataEngine
{
    public static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        // No BOM: try UTF-8 first, otherwise fall back to the Turkish Windows code page
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1254).GetString(bytes);
        }
    }

    public static char GuessSep(string text)
    {
        var first = text.Split('\n').Take(5).ToList();
        int Count(char c) => first.Sum(l => l.Count(x => x == c));
        var cands = new[] { ',', ';', '\t', '|' };
        return cands.OrderByDescending(Count).First();
    }

    public static List<List<string>> ParseCsv(string text, char sep)
    {
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        bool q = false;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (q)
            {
                if (c == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else q = false; }
                else cell.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == sep) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                rows.Add(row); row = new List<string>();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        rows.RemoveAll(r => r.Count == 1 && r[0] == "");
        return rows;
    }

    public static void CsvToJson(string csv, string outPath)
    {
        var text = ReadText(csv);
        var rows = ParseCsv(text, GuessSep(text));
        if (rows.Count == 0) throw new UserError(Loc.T("err.tableEmpty"));
        var head = rows[0].Select((h, i) => string.IsNullOrWhiteSpace(h) ? Loc.F("name.column", i + 1) : h.Trim()).ToList();
        var arr = new JsonArray();
        foreach (var r in rows.Skip(1))
        {
            var obj = new JsonObject();
            for (int i = 0; i < head.Count; i++)
            {
                var v = i < r.Count ? r[i] : "";
                obj[head[i]] = Value(v);
            }
            arr.Add(obj);
        }
        File.WriteAllText(outPath, arr.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new UTF8Encoding(false));
    }

    static JsonNode Value(string v)
    {
        if (v == "") return null;
        if (long.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var l) && !(v.Length > 1 && v[0] == '0')) return JsonValue.Create(l);
        if (double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && v.Contains('.')) return JsonValue.Create(d);
        if (v is "true" or "false") return JsonValue.Create(v == "true");
        return JsonValue.Create(v);
    }

    /// <summary>JSON (array of objects or a single object) → CSV. Nested fields become "a.b" columns.</summary>
    public static void JsonToCsv(string json, string outPath)
    {
        JsonNode root;
        try { root = JsonNode.Parse(ReadText(json)); }
        catch { throw new UserError(Loc.T("err.jsonRead")); }
        var items = root switch
        {
            JsonArray a => a.ToList(),
            JsonObject o when o.Count == 1 && o.First().Value is JsonArray inner => inner.ToList(),
            JsonObject o => [o],
            _ => throw new UserError(Loc.T("err.jsonNotTable"))
        };
        var flat = items.Select(n => { var d = new Dictionary<string, string>(); Flatten(n, "", d); return d; }).ToList();
        var cols = new List<string>();
        foreach (var d in flat) foreach (var k in d.Keys) if (!cols.Contains(k)) cols.Add(k);
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", cols.Select(Esc)));
        foreach (var d in flat) sb.AppendLine(string.Join(",", cols.Select(c => Esc(d.TryGetValue(c, out var v) ? v : ""))));
        File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(true));
    }

    static void Flatten(JsonNode n, string prefix, Dictionary<string, string> d)
    {
        switch (n)
        {
            case JsonObject o:
                foreach (var kv in o) Flatten(kv.Value, prefix == "" ? kv.Key : prefix + "." + kv.Key, d);
                break;
            case JsonArray a when a.All(x => x is JsonValue or null):
                d[prefix == "" ? Loc.T("name.value") : prefix] = string.Join("; ", a.Select(x => x?.ToString() ?? ""));
                break;
            case JsonArray a:
                for (int i = 0; i < a.Count; i++) Flatten(a[i], $"{prefix}[{i}]", d);
                break;
            case null: d[prefix == "" ? Loc.T("name.value") : prefix] = ""; break;
            default: d[prefix == "" ? Loc.T("name.value") : prefix] = n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString(); break;
        }
    }

    static string Esc(string s) => s.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
