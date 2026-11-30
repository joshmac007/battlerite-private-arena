// DATAHOST_MODE=sim (stage c): DataHost.Sim.MatchSim owns champions, casts, objects, buffs, vitals and movement.
//
// The old host keeps transport, lobby/opening, input decoding, the round/match rules (ArenaMatch, swapped onto a
// sim-backed IArenaRoundWorld by DataHostHook) and the HUD/users/children writers. Envelope per recipient:
//   1. the legacy envelope minus every legacy combat object (effect ring 500..879: entries and removals);
//   2. HostAll (one World) composes it, with the hero rows taken from the sim champions' synced fields;
//   3. the MatchSim World's own snapshot for that recipient (every sim object, its removals) is spliced in.
// Heroes keep the host's entity ids (200, 210, ...): the sim's champion entities are re-homed there, so sim objects'
// Owner/Target ids point at the heroes the clients know. Sim objects allocate from index 500 (the legacy effect ring,
// unused in this mode).
using System;
using System.Collections.Generic;
using System.Linq;
using DataHost.Sim;
using Gameplay;
using MathCore;

namespace DataHost.Host
{
    sealed partial class HostSim
    {
        public const int RingFirst=500,RingEnd=880;
        public readonly MatchSim Sim;
        readonly NetworkSchema schema;
        ClientView[] clients;
        readonly Dictionary<int,int> heroIndex=new Dictionary<int,int>();   // seat -> host entity index
        readonly Action<string> log;
        public long Steps,Spliced,SimEntries,SimRemovals,Dropped,HudRows,Refused;
        public const int ClientReservedFirst=895;
        static readonly Vector2[] ShardSites={new Vector2(-9.39f,3.39f),new Vector2(9.21f,-3.30f)};
        const int ShardDelayMs=25000,ArenaPickSeconds=20,ArenaPreRoundSeconds=8;
        readonly List<PickupSite> shards=new List<PickupSite>();
        int seats;
        public readonly Dictionary<string,long> Events=new Dictionary<string,long>();
        public string Kits;

        // Acked-baseline snapshots (see HostAll.AckedClients): sim objects are composed against each recipient's acknowledged snapshot.
        public bool AckedClients;public long AcksApplied,AcksUnmatched;
        public void AckTick(int r,int tick){if(clients==null || r<0 || r>=clients.Length)return;if(clients[r].AckTick(tick))AcksApplied++;else AcksUnmatched++;}
        public int Pending(int r){return clients==null || r<0 || r>=clients.Length?0:clients[r].PendingCount;}

        public HostSim(NetworkSchema s,string retailRoot,Action<string> logLine)
        {
            schema=s;log=logLine??(x=>{});
            var data=new SimData(new SimConfig{GameRoot=retailRoot},null,s);
            Kits=string.Join(", ",data.Kits.Select(k=>k.Key+": "+k.Value));
            Sim=new MatchSim(data);
            timeBeginPeriod(1);                     // 1 ms timer: the host loop's Sleep(1) is ~15.6 ms otherwise (feel.md item 2)
            Sim.World.FirstDynamicIndex=RingFirst;
            Sim.World.DynamicIndexEnd=RingEnd;      // native clients reserve 895+ for local objects (specs/spawn-parity.md)
        }

