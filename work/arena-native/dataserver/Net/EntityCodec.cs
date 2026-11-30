// Generic entity-entry codec built on the retail GameValueSerializer.
//
// Entry layout (one entry inside a world envelope, length-prefixed by the envelope):
//   spawn:1  index:ranged(0,1023)  [spawn: generation:ranged(0,255)  wire:ranged(0,16383)]
//   hasFields:1  [local:1  for each group g: (g>0: dirty:1)  for each slot in group sent to this
//   audience (SyncType All, or LocalUser when local, OtherUsers when not): present:1 [value]]
//   hasComponents:1  component section (GameClient.#TRb; decoded into EntityEntry.Components by
//   ComponentCodec, see Components.cs and COMPONENTS.md; the raw bits stay in Tail)
// Values use GameValueSerializer with (min,max,default,elementType,precision) from the row
// descriptor and noDefaultBit=true. ModificationId writes nothing. StateList (needs a live world in
// retail) is coded here with the same element layout the retail #5Pb/#YPb use.
//
// EntityCodec instances are NOT thread-safe (each owns a GenericListSystem); use one per thread.
using System;
using System.Collections.Generic;
using System.Reflection;
using Gameplay;
using StunNetwork;

namespace DataHost
{
    // A set of network fields of one object type: the top level of an entity entry, or a nested
    // state table carried as an element of a StateList<StateTableId>.
    public class StateTable
    {
        public ObjectSchema Schema;      // null for an empty nested table (type index -1)
        public int TypeId{get{return Schema==null?0:Schema.TypeId;}}
        public bool[] GroupDirty;        // per group; group 0 is implicit
        public bool[] Present;           // per slot: present bit was set
        public GameValue[] Values;       // per slot: decoded value (default when absent)
        public GameValue[][] Items;      // per slot: elements for GameValueList / StateList values
                                         // (StateList: an element with Type None = 'unchanged' marker)
        public StateTable[][] Tables;    // per slot: nested tables for StateList<StateTableId> elements
        public int[] BitOffsets;         // per slot: bit offset of the present bit (-1 when not on the wire)

        protected void Init(ObjectSchema schema)
        {
            Schema=schema;
            if(schema==null)return;
            int n=schema.Fields.Length;
            Present=new bool[n];Values=new GameValue[n];Items=new GameValue[n][];Tables=new StateTable[n][];BitOffsets=new int[n];
            GroupDirty=new bool[schema.GroupEnds.Length];
            for(int i=0;i<n;i++){Values[i]=schema.Fields[i].Default;BitOffsets[i]=-1;}
        }
        public static StateTable CreateNested(ObjectSchema schema){var t=new StateTable();t.Init(schema);return t;}
        public virtual void Set(int slot,GameValue value,GameValue[] items=null,StateTable[] tables=null)
        {
            Present[slot]=true;Values[slot]=value;Items[slot]=items;Tables[slot]=tables;
            int g=Schema.Fields[slot].Group;if(g>0)GroupDirty[g]=true;
        }
        public bool Set(string name,GameValue value){int s=Schema.SlotOf(name);if(s<0)return false;Set(s,value);return true;}
        public bool TryGet(string name,out GameValue value)
        {
            int s=Schema==null?-1:Schema.SlotOf(name);
            if(s>=0 && Present[s]){value=Values[s];return true;}
            value=default(GameValue);return false;
        }
        public IEnumerable<int> PresentSlots(){if(Present!=null)for(int i=0;i<Present.Length;i++)if(Present[i])yield return i;}
    }

