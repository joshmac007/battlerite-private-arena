// DATAHOST_MODE=all: every envelope section is composed and encoded by one World for all recipients.
//
// One World with one reliable ClientView per recipient. Heroes and projectile spawns come from host state
// (HostMirror.HeroState / ShotState, as in the heroes+projectiles mode). Every other object - opening
// entities, users, children, owner ability tables and cooldowns, HUD (Arena, RoundPhase, phases, fog), effects
// and statuses, projectile Targets / redirect updates - and the removal section (with typed and untyped
// payloads) are fed into the World from the legacy writers' output: the writers are used as value producers,
// their entries are decoded and applied as World state (HostFeed), and the World then builds the entire
// envelope (baselines, spawns, deltas, list deltas, removals, framing). Old bytes are compared but only sent as
// a counted fallback when the World cannot compose an envelope (exception or unknown entity).
//
// Per-recipient differences are World projections, not separate Worlds:
//   * byte-mode touches are per recipient: each recipient's pass starts with World.ClearTouches() and touches
//     exactly what that recipient's legacy entries carried (heroes: the writer's field set, every pass);
//   * the init user-row permutation and the hero spawn's ControlledBy user slot are per-recipient values
//     (Entity.SetFor / ApplyEntryFor overrides);
//   * owner-only data (AbilityStateSystem initializer and cooldowns, Ashka vitals) is LocalUser data of the
//     entity's Owner, and only the owner's pass includes the owner-only entries.
using System;
using System.Collections.Generic;
using System.Linq;
using Gameplay;
using StunNetwork;

namespace DataHost.Host
{
    sealed class HostAll
    {
        readonly Action<string> log;
        readonly NetworkSchema schema;
        readonly EntityCodec decoder;
        World W;ClientView[] C;HostFeed feed;
        readonly Dictionary<int,Entity> heroes=new Dictionary<int,Entity>();
        readonly HashSet<int> shots=new HashSet<int>();
        IList<HostMirror.HeroState> heroState=new HostMirror.HeroState[0];
        IList<HostMirror.ShotState> shotState=new HostMirror.ShotState[0];
        bool seeded;
        int frameTick=-1,lines;
        public long Envelopes,Identical,Fallbacks,Entries,EntriesIdentical,UnknownUpdates,UnknownRemovals;
        public readonly Dictionary<string,long[]> ByType=new Dictionary<string,long[]>();
        public readonly Dictionary<string,long> Fail=new Dictionary<string,long>();
        public World World{get{return W;}}
        // Entities a caller changed outside the legacy feed this frame, per recipient (sim mode: the owner HUD child).
        public readonly Dictionary<int,List<int>> ExtraInclude=new Dictionary<int,List<int>>();
        // Acked-baseline snapshots (sim mode, unreliable delivery): each recipient's baseline is the snapshot it acknowledged
        // (ClientView.AckTick from the client's newest world tick); entities whose acknowledged state is behind are added to the
        // recipient's include list, so a change carried only by a lost envelope is sent again.
        public bool AckedClients;
        public long Resent,AcksApplied,AcksUnmatched;
        public void AckTick(int r,int tick){if(C==null || r<0 || r>=C.Length)return;if(C[r].AckTick(tick))AcksApplied++;else AcksUnmatched++;}
        public int Pending(int r){return C==null || r<0 || r>=C.Length?0:C[r].PendingCount;}

        public HostAll(Action<string> logLine,NetworkSchema s)
        {
            log=logLine??(x=>{});schema=s;decoder=new EntityCodec(s){DecodeComponents=false};
        }

        void Ensure(int n)
        {
            if(W!=null)return;
            W=new World(schema){QuantizedValues=true,SpawnSendsEmptyLists=false,HiddenChangesMarkGroups=false};
            C=new ClientView[n];
            for(int i=0;i<n;i++)C[i]=W.AddClient(i,!AckedClients);
            feed=new HostFeed(W);
        }