        [System.Runtime.InteropServices.DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        void Ensure(int n)
        {
            if(clients!=null)return;
            clients=new ClientView[n];
            for(int i=0;i<n;i++)clients[i]=Sim.World.AddClient(i,!AckedClients);
        }

        // Round 1: champions from the lobby loadout at the host's spawn points and entity ids.
        public void Seed(int tick,int ms,int n,int[] types,int[] teams,Vector2[] spawns,int[][] rites,int[] entityIndex)
        {
            Ensure(n);
            Sim.BeginFrame(tick,ms);
            seats=n;seedTypes=types;seedTeams=teams;seedIndex=entityIndex;
            for(int seat=0;seat<n;seat++){
                var seatRites=rites[seat];
                if(seat==0 && DrillMode){var sr=SessionRites();if(sr!=null)seatRites=sr;}   // drill session loadout
                var c=Sim.AddChampion(seat,types[seat],teams[seat],spawns[seat],seatRites);
                // Re-home the champion entity to the host's id (no wire removal for the allocated one).
                var old=c.Net;Sim.World.Discard(old);
                c.Net=Sim.World.Spawn(c.Type,new SpawnParams{Owner=seat,Index=entityIndex[seat],Generation=1});
                MatchSim.Put(c.Net,"Team",teams[seat]);MatchSim.Put(c.Net,"SpawnPosition",spawns[seat]);
                heroIndex[seat]=entityIndex[seat];
            }
            // Spawn gates: the SpawnBlock polygons between the spawns and the arena centre are open during rounds
            // (MatchGate rule: polygons live champions stand in). The host gates inputs before the fight starts.
            var pts=new List<Vector2>();
            for(int seat=0;seat<n;seat++)for(int k=0;k<=40;k++){float t=k/40f;pts.Add(new Vector2(spawns[seat].X*(1-t),spawns[seat].Y*(1-t)));}
            for(float x=6;x<=24;x+=0.5f)for(float y=-4;y<=4;y+=0.5f){pts.Add(new Vector2(x,y));pts.Add(new Vector2(-x,y));}
            var gates=Sim.Data.Map.PolygonsContaining(pts,DataHost.Components.MapGeometry.SpawnBlock,0f).ToList();
            foreach(var g in gates){Sim.Data.Map.DisableGeometry(g);Sim.Data.MoveMap.DisableGeometry(g);}
            // Health shard sites of Mount Araz (map data; MatchGate clusters the recorded v410 pickups into these two pads).
            foreach(var site in ShardSites)shards.Add(Sim.AddPickupSite(site,null,ms+10000+ShardDelayMs));
            log("{\"event\":\"sim-gates\",\"opened\":\""+string.Join(",",gates)+"\"}");
            log("{\"event\":\"sim-seed\",\"tick\":"+tick+",\"champions\":"+n+",\"kits\":"+HostMirror.Json(Kits)+"}");
        }

        // Later rounds: in-place reset (MatchSim has no round API yet; see the report's gap list).
        public void ResetRound(int round,int tick,int ms,Vector2[] spawns)
        {
            Sim.BeginFrame(tick,ms);
            foreach(var site in shards)site.AvailableAtMs=ms+(ArenaPickSeconds+ArenaPreRoundSeconds)*1000+ShardDelayMs;   // next fight start + spawner delay
            foreach(var o in Sim.Objects){o.Dead=true;if(o.Net!=null && o.Net.Alive)Sim.World.Remove(o.Net);}
            Sim.Objects.Clear();
            foreach(var c in Sim.Champions){
                var events=new List<DataHost.Effects.BuffEvent>();
                Sim.Buffs.RemoveAllOn(c,DataHost.Effects.RemoveReason.External,events);
                c.Cast.Interrupt(tick,"round");
                c.Position=c.PrevPosition=spawns[c.Seat];c.Walk.Position=spawns[c.Seat];c.Walk.Velocity=new Vector2(0,0);
                c.V=new DataHost.Vitals.Vitals(DataHost.Vitals.VitalsConfig.FromRetail(c.Type));
                c.Dead=false;
                c.Stats.Flag(DataHost.Effects.StatNames.IsDead).Base=DataHost.Effects.ModValue.Bool(false);
                if(c.Cast.Charged!=null)c.Cast.SetChargedReady(tick,true);
            }
            log("{\"event\":\"sim-round-reset\",\"round\":"+round+",\"tick\":"+tick+"}");
        }

        // Per-tick cost profile (Stopwatch ticks -> ms): mean / max / count over 10, 20 and 50 ms per stage, logged in the summary.
        readonly Dictionary<string,double[]> prof=new Dictionary<string,double[]>();
        readonly Dictionary<string,double> tickStage=new Dictionary<string,double>();
        public void Profile(string stage,long swTicks)
        {
            double ms=swTicks*1000.0/System.Diagnostics.Stopwatch.Frequency;
            double[] p;if(!prof.TryGetValue(stage,out p))prof[stage]=p=new double[6];
            p[0]+=ms;p[1]++;if(ms>p[2])p[2]=ms;if(ms>10)p[3]++;if(ms>20)p[4]++;if(ms>50)p[5]++;
            double cur;tickStage.TryGetValue(stage,out cur);tickStage[stage]=cur+ms;
        }
        // Whole host tick (DataClock -> the last recipient's envelope: legacy room step, sim step, every recipient's composition).
        // Ticks over SpikeMs are logged with the stage split and the GC collections that ran inside them (snapshot bursts, feel.md item 2).
        readonly System.Diagnostics.Stopwatch tickWatch=new System.Diagnostics.Stopwatch();
        int tickNo,spikeLines;readonly int[] gcAtBegin=new int[3];
        const double SpikeMs=15;
        public void TickBegin(int tick)
        {
            tickNo=tick;tickStage.Clear();
            for(int g=0;g<3;g++)gcAtBegin[g]=GC.CollectionCount(g);
            tickWatch.Restart();
        }
        public void TickEnd()
        {
            if(!tickWatch.IsRunning)return;
            tickWatch.Stop();
            Profile("tick",tickWatch.ElapsedTicks);
            double ms=tickWatch.ElapsedTicks*1000.0/System.Diagnostics.Stopwatch.Frequency;
            if(ms>SpikeMs && spikeLines<400){
                spikeLines++;
                double rest=ms;foreach(var k in tickStage)if(k.Key!="tick")rest-=k.Value;
                tickStage["other"]=rest;   // legacy room step, legacy envelope writers, waits (CPU contention with the clients)
                log("{\"event\":\"tick-spike\",\"tick\":"+tickNo+",\"ms\":"+Math.Round(ms,2)+",\"gc\":["+(GC.CollectionCount(0)-gcAtBegin[0])+","+(GC.CollectionCount(1)-gcAtBegin[1])+","+(GC.CollectionCount(2)-gcAtBegin[2])+"]"+
                    ",\"stages\":{"+string.Join(",",tickStage.Select(k=>HostMirror.Json(k.Key)+":"+Math.Round(k.Value,2)))+"}}");
            }
        }

        // Start-up warm-up (snapshot bursts, feel.md item 2): JIT-compile every method of the DataHost libraries, the kits and the
        // host before the first client joins (a first-use JIT of a kit or cast path cost 20-80 ms inside a tick), and ask the GC to
        // avoid blocking full collections while the match runs (DATAHOST_WARMUP=0 turns both off).
        public string WarmUpReport="";
        public void WarmUp()
        {
            if(Environment.GetEnvironmentVariable("DATAHOST_WARMUP")=="0"){WarmUpReport="off";return;}
            var sw=System.Diagnostics.Stopwatch.StartNew();int methods=0,failed=0;
            var asms=AppDomain.CurrentDomain.GetAssemblies().Where(a=>{var n=a.GetName().Name;return n.StartsWith("DataHost",StringComparison.Ordinal) || n=="MixedArenaHost";}).ToList();
            const System.Reflection.BindingFlags all=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.DeclaredOnly;
            foreach(var a in asms){
                Type[] types;try{types=a.GetTypes();}catch(System.Reflection.ReflectionTypeLoadException ex){types=ex.Types.Where(t=>t!=null).ToArray();}
                foreach(var t in types){
                    if(t.ContainsGenericParameters)continue;
                    foreach(var m in t.GetMethods(all).Cast<System.Reflection.MethodBase>().Concat(t.GetConstructors(all))){
                        if(m.IsAbstract || m.ContainsGenericParameters || (m.MethodImplementationFlags&System.Reflection.MethodImplAttributes.InternalCall)!=0)continue;
                        try{System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle);methods++;}catch{failed++;}
                    }
                }
            }
            System.Runtime.GCSettings.LatencyMode=System.Runtime.GCLatencyMode.SustainedLowLatency;
            // The live harness runs four game clients on the same machine; at normal priority the host thread loses its time slice
            // to them mid-tick (spikes with no GC and no stage cost). A dedicated server has the box to itself; here the host asks
            // the scheduler for it (DATAHOST_PRIORITY=0 keeps normal priority).
            string prio="normal";
            if(Environment.GetEnvironmentVariable("DATAHOST_PRIORITY")!="0"){
                try{System.Diagnostics.Process.GetCurrentProcess().PriorityClass=System.Diagnostics.ProcessPriorityClass.High;System.Threading.Thread.CurrentThread.Priority=System.Threading.ThreadPriority.Highest;prio="high";}catch(Exception ex){prio="failed: "+ex.Message;}
            }
            WarmUpReport=methods+" methods JIT-compiled in "+sw.ElapsedMilliseconds+" ms ("+failed+" failed, "+asms.Count+" assemblies); GC "+System.Runtime.GCSettings.LatencyMode+(System.Runtime.GCSettings.IsServerGC?" server":" workstation")+"; priority "+prio;
            log("{\"event\":\"sim-warmup\",\"report\":"+HostMirror.Json(WarmUpReport)+"}");
        }
        public void Step(int tick,int ms,IDictionary<int,SeatInput> inputs)
        {
            var sw=System.Diagnostics.Stopwatch.StartNew();
            Sim.Step(tick,ms,inputs);Steps++;
            Profile("simStep",sw.ElapsedTicks);
            foreach(var e in Sim.Events){
                // ServerInterruptCounter (retail v410, Thorn 261124-055058 t3736 / 060238 t2900, t4874): when the server interrupts
                // a cast (stun, knockback) or refuses a cast the client predicted, it sets ServerInterruptCounter to that cast's
                // client counter (LastClientCastCounter); the client then cancels its own prediction of that cast (#JY.#yY).
                if(ClientCounter!=null && e.Seat>=0 && e.Seat<sic.Length && ClientCounter[e.Seat]>0){
                    if(e.Kind==SimEventKind.Interrupted && e.Note!="round")sic[e.Seat]=ClientCounter[e.Seat];
                    else if(e.Kind==SimEventKind.Rejected && counterPressTick[e.Seat]==tick)sic[e.Seat]=ClientCounter[e.Seat];
                }
                string k=e.Kind+(e.Kind==SimEventKind.Rejected || e.Kind==SimEventKind.Interrupted?":"+e.Note:"");
                long v;Events.TryGetValue(k,out v);Events[k]=v+1;
                if(e.Kind==SimEventKind.Death || e.Kind==SimEventKind.CastStarted || e.Kind==SimEventKind.Released || e.Kind==SimEventKind.Hit || (DrillMode && (e.Kind==SimEventKind.Rejected || e.Kind==SimEventKind.Interrupted)))
                    log("{\"event\":\"sim\",\"tick\":"+tick+",\"e\":"+HostMirror.Json(e.ToString())+"}");
            }
        }

