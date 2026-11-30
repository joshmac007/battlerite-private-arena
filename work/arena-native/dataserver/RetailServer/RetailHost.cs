// RetailHost: one headless retail GameClient running the IsServer branches of the shared gameplay code (patched private
// MergedUnity copy, RetailServer/patched, built by PatchServer.cs), with every retail entry point the cast and walk authorities
// call bound ONCE to compiled delegates (System.Linq.Expressions; no MethodInfo.Invoke or member lookup per call).
//
// Use:  RetailHost.InstallResolver(gameRoot)   // FIRST, before any code touches Gameplay types (MergedUnity must load from the patched copy)
//       var host = RetailHost.Create(gameRoot);  // one per process (the IsServer toggle is a process-wide static)
//       var ch = host.AddChampion("Igniter", team, x, y);   // -> RetailChampion: .Cast (RetailCastAuthority), .Walk (RetailWalkAuthority)
// See RetailCastAuthority.cs / RetailWalkAuthority.cs for the per-tick API.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using DataHost.Oracle;
using MathCore;

namespace DataHost.RetailServer
{
    public sealed class RetailHost
    {
        const BindingFlags All = RetailWorld.All;
        public readonly RetailWorld W;
        public readonly object Core;
        public readonly string GameRoot;
        static string patchedDll;

        /// <summary>Serve MergedUnity from the patched private copy (dataserver/RetailServer/patched) and the rest from the install.
        /// Must run before anything loads MergedUnity (call it first in Main; keep Gameplay types out of Main's own body).</summary>
        public static void InstallResolver(string gameRoot, string patchedDir = null)
        {
            if (patchedDll != null) return;
            string here = Path.GetDirectoryName(typeof(RetailHost).Assembly.Location);
            patchedDir = patchedDir ?? Path.GetFullPath(Path.Combine(here, @"..\RetailServer\patched"));
            patchedDll = Path.Combine(patchedDir, "MergedUnity.dll");
            if (!File.Exists(patchedDll)) throw new FileNotFoundException("patched MergedUnity missing (build_retailserver.ps1)", patchedDll);
            string managed = Path.Combine(gameRoot, "Battlerite_Data", "Managed");
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                var n = new AssemblyName(e.Name).Name;
                if (n == "MergedUnity") return Assembly.LoadFrom(patchedDll);
                var f = Path.Combine(managed, n + ".dll"); return File.Exists(f) ? Assembly.LoadFrom(f) : null;
            };
            Assembly.LoadFrom(patchedDll);   // RetailWorld's LoadFrom(<install>\MergedUnity.dll) binds to this identity
        }

        // ---------------- compiled entry points ----------------
        internal Func<object, int, float> GetF; internal Func<object, int, int> GetI; internal Func<object, int, bool> GetB;
        internal Func<object, int, Vector2> GetV; internal Func<object, int, int> GetType_;
        internal Func<object, int, float, bool> SetF; internal Func<object, int, int, bool> SetI; internal Func<object, int, bool, bool> SetB;
        internal Func<object, int, Vector2, bool> SetV;
        internal Func<object, int, int> TGetI; internal Func<object, int, float> TGetF; internal Func<object, int, bool> TGetB;
        internal Func<object, int, int, bool> TSetI;
        internal Func<object, int> TTypeId;
        internal Func<object, object, object, int> WX;               // (self, cm) -> #KY
        internal Action<object, object, int> ZX;                     // (self, cm, slot)
        internal Action<object, object, bool, int> InterruptX;       // #4X(self, cm, flag, counter)
        internal Action<object, float> JYUpdate;                     // (edc, dt)
        internal Func<object, bool, float> CmCooldownLeft, CmChargeLeft;
        internal Func<int> CurrentFrame;
        internal Action<object, object> Ot;                          // (oc box, id)
        internal Func<float, float, float, int, Vector2, int, float, float, float, int, int, int, object> MakeCommand;
        readonly List<Dictionary<int, float>> clocks = new List<Dictionary<int, float>>();
        internal readonly Type CmT, OfT, EdcT, OcT, XdT, KyT;
        readonly MethodInfo mHX, mLX, mNX, mUX, mH0b, mGetList;
        readonly Dictionary<string, int> hashes = new Dictionary<string, int>();
        internal object HostData;
        public float Now { get; private set; }

