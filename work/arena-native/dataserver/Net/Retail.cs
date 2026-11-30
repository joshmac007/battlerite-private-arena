// Shared retail plumbing for the Net stream: assembly resolution, game paths and
// compiled (DynamicMethod) bridges to obfuscated retail members.
//
// Call Retail.Init() from Main before any method that touches a MergedUnity type is JIT-compiled.
using System;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;

namespace DataHost
{
    public static class RetailPaths
    {
        public static string GameRoot=@"D:\Steam\steamapps\common\Battlerite";
        public static string Managed{get{return Path.Combine(GameRoot,@"Battlerite_Data\Managed");}}
        public static string DataDir{get{return Path.Combine(GameRoot,"Battlerite");}}
        public static string NetworkStructure{get{return Path.Combine(DataDir,"NetworkStructure.bin");}}
        public static string GameplayBin{get{return Path.Combine(DataDir,"Gameplay.go.bin");}}
        public static string Replays{get{return Path.Combine(DataDir,"ClientReplays");}}
    }

    public static class RetailBoot
    {
        static bool installed;
        // Installs the AssemblyResolve handler only. Must not reference game types.
        public static void Install()
        {
            if(installed)return;installed=true;
            AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
                var f=Path.Combine(RetailPaths.Managed,new AssemblyName(e.Name).Name+".dll");
                return File.Exists(f)?Assembly.LoadFrom(f):null;
            };
        }
    }

    // Strongly typed bridges. Delegate signatures only mention public retail types;
    // the obfuscated writer struct travels as a box (mutations persist inside the box).
    internal delegate bool DeserializeFn(object net,ref StunNetwork.NetBufferIn reader,ref Gameplay.GameValue value,
        Gameplay.GameValue? min,Gameplay.GameValue? max,Gameplay.GameValue? def,Gameplay.GameValueType? element,int precision,
        Gameplay.GameValue previous,Gameplay.GenericListSystem<Gameplay.GameValue,Gameplay.GameValueType> lists,bool noDefaultBit,bool flag2);
    internal delegate bool SerializeFn(object net,object writerBox,Gameplay.GameValue value,
        Gameplay.GameValue? min,Gameplay.GameValue? max,Gameplay.GameValue? def,Gameplay.GameValueType? element,int precision,
        Gameplay.GenericListSystem<Gameplay.GameValue,Gameplay.GameValueType> lists,bool noDefaultBit,bool flag2);
    internal delegate void WriteBoolFn(object writerBox,bool value);
    internal delegate int WriteRangedFn(object writerBox,int min,int max,int value);
    internal delegate void WriteBitsFn(object writerBox,uint value,int bits);
    internal delegate int WriteVarIntFn(object writerBox,int value);
    internal delegate byte[] DataFn(object writerBox);
    internal delegate int LengthFn(object writerBox);

    public static class Retail
    {
        public const BindingFlags All=BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static readonly object gate=new object();
        static bool ready;
        public static Assembly Game{get;private set;}
        internal static Type NetIface,WriterType;
        internal static DeserializeFn Deserialize;
        internal static SerializeFn Serialize;
        internal static WriteBoolFn WriteBool;
        internal static WriteRangedFn WriteRanged;
        internal static WriteBitsFn WriteBits;
        internal static WriteVarIntFn WriteVarInt;
        internal static DataFn WriterData;
        internal static LengthFn WriterLength;

        public static void Init()
        {
            RetailBoot.Install();
            lock(gate){
                if(ready)return;
                InitCore();
                ready=true;
            }
        }

        static void InitCore()
        {
            Game=typeof(Gameplay.GameValue).Assembly;
            Gameplay.GameValue.InitializeConverters();
            var ser=Game.GetType("Gameplay.GameValueSerializer",true);
            var de=ser.GetMethod("Deserialize",All);
            var se=ser.GetMethod("Serialize",All);
            NetIface=de.GetParameters()[0].ParameterType;
            WriterType=se.GetParameters()[1].ParameterType.GetElementType();
            var worldType=de.GetParameters()[9].ParameterType;

            {   // Deserialize bridge
                var p=typeof(DeserializeFn).GetMethod("Invoke").GetParameters();
                var dm=new DynamicMethod("DH_Deserialize",typeof(bool),Array.ConvertAll(p,x=>x.ParameterType),typeof(Retail).Module,true);
                var il=dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Castclass,NetIface);
                for(int i=1;i<=8;i++)il.Emit(OpCodes.Ldarg,(short)i);
                il.Emit(OpCodes.Ldnull);                              // world (#vNb.#b)
                il.Emit(OpCodes.Ldarg,(short)9);                      // lists
                il.Emit(OpCodes.Ldarg,(short)10);il.Emit(OpCodes.Ldarg,(short)11);
                il.Emit(OpCodes.Call,de);il.Emit(OpCodes.Ret);
                Deserialize=(DeserializeFn)dm.CreateDelegate(typeof(DeserializeFn));
            }
            {   // Serialize bridge
                var p=typeof(SerializeFn).GetMethod("Invoke").GetParameters();
                var dm=new DynamicMethod("DH_Serialize",typeof(bool),Array.ConvertAll(p,x=>x.ParameterType),typeof(Retail).Module,true);
                var il=dm.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Castclass,NetIface);
                il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Unbox,WriterType);
                for(int i=2;i<=7;i++)il.Emit(OpCodes.Ldarg,(short)i);
                il.Emit(OpCodes.Ldnull);
                il.Emit(OpCodes.Ldarg,(short)8);il.Emit(OpCodes.Ldarg,(short)9);il.Emit(OpCodes.Ldarg,(short)10);
                il.Emit(OpCodes.Call,se);il.Emit(OpCodes.Ret);
                Serialize=(SerializeFn)dm.CreateDelegate(typeof(SerializeFn));
            }
            WriteBool=(WriteBoolFn)WriterCall("Write",typeof(WriteBoolFn),new[]{typeof(bool)});
            WriteRanged=(WriteRangedFn)WriterCall("#swb",typeof(WriteRangedFn),new[]{typeof(int),typeof(int),typeof(int)});
            WriteBits=(WriteBitsFn)WriterCall("Write",typeof(WriteBitsFn),new[]{typeof(uint),typeof(int)});
            WriteVarInt=(WriteVarIntFn)WriterCall("#mwb",typeof(WriteVarIntFn),new[]{typeof(int)});
            WriterData=(DataFn)WriterCall("get_Data",typeof(DataFn),Type.EmptyTypes);
            WriterLength=(LengthFn)WriterCall("get_LengthBits",typeof(LengthFn),Type.EmptyTypes);
        }

        static Delegate WriterCall(string name,Type delegateType,Type[] args)
        {
            var m=WriterType.GetMethod(name,All,null,args,null);
            if(m==null)throw new MissingMethodException(WriterType.FullName,name);
            var inv=delegateType.GetMethod("Invoke");
            var p=inv.GetParameters();
            var dm=new DynamicMethod("DH_W_"+name,inv.ReturnType,Array.ConvertAll(p,x=>x.ParameterType),typeof(Retail).Module,true);
            var il=dm.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Unbox,WriterType);
            for(int i=1;i<p.Length;i++)il.Emit(OpCodes.Ldarg,(short)i);
            il.Emit(OpCodes.Call,m);il.Emit(OpCodes.Ret);
            return dm.CreateDelegate(delegateType);
        }

        // A fresh boxed retail writer (#1Fb.#qFb). ctor(byte[] buffer, int lengthBits=0).
        // Padding (#wwb) only advances the position, so skipped bits keep the buffer's prior content;
        // 'fill' pre-loads the buffer (e.g. with an original entry to reproduce its stale pad bits).
        internal static object NewWriter(int capacityBytes,byte[] fill=null,byte fillByte=0)
        {
            var buf=new byte[Math.Max(Math.Max(16,capacityBytes),fill==null?0:fill.Length+16)];
            if(fillByte!=0)for(int i=0;i<buf.Length;i++)buf[i]=fillByte;
            if(fill!=null)Array.Copy(fill,buf,fill.Length);
            return Activator.CreateInstance(WriterType,All,null,new object[]{buf,0},null);
        }

        internal static object Field(object item,string type,string name)
        {
            foreach(var f in item.GetType().GetFields(All))
                if(f.Name==name && f.FieldType.FullName==type)return f.GetValue(item);
            throw new MissingFieldException(item.GetType().FullName,name+" : "+type);
        }
    }
}