        // Opening world packets (generated or recorded opening, ticks up to 300): the clients already hold these
        // entities; feed them so later updates/removals have a baseline. Nothing is sent.
        public void Seed(int n,IEnumerable<Tuple<byte[],int>> packets)
        {
            Ensure(n);
            if(seeded)return;seeded=true;
            foreach(var p in packets){
                if(p.Item1.Length<4 || p.Item1[0]!=65 || (p.Item1[3]&1)==0)continue;
                EnvelopeParts parts;
                try{parts=HostEnvelope.Parse(p.Item1,p.Item2,schema);}catch(Exception ex){Count("seed parse: "+ex.GetBaseException().Message);continue;}
                W.BeginFrame(parts.Tick,parts.Ms);
                for(int r=0;r<C.Length;r++){
                    W.ClearTouches();
                    foreach(var rem in parts.Removals)W.RemoveId(rem.Index,rem.Generation,rem,C[r]);
                    C[r].ReorderRemovals(parts.Removals);
                    var include=new List<int>();
                    for(int k=0;k<parts.Entries.Count;k++){
                        var en=DecodeFor(parts,k);
                        if(en==null){Count("seed: undecodable entry "+parts.EntryIndex[k]);continue;}
                        if(feed.Feed(C[r],en)!=null)include.Add(en.Index);
                    }
                    var seedSnap=W.BuildSnapshot(C[r],new SnapshotOptions{Include=include,IncludeUnchanged=true,Encode=false});
                    if(!C[r].Reliable)C[r].Ack(seedSnap.Seq);   // the opening went reliable: the client holds it
                }
            }
        }

        EntityEntry DecodeFor(EnvelopeParts parts,int k)
        {
            int idx=parts.EntryIndex[k];
            int wire=0;
            if(!parts.EntrySpawn[k]){var e=W[idx];if(e==null)return null;wire=e.Schema.Wire;}
            return decoder.Decode(new NetBufferIn(parts.Entries[k],parts.EntryBits[k],0),wire);
        }

        // Host state for this tick: hero / projectile spawns and values (touches are applied per recipient).
        public void BeginTick(int tick,int ms,bool init,int n,IList<HostMirror.HeroState> heroRows,IList<HostMirror.ShotState> shotRows)
        {
            Ensure(n);
            frameTick=tick;
            W.BeginFrame(tick,ms);
            heroState=heroRows??new HostMirror.HeroState[0];shotState=shotRows??new HostMirror.ShotState[0];
            foreach(var h in heroState){
                Entity e;
                if(!heroes.TryGetValue(h.Index,out e)){
                    if(!init)continue;
                    var s=schema.ByTypeId(h.TypeId);
                    var old=W[h.Index];if(old!=null)W.Discard(old);
                    e=W.Spawn(s,h.Index,h.Generation);e.ComponentFlag=true;heroes[h.Index]=e;
                }
                e.Owner=h.Owner;
                foreach(var kv in h.Fields){int slot=e.Schema.SlotOf(kv.Key);if(slot>=0)e.Set(slot,kv.Value);}
            }
            shots.Clear();
            foreach(var p in shotState){
                var s=schema.ByTypeId(p.TypeId);if(s==null)continue;
                var old=W[p.Index];if(old!=null)W.Discard(old);
                var e=W.Spawn(s,p.Index,p.Generation);e.ComponentFlag=false;
                foreach(var kv in p.Fields){int slot=s.SlotOf(kv.Key);if(slot>=0)e.Set(slot,kv.Value);}
                foreach(var kv in p.Lists){int slot=s.SlotOf(kv.Key);if(slot>=0)e.SetItems(slot,kv.Value,null);}
                shots.Add(p.Index);
            }
        }

        // Byte mode for host-state objects: the legacy writer's field set, touched in every recipient's pass.
        void TouchHostState()
        {
            foreach(var h in heroState){
                Entity e;if(!heroes.TryGetValue(h.Index,out e))continue;
                foreach(var kv in h.Fields){int slot=e.Schema.SlotOf(kv.Key);if(slot>=0)e.Touch(slot);}
                e.SetComponentPayload(HostMirror.MovementBits(h.Position),66);
            }
            foreach(var p in shotState){
                var e=W[p.Index];if(e==null || !shots.Contains(p.Index))continue;
                foreach(var kv in p.Fields){int slot=e.Schema.SlotOf(kv.Key);if(slot>=0)e.Touch(slot);}
                foreach(var kv in p.Lists){int slot=e.Schema.SlotOf(kv.Key);if(slot>=0)e.Touch(slot);}
            }
        }