        public int H(string name) { int h; if (!hashes.TryGetValue(name, out h)) hashes[name] = h = W.Hash(name); return h; }

        public static RetailHost Create(string gameRoot, string mapGuid = "037fef0229571e24f81a9bc09463dd00") { return new RetailHost(gameRoot, mapGuid); }

        RetailHost(string root, string mapGuid)
        {
            GameRoot = root;
            W = new RetailWorld(root);
            if (patchedDll != null && !string.Equals(Path.GetFullPath(W.Unity.Location), Path.GetFullPath(patchedDll), StringComparison.OrdinalIgnoreCase))
                throw new Exception("MergedUnity bound to " + W.Unity.Location + ", not the patched copy (call RetailHost.InstallResolver first)");
            var flag = W.ClientT.GetField("RetailServerIsServer", BindingFlags.Public | BindingFlags.Static);
            if (flag == null) throw new Exception("patched GameClient.RetailServerIsServer not found: MergedUnity is the install copy");
            flag.SetValue(null, true);
            Core = W.Client;
            var U = W.Unity;
            CmT = U.GetType("#f.#cm"); OfT = U.GetType("#vNb.#of"); EdcT = U.GetType("#pcc.#Edc"); OcT = U.GetType("#vNb.#E7b+#oc"); XdT = U.GetType("#vNb.#E7b+#Xd");
            mHX = W.Method("#f.#mY", "#HX"); mLX = W.Method("#f.#mY", "#LX"); mNX = W.Method("#f.#mY", "#NX"); mUX = W.Method("#f.#mY", "#UX");
            var mWX = W.Method("#f.#mY", "#WX"); KyT = mWX.ReturnType;
            mH0b = W.CoreT.GetMethods(All).First(m => m.Name == "#H0b" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == W.IdT && m.GetParameters()[1].ParameterType == typeof(int));
            mGetList = W.CoreT.GetMethods(All).First(m => m.Name == "GetList" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == W.IdT && m.GetParameters()[1].ParameterType == typeof(int));
            Bind(mWX);
            foreach (var f in W.CoreT.GetFields(All).Where(f => f.FieldType == typeof(Dictionary<int, float>)))
            { var d = (Dictionary<int, float>)f.GetValue(Core); if (d != null) clocks.Add(d); }
            W.LoadMap(root, mapGuid);
            // host glue (as the probe): the core's world object #a must name a BaseHostData object (TimeScale for the server movement
            // path, GameMode for #aY); the server sent it to clients, a headless core has none.
            HostData = W.Spawn("LiveHostData");
            foreach (var f in W.CoreT.GetFields(All).Where(f => f.FieldType == W.IdT && !f.IsStatic && f.DeclaringType == W.CoreT && f.Name == "#a")) f.SetValue(Core, HostData);
            SetTime(1f);
        }

        /// <summary>Set the game clock (every TimeSpace) to t seconds. Cooldown/charge end times, LastAbilityFinishedTime and the windup
        /// stretch (#dY) read this clock; drive it from the world snapshot clock (envelope ms / 1000).</summary>
        public void SetTime(float t)
        {
            Now = t;
            foreach (var d in clocks)
            {
                if (d.Count < 4) for (int k = 0; k < 4; k++) d[k] = t;
                var keys = keyCache.TryGetValue(d, out var ks) && ks.Length == d.Count ? ks : (keyCache[d] = d.Keys.ToArray());
                for (int i = 0; i < keys.Length; i++) d[keys[i]] = t;
            }
        }
        readonly Dictionary<Dictionary<int, float>, int[]> keyCache = new Dictionary<Dictionary<int, float>, int[]>();

