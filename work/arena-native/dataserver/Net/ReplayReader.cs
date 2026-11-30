// .clientreplay iteration: header, records, world envelopes, removals and entity entries,
// plus ReplayWorld, which applies entries and keeps the full field state of every live entity.
//
// File:     int32 headerBits, header (StunNetwork.ReplayHeaders.V1), then records
// Record:   byte kind, float timestamp, float unknown, int32 bits, payload ((bits+7)/8 bytes)
// World envelope (kind 2, payload[0]==65, uint16 payload bits at [1..2], bits from offset 24):
//   hasWorld:1 tick:ranged(0,131071) ms:ranged(0,4194303)
//   removals:ranged(0,63) x { index:ranged(0,1023) generation:ranged(0,255) hasPayload:1 [payload] }
//   entries:ranged(0,1023) x { length:ranged(0,16383) entry bytes ((length+7)/8, unaligned) }
// Removal payload: typed:1, then
//   typed:   wire:ranged(0,16383); per SyncType.All slot of that row: present:1 [value, default bit on]
//   untyped: int32 count; count x { int32 hash, byte GameValueType, value (GameObjectTypeId: ranged 0..16383) }
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Gameplay;
using StunNetwork;

namespace DataHost
{
    public sealed class ReplayHeaderInfo
    {
        public int GameplayVersion=-1;
        public int AssetsRevision=-1;
        public string MatchType,Map;
        public bool Complete;
        public int[] ChampionIds=new int[0];
        public object Raw;                       // StunNetwork.ReplayHeaders.V1
        public string Error;
    }

    public sealed class RemovalField
    {
        public int Hash;public string Name;public GameValueType Type;public GameValue Value;public GameValue[] Items;
    }

    public sealed class RemovalRecord
    {
        public int Index,Generation;
        public bool HasPayload,Typed;
        public int Wire;                          // typed payloads only
        public List<RemovalField> Fields=new List<RemovalField>();
    }

    public sealed class WorldEnvelope
    {
        public int RecordIndex;
        public float Timestamp;
        public int Tick,Ms;
        public List<RemovalRecord> Removals=new List<RemovalRecord>();
        public List<RawEntry> Entries=new List<RawEntry>();
        public int TrailingBits;                  // envelope bits left after the last entry
        public string Error;                      // envelope-level parse failure (rest of envelope dropped)
    }

    public struct RawEntry
    {
        public byte[] Data;public int LengthBits;
        public NetBufferIn Buffer(){return new NetBufferIn(Data,LengthBits,0);}
        public bool Spawn{get{return LengthBits>0 && (Data[0]&1)!=0;}}
    }

    public sealed class ReplayReader
    {
        public readonly string Path;
        public readonly NetworkSchema Schema;
        public ReplayHeaderInfo Header{get;private set;}
        public int Records{get;private set;}
        public int OtherRecords{get;private set;}
        readonly byte[] file;
        readonly int bodyOffset;
        readonly RemovalDecoder removals;

        public ReplayReader(string path,NetworkSchema schema=null)
        {
            Path=path;Schema=schema??NetworkSchema.Default;
            file=File.ReadAllBytes(path);
            int headerBits=BitConverter.ToInt32(file,0);
            bodyOffset=4+(headerBits+7)/8;
            if(headerBits<0 || bodyOffset>file.Length)throw new InvalidDataException("Invalid replay header length");
            Header=ReadHeader(file,headerBits);
            removals=new RemovalDecoder(Schema);
        }

        static MethodInfo headerRead;
        public static ReplayHeaderInfo ReadHeader(string path)
        {
            using(var input=new BinaryReader(SharedFile.Open(path))){
                if(input.BaseStream.Length<4)return new ReplayHeaderInfo{Error="Empty file"};
                int bits=input.ReadInt32();
                if(bits<0 || (bits+7)/8>input.BaseStream.Length-4)return new ReplayHeaderInfo{Error="Header length exceeds file"};
                var bytes=new byte[4+(bits+7)/8];
                input.Read(bytes,4,bytes.Length-4);
                return ReadHeader(bytes,bits);
            }
        }
        static ReplayHeaderInfo ReadHeader(byte[] data,int bits)
        {
            var info=new ReplayHeaderInfo();
            try{
                Retail.Init();
                if(headerRead==null)headerRead=typeof(ReplayHeaders).GetMethod("Deserialize",Retail.All);
                var bytes=new byte[(bits+7)/8];Array.Copy(data,4,bytes,0,bytes.Length);
                var args=new object[]{new NetBufferIn(bytes,bits,0),null};
                if(!(bool)headerRead.Invoke(null,args)){info.Error="Unsupported header";return info;}
                var h=args[1];info.Raw=h;
                Func<string,object> get=k=>h.GetType().GetField(k).GetValue(h);
                info.GameplayVersion=Convert.ToInt32(get("GameplayVersion"));
                info.AssetsRevision=Convert.ToInt32(get("AssetsRevision"));
                info.MatchType=get("MatchType").ToString();
                info.Complete=Convert.ToBoolean(get("CompletelyRecorded"));
                info.Map=get("Map").GetType().GetField("GUID").GetValue(get("Map")).ToString();
                var ids=new List<int>();
                foreach(var user in (System.Collections.IEnumerable)get("Users")){
                    var hero=user.GetType().GetFields(Retail.All).FirstOrDefault(f=>f.FieldType==typeof(Gameplay.GameObjects.GameObjectTypeId));
                    if(hero!=null)ids.Add(((Gameplay.GameObjects.GameObjectTypeId)hero.GetValue(user)).Id);
                }
                info.ChampionIds=ids.ToArray();
            }catch(Exception ex){info.Error=ex.GetBaseException().Message;}
            return info;
        }