        // Returns the World's packet for this recipient (or the legacy packet as a counted fallback).
        public byte[] Envelope(int r,bool init,byte[] data,bool send)
        {
            var c=C[r];
            var parts=HostEnvelope.Parse(data,data.Length*8,schema);
            if(parts.Tick!=frameTick)throw new InvalidOperationException("envelope tick "+parts.Tick+" vs "+frameTick);
            bool fallback=false;
            W.ClearTouches();
            TouchHostState();
            // Removals (legacy order), payloads kept as World removal records.
            foreach(var rem in parts.Removals){
                var e=W[rem.Index];
                if((e==null || e.Generation!=rem.Generation) && !c.RemovalQueued(rem.Index,rem.Generation)){
                    UnknownRemovals++;Count("removal of never-sent id "+rem.Index+"/"+rem.Generation+" (passed through)");
                }
                // A removal ahead of a same-id spawn that an earlier recipient's pass already applied refers to the
                // previous object: pass it through instead of removing the new entity.
                if(e!=null && e.Generation==rem.Generation && e.SpawnFrame==W.Frame && r>0)W.QueueRemoval(rem.Index,rem.Generation,rem,c);
                else W.RemoveId(rem.Index,rem.Generation,rem,c);
            }
            c.ReorderRemovals(parts.Removals);           // legacy order (an earlier recipient's pass queued the shared ones)
            var include=new List<int>();
            for(int k=0;k<parts.Entries.Count;k++){
                int idx=parts.EntryIndex[k];
                Entity hero;
                if(heroes.TryGetValue(idx,out hero)){
                    if(init && parts.EntrySpawn[k]){
                        // ControlledBy (recipient-relative user slot): decoded from the old init entry and kept as this
                        // recipient's projected value (no UserId constructor bridge; value is a StunNetwork.UserId GameValue).
                        int slot=hero.Schema.SlotOf("ControlledBy");
                        var l=decoder.Decode(new NetBufferIn(parts.Entries[k],parts.EntryBits[k],0));
                        if(slot>=0 && l.Present[slot]){hero.SetFor(r,slot,l.Values[slot]);hero.Touch(slot);}
                    }
                    include.Add(idx);continue;
                }
                if(shots.Contains(idx) && parts.EntrySpawn[k]){include.Add(idx);continue;}
                EntityEntry en;
                try{en=DecodeFor(parts,k);}catch(Exception ex){en=null;Count("decode: "+ex.GetBaseException().Message);}
                if(en==null){UnknownUpdates++;fallback=true;Count("update for unknown entity "+idx);continue;}
                if(init && Wardrobe.Count>0)ApplyWardrobe(en);
                var ent=feed.Feed(c,en);
                if(ent==null){UnknownUpdates++;fallback=true;continue;}
                include.Add(idx);
            }
            List<int> extra;
            if(ExtraInclude.TryGetValue(r,out extra)){foreach(int idx in extra)if(W[idx]!=null && !include.Contains(idx))include.Add(idx);ExtraInclude.Remove(r);}
            if(AckedClients && !c.Reliable){
                var have=new HashSet<int>(include);
                foreach(var e in W.Entities)if(!have.Contains(e.Index) && W.NeedsResend(c,e)){include.Add(e.Index);Resent++;}
            }
            var snap=W.BuildSnapshot(c,new SnapshotOptions{Include=include,IncludeUnchanged=true});
            var packet=snap.Packet();
            // Compare.
            Envelopes++;
            int diff=HostEnvelope.FirstDiff(parts.World,parts.WorldBits,snap.WorldBytes,snap.WorldBits);
            if(diff<0)Identical++;
            for(int k=0;k<parts.Entries.Count;k++){
                string type=TypeName(parts.EntryIndex[k]);
                long[] cnt;if(!ByType.TryGetValue(type,out cnt))ByType[type]=cnt=new long[2];
                cnt[0]++;Entries++;
                bool same=k<snap.EntryBytes.Count && snap.EntryBits[k]==parts.EntryBits[k] && HostEnvelope.FirstDiff(parts.Entries[k],parts.EntryBits[k],snap.EntryBytes[k],snap.EntryBits[k])<0;
                if(same){cnt[1]++;EntriesIdentical++;}
                else if(lines<3000){lines++;log("{\"event\":\"all-entry-mismatch\",\"tick\":"+parts.Tick+",\"recipient\":"+r+",\"entity\":"+parts.EntryIndex[k]+",\"type\":"+HostMirror.Json(type)+
                    ",\"legacyBits\":"+parts.EntryBits[k]+",\"worldBits\":"+(k<snap.EntryBits.Count?snap.EntryBits[k]:-1)+",\"firstDiff\":"+(k<snap.EntryBytes.Count?HostEnvelope.FirstDiff(parts.Entries[k],parts.EntryBits[k],snap.EntryBytes[k],snap.EntryBits[k]):-1)+"}");}
            }
            if(diff>=0 && lines<3000){lines++;log("{\"event\":\"all-envelope-mismatch\",\"tick\":"+parts.Tick+",\"recipient\":"+r+",\"init\":"+(init?"true":"false")+
                ",\"legacyBits\":"+parts.WorldBits+",\"worldBits\":"+snap.WorldBits+",\"firstDiff\":"+diff+",\"removals\":"+parts.Removals.Count+"/"+snap.Removals.Count+",\"entries\":"+parts.Entries.Count+"/"+snap.Entries.Count+"}");}
            if(!send)return data;
            if(fallback){Fallbacks++;return data;}
            return packet;
        }

