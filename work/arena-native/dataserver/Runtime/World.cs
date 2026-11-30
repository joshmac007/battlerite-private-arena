// Generic object runtime: entities instantiated from retail types, field mutation with change
// stamps, per-client baselines and snapshot generation in the retail world-envelope format.
//
// Envelope (what ReplayReader parses; the live client accepts it wrapped as [65][uint16 bits][world]):
//   hasWorld:1 tick:ranged(0,131071) ms:ranged(0,4194303)
//   removals:ranged(0,63) x { index:ranged(0,1023) generation:ranged(0,255) hasPayload:1 [payload] }
//   entries:ranged(0,1023) x { length:ranged(0,16383) entry bytes ((length+7)/8, pad bits included) }
//
// Baselines: each client has an acknowledged state (per index: generation, version, field values
// as of the acknowledged snapshot). A snapshot carries, per entity, a spawn (full state vs data
// defaults) when the client's acknowledged state does not hold that generation, else the fields
// whose value differs from the acknowledged value. Removals are repeated until acknowledged.
// Reliable clients (the existing host's ReliableOrdered channel) acknowledge on send; unreliable
// clients call ClientView.Ack(seq) when the peer's ack arrives (retail model; see SnapshotGate).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Gameplay;

namespace DataHost
{
    public sealed class SpawnParams
    {
        public int Owner=-1;                                  // owning client id (LocalUser fields)
        public int Index=-1,Generation=-1;                    // -1: allocate
        public Dictionary<string,GameValue> Values=new Dictionary<string,GameValue>();   // create params / field overrides
        public SpawnParams Set(string name,GameValue v){Values[name]=v;return this;}
    }

    sealed class Baseline
    {
        public int Generation,Version,Frame;
        public bool Local;
        public GameValue[] Values;public GameValue[][] Items;public StateTable[][] Tables;
        public static Baseline Of(Entity e,bool local,int frame,int clientId)
        {
            GameValue[] v;GameValue[][] items;StateTable[][] tables;Dictionary<int,Override> ov;
            e.View(clientId,out v,out items,out tables,out ov);
            return new Baseline{Generation=e.Generation,Version=e.Version,Local=local,Frame=frame,
                Values=ov!=null?v:(GameValue[])v.Clone(),Items=ov!=null?items:(GameValue[][])items.Clone(),Tables=ov!=null?tables:(StateTable[][])tables.Clone()};
        }
    }

    sealed class SentEnvelope
    {
        public int Seq,Tick,Frame;
        public Baseline[] After;
        public List<RemovalRecord> Removals;
    }

    public sealed class ClientView
    {
        public readonly int Id;
        public readonly bool Reliable;
        // >0: retail redundancy model. Each entity entry is a delta against the client state as of
        // that entity's entry Redundancy sends earlier, so every change (and every spawn, and every
        // removal) rides exactly Redundancy consecutive entries/envelopes; no acks needed. Retail v410: 3.
        public readonly int Redundancy;
        internal readonly List<Baseline>[] History=new List<Baseline>[World.MaxEntities];
        internal readonly Dictionary<RemovalRecord,int> RemovalSends=new Dictionary<RemovalRecord,int>();
        public int LastSeq{get;internal set;}
        public int AckedSeq{get;internal set;}
        internal Baseline[] Acked=new Baseline[World.MaxEntities];
        internal readonly List<SentEnvelope> Pending=new List<SentEnvelope>();
        internal readonly List<RemovalRecord> Removals=new List<RemovalRecord>();
        internal ClientView(int id,bool reliable,int redundancy=0){Id=id;Reliable=reliable;Redundancy=redundancy;LastSeq=-1;AckedSeq=-1;}
        internal Baseline RedundantBaseline(Entity e)
        {
            var h=History[e.Index];
            if(h==null || h.Count<Redundancy || h[0].Generation!=e.Generation)return null;
            return h[h.Count-Redundancy];
        }

