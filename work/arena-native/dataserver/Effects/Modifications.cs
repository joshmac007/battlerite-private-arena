// Modification system: the retail state fold (#vNb.#AZb, see specs/effects-and-buffs.md section 1.1).
//
//   value = base; for m in mods (ascending Priority, FIFO among equal priorities): value = Combine(value, m.Stack, m.Value, base)
//   Additive: v+=x | Multiplicative: v*=x (Int*Float = ceil, as Int) | MultiplicativeBaseAdd: v+=base*x (Float only)
//   Set: v=x | SetMax: v=max(v,x) | SetMin: v=min(v,x)        Flags: only Set/SetMax/SetMin act, the rest are no-ops.
//
// Two folds share one list:
//   * Retail fold (fidelity by construction): calls the client's own #AZb.#kYb(ref GameValue, StackType, GameValue, GameValue)
//     through a compiled DynamicMethod on an uninitialised #AZb (the combine path touches no instance state).
//   * Managed fold: pure C# (float32 for Float states, like GameValue), used when the retail assembly is not loadable.
// Plus a double fold (ComputeDouble) for synced float states: the v410 replays match MovementSpeed exactly (1512/1512) only when
// the fold is evaluated in double and truncated to the field precision; float32 gives 1349/1512.
//
// Host-agnostic: a StatBlock is a bag of named ModifiedStates. A host entity exposes one (IEffectTarget.Stats).
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;

namespace DataHost.Effects
{
    /// <summary>Same ordinal values as Gameplay.StackType (switch targets 0..5 in #kYb).</summary>
    public enum ModStack { Additive=0, Multiplicative=1, MultiplicativeBaseAdd=2, Set=3, SetMax=4, SetMin=5 }

    public enum ModKind { Float, Int, Bool, Flags }

    /// <summary>A state value: Float (stored as double but folded as float32 by the retail/managed folds), Int, Bool or a Flags bit set.</summary>
    public struct ModValue : IEquatable<ModValue>
    {
        public ModKind Kind; public double F; public long I;
        public static ModValue Float(double v){return new ModValue{Kind=ModKind.Float,F=v};}
        public static ModValue Int(int v){return new ModValue{Kind=ModKind.Int,I=v,F=v};}
        public static ModValue Bool(bool v){return new ModValue{Kind=ModKind.Bool,I=v?1:0,F=v?1:0};}
        public static ModValue Flags(long bits){return new ModValue{Kind=ModKind.Flags,I=bits,F=bits};}
        public bool AsBool{get{return Kind==ModKind.Float?F!=0:I!=0;}}
        public double AsDouble{get{return Kind==ModKind.Float?F:I;}}
        public float AsFloat{get{return (float)AsDouble;}}
        public int AsInt{get{return Kind==ModKind.Float?(int)F:(int)I;}}
        public bool Equals(ModValue o){return Kind==o.Kind&&(Kind==ModKind.Float?F==o.F:I==o.I);}
        public override bool Equals(object o){return o is ModValue&&Equals((ModValue)o);}
        public override int GetHashCode(){return Kind==ModKind.Float?F.GetHashCode():I.GetHashCode();}
        public override string ToString(){switch(Kind){case ModKind.Float:return F.ToString("R",System.Globalization.CultureInfo.InvariantCulture);case ModKind.Bool:return I!=0?"true":"false";case ModKind.Flags:return "0x"+I.ToString("X");default:return I.ToString();}}
    }

    public sealed class Modification
    {
        public long Id;                 // unique, increasing (application order)
        public ModStack Stack;
        public ModValue Value;
        public int Priority;            // retail: Int32 argument of Apply; all 475 client call sites pass 0
        public object Source;           // owner (buff instance, ability ...) for AutoRemove
        public string State;            // state name
        internal ModifiedState Owner;
        public bool Live{get{return Owner!=null;}}
        public override string ToString(){return State+" "+Stack+" "+Value+" p"+Priority+" #"+Id;}
    }

    /// <summary>Combine(cur, stack, v, base) implementations.</summary>
    public static class ModFold
    {
        // ---------------- retail bridge ----------------
        delegate bool CombineFn(object inst,ref Gameplay.GameValue cur,Gameplay.StackType st,Gameplay.GameValue v,Gameplay.GameValue b);
        static CombineFn retail; static object inst; static bool tried; static string retailError;
        /// <summary>True when the client's #AZb.#kYb is bound (call DataHost.RetailBoot.Install() / an AssemblyResolve handler first).</summary>
        public static bool RetailAvailable{get{EnsureRetail();return retail!=null;}}
        public static string RetailError{get{EnsureRetail();return retailError;}}
        /// <summary>Use the retail combiner when available (default true). False forces the managed fold.</summary>
        public static bool PreferRetail=true;