    public sealed class EntityEntry : StateTable
    {
        public bool Spawn;
        public int Index;
        public int Generation=-1;        // only carried by spawns (-1 otherwise)
        public int Wire;                 // wire type (spawn header, or resolved by the caller for updates)
        public bool HasFields;
        public bool Local;               // snapshot for the owning user (LocalUser fields instead of OtherUsers)
        public bool HasComponents;       // trailing component-section flag (GameClient.#TRb follows)
        public byte[] Tail;              // component-section payload bits (raw, undecoded) or other unconsumed bits
        public int TailBits;
        // Decoded component section (see Components.cs): one payload per component that reads wire bits,
        // in retail deserialization order; undecodable bits end in a RawComponentPayload. Null = not decoded
        // (Encode then writes Tail verbatim). When set, Encode writes these values, not Tail.
        public List<ComponentPayload> Components;
        public T Component<T>() where T:ComponentPayload
        {
            if(Components!=null)foreach(var c in Components){var t=c as T;if(t!=null)return t;}
            return null;
        }
        public NetworkMovementPayload NetworkMovement{get{return Component<NetworkMovementPayload>();}}
        // Position carried by a movement component (NetworkMovement / Lightweight / Movement) when present.
        public bool TryGetComponentPosition(out MathCore.Vector2 position)
        {
            position=default(MathCore.Vector2);
            if(Components==null)return false;
            foreach(var c in Components){
                var a=c as NetworkMovementPayload;if(a!=null && a.HasPosition){position=a.Position;return true;}
                var b=c as LightweightMovementPayload;if(b!=null && b.HasPosition){position=b.Position;return true;}
                var m=c as MovementPayload;if(m!=null && m.HasPosition){position=m.Position;return true;}
            }
            return false;
        }
        public int LengthBits;           // decoded entry length
        // Values were decoded from the wire (already quantized). Encode then feeds ranged Float/Vector2
        // values to the retail serializer as the midpoint of their quantum, because retail quantizes by
        // truncation ((int)(v*10^p)) and a decoded value q/10^p can truncate to q-1. Host-built entries
        // leave this false so raw simulation floats get exactly the retail server's truncation.
        public bool FromWire;

        public static EntityEntry Create(ObjectSchema schema,int index,bool spawn,int generation=0)
        {
            var e=new EntityEntry{Wire=schema.Wire,Index=index,Spawn=spawn,Generation=spawn?generation:-1};
            e.Init(schema);
            return e;
        }
        public override void Set(int slot,GameValue value,GameValue[] items=null,StateTable[] tables=null)
        {
            base.Set(slot,value,items,tables);HasFields=true;
        }
    }

    public sealed class EntityCodec
    {
        public const int IndexMax=1023,GenerationMax=255,WireMax=16383;
        public readonly NetworkSchema Schema;
        readonly object net;
        readonly GenericListSystem<GameValue,GameValueType> lists;
        static FieldInfo listIdField;
        readonly Func<GenericListId,bool> isActive;

        // Decode the component section into EntityEntry.Components (raw Tail is always kept as well).
        public bool DecodeComponents=true;
        // Encode writes EntityEntry.Tail verbatim even when Components is set.
        public bool EncodeRawTail;
        ComponentCodec components;
        // Lazily created (first use loads the retail data layer once per process, ~3 s).
        public ComponentCodec ComponentCodec{get{return components??(components=new ComponentCodec(Schema));}}

        public EntityCodec(NetworkSchema schema)
        {
            Schema=schema;net=schema.Net;
            lists=new GenericListSystem<GameValue,GameValueType>(1,16,64,1,16,false,"DataHost entity codec");
            isActive=(Func<GenericListId,bool>)Delegate.CreateDelegate(typeof(Func<GenericListId,bool>),lists,
                lists.GetType().GetMethod("#qQb",Retail.All,null,new[]{typeof(GenericListId)},null));
        }

        // Reads the header only (no state change). Returns false on an empty buffer.
        public static void PeekHeader(ref NetBufferIn entry,out bool spawn,out int index,out int generation,out int wire)
        {
            spawn=entry.ReadBoolean();index=entry.ReadRangedInteger(0,IndexMax);
            generation=-1;wire=0;
            if(spawn){generation=entry.ReadRangedInteger(0,GenerationMax);wire=entry.ReadRangedInteger(0,WireMax);}
        }

        // Decodes a whole entry. For updates (no spawn header) the caller supplies the wire type
        // of the live entity at that index (knownWire). Throws FormatException on malformed data.
        public EntityEntry Decode(NetBufferIn entry,int knownWire=0)
        {
            int start=entry.Position;
            bool spawn;int index,gen,wire;
            PeekHeader(ref entry,out spawn,out index,out gen,out wire);
            if(!spawn)wire=knownWire;
            var schema=Schema.ByWire(wire);
            if(schema==null)throw new FormatException("Unknown wire type "+wire+" for entity "+index);
            var e=EntityEntry.Create(schema,index,spawn,gen);
            e.Wire=wire;e.LengthBits=entry.LengthBits-start;e.FromWire=true;
            DecodeFields(ref entry,e);
            if(entry.Position<entry.LengthBits)e.HasComponents=entry.ReadBoolean();
            else throw new FormatException("Entry ends before component flag");
            int left=entry.LengthBits-entry.Position;
            if(left<0)throw new FormatException("Entry overrun by "+(-left)+" bits");
            if(e.HasComponents && DecodeComponents){
                if(left==0)e.Components=new List<ComponentPayload>();
                else{var c=entry;e.Components=ComponentCodec.Decode(ref c,schema);}
            }
            if(left>0){
                e.TailBits=left;e.Tail=new byte[(left+7)/8];
                for(int i=0;i<left;i+=8){int n=Math.Min(8,left-i);e.Tail[i/8]=(byte)entry.ReadUInt32(n);}
            }
            return e;
        }