        // Forgets what this client holds for the index (any generation): the next snapshot carrying the entity
        // is a full spawn, as for a client that never saw it (forced re-spawn of a live entity).
        public void Forget(int index)
        {
            if(index<0 || index>=World.MaxEntities)return;
            History[index]=null;Acked[index]=null;
            foreach(var p in Pending)p.After[index]=null;
        }
        // A removal of this id is queued and not yet acknowledged / fully repeated.
        public bool RemovalQueued(int index,int generation){foreach(var r in Removals)if(r.Index==index && r.Generation==generation)return true;return false;}
        // Byte mode: puts the queued removals listed in order (matched by index+generation) first, in that order;
        // others keep their relative order after them. Use when another writer's removal order is authoritative.
        public void ReorderRemovals(IList<RemovalRecord> order)
        {
            var head=new List<RemovalRecord>();
            foreach(var o in order){var r=Removals.Find(x=>x.Index==o.Index && x.Generation==o.Generation && !head.Contains(x));if(r!=null)head.Add(r);}
            if(head.Count==0)return;
            var rest=Removals.Where(x=>!head.Contains(x)).ToList();
            Removals.Clear();Removals.AddRange(head);Removals.AddRange(rest);
        }
        internal bool HoldsGeneration(int index,int generation)
        {
            var h=History[index];if(h!=null && h.Count>0 && h[0].Generation==generation)return true;
            var b=Acked[index];if(b!=null && b.Generation==generation)return true;
            foreach(var p in Pending){b=p.After[index];if(b!=null && b.Generation==generation)return true;}
            return false;
        }

        public IEnumerable<int> PendingSeqs{get{foreach(var p in Pending)yield return p.Seq;}}
        public int PendingTick(int seq){foreach(var p in Pending)if(p.Seq==seq)return p.Tick;return -1;}
        // Ack by envelope tick (native clients ack the newest world tick they received): the snapshot sent for that tick becomes
        // the baseline. False when no pending snapshot carries that tick (already acked, or never sent).
        public bool AckTick(int tick)
        {
            tick&=World.TickMax;
            for(int k=Pending.Count-1;k>=0;k--)if(Pending[k].Tick==tick){Ack(Pending[k].Seq);return true;}
            return false;
        }
        // Unacknowledged snapshots kept as possible baselines; a client that stops acking keeps at most this many (oldest dropped:
        // an ack for a dropped snapshot is ignored, later acks still work).
        public int MaxPending=512;
        public int PendingCount{get{return Pending.Count;}}
        public bool Knows(Entity e)
        {
            if(Redundancy>0){var h=History[e.Index];return h!=null && h.Count>0 && h[0].Generation==e.Generation;}
            var b=Acked[e.Index];return b!=null && b.Generation==e.Generation;
        }

        // Peer acknowledged snapshot seq: it becomes the delta baseline.
        public void Ack(int seq)
        {
            if(seq<=AckedSeq)return;
            SentEnvelope hit=null;
            foreach(var p in Pending)if(p.Seq==seq)hit=p;
            if(hit==null)return;
            Acked=hit.After;AckedSeq=seq;
            foreach(var p in Pending)if(p.Seq<=seq)foreach(var r in p.Removals)Removals.Remove(r);
            Pending.RemoveAll(p=>p.Seq<=seq);
        }
        internal Baseline[] BaselineFor(int assumeAck)
        {
            if(assumeAck<0 || assumeAck<=AckedSeq)return Acked;
            foreach(var p in Pending)if(p.Seq==assumeAck)return p.After;
            return Acked;
        }
        internal IEnumerable<RemovalRecord> RemovalsFor(int assumeAck)
        {
            if(assumeAck<=AckedSeq){foreach(var r in Removals)yield return r;yield break;}
            var gone=new HashSet<RemovalRecord>();
            foreach(var p in Pending)if(p.Seq<=assumeAck)foreach(var r in p.Removals)gone.Add(r);
            foreach(var r in Removals)if(!gone.Contains(r))yield return r;
        }
    }

    public sealed class SnapshotOptions
    {
        public IList<int> Include;                  // explicit ordered entity indices (duplicates allowed); null = all changed
        public bool IncludeUnchanged;               // with Include: send listed entities even if nothing changed
        public bool DryRun;                         // compose only; no baseline/pending bookkeeping
        public int AssumeAck=-1;                    // compose against this pending snapshot's state (gate ack search)
        public int MaxRemovals=World.RemovalsMax;      // cap on this snapshot's removal records (callers splicing their own removals in)
        public Func<int,byte[]> PadFill;            // per entry position: prior buffer bytes (stale pad bits)
        public byte[] WorldPadFill;                 // prior envelope buffer bytes (stale pad bits in removal payloads / final byte)
        public bool Encode=true;
    }