        // Default cosmetics of data-roster seats (HostRoster.DataSeats): champion type -> {VictoryPose, Weapon, Outfit} type ids. The
        // legacy init writes each user row with ArenaBattleFrames.WardrobeFor(placeholder champion); a user row whose character type
        // (slot 15, the hero's real wire type) is a data champion gets the derived retail default set in slots 12 / 16 / 18 instead.
        public static readonly Dictionary<int,int[]> Wardrobe=new Dictionary<int,int[]>();
        public long WardrobeRows;
        static readonly int[] WardrobeSlots={12,16,18};
        void ApplyWardrobe(EntityEntry en)
        {
            if(en.Schema==null || en.Schema.Name!="UserGameData" || en.Values.Length<=18 || !en.Present[15])return;
            int ch;try{ch=((Gameplay.GameObjects.GameObjectTypeId)en.Values[15]).Id;}catch{return;}
            int[] w;if(!Wardrobe.TryGetValue(ch,out w))return;
            for(int k=0;k<3;k++){
                int slot=WardrobeSlots[k];var v=GameValue.Create<Gameplay.GameObjects.GameObjectTypeId>(new Gameplay.GameObjects.GameObjectTypeId(w[k]));
                var ft=en.Schema.Fields[slot].ValueType;if(v.Type!=ft && !v.TryConvertTo(ft))continue;
                en.Values[slot]=v;en.Present[slot]=true;
            }
            WardrobeRows++;
        }

        string TypeName(int idx){var e=W[idx];return e==null?"(removed) "+idx:(e.Schema.Name??e.Schema.TypeId.ToString());}
        void Count(string k){long n;Fail.TryGetValue(k,out n);Fail[k]=n+1;}

        public string SummaryJson()
        {
            return "\"all\":{\"worlds\":1,\"ackedClients\":"+(AckedClients?"true":"false")+",\"resentEntries\":"+Resent+",\"acksApplied\":"+AcksApplied+",\"acksUnmatched\":"+AcksUnmatched+",\"wardrobeRows\":"+WardrobeRows+",\"envelopes\":"+Envelopes+",\"envelopesIdentical\":"+Identical+",\"legacyFallbacks\":"+Fallbacks+",\"entries\":"+Entries+",\"entriesIdentical\":"+EntriesIdentical+
                ",\"unknownUpdates\":"+UnknownUpdates+",\"unknownRemovals\":"+UnknownRemovals+
                ",\"byType\":{"+string.Join(",",ByType.OrderByDescending(k=>k.Value[0]).Select(k=>HostMirror.Json(k.Key)+":{\"compared\":"+k.Value[0]+",\"identical\":"+k.Value[1]+"}"))+"}"+
                ",\"notes\":{"+string.Join(",",Fail.OrderByDescending(k=>k.Value).Take(30).Select(k=>HostMirror.Json(k.Key)+":"+k.Value))+"}}";
        }
    }
}