        void DecodeFields(ref NetBufferIn r,EntityEntry e)
        {
            e.HasFields=r.ReadBoolean();
            if(!e.HasFields)return;
            e.Local=r.ReadBoolean();
            DecodeTable(ref r,e,e.Local);
        }

        // GameClient.#eRb body: group 0 slots, then per further group a dirty bit and its slots.
        void DecodeTable(ref NetBufferIn r,StateTable t,bool local)
        {
            var s=t.Schema;int begin=0;
            for(int g=0;g<s.GroupEnds.Length;g++){
                int end=s.GroupEnds[g];
                bool dirty=g==0 || r.ReadBoolean();
                t.GroupDirty[g]=dirty;
                if(dirty){
                    for(int i=begin;i<end;i++){
                        var f=s.Fields[i];
                        if(!f.SentTo(local))continue;
                        t.BitOffsets[i]=r.Position;
                        if(r.Position>=r.LengthBits)throw new FormatException("Entry truncated at slot "+i);
                        if(!r.ReadBoolean())continue;
                        t.Present[i]=true;
                        ReadValue(ref r,f,local,out t.Values[i],out t.Items[i],out t.Tables[i]);
                    }
                }
                begin=end;
            }
        }

        void ReadValue(ref NetBufferIn r,FieldDescriptor f,bool local,out GameValue value,out GameValue[] items,out StateTable[] tables)
        {
            items=null;tables=null;value=f.Default;
            var t=f.ValueType;
            if(t==GameValueType.ModificationId)return;                 // retail returns false, consumes nothing
            if(t==GameValueType.StateList){ReadStateList(ref r,f,local,out items,out tables);return;}
            if(t==GameValueType.StateTableId){tables=new[]{ReadNestedTable(ref r,local)};return;}
            var v=new GameValue{Type=t};
            if(!Retail.Deserialize(net,ref r,ref v,f.Min,f.Max,f.Default,f.ElementType,f.Precision,f.Default,lists,true,true))
                throw new FormatException("Retail Deserialize refused "+t+" at slot "+f.Slot+" ("+f.Label+")");
            if(t==GameValueType.GameValueList){items=TakeList((GenericListId)v);v=f.Default;}
            value=v;
        }

        // Entity StateList (GameClient.#gRb): varint count, then per element a changed bit and, when
        // set, the element (#cRb: nested state table for StateTableId, else the value with the field's
        // min/max/precision and no default bit).
        void ReadStateList(ref NetBufferIn r,FieldDescriptor f,bool local,out GameValue[] items,out StateTable[] tables)
        {
            int count=r.ReadVariableInt32();
            if(count<0 || count>65535)throw new FormatException("Bad StateList count "+count);
            items=new GameValue[count];tables=null;
            bool nested=f.ElementType==GameValueType.StateTableId;
            if(nested)tables=new StateTable[count];
            for(int i=0;i<count;i++){
                if(!r.ReadBoolean())continue;                      // unchanged: Type None marker
                if(nested){tables[i]=ReadNestedTable(ref r,local);items[i]=new GameValue{Type=GameValueType.StateTableId};continue;}
                if(f.ElementType==GameValueType.StateList || f.ElementType==GameValueType.GameValueList)
                    throw new FormatException("StateList of "+f.ElementType+" not supported");
                var v=new GameValue{Type=f.ElementType};
                if(!Retail.Deserialize(net,ref r,ref v,f.Min,f.Max,f.Default,f.ElementType,f.Precision,GameValue.Empty,lists,true,true))
                    throw new FormatException("Retail Deserialize refused StateList element "+f.ElementType);
                items[i]=v;
            }
        }