    public sealed class Snapshot
    {
        public int Seq,Tick,Ms,Frame;
        public List<RemovalRecord> Removals=new List<RemovalRecord>();
        public List<EntityEntry> Entries=new List<EntityEntry>();
        public List<byte[]> EntryBytes=new List<byte[]>();
        public List<int> EntryBits=new List<int>();
        public byte[] WorldBytes;public int WorldBits;
        // Outer framing the live client accepts: byte 65, uint16 world bit count, world bits.
        public byte[] Packet()
        {
            var p=new byte[3+WorldBytes.Length];
            p[0]=65;p[1]=(byte)WorldBits;p[2]=(byte)(WorldBits>>8);
            Array.Copy(WorldBytes,0,p,3,WorldBytes.Length);
            return p;
        }
    }

    public sealed class World
    {
        public const int MaxEntities=1024,TickMax=131071,MsMax=4194303,RemovalsMax=63,EntriesMax=1023,EntryBitsMax=16383;
        public readonly NetworkSchema Schema;
        public readonly RetailCatalog Catalog;               // optional (Spawn(RetailType) needs it only for names)
        public readonly EntityCodec Codec;
        public int Frame{get;private set;}
        public int Tick,Ms;
        public double TickMs=1000.0/29.5;                     // retail v410 cadence (~33.9 ms/tick)
        public bool QuantizedValues;                          // values come from the wire (replay feed): encode at quantum midpoints
        public bool SpawnAlwaysHasFields=true;                // retail: every spawn carries the fields block
        public bool SpawnSendsEmptyLists=true;                // retail: StateList/GameValueList fields ride every spawn, even empty
        public int FirstDynamicIndex=0;
        // Exclusive upper bound for allocated indices. The native client reserves 895+ for its own
        // local objects (camera, settings, fog) and sizes per-index arrays at 1023; retail never spawns
        // above 894. Hosts talking to native clients should set this to <= 895 (see specs/spawn-parity.md).
        public int DynamicIndexEnd=MaxEntities;
        public bool DefaultComponentFlag=true;                // Entity.ComponentFlag at spawn (retail: always 1)
        // A changed field the client cannot see (LocalUser field for others, OtherUsers field for the owner) marks
        // its group dirty (retail). false: only a Touch()ed hidden field does (private host writers, which never
        // write hidden fields; needed when one World serves the owner's LocalUser data and the other recipients).
        public bool HiddenChangesMarkGroups=true;
        // Stamp held by this frame's touch marks; advances with BeginFrame and ClearTouches.
        public int TouchStamp{get;private set;}
        readonly Entity[] slots=new Entity[MaxEntities];
        readonly byte[] lastGeneration=new byte[MaxEntities];
        readonly List<ClientView> clients=new List<ClientView>();
        readonly HashSet<Entity> dirty=new HashSet<Entity>();
        readonly GenericListSystem<GameValue,GameValueType> lists=new GenericListSystem<GameValue,GameValueType>(1,16,64,1,16,false,"DataHost runtime");
        int cursor,seq;

        public World(NetworkSchema schema=null,RetailCatalog catalog=null)
        {
            Schema=schema??NetworkSchema.Default;Catalog=catalog;Codec=new EntityCodec(Schema);
        }

        public IEnumerable<Entity> Entities{get{foreach(var e in slots)if(e!=null)yield return e;}}
        public Entity this[int index]{get{return index>=0 && index<MaxEntities?slots[index]:null;}}
        public IReadOnlyCollection<ClientView> Clients{get{return clients;}}
        public IEnumerable<Entity> Dirty{get{return dirty;}}        // changed since BeginFrame
        internal void MarkDirty(Entity e){dirty.Add(e);}

        public ClientView AddClient(int id,bool reliable=true){var c=new ClientView(id,reliable);clients.Add(c);return c;}
        // Retail-style unacknowledged client: every change is carried by the entity's next `sends` entries.
        public ClientView AddRedundantClient(int id,int sends=3){var c=new ClientView(id,false,sends);clients.Add(c);return c;}
        public void RemoveClient(ClientView c){clients.Remove(c);}

        // Starts a new simulation frame (tick). Touch/ForceEntry/component payloads apply per frame.
        public void BeginFrame(){BeginFrame(Tick+1,(int)Math.Round((Tick+1)*TickMs));}
        public void BeginFrame(int tick,int ms){Frame++;TouchStamp++;Tick=tick;Ms=ms;dirty.Clear();}
        // Drops this frame's touch marks (Touch, TouchGroup, TouchElement*, ForceEntry, component payloads and
        // component flag overrides) without starting a new frame. Value changes stay. Use it between recipients
        // when each recipient's entries are described by its own touches (byte mode, one World for all).
        public void ClearTouches(){TouchStamp++;}

