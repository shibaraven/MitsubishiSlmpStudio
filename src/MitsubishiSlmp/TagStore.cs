using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MitsubishiSlmp
{
    /// <summary>標籤表存檔/載入(CSV 或 JSON，依副檔名自動判斷)。</summary>
    public static class TagStore
    {
        public static void Save(string path, IEnumerable<PlcTag> tags)
        {
            if (IsJson(path)) SaveJson(path, tags);
            else SaveCsv(path, tags);
        }

        public static List<PlcTag> Load(string path)
        {
            return IsJson(path) ? LoadJson(path) : LoadCsv(path);
        }

        private static bool IsJson(string path)
        {
            return path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        }

        // ---------------- CSV ----------------
        public static void SaveCsv(string path, IEnumerable<PlcTag> tags)
        {
            var sb = new StringBuilder();
            sb.AppendLine("PlcName,Name,Address,Type,StringWords,Category,Writable,Description");
            foreach (var t in tags)
            {
                sb.Append(Esc(NormPlc(t.PlcName))).Append(',')
                  .Append(Esc(t.Name)).Append(',')
                  .Append(Esc(t.Address)).Append(',')
                  .Append(t.Type).Append(',')
                  .Append(t.StringWords).Append(',')
                  .Append(Esc(t.Category)).Append(',')
                  .Append(t.Writable ? "true" : "false").Append(',')
                  .Append(Esc(t.Description))
                  .Append("\r\n");
            }
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        public static List<PlcTag> LoadCsv(string path)
        {
            var list = new List<PlcTag>();
            string[] lines = File.ReadAllLines(path, Encoding.UTF8);
            bool headerSkipped = false;
            foreach (var raw in lines)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var f = ParseCsvLine(raw);
                if (!headerSkipped)
                {
                    headerSkipped = true;
                    if (f.Count > 0 && (f[0].Equals("Name", StringComparison.OrdinalIgnoreCase)
                        || f[0].Equals("PlcName", StringComparison.OrdinalIgnoreCase)))
                        continue; // 標頭列
                }
                if (f.Count < 3) continue;
                int offset = f.Count >= 8 ? 1 : 0;
                var tag = new PlcTag
                {
                    PlcName = offset == 1 ? NormPlc(f[0]) : "PLC1",
                    Name = f[offset + 0],
                    Address = f[offset + 1],
                    Type = ParseType(f[offset + 2]),
                    StringWords = (f.Count > offset + 3) ? SafeInt(f[offset + 3], 8) : 8,
                    Category = (f.Count > offset + 4 && !string.IsNullOrWhiteSpace(f[offset + 4])) ? f[offset + 4] : "DIO",
                    Writable = (f.Count > offset + 5) ? SafeBool(f[offset + 5], true) : true,
                    Description = (f.Count > offset + 6) ? f[offset + 6] : ""
                };
                list.Add(tag);
            }
            return list;
        }

        private static string Esc(string s)
        {
            s = s ?? "";
            if (s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 || s.IndexOf('\n') >= 0 || s.IndexOf('\r') >= 0)
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        private static List<string> ParseCsvLine(string line)
        {
            var result = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else sb.Append(c);
                }
                else
                {
                    if (c == '"') inQuotes = true;
                    else if (c == ',') { result.Add(sb.ToString()); sb.Clear(); }
                    else sb.Append(c);
                }
            }
            result.Add(sb.ToString());
            return result;
        }

        // ---------------- JSON ----------------
        public static void SaveJson(string path, IEnumerable<PlcTag> tags)
        {
            var arr = new List<object>();
            foreach (var t in tags)
            {
                var o = new Dictionary<string, object>();
                o["PlcName"] = NormPlc(t.PlcName);
                o["Name"] = t.Name;
                o["Address"] = t.Address;
                o["Type"] = t.Type.ToString();
                o["StringWords"] = t.StringWords;
                o["Category"] = t.Category;
                o["Writable"] = t.Writable;
                o["Description"] = t.Description;
                arr.Add(o);
            }
            File.WriteAllText(path, MiniJson.Serialize(arr), Encoding.UTF8);
        }

        public static List<PlcTag> LoadJson(string path)
        {
            var list = new List<PlcTag>();
            object root = MiniJson.Parse(File.ReadAllText(path, Encoding.UTF8));
            var arr = root as List<object>;
            if (arr == null) return list;
            foreach (var item in arr)
            {
                var o = item as Dictionary<string, object>;
                if (o == null) continue;
                var tag = new PlcTag
                {
                    Name = Get(o, "Name"),
                    PlcName = NormPlc(Get(o, "PlcName")),
                    Address = Get(o, "Address"),
                    Type = ParseType(Get(o, "Type")),
                    StringWords = SafeInt(Get(o, "StringWords"), 8),
                    Category = Get(o, "Category"),
                    Writable = SafeBool(Get(o, "Writable"), true),
                    Description = Get(o, "Description")
                };
                if (string.IsNullOrWhiteSpace(tag.Category)) tag.Category = "DIO";
                list.Add(tag);
            }
            return list;
        }

        private static string Get(Dictionary<string, object> o, string key)
        {
            object v; return o.TryGetValue(key, out v) && v != null ? v.ToString() : "";
        }

        // ---------------- 共用 ----------------
        private static DataType ParseType(string s)
        {
            s = (s ?? "").Trim();
            DataType t;
            if (Enum.TryParse(s, true, out t)) return t;
            // 常見別名
            switch (s.ToUpperInvariant())
            {
                case "STRING": return DataType.Str;
                case "WORD": return DataType.Int16;
                case "DWORD": return DataType.Int32;
                case "FLOAT": return DataType.Real;
                default: return DataType.Int16;
            }
        }

        private static int SafeInt(string s, int def)
        {
            int v;
            if (int.TryParse((s ?? "").Trim(), out v)) return v;
            double d;
            if (double.TryParse((s ?? "").Trim(), out d)) return (int)d;
            return def;
        }

        private static bool SafeBool(string s, bool def)
        {
            bool v;
            if (bool.TryParse((s ?? "").Trim(), out v)) return v;
            string text = (s ?? "").Trim();
            if (text == "1" || text.Equals("yes", StringComparison.OrdinalIgnoreCase) || text.Equals("on", StringComparison.OrdinalIgnoreCase)) return true;
            if (text == "0" || text.Equals("no", StringComparison.OrdinalIgnoreCase) || text.Equals("off", StringComparison.OrdinalIgnoreCase)) return false;
            return def;
        }

        private static string NormPlc(string text)
        {
            return string.IsNullOrWhiteSpace(text) ? "PLC1" : text.Trim();
        }
    }
}
