// SpawnParity.exe: offline spawn-entry parity checker for DataHost.Sim (no game launch).
//
// Root cause it guards (specs/spawn-parity.md): the native client treats entity indices >= 895 as CLIENT-LOCAL objects
// (#vNb.#b::#m = 895, #n = 128 local slots, per-index arrays sized #o = 1023). A server spawn at 895..944 lands on the
// client's own local objects (no spawn script runs, server fields are written into a camera/settings object); at >= 945 the
// object is created but GameClient.#URb builds its #Edc with #5Tb(id) == false (local IdCollection does not hold it), so the
// spawn script gets an empty constants accessor / StateTable {Id 0} -> NullReferenceException in #qcc.Get (EffectAsset lookup).
// Index 1023 overruns the bool[1023] arrays in GameClient.#BRb -> IndexOutOfRangeException on every envelope after it.
//
// Modes:
//   SpawnParity.exe [--ticks N] [--round-ticks N] [--client <private client dir>] [--profile <tsv>] [--out <json>]
//       Runs MatchSim headless (scripted 2v2, the live roster Ashka+Freya vs Lucie+Thorn, DATAHOST_SIM_SCRIPT-style driver,
//       World.FirstDynamicIndex = 500 like Host/HostSim.cs) and checks every spawn entry the World sends.
//   SpawnParity.exe --replay <clientreplay> [--client <dir of that client>] [--min-index 500]
//       Checks the spawn entries of a recorded run (sim-mode or legacy) the same way.
//   --rebuild-profile   re-reads the retail replays (installed ClientReplays, v410 + v409) into the profile TSV.
//   --ring-end N        host ring end (default 880, Host/HostSim.RingEnd); --local-start N (default 895, client #m).
//   --fields-warn       MISSING_FIELD / VALUE_CLASS become WARN (gate only the crash class: INDEX_*, DANGLING_REF, TYPEID_WIRE, HOST_RING_NOT_BOUNDED).
//   --ticks N (6000), --round-ticks N (1800), --first-index N (500), --only-from N (replay mode, 500).
// Exit code: 0 = no FAIL, 1 = FAILs found, 2 = error.
//
// Checks per spawn entry (FAIL unless noted):
//   INDEX_CLIENT_LOCAL   index >= 895 (client-local range; retail max spawn index is reported from the profile)
//   INDEX_OUTSIDE_RING   index outside [FirstDynamicIndex, RingEnd) (HostSim's documented ring)
//   MISSING_FIELD        a field present on >= 95% of retail spawns of the type (n >= 2) is absent
//   VALUE_CLASS          a field whose retail spawns carry a set value (id / type / non-zero) on >= 95% is sent empty/zero
//   DANGLING_REF         a GameObjectId field names an entity the World does not hold at that frame
//   TYPEID_WIRE          a GameObjectTypeId value whose serializer type index != the client's type index (private ordering)
//   EXTRA_FIELD (WARN)   a field the retail spawns of the type never carry
//   UNPROFILED (INFO)    type never spawned in the retail replays
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Gameplay;
using MathCore;
using DataHost.Sim;

namespace DataHost.Parity
{
    sealed class FieldProfile { public int Present; public readonly Dictionary<string,int> Classes=new Dictionary<string,int>(); }
    sealed class TypeProfile
    {
        public int TypeId; public string Name; public int Spawns; public int MaxIndex;
        public readonly Dictionary<string,FieldProfile> Fields=new Dictionary<string,FieldProfile>(StringComparer.Ordinal);
    }

    sealed class Finding { public string Code, Severity, Type, Field, Detail; public int Tick, Index; }

    static class SpawnParity
    {
        static TextWriter Out;
        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}
        public const double Required=0.95;