        // ---- spawning ----
        public Entity Spawn(RetailType type,SpawnParams p=null)
        {
            var schema=Schema.ByTypeId(type.Id);
            if(schema==null)throw new ArgumentException(type+" is not a networked type (no NetworkStructure row)");
            p=p??new SpawnParams();
            var e=Spawn(schema,p.Index,p.Generation);
            e.Type=type;e.Owner=p.Owner;
            // Data defaults (Gameplay.go.bin state values, nearest declaration wins).
            foreach(var f in schema.Fields){
                RetailState st;GameValue v;
                if(f.Name!=null && type.TryState(f.Name,out st) && ValueOps.TryParseDefault(st,f,out v) && !v.Equals(f.Default))e.Values[f.Slot]=v;
            }
            // Create params (Owner, Team, ...): supplied value, else the declared default.
            var used=new HashSet<string>();
            foreach(var cp in type.CreateParams){
                int slot=schema.SlotOf(cp.Name);
                if(slot<0)continue;
                GameValue v;
                if(p.Values.TryGetValue(cp.Name,out v)){e.SetRaw(slot,v,null,null);used.Add(cp.Name);}
                else if(cp.Value!=null && ValueOps.TryParse(cp.Value,schema.Fields[slot],out v))e.SetRaw(slot,v,null,null);
            }
            foreach(var kv in p.Values)if(!used.Contains(kv.Key))e.SetRaw(e.Slot(kv.Key),kv.Value,null,null);
            return e;
        }

        public Entity Spawn(ObjectSchema schema,int index=-1,int generation=-1)
        {
            if(index<0)index=AllocateIndex();
            if(slots[index]!=null)throw new InvalidOperationException("Index "+index+" is live ("+slots[index]+")");
            if(generation<0){generation=lastGeneration[index]+1;if(generation>255)generation=1;}
            lastGeneration[index]=(byte)generation;
            var e=new Entity{World=this,Index=index,Generation=generation,Alive=true,SpawnFrame=Frame,ComponentFlag=DefaultComponentFlag};
            e.Init(schema);
            slots[index]=e;dirty.Add(e);
            return e;
        }

        int AllocateIndex()
        {
            int end=Math.Min(DynamicIndexEnd,MaxEntities), span=end-FirstDynamicIndex;
            if(span<=0)throw new InvalidOperationException("Empty dynamic index range");
            for(int n=0;n<span;n++){
                int i=FirstDynamicIndex+(cursor+n)%span;
                if(slots[i]!=null || RemovalPending(i))continue;
                cursor=(i-FirstDynamicIndex+1)%span;
                return i;
            }
            throw new InvalidOperationException("No free entity index");
        }
        bool RemovalPending(int index){foreach(var c in clients)foreach(var r in c.Removals)if(r.Index==index)return true;return false;}

        // Removes the entity; every client that knows it (or may have received it) gets the removal
        // until it acknowledges a snapshot carrying it. payload: optional retail removal payload.
        public void Remove(Entity e,RemovalRecord payload=null)
        {
            if(e==null || !e.Alive || slots[e.Index]!=e)return;
            slots[e.Index]=null;e.Alive=false;dirty.Remove(e);
            var rec=payload??new RemovalRecord();
            rec.Index=e.Index;rec.Generation=e.Generation;
            rec.HasPayload=payload!=null && (payload.Typed || payload.Fields.Count>0 || payload.HasPayload);
            foreach(var c in clients)if(MayKnow(c,e))c.Removals.Add(rec);
        }
        // Removes the entity without any removal on the wire (index reuse: the next entity at this index is
        // sent as a spawn, which replaces the old one on the client). Clients holding this generation forget it.
        public void Discard(Entity e)
        {
            if(e==null || !e.Alive || slots[e.Index]!=e)return;
            slots[e.Index]=null;e.Alive=false;dirty.Remove(e);
            foreach(var c in clients){
                c.Removals.RemoveAll(r=>r.Index==e.Index && r.Generation==e.Generation);
                if(c.HoldsGeneration(e.Index,e.Generation))c.Forget(e.Index);
            }
        }