        static readonly object gate=new object();
        static void EnsureRetail(){if(!tried)lock(gate){if(!tried){try{BindRetail();}catch(Exception e){retail=null;retailError=e.GetType().Name+": "+e.Message;}tried=true;}}}
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static void BindRetail()
        {
            Gameplay.GameValue.InitializeConverters();
            var t=typeof(Gameplay.GameValue).Assembly.GetType("#vNb.#AZb",true);
            var m=t.GetMethod("#kYb",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public,null,
                new[]{typeof(Gameplay.GameValue).MakeByRefType(),typeof(Gameplay.StackType),typeof(Gameplay.GameValue),typeof(Gameplay.GameValue)},null);
            if(m==null)throw new MissingMethodException("#vNb.#AZb.#kYb");
            var dm=new DynamicMethod("RetailCombine",typeof(bool),new[]{typeof(object),typeof(Gameplay.GameValue).MakeByRefType(),typeof(Gameplay.StackType),typeof(Gameplay.GameValue),typeof(Gameplay.GameValue)},t,true);
            var il=dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Castclass,t);
            il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Ldarg_2);il.Emit(OpCodes.Ldarg_3);il.Emit(OpCodes.Ldarg_S,(byte)4);
            il.Emit(OpCodes.Callvirt,m);il.Emit(OpCodes.Ret);
            retail=(CombineFn)dm.CreateDelegate(typeof(CombineFn));
            inst=FormatterServices.GetUninitializedObject(t);
            // smoke test
            var cur=Gameplay.GameValue.Create<float>(2f);
            if(!retail(inst,ref cur,Gameplay.StackType.Multiplicative,Gameplay.GameValue.Create<float>(0.5f),Gameplay.GameValue.Create<float>(2f))||(float)cur!=1f)
                throw new Exception("retail combiner smoke test failed");
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static Gameplay.GameValue ToGv(ModValue v)
        {
            switch(v.Kind){
                case ModKind.Float:return Gameplay.GameValue.Create<float>((float)v.F);
                case ModKind.Int:return Gameplay.GameValue.Create<int>((int)v.I);
                case ModKind.Bool:return Gameplay.GameValue.Create<bool>(v.I!=0);
                default:throw new NotSupportedException("flags via retail");
            }
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static ModValue FromGv(Gameplay.GameValue g,ModKind k)
        {
            switch(g.Type){
                case Gameplay.GameValueType.Float:{float f=g;return k==ModKind.Float?ModValue.Float(f):ModValue.Float(f);}
                case Gameplay.GameValueType.Int:{int i=g;return ModValue.Int(i);}
                case Gameplay.GameValueType.Bool:{bool b=g;return ModValue.Bool(b);}
                default:throw new NotSupportedException("GameValueType "+g.Type);
            }
        }
        /// <summary>Retail combine. Returns false when the client refuses (it logs and the node is skipped).</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static bool CombineRetail(ref ModValue cur,ModStack st,ModValue v,ModValue b)
        {
            EnsureRetail();if(retail==null)throw new InvalidOperationException("retail combiner unavailable: "+retailError);
            var g=ToGv(cur);
            if(!retail(inst,ref g,(Gameplay.StackType)(int)st,ToGv(v),ToGv(b)))return false;
            cur=FromGv(g,cur.Kind);return true;
        }

        // ---------------- managed fold (spec table; float32 like GameValue) ----------------
        public static bool CombineManaged(ref ModValue cur,ModStack st,ModValue v,ModValue b)
        {
            if(cur.Kind==ModKind.Flags){
                switch(st){
                    case ModStack.Set:cur=ModValue.Flags(v.I);return true;
                    case ModStack.SetMax:cur=ModValue.Flags(Math.Max(cur.I,v.I));return true;   // FlagsContainer.SetMax (unverified semantics)
                    case ModStack.SetMin:cur=ModValue.Flags(Math.Min(cur.I,v.I));return true;
                    default:return true;                                                       // silently ignored, returns true
                }
            }
            switch(cur.Kind){
                case ModKind.Float:{
                    float c=(float)cur.F,x=v.AsFloat,bb=b.AsFloat;
                    switch(st){
                        case ModStack.Additive:c=c+x;break;
                        case ModStack.Multiplicative:c=c*x;break;
                        case ModStack.MultiplicativeBaseAdd:c=c+bb*x;break;
                        case ModStack.Set:c=x;break;
                        case ModStack.SetMax:c=Math.Max(c,x);break;
                        default:c=Math.Min(c,x);break;
                    }
                    cur=ModValue.Float(c);return true;}
                case ModKind.Int:{
                    long c=cur.I;
                    if(v.Kind==ModKind.Float&&st!=ModStack.Multiplicative)return false;   // retail: Int state with a Float value only combines by Multiply (ceil)
                    switch(st){
                        case ModStack.Additive:if(v.Kind==ModKind.Float)return false;c=c+v.I;break;   // retail TryAdd refuses Int+Float
                        case ModStack.Multiplicative:c=v.Kind==ModKind.Float?(long)Math.Ceiling((float)c*v.AsFloat):c*v.I;break;
                        case ModStack.MultiplicativeBaseAdd:return false;
                        case ModStack.Set:c=v.AsInt;break;
                        case ModStack.SetMax:c=Math.Max(c,v.AsInt);break;
                        default:c=Math.Min(c,v.AsInt);break;
                    }
                    cur=ModValue.Int((int)c);return true;}
                default:{ // Bool
                    switch(st){
                        case ModStack.Set:cur=ModValue.Bool(v.AsBool);return true;
                        case ModStack.SetMax:cur=ModValue.Bool(cur.AsBool|v.AsBool);return true;
                        case ModStack.SetMin:cur=ModValue.Bool(cur.AsBool&v.AsBool);return true;
                        default:return false;
                    }}
            }
        }

        /// <summary>Retail when available and supported for this kind, else managed.</summary>
        public static bool Combine(ref ModValue cur,ModStack st,ModValue v,ModValue b)
        {
            if(PreferRetail&&cur.Kind!=ModKind.Flags&&v.Kind!=ModKind.Flags&&RetailAvailable)return CombineRetail(ref cur,st,v,b);
            return CombineManaged(ref cur,st,v,b);
        }

        /// <summary>The fold in double precision (Float states only).</summary>
        public static double CombineDouble(double cur,ModStack st,double v,double b)
        {
            switch(st){
                case ModStack.Additive:return cur+v;
                case ModStack.Multiplicative:return cur*v;
                case ModStack.MultiplicativeBaseAdd:return cur+b*v;
                case ModStack.Set:return v;
                case ModStack.SetMax:return Math.Max(cur,v);
                default:return Math.Min(cur,v);
            }
        }

        /// <summary>Wire quantisation of synced floats: truncation to the field precision (MovementSpeed 0.01).</summary>
        public static double Truncate(double v,double precision){return Math.Floor(v/precision+1e-9)*precision;}
        /// <summary>Float-domain quantiser: q = floor((float)(value / (float)precision)) evaluated in float32 (what the replays show: 5.2f -> 5.20, 3.6899998f -> 3.68).</summary>
        public static double TruncateFloat(float v,float precision){float q=v/precision;q=(float)q;return Math.Floor((double)q)*(double)precision;}
        public static double TruncateFloatMul(float v,float precision){float inv=1f/precision;float q=v*inv;q=(float)q;return Math.Floor((double)q)*(double)precision;}

        /// <summary>FoldProbe-style self check: random cases per StackType, retail vs managed (float, int, bool). Returns mismatch count.</summary>
        public static int SelfCheck(int casesPerStack,Action<string> log)
        {
            if(!RetailAvailable){if(log!=null)log("retail combiner unavailable: "+retailError);return -1;}
            var r=new Random(1);int bad=0,n=0;var cls=new SortedDictionary<string,int>();
            foreach(ModStack st in Enum.GetValues(typeof(ModStack)))for(int i=0;i<casesPerStack;i++){
                ModValue cur,v,b;
                int kind=i%4;
                if(kind<2){cur=ModValue.Float((float)(r.NextDouble()*10-2));v=ModValue.Float((float)(r.NextDouble()*4-1));b=ModValue.Float((float)(r.NextDouble()*10));}
                else if(kind==2){cur=ModValue.Int(r.Next(-50,200));v=r.Next(2)==0?ModValue.Int(r.Next(-5,10)):ModValue.Float((float)(r.NextDouble()*3));b=ModValue.Int(r.Next(0,200));}
                else{cur=ModValue.Bool(r.Next(2)==1);v=ModValue.Bool(r.Next(2)==1);b=ModValue.Bool(r.Next(2)==1);}
                ModValue a=cur,m=cur;bool okA=false,okM;string err=null;
                try{okA=CombineRetail(ref a,st,v,b);}catch(Exception e){err=e.GetType().Name;}
                okM=CombineManaged(ref m,st,v,b);n++;
                if(err!=null||okA!=okM||(okA&&!a.Equals(m))){bad++;string ck=st+":"+cur.Kind+"x"+v.Kind;int cv;cls.TryGetValue(ck,out cv);cls[ck]=cv+1;if(log!=null&&bad<=8)log("MISMATCH "+st+" cur="+cur+" v="+v+" b="+b+" retail="+(err??(okA?a.ToString():"refused"))+" managed="+(okM?m.ToString():"refused"));}
            }
            if(log!=null)foreach(var kv in cls)log("  mismatch class "+kv.Key+": "+kv.Value);
            if(log!=null)log("ModFold.SelfCheck: "+n+" cases (6 StackTypes, float/int/bool), retail vs managed mismatches: "+bad);
            return bad;
        }
    }

