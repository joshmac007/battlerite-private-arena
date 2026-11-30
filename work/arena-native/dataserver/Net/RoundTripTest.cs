// Gate for the generic codec: decode every entity entry of every v410 replay with EntityCodec,
// re-encode it with the retail GameValueSerializer, and require identical bit length and bits.
// No-padFill check: every entry is also encoded with no padFill (pad bits 0x00 and 0xFF); both must have
// the original length and match the original in every bit except the pad bits (where 0x00 and 0xFF
// encodes differ). Catches writer-capacity truncation (entries over 512 bits) and any other dependence
// on the original bytes.
// Usage: RoundTripTest.exe [--all] [--replays <dir>] [--out <json>] [--serial]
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
    static class RoundTripTest
    {
        // Retail code redirects Console.Out while decoding; keep our own handle on stdout.
        internal static string ToolName="work/arena-native/dataserver/bin/RoundTripTest.exe";
        internal static NetworkSchema LastSchema;
        internal static readonly TextWriter Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
        static int Main(string[] args)
        {
            RetailBoot.Install();
            return Run(args);
        }

        sealed class TypeStat {public int TypeId;public string Name;public long Checked,Identical,Failed,DecodeFailed,WithTail,WithComponents,WithComponentPayload,ComponentBits,Spawns,Local;}
        sealed class FileResult
        {
            public string File;public int Version;public string MatchType;public bool Selected;public string HeaderError;
            public long Envelopes,EnvelopeErrors,Entries,Decoded,DecodeFailed,Identical,Mismatched,EncodeFailed,WithTail,WithComponents,WithComponentPayload,WithPadding,StalePadding,
                UnknownIndexUpdates,Removals,RemovalPayloads,TypedRemovals,EnvelopesWithTrailingBits,
                NoPadFillChecked,NoPadFillMatch,NoPadFillMismatch,Over512Bits,Over512NoPadFillMatch;
            public double Seconds;
            public Dictionary<int,TypeStat> Types=new Dictionary<int,TypeStat>();
            public List<Dictionary<string,object>> Examples=new List<Dictionary<string,object>>(),NotLiveExamples=new List<Dictionary<string,object>>();
            public Dictionary<string,long> FailureClasses=new Dictionary<string,long>();
            // component section
            public long TailsFromValues,TailsFromValuesIdentical,TailsWithRaw,TailBits,TailBitsDecoded;
            public Dictionary<string,CompStat> Components=new Dictionary<string,CompStat>();
            public Dictionary<string,long> RawReasons=new Dictionary<string,long>();
            public PosStat Positions=new PosStat();
        }
        sealed class CompStat {public string Name;public int ComponentTypeId;public long Payloads,Bits,InIdenticalEntries,WithPosition,Raw;public HashSet<string> EntityTypes=new HashSet<string>();}
        sealed class PosStat
        {
            public long Samples,Compared,Exact,Within1mm,Within1cm,NoDecodedPosition,EntityNotLive,TypeMismatch,AfterRemoval,AfterRemovalMatchesFinal;public double MaxError;
            public List<Dictionary<string,object>> Examples=new List<Dictionary<string,object>>(),NotLiveExamples=new List<Dictionary<string,object>>();
            public void Add(PosStat o)
            {
                Samples+=o.Samples;Compared+=o.Compared;Exact+=o.Exact;Within1mm+=o.Within1mm;Within1cm+=o.Within1cm;NoDecodedPosition+=o.NoDecodedPosition;AfterRemoval+=o.AfterRemoval;AfterRemovalMatchesFinal+=o.AfterRemovalMatchesFinal;
                EntityNotLive+=o.EntityNotLive;TypeMismatch+=o.TypeMismatch;MaxError=Math.Max(MaxError,o.MaxError);
                foreach(var x in o.Examples)if(Examples.Count<30)Examples.Add(x);
                foreach(var x in o.NotLiveExamples)if(NotLiveExamples.Count<30)NotLiveExamples.Add(x);
            }
        }
        // Character positions from outputs/Data host - v410 projectile tracks.jsonl (older tooling):
        // recording -> tick -> (index, generation, type, x, y) samples.
        struct PosSample {public int Index,Gen,Type;public float X,Y;public string Source;}
        static Dictionary<string,Dictionary<int,List<PosSample>>> LoadTracks(string path)
        {
            var res=new Dictionary<string,Dictionary<int,List<PosSample>>>();
            if(path==null || !File.Exists(path))return res;
            var js=new JavaScriptSerializer{MaxJsonLength=int.MaxValue};
            var seen=new HashSet<string>();
            Func<object,float> F=o=>Convert.ToSingle(o,System.Globalization.CultureInfo.InvariantCulture);
            foreach(var line in File.ReadLines(path)){
                if(line.Length==0)continue;
                var d=js.Deserialize<Dictionary<string,object>>(line);
                string rec=(string)d["recording"];
                Dictionary<int,List<PosSample>> byTick;if(!res.TryGetValue(rec,out byTick))res[rec]=byTick=new Dictionary<int,List<PosSample>>();
                Action<object[],int,int,object,object,string> add=(ent,type,tick,x,y,src)=>{
                    if(x==null || y==null || ent==null)return;
                    int idx=Convert.ToInt32(ent[0]),gen=Convert.ToInt32(ent[1]);
                    string key=rec+"/"+idx+"/"+gen+"/"+tick;
                    if(!seen.Add(key))return;
                    List<PosSample> l;if(!byTick.TryGetValue(tick,out l))byTick[tick]=l=new List<PosSample>();
                    l.Add(new PosSample{Index=idx,Gen=gen,Type=type,X=F(x),Y=F(y),Source=src});
                };
                object o;
                if(d.TryGetValue("characterTrack",out o) && o!=null)
                    foreach(Dictionary<string,object> c in (System.Collections.ArrayList)o){
                        var ent=((System.Collections.ArrayList)c["entity"]).ToArray();int type=Convert.ToInt32(c["type"]);
                        foreach(System.Collections.ArrayList p in (System.Collections.ArrayList)c["poses"])add(ent,type,Convert.ToInt32(p[0]),p[1],p[2],"characterTrack");
                    }
                if(d.TryGetValue("charactersAtRemoval",out o) && o!=null)
                    foreach(Dictionary<string,object> c in (System.Collections.ArrayList)o){
                        object st;if(!c.TryGetValue("sampleTick",out st) || st==null)continue;
                        add(((System.Collections.ArrayList)c["entity"]).ToArray(),Convert.ToInt32(c["type"]),Convert.ToInt32(st),c["x"],c["y"],"charactersAtRemoval");
                    }
                foreach(var k in new[]{"ownerAtSpawn","ownerAtPreviousTick"}){
                    object own,ent;
                    if(!d.TryGetValue(k,out own) || own==null || !d.TryGetValue("owner",out ent) || ent==null)continue;
                    var od=(Dictionary<string,object>)own;object st;
                    if(!od.TryGetValue("sampleTick",out st) || st==null)continue;
                    object x,y;od.TryGetValue("x",out x);od.TryGetValue("y",out y);
                    add(((System.Collections.ArrayList)ent).ToArray(),0,Convert.ToInt32(st),x,y,k);
                }
            }
            return res;
        }

        // Optional older-build data: --data <dir with NetworkStructure.bin + Gameplay.go.bin> --version <GameplayVersion>
        // (e.g. D:\Steam\steamapps\common\Battlerite\Old\409 --version 409). Default: the installed v410 data.
        internal static int Run(string[] args)
        {
            bool all=args.Contains("--all"),serial=args.Contains("--serial");
            string dir=Arg(args,"--replays")??RetailPaths.Replays;
            string exeDir=Path.GetDirectoryName(typeof(RoundTripTest).Assembly.Location);
            string outPath=Arg(args,"--out")??Path.GetFullPath(Path.Combine(exeDir,@"..\..\..\..\outputs\Data host - wire round trip.json"));
            var sw=Stopwatch.StartNew();
            string dataDir=Arg(args,"--data");
            int version=Arg(args,"--version")!=null?int.Parse(Arg(args,"--version")):410;
            var schema=dataDir==null?NetworkSchema.Default:NetworkSchema.LoadClient(dataDir,new NetworkSchemaOptions{GameplayVersion=version});
            LastSchema=schema;
            Out.WriteLine("Schema: "+schema.NumTypes+" types, "+schema.NumEffects+" effects ("+sw.Elapsed.TotalSeconds.ToString("0.0")+"s)");
            string match=Arg(args,"--match");
            var files=Directory.GetFiles(dir,"*.clientreplay").Where(f=>match==null || Path.GetFileName(f).Contains(match)).OrderBy(f=>f).ToArray();
            if(args.Contains("--headers")){
                foreach(var f in files){var h=ReplayReader.ReadHeader(f);Out.WriteLine(Path.GetFileName(f)+"	"+h.GameplayVersion+"	"+h.MatchType+"	"+new FileInfo(f).Length+"	"+h.Error);}
                return 0;
            }
            string posPath=Arg(args,"--positions")??Path.GetFullPath(Path.Combine(exeDir,@"..\..\..\..\outputs\Data host - v410 projectile tracks.jsonl"));
            var tracks=args.Contains("--no-positions") || (version!=410 && Arg(args,"--positions")==null)?new Dictionary<string,Dictionary<int,List<PosSample>>>():LoadTracks(posPath);
            Out.WriteLine("Position samples: "+tracks.Sum(t=>t.Value.Sum(x=>x.Value.Count))+" in "+tracks.Count+" recordings ("+sw.Elapsed.TotalSeconds.ToString("0.0")+"s)");
            var registry=ComponentRegistry.For(schema);
            Out.WriteLine("Component registry: "+(registry.Loaded?registry.Deserializers.Count+" deserializers, type index max "+registry.TypeIndexMax:"FAILED "+registry.Error)+" ("+sw.Elapsed.TotalSeconds.ToString("0.0")+"s)");
            var results=new ConcurrentBag<FileResult>();
            Action<string> one=f=>{
                var r=new FileResult{File=Path.GetFileName(f)};
                var h=ReplayReader.ReadHeader(f);
                r.Version=h.GameplayVersion;r.MatchType=h.MatchType;r.HeaderError=h.Error;
                r.Selected=all || h.GameplayVersion==version;
                if(r.Selected){
                    var t=Stopwatch.StartNew();
                    try{Check(f,schema,r,tracks);}catch(Exception ex){Count(r,"replay aborted: "+ex.GetBaseException().Message);}
                    r.Seconds=t.Elapsed.TotalSeconds;
                    Out.WriteLine(r.File+" v"+r.Version+": entries "+r.Entries+" identical "+r.Identical+" mismatched "+r.Mismatched+
                        " decodeFailed "+r.DecodeFailed+" encodeFailed "+r.EncodeFailed+" tail "+r.WithTail+" ("+r.Seconds.ToString("0.0")+"s)");
                }
                results.Add(r);
            };
            if(serial)foreach(var f in files)one(f);
            else Parallel.ForEach(files,new ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount-1)},one);

            var list=results.OrderBy(r=>r.File).ToList();
            var sel=list.Where(r=>r.Selected).ToList();
            var types=new Dictionary<int,TypeStat>();
            foreach(var r in sel)foreach(var kv in r.Types){
                TypeStat a;if(!types.TryGetValue(kv.Key,out a))types[kv.Key]=a=new TypeStat{TypeId=kv.Value.TypeId,Name=kv.Value.Name};
                a.Checked+=kv.Value.Checked;a.Identical+=kv.Value.Identical;a.Failed+=kv.Value.Failed;a.DecodeFailed+=kv.Value.DecodeFailed;
                a.WithTail+=kv.Value.WithTail;a.WithComponents+=kv.Value.WithComponents;a.WithComponentPayload+=kv.Value.WithComponentPayload;a.ComponentBits+=kv.Value.ComponentBits;a.Spawns+=kv.Value.Spawns;a.Local+=kv.Value.Local;
            }
            var classes=new Dictionary<string,long>();
            foreach(var r in sel)foreach(var kv in r.FailureClasses){long c;classes.TryGetValue(kv.Key,out c);classes[kv.Key]=c+kv.Value;}
            long entries=sel.Sum(r=>r.Entries),identical=sel.Sum(r=>r.Identical);
            var comps=new Dictionary<string,CompStat>();
            foreach(var r in sel)foreach(var kv in r.Components){
                CompStat a;if(!comps.TryGetValue(kv.Key,out a))comps[kv.Key]=a=new CompStat{Name=kv.Value.Name,ComponentTypeId=kv.Value.ComponentTypeId};
                a.Payloads+=kv.Value.Payloads;a.Bits+=kv.Value.Bits;a.InIdenticalEntries+=kv.Value.InIdenticalEntries;a.WithPosition+=kv.Value.WithPosition;a.Raw+=kv.Value.Raw;
                a.EntityTypes.UnionWith(kv.Value.EntityTypes);
            }
            var rawReasons=new Dictionary<string,long>();
            foreach(var r in sel)foreach(var kv in r.RawReasons){long c;rawReasons.TryGetValue(kv.Key,out c);rawReasons[kv.Key]=c+kv.Value;}
            var pos=new PosStat();foreach(var r in sel)pos.Add(r.Positions);
            var chainGroups=new Dictionary<string,List<string>>();
            if(registry.Loaded)foreach(var t in schema.Types){
                var c=registry.Chain(t.TypeId);if(c.Length==0)continue;
                var key=string.Join(" > ",c.Select(registry.NameOf));
                List<string> l;if(!chainGroups.TryGetValue(key,out l))chainGroups[key]=l=new List<string>();l.Add(t.Name??t.TypeId.ToString());
            }
            long tails=sel.Sum(r=>r.WithComponentPayload),tailsFromValues=sel.Sum(r=>r.TailsFromValues),tailsIdentical=sel.Sum(r=>r.TailsFromValuesIdentical);
            var componentReport=new Dictionary<string,object>{
                {"method","EntityCodec decodes the tail into EntityEntry.Components (Net/Components.cs, layouts from retail IL; see Net/COMPONENTS.md) and Encode re-writes it from those values with the retail writer (EncodeRawTail=false), not from the raw bits."},
                {"registryLoaded",registry.Loaded},{"registryError",registry.Error},{"deserializerScripts",registry.Loaded?registry.Deserializers.Count:0},{"typeIndexMax",registry.TypeIndexMax},
                {"entriesWithPayload",tails},{"payloadsEncodedFromValues",tailsFromValues},{"payloadsEncodedFromValuesIdentical",tailsIdentical},
                {"payloadsWithRawRemainder",sel.Sum(r=>r.TailsWithRaw)},
                {"payloadBits",sel.Sum(r=>r.TailBits)},{"payloadBitsDecoded",sel.Sum(r=>r.TailBitsDecoded)},
                {"byComponent",comps.Values.OrderByDescending(c=>c.Payloads).Select(c=>new Dictionary<string,object>{
                    {"component",c.Name},{"componentTypeId",c.ComponentTypeId},{"payloads",c.Payloads},{"bits",c.Bits},{"payloadsInIdenticalEntries",c.InIdenticalEntries},
                    {"withPosition",c.WithPosition},{"raw",c.Raw},{"entityTypes",c.EntityTypes.OrderBy(x=>x).ToList()}}).ToList()},
                {"rawRemainders",rawReasons.OrderByDescending(k=>k.Value).ToDictionary(k=>k.Key,k=>k.Value)},
                {"chains",chainGroups.OrderByDescending(k=>k.Value.Count).Select(k=>new Dictionary<string,object>{{"chain",k.Key},{"types",k.Value.Count},{"examples",k.Value.Take(8).ToList()}}).ToList()}};
            var posReport=new Dictionary<string,object>{
                {"source",posPath},
                {"method","For every character sample in the older-tooling projectile tracks (characterTrack poses, charactersAtRemoval, ownerAtSpawn/ownerAtPreviousTick) of a checked replay, compare with ReplayWorld EntityState.Movement.Position (last NetworkMovement position, carried forward) at that tick."},
                {"samples",pos.Samples},{"compared",pos.Compared},{"exact",pos.Exact},{"within1mm",pos.Within1mm},{"within1cm",pos.Within1cm},
                {"exactRate",pos.Compared==0?0:(double)pos.Exact/pos.Compared},{"maxError",pos.MaxError},
                {"entityNotLive",pos.EntityNotLive},{"notLiveBecauseRemovedEarlier",pos.AfterRemoval},{"notLiveSampleEqualsFinalDecodedPosition",pos.AfterRemovalMatchesFinal},{"typeMismatch",pos.TypeMismatch},{"noDecodedPosition",pos.NoDecodedPosition},
                {"samplesInUncheckedReplays",tracks.Where(t=>!sel.Any(r=>r.File==t.Key)).Sum(t=>t.Value.Sum(x=>(long)x.Value.Count))},
                {"examples",pos.Examples},{"notLiveExamples",pos.NotLiveExamples}};
            var report=new Dictionary<string,object>{
                {"generated",DateTime.Now.ToString("s")},
                {"tool",ToolName+" "+string.Join(" ",args)},
                {"networkStructure",schema.NetworkStructurePath},{"gameplayBin",schema.GameplayBin},{"gameplayVersion",version},
                {"selection",all?"all replays":"replay header GameplayVersion == "+version},
                {"replaysFound",list.Count},{"replaysChecked",sel.Count},
                {"versions",list.GroupBy(r=>r.Version).ToDictionary(g=>g.Key.ToString(),g=>g.Count())},
                {"totals",new Dictionary<string,object>{
                    {"envelopes",sel.Sum(r=>r.Envelopes)},{"envelopeErrors",sel.Sum(r=>r.EnvelopeErrors)},
                    {"envelopesWithTrailingBits",sel.Sum(r=>r.EnvelopesWithTrailingBits)},
                    {"removals",sel.Sum(r=>r.Removals)},{"removalPayloads",sel.Sum(r=>r.RemovalPayloads)},{"typedRemovalPayloads",sel.Sum(r=>r.TypedRemovals)},
                    {"entries",entries},{"decoded",sel.Sum(r=>r.Decoded)},{"decodeFailed",sel.Sum(r=>r.DecodeFailed)},
                    {"identical",identical},{"mismatched",sel.Sum(r=>r.Mismatched)},{"encodeFailed",sel.Sum(r=>r.EncodeFailed)},
                    {"entriesWithUnconsumedTail",sel.Sum(r=>r.WithTail)},{"entriesWithComponentFlag",sel.Sum(r=>r.WithComponents)},{"entriesWithComponentPayload",sel.Sum(r=>r.WithComponentPayload)},
                    {"identicalEntriesWithPadBits",sel.Sum(r=>r.WithPadding)},{"identicalEntriesWhosePadBitsAreNonZero",sel.Sum(r=>r.StalePadding)},{"unknownIndexUpdates",sel.Sum(r=>r.UnknownIndexUpdates)},
                    {"identicalRate",entries==0?0:(double)identical/entries}}},
                {"noPadFill",new Dictionary<string,object>{
                    {"method","Encode with padFill=null (pad bytes 0x00 and 0xFF); length must equal the original and every bit outside the pad positions (where the two encodes differ) must equal the original."},
                    {"checked",sel.Sum(r=>r.NoPadFillChecked)},{"match",sel.Sum(r=>r.NoPadFillMatch)},{"mismatch",sel.Sum(r=>r.NoPadFillMismatch)},
                    {"entriesOver512Bits",sel.Sum(r=>r.Over512Bits)},{"entriesOver512BitsMatch",sel.Sum(r=>r.Over512NoPadFillMatch)}}},
                {"failureClasses",classes.OrderByDescending(k=>k.Value).ToDictionary(k=>k.Key,k=>k.Value)},
                {"componentSection",componentReport},
                {"heroPositionCheck",posReport},
                {"types",types.Values.OrderByDescending(t=>t.Checked).Select(t=>new Dictionary<string,object>{
                    {"typeId",t.TypeId},{"name",t.Name},{"checked",t.Checked},{"identical",t.Identical},{"failed",t.Failed},
                    {"decodeFailed",t.DecodeFailed},{"withTail",t.WithTail},{"withComponentFlag",t.WithComponents},{"withComponentPayload",t.WithComponentPayload},{"componentPayloadBits",t.ComponentBits},{"spawns",t.Spawns},{"localSnapshots",t.Local}}).ToList()},
                {"replays",list.Select(r=>new Dictionary<string,object>{
                    {"file",r.File},{"version",r.Version},{"matchType",r.MatchType},{"checked",r.Selected},{"headerError",r.HeaderError},
                    {"envelopes",r.Envelopes},{"envelopeErrors",r.EnvelopeErrors},{"entries",r.Entries},{"decoded",r.Decoded},
                    {"decodeFailed",r.DecodeFailed},{"identical",r.Identical},{"mismatched",r.Mismatched},{"encodeFailed",r.EncodeFailed},
                    {"withTail",r.WithTail},{"withComponents",r.WithComponents},{"unknownIndexUpdates",r.UnknownIndexUpdates},{"removals",r.Removals},
                    {"seconds",Math.Round(r.Seconds,1)},{"failureClasses",r.FailureClasses}}).ToList()},
                {"failureExamples",sel.SelectMany(r=>r.Examples).Take(200).ToList()},
                {"seconds",Math.Round(sw.Elapsed.TotalSeconds,1)}};
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath,Pretty(new JavaScriptSerializer{MaxJsonLength=int.MaxValue}.Serialize(report)));
            Out.WriteLine("Replays checked "+sel.Count+"/"+list.Count+"; entries "+entries+" identical "+identical+
                " ("+(entries==0?0:100.0*identical/entries).ToString("0.0000")+"%) in "+sw.Elapsed.TotalSeconds.ToString("0")+"s");
            foreach(var kv in classes.OrderByDescending(k=>k.Value))Out.WriteLine("  "+kv.Value+"  "+kv.Key);
            long npChecked=sel.Sum(r=>r.NoPadFillChecked),npMatch=sel.Sum(r=>r.NoPadFillMatch);
            Out.WriteLine("No padFill: "+npMatch+"/"+npChecked+" match outside pad bits (entries over 512 bits: "+sel.Sum(r=>r.Over512NoPadFillMatch)+"/"+sel.Sum(r=>r.Over512Bits)+")");
            Out.WriteLine("Component payloads "+tails+": encoded from decoded values "+tailsFromValues+", identical "+tailsIdentical+"; raw remainders "+sel.Sum(r=>r.TailsWithRaw));
            foreach(var c in comps.Values.OrderByDescending(c=>c.Payloads))Out.WriteLine("  "+c.Name+": "+c.Payloads+" payloads, "+c.Bits+" bits, identical "+c.InIdenticalEntries+(c.Raw>0?", raw "+c.Raw:""));
            foreach(var kv in rawReasons.OrderByDescending(k=>k.Value).Take(20))Out.WriteLine("  raw "+kv.Value+"  "+kv.Key);
            Out.WriteLine("Hero positions: samples "+pos.Samples+" compared "+pos.Compared+" exact "+pos.Exact+" within 1cm "+pos.Within1cm+" max error "+pos.MaxError.ToString("0.######")+
                " (not live "+pos.EntityNotLive+", type mismatch "+pos.TypeMismatch+", no decoded position "+pos.NoDecodedPosition+")");
            Out.WriteLine("Report: "+outPath);
            return entries>0 && identical==entries && tailsIdentical==tails && npChecked==entries && npMatch==npChecked?0:1;
        }

        static void Check(string path,NetworkSchema schema,FileResult r,Dictionary<string,Dictionary<int,List<PosSample>>> tracks)
        {
            var world=new ReplayWorld(path,schema);
            var codec=world.Codec;
            Dictionary<int,List<PosSample>> samples;tracks.TryGetValue(r.File,out samples);
            var finals=new Dictionary<long,MathCore.Vector2>();
            foreach(var tick in world.Ticks()){
                List<PosSample> due;
                foreach(var rm in tick.Removed)if(rm.Final!=null && rm.Final.Movement!=null && rm.Final.Movement.HasPosition)finals[((long)rm.Index<<8)|(uint)rm.Final.Generation]=rm.Final.Movement.Position;
                if(samples!=null && samples.TryGetValue(tick.Number,out due))ComparePositions(r,world,tick,due,finals);
                var env=tick.Envelope;
                r.Envelopes++;
                if(env.Error!=null){r.EnvelopeErrors++;Count(r,"envelope: "+Norm(env.Error));}
                if(env.TrailingBits>=8)r.EnvelopesWithTrailingBits++;
                r.Removals+=env.Removals.Count;
                r.RemovalPayloads+=env.Removals.Count(x=>x.HasPayload);r.TypedRemovals+=env.Removals.Count(x=>x.Typed);
                r.Entries+=env.Entries.Count;
                foreach(var err in tick.Errors){
                    if(err.StartsWith("envelope"))continue;
                    if(err.StartsWith("update for unknown")){r.UnknownIndexUpdates++;continue;}
                    r.DecodeFailed++;Count(r,"decode: "+Norm(err.Substring(err.IndexOf(':')+1).Trim()));
                    if(r.Examples.Count<40)r.Examples.Add(new Dictionary<string,object>{{"file",r.File},{"tick",tick.Number},{"kind","decode"},{"error",err}});
                }
                for(int ri=0;ri<env.Entries.Count;ri++){
                    var raw=env.Entries[ri];var e=tick.ByRaw[ri];
                    if(e==null)continue;
                    r.Decoded++;
                    var ts=Stat(r,e.Schema);
                    ts.Checked++;if(e.Spawn)ts.Spawns++;if(e.HasFields && e.Local)ts.Local++;
                    if(e.HasComponents){r.WithComponents++;ts.WithComponents++;if(e.TailBits>0){r.WithComponentPayload++;ts.WithComponentPayload++;ts.ComponentBits+=e.TailBits;}}
                    else if(e.TailBits>0){r.WithTail++;ts.WithTail++;Count(r,"unconsumed bits after fields without component flag (structurally suspect)");}
                    bool fromValues=false;
                    if(e.TailBits>0){
                        r.TailBits+=e.TailBits;
                        if(e.Components!=null){
                            bool anyRaw=false;
                            foreach(var c in e.Components){
                                var cs=CStat(r,c);cs.Payloads++;cs.Bits+=c.Bits;cs.EntityTypes.Add(e.Schema.Name);
                                var rc=c as RawComponentPayload;
                                if(rc!=null){anyRaw=true;cs.Raw++;Count(r.RawReasons,e.Schema.Name+": "+Norm(rc.Reason));}
                                else r.TailBitsDecoded+=c.Bits;

                                if(c is NetworkMovementPayload && ((NetworkMovementPayload)c).HasPosition)cs.WithPosition++;
                            }
                            if(anyRaw)r.TailsWithRaw++;else{fromValues=true;r.TailsFromValues++;}
                        }
                        else{r.TailsWithRaw++;Count(r.RawReasons,e.Schema.Name+": components not decoded");}
                    }
                    byte[] bits;int len;var offs=new int[e.Schema.Fields.Length];
                    byte[] zero,ones;int lz,lo;
                    try{
                        bits=codec.Encode(e,out len,offs,raw.Data);        // stale pad bits taken from the original
                        zero=codec.Encode(e,out lz,null,null,0);           // clean encodes: pad bits = 0x00 / 0xFF
                        ones=codec.Encode(e,out lo,null,null,0xFF);
                    }
                    catch(Exception ex){
                        r.EncodeFailed++;ts.Failed++;string m=Norm(ex.GetBaseException().Message);Count(r,"encode: "+m);
                        Example(r,tick,e,"encode",m,-1);continue;
                    }
                    r.NoPadFillChecked++;if(raw.LengthBits>512)r.Over512Bits++;
                    int npDiff=NoPadDiff(raw.Data,raw.LengthBits,zero,lz,ones,lo);
                    if(npDiff<0){r.NoPadFillMatch++;if(raw.LengthBits>512)r.Over512NoPadFillMatch++;}
                    else{r.NoPadFillMismatch++;Count(r,"no-padFill mismatch ("+(lz!=raw.LengthBits||lo!=raw.LengthBits?"length":"bits")+")");
                        Example(r,tick,e,"no-padFill mismatch","original "+raw.LengthBits+" bits, re-encoded "+lz+"/"+lo,npDiff);}
                    int diff=FirstDiff(raw.Data,raw.LengthBits,bits,len);
                    if(diff<0){
                        r.Identical++;ts.Identical++;
                        if(fromValues){r.TailsFromValuesIdentical++;foreach(var c in e.Components)CStat(r,c).InIdenticalEntries++;}
                        int pad=PadBits(zero,ones,lz);
                        if(pad>0){r.WithPadding++;if(FirstDiff(raw.Data,raw.LengthBits,zero,lz)>=0)r.StalePadding++;}
                        continue;
                    }
                    r.Mismatched++;ts.Failed++;
                    int slot=SlotAt(e,diff);
                    string cls=len!=raw.LengthBits?"length":"bits";
                    var f=slot>=0?e.Schema.Fields[slot]:null;
                    bool inTail=e.TailBits>0 && diff>=raw.LengthBits-e.TailBits;
                    Count(r,"mismatch ("+cls+") at "+(inTail?"component section":f==null?"header":f.ValueType.ToString()));
                    Example(r,tick,e,"mismatch "+cls,"original "+raw.LengthBits+" bits, re-encoded "+len,diff);
                }
            }
        }

        static CompStat CStat(FileResult r,ComponentPayload c)
        {
            CompStat s;
            if(!r.Components.TryGetValue(c.Name,out s))r.Components[c.Name]=s=new CompStat{Name=c.Name,ComponentTypeId=c.ComponentTypeId};
            return s;
        }
        static void Count(Dictionary<string,long> d,string key){long c;d.TryGetValue(key,out c);d[key]=c+1;}

        // Older-tooling character positions vs. the decoded movement component, carried forward, at the sample tick.
        static void ComparePositions(FileResult r,ReplayWorld world,ReplayTick tick,List<PosSample> due,Dictionary<long,MathCore.Vector2> finals)
        {
            var p=r.Positions;
            foreach(var s in due){
                p.Samples++;
                var st=world.Entity(s.Index);
                if(st==null || st.Generation!=s.Gen){
                    p.EntityNotLive++;
                    MathCore.Vector2 fin;
                    if(finals.TryGetValue(((long)s.Index<<8)|(uint)s.Gen,out fin)){p.AfterRemoval++;if(fin.X==s.X && fin.Y==s.Y){p.AfterRemovalMatchesFinal++;continue;}}
                    if(p.NotLiveExamples.Count<10)p.NotLiveExamples.Add(new Dictionary<string,object>{{"file",r.File},{"tick",tick.Number},{"entity",s.Index},{"generation",s.Gen},{"type",s.Type},{"source",s.Source},{"live",st==null?null:st.ToString()}});
                    continue;
                }
                if(s.Type!=0 && st.TypeId!=s.Type){p.TypeMismatch++;continue;}
                if(st.Movement==null || !st.Movement.HasPosition){p.NoDecodedPosition++;continue;}
                p.Compared++;
                var q=st.Movement.Position;
                double err=Math.Sqrt((q.X-s.X)*(double)(q.X-s.X)+(q.Y-s.Y)*(double)(q.Y-s.Y));
                if(q.X==s.X && q.Y==s.Y)p.Exact++;
                if(err<=0.001)p.Within1mm++;
                if(err<=0.01)p.Within1cm++;
                if(err>p.MaxError)p.MaxError=err;
                if(err>0.001 && p.Examples.Count<30)
                    p.Examples.Add(new Dictionary<string,object>{{"file",r.File},{"tick",tick.Number},{"entity",s.Index},{"generation",s.Gen},{"type",st.TypeName},{"source",s.Source},
                        {"tracks",new[]{s.X,s.Y}},{"decoded",new[]{q.X,q.Y}},{"decodedSyncTick",st.Movement.SyncTick},{"error",err}});
            }
        }

        // First bit where a no-padFill encode disagrees with the original outside pad positions (-1 = none).
        static int NoPadDiff(byte[] raw,int rlen,byte[] zero,int lz,byte[] ones,int lo)
        {
            if(lz!=rlen || lo!=rlen)return Math.Min(rlen,Math.Min(lz,lo));
            for(int i=0;i<rlen;i++){
                int z=(zero[i>>3]>>(i&7))&1,o=(ones[i>>3]>>(i&7))&1;
                if(z==o && z!=((raw[i>>3]>>(i&7))&1))return i;
            }
            return -1;
        }

        static int PadBits(byte[] a,byte[] b,int len)
        {
            int n=0;for(int i=0;i<len;i++)if(((a[i>>3]^b[i>>3])>>(i&7)&1)!=0)n++;return n;
        }

        static int SlotAt(EntityEntry e,int bit)
        {
            int best=-1,at=-1;
            for(int i=0;i<e.BitOffsets.Length;i++)if(e.BitOffsets[i]>=0 && e.BitOffsets[i]<=bit && e.BitOffsets[i]>at){at=e.BitOffsets[i];best=i;}
            return best;
        }

        static void Example(FileResult r,ReplayTick tick,EntityEntry e,string kind,string detail,int bit)
        {
            if(r.Examples.Count>=40)return;
            int slot=bit>=0?SlotAt(e,bit):-1;
            var f=slot>=0?e.Schema.Fields[slot]:null;
            r.Examples.Add(new Dictionary<string,object>{
                {"file",r.File},{"tick",tick.Number},{"kind",kind},{"detail",detail},{"entity",e.Index},{"spawn",e.Spawn},{"local",e.Local},
                {"typeId",e.TypeId},{"typeName",e.Schema.Name},{"firstMismatchBit",bit},{"slot",slot},
                {"field",f==null?null:f.Label},{"valueType",f==null?null:f.ValueType.ToString()},
                {"value",slot>=0?e.Values[slot].ToString():null}});
        }

        static int FirstDiff(byte[] a,int alen,byte[] b,int blen)
        {
            int n=Math.Min(alen,blen);
            int full=n/8;
            for(int i=0;i<full;i++)if(a[i]!=b[i]){int x=a[i]^b[i];int bit=0;while((x&1)==0){x>>=1;bit++;}return i*8+bit;}
            for(int i=full*8;i<n;i++)if(((a[i>>3]>>(i&7))&1)!=((b[i>>3]>>(i&7))&1))return i;
            return alen==blen?-1:n;
        }

        static TypeStat Stat(FileResult r,ObjectSchema s)
        {
            TypeStat t;if(!r.Types.TryGetValue(s.TypeId,out t))r.Types[s.TypeId]=t=new TypeStat{TypeId=s.TypeId,Name=s.Name};
            return t;
        }
        static void Count(FileResult r,string key){long c;r.FailureClasses.TryGetValue(key,out c);r.FailureClasses[key]=c+1;}
        static string Norm(string m){return System.Text.RegularExpressions.Regex.Replace(m,@"\d+","N");}
        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}

        internal static string Pretty(string json)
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
