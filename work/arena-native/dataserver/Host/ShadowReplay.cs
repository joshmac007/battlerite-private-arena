// Stage a1 (offline): drive a DataHost.Runtime.World from a saved private run's per-client recordings
// and compare the World's envelopes with the recorded ones, bit for bit, per client.
//
// For every client recording: each tick's removals, spawns and present fields (decoded state) are applied
// to a World with one reliable client (the private host's ReliableOrdered channel: baseline = last send).
// The World then builds the snapshot for that client with the recorded entity order (Include) and the
// result is compared with the recorded world envelope.
//
// Modes:
//   touch  - byte mode: every recorded present slot is Touch()ed (and group-dirty-without-field hints),
//            i.e. the World is told which slots the old writer chose to send. Gate: 100% envelopes.
//   delta  - the World decides on its own (value changes vs per-client baseline only). The difference
//            between the recording and this mode is exactly the old writer's forced resends; they are
//            counted per (type, field) to derive the host adapter's resend rules.
//   rules  - delta plus the adapter's resend rules (HostRules.ForcedSlots): the rules the live hook
//            applies. Remaining differences are listed.
//
// Usage: ShadowReplay.exe [--root <mixed-test dir>] [--runs a,b] [--limit N] [--out <json>]
//        ShadowReplay.exe --hostall --runs a,b [--out <json>]   (DATAHOST_MODE=all offline: HostAllReplay.cs)
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Gameplay;

namespace DataHost.Host
{
    static class ShadowReplay
    {
        static readonly TextWriter Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
        const string DefaultRoot=@"D:\Vesper Private Training\verification\arena-native\mixed-test";
        static readonly string[] Modes={"touch","delta","rules"};

        sealed class Counter:ConcurrentDictionary<string,long>{public void Add(string k,long n=1){AddOrUpdate(k,n,(_,c)=>c+n);}}
        sealed class Stat
        {
            public long Clients,Envelopes,Compared,Skipped,EnvIdentical,Entries,EntriesIdentical,PresentSame,Removals,RemovalUnknown,
                SpawnEntries,SpawnIdentical,LocalEntries,LocalIdentical;
            public Counter Forced=new Counter(),Extra=new Counter(),EntryDiffByType=new Counter(),Fail=new Counter();
            public ConcurrentBag<Dictionary<string,object>> Examples=new ConcurrentBag<Dictionary<string,object>>();
            public void Add(Stat o)
            {
                Clients+=o.Clients;Envelopes+=o.Envelopes;Compared+=o.Compared;Skipped+=o.Skipped;EnvIdentical+=o.EnvIdentical;Entries+=o.Entries;
                EntriesIdentical+=o.EntriesIdentical;PresentSame+=o.PresentSame;Removals+=o.Removals;RemovalUnknown+=o.RemovalUnknown;
                SpawnEntries+=o.SpawnEntries;SpawnIdentical+=o.SpawnIdentical;LocalEntries+=o.LocalEntries;LocalIdentical+=o.LocalIdentical;
                foreach(var kv in o.Forced)Forced.Add(kv.Key,kv.Value);foreach(var kv in o.Extra)Extra.Add(kv.Key,kv.Value);
                foreach(var kv in o.EntryDiffByType)EntryDiffByType.Add(kv.Key,kv.Value);foreach(var kv in o.Fail)Fail.Add(kv.Key,kv.Value);
                foreach(var x in o.Examples)if(Examples.Count<200)Examples.Add(x);
            }
        }

        static int Main(string[] args)
        {
            RetailBoot.Install();
            try{return args.Contains("--hostall")?HostAllReplay.Run(args,Out):Run(args);}catch(Exception ex){Out.WriteLine(ex);return 2;}
        }

