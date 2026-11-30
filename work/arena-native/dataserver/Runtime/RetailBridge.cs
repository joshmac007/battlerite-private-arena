// Access to the Net stream's retail writer bridges (internal to DataHost.Net.dll) for the few
// envelope values that must be written with the retail GameValueSerializer at their true envelope
// bit offset (untyped removal payload values: unranged floats/vectors are byte-aligned relative to
// the envelope, so they cannot be pre-encoded in a separate buffer).
using System;
using System.Reflection;
using Gameplay;

namespace DataHost
{
    static class RetailBridge
    {
        const BindingFlags All=BindingFlags.Static|BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
        static Delegate serialize,data,length;
        static Type writerType;
        static readonly object gate=new object();

        static void Init()
        {
            if(serialize!=null)return;
            lock(gate){
                if(serialize!=null)return;
                Retail.Init();
                var r=typeof(Retail);
                writerType=(Type)r.GetField("WriterType",All).GetValue(null);
                data=(Delegate)r.GetField("WriterData",All).GetValue(null);
                length=(Delegate)r.GetField("WriterLength",All).GetValue(null);
                serialize=(Delegate)r.GetField("Serialize",All).GetValue(null);
            }
        }

        internal static object Net(NetworkSchema s){return typeof(NetworkSchema).GetProperty("Net",All).GetValue(s,null);}

        // Serializes one value at the writer's current position (untyped removal value layout:
        // no min/max/default/element, precision 2, default bit ON).
        internal static void WriteUntypedValue(BitWriter w,NetworkSchema schema,GameValue value,GenericListSystem<GameValue,GameValueType> lists)
        {
            Init();
            var buf=new byte[w.Buffer.Length+64];Array.Copy(w.Buffer,buf,w.Buffer.Length);
            object box=Activator.CreateInstance(writerType,All,null,new object[]{buf,w.Length},null);
            bool ok=(bool)serialize.DynamicInvoke(Net(schema),box,value,null,null,null,null,2,lists,false,true);
            if(!ok)throw new FormatException("Retail Serialize refused removal value "+value.Type);
            w.Replace((byte[])data.DynamicInvoke(box),(int)length.DynamicInvoke(box));
        }

        // Typed removal value (row descriptor, default bit ON).
        internal static void WriteTypedValue(BitWriter w,NetworkSchema schema,FieldDescriptor f,GameValue value,GenericListSystem<GameValue,GameValueType> lists)
        {
            Init();
            var buf=new byte[w.Buffer.Length+64];Array.Copy(w.Buffer,buf,w.Buffer.Length);
            object box=Activator.CreateInstance(writerType,All,null,new object[]{buf,w.Length},null);
            bool ok=(bool)serialize.DynamicInvoke(Net(schema),box,value,(GameValue?)f.Min,(GameValue?)f.Max,(GameValue?)f.Default,(GameValueType?)f.ElementType,f.Precision,lists,false,true);
            if(!ok)throw new FormatException("Retail Serialize refused typed removal value "+value.Type);
            w.Replace((byte[])data.DynamicInvoke(box),(int)length.DynamicInvoke(box));
        }
    }
}
