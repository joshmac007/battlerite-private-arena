// SnapshotGate: replay-driven equivalence for the snapshot generator.
//
// For each v410 replay, the decoded per-tick field values (ReplayWorld) are fed into a DataHost World
// as if a server had set them (spawns, field sets, removals). The World then builds the snapshot for
// the recording client and it is compared with the original envelope: entry headers, HasFields /
// Local / group dirty bits, present-bit sets, values, entry bits and whole-envelope bits.
//
// Inputs the client recording cannot contain are supplied as hints and counted:
//   * entity selection and order (retail bandwidth scheduler): the World emits the entities retail
//     emitted, in retail order (SnapshotOptions.Include); dirty entities retail deferred are counted;
//   * acknowledgements (client->server): baseline policies 'reliable' (ack on send, the existing host),
//     'fixed-L' (ack the newest snapshot at least L ticks old) and 'inferred' (per tick, the pending
//     snapshot whose state best explains the envelope, monotonic);
//   * changes the recipient cannot observe: group dirty / HasFields with no visible present field
//     (TouchGroup), ModificationId present bits (Touch);
//   * component payload bits (opaque Tail, passed through).
// Usage: SnapshotGate.exe [--replays <dir>] [--out <json>] [--match <text>] [--serial]
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Gameplay;

namespace DataHost
{
    static class SnapshotGate
    {
        static readonly TextWriter Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
        static int Main(string[] args){RetailBoot.Install();return Run(args);}

        sealed class TypeStat
        {
            public string Name;public int TypeId;
            public long Entries,Spawns,Header,HasFields,Local,Groups,Present,Values,BitsZero,BitsStale;
        }
        sealed class Counter:Dictionary<string,long>{public void Add(string k,long n=1){long c;TryGetValue(k,out c);this[k]=c+n;}}
        sealed class PassStat
        {
            public string Mode;
            public long Envelopes,Compared,Skipped,Entries,EntriesMatchedHeader,Present,Groups,HasFields,LocalFlag,Values,BitsZero,BitsStale,
                Removals,RemovalSetMatch,EntryCount,PresentObservable,WorldStalePadToo,WorldZero,WorldStale,WorldLength,SelectionDeferred,EmptyRetailEntries;
            public Dictionary<int,TypeStat> Types=new Dictionary<int,TypeStat>();
            public Counter Extra=new Counter(),Missing=new Counter(),Rules=new Counter(),AckLag=new Counter(),Fail=new Counter();
            public List<Dictionary<string,object>> Examples=new List<Dictionary<string,object>>();
        }

        static int Run(string[] args)
        {
            var sw=Stopwatch.StartNew();
            string dir=Arg(args,"--replays")??RetailPaths.Replays,match=Arg(args,"--match");
            string exeDir=Path.GetDirectoryName(typeof(SnapshotGate).Assembly.Location);
            string outPath=Arg(args,"--out")??Path.GetFullPath(Path.Combine(exeDir,@"..\..\..\..\outputs\Data host - snapshot gate.json"));
            var schema=NetworkSchema.Default;
            var files=Directory.GetFiles(dir,"*.clientreplay").Where(f=>match==null || Path.GetFileName(f).Contains(match))
                .Where(f=>ReplayReader.ReadHeader(f).GameplayVersion==410).OrderBy(f=>f).ToArray();
            Out.WriteLine("v410 replays: "+files.Length);
            var modes=new List<string>{"inferred","inferred+raw","inferred+touch","reliable","reliable+raw","fixed-2","fixed-3","redundancy-2+raw","redundancy-3+raw"};
            var results=new ConcurrentDictionary<string,PassStat>();
            var obs=new ConcurrentBag<Counter>();
            var jobs=files.SelectMany(f=>modes.Select(m=>Tuple.Create(f,m))).ToList();
            Action<Tuple<string,string>> one=job=>{
                var st=new PassStat{Mode=job.Item2};
                var t=Stopwatch.StartNew();
                Counter o=job.Item2=="inferred"?new Counter():null;
                try{Pass(job.Item1,schema,st,o);}catch(Exception ex){st.Fail.Add("aborted: "+ex.GetBaseException().Message);Out.WriteLine(ex);}
                if(o!=null)obs.Add(o);
                Out.WriteLine(Path.GetFileName(job.Item1)+" "+job.Item2+": entries "+st.Entries+" present "+Pct(st.Present,st.Entries)+" bits "+Pct(st.BitsStale,st.Entries)+
                    " envelopes "+Pct(st.WorldStale,st.Compared)+" ("+t.Elapsed.TotalSeconds.ToString("0.0")+"s)");
                results[job.Item1+"|"+job.Item2]=st;
            };
            if(args.Contains("--serial"))foreach(var j in jobs)one(j);
            else Parallel.ForEach(jobs,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount-1)},one);