        public int[] ClientCounter;readonly int[] sic=new int[8];readonly int[] counterPressTick=Enumerable.Repeat(-1,8).ToArray();
        public void NoteCounterPress(int seat,int tick){if(seat>=0 && seat<counterPressTick.Length)counterPressTick[seat]=tick;}
        public void AlignCastCount(int seat,int n){var c=Sim.Champion(seat);if(c!=null && n>=0 && c.Cast.Current==null)c.Cast.SetCastCount(n);}
        public void AcknowledgeCommands(int seat,float end){var c=Sim.Champion(seat);if(c!=null && end>c.Walk.LastCommandTime)c.Walk.LastCommandTime=end;}
        public bool Alive(int seat){var c=Sim.Champion(seat);return c!=null && !c.Dead;}
        public Vector2 Position(int seat){var c=Sim.Champion(seat);return c==null?new Vector2(0,0):c.Position;}
        public void VortexDamage(int seat,int amount)
        {
            var c=Sim.Champion(seat);if(c==null || c.Dead)return;
            c.V.TakeDamage(amount,DataHost.Vitals.DamageKind.Direct,Sim.NowMs/1000.0,null,1124727148);
        }

        static readonly string[] HeroFields={"Health","Energy","Shield","MaxRecoveryHealth","IsDead","TimeOfDeath","MovementSpeed","IsMovementImpaired","IsMovementControlled",
            "IsTravelling","IsImmaterial","IsUnHitable","IsCasting","IsPostCasting","CastingAbilityIsCasting","CastingAbilityIsPostCasting","CastingAbilityIndex","CastingAbilityType",
            "CastingAbilityCastTime","CastingAbilityPostCastTime","AbilityCastCount","Rage","ChannelObject","ChannelPercent","IsInterrupted","IsRotationImpaired"};

