// Live World mirror for MixedArenaHost (stages a2 and b). The host-side half (reading heroes/vitals) is
// DataHostHook.cs; this half owns the World, the per-client views, the comparison against the legacy
// envelope, the splice that replaces legacy entries with World entries, and shadow.ndjson.
//
// Mode (environment variable DATAHOST_MODE): off | shadow (default) | heroes | heroes+projectiles.
//   shadow : World entries are composed and compared; the legacy bytes are sent unchanged.
//   heroes : the hero entries (200, 210, 212, ...) in each envelope are the World's (decode-and-splice).
//   heroes+projectiles : also the projectile spawn entries (ArenaWriteProjectile spawns; Targets-only and
//                        redirect updates and all removal payloads stay legacy).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Gameplay;
using Gameplay.GameObjects;
using MathCore;
using StunNetwork;

namespace DataHost.Host
{
    enum HostMode{Off,Shadow,Heroes,HeroesProjectiles,All,Sim}

    sealed class HostMirror
    {
        public readonly HostMode Mode;
        public NetworkSchema Schema{get;private set;}
        public World World{get;private set;}
        ClientView[] clients;
        EntityCodec decoder;
        readonly TextWriter savedOut,savedErr;
        StreamWriter log;
        public string LogPath{get;private set;}
        readonly Dictionary<int,Entity> heroes=new Dictionary<int,Entity>();       // entity index -> World entity
        readonly Dictionary<int,int> heroSeat=new Dictionary<int,int>();
        readonly HashSet<int> shotsThisTick=new HashSet<int>();                     // projectile spawns composed this tick
        long shotsSkipped;
        readonly Dictionary<int,GameValue>[] userSlot=new Dictionary<int,GameValue>[8];   // per recipient: hero index -> ControlledBy
        int frameTick=-1,mismatchLines,ticks;
        bool failed;
        // statistics
        long envelopes,envelopesSame,splicedSent,entries,entriesSame,initEntries,initSame;
        readonly Dictionary<string,long[]> byEntity=new Dictionary<string,long[]>();     // key -> [compared, identical]
        readonly Dictionary<string,long> byField=new Dictionary<string,long>();          // "type.field kind" -> count

        HostMirror(HostMode mode){Mode=mode;savedOut=Console.Out;savedErr=Console.Error;}

        // Called from a field initializer of MixedArenaHost (before net.Start). Never throws.
        public static HostMirror Create()
        {
            string m=(Environment.GetEnvironmentVariable("DATAHOST_MODE")??"shadow").Trim().ToLowerInvariant();
            var mode=m=="off"?HostMode.Off:m=="all"?HostMode.All:m=="sim"?HostMode.Sim:m=="heroes"?HostMode.Heroes:m=="heroes+projectiles"?HostMode.HeroesProjectiles:HostMode.Shadow;
            if(mode==HostMode.Off)return null;
            var h=new HostMirror(mode);
            try{h.Load();}
            catch(Exception ex){h.RestoreConsole();h.savedErr.WriteLine("DataHost mirror disabled: "+ex);h.Line("{\"event\":\"load-failed\",\"error\":"+J(ex.ToString())+"}");return null;}
            return h;
        }