        // All world envelopes in file order. Entries are left raw; see ReplayWorld / EntityCodec.
        public IEnumerable<WorldEnvelope> Envelopes()
        {
            int offset=bodyOffset,record=0;
            while(offset<file.Length){
                if(file.Length-offset<13)yield break;
                byte kind=file[offset];float stamp=BitConverter.ToSingle(file,offset+1);
                int bits=BitConverter.ToInt32(file,offset+9);
                offset+=13;
                int size=(bits+7)/8;
                if(bits<0 || offset+size>file.Length)yield break;
                int at=offset;offset+=size;record++;Records++;
                if(kind!=2 || bits<24 || file[at]!=65){OtherRecords++;continue;}
                int payloadBits=BitConverter.ToUInt16(file,at+1);
                var bytes=new byte[size];Array.Copy(file,at,bytes,0,size);
                var env=ParseEnvelope(new NetBufferIn(bytes,Math.Min(bits,24+payloadBits),24));
                if(env==null)continue;
                env.RecordIndex=record-1;env.Timestamp=stamp;
                yield return env;
            }
        }

        WorldEnvelope ParseEnvelope(NetBufferIn r)
        {
            if(!r.ReadBoolean())return null;
            var env=new WorldEnvelope{Tick=r.ReadRangedInteger(0,131071),Ms=r.ReadRangedInteger(0,4194303)};
            try{
                int destroy=r.ReadRangedInteger(0,63);
                for(int i=0;i<destroy;i++){
                    var rem=new RemovalRecord{Index=r.ReadRangedInteger(0,1023),Generation=r.ReadRangedInteger(0,255)};
                    rem.HasPayload=r.ReadBoolean();
                    if(rem.HasPayload)removals.Read(ref r,rem);
                    env.Removals.Add(rem);
                }
                int count=r.ReadRangedInteger(0,1023);
                for(int i=0;i<count;i++){
                    int length=r.ReadRangedInteger(0,16383);
                    if(r.Position+((length+7)/8)*8>r.LengthBits)throw new FormatException("Entry exceeds envelope");
                    env.Entries.Add(new RawEntry{Data=r.ReadBytes((length+7)/8),LengthBits=length});
                }
                env.TrailingBits=r.LengthBits-r.Position;
            }catch(Exception ex){env.Error=ex.GetBaseException().Message;}
            return env;
        }
    }