        // Hero row from the sim champion's synced fields (MatchSim.WriteNetwork already wrote them this tick).
        public void FillHero(HostMirror.HeroState h)
        {
            var c=Sim.Champion(h.Seat);if(c==null || c.Net==null)return;
            foreach(var name in HeroFields)if(name!="CastingAbilityIndex" && c.Net.Has(name))h.Add(name,c.Net.Get(name));
            // CastingAbilityIndex on the wire is the casting ability's row in the hero's AbilityStateSystem Abilities table,
            // -1 when idle (retail v410: Thorn idle -1, RootClaw 0, RootClawSecond 1, DireThorns 6 ...). The sim's own field is
            // the 1-based slot (0 = none). The client reads the casting row from this index (#Sk.#mk -> Abilities[index]) for
            // its cast progression, interrupt reconciliation and cast check; a slot number there pointed it at an unrelated row
            // (idle 0 = row 0 'casting', Ashka Q slot 4 = IFireAbility).
            if(c.Net.Has("CastingAbilityIndex")){
                int type=0;try{if(c.Net.Has("CastingAbilityType"))type=((Gameplay.GameObjects.GameObjectTypeId)c.Net.Get("CastingAbilityType")).Id;}catch{}
                h.Add("CastingAbilityIndex",GameValue.Create<int>(type!=0?AbilityRow(c.Seat,type):-1));
            }
            if(c.Net.Has("ServerInterruptCounter") || ClientCounter!=null)h.Add("ServerInterruptCounter",GameValue.Create<int>(h.Seat<sic.Length?sic[h.Seat]:0));
            // Client-command reconciliation anchors from the locomotion state (feel.md item 1).
            h.Add("LastCommandTime",GameValue.Create<float>(c.Walk.LastCommandTime));
            h.Add("Velocity",GameValue.Create<Vector2>(c.Walk.Velocity));
            h.Add("InputDirection",GameValue.Create<Vector2>(c.Walk.InputDirection));
            h.Add("Acceleration",GameValue.Create<float>(c.Walk.Acceleration));
            h.Add("Friction",GameValue.Create<float>(c.Walk.Friction));
            h.Position=c.Position;
        }