        // ---------------- champion setup (reflection allowed: once per champion) ----------------
        /// <summary>Spawn a champion + its AbilityStateSystem and build the ability/slot/group tables with the retail server setup functions
        /// #mY.#HX/#LX/#NX/#UX. The champion is made non-local (ControlledBy = a user id that is not the headless client's), so
        /// #JY.Update skips the client-local input/queue step #AY and the local interrupt check #yY.</summary>
        public RetailChampion AddChampion(string typeName, int team, float x, float y, DataHost.Cast.AbilityLibrary lib = null)
        {
            var c = new RetailChampion(this) { TypeName = typeName };
            c.Id = W.SpawnWith(typeName, "Position", W.V2(x, y));
            W.Set(c.Id, "Team", team); W.Set(c.Id, "Position", W.V2(x, y)); W.Set(c.Id, "CastingAbilityIndex", -1);
            try { W.Set(c.Id, "Health", DataFloat(W.TypeId(typeName), "MaxHealth")); } catch { }
            c.Ass = W.SpawnWith("AbilityStateSystem", "Owner", c.Id);
            W.Set(c.Ass, "Owner", c.Id); W.Set(c.Id, "AbilityStateSystem", c.Ass);
            c.Self = W.Handle(c.Ass);
            ClearLocal(c.Id);
            mHX.Invoke(null, new[] { Core, c.Self });
            // ChargedAbility component (Astronomer SolarEnergy, Paladin JusticeCharge): the charged variant is not referenced by Ability1..8, so #HX does
            // not table it (the server RageTicker swapped it in; not shipped). Add it with the retail ability-table constructor #Sk.#Jj.
            if (lib != null) { RetailType ct; foreach (var t in lib.Catalog.Types) if (t.Name == typeName) { ct = t; if (ct.Is("ChargedAbility")) { int cid = ct.TypeId("ChargedAbilityType"); if (cid != 0) { var tid = Activator.CreateInstance(W.TypeIdT); W.TypeIdT.GetField("Id").SetValue(tid, cid); W.Method("#f.#Sk", "#Jj").Invoke(null, new[] { Core, c.Ass, tid }); c.AddedAbilities.Add(cid); } } break; } }
            mLX.Invoke(null, new[] { Core, c.Self, DataTypeId("AbilityStateSystem", "AbilitySlotType") });
            mNX.Invoke(null, new[] { Core, c.Self, DataTypeId("AbilityStateSystem", "AbilityGroup") });
            mUX.Invoke(null, new[] { Core, c.Self });
            c.Edc = MakeEdc(c.Ass);
            c.IsLocal = (bool)EdcT.GetProperty("IsLocalCharacter", All).GetValue(c.Edc, null);
            foreach (var st in ListOf(c.Ass, "Abilities")) { var t = Table(st); c.Tables.Add(t); c.Cms.Add(CmT.GetConstructors(All).First().Invoke(new[] { t, c.Self })); c.TypeIds.Add(TTypeId(t)); }
            foreach (var st in ListOf(c.Ass, "AbilitySlots")) { var t = Table(st); c.SlotIds.Add(TGetI(t, H("SlotId"))); }
            foreach (var st in ListOf(c.Ass, "AbilityGroups")) c.Groups.Add(Table(st));
            c.ChargeSlots = IntList(c.Ass, "ChargeAbilitySlots");
            c.Init(lib);
            return c;
        }

        void ClearLocal(object id)
        {
            // #pcc.#Edc::#Ucc (IsLocalCharacter): ControlledBy == client user id. Give the champion a distinct UserId.
            var uidT = W.Shared.GetType("StunNetwork.UserId") ?? W.Unity.GetType("StunNetwork.UserId");
            if (uidT == null) return;
            object uid = null;
            var ctor = uidT.GetConstructors(All).FirstOrDefault(k => k.GetParameters().Length == 1 && (k.GetParameters()[0].ParameterType == typeof(ulong) || k.GetParameters()[0].ParameterType == typeof(long) || k.GetParameters()[0].ParameterType == typeof(uint) || k.GetParameters()[0].ParameterType == typeof(int)));
            if (ctor != null) uid = ctor.Invoke(new[] { Convert.ChangeType(++userIds, ctor.GetParameters()[0].ParameterType) });
            else
            {
                uid = Activator.CreateInstance(uidT);
                var f = uidT.GetFields(All).FirstOrDefault(x => !x.IsStatic && (x.FieldType == typeof(ulong) || x.FieldType == typeof(long) || x.FieldType == typeof(uint) || x.FieldType == typeof(int)));
                if (f != null) f.SetValue(uid, Convert.ChangeType(++userIds, f.FieldType));
            }
            W.Set(id, "ControlledBy", uid);
        }
        int userIds = 7000;