            var merged=modes.ToDictionary(m=>m,m=>Merge(m,results.Where(kv=>kv.Key.EndsWith("|"+m)).Select(kv=>kv.Value)));
            var observations=new Counter();foreach(var c in obs)foreach(var kv in c)observations.Add(kv.Key,kv.Value);
            var report=new Dictionary<string,object>{
                {"generated",DateTime.Now.ToString("s")},
                {"tool","work/arena-native/dataserver/bin/SnapshotGate.exe"},
                {"replays",files.Select(Path.GetFileName).ToList()},
                {"method","Replay field values fed into DataHost.World as server sets; snapshot for the recording client compared with the original envelope. Selection/order, acks, unobservable changes and component payloads are hints (see 'hints')."},
                {"summary",modes.Select(m=>Summary(merged[m])).ToList()},
                {"rules",Rules(merged,observations,schema)},
                {"rawDirtyFields",RawDirtyNames.Keys.OrderBy(k=>k).ToList()},
                {"dataDefaults",DataDefaults(schema)},
                {"observations",observations.OrderBy(k=>k.Key).ToDictionary(k=>k.Key,k=>(object)k.Value)},
                {"typesInferredRaw",merged["inferred+raw"].Types.Values.OrderByDescending(t=>t.Entries).Select(TypeRow).ToList()},
                {"extraInRetailInferredRawTop",Top(merged["inferred+raw"].Extra,40)},
                {"missingInRetailInferredRawTop",Top(merged["inferred+raw"].Missing,40)},
                {"types",merged["inferred"].Types.Values.OrderByDescending(t=>t.Entries).Select(TypeRow).ToList()},
                {"typesReliable",merged["reliable"].Types.Values.OrderByDescending(t=>t.Entries).Select(TypeRow).ToList()},
                {"extraInRetailTop",Top(merged["inferred"].Extra,60)},
                {"missingInRetailTop",Top(merged["inferred"].Missing,60)},
                {"extraInRetailReliableTop",Top(merged["reliable"].Extra,40)},
                {"inferredAckLagTicks",merged["inferred"].AckLag.OrderBy(k=>int.Parse(k.Key)).ToDictionary(k=>k.Key,k=>(object)k.Value)},
                {"failures",merged.ToDictionary(kv=>kv.Key,kv=>(object)kv.Value.Fail)},
                {"examples",merged["inferred"].Examples.Take(60).ToList()},
                {"seconds",Math.Round(sw.Elapsed.TotalSeconds,1)}};
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath,Pretty(new JavaScriptSerializer{MaxJsonLength=int.MaxValue}.Serialize(report)));
            foreach(var m in modes){var s=merged[m];Out.WriteLine(m.PadRight(9)+" entries "+s.Entries+" header "+Pct(s.EntriesMatchedHeader,s.Entries)+" present "+Pct(s.Present,s.Entries)+" obs "+Pct(s.PresentObservable,s.Entries)+
                " groups "+Pct(s.Groups,s.Entries)+" values "+Pct(s.Values,s.Entries)+" entryBits(zero/stale) "+Pct(s.BitsZero,s.Entries)+"/"+Pct(s.BitsStale,s.Entries)+
                " removals "+Pct(s.RemovalSetMatch,s.Compared)+" envelopes(zero/stale) "+Pct(s.WorldZero,s.Compared)+"/"+Pct(s.WorldStale,s.Compared));}
            Out.WriteLine("Report: "+outPath+" ("+sw.Elapsed.TotalSeconds.ToString("0")+"s)");
            return 0;
        }

        // ---------------------------------------------------------------- one replay, one policy
        static void Pass(string path,NetworkSchema schema,PassStat st,Counter obs)
        {
            var records=RecordBytes(path);
            var rw=new ReplayWorld(path,schema);
            var world=new World(schema){QuantizedValues=true};
            string mode=st.Mode;
            int redundancy=mode.StartsWith("redundancy-")?int.Parse(mode.Substring(11,1)):0;
            var client=redundancy>0?world.AddRedundantClient(0,redundancy):world.AddClient(0,mode.StartsWith("reliable"));
            int fixedLag=mode.StartsWith("fixed-")?int.Parse(mode.Substring(6)):0;
            bool encode=!mode.StartsWith("fixed-"),rawHints=mode.EndsWith("+raw"),touchHints=mode.EndsWith("+touch");
            var raw=RawDirty(path,schema);
            int lastTick=-1;
            var prevRemovals=new HashSet<long>();
            foreach(var t in rw.Ticks()){
                st.Envelopes++;
                var env=t.Envelope;
                bool broken=env.Error!=null || t.Errors.Count>0 || t.ByRaw.Any(x=>x==null);
                if(lastTick>=0 && t.Number<=lastTick){st.Fail.Add("tick not increasing");}
                lastTick=t.Number;
                world.BeginFrame(t.Number,t.Ms);
                // --- removals
                foreach(var rem in t.Removed){
                    var e=world[rem.Index];
                    if(e!=null && e.Generation==rem.Record.Generation)world.Remove(e,CopyRemoval(rem.Record));
                }
                // --- entries: spawns, owner, hints, component payloads
                var touched=new Dictionary<int,HashSet<int>>();
                var include=new List<int>();
                foreach(var e in t.Entries){
                    var ent=world[e.Index];
                    if(e.Spawn && (ent==null || ent.Generation!=e.Generation || ent.Schema!=e.Schema)){
                        if(ent!=null){st.Rules.Add("spawn over a live index without a removal");world.Remove(ent);}
                        ent=world.Spawn(e.Schema,e.Index,e.Generation);
                    }
                    if(ent==null){st.Fail.Add("update for unknown entity");continue;}
                    include.Add(e.Index);
                    if(e.HasFields)ent.Owner=e.Local?0:-1;
                    HashSet<int> set;if(!touched.TryGetValue(e.Index,out set))touched[e.Index]=set=new HashSet<int>();
                    var s=e.Schema;int begin=0;bool anyPresent=false;
                    for(int g=0;g<s.GroupEnds.Length;g++){
                        int end=s.GroupEnds[g];bool groupPresent=false;
                        for(int i=begin;i<end;i++)if(e.Present[i]){
                            groupPresent=anyPresent=true;set.Add(i);
                            if(s.Fields[i].ValueType==GameValueType.ModificationId)ent.Touch(i);
                        }
                        if(g>0 && e.GroupDirty[g] && !groupPresent)ent.TouchGroup(g);
                        begin=end;
                    }
                    if(e.HasFields && !anyPresent)ent.TouchGroup(0);
                    if(e.TailBits>0)ent.SetComponentPayload(e.Tail,e.TailBits);
                }
                foreach(var kv in touched){
                    var ent=world[kv.Key];var state=rw.Entity(kv.Key);
                    if(ent==null || state==null || state.Generation!=ent.Generation)continue;
                    bool[] rd;raw.TryGetValue(ent.Schema,out rd);
                    foreach(int slot in kv.Value)
                        if(!ent.SetRaw(slot,state.Values[slot],state.Items[slot],state.Tables[slot]) && rd!=null && rd[slot]){if(rawHints)ent.MarkChanged(slot);else if(touchHints)ent.Touch(slot);}
                }
                if(broken){st.Skipped++;client.Ack(client.LastSeq);world.BuildSnapshot(client,new SnapshotOptions{Include=include,IncludeUnchanged=true,Encode=false});continue;}
                // --- acknowledgement policy
                if(mode.StartsWith("inferred"))InferAck(world,client,t,include,st,raw);
                else if(fixedLag>0){
                    int best=-1;foreach(int q in client.PendingSeqs)if(client.PendingTick(q)<=t.Number-fixedLag)best=Math.Max(best,q);
                    if(best>=0)client.Ack(best);
                }
                // --- selection characterization: dirty entities retail did not send
                if(obs!=null || mode=="reliable"){
                    var all=world.BuildSnapshot(client,new SnapshotOptions{DryRun=true,Encode=false});
                    var sent=new HashSet<int>(include);
                    foreach(var en in all.Entries)if(!sent.Contains(en.Index))st.SelectionDeferred++;
                }
                // --- build and compare
                var raws=env.Entries;
                Snapshot zero=null;
                if(encode)zero=world.BuildSnapshot(client,new SnapshotOptions{Include=include,IncludeUnchanged=true,DryRun=true});
                var snap=world.BuildSnapshot(client,new SnapshotOptions{Include=include,IncludeUnchanged=true,Encode=encode,
                    PadFill=i=>i<raws.Count?raws[i].Data:null,WorldPadFill=WorldOf(records,env.RecordIndex)});
                st.Compared++;
                Compare(st,t,snap,zero,records,obs,schema,prevRemovals,raw);
                prevRemovals=new HashSet<long>(env.Removals.Select(r=>(long)r.Index<<8|r.Generation));
            }
        }

        // Pick the pending snapshot (or none) whose state best explains this envelope. Ties keep the
        // older acknowledgement (acks only move forward, so this keeps later choices open).
        static void InferAck(World world,ClientView client,ReplayTick t,List<int> include,PassStat st,Dictionary<ObjectSchema,bool[]> raw)
        {
            var cands=new List<int>{-1};cands.AddRange(client.PendingSeqs);
            int best=-1;long bestScore=long.MaxValue;
            foreach(int q in cands){
                var s=world.BuildSnapshot(client,new SnapshotOptions{Include=include,IncludeUnchanged=true,DryRun=true,Encode=false,AssumeAck=q});
                long score=Score(s,t,raw);
                if(score<bestScore){bestScore=score;best=q;}
            }
            if(best>=0){st.AckLag.Add((t.Number-client.PendingTick(best)).ToString());client.Ack(best);}
        }
        static long Score(Snapshot s,ReplayTick t,Dictionary<ObjectSchema,bool[]> raw)
        {
            long score=0;
            var a=new HashSet<long>(s.Removals.Select(r=>(long)r.Index<<8|r.Generation));
            var b=new HashSet<long>(t.Envelope.Removals.Select(r=>(long)r.Index<<8|r.Generation));
            score+=a.Count(x=>!b.Contains(x))*4+b.Count(x=>!a.Contains(x))*4;
            int n=Math.Min(s.Entries.Count,t.Entries.Count);
            score+=Math.Abs(s.Entries.Count-t.Entries.Count)*20;
            for(int i=0;i<n;i++){
                var x=s.Entries[i];var y=t.Entries[i];
                if(x.Spawn!=y.Spawn)score+=20;
                if(x.HasFields!=y.HasFields)score+=2;
                bool[] rd;raw.TryGetValue(y.Schema,out rd);
                for(int k=0;k<x.Present.Length && k<y.Present.Length;k++)if(x.Present[k]!=y.Present[k] && (rd==null || !rd[k]))score++;
                for(int g=1;g<x.GroupDirty.Length && g<y.GroupDirty.Length;g++)if(x.GroupDirty[g]!=y.GroupDirty[g])score++;
            }
            return score;
        }

        static void Compare(PassStat st,ReplayTick t,Snapshot snap,Snapshot zero,Dictionary<int,byte[]> records,Counter obs,NetworkSchema schema,HashSet<long> prevRemovals,Dictionary<ObjectSchema,bool[]> rawDirty)
        {
            var env=t.Envelope;
            // removals
            st.Removals+=env.Removals.Count;
            var mine=snap.Removals.Select(r=>(long)r.Index<<8|r.Generation).ToList();
            var theirs=env.Removals.Select(r=>(long)r.Index<<8|r.Generation).ToList();
            if(mine.SequenceEqual(theirs))st.RemovalSetMatch++;
            else if(new HashSet<long>(mine).SetEquals(theirs))st.Rules.Add("removal set equal, order differs");
            else{
                foreach(var x in theirs.Except(mine))st.Rules.Add(prevRemovals.Contains(x)?"retail removal not produced (resend)":"retail removal not produced (first)");
                foreach(var x in mine.Except(theirs))st.Rules.Add("produced removal retail did not send");
            }
            if(snap.Entries.Count==t.Entries.Count)st.EntryCount++;
            int n=Math.Min(snap.Entries.Count,t.Entries.Count);
            for(int i=0;i<n;i++){
                var x=snap.Entries[i];var y=t.Entries[i];
                var ts=Stat(st,y.Schema);
                st.Entries++;ts.Entries++;if(y.Spawn)ts.Spawns++;
                if(!y.HasFields && y.TailBits==0)st.EmptyRetailEntries++;
                bool header=x.Index==y.Index && x.Spawn==y.Spawn && x.Generation==y.Generation && x.Wire==y.Wire;
                if(header){st.EntriesMatchedHeader++;ts.Header++;}
                else{Ex(st,t,y,"header","ours spawn="+x.Spawn+" gen="+x.Generation);continue;}
                if(x.HasFields==y.HasFields){st.HasFields++;ts.HasFields++;}
                else st.Rules.Add(y.HasFields?"retail HasFields=1, ours 0":"retail HasFields=0, ours 1"+(y.Spawn?" (spawn)":""));
                bool localOk=!y.HasFields || x.Local==y.Local;
                if(localOk){st.LocalFlag++;ts.Local++;}
                bool groups=true;
                if(y.HasFields)for(int g=1;g<y.GroupDirty.Length;g++)if(x.GroupDirty[g]!=y.GroupDirty[g]){groups=false;st.Rules.Add("group dirty differs ("+(y.GroupDirty[g]?"retail 1":"retail 0")+")");}
                if(groups){st.Groups++;ts.Groups++;}
                bool present=true,values=true,observable=true;bool[] rdy;rawDirty.TryGetValue(y.Schema,out rdy);
                for(int k=0;k<y.Present.Length;k++){
                    bool a=x.Present[k] && x.HasFields,b=y.Present[k] && y.HasFields;
                    if(a!=b){
                        present=false;var f=y.Schema.Fields[k];if(rdy==null || !rdy[k])observable=false;
                        string key=(y.Schema.Name??"?")+"."+f.Label+(y.Spawn?" [spawn]":" [update]");
                        if(b){st.Extra.Add(key);
                            if(y.Spawn)st.Rules.Add(y.Values[k].Equals(f.Default)?"spawn: retail sends a field at its default value":"spawn: retail sends field we consider default (?)");
                            else st.Rules.Add("update: retail resends a field unchanged vs baseline");}
                        else{st.Missing.Add(key);st.Rules.Add(y.Spawn?"spawn: retail omits a non-default field":"update: retail omits a field that differs from baseline");}
                    }
                    else if(a && !SameValue(x,y,k)){values=false;st.Rules.Add("value differs ("+y.Schema.Fields[k].ValueType+")");}
                }
                if(present){st.Present++;ts.Present++;}
                if(observable)st.PresentObservable++;
                if(present && values){st.Values++;ts.Values++;}
                if(!present && st.Examples.Count<60)Ex(st,t,y,"present","retail ["+string.Join(",",y.PresentSlots().Select(k=>y.Schema.Fields[k].Label))+"] ours ["+string.Join(",",x.PresentSlots().Where(k=>x.HasFields).Select(k=>x.Schema.Fields[k].Label))+"]");
                if(snap.EntryBytes.Count>i){
                    var raw=env.Entries[i];
                    if(Same(raw.Data,raw.LengthBits,snap.EntryBytes[i],snap.EntryBits[i],true)){st.BitsStale++;ts.BitsStale++;}
                    if(zero!=null && zero.EntryBytes.Count>i && Same(raw.Data,raw.LengthBits,zero.EntryBytes[i],zero.EntryBits[i],false)){st.BitsZero++;ts.BitsZero++;}
                }
            }
            if(snap.WorldBytes!=null){
                byte[] rec;
                if(records.TryGetValue(env.RecordIndex,out rec)){
                    int bits=rec[1]|rec[2]<<8;
                    var world=new byte[rec.Length-3];Array.Copy(rec,3,world,0,world.Length);
                    if(bits==snap.WorldBits)st.WorldLength++;
                    if(bits==snap.WorldBits && Same(world,bits,snap.WorldBytes,snap.WorldBits,true))st.WorldStalePadToo++;
                    if(bits==snap.WorldBits && Same(world,bits,snap.WorldBytes,snap.WorldBits,false))st.WorldStale++;
                    else if(bits==snap.WorldBits){
                        int d=FirstDiff(world,snap.WorldBytes,bits);
                        st.Rules.Add("envelope differs at "+(d<64?"header (bit "+d+")":"removal payload or entry region")+(snap.EntryBytes.Count==env.Entries.Count && Enumerable.Range(0,env.Entries.Count).All(i=>Same(env.Entries[i].Data,env.Entries[i].LengthBits,snap.EntryBytes[i],snap.EntryBits[i],true))?" [all entries identical]":""));
                    }
                    if(zero!=null && bits==zero.WorldBits && Same(world,bits,zero.WorldBytes,zero.WorldBits,false))st.WorldZero++;
                }
            }
            if(obs!=null)Observe(obs,t,schema);
        }

        // Retail-side facts that need no World (collected once, in the inferred pass).
        static void Observe(Counter o,ReplayTick t,NetworkSchema schema)
        {
            var env=t.Envelope;
            o.Add("envelopes");
            bool sorted=true;for(int i=1;i<t.Entries.Count;i++)if(t.Entries[i].Index<=t.Entries[i-1].Index)sorted=false;
            if(sorted)o.Add("order: envelopes with entries in ascending index order");
            var spawnsFirst=true;bool seenUpdate=false;foreach(var e in t.Entries){if(!e.Spawn)seenUpdate=true;else if(seenUpdate)spawnsFirst=false;}
            if(spawnsFirst)o.Add("order: envelopes with all spawns before all updates");
            var groups=t.Entries.GroupBy(e=>e.Index).Where(g=>g.Count()>1).ToList();
            foreach(var g in groups){
                o.Add("duplicate: entity entries repeated within one envelope");
                var idx=Enumerable.Range(0,t.Entries.Count).Where(i=>t.ByRaw[i]!=null && t.ByRaw[i].Index==g.Key).ToList();
                bool same=idx.Skip(1).All(i=>Same(env.Entries[i].Data,env.Entries[i].LengthBits,env.Entries[idx[0]].Data,env.Entries[idx[0]].LengthBits,true));
                o.Add(same?"duplicate: repeated entries bit-identical":"duplicate: repeated entries differ");
                o.Add("duplicate type: "+(g.First().Schema.Name??"?"));
            }
            foreach(var e in t.Entries){
                o.Add("entries");
                if(e.HasComponents)o.Add("component flag set");
                if(e.Spawn){o.Add("spawn entries");if(!e.HasFields)o.Add("spawn without fields block");}
                if(!e.HasFields && e.TailBits==0)o.Add("empty entries (no fields, no component payload)");
                if(!e.HasFields && e.TailBits==0)o.Add("empty entry type: "+(e.Schema.Name??"?"));
                if(e.HasFields && !e.PresentSlots().Any()){
                    o.Add("HasFields with no present field");
                    bool hiddenExists=e.Schema.Fields.Any(f=>!f.SentTo(e.Local));
                    o.Add(hiddenExists?"HasFields-no-present: type has fields hidden from this audience":"HasFields-no-present: every field visible (unexplained)");
                }
                if(e.HasFields){
                    var s=e.Schema;int begin=s.GroupEnds[0];
                    for(int g=1;g<s.GroupEnds.Length;g++){
                        int end=s.GroupEnds[g];
                        if(e.GroupDirty[g] && !Enumerable.Range(begin,end-begin).Any(k=>e.Present[k])){
                            o.Add("group dirty with no present field");
                            bool hidden=Enumerable.Range(begin,end-begin).Any(k=>!s.Fields[k].SentTo(e.Local));
                            bool modOnly=Enumerable.Range(begin,end-begin).All(k=>s.Fields[k].ValueType==GameValueType.ModificationId || !s.Fields[k].SentTo(e.Local));
                            o.Add(hidden?"group-dirty-empty: group has fields hidden from this audience":"group-dirty-empty: all group fields visible (unexplained)");
                        }
                        begin=end;
                    }
                }
                if(e.Spawn && e.HasFields)foreach(int k in e.PresentSlots())if(e.Values[k].Equals(e.Schema.Fields[k].Default) && e.Schema.Fields[k].ValueType!=GameValueType.StateList && e.Schema.Fields[k].ValueType!=GameValueType.ModificationId)
                    o.Add("spawn field sent at default: "+(e.Schema.Name??"?")+"."+e.Schema.Fields[k].Label);
            }
            foreach(var r in env.Removals)o.Add(r.HasPayload?(r.Typed?"removal typed payload":"removal untyped payload"):"removal no payload");
            o.Add("ms-tick residual "+(env.Ms-(int)Math.Round(env.Tick*1000.0/29.5)).ToString());
        }

        // Raw-dirty fields: resent with an identical value in 6+ consecutive sends (far beyond any ack
        // window), i.e. the server marks them dirty on sub-quantum changes of the raw value.
        static readonly ConcurrentDictionary<string,byte> RawDirtyNames=new ConcurrentDictionary<string,byte>();
        static readonly ConcurrentDictionary<string,Dictionary<ObjectSchema,bool[]>> rawCache=new ConcurrentDictionary<string,Dictionary<ObjectSchema,bool[]>>();
        static Dictionary<ObjectSchema,bool[]> RawDirty(string path,NetworkSchema schema)
        {
            return rawCache.GetOrAdd(path,p=>{
                var streak=new Dictionary<long,int>();var last=new Dictionary<long,GameValue>();var hits=new Dictionary<ObjectSchema,int[]>();
                foreach(var t in new ReplayWorld(p,schema).Ticks())foreach(var e in t.Entries){
                    if(!e.HasFields)continue;
                    foreach(int k in e.PresentSlots()){
                        var f=e.Schema.Fields[k];
                        if(f.ValueType==GameValueType.StateList || f.ValueType==GameValueType.GameValueList || f.ValueType==GameValueType.ModificationId)continue;
                        long key=((long)e.Index<<40)|((long)e.Generation<<32)|(uint)k;
                        GameValue pv;int st;
                        if(e.Spawn){streak[key]=0;last[key]=e.Values[k];continue;}
                        streak[key]=st=last.TryGetValue(key,out pv) && pv.Equals(e.Values[k])?(streak.TryGetValue(key,out st)?st+1:1):0;
                        last[key]=e.Values[k];
                        if(st==6){int[] h;if(!hits.TryGetValue(e.Schema,out h))hits[e.Schema]=h=new int[e.Schema.Fields.Length];h[k]++;}
                    }
                }
                var r=new Dictionary<ObjectSchema,bool[]>();
                foreach(var kv in hits){
                    var b=new bool[kv.Value.Length];
                    for(int k=0;k<b.Length;k++)if(kv.Value[k]>=2){b[k]=true;RawDirtyNames[(kv.Key.Name??"?")+"."+kv.Key.Fields[k].Label]=0;}
                    r[kv.Key]=b;
                }
                return r;
            });
        }

        // ---------------------------------------------------------------- helpers
        static bool SameValue(EntityEntry x,EntityEntry y,int k)
        {
            if(!x.Values[k].Equals(y.Values[k]))return false;
            var f=y.Schema.Fields[k];
            if(f.ValueType==GameValueType.GameValueList)return ValueOps.ItemsEqual(x.Items[k],y.Items[k]);
            if(f.ValueType==GameValueType.StateList){
                var a=x.Items[k]??new GameValue[0];var b=y.Items[k]??new GameValue[0];
                if(a.Length!=b.Length)return false;
                for(int i=0;i<a.Length;i++){
                    if(a[i].Type!=b[i].Type)return false;
                    if(a[i].Type!=GameValueType.StateTableId && !a[i].Equals(b[i]))return false;
                }
                if(f.ElementType==GameValueType.StateTableId)
                    for(int i=0;i<a.Length;i++)if(a[i].Type!=GameValueType.None && !NestedSame(x.Tables[k][i],y.Tables[k][i]))return false;
            }
            return true;
        }
        static bool NestedSame(StateTable a,StateTable b)
        {
            if((a==null || a.Schema==null) && (b==null || b.Schema==null))return true;
            if(a==null || b==null || a.Schema!=b.Schema)return false;
            for(int i=0;i<a.Present.Length;i++){
                if(a.Present[i]!=b.Present[i])return false;
                if(a.Present[i] && !a.Values[i].Equals(b.Values[i]))return false;
            }
            for(int g=1;g<a.GroupDirty.Length;g++)if(a.GroupDirty[g]!=b.GroupDirty[g])return false;
            return true;
        }

        static RemovalRecord CopyRemoval(RemovalRecord r)
        {
            var c=new RemovalRecord{Index=r.Index,Generation=r.Generation,HasPayload=r.HasPayload,Typed=r.Typed,Wire=r.Wire};
            c.Fields.AddRange(r.Fields);
            return r.HasPayload?c:null;
        }

        // kind-2 record payloads by record index (the world envelope bytes as received).
        static Dictionary<int,byte[]> RecordBytes(string path)
        {
            var file=File.ReadAllBytes(path);var map=new Dictionary<int,byte[]>();
            int offset=4+(BitConverter.ToInt32(file,0)+7)/8,record=0;
            while(file.Length-offset>=13){
                byte kind=file[offset];int bits=BitConverter.ToInt32(file,offset+9);offset+=13;
                int size=(bits+7)/8;if(bits<0 || offset+size>file.Length)break;
                if(kind==2 && bits>=24 && file[offset]==65){var b=new byte[size];Array.Copy(file,offset,b,0,size);map[record]=b;}
                offset+=size;record++;
            }
            return map;
        }

        // Bit comparison over the first n bits; withPad also compares the bits up to the byte boundary.
        static bool Same(byte[] a,int alen,byte[] b,int blen,bool withPad)
        {
            if(alen!=blen)return false;
            int n=withPad?((alen+7)/8)*8:alen;
            if(a.Length*8<n || b.Length*8<n){n=alen;}
            for(int i=0;i<n/8;i++)if(a[i]!=b[i])return false;
            for(int i=(n/8)*8;i<n;i++)if(((a[i>>3]^b[i>>3])>>(i&7)&1)!=0)return false;
            return true;
        }

        static byte[] WorldOf(Dictionary<int,byte[]> records,int index){byte[] r;if(!records.TryGetValue(index,out r))return null;var w=new byte[r.Length-3];Array.Copy(r,3,w,0,w.Length);return w;}
        static int FirstDiff(byte[] a,byte[] b,int n){for(int i=0;i<n;i++)if((((a[i>>3]^b[i>>3])>>(i&7))&1)!=0)return i;return -1;}
        static TypeStat Stat(PassStat st,ObjectSchema s)
        {
            TypeStat t;if(!st.Types.TryGetValue(s.TypeId,out t))st.Types[s.TypeId]=t=new TypeStat{TypeId=s.TypeId,Name=s.Name};
            return t;
        }
        static void Ex(PassStat st,ReplayTick t,EntityEntry y,string kind,string detail)
        {
            if(st.Examples.Count>=60)return;
            st.Examples.Add(new Dictionary<string,object>{{"tick",t.Number},{"kind",kind},{"entity",y.Index},{"spawn",y.Spawn},{"local",y.Local},{"type",y.Schema.Name},{"detail",detail}});
        }

        static PassStat Merge(string mode,IEnumerable<PassStat> list)
        {
            var m=new PassStat{Mode=mode};
            foreach(var s in list){
                foreach(var f in typeof(PassStat).GetFields())if(f.FieldType==typeof(long))f.SetValue(m,(long)f.GetValue(m)+(long)f.GetValue(s));
                foreach(var kv in s.Types){TypeStat a;if(!m.Types.TryGetValue(kv.Key,out a))m.Types[kv.Key]=a=new TypeStat{TypeId=kv.Value.TypeId,Name=kv.Value.Name};
                    foreach(var f in typeof(TypeStat).GetFields())if(f.FieldType==typeof(long))f.SetValue(a,(long)f.GetValue(a)+(long)f.GetValue(kv.Value));}
                foreach(var p in new[]{Tuple.Create(m.Extra,s.Extra),Tuple.Create(m.Missing,s.Missing),Tuple.Create(m.Rules,s.Rules),Tuple.Create(m.AckLag,s.AckLag),Tuple.Create(m.Fail,s.Fail)})
                    foreach(var kv in p.Item2)p.Item1.Add(kv.Key,kv.Value);
                m.Examples.AddRange(s.Examples.Take(15));
            }
            return m;
        }

        static Dictionary<string,object> Summary(PassStat s)
        {
            return new Dictionary<string,object>{
                {"baselinePolicy",s.Mode},{"envelopes",s.Envelopes},{"envelopesCompared",s.Compared},{"envelopesSkippedDecodeErrors",s.Skipped},
                {"entries",s.Entries},{"headerMatch",R(s.EntriesMatchedHeader,s.Entries)},{"hasFieldsMatch",R(s.HasFields,s.Entries)},{"localFlagMatch",R(s.LocalFlag,s.Entries)},
                {"groupDirtyMatch",R(s.Groups,s.Entries)},{"presentSetMatch",R(s.Present,s.Entries)},{"presentSetMatchExcludingRawDirtyFields",R(s.PresentObservable,s.Entries)},{"presentAndValuesMatch",R(s.Values,s.Entries)},
                {"entryBitIdenticalZeroPad",R(s.BitsZero,s.Entries)},{"entryBitIdenticalStalePad",R(s.BitsStale,s.Entries)},
                {"removalListMatch",R(s.RemovalSetMatch,s.Compared)},{"entryCountMatch",R(s.EntryCount,s.Compared)},
                {"envelopeLengthMatch",R(s.WorldLength,s.Compared)},{"envelopePayloadBitsIdenticalZeroEntryPad",R(s.WorldZero,s.Compared)},{"envelopePayloadBitsIdenticalStaleEntryPad",R(s.WorldStale,s.Compared)},{"envelopeIdenticalIncludingFinalPadBits",R(s.WorldStalePadToo,s.Compared)},
                {"selectionDeferredEntities",s.SelectionDeferred},{"retailEmptyEntries",s.EmptyRetailEntries},
                {"mismatchClasses",s.Rules.OrderByDescending(k=>k.Value).ToDictionary(k=>k.Key,k=>(object)k.Value)}};
        }
        static Dictionary<string,object> TypeRow(TypeStat t)
        {
            return new Dictionary<string,object>{{"typeId",t.TypeId},{"name",t.Name},{"entries",t.Entries},{"spawns",t.Spawns},
                {"header",R(t.Header,t.Entries)},{"hasFields",R(t.HasFields,t.Entries)},{"groups",R(t.Groups,t.Entries)},{"present",R(t.Present,t.Entries)},
                {"values",R(t.Values,t.Entries)},{"bitsZeroPad",R(t.BitsZero,t.Entries)},{"bitsStalePad",R(t.BitsStale,t.Entries)}};
        }
        static Dictionary<string,object> Top(Counter c,int n){return c.OrderByDescending(k=>k.Value).Take(n).ToDictionary(k=>k.Key,k=>(object)k.Value);}

        // Written-out rules (numbers filled from the passes).
        static List<object> Rules(Dictionary<string,PassStat> m,Counter o,NetworkSchema schema)
        {
            Func<string,long> O=k=>{long v;return o.TryGetValue(k,out v)?v:0;};
            Func<string,string,long> C=(mode,k)=>{long v;return m[mode].Rules.TryGetValue(k,out v)?v:0;};
            Func<string,double> Obs=mode=>R(m[mode].PresentObservable,m[mode].Entries);
            Func<string,double> Hdr=mode=>R(m[mode].EntriesMatchedHeader,m[mode].Entries);
            var inf=m["inferred"];var touch=m["inferred+touch"];
            return new List<object>{
                Rule("baseline-acknowledged","Updates are deltas against the client's ACKNOWLEDGED state, not the last sent state. A changed field is resent in every entry of that entity until a snapshot carrying it is acknowledged (typically 2-3 ticks later); spawns are repeated with full state until acknowledged (so the same spawn header appears ~3 times); removals are repeated until acknowledged. World: AddClient(id,reliable:false) + ClientView.Ack(seq). The existing host sends ReliableOrdered, where AddClient(id) (ack on send) is correct and cheaper.",
                    new Dictionary<string,object>{
                        {"headerMatch",new Dictionary<string,object>{{"inferredAck",Hdr("inferred")},{"reliable(lastSent)",Hdr("reliable")},{"fixedLag2",Hdr("fixed-2")},{"fixedLag3",Hdr("fixed-3")},{"perEntityRedundancy2",Hdr("redundancy-2+raw")},{"perEntityRedundancy3",Hdr("redundancy-3+raw")}}},
                        {"presentMatchExcludingRawDirtyFields",new Dictionary<string,object>{{"inferredAck",Obs("inferred")},{"reliable(lastSent)",Obs("reliable")},{"fixedLag2",Obs("fixed-2")},{"fixedLag3",Obs("fixed-3")},{"perEntityRedundancy2",Obs("redundancy-2+raw")},{"perEntityRedundancy3",Obs("redundancy-3+raw")}}},
                        {"removalListMatch",new Dictionary<string,object>{{"inferredAck",R(inf.RemovalSetMatch,inf.Compared)},{"reliable",R(m["reliable"].RemovalSetMatch,m["reliable"].Compared)}}},
                        {"inferredAckLagTicks","see inferredAckLagTicks (mode 2-3 ticks)"}}),
                Rule("raw-dirty","Continuously simulated fields (AimDirection/AimLength(+Offset), Velocity, Latency, MovementSpeed, IsCasting/IsPostCasting/CastingAbility*, status bools, ...) are dirtied whenever the server writes a different raw value, even when the quantized network value is unchanged (or a bool flips and flips back within the tick). They are then sent every tick with an identical value while the raw value keeps moving. World: Entity.MarkChanged(slot). In replays these changes are unobservable; '+touch' feeds them as this-frame hints (upper bound), '+raw' as MarkChanged (resend-until-ack, which over-predicts trailing resends: retail appears to send these only in the ticks they are dirty).",
                    new Dictionary<string,object>{{"rawDirtyFieldCount",RawDirtyNames.Count},{"presentMatch",new Dictionary<string,object>{{"noHints",R(inf.Present,inf.Entries)},{"markChangedHints",R(m["inferred+raw"].Present,m["inferred+raw"].Entries)},{"touchHints",R(touch.Present,touch.Entries)}}}}),
                Rule("spawn-full-state","A spawn carries every field (for the recipient's audience) whose value differs from the NetworkStructure default, plus every StateList/GameValueList field even when empty (count 0); scalar fields at their default are omitted. Data (Gameplay.go.bin) state defaults equal NetworkStructure defaults for every parsed field (see dataDefaults). World.SpawnSendsEmptyLists.",
                    new Dictionary<string,object>{{"retailScalarFieldsAtDefaultOnSpawn(inferred+touch)",C("inferred+touch","spawn: retail sends a field at its default value")},{"retailOmitsNonDefaultSpawnField",C("inferred+touch","spawn: retail omits a non-default field")}}),
                Rule("spawn-fields-block","Every spawn carries HasFields=1 (even with zero present fields).",new Dictionary<string,object>{{"spawns",O("spawn entries")},{"spawnsWithoutFieldsBlock",O("spawn without fields block")}}),
                Rule("component-flag","The component-section flag after the fields is always 1 in v410; payload bits follow when the entity's components have data this tick (opaque Tail here).",new Dictionary<string,object>{{"entries",O("entries")},{"flagSet",O("component flag set")}}),
                Rule("hidden-dirty","HasFields and group dirty bits follow ANY field change of the entity/group, including fields the recipient does not get (LocalUser vs OtherUsers, Code-sync): retail then sends HasFields=1 / group dirty=1 with no present bits. The World derives this from full server state (all audiences); in replays it is unobservable and fed as TouchGroup hints.",
                    new Dictionary<string,object>{{"HasFieldsNoPresent",O("HasFields with no present field")},{"explainedByHiddenFields",O("HasFields-no-present: type has fields hidden from this audience")},{"unexplained(all fields visible; likely change-and-revert within a tick)",O("HasFields-no-present: every field visible (unexplained)")},
                        {"groupDirtyNoPresent",O("group dirty with no present field")},{"groupExplainedByHiddenFields",O("group-dirty-empty: group has fields hidden from this audience")},{"groupUnexplained",O("group-dirty-empty: all group fields visible (unexplained)")},
                        {"groupDirtyMatch(inferred)",R(inf.Groups,inf.Entries)},{"hasFieldsMatch(inferred)",R(inf.HasFields,inf.Entries)}}),
                Rule("local","Local=1 exactly for entities owned by the recipient (its user, champion and their children); Local selects LocalUser vs OtherUsers fields. World: Entity.Owner = client id.",new Dictionary<string,object>{{"localFlagMatchInferred",R(inf.LocalFlag,inf.Entries)}}),
                Rule("stale-pad-bits","Retail reuses its write buffers: alignment padding (unranged Float/Vector values) and the bits after an entry's / envelope's last bit keep stale content. Bit-identical output needs the prior buffer (SnapshotOptions.PadFill / WorldPadFill); the client ignores pad bits, so the host can write zeros.",
                    new Dictionary<string,object>{{"entryBitIdentical(zeroPad)",R(touch.BitsZero,touch.Entries)},{"entryBitIdentical(stalePad)",R(touch.BitsStale,touch.Entries)},{"envelopeBitIdentical(stalePad)",R(touch.WorldStale,touch.Compared)}}),
                Rule("selection-and-order","Which entities ride an envelope, and in what order, is a retail scheduler decision not reproduced here (the gate replays retail's choice via SnapshotOptions.Include). Order is not by index; spawns usually come first. About a third of entries are 'empty' (no fields, no component bits), mostly per-champion system objects (AbilityStateSystem, BattleriteStateSystem, ArenaItemSystem, ArenaInventoryManagerBuff); some entities (MirrorImage, ThePrestige, Pixie) appear twice in one envelope. Deferral of dirty entities is unobservable from a client recording (fields only change when retail sent them).",
                    new Dictionary<string,object>{{"envelopes",O("envelopes")},{"ascendingIndexOrder",O("order: envelopes with entries in ascending index order")},{"spawnsBeforeUpdates",O("order: envelopes with all spawns before all updates")},
                        {"emptyEntries",O("empty entries (no fields, no component payload)")},{"duplicateEntries",O("duplicate: entity entries repeated within one envelope")},{"duplicatesBitIdentical",O("duplicate: repeated entries bit-identical")}}),
                Rule("timing","Envelope ms is an independent server clock (it drifts against tick*1000/29.5 by tens to thousands of ms; see observations 'ms-tick residual'); the World takes tick and ms from the caller (BeginFrame(tick,ms)).",null),
                Rule("residual","Remaining mismatches with the best policy (inferred+touch): fields resent/omitted relative to the single per-tick acknowledgement (the real ack timing per envelope is unknown), nested StateList<StateTableId> element deltas, and the unexplained HasFields/group bits above.",
                    new Dictionary<string,object>{{"mismatchClasses","summary[inferred+touch].mismatchClasses"}}),
            };
        }
        static Dictionary<string,object> Rule(string id,string text,Dictionary<string,object> ev){return new Dictionary<string,object>{{"id",id},{"rule",text},{"evidence",ev}};}

        // Data (Gameplay.go.bin) state defaults vs NetworkStructure defaults for every networked type.
        static Dictionary<string,object> DataDefaults(NetworkSchema schema)
        {
            var res=new Dictionary<string,object>();
            try{
                var cat=RetailCatalog.Load(RetailPaths.GameRoot);
                long types=0,fields=0,parsed=0,equal=0;var diffs=new List<string>();
                foreach(var s in schema.Types){
                    RetailType t;if(s==null || !cat.TryGet(s.TypeId,out t))continue;
                    types++;
                    foreach(var f in s.Fields){
                        RetailState st;if(f.Name==null || !t.TryState(f.Name,out st))continue;
                        fields++;GameValue v;
                        if(!ValueOps.TryParseDefault(st,f,out v))continue;
                        parsed++;if(v.Equals(f.Default))equal++;else if(diffs.Count<40)diffs.Add(t.Name+"."+f.Name+": data "+st.Value+" vs network "+f.Default);
                    }
                }
                res["networkedTypesWithData"]=types;res["fieldsWithDataState"]=fields;res["parsed"]=parsed;res["equalToNetworkDefault"]=equal;res["differences"]=diffs;
            }catch(Exception ex){res["error"]=ex.GetBaseException().Message;}
            return res;
        }

        static double R(long a,long b){return b==0?0:Math.Round((double)a/b,6);}
        static string Pct(long a,long b){return b==0?"-":(100.0*a/b).ToString("0.00")+"%";}
        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}
        static string Pretty(string json)
        {
            var sb=new System.Text.StringBuilder();int depth=0;bool str=false;
            for(int i=0;i<json.Length;i++){
                char c=json[i];
                if(str){sb.Append(c);if(c=='\\'){sb.Append(json[++i]);}else if(c=='"')str=false;continue;}
                switch(c){
                    case '"':str=true;sb.Append(c);break;
                    case '{':case '[':sb.Append(c);depth++;if(depth<=3){sb.Append('\n').Append(' ',depth*2);}break;
                    case '}':case ']':if(depth<=3){sb.Append('\n').Append(' ',(depth-1)*2);}depth--;sb.Append(c);break;
                    case ',':sb.Append(c);if(depth<=3){sb.Append('\n').Append(' ',depth*2);}break;
                    default:sb.Append(c);break;
                }
            }
            return sb.ToString();
        }
    }
}
