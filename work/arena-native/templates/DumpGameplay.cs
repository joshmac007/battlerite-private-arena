// Decodes the retail Gameplay.go.bin with the shipping StunShared.SJSONBinary.Decode
// and writes every game object as JSON. Usage: DumpGameplay.exe <Battlerite game dir> <out.json>
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

static class DumpGameplay {
    static void Main(string[] args) {
        string game = args[0], managed = Path.Combine(game, @"Battlerite_Data\Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => {
            var f = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(f) ? Assembly.LoadFrom(f) : null;
        };
        Type sjson = null;
        foreach (var f in Directory.GetFiles(managed, "*.dll")) {
            try { sjson = Assembly.LoadFrom(f).GetType("StunShared.SJSONBinary"); } catch { }
            if (sjson != null) break;
        }
        if (sjson == null) throw new Exception("StunShared.SJSONBinary not found in " + managed);
        string bin = Path.Combine(game, @"Battlerite\Gameplay.go.bin");
        if (!File.Exists(bin)) bin = Path.Combine(game, "Gameplay.go.bin");
        object root;
        using (var r = new BinaryReader(File.OpenRead(bin))) root = sjson.GetMethod("Decode").Invoke(null, new object[] { r });
        var sb = new StringBuilder();
        Write(sb, root);
        File.WriteAllText(args[1], sb.ToString(), new UTF8Encoding(false));
        Console.WriteLine("wrote " + args[1] + " from " + bin);
    }
    static void Write(StringBuilder sb, object v) {
        if (v == null) { sb.Append("null"); return; }
        if (v is string) { Str(sb, (string)v); return; }
        if (v is bool) { sb.Append((bool)v ? "true" : "false"); return; }
        if (v is int || v is long || v is short || v is byte || v is uint || v is ulong) { sb.Append(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)); return; }
        if (v is float || v is double) {
            double d = Convert.ToDouble(v);
            if (double.IsNaN(d) || double.IsInfinity(d)) Str(sb, d.ToString()); else sb.Append(d.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            return;
        }
        var dict = v as IDictionary;
        if (dict != null) {
            sb.Append('{'); bool first = true;
            foreach (DictionaryEntry e in dict) { if (!first) sb.Append(','); first = false; Str(sb, Convert.ToString(e.Key)); sb.Append(':'); Write(sb, e.Value); }
            sb.Append('}'); return;
        }
        var list = v as IEnumerable;
        if (list != null) {
            sb.Append('['); bool first = true;
            foreach (var x in list) { if (!first) sb.Append(','); first = false; Write(sb, x); }
            sb.Append(']'); return;
        }
        Str(sb, v.ToString());
    }
    static void Str(StringBuilder sb, string s) {
        sb.Append('"');
        foreach (var c in s) {
            if (c == '"' || c == '\\') sb.Append('\\').Append(c);
            else if (c < 0x20) sb.AppendFormat("\\u{0:x4}", (int)c);
            else sb.Append(c);
        }
        sb.Append('"');
    }
}
