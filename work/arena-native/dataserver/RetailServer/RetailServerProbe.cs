// RetailServerProbe.exe <game root> [patched dir] [cast timelines tsv.gz]
// Runs the RETAIL server-side branches of the shared gameplay code in a headless GameClient, using the private patched
// MergedUnity.dll (RetailServer/patched, built by PatchServer.cs) where GameClient.IsServer reads GameClient.RetailServerIsServer.
//   1. setup: two champions from Gameplay.go.bin, an AbilityStateSystem each, ability/slot/group tables built by the retail server
//      setup functions #f.#mY::#HX/#LX/#NX/#UX (shipped, no client caller);
//   2. cast intake: a movement command carrying WantsToCast through #vNb.#E7b::#Ot (server path: #f.#fe::#Yd), then the host glue
//      that the client does not ship (check #f.#mY::#WX, start #f.#mY::#ZX, as in the client-local #f.#JY::#DY);
//   3. frames: AbilityStateSystem update (#mY.#VX GCD, #mY.#gY charges, #mY.#7X cast -> #9X windup -> #aY server release, #mY.#iY),
//      the cast object's registered Update, movement commands;
//   4. same scenario with IsServer=false for contrast; comparisons with Cast/AbilitySystem, Movement/Locomotion and replays.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using DataHost.Oracle;

partial class RetailServerProbe
{
    const BindingFlags All = RetailWorld.All;
    static TextWriter O = RetailWorld.Out;
    static RetailWorld w;
    static FieldInfo serverFlag;
    static Type tccT, edcT, ofT, cmT, stIdT, ocT, xdT, kyT, lyT, gidT;
    static MethodInfo mHX, mLX, mNX, mUX, mWX, mZX, m4X, mVX, mGY, m7X, mIY, mJYUpdate, mOt, mZRb, mH0b, mTypeName, mPropGetTypeId;
    static object Core { get { return w.Client; } }