        static int Main(string[] args)
        {
            RetailBoot.Install();
            Out=new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true};
            try{return Run(args);}catch(Exception ex){Out.WriteLine(ex);return 2;}
        }

        static string Here{get{return Path.GetDirectoryName(typeof(SpawnParity).Assembly.Location);}}

        static int Run(string[] args)
        {
            string profilePath=Arg(args,"--profile")??Path.GetFullPath(Path.Combine(Here,@"..\Parity\retail-spawn-profile.tsv"));
            int localStart=int.Parse(Arg(args,"--local-start")??"895"),ringEnd=int.Parse(Arg(args,"--ring-end")??"880");
            Dictionary<int,TypeProfile> profile;int retailMax;
            if(args.Contains("--rebuild-profile") || !File.Exists(profilePath)){profile=BuildProfile(out retailMax);SaveProfile(profilePath,profile,retailMax);}
            else profile=LoadProfile(profilePath,out retailMax);
            Out.WriteLine("retail profile: "+profile.Count+" types, "+profile.Values.Sum(p=>p.Spawns)+" spawns, max retail spawn index "+retailMax+" ("+profilePath+")");
            if(args.Contains("--rebuild-profile") && Arg(args,"--replay")==null && args.Contains("--profile-only"))return 0;

            string replay=Arg(args,"--replay");
            var checker=new Checker{Profile=profile,LocalStart=localStart,RingEnd=ringEnd,RetailMax=retailMax,FieldsWarn=args.Contains("--fields-warn")};
            string label;
            if(replay!=null){
                string cdir=Arg(args,"--client")??Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(replay)));
                var schema=NetworkSchema.LoadClient(cdir);
                checker.Schema=schema;checker.RingStart=int.Parse(Arg(args,"--min-index")??"500");
                checker.CheckReplay(replay,int.Parse(Arg(args,"--only-from")??"500"));
                label="replay "+replay;
            } else {
                label="MatchSim scripted 2v2";
                RunSim(args,checker);
            }
            return Report(args,checker,label);
        }

        // ------------------------------------------------------------------ retail profile
        static string ClassOf(FieldDescriptor f,GameValue v,GameValue[] items)
        {
            try{
                switch(v.Type){
                    case GameValueType.GameObjectId:{var id=(Gameplay.GameObjects.GameObjectId)v;return id.Index==0 && id.Generation==0?"null":"id";}
                    case GameValueType.GameObjectTypeId:return ((Gameplay.GameObjects.GameObjectTypeId)v).Id==0?"none":"type";
                    case GameValueType.Bool:return ((bool)v)?"true":"false";
                    case GameValueType.GameValueList:case GameValueType.StateList:return items==null || items.Length==0?"empty":"items";
                    case GameValueType.Vector2:{var p=(Vector2)v;return p.X==0 && p.Y==0?"zero":"val";}
                    case GameValueType.Float:return ((float)v)==0?"zero":"val";
                    case GameValueType.Int:case GameValueType.Short:case GameValueType.Byte:case GameValueType.Long:return Convert.ToInt64(v.ToString())==0?"zero":"val";
                }
            }catch{}
            return v.Equals(f.Default)?"default":"val";
        }
        static bool IsSetClass(string c){return c=="id" || c=="type" || c=="val" || c=="items" || c=="true";}

        static Dictionary<int,TypeProfile> BuildProfile(out int maxIndex)
        {
            var prof=new Dictionary<int,TypeProfile>();maxIndex=0;
            var files=Directory.GetFiles(RetailPaths.Replays,"*.clientreplay").ToList();
            string v409=Path.GetFullPath(Path.Combine(Here,@"..\data\v409"));
            if(!File.Exists(Path.Combine(v409,"NetworkStructure.bin")))v409=Path.Combine(RetailPaths.GameRoot,@"Old\409");
            string extra=Path.Combine(RetailPaths.GameRoot,@"Old\409\ClientReplays");
            if(Directory.Exists(extra)){var have=new HashSet<string>(files.Select(Path.GetFileName));files.AddRange(Directory.GetFiles(extra,"*.clientreplay").Where(f=>!have.Contains(Path.GetFileName(f))));}
            NetworkSchema s410=NetworkSchema.Default,s409=null;
            int n=0;
            foreach(var f in files){
                var h=ReplayReader.ReadHeader(f);
                NetworkSchema schema;
                if(h.GameplayVersion==410)schema=s410;
                else if(h.GameplayVersion==409){if(s409==null)s409=NetworkSchema.LoadClient(v409,new NetworkSchemaOptions{GameplayVersion=409});schema=s409;}
                else continue;
                try{
                    var w=new ReplayWorld(f,schema);w.Codec.DecodeComponents=false;
                    foreach(var t in w.Ticks())foreach(var e in t.Entries){
                        if(!e.Spawn || e.Schema==null)continue;
                        if(e.Index>maxIndex)maxIndex=e.Index;
                        TypeProfile p;if(!prof.TryGetValue(e.Schema.TypeId,out p))prof[e.Schema.TypeId]=p=new TypeProfile{TypeId=e.Schema.TypeId,Name=e.Schema.Name};
                        p.Spawns++;if(e.Index>p.MaxIndex)p.MaxIndex=e.Index;
                        for(int i=0;i<e.Present.Length;i++){
                            if(!e.Present[i])continue;
                            var fd=e.Schema.Fields[i];
                            FieldProfile fp;if(!p.Fields.TryGetValue(fd.Label,out fp))p.Fields[fd.Label]=fp=new FieldProfile();
                            fp.Present++;string c=ClassOf(fd,e.Values[i],e.Items==null?null:e.Items[i]);int k;fp.Classes.TryGetValue(c,out k);fp.Classes[c]=k+1;
                        }
                    }
                    n++;
                }catch(Exception ex){Out.WriteLine("profile: skipped "+Path.GetFileName(f)+": "+ex.GetBaseException().Message);}
            }
            Out.WriteLine("profile: read "+n+" retail replays");
            return prof;
        }
        static void SaveProfile(string path,Dictionary<int,TypeProfile> prof,int maxIndex)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var sb=new StringBuilder();
            sb.AppendLine("# SpawnParity retail spawn profile (installed ClientReplays v410 + v409). maxIndex\t"+maxIndex);
            sb.AppendLine("typeId\tname\tspawns\tmaxIndex\tfield\tpresent\tclasses");
            foreach(var p in prof.Values.OrderBy(x=>x.Name,StringComparer.Ordinal)){
                sb.AppendLine(p.TypeId+"\t"+p.Name+"\t"+p.Spawns+"\t"+p.MaxIndex+"\t\t\t");
                foreach(var kv in p.Fields.OrderBy(x=>x.Key,StringComparer.Ordinal))
                    sb.AppendLine(p.TypeId+"\t"+p.Name+"\t"+p.Spawns+"\t"+p.MaxIndex+"\t"+kv.Key+"\t"+kv.Value.Present+"\t"+string.Join(",",kv.Value.Classes.Select(c=>c.Key+":"+c.Value)));
            }
            File.WriteAllText(path,sb.ToString());
        }
        static Dictionary<int,TypeProfile> LoadProfile(string path,out int maxIndex)
        {
            var prof=new Dictionary<int,TypeProfile>();maxIndex=0;
            foreach(var line in File.ReadAllLines(path)){
                if(line.StartsWith("#")){var parts=line.Split('\t');maxIndex=int.Parse(parts[parts.Length-1]);continue;}
                if(line.StartsWith("typeId"))continue;
                var c=line.Split('\t');if(c.Length<7)continue;
                int id=int.Parse(c[0]);TypeProfile p;
                if(!prof.TryGetValue(id,out p))prof[id]=p=new TypeProfile{TypeId=id,Name=c[1],Spawns=int.Parse(c[2]),MaxIndex=int.Parse(c[3])};
                if(c[4].Length==0)continue;
                var fp=new FieldProfile{Present=int.Parse(c[5])};
                foreach(var kv in c[6].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries)){var x=kv.Split(':');fp.Classes[x[0]]=int.Parse(x[1]);}
                p.Fields[c[4]]=fp;
            }
            return prof;
        }

        // ------------------------------------------------------------------ checker
        sealed class Checker
        {
            public Dictionary<int,TypeProfile> Profile;public NetworkSchema Schema;
            public int LocalStart,RingEnd,RingStart=500,RetailMax;public bool FieldsWarn;
            public readonly List<Finding> Findings=new List<Finding>();
            public int Spawns,SpawnsFailed;
            public readonly SortedDictionary<string,int[]> PerType=new SortedDictionary<string,int[]>(StringComparer.Ordinal);   // spawns, failed
            public readonly SortedDictionary<string,string> FieldSets=new SortedDictionary<string,string>(StringComparer.Ordinal);
            readonly Dictionary<int,bool> wireOk=new Dictionary<int,bool>();
            Func<int,int,bool> live;

            TypeProfile Find(ObjectSchema s)
            {
                TypeProfile p;if(Profile.TryGetValue(s.TypeId,out p))return p;
                return Profile.Values.FirstOrDefault(x=>x.Name==s.Name);
            }

            public void Check(int tick,EntityEntry e,Func<int,int,bool> isLive)
            {
                live=isLive;
                if(!e.Spawn || e.Schema==null)return;
                Spawns++;
                string tn=e.Schema.Name??("#"+e.Schema.TypeId);
                int before=Findings.Count(x=>x.Severity=="FAIL");
                Action<string,string,string,string> add=(code,sev,field,detail)=>Findings.Add(new Finding{Code=code,Severity=sev,Type=tn,Field=field,Detail=detail,Tick=tick,Index=e.Index});
                if(e.Index>=LocalStart)add("INDEX_CLIENT_LOCAL","FAIL",null,"index "+e.Index+"/"+e.Generation+" >= client-local start "+LocalStart+(e.Index>=1023?" (also overruns the client's bool[1023] arrays -> IndexOutOfRange in GameClient.#BRb)":e.Index>=945?" (no client-local object there: spawn script runs on an inactive #Edc -> NullReferenceException)":" (collides with a client-local object: server fields written into it, no spawn script)"));
                else if(e.Index<RingStart || e.Index>=RingEnd)add("INDEX_OUTSIDE_RING","FAIL",null,"index "+e.Index+" outside ["+RingStart+","+RingEnd+")");
                var present=new List<string>();
                for(int i=0;i<e.Present.Length;i++)if(e.Present[i])present.Add(e.Schema.Fields[i].Label);
                if(!FieldSets.ContainsKey(tn))FieldSets[tn]=string.Join(",",present);
                var p=Find(e.Schema);
                if(p==null){add("UNPROFILED","INFO",null,"no retail spawn of "+tn);}
                else {
                    foreach(var kv in p.Fields){
                        if(p.Spawns<2)break;
                        double frac=(double)kv.Value.Present/p.Spawns;
                        int slot=e.Schema.SlotOf(StunShared.MurMurHash3.Hash(kv.Key));
                        if(slot<0)slot=Array.FindIndex(e.Schema.Fields,f=>f.Label==kv.Key);
                        bool has=slot>=0 && e.Present[slot];
                        if(frac>=Required && !has){add("MISSING_FIELD",FieldsWarn?"WARN":"FAIL",kv.Key,"retail sets it on "+kv.Value.Present+"/"+p.Spawns+" spawns");continue;}
                        if(!has)continue;
                        int setN=kv.Value.Classes.Where(c=>IsSetClass(c.Key)).Sum(c=>c.Value);
                        string mine=ClassOf(e.Schema.Fields[slot],e.Values[slot],e.Items==null?null:e.Items[slot]);
                        if(kv.Value.Present>=2 && (double)setN/kv.Value.Present>=Required && !IsSetClass(mine))
                            add("VALUE_CLASS",FieldsWarn?"WARN":"FAIL",kv.Key,"sent "+mine+"; retail "+string.Join(",",kv.Value.Classes.Select(c=>c.Key+":"+c.Value)));
                    }
                    foreach(var f in present)if(!p.Fields.ContainsKey(f))add("EXTRA_FIELD","WARN",f,"never on the "+p.Spawns+" retail spawns");
                }
                for(int i=0;i<e.Present.Length;i++){
                    if(!e.Present[i])continue;var fd=e.Schema.Fields[i];var v=e.Values[i];
                    if(v.Type==GameValueType.GameObjectId){
                        var id=(Gameplay.GameObjects.GameObjectId)v;
                        if(!(id.Index==0 && id.Generation==0) && live!=null && !live((int)id.Index,id.Generation))add("DANGLING_REF","FAIL",fd.Label,"refers to "+id.Index+"/"+id.Generation+" which the sender does not hold");
                    }
                    if(v.Type==GameValueType.GameObjectTypeId && Schema!=null){
                        int tid=((Gameplay.GameObjects.GameObjectTypeId)v).Id;if(tid==0)continue;
                        bool ok;if(!wireOk.TryGetValue(tid,out ok)){int a=-2,b=-1;try{a=Schema.SerializerTypeIndex(tid);b=Schema.TypeIndexOf(tid);}catch{}ok=a==b && b>=0;wireOk[tid]=ok;}
                        if(!ok)add("TYPEID_WIRE","FAIL",fd.Label,"type id "+tid+": serializer index "+Schema.SerializerTypeIndex(tid)+" != client index "+Schema.TypeIndexOf(tid));
                    }
                }
                bool failed=Findings.Count(x=>x.Severity=="FAIL")>before;
                if(failed)SpawnsFailed++;
                int[] pt;if(!PerType.TryGetValue(tn,out pt))PerType[tn]=pt=new int[2];pt[0]++;if(failed)pt[1]++;
            }

            public void CheckReplay(string path,int onlyFrom)
            {
                var w=new ReplayWorld(path,Schema);w.Codec.DecodeComponents=false;
                foreach(var t in w.Ticks())foreach(var e in t.Entries){
                    if(!e.Spawn || e.Index<onlyFrom)continue;
                    Check(t.Number,e,(i,g)=>{var s=w.Entity(i);return s!=null && s.Generation==g;});
                }
            }
        }

        // ------------------------------------------------------------------ headless 2v2 (mirrors Host/HostSim.cs + DataHostHook.SimScript)
        static readonly int[] ScriptSlots={1,2,1,3,4,1,5,2,6,7};
        static void RunSim(string[] args,Checker chk)
        {
            string game=RetailPaths.GameRoot;
            string client=Arg(args,"--client")??@"D:\Illaoi Arena\private\client";
            var schema=Directory.Exists(client)?NetworkSchema.LoadClient(client):NetworkSchema.Default;
            chk.Schema=schema;
            int ticks=int.Parse(Arg(args,"--ticks")??"6000"),roundTicks=int.Parse(Arg(args,"--round-ticks")??"1800");
            int first=int.Parse(Arg(args,"--first-index")??"500");chk.RingStart=first;
            var data=new SimData(new SimConfig{GameRoot=game},null,schema);
            Out.WriteLine("kits: "+string.Join(", ",data.Kits.Select(k=>k.Key+"="+k.Value)));
            var sim=new MatchSim(data);
            sim.World.FirstDynamicIndex=first;
            // The fix (specs/spawn-parity.md): World.DynamicIndexEnd bounds AllocateIndex; HostSim sets it to RingEnd. Mirror it when
            // the Runtime has the knob, and check that Host/HostSim.cs actually sets it (the live host, not this harness, must do it).
            var knobF=typeof(World).GetField("DynamicIndexEnd");var knobP=knobF==null?typeof(World).GetProperty("DynamicIndexEnd"):null;
            if(knobF!=null)knobF.SetValue(sim.World,chk.RingEnd);else if(knobP!=null)knobP.SetValue(sim.World,chk.RingEnd,null);
            Out.WriteLine("World.DynamicIndexEnd: "+(knobF!=null || knobP!=null?"present, set to "+chk.RingEnd:"absent (Runtime fix not applied; allocation runs to index 1023)"));
            string hostSim=Path.GetFullPath(Path.Combine(Here,@"..\Host\HostSim.cs"));
            if(File.Exists(hostSim) && !System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(hostSim),@"World\.DynamicIndexEnd\s*=\s*RingEnd"))
                chk.Findings.Add(new Finding{Code="HOST_RING_NOT_BOUNDED",Severity="FAIL",Tick=-1,Index=-1,Type="Host/HostSim.cs",Detail="HostSim does not set Sim.World.DynamicIndexEnd=RingEnd"});
            var view=sim.World.AddClient(0,true);
            // live roster of 4-mixed-bcca2df4: seat0 Ashka(1) t1, seat1 Lucie t2, seat2 Freya t1, seat3 Thorn t2
            int[] types={1,467463015,1606711539,1463164578},teams={1,2,1,2};
            var spawns=new[]{new Vector2(-4,1.5f),new Vector2(4,1.5f),new Vector2(-4,-1.5f),new Vector2(4,-1.5f)};
            int[] heroIdx={200,210,212,214};
            int tick=332;int ms=tick*1000/30;
            sim.BeginFrame(tick,ms);
            for(int s=0;s<4;s++){
                var c=sim.AddChampion(s,types[s],teams[s],spawns[s],new int[0]);
                var old=c.Net;sim.World.Discard(old);
                c.Net=sim.World.Spawn(c.Type,new SpawnParams{Owner=s,Index=heroIdx[s],Generation=1});
                MatchSim.Put(c.Net,"Team",teams[s]);MatchSim.Put(c.Net,"SpawnPosition",spawns[s]);
            }
            sim.World.BuildSnapshot(view);   // heroes known to the client
            var step=new int[4];
            for(int k=1;k<=ticks;k++){
                tick++;ms=tick*1000/30;
                if(k%roundTicks==0){   // HostSim.ResetRound
                    sim.BeginFrame(tick,ms);
                    foreach(var o in sim.Objects){o.Dead=true;if(o.Net!=null && o.Net.Alive)sim.World.Remove(o.Net);}
                    sim.Objects.Clear();
                    foreach(var c in sim.Champions){
                        var evs=new List<DataHost.Effects.BuffEvent>();sim.Buffs.RemoveAllOn(c,DataHost.Effects.RemoveReason.External,evs);
                        c.Cast.Interrupt(tick,"round");c.Position=c.PrevPosition=spawns[c.Seat];c.Walk.Position=spawns[c.Seat];c.Walk.Velocity=new Vector2(0,0);
                        c.V=new DataHost.Vitals.Vitals(DataHost.Vitals.VitalsConfig.FromRetail(c.Type));c.Dead=false;
                        c.Stats.Flag(DataHost.Effects.StatNames.IsDead).Base=DataHost.Effects.ModValue.Bool(false);
                        if(c.Cast.Charged!=null)c.Cast.SetChargedReady(tick,true);
                    }
                }
                var inputs=new Dictionary<int,SeatInput>();
                foreach(var c in sim.Champions){
                    var si=new SeatInput();inputs[c.Seat]=si;
                    if(c.Dead)continue;
                    SimChampion target=null;float best=float.MaxValue;
                    foreach(var o in sim.Champions){if(o.Team==c.Team || o.Dead)continue;var d=o.Position-c.Position;float l=d.LengthSquared();if(l<best){best=l;target=o;}}
                    if(target==null)continue;
                    var dir=target.Position-c.Position;float dist=(float)Math.Sqrt(dir.LengthSquared());
                    var aim=dist>1e-3f?new Vector2(dir.X/dist,dir.Y/dist):new Vector2(1,0);
                    si.Aim=aim;si.AimLength=Math.Min(dist,10);
                    if(dist>4.5f)si.Move=aim;
                    if(dist<7f && tick%15==c.Seat*3){int n=step[c.Seat]++;si.Presses.Add(new CastPress{Slot=ScriptSlots[n%ScriptSlots.Length],Ex=n%4==3,AimDir=aim,Cursor=target.Position});}
                }
                sim.Step(tick,ms,inputs);
                var heroes=new HashSet<int>(heroIdx);
                var include=sim.World.Entities.Where(e=>!heroes.Contains(e.Index)).Select(e=>e.Index).ToList();
                var snap=sim.World.BuildSnapshot(view,new SnapshotOptions{Include=include,IncludeUnchanged=false});
                for(int i=0;i<snap.Entries.Count;i++){
                    var dec=sim.World.Codec.Decode(new StunNetwork.NetBufferIn(snap.EntryBytes[i],snap.EntryBits[i],0));
                    chk.Check(tick,dec,(idx,gen)=>{var en=sim.World[idx];return en!=null && en.Generation==gen;});
                }
            }
            Out.WriteLine("sim: "+ticks+" ticks, gaps top: "+string.Join(", ",sim.Gaps.OrderByDescending(g=>g.Value).Take(5).Select(g=>g.Key+"="+g.Value)));
        }

        // ------------------------------------------------------------------ report
        static string J(string s){return s==null?"null":"\""+s.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";}
        static int Report(string[] args,Checker c,string label)
        {
            var fails=c.Findings.Where(f=>f.Severity=="FAIL").ToList();
            Out.WriteLine("== "+label);
            Out.WriteLine("spawn entries checked: "+c.Spawns+", failing: "+c.SpawnsFailed);
            var crash=new HashSet<string>{"INDEX_CLIENT_LOCAL","INDEX_OUTSIDE_RING","DANGLING_REF","TYPEID_WIRE","HOST_RING_NOT_BOUNDED"};
            Out.WriteLine("crash-class findings (client rejects the object): "+c.Findings.Count(f=>crash.Contains(f.Code))+"; field-parity findings: "+c.Findings.Count(f=>f.Code=="MISSING_FIELD" || f.Code=="VALUE_CLASS"));
            foreach(var g in c.Findings.GroupBy(f=>f.Severity+" "+f.Code).OrderBy(g=>g.Key))
                Out.WriteLine(string.Format("  {0,-28} {1,6}  types: {2}",g.Key,g.Count(),string.Join(", ",g.GroupBy(x=>x.Type+(x.Field!=null?"."+x.Field:"")).OrderByDescending(x=>x.Count()).Take(12).Select(x=>x.Key+"x"+x.Count()))));
            foreach(var g in fails.GroupBy(f=>f.Code))Out.WriteLine("  first "+g.Key+": tick "+g.First().Tick+" "+g.First().Type+" @"+g.First().Index+" "+g.First().Field+" "+g.First().Detail);
            int idxFirst=c.Findings.Where(f=>f.Code=="INDEX_OUTSIDE_RING" || f.Code=="INDEX_CLIENT_LOCAL").Select(f=>f.Tick).DefaultIfEmpty(-1).Min();
            if(idxFirst>=0)Out.WriteLine("  first out-of-ring spawn at tick "+idxFirst);
            string outPath=Arg(args,"--out");
            if(outPath!=null){
                var sb=new StringBuilder("{");
                sb.Append("\"tool\":\"work/arena-native/dataserver/bin/SpawnParity.exe\",\"source\":"+J(label)+",\"spawns\":"+c.Spawns+",\"failingSpawns\":"+c.SpawnsFailed+",\"retailMaxSpawnIndex\":"+c.RetailMax+",\"clientLocalStart\":"+c.LocalStart+",\"ringEnd\":"+c.RingEnd+",");
                sb.Append("\"counts\":{"+string.Join(",",c.Findings.GroupBy(f=>f.Severity+" "+f.Code).Select(g=>J(g.Key)+":"+g.Count()))+"},");
                sb.Append("\"perType\":{"+string.Join(",",c.PerType.Select(kv=>J(kv.Key)+":{\"spawns\":"+kv.Value[0]+",\"failed\":"+kv.Value[1]+",\"fields\":"+J(c.FieldSets.ContainsKey(kv.Key)?c.FieldSets[kv.Key]:null)+"}"))+"},");
                sb.Append("\"findings\":["+string.Join(",",c.Findings.Where(f=>f.Severity!="INFO").Take(2000).Select(f=>"{\"code\":"+J(f.Code)+",\"severity\":"+J(f.Severity)+",\"tick\":"+f.Tick+",\"index\":"+f.Index+",\"type\":"+J(f.Type)+",\"field\":"+J(f.Field)+",\"detail\":"+J(f.Detail)+"}"))+"]}");
                File.WriteAllText(outPath,sb.ToString());Out.WriteLine("report: "+outPath);
            }
            return fails.Count>0?1:0;
        }
    }
}