        // 1. Legacy envelope without legacy combat objects.
        public byte[] FilterLegacy(byte[] data,World hostWorld)
        {
            var p=HostEnvelope.Parse(data,data.Length*8,schema);
            var rem=p.Removals.Where(r=>r.Index<RingFirst || r.Index>=RingEnd).ToList();
            var entries=new List<byte[]>();var bits=new List<int>();
            for(int k=0;k<p.Entries.Count;k++){
                int idx=p.EntryIndex[k];
                if(idx>=RingFirst && idx<RingEnd){Dropped++;continue;}
                if(OwnerHud && !p.EntrySpawn[k] && idx>=300 && idx<300+3*seats && (idx-300)%3==0){Dropped++;continue;}   // legacy owner cooldowns: the sim's AbilitySystem drives the HUD
                entries.Add(p.Entries[k]);bits.Add(p.EntryBits[k]);
            }
            Dropped+=p.Removals.Count-rem.Count;
            return HostEnvelope.Packet(p.Tick,p.Ms,w=>hostWorld.WriteRemovals(w,rem),entries,bits);
        }

        // 3. Splice the sim World's snapshot for recipient r into the host World's packet.
        public byte[] Splice(int r,byte[] hostPacket,World hostWorld)
        {
            Ensure(hostWorld.Clients.Count);
            var p=HostEnvelope.Parse(hostPacket,hostPacket.Length*8,schema);
            var heroes=new HashSet<int>(heroIndex.Values);
            var include=Sim.World.Entities.Where(e=>!heroes.Contains(e.Index)).Select(e=>e.Index).ToList();
            var snap=Sim.World.BuildSnapshot(clients[r],new SnapshotOptions{Include=include,IncludeUnchanged=false,MaxRemovals=Math.Max(0,World.RemovalsMax-p.Removals.Count)});
            var rem=new List<RemovalRecord>(p.Removals);
            foreach(var x in snap.Removals)if(!heroes.Contains(x.Index))rem.Add(x);
            if(rem.Count>World.RemovalsMax)throw new InvalidOperationException("too many removals "+rem.Count);
            var entries=new List<byte[]>(p.Entries);var bits=new List<int>(p.EntryBits);
            for(int k=0;k<snap.Entries.Count;k++){
                if(snap.Entries[k].Index>=ClientReservedFirst){Refused++;if(Refused<=20)log("{\"event\":\"sim-entry-refused\",\"index\":"+snap.Entries[k].Index+",\"type\":"+HostMirror.Json(snap.Entries[k].Schema.Name)+"}");continue;}
                entries.Add(snap.EntryBytes[k]);bits.Add(snap.EntryBits[k]);
            }
            Spliced++;SimEntries+=snap.Entries.Count;SimRemovals+=snap.Removals.Count;
            return HostEnvelope.Packet(p.Tick,p.Ms,w=>hostWorld.WriteRemovals(w,rem),entries,bits);
        }