        // Nested table (GameClient.#eRb with a type header): type index ranged(-1, NumTypes), then fields.
        StateTable ReadNestedTable(ref NetBufferIn r,bool local)
        {
            int index=r.ReadRangedInteger(-1,Schema.NumTypes);
            if(index<0)return StateTable.CreateNested(null);
            var s=Schema.ByWire(index+1);
            if(s==null)throw new FormatException("Unknown nested table type index "+index);
            var t=StateTable.CreateNested(s);
            DecodeTable(ref r,t,local);
            return t;
        }

        GameValue[] TakeList(GenericListId id)
        {
            if(!isActive(id))return new GameValue[0];
            var l=lists.GetList(id);
            var items=new GameValue[l.Count];
            int i=0;
            foreach(var item in l){
                if(item.Type==GameValueType.GameValueList)throw new FormatException("Nested GameValueList not supported");
                items[i++]=item;
            }
            l.Delete();
            return items;
        }

        static FieldInfo unionListField;
        static GameValue ListValue(GenericListId id)
        {
            if(unionListField==null)
                foreach(var fi in typeof(GameValueUnion).GetFields(Retail.All))if(fi.FieldType==typeof(GenericListId))unionListField=fi;
            object u=new GameValueUnion();unionListField.SetValue(u,id);
            return new GameValue{Type=GameValueType.GameValueList,Union=(GameValueUnion)u};
        }

        GenericListId MakeList(GameValue[] items)
        {
            var l=lists.CreateList(null,(ushort)Math.Max(1,items.Length));
            foreach(var v in items)l.Add(v);
            if(listIdField==null){
                foreach(var fi in l.GetType().GetFields(Retail.All))if(fi.FieldType==typeof(GenericListId))listIdField=fi;
            }
            return (GenericListId)listIdField.GetValue(l);
        }

        // Encodes an entry with the same structural layout; returns the bit length.
        // Byte-alignment padding (unranged Float/Vector values) is skipped, not written, by the retail
        // writer: padFill supplies the prior buffer content (default zeros; pass the original entry bytes
        // to reproduce the stale pad bits a retail server leaves in its reused buffer), padByte fills the rest.
        //
        // Output size is unbounded: the retail writer silently drops any write that does not fit its buffer
        // (#qFb.#DHb), so Encode starts with a buffer larger than most entries (an envelope entry is at most
        // 2,048 bytes, 14-bit length) and re-encodes into a doubled buffer whenever less than SafetyMarginBytes remain.
        // The returned array holds exactly the written bytes ((lengthBits+7)/8, at least 1).
        public byte[] Encode(EntityEntry e,out int lengthBits,int[] offsets=null,byte[] padFill=null,byte padByte=0)
        {
            int capacity=Math.Max(InitialCapacityBytes,padFill==null?0:padFill.Length+16);
            while(true){
                var w=Retail.NewWriter(capacity,padFill,padByte);
                EncodeInto(w,e,offsets);
                lengthBits=Retail.WriterLength(w);
                int bytes=(lengthBits+7)/8;
                if(bytes>capacity-SafetyMarginBytes){
                    if(capacity>=MaxCapacityBytes)throw new InvalidOperationException("Entry for "+e.Index+" exceeds "+MaxCapacityBytes+" bytes");
                    capacity*=2;continue;
                }
                var data=Retail.WriterData(w);
                var result=new byte[Math.Max(1,bytes)];
                Array.Copy(data,result,Math.Min(data.Length,result.Length));
                return result;
            }
        }
        public const int InitialCapacityBytes=1536,SafetyMarginBytes=512,MaxCapacityBytes=1<<24;

        void EncodeInto(object w,EntityEntry e,int[] offsets)
        {
            Retail.WriteBool(w,e.Spawn);
            Retail.WriteRanged(w,0,IndexMax,e.Index);
            if(e.Spawn){Retail.WriteRanged(w,0,GenerationMax,e.Generation);Retail.WriteRanged(w,0,WireMax,e.Wire);}
            Retail.WriteBool(w,e.HasFields);
            if(e.HasFields){
                Retail.WriteBool(w,e.Local);
                EncodeTable(w,e,e.Local,e.FromWire,offsets);
            }
            Retail.WriteBool(w,e.HasComponents);
            if(e.Components!=null && !EncodeRawTail)ComponentCodec.Encode(w,e.Components);
            else for(int i=0;i<e.TailBits;i+=8){int n=Math.Min(8,e.TailBits-i);Retail.WriteBits(w,e.Tail[i/8],n);}
        }