    // Removal payload decoder (typed destruction tables and untyped key/value lists).
    public sealed class RemovalDecoder
    {
        readonly NetworkSchema schema;
        readonly GenericListSystem<GameValue,GameValueType> lists=new GenericListSystem<GameValue,GameValueType>(1,16,64,1,16,false,"DataHost removals");
        public RemovalDecoder(NetworkSchema s){schema=s;}
        public void Read(ref NetBufferIn r,RemovalRecord rem)
        {
            rem.Typed=r.ReadBoolean();
            if(rem.Typed){
                rem.Wire=r.ReadRangedInteger(0,16383);
                var row=schema.ByWire(rem.Wire);
                if(row==null)throw new FormatException("Unknown destruction table "+rem.Wire);
                foreach(var f in row.Fields){
                    if(f.Sync!=NetSync.All)continue;
                    if(!r.ReadBoolean())continue;
                    var field=new RemovalField{Hash=f.Hash,Name=f.Name,Type=f.ValueType};
                    if(f.ValueType==GameValueType.ModificationId){rem.Fields.Add(field);continue;}
                    if(f.ValueType==GameValueType.StateList)throw new FormatException("StateList in destruction table");
                    var v=new GameValue{Type=f.ValueType};
                    if(!Retail.Deserialize(schema.Net,ref r,ref v,f.Min,f.Max,f.Default,f.ElementType,f.Precision,new GameValue(),lists,false,true))
                        throw new FormatException("Unsupported destruction value "+f.ValueType);
                    field.Value=v;
                    if(f.ValueType==GameValueType.GameValueList)field.Items=Take((GenericListId)v);
                    rem.Fields.Add(field);
                }
                return;
            }
            int count=r.ReadInt32();
            if(count<0 || count>128)throw new FormatException("Invalid removal field count "+count);
            for(int i=0;i<count;i++){
                int hash=r.ReadInt32();var type=(GameValueType)r.ReadByte();
                var field=new RemovalField{Hash=hash,Name=schema.NameOfHash(hash),Type=type};
                var v=new GameValue{Type=type};
                if(!Retail.Deserialize(schema.Net,ref r,ref v,null,null,null,null,2,new GameValue(),lists,false,true))
                    throw new FormatException("Unsupported removal value "+type);
                field.Value=v;
                if(type==GameValueType.GameValueList)field.Items=Take((GenericListId)v);
                rem.Fields.Add(field);
            }
        }
        GameValue[] Take(GenericListId id)
        {
            try{var l=lists.GetList(id);var a=new List<GameValue>();foreach(var x in l)a.Add(x);l.Delete();return a.ToArray();}
            catch{return new GameValue[0];}
        }
    }

    // Full current state of one live entity.
    public sealed class EntityState
    {
        public int Index,Generation;
        public ObjectSchema Schema;
        public int SpawnTick,LastTick;
        public GameValue[] Values;
        public GameValue[][] Items;
        public StateTable[][] Tables;             // full nested state for StateList<StateTableId> slots
        public bool[] Seen;                       // slot has been received at least once
        public bool Local;                        // last snapshot was a LocalUser snapshot
        public int TypeId{get{return Schema.TypeId;}}
        public string TypeName{get{return Schema.Name;}}
        public GameValue Get(string name)
        {
            int s=Schema.SlotOf(name);
            if(s<0)throw new KeyNotFoundException(Schema+" has no network field "+name);
            return Values[s];
        }
        public bool Has(string name){return Schema.SlotOf(name)>=0;}
        public bool TryGet(string name,out GameValue v){int s=Schema.SlotOf(name);v=s<0?default(GameValue):Values[s];return s>=0;}
        public GameValue[] GetItems(string name){int s=Schema.SlotOf(name);return s<0?null:Items[s];}
        public StateTable[] GetTables(string name){int s=Schema.SlotOf(name);return s<0?null:Tables[s];}
        // Component section: last decoded payloads and accumulated movement sync (null when the type has none).
        public List<ComponentPayload> Components;
        public MovementState Movement;
        // Best known position: the movement component's last synced position (heroes: Position is sync
        // type Code and only travels there), else the state-table Position field when received.
        public MathCore.Vector2? Position
        {
            get{
                if(Movement!=null && Movement.HasPosition)return Movement.Position;
                int s=Schema.SlotOf("Position");
                if(s>=0 && Seen[s] && Values[s].Type==GameValueType.Vector2)return (MathCore.Vector2)Values[s];
                return null;
            }
        }
        public EntityState Clone()
        {
            var c=(EntityState)MemberwiseClone();
            c.Values=(GameValue[])Values.Clone();c.Items=(GameValue[][])Items.Clone();c.Tables=(StateTable[][])Tables.Clone();c.Seen=(bool[])Seen.Clone();
            if(Movement!=null)c.Movement=Movement.Clone();
            return c;
        }
        public override string ToString(){return Index+"/"+Generation+" "+Schema;}
    }