        // Removal of an id: the live entity when the World has it (Remove), otherwise a pass-through record
        // (an id the World never had, e.g. a writer's expiry for an object it never sent). only: queue for that
        // client alone. Clients that already have this id's removal queued are skipped.
        public void RemoveId(int index,int generation,RemovalRecord payload=null,ClientView only=null)
        {
            var e=this[index];
            if(e!=null && e.Generation==generation){Remove(e,payload);return;}
            QueueRemoval(index,generation,payload,only);
        }
        // Pass-through removal record only (never touches a live entity with that id, e.g. a removal that refers
        // to the previous object at an index re-spawned with the same generation in this frame).
        public void QueueRemoval(int index,int generation,RemovalRecord payload=null,ClientView only=null)
        {
            var rec=new RemovalRecord{Index=index,Generation=generation};
            if(payload!=null){rec.Typed=payload.Typed;rec.Wire=payload.Wire;rec.Fields.AddRange(payload.Fields);rec.HasPayload=payload.HasPayload || payload.Typed || payload.Fields.Count>0;}
            foreach(var c in clients){
                if(only!=null && c!=only)continue;
                if(!c.RemovalQueued(index,generation))c.Removals.Add(rec);
            }
        }

        // Forced re-spawn of a live entity for every client (ClientView.Forget for one client).
        public void Respawn(Entity e){if(e==null)return;foreach(var c in clients)c.Forget(e.Index);dirty.Add(e);}

        // Acked-baseline clients: an entity this client was sent (pending or acked) whose acknowledged state is behind the
        // entity (unacked spawn, or changed since the acked snapshot). Hosts that build snapshots from an explicit Include
        // list add these, so a change carried only by a lost envelope is sent again.
        public bool NeedsResend(ClientView c,Entity e)
        {
            if(c==null || e==null || c.Reliable || c.Redundancy>0)return false;
            var b=c.Acked[e.Index];
            if(b!=null && b.Generation==e.Generation)return b.Version!=e.Version;
            foreach(var p in c.Pending){var q=p.After[e.Index];if(q!=null && q.Generation==e.Generation)return true;}
            return false;
        }

        static bool MayKnow(ClientView c,Entity e)
        {
            if(c.Redundancy>0)return c.Knows(e);
            var b=c.Acked[e.Index];if(b!=null && b.Generation==e.Generation)return true;
            foreach(var p in c.Pending){b=p.After[e.Index];if(b!=null && b.Generation==e.Generation)return true;}
            return false;
        }

        // ---- snapshots ----
        public Snapshot BuildSnapshot(ClientView c,SnapshotOptions o=null)
        {
            o=o??new SnapshotOptions();
            var basis=c.BaselineFor(o.AssumeAck);
            var snap=new Snapshot{Tick=Tick&TickMax,Ms=Ms&MsMax,Frame=Frame,Seq=o.DryRun?-1:++seq};
            foreach(var r in c.RemovalsFor(o.AssumeAck)){if(snap.Removals.Count>=Math.Min(RemovalsMax,o.MaxRemovals))break;snap.Removals.Add(r);}
            // Baseline view after the removals this snapshot carries.
            var removedHere=new HashSet<int>();
            foreach(var r in snap.Removals){var b=basis[r.Index];if(b!=null && b.Generation==r.Generation)removedHere.Add(r.Index);}
            IEnumerable<Entity> order;
            if(o.Include!=null)order=o.Include.Select(i=>slots[i]).Where(e=>e!=null);
            else order=Entities.Where(e=>e.VisibleTo==null || e.VisibleTo(c));
            foreach(var e in order){
                if(snap.Entries.Count>=EntriesMax)break;
                var b=c.Redundancy>0?c.RedundantBaseline(e):removedHere.Contains(e.Index)?null:basis[e.Index];
                var entry=Compose(e,b,c,o.Include!=null && o.IncludeUnchanged);
                if(entry==null)continue;
                snap.Entries.Add(entry);
            }
            if(o.Encode)EncodeEnvelope(snap,o);
            if(!o.DryRun)Commit(c,snap,basis);
            return snap;
        }