        void EncodeTable(object w,StateTable t,bool local,bool fromWire,int[] offsets)
        {
            var s=t.Schema;int begin=0;
            for(int g=0;g<s.GroupEnds.Length;g++){
                int end=s.GroupEnds[g];
                bool dirty=g==0 || t.GroupDirty[g];
                if(g>0)Retail.WriteBool(w,dirty);
                if(dirty){
                    for(int i=begin;i<end;i++){
                        var f=s.Fields[i];
                        if(!f.SentTo(local))continue;
                        if(offsets!=null)offsets[i]=Retail.WriterLength(w);
                        Retail.WriteBool(w,t.Present[i]);
                        if(t.Present[i])WriteValue(w,f,fromWire?WireExact(f,t.Values[i]):t.Values[i],t.Items[i],t.Tables[i],local,fromWire);
                    }
                }
                begin=end;
            }
        }

        void EncodeNestedTable(object w,StateTable t,bool local,bool fromWire)
        {
            if(t==null || t.Schema==null){Retail.WriteRanged(w,-1,Schema.NumTypes,-1);return;}
            Retail.WriteRanged(w,-1,Schema.NumTypes,t.Schema.Wire-1);
            EncodeTable(w,t,local,fromWire,null);
        }

        // Representative that the retail ranged-float writer (#Q5b) maps back to the same quantum.
        public static float WireExact(float v,float min,float max,int precision)
        {
            if(min==max || float.IsNaN(v))return v;
            float scale=(int)Math.Pow(10,precision);
            int minQ=(int)Math.Round(min*scale),maxQ=(int)Math.Round(max*scale);
            int q=(int)Math.Round((double)v*scale);
            if(q<=minQ)return min;
            if(q>=maxQ)return max;
            return (float)((q+(q>0?0.5:q<0?-0.5:0.0))/scale);
        }
        static GameValue WireExact(FieldDescriptor f,GameValue v)
        {
            if(v.Type==GameValueType.Float && f.Min.Type==GameValueType.Float && f.Max.Type==GameValueType.Float)
                return GameValue.Create<float>(WireExact((float)v,(float)f.Min,(float)f.Max,f.Precision));
            if(v.Type==GameValueType.Vector2 && f.Min.Type==GameValueType.Vector2 && f.Max.Type==GameValueType.Vector2){
                MathCore.Vector2 x=(MathCore.Vector2)v,lo=(MathCore.Vector2)f.Min,hi=(MathCore.Vector2)f.Max;
                if(lo==hi)return v;                                   // whole vector unranged
                return GameValue.Create<MathCore.Vector2>(new MathCore.Vector2(WireExact(x.X,lo.X,hi.X,f.Precision),WireExact(x.Y,lo.Y,hi.Y,f.Precision)));
            }
            return v;
        }

        void WriteValue(object w,FieldDescriptor f,GameValue value,GameValue[] items,StateTable[] tables,bool local,bool fromWire)
        {
            var t=f.ValueType;
            if(t==GameValueType.ModificationId)return;
            if(t==GameValueType.StateTableId){EncodeNestedTable(w,tables==null?null:tables[0],local,fromWire);return;}
            if(t==GameValueType.StateList){
                items=items??new GameValue[0];
                Retail.WriteVarInt(w,items.Length);
                for(int i=0;i<items.Length;i++){
                    var v=items[i];
                    bool changed=v.Type!=GameValueType.None;
                    Retail.WriteBool(w,changed);
                    if(!changed)continue;
                    if(f.ElementType==GameValueType.StateTableId){EncodeNestedTable(w,tables==null?null:tables[i],local,fromWire);continue;}
                    if(fromWire)v=WireExact(f,v);
                    if(!Retail.Serialize(net,w,v,f.Min,f.Max,f.Default,f.ElementType,f.Precision,lists,true,true))
                        throw new FormatException("Retail Serialize refused StateList element "+f.ElementType);
                }
                return;
            }
            if(t==GameValueType.GameValueList){
                var id=MakeList(items??new GameValue[0]);
                try{
                    if(!Retail.Serialize(net,w,ListValue(id),f.Min,f.Max,f.Default,f.ElementType,f.Precision,lists,true,true))
                        throw new FormatException("Retail Serialize refused list at slot "+f.Slot);
                }finally{lists.GetList(id).Delete();}
                return;
            }
            if(!Retail.Serialize(net,w,value,f.Min,f.Max,f.Default,f.ElementType,f.Precision,lists,true,true))
                throw new FormatException("Retail Serialize refused "+t+" at slot "+f.Slot+" ("+f.Label+")");
        }
    }
}