        void Load()
        {
            // Retail install = the host's second argument (the friend kit's steam-source.txt), not the developer default under D:\Steam.
            {var a0=Environment.GetCommandLineArgs();if(a0.Length>2 && Directory.Exists(Path.Combine(a0[2],"Battlerite_Data")))RetailPaths.GameRoot=a0[2];}
            RetailBoot.Install();
            var args=Environment.GetCommandLineArgs();                 // [exe, private game dir, retail dir, ...]
            string clientDir=args.Length>1?args[1]:@"D:\Illaoi Arena\private\client";
            OpenLog();
            var sw=System.Diagnostics.Stopwatch.StartNew();
            Schema=NetworkSchema.LoadClient(clientDir);
            RestoreConsole();
            decoder=new EntityCodec(Schema){DecodeComponents=false};   // never loads the component registry (Console.Out)
            World=new World(Schema){QuantizedValues=true,SpawnSendsEmptyLists=false};
            if(Mode==HostMode.All || Mode==HostMode.Sim)all=new HostAll(Line,Schema);
            // Sim mode sends world envelopes unreliable-sequenced with per-client acked baselines (feel.md item 7);
            // DATAHOST_SNAPSHOTS=reliable keeps the ReliableOrdered channel with ack-on-send baselines.
            AckedSnapshots=Mode==HostMode.Sim && (Environment.GetEnvironmentVariable("DATAHOST_SNAPSHOTS")??"").Trim().ToLowerInvariant()!="reliable";
            if(all!=null)all.AckedClients=AckedSnapshots;
#if DATAHOST_SIM
            if(Mode==HostMode.Sim){
                var simWatch=System.Diagnostics.Stopwatch.StartNew();
                SimHost=new HostSim(Schema,args.Length>2?args[2]:@"D:\Steam\steamapps\common\Battlerite",Line);
                SimHost.AckedClients=AckedSnapshots;
                RestoreConsole();
                var drills=Environment.GetEnvironmentVariable("DATAHOST_DRILLS");
                if(!string.IsNullOrEmpty(drills))SimHost.LoadDrills(drills);
                // Some retail data loaders leave Gameplay.go.bin open without sharing; the host's own loaders
                // (ArenaOwnerKits) open it next. Finalize the abandoned streams.
                GC.Collect();GC.WaitForPendingFinalizers();GC.Collect();
                SimHost.WarmUp();
                Line("{\"event\":\"sim-loaded\",\"ms\":"+simWatch.ElapsedMilliseconds+",\"kits\":"+J(SimHost.Kits)+"}");
            }
#endif
            Line("{\"event\":\"start\",\"mode\":\""+Mode+"\",\"schema\":"+J(Schema.NetworkStructurePath)+",\"ordering\":\""+Schema.Ordering+"\",\"types\":"+Schema.NumTypes+",\"loadMs\":"+sw.ElapsedMilliseconds+"}");
            savedOut.WriteLine("DataHost mirror: mode "+Mode+", log "+LogPath);
        }

        void RestoreConsole(){if(Console.Out!=savedOut)Console.SetOut(savedOut);if(Console.Error!=savedErr)Console.SetError(savedErr);}