        object MakeEdc(object id)
        {
            var typeId = W.CoreT.GetMethods(All).First(m => m.Name == "GetTypeId" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == W.IdT).Invoke(Core, new[] { id });
            return EdcT.GetConstructors(All).First(k => k.GetParameters().Length == 5 && k.GetParameters()[1].ParameterType == W.IdT).Invoke(new[] { Core, id, typeId, Activator.CreateInstance(W.IdT), (object)true });
        }
        internal object Table(object stateTableId)
        {
            var ctor = OfT.GetConstructors(All).First(k => k.GetParameters().Length == 2 && k.GetParameters()[1].ParameterType.Name == "StateTableId");
            var want = ctor.GetParameters()[1].ParameterType;
            if (stateTableId.GetType() != want)
                stateTableId = stateTableId.GetType().GetMethods(All).Concat(want.GetMethods(All)).First(m => (m.Name == "op_Implicit" || m.Name == "op_Explicit") && m.ReturnType == want && m.GetParameters()[0].ParameterType == stateTableId.GetType()).Invoke(null, new[] { stateTableId });
            return ctor.Invoke(new[] { Core, stateTableId });
        }
        internal List<object> ListOf(object owner, string listName)
        {
            var l = mH0b.Invoke(Core, new object[] { owner, H(listName) }); var res = new List<object>();
            var en = l.GetType().GetMethod("GetEnumerator").Invoke(l, null);
            var mn = en.GetType().GetMethod("MoveNext"); var cur = en.GetType().GetProperty("Current");
            while ((bool)mn.Invoke(en, null)) res.Add(cur.GetValue(en, null));
            return res;
        }
        List<int> IntList(object owner, string name)
        {
            var l = mGetList.Invoke(Core, new object[] { owner, H(name) }); var res = new List<int>();
            var en = l.GetType().GetMethod("GetEnumerator").Invoke(l, null);
            var mn = en.GetType().GetMethod("MoveNext"); var cur = en.GetType().GetProperty("Current");
            var conv = W.GameValueT.GetMethods(All).First(m => m.Name == "op_Implicit" && m.ReturnType == typeof(int) && m.GetParameters()[0].ParameterType == W.GameValueT);
            while ((bool)mn.Invoke(en, null)) res.Add((int)conv.Invoke(null, new[] { cur.GetValue(en, null) }));
            return res;
        }
        object DataTypeId(string typeName, string constName)
        {
            var gv = mGetDataT.Invoke(Core, new[] { W.TypeId(typeName), (object)H(constName) });
            return W.GameValueT.GetMethods(All).First(m => (m.Name == "op_Implicit" || m.Name == "op_Explicit") && m.ReturnType == W.TypeIdT && m.GetParameters()[0].ParameterType == W.GameValueT).Invoke(null, new[] { gv });
        }
        float DataFloat(object typeId, string constName)
        {
            var gv = mGetDataT.Invoke(Core, new[] { typeId, (object)H(constName) });
            return (float)W.GameValueT.GetMethods(All).First(m => m.Name == "op_Implicit" && m.ReturnType == typeof(float) && m.GetParameters()[0].ParameterType == W.GameValueT).Invoke(null, new[] { gv });
        }
        MethodInfo mGetDataT { get { return W.CoreT.GetMethods(All).First(m => m.Name == "GetData" && !m.IsGenericMethod && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == W.TypeIdT && m.GetParameters()[1].ParameterType == typeof(int)); } }
        readonly Dictionary<int, int> castObjectOf = new Dictionary<int, int>();
        /// <summary>Ability type id -> its CastObject constant (type id), cached.</summary>
        public int CastObjectOf(int abilityTypeId)
        {
            int r; if (castObjectOf.TryGetValue(abilityTypeId, out r)) return r;
            try
            {
                var tid = Activator.CreateInstance(W.TypeIdT); W.TypeIdT.GetField("Id").SetValue(tid, abilityTypeId);
                var gv = mGetDataT.Invoke(Core, new[] { tid, (object)H("CastObject") });
                var t = W.GameValueT.GetMethods(All).First(m => (m.Name == "op_Implicit" || m.Name == "op_Explicit") && m.ReturnType == W.TypeIdT && m.GetParameters()[0].ParameterType == W.GameValueT).Invoke(null, new[] { gv });
                r = (int)W.TypeIdT.GetField("Id").GetValue(t);
            }
            catch { r = 0; }
            castObjectOf[abilityTypeId] = r; return r;
        }

