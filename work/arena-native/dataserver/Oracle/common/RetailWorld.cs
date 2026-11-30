// RetailWorld: a headless retail Gameplay.GameClient (shared game core #vNb.#b + client) that oracle probes use to run real
// retail gameplay functions on real state tables outside Unity. Objects are created as local game objects
// (#vNb.#b::#x1b(network:false, ...)), which the client allows without a server; their states come from Gameplay.go.bin.
// Obfuscated members are reached by reflection and cached.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace DataHost.Oracle
{
    /// <summary>MergedUnity.GetTypes() throws under .NET Framework (3 Mono-only explicit-layout structs); the retail script registry
    /// (#hic.#gic) only needs the loadable types, so it gets this wrapper.</summary>
    public sealed class LoadableTypesAssembly : Assembly
    {
        readonly Assembly inner; Type[] types;
        public LoadableTypesAssembly(Assembly a) { inner = a; }
        public override Type[] GetTypes()
        {
            if (types == null) { try { types = inner.GetTypes(); } catch (ReflectionTypeLoadException e) { types = e.Types.Where(t => t != null).ToArray(); } }
            return types;
        }
        public override Type GetType(string name) { return inner.GetType(name); }
        public override Type GetType(string name, bool throwOnError) { return inner.GetType(name, throwOnError); }
        public override Type GetType(string name, bool throwOnError, bool ignoreCase) { return inner.GetType(name, throwOnError, ignoreCase); }
        public override string FullName { get { return inner.FullName; } }
        public override AssemblyName GetName() { return inner.GetName(); }
        public override string Location { get { return inner.Location; } }
    }

    public sealed class RetailWorld
    {
        public const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        public static readonly TextWriter Out = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        public readonly Assembly Unity, Shared;
        public readonly object Inner, Client;
        public readonly Type CoreT, ClientT, IdT, TypeIdT, GameValueT, Vec2T;
        readonly MethodInfo create, tryTypeId, getStateGv, setStateGeneric, hash;
        readonly Dictionary<Type, MethodInfo> setters = new Dictionary<Type, MethodInfo>(), getters = new Dictionary<Type, MethodInfo>();

        public static void InstallResolver(string root)
        {
            string managed = Path.Combine(root, "Battlerite_Data", "Managed");
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) => { var f = Path.Combine(managed, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(f) ? Assembly.LoadFrom(f) : null; };
        }

        public RetailWorld(string root)
        {
            string managed = Path.Combine(root, "Battlerite_Data", "Managed");
            Unity = Assembly.LoadFrom(Path.Combine(managed, "MergedUnity.dll"));
            Shared = Assembly.LoadFrom(Path.Combine(managed, "MergedShared.dll"));
            hash = Shared.GetType("StunShared.MurMurHash3").GetMethod("Hash", new[] { typeof(string) });
            Unity.GetType("Gameplay.GameValue").GetMethod("InitializeConverters", All).Invoke(null, null);
            string dataDir = Path.Combine(root, "Battlerite");
            var dataio = Unity.GetType("Gameplay.DataIO.DataIO");
            var gp = dataio.GetMethod("Load", All).Invoke(null, new object[] { dataDir, 410, (ushort)0, 0, null, false, true });
            var ns = dataio.GetMethods(All).First(x => x.Name == "#4ic" && x.GetParameters()[0].ParameterType == typeof(string)).Invoke(null, new object[] { Path.Combine(dataDir, "NetworkStructure.bin") });
            var innerT = Unity.GetType("Gameplay.GameDataInner");
            Inner = Activator.CreateInstance(innerT, true);
            innerT.GetMethods(All).First(m => m.Name == "SetData" && m.GetParameters()[0].ParameterType == gp.GetType()).Invoke(Inner, new object[] { gp, ns, false, new LoadableTypesAssembly(Unity), null });
            ClientT = Unity.GetType("Gameplay.GameClient");
            var ctor = ClientT.GetConstructors(All).First();
            Client = ctor.Invoke(ctor.GetParameters().Select(p => p.ParameterType == innerT ? Inner : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray());
            CoreT = Unity.GetType("#vNb.#b");
            IdT = Unity.GetType("Gameplay.GameObjects.GameObjectId");
            TypeIdT = Unity.GetType("Gameplay.GameObjects.GameObjectTypeId");
            GameValueT = Unity.GetType("Gameplay.GameValue");
            Vec2T = Shared.GetType("MathCore.Vector2");
            tryTypeId = innerT.GetMethods(All).First(m => m.Name == "TryGetTypeId" && m.GetParameters()[0].ParameterType == typeof(string));
            create = CoreT.GetMethods(All).First(m => m.Name == "#x1b" && m.GetParameters().Length == 4 && m.GetParameters()[0].ParameterType == typeof(bool) && m.GetParameters()[2].ParameterType == typeof(int));
            getStateGv = CoreT.GetMethods(All).First(m => m.Name == "GetState" && !m.IsGenericMethod && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == typeof(int));
            setStateGeneric = CoreT.GetMethods(All).First(m => m.Name == "SetState" && m.IsGenericMethod && m.GetParameters().Length == 4 && m.GetParameters()[1].ParameterType == typeof(int));
        }

        public int Hash(string name) { return (int)hash.Invoke(null, new object[] { name }); }
        public object TypeId(string name) { var a = new object[] { name, null }; if (!(bool)tryTypeId.Invoke(Inner, a)) throw new Exception("no type " + name); return a[1]; }

        /// <summary>Create and spawn a local game object of the named type; returns its GameObjectId (boxed).</summary>
        public bool SpawnFlag = true;
        public object Spawn(string typeName, Action<object> beforeSpawn = null)
        {
            var builder = create.Invoke(Client, new object[] { false, TypeId(typeName), 0, Activator.CreateInstance(IdT) });
            var bt = builder.GetType();
            var id = bt.GetProperty("Id", All).GetValue(builder, null);
            if (beforeSpawn != null) beforeSpawn(builder);
            var ok = (bool)bt.GetMethods(All).First(m => m.Name == "Spawn").Invoke(builder, new object[] { SpawnFlag });
            if (!ok) throw new Exception("Spawn returned false for " + typeName + ": " + string.Join(" || ", RecentErrors(3)));
            return id;
        }

        /// <summary>Spawn with create data (e.g. Owner, Target) set on the builder: pairs of name, value.</summary>
        public object SpawnWith(string typeName, params object[] nameValue)
        {
            return Spawn(typeName, b =>
            {
                for (int i = 0; i + 1 < nameValue.Length; i += 2)
                {
                    var v = nameValue[i + 1];
                    var set = b.GetType().GetMethods(All).First(m => m.Name == "Set" && m.IsGenericMethod && m.GetParameters()[0].ParameterType == typeof(int)).MakeGenericMethod(v.GetType());
                    set.Invoke(b, new object[] { Hash((string)nameValue[i]), v });
                }
            });
        }
        public object Get(object id, string state) { return getStateGv.Invoke(Client, new object[] { id, Hash(state) }); }
        public T Get<T>(object id, string state)
        {
            MethodInfo g;
            if (!getters.TryGetValue(typeof(T), out g))
                getters[typeof(T)] = g = CoreT.GetMethods(All).First(m => m.Name == "GetState" && m.IsGenericMethod && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == typeof(int)).MakeGenericMethod(typeof(T));
            return (T)g.Invoke(Client, new object[] { id, Hash(state) });
        }
        /// <summary>Typed state read for a runtime type (e.g. MathCore.Vector2).</summary>
        public object GetAs(object id, string state, Type t)
        {
            MethodInfo g;
            if (!getters.TryGetValue(t, out g))
                getters[t] = g = CoreT.GetMethods(All).First(m => m.Name == "GetState" && m.IsGenericMethod && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType == typeof(int)).MakeGenericMethod(t);
            return g.Invoke(Client, new object[] { id, Hash(state) });
        }
        public object GetV(object id, string state) { return GetAs(id, state, Vec2T); }
        public bool Set(object id, string state, object value)
        {
            MethodInfo s;
            if (!setters.TryGetValue(value.GetType(), out s)) setters[value.GetType()] = s = setStateGeneric.MakeGenericMethod(value.GetType());
            return (bool)s.Invoke(Client, new object[] { id, Hash(state), value, false });
        }
        public object V2(float x, float y) { return Activator.CreateInstance(Vec2T, x, y); }
        public static float X(object v) { return (float)v.GetType().GetField("X").GetValue(v); }
        public static float Y(object v) { return (float)v.GetType().GetField("Y").GetValue(v); }

        /// <summary>Fields of a (possibly obfuscated) struct with the given field type, in metadata (declaration) order.</summary>
        public static FieldInfo[] Fields(Type t, Type fieldType)
        {
            return t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Where(f => f.FieldType == fieldType).OrderBy(f => f.MetadataToken).ToArray();
        }
        /// <summary>Set every tracked TimeSpace of the game clock (#vNb.#b::#O0b reads a Dictionary&lt;int,float&gt;) to t seconds.</summary>
        public void SetTime(float t)
        {
            foreach (var f in CoreT.GetFields(All).Where(f => f.FieldType == typeof(Dictionary<int, float>)))
            {
                var d = (Dictionary<int, float>)f.GetValue(Client);
                if (d == null) continue;
                foreach (var k in d.Keys.ToList()) d[k] = t;
                for (int k = 0; k < 4; k++) d[k] = t;
            }
        }
        public float Now() { return (float)CoreT.GetMethods(All).First(m => m.Name == "#O0b" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsEnum).Invoke(Client, new object[] { Enum.ToObject(CoreT.GetMethods(All).First(m => m.Name == "#O0b" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsEnum).GetParameters()[0].ParameterType, 0) }); }
        /// <summary>Give the core's StaticCollisionSolver&lt;GameObjectId&gt; a map (Battlerite/Maps/&lt;guid&gt;.clg; default Mount Araz arena
        /// 037fef0229571e24f81a9bc09463dd00 from ProbeCollision).</summary>
        public void LoadMap(string root, string guid = "037fef0229571e24f81a9bc09463dd00")
        {
            var clg = Path.Combine(root, "Battlerite", "Maps", guid + ".clg");
            var solverInt = Shared.GetTypes().First(t => t.Name == "StaticCollisionSolver`1").MakeGenericType(typeof(int));
            var geo = solverInt.GetMethod("LoadLevelGeometry", new[] { typeof(string), typeof(bool) }).Invoke(null, new object[] { clg, false });
            foreach (var f in CoreT.GetFields(All).Where(f => f.FieldType.Name == "StaticCollisionSolver`1"))
            {
                var s = f.GetValue(Client);
                if (s == null) continue;
                s.GetType().GetMethod("SetLevelGeometry").Invoke(s, new[] { geo });
            }
        }
        /// <summary>#pcc.#Tcc handle (the script 'self') for a spawned object.</summary>
        public object Handle(object id)
        {
            var tcc = Unity.GetType("#pcc.#Tcc");
            var ctor = tcc.GetConstructors(All).First(c => c.GetParameters().Length == 5);
            var typeId = CoreT.GetMethods(All).First(m => m.Name == "GetTypeId" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == IdT).Invoke(Client, new[] { id });
            return ctor.Invoke(new object[] { Client, id, typeId, Activator.CreateInstance(IdT), false });
        }

        public MethodInfo Method(string type, string name, Func<MethodInfo, bool> pick = null)
        {
            var t = Unity.GetType(type) ?? Shared.GetType(type);
            if (t == null) throw new Exception("no type " + type);
            var ms = t.GetMethods(All).Where(m => m.Name == name && (pick == null || pick(m))).ToList();
            if (ms.Count != 1) throw new Exception(type + "::" + name + " matches " + ms.Count);
            return ms[0];
        }
        /// <summary>Retail StunShared.Log errors recorded so far (newest last).</summary>
        public IEnumerable<string> RecentErrors(int n = 10)
        {
            var log = Shared.GetType("StunShared.Log");
            var e = (System.Collections.IEnumerable)log.GetMethod("GetRecentErrors").Invoke(null, new object[] { n });
            foreach (var x in e) yield return string.Join(" / ", x.GetType().GetFields(All).Where(f => f.FieldType == typeof(string)).Select(f => (string)f.GetValue(x)).Where(v => v != null).Select(v => v.Split((char)10)[0]));
        }
        public static string Unwrap(Exception e) { while (e.InnerException != null) e = e.InnerException; return e.GetType().Name + ": " + e.Message + " @ " + string.Join(" | ", (e.StackTrace ?? "").Split('\n').Take(4)); }
    }
}