        void Commit(ClientView c,Snapshot snap,Baseline[] basis)
        {
            if(c.Redundancy>0){
                foreach(var r in snap.Removals){
                    int n;c.RemovalSends.TryGetValue(r,out n);n++;
                    if(n>=c.Redundancy){c.RemovalSends.Remove(r);c.Removals.Remove(r);}else c.RemovalSends[r]=n;
                    var h=c.History[r.Index];if(h!=null && h.Count>0 && h[0].Generation==r.Generation)c.History[r.Index]=null;
                }
                var seen=new HashSet<int>();
                foreach(var en in snap.Entries){
                    var e=slots[en.Index];if(e==null || !seen.Add(e.Index))continue;
                    var h=c.History[e.Index];
                    if(h==null || (h.Count>0 && h[0].Generation!=e.Generation))c.History[e.Index]=h=new List<Baseline>();
                    h.Add(Baseline.Of(e,en.HasFields?en.Local:e.Owner==c.Id,Frame,c.Id));
                    if(h.Count>c.Redundancy)h.RemoveAt(0);
                }
                c.LastSeq=snap.Seq;
                return;
            }
            var after=(Baseline[])basis.Clone();
            foreach(var r in snap.Removals){var b=after[r.Index];if(b!=null && b.Generation==r.Generation)after[r.Index]=null;}
            foreach(var en in snap.Entries){var e=slots[en.Index];if(e!=null)after[e.Index]=Baseline.Of(e,en.HasFields?en.Local:e.Owner==c.Id,Frame,c.Id);}
            c.Pending.Add(new SentEnvelope{Seq=snap.Seq,Tick=snap.Tick,Frame=Frame,After=after,Removals=new List<RemovalRecord>(snap.Removals)});
            if(!c.Reliable && c.Pending.Count>c.MaxPending)c.Pending.RemoveAt(0);
            c.LastSeq=snap.Seq;
            if(c.Reliable)c.Ack(snap.Seq);
        }

        // One entity entry for client c against baseline b (null: spawn). Null when nothing to send.
        internal EntityEntry Compose(Entity e,Baseline b,ClientView c,bool sendUnchanged)
        {
            bool spawn=b==null || b.Generation!=e.Generation;
            bool local=e.Owner==c.Id;
            var s=e.Schema;
            int stamp=TouchStamp;
            bool forcedEntry=e.ForceEntryFrame==stamp,component=e.ComponentFrame==stamp;
            if(!spawn && b.Version==e.Version && !forcedEntry && !component && !sendUnchanged && !AnyTouch(e))return null;
            GameValue[] vals;GameValue[][] curItems;StateTable[][] curTables;Dictionary<int,Override> ov;
            e.View(c.Id,out vals,out curItems,out curTables,out ov);
            var entry=EntityEntry.Create(s,e.Index,spawn,e.Generation);
            entry.Local=local;entry.FromWire=QuantizedValues;
            var groupChanged=new bool[s.GroupEnds.Length];
            int begin=0;
            for(int g=0;g<s.GroupEnds.Length;g++){
                int end=s.GroupEnds[g];
                for(int i=begin;i<end;i++){
                    var f=s.Fields[i];
                    // Overridden slots: the shared change stamp does not apply (value comparison only).
                    bool differs=spawn?(!IsDefault(vals[i],curItems[i],curTables[i],f) || (SpawnSendsEmptyLists && (f.ValueType==GameValueType.StateList || f.ValueType==GameValueType.GameValueList)))
                        :((e.ChangedFrame[i]>b.Frame && (ov==null || !ov.ContainsKey(i))) || !SlotEqual(vals,curItems,curTables,b,i));
                    bool forced=e.ForcedFrame[i]==stamp;
                    if(!differs && !forced)continue;
                    if(!f.SentTo(local)){if(forced || HiddenChangesMarkGroups)groupChanged[g]=true;continue;}
                    groupChanged[g]=true;
                    GameValue[] items;StateTable[] tables;
                    Delta(f,curItems[i],curTables[i],spawn?null:b.Items[i],spawn?null:b.Tables[i],e.ElementTouchesOf(i),out items,out tables);
                    entry.Set(i,vals[i],items,tables);
                }
                if(e.HiddenGroupFrame[g]==stamp)groupChanged[g]=true;
                begin=end;
            }
            bool any=false;
            for(int g=0;g<groupChanged.Length;g++){if(groupChanged[g])any=true;entry.GroupDirty[g]=g>0 && groupChanged[g];}
            entry.HasFields=any || (spawn && SpawnAlwaysHasFields);
            entry.HasComponents=e.ComponentFlagNow;
            if(entry.HasComponents && component && e.ComponentBits>0){entry.Tail=e.ComponentPayload;entry.TailBits=e.ComponentBits;}
            if(!spawn && !entry.HasFields && !component && !forcedEntry && !sendUnchanged)return null;
            return entry;
        }

        bool AnyTouch(Entity e)
        {
            int stamp=TouchStamp;
            foreach(var x in e.ForcedFrame)if(x==stamp)return true;
            foreach(var x in e.HiddenGroupFrame)if(x==stamp)return true;
            return false;
        }