    static void Main(string[] a)
    {
        string root = a.Length > 0 ? a[0] : @"D:\Steam\steamapps\common\Battlerite";
        string here = Path.GetDirectoryName(typeof(RetailServerProbe).Assembly.Location);
        string patched = a.Length > 1 ? a[1] : Path.GetFullPath(Path.Combine(here, @"..\RetailServer\patched"));
        string timelines = a.Length > 2 ? a[2] : Path.GetFullPath(Path.Combine(here, @"..\Cast\data\v410_cast_timelines.tsv.gz"));
        string managed = Path.Combine(root, "Battlerite_Data", "Managed");
        string patchedDll = Path.Combine(patched, "MergedUnity.dll");
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            var n = new AssemblyName(e.Name).Name;
            if (n == "MergedUnity") return Assembly.LoadFrom(patchedDll);
            var f = Path.Combine(managed, n + ".dll"); return File.Exists(f) ? Assembly.LoadFrom(f) : null;
        };
        try
        {
            // Load the patched copy first: RetailWorld's LoadFrom(<install>\MergedUnity.dll) then binds to this already-loaded identity.
            var unity = Assembly.LoadFrom(patchedDll);
            Run(root, unity, timelines);
        }
        catch (Exception e) { O.WriteLine("FAIL " + RetailWorld.Unwrap(e)); if (w != null) foreach (var x in w.RecentErrors(6)) O.WriteLine("  log " + x); Environment.Exit(1); }
    }

    static void Bind()
    {
        var U = w.Unity;
        tccT = U.GetType("#pcc.#Tcc"); edcT = U.GetType("#pcc.#Edc"); ofT = U.GetType("#vNb.#of"); cmT = U.GetType("#f.#cm");
        stIdT = U.GetType("Gameplay.StateTableId") ?? U.GetTypes().First(t => t.Name == "StateTableId");
        ocT = U.GetType("#vNb.#E7b+#oc"); xdT = U.GetType("#vNb.#E7b+#Xd"); gidT = w.IdT;
        mHX = w.Method("#f.#mY", "#HX"); mLX = w.Method("#f.#mY", "#LX"); mNX = w.Method("#f.#mY", "#NX"); mUX = w.Method("#f.#mY", "#UX");
        mWX = w.Method("#f.#mY", "#WX"); mZX = w.Method("#f.#mY", "#ZX"); m4X = w.Method("#f.#mY", "#4X");
        mVX = w.Method("#f.#mY", "#VX"); mGY = w.Method("#f.#mY", "#gY"); m7X = w.Method("#f.#mY", "#7X"); mIY = w.Method("#f.#mY", "#iY");
        kyT = mWX.ReturnType; lyT = mWX.GetParameters()[3].ParameterType.GetElementType();
        mJYUpdate = w.Method("#f.#JY", "Update");
        mOt = w.Method("#vNb.#E7b", "#Ot", m => m.GetParameters()[1].ParameterType.IsByRef);
        mZRb = w.ClientT.GetMethods(All).Concat(w.CoreT.GetMethods(All)).FirstOrDefault(m => m.Name == "#ZRb" && m.GetParameters().Length == 2);
        mH0b = w.CoreT.GetMethods(All).First(m => m.Name == "#H0b" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == gidT && m.GetParameters()[1].ParameterType == typeof(int));
        mTypeName = w.TypeIdT.GetMethods(All).FirstOrDefault(m => m.Name == "ToString" && m.GetParameters().Length == 1);
        mPropGetTypeId = w.CoreT.GetMethods(All).First(m => m.Name == "GetTypeId" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == gidT);
    }

    // ---------- small reflection helpers ----------
    static bool IsServer { get { return (bool)w.ClientT.GetProperty("IsServer", All).GetValue(Core, null); } }
    static object TypeIdOf(int hash)
    {
        var ctor = w.TypeIdT.GetConstructors(All).FirstOrDefault(c => c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType == typeof(int));
        if (ctor != null) return ctor.Invoke(new object[] { hash });
        var v = Activator.CreateInstance(w.TypeIdT); w.TypeIdT.GetFields(All).First(f => f.FieldType == typeof(int)).SetValue(v, hash); return v;
    }
    static string Name(object typeId)
    {
        if (typeId == null) return "-";
        try { return mTypeName != null ? (string)mTypeName.Invoke(typeId, new[] { w.Inner }) : typeId.ToString(); } catch { return typeId.ToString(); }
    }
    static object TypeIdOfObject(object id) { return mPropGetTypeId.Invoke(Core, new[] { id }); }
    // #Edc(GameClient game, GameObjectId id, GameObjectTypeId componentType, GameObjectId sourceId = default, bool useSelfCache = true)
    static object Edc(object id) { return edcT.GetConstructors(All).First(c => c.GetParameters().Length == 5 && c.GetParameters()[1].ParameterType == gidT).Invoke(new[] { Core, id, TypeIdOfObject(id), Activator.CreateInstance(gidT), (object)true }); }
    static T DataValue<T>(object typeId, string constName)
    {
        var get = w.CoreT.GetMethods(All).First(m => m.Name == "GetData" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == w.TypeIdT && m.GetParameters()[1].ParameterType == typeof(int) && m.ReturnType == w.GameValueT);
        var gv = get.Invoke(Core, new[] { typeId, (object)w.Hash(constName) });
        var conv = w.GameValueT.GetMethods(All).First(m => (m.Name == "op_Implicit" || m.Name == "op_Explicit") && m.ReturnType == typeof(T) && m.GetParameters()[0].ParameterType == w.GameValueT);
        return (T)conv.Invoke(null, new[] { gv });
    }
    static List<object> List(object owner, string listName)
    {
        var l = mH0b.Invoke(Core, new object[] { owner, w.Hash(listName) });
        var res = new List<object>();
        var en = l.GetType().GetMethod("GetEnumerator").Invoke(l, null);
        var mn = en.GetType().GetMethod("MoveNext"); var cur = en.GetType().GetProperty("Current");
        while ((bool)mn.Invoke(en, null)) res.Add(cur.GetValue(en, null));
        return res;
    }
    static object Table(object stateTableId)
    {
        var ctor = ofT.GetConstructors(All).First(c => c.GetParameters().Length == 2 && c.GetParameters()[1].ParameterType.Name == "StateTableId");
        var want = ctor.GetParameters()[1].ParameterType;
        if (stateTableId.GetType() != want)
            stateTableId = stateTableId.GetType().GetMethods(All).Concat(want.GetMethods(All)).First(m => (m.Name == "op_Implicit" || m.Name == "op_Explicit") && m.ReturnType == want && m.GetParameters()[0].ParameterType == stateTableId.GetType()).Invoke(null, new[] { stateTableId });
        return ctor.Invoke(new[] { Core, stateTableId });
    }
    static T TGet<T>(object table, string name)
    {
        var g = ofT.GetMethods(All).First(m => m.Name == "Get" && m.IsGenericMethod && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType == typeof(int)).MakeGenericMethod(typeof(T));
        var ps = new object[g.GetParameters().Length]; ps[0] = w.Hash(name); for (int i = 1; i < ps.Length; i++) ps[i] = g.GetParameters()[i].DefaultValue;
        return (T)g.Invoke(table, ps);
    }
    static object TableTypeId(object table) { return ofT.GetProperty("TypeId", All).GetValue(table, null); }
    static object Cm(object table, object self) { return cmT.GetConstructors(All).First().Invoke(new[] { table, self }); }
    static object CmProp(object cm, string p) { return cmT.GetProperty(p, All).GetValue(cm, null); }
    static float CooldownLeft(object cm) { var m = cmT.GetMethods(All).First(x => x.Name == "#tf" && x.GetParameters().Length == 1); return (float)m.Invoke(cm, new object[] { false }); }
    static float ChargeLeft(object cm) { var m = cmT.GetMethods(All).First(x => x.Name == "#qf" && x.GetParameters().Length == 1); return (float)m.Invoke(cm, new object[] { false }); }
    static string F(float v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }
    static string F(double v) { return v.ToString("0.####", CultureInfo.InvariantCulture); }
}