        static int Run(string[] args)
        {
            var sw=Stopwatch.StartNew();
            string root=Arg(args,"--root")??DefaultRoot;
            string outPath=Arg(args,"--out")??Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(ShadowReplay).Assembly.Location),@"..\..\..\..\outputs\Data host - shadow replay.json"));
            int limit=int.Parse(Arg(args,"--limit")??"60");
            string[] runs;
            if(Arg(args,"--runs")!=null)runs=Arg(args,"--runs").Split(',').Select(r=>Path.IsPathRooted(r)?r:Path.Combine(root,r)).ToArray();
            else runs=Directory.GetDirectories(root).Where(d=>Directory.GetFiles(d,"*.clientreplay",SearchOption.AllDirectories).Any(f=>new FileInfo(f).Length>0))
                .OrderByDescending(d=>Directory.GetLastWriteTime(d)).Take(limit).ToArray();
            var jobs=new List<Tuple<string,string,string>>();      // run, clientDir, replay
            foreach(var run in runs)foreach(var cdir in Directory.GetDirectories(run,"client-*")){
                var rdir=Path.Combine(cdir,@"Battlerite\ClientReplays");
                if(!Directory.Exists(rdir) || !File.Exists(Path.Combine(cdir,@"Battlerite\NetworkStructure.bin")))continue;
                foreach(var f in Directory.GetFiles(rdir,"*.clientreplay"))if(new FileInfo(f).Length>0)jobs.Add(Tuple.Create(run,cdir,f));
            }
            Out.WriteLine("Runs "+runs.Length+", client recordings "+jobs.Count);
            var schemas=new ConcurrentDictionary<string,Lazy<NetworkSchema>>();
            var results=Modes.ToDictionary(m=>m,m=>new ConcurrentBag<Stat>());
            var perRun=new ConcurrentDictionary<string,Stat>();
            Parallel.ForEach(jobs,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount-1)},job=>{
                string key=Md5(Path.Combine(job.Item2,@"Battlerite\NetworkStructure.bin"));
                var schema=schemas.GetOrAdd(key,_=>new Lazy<NetworkSchema>(()=>NetworkSchema.LoadClient(job.Item2))).Value;
                foreach(var mode in Modes){
                    var st=new Stat{Clients=1};
                    try{Pass(job.Item3,schema,mode,st,Path.GetFileName(job.Item1)+"/"+Path.GetFileName(job.Item2));}
                    catch(Exception ex){st.Fail.Add("aborted: "+ex.GetBaseException().Message);}
                    results[mode].Add(st);
                    if(mode=="touch")perRun.AddOrUpdate(Path.GetFileName(job.Item1),st,(_,o)=>{var m=new Stat();m.Add(o);m.Add(st);return m;});
                    Out.WriteLine(Path.GetFileName(job.Item1)+"/"+Path.GetFileName(job.Item2)+" "+mode+": envelopes "+st.EnvIdentical+"/"+st.Compared+" entries "+st.EntriesIdentical+"/"+st.Entries);
                }
            });
            var merged=Modes.ToDictionary(m=>m,m=>{var s=new Stat();foreach(var x in results[m])s.Add(x);return s;});
            var report=new Dictionary<string,object>{
                {"generated",DateTime.Now.ToString("s")},
                {"tool","work/arena-native/dataserver/bin/ShadowReplay.exe (source dataserver/Host/ShadowReplay.cs, build dataserver/build_data_host.ps1)"},
                {"question","Stage a1: does a DataHost.Runtime.World fed with the decoded per-tick state of a private run reproduce each client's recorded world envelopes (reliable client, baseline advances at send)?"},
                {"method",new[]{
                    "Each client-N recording is decoded with that client's private NetworkStructure.bin (NetworkSchema.LoadClient). Per tick: removals (with their payloads), spawns at the recorded index/generation, present field values (accumulated decoded state, SetRaw), Owner from the Local flag, component tail via SetComponentPayload.",
                    "World(QuantizedValues=true, SpawnSendsEmptyLists=false), one reliable ClientView, BuildSnapshot with Include = recorded entity order, IncludeUnchanged. Envelope bits compared with the recorded world payload, entries compared bit for bit.",
                    "touch: every recorded present slot Touch()ed (byte mode). delta: no hints, the World sends only value changes vs its baseline. rules: delta + HostRules.ForcedSlots (the live adapter's resend rules)."}},
                {"runs",runs.Select(Path.GetFileName).ToArray()},
                {"modes",merged.ToDictionary(kv=>kv.Key,kv=>(object)Summary(kv.Value))},
                {"touchPerRun",perRun.OrderBy(k=>k.Key).ToDictionary(k=>k.Key,k=>(object)new Dictionary<string,object>{{"envelopes",k.Value.Compared},{"identical",k.Value.EnvIdentical},{"entries",k.Value.Entries},{"entriesIdentical",k.Value.EntriesIdentical}})},
                {"seconds",Math.Round(sw.Elapsed.TotalSeconds,1)}};
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath,new JavaScriptSerializer{MaxJsonLength=int.MaxValue}.Serialize(report));
            foreach(var m in Modes){var s=merged[m];
                Out.WriteLine(m+": envelopes "+s.EnvIdentical+"/"+s.Compared+" ("+Pct(s.EnvIdentical,s.Compared)+"), entries "+s.EntriesIdentical+"/"+s.Entries+" ("+Pct(s.EntriesIdentical,s.Entries)+"), present sets "+Pct(s.PresentSame,s.Entries)+", skipped "+s.Skipped);
                foreach(var kv in s.Forced.OrderByDescending(k=>k.Value).Take(m=="touch"?5:25))Out.WriteLine("    recorded-not-sent "+kv.Value+"  "+kv.Key);
                foreach(var kv in s.Extra.OrderByDescending(k=>k.Value).Take(10))Out.WriteLine("    sent-not-recorded "+kv.Value+"  "+kv.Key);
                foreach(var kv in s.Fail.OrderByDescending(k=>k.Value).Take(8))Out.WriteLine("    fail "+kv.Value+"  "+kv.Key);
            }
            Out.WriteLine("Report: "+outPath);
            var t=merged["touch"];
            return t.Compared>0 && t.EnvIdentical==t.Compared?0:1;
        }

        static Dictionary<string,object> Summary(Stat s)
        {
            return new Dictionary<string,object>{
                {"clientRecordings",s.Clients},{"envelopes",s.Envelopes},{"compared",s.Compared},{"skipped",s.Skipped},{"envelopesIdentical",s.EnvIdentical},
                {"envelopeRate",R(s.EnvIdentical,s.Compared)},{"entries",s.Entries},{"entriesIdentical",s.EntriesIdentical},{"entryRate",R(s.EntriesIdentical,s.Entries)},
                {"presentSetsIdentical",s.PresentSame},{"spawnEntries",s.SpawnEntries},{"spawnsIdentical",s.SpawnIdentical},{"localEntries",s.LocalEntries},{"localIdentical",s.LocalIdentical},
                {"removals",s.Removals},{"removalsOfUnknownEntity",s.RemovalUnknown},
                {"recordedPresentNotSentByWorld",Top(s.Forced,80)},{"sentByWorldNotRecorded",Top(s.Extra,40)},{"entryDiffByType",Top(s.EntryDiffByType,40)},
                {"failures",Top(s.Fail,30)},{"examples",s.Examples.Take(60).ToList()}};
        }

        static void Pass(string path,NetworkSchema schema,string mode,Stat st,string label)
        {
            var raws=RawEnvelopes(path);
            var rw=new ReplayWorld(path,schema);
            var world=new World(schema){QuantizedValues=true,SpawnSendsEmptyLists=false};
            var client=world.AddClient(0,true);
            var compFlag=new Dictionary<int,bool>();
            bool touch=mode=="touch",rules=mode=="rules";
            int ei=0;
            foreach(var t in rw.Ticks()){
                var raw=ei<raws.Count?raws[ei]:null;ei++;
                st.Envelopes++;
                var env=t.Envelope;
                bool broken=env.Error!=null || t.Errors.Count>0 || t.ByRaw.Any(x=>x==null) || raw==null;
                world.BeginFrame(t.Number,t.Ms);
                foreach(var rem in t.Removed){
                    st.Removals++;
                    var e=world[rem.Index];
                    if(e==null || e.Generation!=rem.Record.Generation){st.RemovalUnknown++;if(Environment.GetEnvironmentVariable("SR_DUMP")!=null)Out.WriteLine("unknown removal "+label+" tick "+t.Number+" index "+rem.Index+"/"+rem.Record.Generation+" payload="+rem.Record.HasPayload+" live="+(e==null?"none":e.ToString()));}
                    world.RemoveId(rem.Index,rem.Record.Generation,rem.Record);   // live entity: Remove; unknown id: pass-through
                }
                var include=new List<int>();var hintByIndex=new Dictionary<int,EntityEntry>();foreach(var he in t.Entries)hintByIndex[he.Index]=he;
                var present=new Dictionary<int,HashSet<int>>();
                foreach(var e in t.Entries){
                    var ent=world[e.Index];
                    if(e.Spawn && (ent==null || ent.Generation!=e.Generation || ent.Schema!=e.Schema)){
                        if(ent!=null){st.Fail.Add("spawn over a live index without a removal");world.Discard(ent);}
                        ent=world.Spawn(e.Schema,e.Index,e.Generation);
                    }
                    else if(e.Spawn && ent!=null)client.Forget(e.Index);   // full re-spawn of a live entity
                    if(ent==null){st.Fail.Add("update for unknown entity");broken=true;continue;}
                    include.Add(e.Index);
                    if(e.HasFields)ent.Owner=e.Local?0:-1;
                    HashSet<int> set;if(!present.TryGetValue(e.Index,out set))present[e.Index]=set=new HashSet<int>();
                    var s=e.Schema;int begin=0;bool anyPresent=false;
                    for(int g=0;g<s.GroupEnds.Length;g++){
                        int end=s.GroupEnds[g];bool groupPresent=false;
                        for(int i=begin;i<end;i++)if(e.Present[i]){
                            groupPresent=anyPresent=true;set.Add(i);
                            if(touch || s.Fields[i].ValueType==GameValueType.ModificationId)ent.Touch(i);
                        }
                        if(g>0 && e.GroupDirty[g] && !groupPresent)ent.TouchGroup(g);
                        begin=end;
                    }
                    if(e.HasFields && !anyPresent)ent.TouchGroup(0);
                    // Component flag: per entity default (last entry's flag) plus this entry's per-frame flag.
                    bool cf;
                    if(!e.Spawn && compFlag.TryGetValue(e.Index,out cf) && cf!=e.HasComponents)st.Fail.Add("note: component flag is per entry, not per entity ("+(e.Schema.Name??"?")+")");
                    compFlag[e.Index]=e.HasComponents;ent.ComponentFlag=e.HasComponents;ent.SetComponentFlag(e.HasComponents);
                    if(e.TailBits>0 || e.HasComponents)ent.SetComponentPayload(e.Tail,e.TailBits);
                    if(rules && !e.Spawn)foreach(int slot in HostRules.ForcedSlots(ent,e.Local))if(e.Present[slot])ent.Touch(slot);
                    if(rules && e.Spawn)foreach(int slot in e.PresentSlots())ent.Touch(slot);   // spawn field list = writer template
                    if(touch || rules)ent.TouchFrom(e,TouchParts.Elements);    // element-level resends (owner kit cooldown rows)
                }
                foreach(var kv in present){
                    var ent=world[kv.Key];var state=rw.Entity(kv.Key);
                    if(ent==null || state==null || state.Generation!=ent.Generation)continue;
                    foreach(int slot in kv.Value)ent.SetRaw(slot,state.Values[slot],state.Items[slot],state.Tables[slot]);
                }
                if(broken){
                    st.Skipped++;
                    world.BuildSnapshot(client,new SnapshotOptions{Include=include,IncludeUnchanged=true,Encode=false});
                    continue;
                }
                var snap=world.BuildSnapshot(client,new SnapshotOptions{Include=include,IncludeUnchanged=true});
                st.Compared++;
                int payload=raw.Item2-24;
                var rec=new byte[(payload+7)/8];Array.Copy(raw.Item1,3,rec,0,Math.Min(rec.Length,raw.Item1.Length-3));
                if(snap.WorldBits==payload && FirstDiff(rec,snap.WorldBytes,payload)<0)st.EnvIdentical++;
                else if(st.Examples.Count<6)st.Examples.Add(new Dictionary<string,object>{{"client",label},{"mode",mode},{"tick",t.Number},{"kind","envelope"},
                    {"detail","world bits "+snap.WorldBits+" vs recorded "+payload+", first diff at bit "+FirstDiff(rec,snap.WorldBytes,Math.Min(payload,snap.WorldBits))}});
                for(int k=0;k<t.Entries.Count;k++){
                    var y=t.Entries[k];st.Entries++;
                    if(y.Spawn)st.SpawnEntries++;bool local=y.HasFields && y.Local;if(local)st.LocalEntries++;
                    if(k>=snap.Entries.Count){st.Fail.Add("entry missing from World snapshot");continue;}
                    var x=snap.Entries[k];
                    var rb=env.Entries[k];
                    bool same=snap.EntryBits[k]==rb.LengthBits && FirstDiff(rb.Data,snap.EntryBytes[k],rb.LengthBits)<0;
                    if(same){st.EntriesIdentical++;if(y.Spawn)st.SpawnIdentical++;if(local)st.LocalIdentical++;}
                    else st.EntryDiffByType.Add((y.Schema.Name??y.TypeId.ToString())+(y.Spawn?" spawn":" update"));
                    bool samePresent=true;
                    string tn=y.Schema.Name??y.TypeId.ToString();
                    for(int i=0;i<y.Present.Length;i++){
                        bool a=y.Present[i],b=x.Present!=null && x.Present[i];
                        if(a==b)continue;samePresent=false;
                        string key=tn+(y.Spawn?" spawn":"")+"."+y.Schema.Fields[i].Label;
                        if(a)st.Forced.Add(key);else st.Extra.Add(key);
                    }
                    if(samePresent)st.PresentSame++;
                    if(!same && y.Schema.Name=="AbilityStateSystem" && !y.Spawn && Environment.GetEnvironmentVariable("SR_DUMP")!=null && dumped++<6)
                        Out.WriteLine("ASS "+label+" tick "+t.Number+"\n  legacy "+Lists(y)+"\n  world  "+Lists(x));
                    long seenType;if(!same && samePresent && st.Examples.Count<60 && st.EntryDiffByType.TryGetValue(tn+(y.Spawn?" spawn":" update"),out seenType) && seenType<=2)st.Examples.Add(new Dictionary<string,object>{{"client",label},{"mode",mode},{"tick",t.Number},{"kind","entry"},
                        {"detail",tn+" "+y.Index+(y.Spawn?" spawn":"")+" local="+y.Local+": recorded "+rb.LengthBits+" bits, World "+snap.EntryBits[k]+", first diff "+FirstDiff(rb.Data,snap.EntryBytes[k],Math.Min(rb.LengthBits,snap.EntryBits[k]))+
                            " hasFields "+y.HasFields+"/"+x.HasFields+" groups "+string.Join("",y.GroupDirty.Select(g=>g?"1":"0"))+"/"+string.Join("",x.GroupDirty.Select(g=>g?"1":"0"))}});
                }
            }
        }

        // Raw world-envelope records (kind 2, first byte 65, hasWorld=1) in file order.
        internal static List<Tuple<byte[],int>> RawEnvelopes(string path)
        {
            var file=File.ReadAllBytes(path);var list=new List<Tuple<byte[],int>>();
            int offset=4+(BitConverter.ToInt32(file,0)+7)/8;
            while(file.Length-offset>=13){
                byte kind=file[offset];int bits=BitConverter.ToInt32(file,offset+9);offset+=13;
                int size=(bits+7)/8;if(bits<0 || offset+size>file.Length)break;
                int at=offset;offset+=size;
                if(kind!=2 || bits<24 || file[at]!=65)continue;
                if((file[at+3]&1)==0)continue;
                int payload=BitConverter.ToUInt16(file,at+1);
                var bytes=new byte[size];Array.Copy(file,at,bytes,0,size);
                list.Add(Tuple.Create(bytes,Math.Min(bits,24+payload)));
            }
            return list;
        }
        static int FirstDiff(byte[] a,byte[] b,int n){for(int i=0;i<n;i++){int x=i>>3;if(x>=a.Length || x>=b.Length)return i;if((((a[x]^b[x])>>(i&7))&1)!=0)return i;}return -1;}
        static int dumped;
        static string Lists(StateTable e)
        {
            var sb=new System.Text.StringBuilder();
            for(int i=0;i<e.Schema.Fields.Length;i++){
                if(e.Present==null || !e.Present[i])continue;
                sb.Append(e.Schema.Fields[i].Label);
                var items=e.Items[i];var tables=e.Tables[i];
                if(items!=null){sb.Append("[");for(int k=0;k<items.Length;k++){
                    if(items[k].Type==GameValueType.None){sb.Append("_");continue;}
                    var tb=tables!=null && k<tables.Length?tables[k]:null;
                    if(tb!=null && tb.Schema!=null)sb.Append("{"+k+":"+tb.Schema.Name+" "+string.Join(",",tb.PresentSlots().Select(q=>tb.Schema.Fields[q].Label+"="+tb.Values[q]+(tb.Items[q]!=null?"#"+tb.Items[q].Length:"")))+" g"+string.Join("",tb.GroupDirty.Select(g=>g?"1":"0"))+"}");
                    else sb.Append("<"+k+":"+items[k]+">");}
                    sb.Append("]");}
                else sb.Append("="+e.Values[i]);
                sb.Append(" ");
            }
            return sb.ToString();
        }
        static Dictionary<string,object> Top(Counter c,int n){return c.OrderByDescending(k=>k.Value).Take(n).ToDictionary(k=>k.Key,k=>(object)k.Value);}
        static double R(long a,long b){return b==0?0:Math.Round((double)a/b,6);}
        static string Pct(long a,long b){return b==0?"-":(100.0*a/b).ToString("0.000")+"%";}
        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}
        static string Md5(string path){using(var m=System.Security.Cryptography.MD5.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(m.ComputeHash(f)).Replace("-","");}
    }
}