        // shadow.ndjson next to host.txt (the host's redirected stdout), else next to the exe.
        void OpenLog()
        {
            string dir=null;
            try{
                var hnd=GetStdHandle(-11);var sb=new StringBuilder(1024);
                if(hnd!=IntPtr.Zero && GetFinalPathNameByHandle(hnd,sb,1024,0)>0){
                    string p=sb.ToString();if(p.StartsWith(@"\\?\"))p=p.Substring(4);
                    if(File.Exists(p))dir=Path.GetDirectoryName(p);
                }
            }catch{}
            if(dir==null)dir=AppDomain.CurrentDomain.BaseDirectory;
            LogPath=Path.Combine(dir,"shadow.ndjson");
            log=new StreamWriter(new FileStream(LogPath,FileMode.Create,FileAccess.Write,FileShare.Read),new UTF8Encoding(false)){AutoFlush=true};
            AppDomain.CurrentDomain.ProcessExit+=(s,e)=>{try{Summary("exit");log.Flush();}catch{}};
        }
        [DllImport("kernel32.dll")]static extern IntPtr GetStdHandle(int n);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern int GetFinalPathNameByHandle(IntPtr h,StringBuilder path,int len,int flags);

        HostAll all;
        public void Log(string json){Line(json);}
        public static string Json(string s){return J(s);}
        public static byte[] MovementBits(Vector2 p){return Movement(p);}
#if DATAHOST_SIM
        public HostSim SimHost{get;private set;}
#endif
        public World HostWorld{get{return all==null?null:all.World;}}
        public bool AckedSnapshots{get;private set;}
        // Recipient r acknowledged world tick t (its newest received envelope): both Worlds take that snapshot as the baseline.
        public void AckTick(int r,int tick)
        {
            if(!AckedSnapshots || failed)return;
            if(all!=null)all.AckTick(r,tick);
#if DATAHOST_SIM
            if(SimHost!=null)SimHost.AckTick(r,tick);
#endif
        }
        public bool Failed{get{return failed;}}
        public void SeedOpening(int n,IEnumerable<Tuple<byte[],int>> packets){if(all!=null && !failed)all.Seed(n,packets);}
        void Line(string json){try{if(log!=null)lock(log)log.WriteLine(json);}catch{}}

        // ---------------- per tick (host state -> World) ----------------
        public sealed class HeroState
        {
            public int Seat,Index,Generation,TypeId,Wire,Owner=-1;
            public readonly List<KeyValuePair<string,GameValue>> Fields=new List<KeyValuePair<string,GameValue>>();
            public Vector2 Position;
            public void Add(string name,GameValue v){Fields.Add(new KeyValuePair<string,GameValue>(name,v));}
        }

        public sealed class ShotState
        {
            public int Index,Generation,TypeId;
            public readonly List<KeyValuePair<string,GameValue>> Fields=new List<KeyValuePair<string,GameValue>>();
            public readonly List<KeyValuePair<string,GameValue[]>> Lists=new List<KeyValuePair<string,GameValue[]>>();
            public void Add(string name,GameValue v){Fields.Add(new KeyValuePair<string,GameValue>(name,v));}
        }
        public void SkipShot(){shotsSkipped++;}

        public void BeginTick(int tick,int ms,bool init,int recipients,IList<HeroState> state,IList<ShotState> shots=null)
        {
            if(failed)return;
            RestoreConsole();
            if(clients==null){clients=new ClientView[recipients];for(int i=0;i<recipients;i++)clients[i]=World.AddClient(i,true);}
            frameTick=tick;ticks++;
            if(all!=null){all.BeginTick(tick,ms,init,recipients,state,shots);return;}
            World.BeginFrame(tick,ms);
            foreach(var h in state){
                Entity e;
                if(!heroes.TryGetValue(h.Index,out e)){
                    if(!init)continue;                         // heroes appear with the init frame
                    var schema=Schema.ByTypeId(h.TypeId);
                    if(schema==null)throw new InvalidOperationException("No network row for hero type "+h.TypeId);
                    if(schema.Wire!=h.Wire)Line("{\"event\":\"wire-mismatch\",\"type\":"+h.TypeId+",\"host\":"+h.Wire+",\"schema\":"+schema.Wire+"}");
                    e=World.Spawn(schema,h.Index,h.Generation);e.ComponentFlag=true;   // hero entries carry NetworkMovement
                    heroes[h.Index]=e;heroSeat[h.Index]=h.Seat;
                }
                e.Owner=h.Owner;
                foreach(var kv in h.Fields){
                    int slot=e.Schema.SlotOf(kv.Key);
                    if(slot<0){Field(e.Schema.Name+"."+kv.Key+" missing-slot");continue;}
                    e.Set(slot,kv.Value);e.Touch(slot);           // byte mode: the legacy writer's field set
                }
                e.SetComponentPayload(Movement(h.Position),66);
            }
            shotsThisTick.Clear();
            if(shots!=null)foreach(var p in shots){
                var schema=Schema.ByTypeId(p.TypeId);
                if(schema==null){shotsSkipped++;continue;}
                var old=World[p.Index];
                if(old!=null)World.Discard(old);               // legacy owns the removal (verbatim removal section)
                var e=World.Spawn(schema,p.Index,p.Generation);e.ComponentFlag=false;   // projectile entries: flag 0
                foreach(var kv in p.Fields){
                    int slot=schema.SlotOf(kv.Key);
                    if(slot<0){Field(schema.Name+"."+kv.Key+" missing-slot");continue;}
                    e.Set(slot,kv.Value);e.Touch(slot);
                }
                foreach(var kv in p.Lists){
                    int slot=schema.SlotOf(kv.Key);
                    if(slot<0){Field(schema.Name+"."+kv.Key+" missing-slot");continue;}
                    e.SetItems(slot,kv.Value,null);e.Touch(slot);
                }
                shotsThisTick.Add(p.Index);
            }
        }

        // NetworkMovement tail exactly as ChampionTransform writes it: los=1, hasPos=1, X, Y as float32.
        static byte[] Movement(Vector2 p)
        {
            var w=new BitWriter(16);w.WriteBool(true);w.WriteBool(true);
            w.Write(BitConverter.ToUInt32(BitConverter.GetBytes(p.X),0),32);w.Write(BitConverter.ToUInt32(BitConverter.GetBytes(p.Y),0),32);
            return w.ToArray();
        }

        // Value helpers: legacy writers hand over the already quantized integer; the World gets the exact
        // wire value (QuantizedValues=true) so its encoder emits the same integer.
        public GameValue Q(int typeId,string name,long q)
        {
            var f=Field(typeId,name);if(f==null)return default(GameValue);
            switch(f.ValueType){
                case GameValueType.Float:return GameValue.Create<float>((float)((double)(float)f.Min+q/Math.Pow(10,f.Precision)));
                case GameValueType.Int:return GameValue.Create<int>(IntMin(f)+(int)q);
                case GameValueType.Byte:return GameValue.Create<byte>((byte)(IntMin(f)+q));
                case GameValueType.Short:return GameValue.Create<short>((short)(IntMin(f)+q));
                case GameValueType.Bool:return GameValue.Create<bool>(q!=0);
                default:throw new InvalidOperationException(name+" is "+f.ValueType);
            }
        }
        public GameValue Q2(int typeId,string name,long qx,long qy)
        {
            var f=Field(typeId,name);var lo=(Vector2)f.Min;double s=Math.Pow(10,f.Precision);
            return GameValue.Create<Vector2>(new Vector2((float)(lo.X+qx/s),(float)(lo.Y+qy/s)));
        }
        public static GameValue F(float v){return GameValue.Create<float>(v);}
        public static GameValue B(bool v){return GameValue.Create<bool>(v);}
        public static GameValue Id(GameObjectId v){return GameValue.Create<GameObjectId>(v);}
        public static GameValue Id(int index,int gen){return GameValue.Create<GameObjectId>(new GameObjectId((uint)index,(byte)gen));}
        public GameValue TypeOfWire(int wire)
        {
            var s=wire>0?Schema.ByWire(wire):null;
            return GameValue.Create<GameObjectTypeId>(new GameObjectTypeId(s==null?0:s.TypeId));
        }
        FieldDescriptor Field(int typeId,string name){var s=Schema.ByTypeId(typeId);return s==null?null:s.Field(name);}
        static int IntMin(FieldDescriptor f)
        {
            switch(f.Min.Type){
                case GameValueType.Int:return (int)f.Min;
                case GameValueType.Byte:return (byte)f.Min;
                case GameValueType.Short:return (short)f.Min;
                default:return 0;
            }
        }

        // ---------------- per recipient (compare, splice) ----------------
        public byte[] Envelope(int recipient,bool init,byte[] data)
        {
            if(failed || clients==null)return data;
#if DATAHOST_SIM
            if(SimHost!=null){
                var sw0=System.Diagnostics.Stopwatch.StartNew();
                if(recipient==0)SimHost.ApplyOwnerHud(all.World,all.ExtraInclude);
                var filtered=SimHost.FilterLegacy(data,all.World);
                long t1=sw0.ElapsedTicks;
                var hostPacket=all.Envelope(recipient,init,filtered,true);
                long t2=sw0.ElapsedTicks;
                var simPacket=SimHost.Splice(recipient,hostPacket,all.World);
                long t3=sw0.ElapsedTicks;
                SimHost.Profile("filter",t1);SimHost.Profile("hostWorld",t2-t1);SimHost.Profile("splice",t3-t2);
                if(recipient==clients.Length-1)SimHost.TickEnd();
                if(ticks%150==0 && recipient==clients.Length-1)Summary("periodic");
                return simPacket;
            }
#endif
            if(all!=null){
                var r=all.Envelope(recipient,init,data,true);
                if(ticks%150==0 && recipient==clients.Length-1)Summary("periodic");
                return r;
            }
            var parts=HostEnvelope.Parse(data,data.Length*8,Schema);
            if(parts.Tick!=frameTick)throw new InvalidOperationException("envelope tick "+parts.Tick+" vs mirror tick "+frameTick);
            var include=new List<int>();
            for(int k=0;k<parts.Entries.Count;k++){
                int idx=parts.EntryIndex[k];
                if(include.Contains(idx))continue;
                if(heroes.ContainsKey(idx) || (shotsThisTick.Contains(idx) && parts.EntrySpawn[k]))include.Add(idx);
            }
            if(init)Project(recipient,parts);
            var snap=World.BuildSnapshot(clients[recipient],new SnapshotOptions{Include=include,IncludeUnchanged=true,Encode=false});
            var mine=new Dictionary<int,Tuple<byte[],int,EntityEntry>>();
            foreach(var en in snap.Entries){
                int bits;var bytes=World.EncodeEntry(en,out bits);
                mine[en.Index]=Tuple.Create(bytes,bits,en);
            }
            var outEntries=new List<byte[]>();var outBits=new List<int>();
            for(int k=0;k<parts.Entries.Count;k++){
                int idx=parts.EntryIndex[k];
                Tuple<byte[],int,EntityEntry> w;
                bool hero=heroes.ContainsKey(idx),shot=!hero && shotsThisTick.Contains(idx) && parts.EntrySpawn[k];
                if(!(hero || shot) || !mine.TryGetValue(idx,out w)){outEntries.Add(parts.Entries[k]);outBits.Add(parts.EntryBits[k]);continue;}
                Compare(recipient,init,idx,parts.Entries[k],parts.EntryBits[k],w.Item1,w.Item2,w.Item3);
                bool use=hero || Mode==HostMode.HeroesProjectiles;
                outEntries.Add(use?w.Item1:parts.Entries[k]);outBits.Add(use?w.Item2:parts.EntryBits[k]);
            }
            var spliced=HostEnvelope.Packet(parts.Tick,parts.Ms,HostEnvelope.VerbatimRemovals(parts),outEntries,outBits);
            envelopes++;
            int sbits=spliced[1]|spliced[2]<<8;
            bool same=sbits==parts.WorldBits && HostEnvelope.FirstDiff(parts.World,parts.WorldBits,Sub(spliced),sbits)<0;
            if(same)envelopesSame++;
            else if(mismatchLines<4000){mismatchLines++;Line("{\"event\":\"envelope-mismatch\",\"tick\":"+parts.Tick+",\"recipient\":"+recipient+",\"init\":"+(init?"true":"false")+",\"legacyBits\":"+parts.WorldBits+",\"worldBits\":"+sbits+",\"firstDiff\":"+HostEnvelope.FirstDiff(parts.World,parts.WorldBits,Sub(spliced),sbits)+"}");}
            if(ticks%150==0 && recipient==clients.Length-1)Summary("periodic");
            if(Mode==HostMode.Shadow)return data;
            splicedSent++;
            return spliced;
        }
        static byte[] Sub(byte[] packet){var w=new byte[packet.Length-3];Array.Copy(packet,3,w,0,w.Length);return w;}

        // Per-recipient projection: the hero's ControlledBy user slot (LocalSlot) is recipient-relative. No UserId
        // constructor bridge yet, so the value is taken from the legacy init entry and kept as this recipient's value.
        void Project(int recipient,EnvelopeParts parts)
        {
            for(int k=0;k<parts.Entries.Count;k++){
                Entity hero;
                if(!parts.EntrySpawn[k] || !heroes.TryGetValue(parts.EntryIndex[k],out hero))continue;
                int slot=hero.Schema.SlotOf("ControlledBy");if(slot<0)continue;
                var legacy=decoder.Decode(new NetBufferIn(parts.Entries[k],parts.EntryBits[k],0));
                if(legacy.Present[slot]){hero.SetFor(recipient,slot,legacy.Values[slot]);hero.Touch(slot);}
            }
        }

        void Compare(int recipient,bool init,int idx,byte[] legacy,int legacyBits,byte[] mine,int mineBits,EntityEntry composed)
        {
            Entity e;bool hero=heroes.TryGetValue(idx,out e);if(!hero)e=World[idx];
            string key=hero?(e.Schema.Name??"?")+" "+idx+(init?" spawn":""):"projectile "+(e.Schema.Name??"?")+" spawn";
            long[] c;if(!byEntity.TryGetValue(key,out c))byEntity[key]=c=new long[2];
            c[0]++;entries++;if(init)initEntries++;
            int diff=HostEnvelope.FirstDiff(legacy,legacyBits,mine,mineBits);
            if(diff<0){c[1]++;entriesSame++;if(init)initSame++;return;}
            // Field-level explanation.
            string detail="";
            try{
                var l=decoder.Decode(new NetBufferIn(legacy,legacyBits,0),composed.Spawn?0:e.Schema.Wire);
                var parts=new List<string>();
                for(int i=0;i<l.Present.Length;i++){
                    bool a=l.Present[i],b=composed.Present!=null && composed.Present[i];
                    string label=(e.Schema.Name??"?")+"."+e.Schema.Fields[i].Label;
                    if(a && !b){Field(label+" legacy-only");parts.Add(label+" legacy-only="+l.Values[i]);}
                    else if(!a && b){Field(label+" world-only");parts.Add(label+" world-only="+composed.Values[i]);}
                    else if(a && b && !l.Values[i].Equals(composed.Values[i])){Field(label+" value");parts.Add(label+" legacy="+l.Values[i]+" world="+composed.Values[i]);}
                }
                if(l.HasComponents!=composed.HasComponents)parts.Add("componentFlag legacy="+l.HasComponents);
                if(l.TailBits!=composed.TailBits || (l.TailBits>0 && HostEnvelope.FirstDiff(l.Tail,l.TailBits,composed.Tail,composed.TailBits)>=0)){Field((e.Schema.Name??"?")+".tail");parts.Add("tail legacy "+l.TailBits+" bits vs "+composed.TailBits);}
                if(parts.Count==0){Field((e.Schema.Name??"?")+" header/groups");parts.Add("groups legacy "+string.Join("",l.GroupDirty.Select(g=>g?"1":"0"))+" world "+string.Join("",composed.GroupDirty.Select(g=>g?"1":"0"))+" local "+l.Local+"/"+composed.Local);}
                detail=string.Join("; ",parts);
            }catch(Exception ex){detail="legacy decode failed: "+ex.GetBaseException().Message;Field("decode-failed");}
            if(mismatchLines<4000){mismatchLines++;
                Line("{\"event\":\"entry-mismatch\",\"tick\":"+frameTick+",\"recipient\":"+recipient+",\"entity\":"+idx+",\"type\":"+J(e.Schema.Name)+",\"init\":"+(init?"true":"false")+
                    ",\"legacyBits\":"+legacyBits+",\"worldBits\":"+mineBits+",\"firstDiff\":"+diff+",\"detail\":"+J(detail)+"}");}
        }
        void Field(string k){long n;byField.TryGetValue(k,out n);byField[k]=n+1;}

        public void Fail(Exception ex)
        {
            if(failed)return;
            failed=true;   // stop mirroring; legacy bytes flow unchanged from here on
            Line("{\"event\":\"exception\",\"tick\":"+frameTick+",\"error\":"+J(ex.ToString())+"}");
            Summary("after-exception");
        }

        public void Summary(string why)
        {
            var sb=new StringBuilder();
            sb.Append("{\"event\":\"summary\",\"why\":\""+why+"\",\"mode\":\""+Mode+"\",\"tick\":"+frameTick+",\"ticks\":"+ticks+",\"failed\":"+(failed?"true":"false"));
            sb.Append(",\"envelopes\":"+envelopes+",\"envelopesIdentical\":"+envelopesSame+",\"splicedSent\":"+splicedSent);
            sb.Append(",\"projectileSpawnsNotMirrored\":"+shotsSkipped);
            if(all!=null)sb.Append(","+all.SummaryJson());
#if DATAHOST_SIM
            if(SimHost!=null)try{sb.Append(","+SimHost.SummaryJson());}catch(Exception ex){sb.Append(",\"simSummaryError\":"+J(ex.Message));}
#endif
            sb.Append(",\"worldEntries\":"+entries+",\"worldEntriesIdentical\":"+entriesSame+",\"initEntries\":"+initEntries+",\"initIdentical\":"+initSame);
            sb.Append(",\"byEntity\":{"+string.Join(",",byEntity.OrderBy(k=>k.Key).Select(k=>J(k.Key)+":{\"compared\":"+k.Value[0]+",\"identical\":"+k.Value[1]+"}"))+"}");
            sb.Append(",\"mismatchByField\":{"+string.Join(",",byField.OrderByDescending(k=>k.Value).Select(k=>J(k.Key)+":"+k.Value))+"}}");
            Line(sb.ToString());
        }

        static string J(string s)
        {
            if(s==null)return "null";
            var sb=new StringBuilder("\"");
            foreach(char ch in s){
                if(ch=='"' || ch=='\\')sb.Append('\\').Append(ch);
                else if(ch<32)sb.Append("\\u").Append(((int)ch).ToString("x4"));
                else sb.Append(ch);
            }
            return sb.Append('"').ToString();
        }
    }
}