        // ---------------- expression binding (once) ----------------
        void Bind(MethodInfo mWX)
        {
            var core = Expression.Constant(Core, W.CoreT);
            var idT = W.IdT; var tidT = W.TypeIdT; var gvT = W.GameValueT;
            var getG = W.CoreT.GetMethods(All).First(m => m.Name == "GetState" && m.IsGenericMethod && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == typeof(int));
            var setG = W.CoreT.GetMethods(All).First(m => m.Name == "SetState" && m.IsGenericMethod && m.GetParameters().Length == 4 && m.GetParameters()[1].ParameterType == typeof(int));
            Func<Type, Delegate> mkGet = t =>
            {
                var id = Expression.Parameter(typeof(object), "id"); var h = Expression.Parameter(typeof(int), "h");
                Expression call = Expression.Call(core, getG.MakeGenericMethod(t), Expression.Convert(id, idT), h);
                var dt = typeof(Func<,,>).MakeGenericType(typeof(object), typeof(int), t);
                return Expression.Lambda(dt, call, id, h).Compile();
            };
            Func<Type, Delegate> mkSet = t =>
            {
                var id = Expression.Parameter(typeof(object), "id"); var h = Expression.Parameter(typeof(int), "h"); var v = Expression.Parameter(t, "v");
                Expression call = Expression.Call(core, setG.MakeGenericMethod(t), Expression.Convert(id, idT), h, v, Expression.Constant(false));
                var dt = typeof(Func<,,,>).MakeGenericType(typeof(object), typeof(int), t, typeof(bool));
                return Expression.Lambda(dt, call, id, h, v).Compile();
            };
            GetF = (Func<object, int, float>)mkGet(typeof(float)); GetI = (Func<object, int, int>)mkGet(typeof(int)); GetB = (Func<object, int, bool>)mkGet(typeof(bool));
            GetV = (Func<object, int, Vector2>)mkGet(typeof(Vector2));
            SetF = (Func<object, int, float, bool>)mkSet(typeof(float)); SetI = (Func<object, int, int, bool>)mkSet(typeof(int)); SetB = (Func<object, int, bool, bool>)mkSet(typeof(bool));
            SetV = (Func<object, int, Vector2, bool>)mkSet(typeof(Vector2));
            {
                var id = Expression.Parameter(typeof(object), "id"); var h = Expression.Parameter(typeof(int), "h");
                var call = Expression.Call(core, getG.MakeGenericMethod(tidT), Expression.Convert(id, idT), h);
                GetType_ = Expression.Lambda<Func<object, int, int>>(Expression.Field(call, tidT.GetField("Id")), id, h).Compile();
            }
            // state tables (#vNb.#of, a struct): Get(int) -> GameValue -> op_Implicit
            var ofGet = OfT.GetMethods(All).First(m => m.Name == "Get" && !m.IsGenericMethod && m.ReturnType == gvT && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int));
            var ofSetG = OfT.GetMethods(All).First(m => m.Name == "Set" && m.IsGenericMethod && m.GetParameters().Length == 3 && m.GetParameters()[0].ParameterType == typeof(int));
            Func<Type, Delegate> mkTGet = t =>
            {
                var tb = Expression.Parameter(typeof(object), "t"); var h = Expression.Parameter(typeof(int), "h");
                var v = Expression.Variable(OfT, "v");
                var conv = gvT.GetMethods(All).First(m => (m.Name == "op_Implicit" || m.Name == "op_Explicit") && m.ReturnType == t && m.GetParameters()[0].ParameterType == gvT);
                var body = Expression.Block(new[] { v }, Expression.Assign(v, Expression.Convert(tb, OfT)), Expression.Call(conv, Expression.Call(v, ofGet, h)));
                return Expression.Lambda(typeof(Func<,,>).MakeGenericType(typeof(object), typeof(int), t), body, tb, h).Compile();
            };
            TGetI = (Func<object, int, int>)mkTGet(typeof(int)); TGetF = (Func<object, int, float>)mkTGet(typeof(float)); TGetB = (Func<object, int, bool>)mkTGet(typeof(bool));
            {
                var tb = Expression.Parameter(typeof(object), "t"); var h = Expression.Parameter(typeof(int), "h"); var x = Expression.Parameter(typeof(int), "x");
                var v = Expression.Variable(OfT, "v");
                var body = Expression.Block(new[] { v }, Expression.Assign(v, Expression.Convert(tb, OfT)), Expression.Call(v, ofSetG.MakeGenericMethod(typeof(int)), h, x, Expression.Constant(false)));
                TSetI = Expression.Lambda<Func<object, int, int, bool>>(body, tb, h, x).Compile();
                var tidProp = OfT.GetProperty("TypeId", All);
                var tb2 = Expression.Parameter(typeof(object), "t"); var v2 = Expression.Variable(OfT, "v");
                TTypeId = Expression.Lambda<Func<object, int>>(Expression.Block(new[] { v2 }, Expression.Assign(v2, Expression.Convert(tb2, OfT)), Expression.Field(Expression.Property(v2, tidProp), tidT.GetField("Id"))), tb2).Compile();
            }
            // ability state machine
            {
                var self = Expression.Parameter(typeof(object), "self"); var cm = Expression.Parameter(typeof(object), "cm"); var unused = Expression.Parameter(typeof(object), "u");
                var ps = mWX.GetParameters(); var ly = Expression.Variable(ps[3].ParameterType.GetElementType(), "ly");
                var call = Expression.Call(mWX, Expression.Convert(core, ps[0].ParameterType), Expression.Convert(self, ps[1].ParameterType), Expression.Convert(cm, ps[2].ParameterType), ly);
                WX = Expression.Lambda<Func<object, object, object, int>>(Expression.Block(new[] { ly }, Expression.Convert(call, typeof(int))), unused, self, cm).Compile();
                var mZX = W.Method("#f.#mY", "#ZX"); var zp = mZX.GetParameters(); var slot = Expression.Parameter(typeof(int), "slot");
                ZX = Expression.Lambda<Action<object, object, int>>(Expression.Call(mZX, Expression.Convert(core, zp[0].ParameterType), Expression.Convert(self, zp[1].ParameterType), Expression.Convert(cm, zp[2].ParameterType), slot, Expression.Default(idT)), self, cm, slot).Compile();
                var m4X = W.Method("#f.#mY", "#4X"); var ip = m4X.GetParameters(); var fl = Expression.Parameter(typeof(bool), "f"); var cnt = Expression.Parameter(typeof(int), "c");
                InterruptX = Expression.Lambda<Action<object, object, bool, int>>(Expression.Call(m4X, Expression.Convert(core, ip[0].ParameterType), Expression.Convert(self, ip[1].ParameterType), Expression.Convert(cm, ip[2].ParameterType), fl, cnt), self, cm, fl, cnt).Compile();
            }
            {
                var mU = W.Method("#f.#JY", "Update"); var up = mU.GetParameters();
                var edc = Expression.Parameter(typeof(object), "edc"); var dt = Expression.Parameter(typeof(float), "dt"); var e = Expression.Variable(EdcT, "e");
                JYUpdate = Expression.Lambda<Action<object, float>>(Expression.Block(new[] { e }, Expression.Assign(e, Expression.Convert(edc, EdcT)), Expression.Call(mU, Expression.Convert(core, up[0].ParameterType), e, dt)), edc, dt).Compile();
            }
            {
                var cm = Expression.Parameter(typeof(object), "cm"); var b = Expression.Parameter(typeof(bool), "b"); var v = Expression.Variable(CmT, "v");
                var tf = CmT.GetMethods(All).First(x => x.Name == "#tf" && x.GetParameters().Length == 1); var qf = CmT.GetMethods(All).First(x => x.Name == "#qf" && x.GetParameters().Length == 1);
                CmCooldownLeft = Expression.Lambda<Func<object, bool, float>>(Expression.Block(new[] { v }, Expression.Assign(v, Expression.Convert(cm, CmT)), Expression.Call(v, tf, b)), cm, b).Compile();
                var v2 = Expression.Variable(CmT, "v");
                CmChargeLeft = Expression.Lambda<Func<object, bool, float>>(Expression.Block(new[] { v2 }, Expression.Assign(v2, Expression.Convert(cm, CmT)), Expression.Call(v2, qf, b)), cm, b).Compile();
            }
            CurrentFrame = Expression.Lambda<Func<int>>(Expression.Property(core, W.CoreT.GetProperty("CurrentFrame", All))).Compile();
            // movement command (#vNb.#E7b::#Ot(core, ref #oc, id, w7b=true): the server path)
            {
                var mOt = W.Method("#vNb.#E7b", "#Ot", m => m.GetParameters()[1].ParameterType.IsByRef); var op = mOt.GetParameters();
                var oc = Expression.Parameter(typeof(object), "oc"); var id = Expression.Parameter(typeof(object), "id"); var o = Expression.Variable(OcT, "o");
                Ot = Expression.Lambda<Action<object, object>>(Expression.Block(new[] { o }, Expression.Assign(o, Expression.Convert(oc, OcT)), Expression.Call(mOt, Expression.Convert(core, op[0].ParameterType), o, Expression.Convert(id, idT), Expression.Constant(true))), oc, id).Compile();
                // #oc { float StartTime #a, float Duration #b, int frame #a, int #b(-1), float Acceleration #c, #Xd sample }
                // #Xd { Vector2 input, InputFlags, float MovementSpeed, float fraction, bool, bool, float TimeScale, int WantsToCastIndex, Slot, Counter, ... }
                var pT = Expression.Parameter(typeof(float), "t"); var pDt = Expression.Parameter(typeof(float), "dt"); var pAcc = Expression.Parameter(typeof(float), "acc");
                var pFrame = Expression.Parameter(typeof(int), "frame"); var pIn = Expression.Parameter(typeof(Vector2), "input"); var pFlags = Expression.Parameter(typeof(int), "flags");
                var pSpeed = Expression.Parameter(typeof(float), "speed"); var pFrac = Expression.Parameter(typeof(float), "frac"); var pTs = Expression.Parameter(typeof(float), "ts");
                var pIdx = Expression.Parameter(typeof(int), "idx"); var pSlot = Expression.Parameter(typeof(int), "slot"); var pCnt = Expression.Parameter(typeof(int), "cnt");
                var of = RetailWorld.Fields(OcT, typeof(float)); var oi = RetailWorld.Fields(OcT, typeof(int));
                var xf = RetailWorld.Fields(XdT, typeof(float)); var xi = RetailWorld.Fields(XdT, typeof(int));
                var xv = RetailWorld.Fields(XdT, typeof(Vector2))[0]; var xfl = XdT.GetFields(All).First(f => !f.IsStatic && f.FieldType.Name == "InputFlags");
                var xd = Expression.MemberInit(Expression.New(XdT), Expression.Bind(xv, pIn), Expression.Bind(xfl, Expression.Convert(pFlags, xfl.FieldType)),
                    Expression.Bind(xf[0], pSpeed), Expression.Bind(xf[1], pFrac), Expression.Bind(xf[2], pTs), Expression.Bind(xi[0], pIdx), Expression.Bind(xi[1], pSlot), Expression.Bind(xi[2], pCnt));
                var ocInit = Expression.MemberInit(Expression.New(OcT), Expression.Bind(of[0], pT), Expression.Bind(of[1], pDt), Expression.Bind(of[2], pAcc),
                    Expression.Bind(oi[0], pFrame), Expression.Bind(oi[1], Expression.Constant(-1)), Expression.Bind(OcT.GetFields(All).First(f => f.FieldType == XdT), xd));
                MakeCommand = Expression.Lambda<Func<float, float, float, int, Vector2, int, float, float, float, int, int, int, object>>(Expression.Convert(ocInit, typeof(object)),
                    pT, pDt, pAcc, pFrame, pIn, pFlags, pSpeed, pFrac, pTs, pIdx, pSlot, pCnt).Compile();
            }
        }

        // ---------------- object lifetime (the headless core has a small local id pool) ----------------
        List<FieldInfo> idCollections;
        /// <summary>Every GameObjectId the core/client tracks (update lists, id sets). Reflection; call between matches/owners, not per tick.</summary>
        public List<object> LiveObjects()
        {
            if (idCollections == null)
                idCollections = W.CoreT.GetFields(All).Concat(W.ClientT.GetFields(All)).Where(f => !f.IsStatic && (f.DeclaringType == W.CoreT || f.DeclaringType == W.ClientT)
                    && f.FieldType.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>) && i.GetGenericArguments()[0] == W.IdT)).ToList();
            var seen = new HashSet<string>(); var res = new List<object>();
            foreach (var f in idCollections)
            {
                var en = f.GetValue(Core) as System.Collections.IEnumerable; if (en == null) continue;
                try { foreach (var x in en) if (seen.Add(x.ToString())) res.Add(x); } catch { }
            }
            return res;
        }
        MethodInfo mFree, mUnlist, mTypeOf;
        /// <summary>Free every object not in keep: remove it from the type/tag lists (#vNb.#b::#E1b) and return its state table and id
        /// (GameClient.#7Tb, the local-object release). Returns the number freed.</summary>
        public int FreeAllExcept(HashSet<string> keep)
        {
            if (mFree == null)
            {
                mFree = W.ClientT.GetMethods(All).First(m => m.Name == "#7Tb" && m.GetParameters().Length == 1);
                mUnlist = W.CoreT.GetMethods(All).First(m => m.Name == "#E1b" && m.GetParameters().Length == 3);
                mTypeOf = W.CoreT.GetMethods(All).First(m => m.Name == "GetTypeId" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == W.IdT);
            }
            int n = 0;
            foreach (var id in LiveObjects())
            {
                if (keep.Contains(id.ToString())) continue;
                try { var t = mTypeOf.Invoke(Core, new[] { id }); mUnlist.Invoke(Core, new[] { id, t, (object)false }); mFree.Invoke(Core, new[] { id }); n++; } catch { }
            }
            return n;
        }
        public HashSet<string> Snapshot() { return new HashSet<string>(LiveObjects().Select(x => x.ToString())); }

        /// <summary>Retail StunShared.Log errors (newest last), for diagnostics.</summary>
        public IEnumerable<string> RecentErrors(int n = 10) { return W.RecentErrors(n); }
        FieldInfo errCount;
        /// <summary>StunShared.Log.TotalErrorAmount: every retail error captures Environment.StackTrace (costly); watch it per tick.</summary>
        public int ErrorCount { get { if (errCount == null) errCount = W.Shared.GetType("StunShared.Log").GetField("TotalErrorAmount", All); return (int)errCount.GetValue(null); } }
    }

    /// <summary>One champion in the retail core: Character entity + AbilityStateSystem, with its cast and walk authorities.</summary>
    public sealed class RetailChampion
    {
        public readonly RetailHost Host;
        public string TypeName; public object Id, Ass, Self, Edc; public bool IsLocal;
        internal readonly List<object> Tables = new List<object>(), Cms = new List<object>(), Groups = new List<object>();
        internal readonly List<int> TypeIds = new List<int>(), SlotIds = new List<int>();
        internal List<int> ChargeSlots = new List<int>();
        /// <summary>Abilities the host added beyond #HX (charged variants).</summary>
        public readonly List<int> AddedAbilities = new List<int>();
        public RetailCastAuthority Cast { get; private set; }
        public RetailWalkAuthority Walk { get; private set; }
        internal RetailChampion(RetailHost h) { Host = h; }
        internal void Init(DataHost.Cast.AbilityLibrary lib) { Cast = new RetailCastAuthority(this, lib); Walk = new RetailWalkAuthority(this); }
        /// <summary>Retail ability tables (index = WantsToCastIndex) and their ability type ids.</summary>
        public IReadOnlyList<int> AbilityTypeIds { get { return TypeIds; } }
        /// <summary>Retail slot table -> ability index (SlotId; -1 empty). Slot k (0-based) = Ability(k+1) for k &lt; 8.</summary>
        public IReadOnlyList<int> SlotAbilityIndex { get { return SlotIds; } }
    }
}