    /// <summary>One state with base value and its priority-sorted modification list (retail LinkedNodes.AddSorted: insert before the first node whose key is greater).</summary>
    public sealed class ModifiedState
    {
        public readonly string Name;
        public readonly double Precision;             // >0: synced float precision used by Synced
        ModValue baseValue,value; double valueD;
        readonly List<Modification> mods=new List<Modification>();
        static long nextId;
        public event Action<ModifiedState> Changed;

        public ModifiedState(string name,ModValue baseValue,double precision=0){Name=name;this.baseValue=baseValue;Precision=precision;Recompute();}
        public ModValue Base{get{return baseValue;}set{baseValue=value;Recompute();}}
        /// <summary>Calculated value (retail fold, or managed when retail is unavailable).</summary>
        public ModValue Value{get{return value;}}
        /// <summary>Calculated value evaluated in double (Float states).</summary>
        public double ValueDouble{get{return valueD;}}
        /// <summary>What goes on the wire for a Float state: double fold truncated to Precision.</summary>
        /// <summary>What goes on the wire for a Float state: the retail float32 fold quantised in float32, floor(v * (1/precision)) (v410: 38,673/38,673 speed-modified ticks the model covers; double or decimal folds miss 985).</summary>
        public double Synced{get{return Precision>0&&value.Kind==ModKind.Float?ModFold.TruncateFloatMul((float)value.F,(float)Precision):value.AsDouble;}}
        public IReadOnlyList<Modification> Modifications{get{return mods;}}