    // Accumulated movement-component sync of one entity (NetworkMovement and friends).
    // Only Position, IsInLineOfSight and whether a position was sent travel on the wire; the retail client
    // derives Velocity/From/To interpolation itself. Velocity here is the finite difference of the last two syncs.
    public sealed class MovementState
    {
        public bool HasPosition;                 // a position has been received at least once
        public MathCore.Vector2 Position;        // last synced position
        public bool IsInLineOfSight=true;        // last IsInLineOfSight bit
        public bool LastSnapshotHadPosition;     // the most recent snapshot carried a position (false = fogged / skip interpolation)
        public int SyncTick=-1,SyncMs=-1;        // tick/ms of the last position
        public bool HasPrevious;
        public MathCore.Vector2 PreviousPosition;
        public int PreviousSyncTick=-1,PreviousSyncMs=-1;
        public int Snapshots,PositionSnapshots;
        public MathCore.Vector2 Velocity
        {
            get{
                if(!HasPrevious || SyncMs<=PreviousSyncMs)return new MathCore.Vector2(0,0);
                float dt=(SyncMs-PreviousSyncMs)/1000f;
                return new MathCore.Vector2((Position.X-PreviousPosition.X)/dt,(Position.Y-PreviousPosition.Y)/dt);
            }
        }
        public void Apply(bool hasPosition,MathCore.Vector2 position,bool inLineOfSight,int tick,int ms)
        {
            Snapshots++;IsInLineOfSight=inLineOfSight;LastSnapshotHadPosition=hasPosition;
            if(!hasPosition)return;
            PositionSnapshots++;
            if(HasPosition){HasPrevious=true;PreviousPosition=Position;PreviousSyncTick=SyncTick;PreviousSyncMs=SyncMs;}
            HasPosition=true;Position=position;SyncTick=tick;SyncMs=ms;
        }
        public MovementState Clone(){return (MovementState)MemberwiseClone();}
    }

    public sealed class RemovedEntity
    {
        public RemovalRecord Record;
        public EntityState Final;                 // state at removal (null if the index was not live)
        public int Index{get{return Record.Index;}}
    }

    public sealed class ReplayTick
    {
        public int Number,Ms;
        public float Timestamp;
        public WorldEnvelope Envelope;
        public List<EntityEntry> Entries=new List<EntityEntry>();     // decoded entries in wire order
        public EntityEntry[] ByRaw;                                   // parallel to Envelope.Entries (null = not decoded)
        public List<EntityState> Spawned=new List<EntityState>();     // live state objects (mutate later!)
        public List<EntityState> Updated=new List<EntityState>();     // updated, not spawned this tick
        public List<RemovedEntity> Removed=new List<RemovedEntity>();
        public List<string> Errors=new List<string>();
    }

    public sealed class ReplayWorld
    {
        public readonly ReplayReader Reader;
        public readonly EntityCodec Codec;
        readonly EntityState[] live=new EntityState[1024];
        public int EntriesDecoded{get;private set;}
        public int EntriesFailed{get;private set;}
        public int UnknownIndexUpdates{get;private set;}

        public ReplayWorld(string replayPath,NetworkSchema schema=null)
        {
            Reader=new ReplayReader(replayPath,schema);
            Codec=new EntityCodec(Reader.Schema);
            // Fail loudly instead of decoding every component section as raw bits (specs/concurrency.md).
            ComponentRegistry.For(Reader.Schema).Require();
        }

        public EntityState Entity(int index){return index>=0 && index<live.Length?live[index]:null;}
        public IEnumerable<EntityState> Live{get{foreach(var e in live)if(e!=null)yield return e;}}
        public IEnumerable<EntityState> OfType(int typeId){foreach(var e in live)if(e!=null && e.TypeId==typeId)yield return e;}

        // StateList deltas: elements with Type None are unchanged (or empty when new).
        static GameValue[] MergeStateList(GameValue[] prev,GameValue[] delta,GameValueType element)
        {
            if(delta==null)return prev;
            var r=new GameValue[delta.Length];
            for(int i=0;i<delta.Length;i++)
                r[i]=delta[i].Type!=GameValueType.None?delta[i]:(prev!=null && i<prev.Length?prev[i]:new GameValue{Type=element});
            return r;
        }

        // Nested tables: an unchanged element keeps its table; a changed element of the same type is
        // updated in place (only its present fields change); a new type starts from defaults.
        static StateTable[] MergeTables(StateTable[] prev,StateTable[] delta,GameValue[] marks)
        {
            if(delta==null)return null;
            var r=new StateTable[delta.Length];
            for(int i=0;i<delta.Length;i++){
                var p=prev!=null && i<prev.Length?prev[i]:null;
                if(marks[i].Type==GameValueType.None){r[i]=p;continue;}
                r[i]=ApplyTable(p,delta[i]);
            }
            return r;
        }
        static StateTable ApplyTable(StateTable prev,StateTable delta)
        {
            if(delta==null || delta.Schema==null)return delta;
            var t=StateTable.CreateNested(delta.Schema);
            bool same=prev!=null && prev.Schema==delta.Schema;
            for(int i=0;i<t.Values.Length;i++){
                var f=delta.Schema.Fields[i];
                if(same){t.Values[i]=prev.Values[i];t.Items[i]=prev.Items[i];t.Tables[i]=prev.Tables[i];t.Present[i]=prev.Present[i];}
                if(!delta.Present[i])continue;
                t.Present[i]=true;t.Values[i]=delta.Values[i];
                if(f.ValueType==GameValueType.StateList){
                    t.Tables[i]=MergeTables(same?prev.Tables[i]:null,delta.Tables[i],delta.Items[i]);
                    t.Items[i]=MergeStateList(same?prev.Items[i]:null,delta.Items[i],f.ElementType);
                }
                else{t.Items[i]=delta.Items[i];t.Tables[i]=delta.Tables[i];}
            }
            return t;
        }