        // Owner HUD from the sim's AbilitySystem: the owner AbilityStateSystem child (300+3*seat, spawned by the legacy
        // initializer, which supplies the ability table layout) gets CooldownEndTime / Charges per ability row and
        // CooldownEndTime per ability group from the sim slots. Values are absolute world seconds (envelope ms clock).
        public bool OwnerHud=true;
        readonly Dictionary<int,Dictionary<int,int>> slotOrig=new Dictionary<int,Dictionary<int,int>>();
        // Ability type -> row of the seat's owner AbilityStateSystem Abilities table (host World, owner view); built once the
        // table layout exists (the layout is fixed for the match).
        World rowWorld;readonly Dictionary<int,Dictionary<int,int>> abilityRows=new Dictionary<int,Dictionary<int,int>>();
        public int AbilityRow(int seat,int typeId)
        {
            Dictionary<int,int> map;
            if(!abilityRows.TryGetValue(seat,out map) && rowWorld!=null){
                var ent=rowWorld[300+3*seat];
                var rows=ent==null || ent.Schema.Name!="AbilityStateSystem"?null:ent.GetTablesFor(seat,ent.Schema.SlotOf("Abilities"));
                if(rows!=null && rows.Length>0){
                    map=new Dictionary<int,int>();
                    for(int q=0;q<rows.Length;q++)if(rows[q]!=null && rows[q].Schema!=null && !map.ContainsKey(rows[q].Schema.TypeId))map[rows[q].Schema.TypeId]=q;
                    abilityRows[seat]=map;
                }
            }
            int row;if(map!=null && map.TryGetValue(typeId,out row))return row;
            abilityRows.Remove(seat);   // rebuild on the next lookup (a row table may not have existed yet)
            return -1;
        }
        static bool RecastOpen(SimChampion c,DataHost.Cast.AbilitySlot slot,int typeId,int tick)
        {
            foreach(var kv in c.Cast.OpenRecasts)if(kv.Key==slot.Index && kv.Value==typeId)return true;
            return slot.Recast!=null && slot.Recast.TypeId==typeId && tick<slot.RecastExpireTick;
        }
        public void ApplyOwnerHud(World hw,Dictionary<int,List<int>> include)
        {
            rowWorld=hw;
            // Keep-alive: retail sends every champion child object (AbilityStateSystem, ItemSystem, BattleriteStateSystem) at
            // least every 15 ticks even when unchanged (Thorn v410 owner recording: child max gap 15 ticks). The native client
            // stops running a child's Update ~4 s after its last server entry; for the owner's AbilityStateSystem that switches
            // off the local cast intake (#JY.Update -> #AY), so a press after a few idle seconds was never predicted or sent
            // (live drills: every drill after a >4 s pause without a cast failed).
            if(Sim.Tick%15==0 && clients!=null)
                for(int r=0;r<clients.Length;r++)for(int s=0;s<seats;s++)for(int k=0;k<3;k++){
                    int idx=300+3*s+k;if(hw[idx]==null)continue;
                    List<int> l;if(!include.TryGetValue(r,out l))include[r]=l=new List<int>();
                    if(!l.Contains(idx))l.Add(idx);
                }
            if(!OwnerHud || Sim.Champions.Count==0)return;
            int tick=Sim.Tick;double nowS=Sim.NowMs/1000.0;
            // host clock: ms(t) = initialMs + (t-300)*1000/30 (integer), so ms(t) = NowMs + that difference
            int nowMs=Sim.NowMs;
            Func<int,double> sec=t=>t==int.MinValue?0:Math.Max(0,Math.Min(3600,(nowMs+((long)(t-300)*1000/30-(long)(tick-300)*1000/30))/1000.0));
            foreach(var c in Sim.Champions){
                var ent=hw[300+3*c.Seat];
                if(ent==null || ent.Schema.Name!="AbilityStateSystem")continue;
                int abSlot=ent.Schema.SlotOf("Abilities"),grSlot=ent.Schema.SlotOf("AbilityGroups");
                // The owner's ability tables can be a per-recipient override (the owner initializer vs the others' stock
                // child spawn in the same frame): read and write the owner's view.
                int r=c.Seat;
                var rows=ent.GetTablesFor(r,abSlot);if(rows==null)continue;
                var newRows=(StateTable[])rows.Clone();bool changed=false;
                var groupEnd=new Dictionary<int,double>();
                for(int k=0;k<rows.Length;k++){
                    var t=rows[k];if(t==null || t.Schema==null)continue;
                    int id=t.Schema.TypeId;
                    var slot=c.Cast.Slots.FirstOrDefault(x=>x.Base!=null && x.Base.TypeId==id)??c.Cast.Slots.FirstOrDefault(x=>x.Family.Contains(id));
                    if(slot==null)continue;
                    int ready;if(!slot.OwnCooldownReady.TryGetValue(id,out ready))ready=slot.CooldownReadyTick;
                    // An open recast is castable although the slot's shared cooldown runs (Burrow 8 s -> UnburrowAlternate): the row
                    // must not carry the slot cooldown, or the client's own check reports cooldown (#KY 3) and never casts it.
                    if(RecastOpen(c,slot,id,tick) && !slot.OwnCooldownReady.ContainsKey(id))ready=int.MinValue;
                    double end=ready>tick?sec(ready):0;
                    int g=SlotInt(t,"AbilityGroupIndex",-1);
                    if(g>=0){double cur;groupEnd.TryGetValue(g,out cur);groupEnd[g]=Math.Max(cur,end);}
                    var nt=Set(t,"CooldownEndTime",GameValue.Create<float>((float)end));
                    if(slot.MaxCharges>0)nt=Set(nt,"Charges",GameValue.Create<int>(slot.Charges));
                    if(!ReferenceEquals(nt,t)){newRows[k]=nt;changed=true;HudRows++;}
                }
                if(changed)ent.SetItemsFor(r,abSlot,ent.GetItemsFor(r,abSlot),newRows);
                bool any=changed;
                var groups=grSlot<0?null:ent.GetTablesFor(r,grSlot);
                if(groups!=null){
                    var ng=(StateTable[])groups.Clone();bool gc=false;
                    for(int g=0;g<groups.Length;g++){
                        double end;if(groups[g]==null || groups[g].Schema==null || !groupEnd.TryGetValue(g,out end))continue;
                        var nt=Set(groups[g],"CooldownEndTime",GameValue.Create<float>((float)end));
                        if(!ReferenceEquals(nt,groups[g])){ng[g]=nt;gc=true;}
                    }
                    if(gc){ent.SetItemsFor(r,grSlot,ent.GetItemsFor(r,grSlot),ng);any=true;}
                }
                // Ability slot bindings (AbilitySlots[slot-1].SlotId = row of the ability the slot casts next): chains (combo second
                // cast), recast windows. The legacy owner kit sent these slot swaps; without them the client's own combo prediction
                // desynced from the server and it stopped predicting casts (live drills, chain drills).
                int slSlot=ent.Schema.SlotOf("AbilitySlots");
                var slots=slSlot<0?null:ent.GetTablesFor(r,slSlot);
                if(slots!=null){
                    Dictionary<int,int> orig;if(!slotOrig.TryGetValue(c.Seat,out orig))slotOrig[c.Seat]=orig=new Dictionary<int,int>();
                    var ns=(StateTable[])slots.Clone();bool sc=false;
                    var recasts=new Dictionary<int,int>();foreach(var kv in c.Cast.OpenRecasts)recasts[kv.Key]=kv.Value;
                    foreach(var s in c.Cast.Slots){
                        int k=s.Index-1;if(k<0 || k>=slots.Length || slots[k]==null || slots[k].Schema==null)continue;
                        int cur=SlotInt(slots[k],"SlotId",0);
                        if(!orig.ContainsKey(k))orig[k]=cur;
                        int wantType=0;
                        if(s.NextLink!=null && tick<s.ChainExpireTick)wantType=s.NextLink.TypeId;
                        // Recast windows swap the slot to the recast ability too (retail Thorn 261124-055058: AbilitySlots[2].SlotId
                        // BurrowAlternate row 8 -> UnburrowAlternate row 9 while the window is open, back afterwards); without it the
                        // client has no binding for the recast and never predicts it (live Thorn drills 27-30).
                        int rc;if(recasts.TryGetValue(s.Index,out rc))wantType=rc;
                        else if(s.Recast!=null && tick<s.RecastExpireTick)wantType=s.Recast.TypeId;
                        int row=-1;
                        if(wantType!=0)for(int q=0;q<rows.Length;q++)if(rows[q]!=null && rows[q].Schema!=null && rows[q].Schema.TypeId==wantType){row=q;break;}
                        int target=row>=0?row:orig[k];
                        if(target==cur)continue;
                        var nt=Set(slots[k],"SlotId",GameValue.Create<int>(target));
                        if(!ReferenceEquals(nt,slots[k])){ns[k]=nt;sc=true;}
                    }
                    if(sc){ent.SetItemsFor(r,slSlot,ent.GetItemsFor(r,slSlot),ns);any=true;HudRows++;}
                }
                if(any){List<int> l;if(!include.TryGetValue(c.Seat,out l))include[c.Seat]=l=new List<int>();l.Add(ent.Index);}
            }
        }
        // The client's cast slot (#Xd int 0) is a row of the owner's AbilityStateSystem Abilities table: map row -> ability type
        // -> the sim AbilitySystem slot that owns it. 0 = unknown.
        public int ResolveClientCast(int seat,int row,World hw){bool ex;return ResolveClientCast(seat,row,hw,out ex);}
        public int ResolveClientCast(int seat,int row,World hw,out bool ex)
        {
            ex=false;
            var c=Sim.Champion(seat);if(c==null || hw==null)return 0;
            var ent=hw[300+3*seat];if(ent==null || ent.Schema.Name!="AbilityStateSystem")return 0;
            var rows=ent.GetTablesFor(seat,ent.Schema.SlotOf("Abilities"));
            if(rows==null || row<0 || row>=rows.Length || rows[row]==null || rows[row].Schema==null)return 0;
            int id=rows[row].Schema.TypeId;
            // EX rows first: ResolveSlot can return another slot whose family also contains the EX ability (live drills cast
            // Searing Fire / Molten Chains EX from the wrong slot).
            var slot=c.Cast.Slots.FirstOrDefault(x=>x.EX!=null && x.EX.TypeId==id)??c.Cast.Slots.FirstOrDefault(x=>x.Base!=null && x.Base.TypeId==id)??c.Cast.ResolveSlot(id);
            if(slot!=null && slot.EX!=null && slot.EX.TypeId==id)ex=true;   // the client's row is the EX variant of the slot
            return slot==null?0:slot.Index;
        }
        static int SlotInt(StateTable t,string name,int def){int s=t.Schema.SlotOf(name);if(s<0)return def;var v=t.Values[s];try{return v.Type==GameValueType.Int?(int)v:def;}catch{return def;}}
        // Copy-on-write field set on a nested table (null-safe; returns the same table when unchanged or absent).
        static StateTable Set(StateTable t,string name,GameValue v)
        {
            int s=t.Schema.SlotOf(name);if(s<0)return t;
            var f=t.Schema.Fields[s];
            if(v.Type!=f.ValueType){var x=v;if(!x.TryConvertTo(f.ValueType))return t;v=x;}
            if(t.Values[s].Equals(v) && t.Present[s])return t;
            if(t.Values[s].Equals(v) && v.Equals(f.Default))return t;
            var n=StateTable.CreateNested(t.Schema);
            Array.Copy(t.Values,n.Values,n.Values.Length);Array.Copy(t.Items,n.Items,n.Items.Length);Array.Copy(t.Tables,n.Tables,n.Tables.Length);
            Array.Copy(t.Present,n.Present,n.Present.Length);Array.Copy(t.GroupDirty,n.GroupDirty,n.GroupDirty.Length);
            n.Values[s]=v;n.Present[s]=true;if(f.Group>0)n.GroupDirty[f.Group]=true;
            return n;
        }