        public Modification Add(ModStack stack,ModValue v,int priority=0,object source=null)
        {
            var m=new Modification{Id=System.Threading.Interlocked.Increment(ref nextId),Stack=stack,Value=v,Priority=priority,Source=source,State=Name,Owner=this};
            int i=0;while(i<mods.Count&&mods[i].Priority<=priority)i++;
            mods.Insert(i,m);Recompute();return m;
        }
        public bool Remove(Modification m){if(m==null||m.Owner!=this)return false;mods.Remove(m);m.Owner=null;Recompute();return true;}
        public int RemoveBySource(object source){int n=0;for(int i=mods.Count-1;i>=0;i--)if(Equals(mods[i].Source,source)){mods[i].Owner=null;mods.RemoveAt(i);n++;}if(n>0)Recompute();return n;}
        /// <summary>Change a live modification's value in place (keeps its position).</summary>
        public void Update(Modification m,ModValue v){if(m.Owner!=this)return;m.Value=v;Recompute();}

        void Recompute()
        {
            var cur=baseValue;double d=baseValue.AsDouble;
            foreach(var m in mods){
                ModValue c=cur;
                if(ModFold.Combine(ref c,m.Stack,m.Value,baseValue))cur=c;   // refused: logged by retail and skipped
                if(baseValue.Kind==ModKind.Float)d=ModFold.CombineDouble(d,m.Stack,m.Value.AsDouble,baseValue.F);
            }
            value=cur;valueD=baseValue.Kind==ModKind.Float?d:cur.AsDouble;
            var h=Changed;if(h!=null)h(this);
        }
        public override string ToString(){return Name+"="+value+" (base "+baseValue+", "+mods.Count+" mods)";}
    }

    /// <summary>Named states of one entity. Hosts either use this directly or mirror Synced/Value into their own state table.</summary>
    public sealed class StatBlock
    {
        readonly Dictionary<string,ModifiedState> states=new Dictionary<string,ModifiedState>(StringComparer.Ordinal);
        public IEnumerable<ModifiedState> States{get{return states.Values;}}
        public bool Has(string name){return states.ContainsKey(name);}
        public ModifiedState Get(string name){ModifiedState s;return states.TryGetValue(name,out s)?s:null;}
        /// <summary>Get, or create with the given base when absent.</summary>
        public ModifiedState Ensure(string name,ModValue baseValue,double precision=0){ModifiedState s;if(!states.TryGetValue(name,out s))states[name]=s=new ModifiedState(name,baseValue,precision);return s;}
        public ModifiedState Float(string name,double baseValue=0,double precision=0){return Ensure(name,ModValue.Float(baseValue),precision);}
        public ModifiedState Flag(string name){return Ensure(name,ModValue.Bool(false));}
        public double this[string name]{get{var s=Get(name);return s==null?0:s.ValueDouble;}}
        public bool IsSet(string name){var s=Get(name);return s!=null&&s.Value.AsBool;}
        /// <summary>Remove every modification owned by source from every state (the AutoRemove list of a dying object).</summary>
        public int RemoveBySource(object source){int n=0;foreach(var s in states.Values)n+=s.RemoveBySource(source);return n;}
    }
}
