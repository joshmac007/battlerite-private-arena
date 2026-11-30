// OracleIndex.exe <game root> <out json> <out md>
// Indexes every method body in MergedShared.dll + MergedUnity.dll that loads a Gameplay.go.bin Constant/State name,
// either as its MurMur hash (ldc.i4, |value| >= 65536 to avoid small-literal collisions) or as the name string (ldstr).
// Per method: names read (+ the accessor the hash feeds, i.e. the first call within 10 instructions), callees/callers
// inside the two retail DLLs, whether UnityEngine is reachable (transitive, benign math structs excluded), the registered
// game-object script it belongs to (GameObjectTypeIdAttribute on the declaring type or an outer type), feature flags and
// a classification (presentation vs gameplay value computation). Writes the machine index (json) and a readable digest (md).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using DataHost;

class OracleIndex
{
    class Use { public string Name; public string Kind; public string Via; public int Count; }
    class M
    {
        public MethodDefinition Def; public string Id; public string Asm; public string Script; public int ScriptId;
        public Dictionary<string, Use> Uses = new Dictionary<string, Use>();
        public HashSet<string> Callees = new HashSet<string>(); public HashSet<string> Callers = new HashSet<string>();
        public HashSet<string> Flags = new HashSet<string>(); public List<string> UnityDirect = new List<string>();
        public bool UnityReach; public string UnityPath; public int FloatOps; public int Il; public string Category; public bool Computes;
        public List<string> FloatLits = new List<string>();
    }

    static readonly HashSet<string> Benign = new HashSet<string> { "UnityEngine.Mathf", "UnityEngine.Vector2", "UnityEngine.Vector3", "UnityEngine.Vector4",
        "UnityEngine.Quaternion", "UnityEngine.Color", "UnityEngine.Color32", "UnityEngine.Rect", "UnityEngine.Bounds", "UnityEngine.Matrix4x4", "UnityEngine.Random", "UnityEngine.Time" };
    static readonly string[] PresentationNs = { "BloodGUI", "StunGUI", "EffectSystem", "Gameplay.View", "GUITests", "GeneralVR", "InControl", "Battlerite", "GraphicsSettings", "MergedUnity.Glues", "VoiceOver", "Newtonsoft", "UnityMain", "UnityShared", "Volgo", "Gameplay.DataIO", "Gameplay.Profiling", "Avro", "KafkaRest" };

    static IEnumerable<TypeDefinition> All(TypeDefinition t) { yield return t; foreach (var s in t.NestedTypes) foreach (var c in All(s)) yield return c; }
    static string Key(MethodReference r) { var d = r.DeclaringType.GetElementType(); return d.FullName + "::" + r.Name + "/" + r.Parameters.Count; }