        public string SummaryJson()
        {
            var champs=string.Join(",",Sim.Champions.Select(c=>"{\"seat\":"+c.Seat+",\"type\":"+HostMirror.Json(c.Type.Name)+",\"health\":"+Math.Round(c.Health,1)+",\"energy\":"+Math.Round(c.Energy,1)+",\"dead\":"+(c.Dead?"true":"false")+",\"x\":"+Math.Round(c.Position.X,2)+",\"y\":"+Math.Round(c.Position.Y,2)+"}"));
            return "\"sim\":{\"ackedClients\":"+(AckedClients?"true":"false")+",\"acksApplied\":"+AcksApplied+",\"acksUnmatched\":"+AcksUnmatched+",\"pending\":["+(clients==null?"":string.Join(",",clients.Select(x=>x.PendingCount)))+"],\"steps\":"+Steps+",\"spliced\":"+Spliced+",\"simEntries\":"+SimEntries+",\"simRemovals\":"+SimRemovals+",\"legacyCombatDropped\":"+Dropped+",\"profileMs\":{"+string.Join(",",prof.Select(k=>HostMirror.Json(k.Key)+":{\"mean\":"+Math.Round(k.Value[0]/Math.Max(1,k.Value[1]),3)+",\"max\":"+Math.Round(k.Value[2],2)+",\"n\":"+k.Value[1]+",\"over10\":"+k.Value[3]+",\"over20\":"+k.Value[4]+",\"over50\":"+k.Value[5]+"}"))+"}"+",\"warmup\":"+HostMirror.Json(WarmUpReport)+",\"gc\":["+GC.CollectionCount(0)+","+GC.CollectionCount(1)+","+GC.CollectionCount(2)+"]"+",\"hudRowUpdates\":"+HudRows+",\"refusedReservedIndex\":"+Refused+",\"shardPickups\":"+shards.Sum(x=>x.Pickups)+",\"soulOrbs\":"+Sim.SoulOrbs.Count+
                ",\"objects\":"+Sim.Objects.Count+",\"champions\":["+champs+"],\"events\":{"+string.Join(",",Events.OrderByDescending(k=>k.Value).Take(40).Select(k=>HostMirror.Json(k.Key)+":"+k.Value))+"}"+
                ",\"gaps\":{"+string.Join(",",Sim.Gaps.OrderByDescending(k=>k.Value).Take(40).Select(k=>HostMirror.Json(k.Key)+":"+k.Value))+"}}";
        }
    }
}
