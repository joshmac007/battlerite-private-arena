// ProbeCore.exe [gameRoot]
// Can the retail Gameplay.* data/game core run outside Unity?  Loads Gameplay.go.bin with the shipping DataIO.Load,
// builds GameDataInner (SetData) and calls its public query surface: TryGetTypeId, GetConstantData, IsOfType, TrySampleCurve.
// Then tries to construct the shared game core (#vNb.#b) and the Gameplay.GameClient headless.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

class ProbeCore
{
    // retail logging may replace Console.Out; keep a private writer
    static readonly TextWriter Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
    static void WL(string s) { Out.WriteLine(s); }
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static void Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : @"D:\Steam\steamapps\common\Battlerite";
        string managed = Path.Combine(root, "Battlerite_Data", "Managed");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? Assembly.LoadFrom(f) : null; };
        var unity = Assembly.LoadFrom(Path.Combine(managed, "MergedUnity.dll"));
        string dataDir = Path.Combine(root, "Battlerite");
        var dataio = unity.GetType("Gameplay.DataIO.DataIO");
        object gp = null;
        try
        {
            var load = dataio.GetMethod("Load", All);
            gp = load.Invoke(null, new object[] { dataDir, 410, (ushort)0, 0, null, false, true });
            WL("DataIO.Load -> " + gp.GetType().FullName);
        }
        catch (Exception e) { WL("DataIO.Load failed: " + Unwrap(e)); return; }
        object ns = null;
        try
        {
            var m = dataio.GetMethods(All).First(x => x.Name == "#4ic" && x.GetParameters()[0].ParameterType == typeof(string));
            ns = m.Invoke(null, new object[] { Path.Combine(dataDir, "NetworkStructure.bin") });
            WL("NetworkStructure loaded -> " + ns.GetType().FullName);
        }
        catch (Exception e) { WL("NetworkStructure load failed: " + Unwrap(e)); }
        var innerT = unity.GetType("Gameplay.GameDataInner");
        var inner = Activator.CreateInstance(innerT, true);
        try
        {
            var set = innerT.GetMethods(All).First(m => m.Name == "SetData" && m.GetParameters()[0].ParameterType == gp.GetType());
            set.Invoke(inner, new object[] { gp, ns, false, null, null });
            WL("GameDataInner.SetData OK; IsDataSet=" + innerT.GetProperty("IsDataSet").GetValue(inner, null));
        }
        catch (Exception e) { WL("SetData failed: " + Unwrap(e)); return; }
        // typed queries
        var idT = unity.GetType("Gameplay.GameObjects.GameObjectTypeId");
        object[] a = { "Projectile", null };
        var tryId = innerT.GetMethods(All).First(m => m.Name == "TryGetTypeId" && m.GetParameters()[0].ParameterType == typeof(string));
        bool ok = (bool)tryId.Invoke(inner, a);
        WL("TryGetTypeId(\"Projectile\") -> " + ok + " id=" + a[1]);
        if (ok)
        {
            var sample = innerT.GetMethod("SampleCurve");
            var curveT = unity.GetType("Gameplay.CurveAsset");
            // CurveAsset wraps an AssetGUID; build from the PositionCurve GUID string through its (int,int,int,int) ctor is not possible without decoding, so use the retail constant lookup
            var getConst = innerT.GetMethods(All).First(m => m.Name == "GetConstantData" && !m.IsGenericMethod && m.GetParameters()[1].ParameterType == typeof(string));
            var pc = getConst.Invoke(inner, new object[] { a[1], "PositionCurve" });
            WL("Projectile.PositionCurve constant = " + pc);
            var gv = pc.GetType();
            var conv = gv.GetMethods(All).FirstOrDefault(m => (m.Name == "op_Implicit") && m.ReturnType == curveT && m.GetParameters()[0].ParameterType == gv);
            if (conv != null)
            {
                var curve = conv.Invoke(null, new[] { pc });
                foreach (float t in new[] { 0f, .25f, .5f, 1f })
                    WL("  GameDataInner.SampleCurve(Projectile, PositionCurve, " + t + ") = " + sample.Invoke(inner, new object[] { a[1], curve, t }));
            }
        }
        // shared game core + client headless
        var coreT = unity.GetType("#vNb.#b");
        try
        {
            var core = Activator.CreateInstance(coreT, All, null, new object[] { inner, false }, null);
            WL("Constructed shared game core #vNb.#b headless: " + (core != null));
        }
        catch (Exception e) { WL("core ctor failed: " + Unwrap(e)); }
        try
        {
            var clientT = unity.GetType("Gameplay.GameClient");
            var ctor = clientT.GetConstructors(All).First();
            var ps = ctor.GetParameters();
            WL("GameClient ctor: " + string.Join(", ", ps.Select(p => p.ParameterType.Name + " " + p.Name)));
            var vals = ps.Select(p => p.ParameterType == innerT ? inner : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
            var client = ctor.Invoke(vals);
            WL("Constructed Gameplay.GameClient headless: " + (client != null));
        }
        catch (Exception e) { WL("GameClient ctor failed: " + Unwrap(e)); }
    }
    static string Unwrap(Exception e) { while (e.InnerException != null) e = e.InnerException; return e.GetType().Name + ": " + e.Message + " @ " + (e.StackTrace ?? "").Split('\n').FirstOrDefault(); }
}