    static void Main(string[] a)
    {
        string root = a[0], managed = Path.Combine(root, @"Battlerite_Data\Managed");
        var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        var cat = RetailCatalog.Load(root);
        // name hash -> (name, kind)
        var byHash = new Dictionary<int, string>(); var kind = new Dictionary<string, string>(); var owners = new Dictionary<string, int>();
        foreach (var t in cat.Types)
        {
            foreach (var c in t.OwnConsts) { AddName(byHash, kind, c.Name, "const"); owners[c.Name] = owners.TryGetValue(c.Name, out int o) ? o + 1 : 1; }
            foreach (var s in t.OwnStates) { AddName(byHash, kind, s.Name, "state"); owners[s.Name] = owners.TryGetValue(s.Name, out int o) ? o + 1 : 1; }
        }
        var nameSet = new HashSet<string>(kind.Keys);
        stdout.WriteLine("names=" + kind.Count + " hashes=" + byHash.Count);

        var typeNames = cat.Types.ToDictionary(t => t.Id, t => t.Name);
        var res = new DefaultAssemblyResolver(); res.AddSearchDirectory(managed);
        var rp = new ReaderParameters { AssemblyResolver = res };
        var methods = new Dictionary<string, M>();
        foreach (var dll in new[] { "MergedShared.dll", "MergedUnity.dll" })
        {
            var mod = AssemblyDefinition.ReadAssembly(Path.Combine(managed, dll), rp).MainModule;
            foreach (var t in mod.Types.SelectMany(All))
            {
                // registered script owning this type
                string script = null; int sid = 0;
                for (var x = t; x != null && script == null; x = x.DeclaringType)
                {
                    var att = x.CustomAttributes.FirstOrDefault(c => c.AttributeType.Name == "GameObjectTypeIdAttribute");
                    if (att != null) { sid = (int)att.ConstructorArguments[0].Value; script = typeNames.TryGetValue(sid, out var nm) ? nm : sid.ToString(); }
                }
                foreach (var me in t.Methods.Where(x => x.HasBody))
                {
                    var m = new M { Def = me, Id = Key(me), Asm = dll, Script = script, ScriptId = sid };
                    if (methods.ContainsKey(m.Id)) m.Id += "#" + me.MetadataToken.RID;
                    methods[m.Id] = m;
                    var ins = me.Body.Instructions; m.Il = ins.Count;
                    for (int i = 0; i < ins.Count; i++)
                    {
                        var x = ins[i];
                        string nmHit = null;
                        if (x.OpCode.Code == Code.Ldc_I4 && x.Operand is int v && (v >= 65536 || v <= -65536)) byHash.TryGetValue(v, out nmHit);
                        else if (x.OpCode.Code == Code.Ldstr && nameSet.Contains((string)x.Operand)) nmHit = (string)x.Operand;
                        if (nmHit != null)
                        {
                            string via = "";
                            for (int j = i + 1; j < Math.Min(ins.Count, i + 11); j++) { if (ins[j].Operand is MethodReference mr) { via = mr.DeclaringType.Name + "::" + mr.Name; break; } }
                            if (!m.Uses.TryGetValue(nmHit, out var u)) m.Uses[nmHit] = u = new Use { Name = nmHit, Kind = kind[nmHit], Via = via };
                            else if (!u.Via.Contains(via)) u.Via += "|" + via;
                            u.Count++;
                        }
                        if (x.OpCode.Code == Code.Ldc_R4) { m.FloatLits.Add(((float)x.Operand).ToString("R", CultureInfo.InvariantCulture)); }
                        switch (x.OpCode.Code) { case Code.Mul: case Code.Div: case Code.Add: case Code.Sub: case Code.Neg: case Code.Rem: m.FloatOps++; break; }
                        if (x.Operand is MethodReference r)
                        {
                            var dt = r.DeclaringType.GetElementType(); string tn = dt.FullName;
                            if (tn.StartsWith("UnityEngine") && !Benign.Contains(tn)) { if (m.UnityDirect.Count < 5 && !m.UnityDirect.Contains(tn + "::" + r.Name)) m.UnityDirect.Add(tn + "::" + r.Name); continue; }
                            if (tn.StartsWith("UnityEngine.Vector") || tn == "UnityEngine.Mathf" || tn.StartsWith("MathCore.Vector")) m.FloatOps++;
                            if (r.Name == "TrySampleCurve" || r.Name == "SampleCurve" || (dt.Name == "#W7b" && r.Name == "Sample")) m.Flags.Add("curve");
                            if (dt.Namespace == "CollisionLibrary" || dt.Name == "GeometryMath") m.Flags.Add("collision");
                            if (dt.Name.StartsWith("AimAssistance") || dt.Name == "Pathfinder") m.Flags.Add("aim/path");
                            if (dt.Name == "#Jcc" && r.Name == "Apply") m.Flags.Add("modification");
                            if (r.Name == "ChangeState") m.Flags.Add("changeState");
                            if ((dt.Name == "#of" && r.Name == "Set") || (dt.Name == "#b" && r.Name == "SetState") || (dt.Name == "DataTable" && r.Name == "Set") || (dt.Name == "#Jcc" && (r.Name == "Apply" || r.Name == "SetValue"))) m.Flags.Add("writesState");
                            if (dt.Namespace == "Gameplay.View") m.Flags.Add("view");
                            if (dt.Name == "#4b" && r.Name == "UpdatePosition") m.Flags.Add("projectilePos");
                            if (dt.Namespace == "System" || dt.Namespace.StartsWith("System.")) continue;
                            m.Callees.Add(Key(r));
                        }
                        else if (x.Operand is FieldReference fr && fr.DeclaringType.FullName.StartsWith("UnityEngine") && !Benign.Contains(fr.DeclaringType.FullName))
                        { if (m.UnityDirect.Count < 5) m.UnityDirect.Add(fr.DeclaringType.FullName + "::" + fr.Name); }
                    }
                }
            }
        }
        stdout.WriteLine("methods=" + methods.Count);
        // callers + unity reach (reverse BFS from direct-Unity methods)
        foreach (var m in methods.Values) foreach (var c in m.Callees) if (methods.TryGetValue(c, out var cm)) cm.Callers.Add(m.Id);
        var q = new Queue<M>();
        foreach (var m in methods.Values) if (m.UnityDirect.Count > 0) { m.UnityReach = true; m.UnityPath = m.UnityDirect[0]; q.Enqueue(m); }
        while (q.Count > 0) { var m = q.Dequeue(); foreach (var c in m.Callers) { var cm = methods[c]; if (cm.UnityReach) continue; cm.UnityReach = true; cm.UnityPath = Short(m.Id) + " > " + m.UnityPath; if (cm.UnityPath.Length > 300) cm.UnityPath = cm.UnityPath.Substring(0, 300); q.Enqueue(cm); } }

        var indexed = methods.Values.Where(m => m.Uses.Count > 0).ToList();
        foreach (var m in indexed) Classify(m);
        stdout.WriteLine("methods reading names=" + indexed.Count + " unityReach=" + indexed.Count(m => m.UnityReach));

        // per name
        var perName = new SortedDictionary<string, List<M>>(StringComparer.Ordinal);
        foreach (var m in indexed) foreach (var n in m.Uses.Keys) { if (!perName.TryGetValue(n, out var l)) perName[n] = l = new List<M>(); l.Add(m); }

        // JSON
        var sb = new StringBuilder();
        sb.Append("{\n\"generated\":\"").Append(DateTime.Now.ToString("s")).Append("\",\"gameplayVersion\":410,\n\"method\":\"ldc.i4 MurMurHash3(name) (|v|>=65536) or ldstr name, over every method body of MergedShared.dll+MergedUnity.dll; names = all Constant and State names of Gameplay.go.bin\",\n");
        sb.Append("\"counts\":{\"names\":").Append(kind.Count).Append(",\"methodsScanned\":").Append(methods.Count).Append(",\"methodsReadingNames\":").Append(indexed.Count)
          .Append(",\"namesReferenced\":").Append(perName.Count).Append(",\"namesReferencedByGameplayCompute\":").Append(perName.Count(p => p.Value.Any(m => m.Computes)))
          .Append(",\"unityReachingMethods\":").Append(indexed.Count(m => m.UnityReach)).Append(",\"byCategory\":{")
          .Append(string.Join(",", indexed.GroupBy(m => m.Category).OrderByDescending(g => g.Count()).Select(g => J(g.Key) + ":" + g.Count()))).Append("}},\n");
        sb.Append("\"names\":{\n");
        sb.Append(string.Join(",\n", perName.Select(p => J(p.Key) + ":{\"kind\":" + J(kind[p.Key]) + ",\"declaredOn\":" + owners[p.Key] + ",\"methods\":[" +
            string.Join(",", p.Value.OrderBy(m => m.Category).Select(m => "{\"m\":" + J(m.Id) + ",\"cat\":" + J(m.Category) + ",\"computes\":" + (m.Computes ? "true" : "false") + ",\"unity\":" + (m.UnityReach ? "true" : "false") + ",\"via\":" + J(m.Uses[p.Key].Via) + (m.Script != null ? ",\"script\":" + J(m.Script) : "") + "}")) + "]}")));
        sb.Append("\n},\n\"methods\":{\n");
        sb.Append(string.Join(",\n", indexed.OrderBy(m => m.Id, StringComparer.Ordinal).Select(m => J(m.Id) + ":{\"asm\":" + J(m.Asm) + ",\"il\":" + m.Il + ",\"cat\":" + J(m.Category) + ",\"computes\":" + (m.Computes ? "true" : "false") +
            (m.Script != null ? ",\"script\":" + J(m.Script) + ",\"scriptId\":" + m.ScriptId : "") + ",\"unity\":" + (m.UnityReach ? J(m.UnityPath) : "false") + ",\"flags\":[" + string.Join(",", m.Flags.OrderBy(f => f).Select(J)) + "]" +
            ",\"floatOps\":" + m.FloatOps + ",\"floatLiterals\":[" + string.Join(",", m.FloatLits.Distinct().Take(20).Select(J)) + "]" +
            ",\"reads\":{" + string.Join(",", m.Uses.Values.OrderBy(u => u.Name).Select(u => J(u.Name) + ":" + J(u.Kind + " via " + u.Via))) + "}" +
            ",\"callees\":[" + string.Join(",", m.Callees.Where(methods.ContainsKey).Take(40).Select(J)) + "],\"callers\":[" + string.Join(",", m.Callers.Take(40).Select(J)) + "]}")));
        sb.Append("\n}\n}\n");
        File.WriteAllText(a[1], sb.ToString(), new UTF8Encoding(false));

        WriteMd(a[2], kind, owners, perName, indexed, methods.Count);
        stdout.WriteLine("wrote " + a[1] + " and " + a[2]);
    }