        static bool IsDefault(GameValue v,GameValue[] items,StateTable[] tables,FieldDescriptor f)
        {
            if(!v.Equals(f.Default))return false;
            if(f.ValueType==GameValueType.StateTableId)return tables==null || tables.Length==0 || tables[0]==null || tables[0].Schema==null;
            return (items==null || items.Length==0) && (tables==null || tables.Length==0);
        }
        static bool SlotEqual(GameValue[] v,GameValue[][] items,StateTable[][] tables,Baseline b,int i)
        {
            return v[i].Equals(b.Values[i]) && ValueOps.ItemsEqual(items[i],b.Items[i]) && ValueOps.TablesEqual(tables[i],b.Tables[i]);
        }

        // List/table deltas. StateList: every element, unchanged ones as Type None markers.
        // sel: element-level touches (TouchElement*): those elements / nested fields are carried even if unchanged.
        static void Delta(FieldDescriptor f,GameValue[] cur,StateTable[] curT,GameValue[] prev,StateTable[] prevT,ListTouch sel,out GameValue[] items,out StateTable[] tables)
        {
            items=null;tables=null;
            switch(f.ValueType){
                case GameValueType.GameValueList:items=cur??new GameValue[0];return;
                case GameValueType.StateTableId:
                    tables=new[]{DeltaTable(curT==null || curT.Length==0?null:curT[0],prevT==null || prevT.Length==0?null:prevT[0],sel==null?null:sel.Of(0))};return;
                case GameValueType.StateList:{
                    cur=cur??new GameValue[0];
                    bool nested=f.ElementType==GameValueType.StateTableId;
                    items=new GameValue[cur.Length];
                    if(nested)tables=new StateTable[cur.Length];
                    for(int k=0;k<cur.Length;k++){
                        bool had=prev!=null && k<prev.Length;
                        var ct=nested && curT!=null && k<curT.Length?curT[k]:null;
                        var pt=nested && had && prevT!=null && k<prevT.Length?prevT[k]:null;
                        bool changed=!had || !cur[k].Equals(prev[k]) || (nested && !ValueOps.TableEqual(ct,pt));
                        var es=sel==null?null:sel.Of(k);
                        if(!changed && es==null){items[k]=new GameValue();continue;}
                        items[k]=nested?new GameValue{Type=GameValueType.StateTableId}:cur[k];
                        if(nested)tables[k]=DeltaTable(ct,had?pt:null,es);
                    }
                    return;
                }
            }
        }

        // Nested table delta: same type as the baseline element: changed fields; otherwise every
        // non-default field. sel adds touched nested fields / group bits.
        static StateTable DeltaTable(StateTable cur,StateTable prev,TableTouch sel=null)
        {
            if(cur==null || cur.Schema==null)return StateTable.CreateNested(null);
            var s=cur.Schema;
            var t=StateTable.CreateNested(s);
            bool same=prev!=null && prev.Schema==s;
            int begin=0;
            for(int g=0;g<s.GroupEnds.Length;g++){
                int end=s.GroupEnds[g];
                for(int i=begin;i<end;i++){
                    var f=s.Fields[i];
                    bool changed=same?!ValueOps.SlotEqual(cur,prev,i):!(cur.Values[i].Equals(f.Default) && (cur.Items[i]==null || cur.Items[i].Length==0) && (cur.Tables[i]==null || cur.Tables[i].Length==0));
                    if(!changed && (sel==null || !sel.HasSlot(i)))continue;
                    if(g>0)t.GroupDirty[g]=true;
                    GameValue[] items;StateTable[] tables;
                    Delta(f,cur.Items[i],cur.Tables[i],same?prev.Items[i]:null,same?prev.Tables[i]:null,sel==null?null:sel.ListOf(i),out items,out tables);
                    t.Set(i,cur.Values[i],items,tables);
                }
                begin=end;
            }
            if(sel!=null && sel.Groups!=null)foreach(int g in sel.Groups)if(g>0 && g<t.GroupDirty.Length)t.GroupDirty[g]=true;
            return t;
        }

        // ---- encoding ----
        // One entity entry as wire bits (HasComponents=false writes the 0 flag and no component section).
        public byte[] EncodeEntry(EntityEntry e,out int bits,byte[] padFill=null)
        {
            if(!e.HasComponents){e.Tail=null;e.TailBits=0;e.Components=null;}
            var data=Codec.Encode(e,out bits,null,padFill);
            if(bits>EntryBitsMax)throw new InvalidOperationException("Entry for "+e.Index+" is "+bits+" bits (max "+EntryBitsMax+")");
            return data;
        }