        // Applies the replay tick by tick. The world reflects the tick when it is yielded.
        public IEnumerable<ReplayTick> Ticks()
        {
            foreach(var env in Reader.Envelopes()){
                var t=new ReplayTick{Number=env.Tick,Ms=env.Ms,Timestamp=env.Timestamp,Envelope=env};
                if(env.Error!=null)t.Errors.Add("envelope: "+env.Error);
                foreach(var rem in env.Removals){
                    var cur=live[rem.Index];
                    if(cur!=null && cur.Generation==rem.Generation){live[rem.Index]=null;}
                    else cur=null;
                    t.Removed.Add(new RemovedEntity{Record=rem,Final=cur});
                }
                t.ByRaw=new EntityEntry[env.Entries.Count];
                for(int ri=0;ri<env.Entries.Count;ri++){
                    var raw=env.Entries[ri];
                    var b=raw.Buffer();
                    bool spawn;int index,gen,wire;
                    EntityCodec.PeekHeader(ref b,out spawn,out index,out gen,out wire);
                    var cur=live[index];
                    if(!spawn && cur==null){UnknownIndexUpdates++;t.Errors.Add("update for unknown index "+index);continue;}
                    EntityEntry e;
                    try{e=Codec.Decode(raw.Buffer(),spawn?0:cur.Schema.Wire);EntriesDecoded++;}
                    catch(Exception ex){
                        EntriesFailed++;t.Errors.Add("entity "+index+": "+ex.GetBaseException().Message);
                        if(spawn)live[index]=null;
                        continue;
                    }
                    t.Entries.Add(e);t.ByRaw[ri]=e;
                    if(spawn && cur!=null && cur.Generation==e.Generation && cur.Schema==e.Schema){
                        // Spawn header repeated for a live entity (full resend): keep accumulated state.
                        if(!t.Updated.Contains(cur) && !t.Spawned.Contains(cur))t.Updated.Add(cur);
                    }
                    else if(spawn){
                        int n=e.Schema.Fields.Length;
                        cur=new EntityState{Index=index,Generation=e.Generation,Schema=e.Schema,SpawnTick=env.Tick,
                            Values=new GameValue[n],Items=new GameValue[n][],Tables=new StateTable[n][],Seen=new bool[n]};
                        for(int i=0;i<n;i++)cur.Values[i]=e.Schema.Fields[i].Default;
                        live[index]=cur;t.Spawned.Add(cur);
                    }
                    else if(!t.Updated.Contains(cur) && !t.Spawned.Contains(cur))t.Updated.Add(cur);
                    cur.LastTick=env.Tick;
                    if(e.HasFields)cur.Local=e.Local;
                    for(int i=0;i<e.Present.Length;i++)if(e.Present[i]){
                        cur.Values[i]=e.Values[i];cur.Seen[i]=true;
                        var f=e.Schema.Fields[i];
                        if(f.ValueType==GameValueType.StateList){
                            cur.Tables[i]=MergeTables(cur.Tables[i],e.Tables[i],e.Items[i]);
                            cur.Items[i]=MergeStateList(cur.Items[i],e.Items[i],f.ElementType);
                        }
                        else{cur.Items[i]=e.Items[i];cur.Tables[i]=e.Tables[i];}
                    }
                    if(e.Components!=null && e.Components.Count>0){
                        cur.Components=e.Components;
                        foreach(var c in e.Components){
                            var nm=c as NetworkMovementPayload;
                            if(nm!=null){(cur.Movement??(cur.Movement=new MovementState())).Apply(nm.HasPosition,nm.Position,nm.IsInLineOfSight,env.Tick,env.Ms);continue;}
                            var lw=c as LightweightMovementPayload;
                            if(lw!=null){(cur.Movement??(cur.Movement=new MovementState())).Apply(lw.HasPosition,lw.Position,true,env.Tick,env.Ms);continue;}
                            var mv=c as MovementPayload;
                            if(mv!=null){(cur.Movement??(cur.Movement=new MovementState())).Apply(mv.HasPosition,mv.Position,true,env.Tick,env.Ms);continue;}
                        }
                    }
                }
                yield return t;
            }
        }
    }
}