    static void AddName(Dictionary<int, string> byHash, Dictionary<string, string> kind, string n, string k)
    {
        if (kind.TryGetValue(n, out var ok)) { if (!ok.Contains(k)) kind[n] = ok + "+" + k; return; }
        kind[n] = k; int h = RetailCatalog.Hash(n); if (!byHash.ContainsKey(h)) byHash[h] = n;
    }
    static string Short(string id) { int i = id.LastIndexOf('.', id.IndexOf("::", StringComparison.Ordinal) < 0 ? id.Length - 1 : id.IndexOf("::", StringComparison.Ordinal)); return i < 0 ? id : id.Substring(i + 1); }

    static readonly string[] CdNames = { "Cooldown", "Charge", "GlobalCooldown", "Recharge" };
    static void Classify(M m)
    {
        string t = m.Def.DeclaringType.FullName, s = m.Script ?? "";
        var names = m.Uses.Keys.ToList();
        bool pres = m.UnityReach || PresentationNs.Any(ns => t.StartsWith(ns + ".", StringComparison.Ordinal) || t == ns) || (m.Def.DeclaringType.Namespace == "" && !t.StartsWith("#") && !t.StartsWith("<"))
                    || t.Contains("Hud") || t.Contains("HUD") || t.Contains("UI_") || t.Contains("Tooltip");
        Func<string, bool> any = k => names.Any(n => n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
        string c;
        if (s.Contains("AimPreview") || any("AimPreview")) c = "aim-preview";
        else if (t.StartsWith("Gameplay.Tooltip") || t.Contains("Tooltip") || t.StartsWith("GameTool")) c = "tooltip/text";
        else if (!pres && m.Flags.Contains("view") && !m.Flags.Contains("writesState")) c = "presentation:view-state";
        else if (pres) c = (any("Cooldown") || any("Charge")) ? "presentation:cooldown/charge-display" : (any("Damage") || any("Heal")) ? "presentation:damage-numbers" : "presentation";
        else if (m.Flags.Contains("modification")) c = "buff-modifier";
        else if (s.Contains("Knockback") || any("Knockback") || any("Force")) c = "knockback";
        else if (m.Flags.Contains("curve") || m.Flags.Contains("projectilePos")) c = "curve/trajectory";
        else if (CdNames.Any(k => any(k))) c = "cooldown/charge";
        else if (any("Cast") || any("Ability")) c = "cast/ability";
        else if (m.Flags.Contains("collision") || m.Flags.Contains("aim/path")) c = "collision/aim";
        else if (any("Movement") || any("Velocity") || any("Position") || any("Speed") || any("Rotation")) c = "movement";
        else if (any("Damage") || any("Heal") || any("Health") || any("Energy") || any("Shield")) c = "vitals";
        else if (any("Duration") || any("Stacks") || any("Tick")) c = "buff-timing";
        else c = "gameplay-other";
        m.Category = c;
        m.Computes = !c.StartsWith("presentation") && c != "tooltip/text" && m.FloatOps > 0;
    }

    static string J(string s)
    {
        var b = new StringBuilder("\"");
        foreach (var ch in s ?? "") { if (ch == '"' || ch == '\\') b.Append('\\').Append(ch); else if (ch < 32) b.Append("\\u").Append(((int)ch).ToString("x4")); else b.Append(ch); }
        return b.Append('"').ToString();
    }

    static void WriteMd(string path, Dictionary<string, string> kind, Dictionary<string, int> owners, SortedDictionary<string, List<M>> perName, List<M> indexed, int scanned)
    {
        var w = new StringBuilder();
        w.AppendLine("# Retail client oracle index (generated)");
        w.AppendLine();
        w.AppendLine("Generated by `bin/OracleIndex.exe` (`Oracle/OracleIndex.cs`, `build_oracle.ps1 -Index`). Machine index: `outputs/Data host - oracle index.json`.");
        w.AppendLine("Hand-written findings and probes for the open questions: `specs/oracle-findings.md`.");
        w.AppendLine();
        w.AppendLine("Method: every method body of `MergedShared.dll` and `MergedUnity.dll` is scanned for `ldc.i4 <MurMurHash3(name)>` (|value| >= 65536) or `ldstr <name>` where name is any Constant or State name of `Gameplay.go.bin` (v410). " +
            "`via` is the first call after the literal (the accessor it feeds). Unity reach is transitive over direct calls inside the two DLLs (math structs excluded). Categories are heuristic: presentation = reaches UnityEngine or lives in a UI/view namespace; the gameplay categories are chosen from feature flags (modification Apply, curve sampling, collision) then from the names read. `computes` = gameplay category and the body does arithmetic.");
        w.AppendLine();
        w.AppendLine($"- Names in data: {kind.Count}; methods scanned: {scanned}; methods reading at least one name: {indexed.Count}; names referenced by client code: {perName.Count}; by a gameplay-computing method: {perName.Count(p => p.Value.Any(m => m.Computes))}.");
        w.AppendLine("- Methods per category: " + string.Join(", ", indexed.GroupBy(m => m.Category).OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")) + ".");
        w.AppendLine("- Accessors (most common `via`): " + string.Join(", ", indexed.SelectMany(m => m.Uses.Values).SelectMany(u => u.Via.Split('|')).Where(v => v != "").GroupBy(v => v).OrderByDescending(g => g.Count()).Take(12).Select(g => $"`{g.Key}` {g.Count()}")) + ".");
        w.AppendLine();
        w.AppendLine("## Per category: methods that compute gameplay values");
        foreach (var g in indexed.Where(m => m.Computes).GroupBy(m => m.Category).OrderBy(g => g.Key))
        {
            w.AppendLine();
            w.AppendLine($"### {g.Key} ({g.Count()} methods)");
            w.AppendLine();
            foreach (var m in g.OrderByDescending(m => m.Uses.Count).Take(40))
                w.AppendLine($"- `{m.Id}`{(m.Script != null ? " [script " + m.Script + "]" : "")} il {m.Il}{(m.Flags.Count > 0 ? " {" + string.Join(",", m.Flags) + "}" : "")}: " + string.Join(", ", m.Uses.Keys.OrderBy(x => x).Take(14)) + (m.Uses.Count > 14 ? ", ..." : ""));
            if (g.Count() > 40) w.AppendLine($"- ... {g.Count() - 40} more in the json");
        }
        w.AppendLine();
        w.AppendLine("## Per constant/state name");
        w.AppendLine();
        w.AppendLine("Columns: name, kind, rows declaring it, gameplay-computing methods (up to 6, script in brackets), presentation-only methods count. Names read only by presentation are listed last.");
        w.AppendLine();
        w.AppendLine("| name | kind | rows | gameplay methods | presentation |");
        w.AppendLine("| --- | --- | --- | --- | --- |");
        foreach (var p in perName.OrderBy(p => p.Value.Any(m => !m.Category.StartsWith("presentation") && m.Category != "tooltip/text") ? 0 : 1).ThenBy(p => p.Key, StringComparer.Ordinal))
        {
            var gm = p.Value.Where(m => !m.Category.StartsWith("presentation") && m.Category != "tooltip/text").ToList();
            int pr = p.Value.Count - gm.Count;
            w.AppendLine($"| {p.Key} | {kind[p.Key]} | {owners[p.Key]} | " + string.Join("<br>", gm.Take(6).Select(m => $"{m.Category}: `{Short(m.Id)}`" + (m.Script != null ? " [" + m.Script + "]" : ""))) + (gm.Count > 6 ? $"<br>+{gm.Count - 6}" : "") + $" | {pr} |");
        }
        w.AppendLine();
        var unused = kind.Keys.Where(n => !perName.ContainsKey(n)).Count();
        w.AppendLine($"{unused} names are never referenced by client code (server-only or data-only).");
        File.WriteAllText(path, w.ToString(), new UTF8Encoding(false));
    }
}