        // Encodes snap's removals and entries into snap.WorldBytes / EntryBytes (Snapshot.Packet() frames it).
        // Public so callers can compose with Encode=false, adjust entries, then encode.
        public void EncodeEnvelope(Snapshot snap,SnapshotOptions o=null)
        {
            o=o??new SnapshotOptions();
            snap.EntryBytes.Clear();snap.EntryBits.Clear();
            var w=o.WorldPadFill!=null?new BitWriter(o.WorldPadFill,512):new BitWriter(512);
            w.WriteBool(true);
            w.WriteRanged(0,TickMax,snap.Tick);
            w.WriteRanged(0,MsMax,snap.Ms);
            WriteRemovals(w,snap.Removals);
            w.WriteRanged(0,EntriesMax,snap.Entries.Count);
            for(int i=0;i<snap.Entries.Count;i++){
                int bits;
                var data=EncodeEntry(snap.Entries[i],out bits,o.PadFill==null?null:o.PadFill(i));
                snap.EntryBytes.Add(data);snap.EntryBits.Add(bits);
                w.WriteRanged(0,EntryBitsMax,bits);
                w.WriteBytes(data,(bits+7)/8);
            }
            snap.WorldBits=w.Length;snap.WorldBytes=w.ToArray();
        }

        // Removal section: count, then per removal index, generation, payload flag and typed/untyped payload.
        public void WriteRemovals(BitWriter w,IList<RemovalRecord> removals)
        {
            w.WriteRanged(0,RemovalsMax,removals.Count);
            foreach(var r in removals){
                w.WriteRanged(0,1023,r.Index);w.WriteRanged(0,255,r.Generation);
                w.WriteBool(r.HasPayload);
                if(r.HasPayload)WriteRemovalPayload(w,r);
            }
        }

        // Frames a world payload as the live client accepts it: byte 65, uint16 bit count, payload.
        public static byte[] Packet(byte[] world,int worldBits)
        {
            var p=new byte[3+world.Length];
            p[0]=65;p[1]=(byte)worldBits;p[2]=(byte)(worldBits>>8);
            Array.Copy(world,0,p,3,world.Length);
            return p;
        }

        void WriteRemovalPayload(BitWriter w,RemovalRecord r)
        {
            w.WriteBool(r.Typed);
            if(r.Typed){
                w.WriteRanged(0,16383,r.Wire);
                var row=Schema.ByWire(r.Wire);
                foreach(var f in row.Fields){
                    if(f.Sync!=NetSync.All)continue;
                    var field=r.Fields.FirstOrDefault(x=>x.Hash==f.Hash);
                    w.WriteBool(field!=null);
                    if(field==null || f.ValueType==GameValueType.ModificationId)continue;
                    GenericListId? id;RetailBridge.WriteTypedValue(w,Schema,f,ListAware(field,out id),lists);Free(id);
                }
                return;
            }
            w.Write((uint)r.Fields.Count,32);
            foreach(var field in r.Fields){
                w.Write((uint)field.Hash,32);
                w.Write((uint)(byte)field.Type,8);
                GenericListId? id;RetailBridge.WriteUntypedValue(w,Schema,ListAware(field,out id),lists);Free(id);
            }
        }

        // GameValueList removal values need a live list in the serializer's list system.
        void Free(GenericListId? id){if(id.HasValue)lists.GetList(id.Value).Delete();}
        GameValue ListAware(RemovalField field,out GenericListId? listId)
        {
            listId=null;
            if(field.Type!=GameValueType.GameValueList)return field.Value;
            var items=field.Items??new GameValue[0];
            var l=lists.CreateList(null,(ushort)Math.Max(1,items.Length));
            foreach(var v in items)l.Add(v);
            if(listIdField==null)foreach(var fi in l.GetType().GetFields(Retail.All))if(fi.FieldType==typeof(GenericListId))listIdField=fi;
            var id=(GenericListId)listIdField.GetValue(l);listId=id;
            if(unionListField==null)foreach(var fi in typeof(GameValueUnion).GetFields(Retail.All))if(fi.FieldType==typeof(GenericListId))unionListField=fi;
            object u=new GameValueUnion();unionListField.SetValue(u,id);
            return new GameValue{Type=GameValueType.GameValueList,Union=(GameValueUnion)u};
        }
        static FieldInfo listIdField,unionListField;
    }
}
