// Stage (a) offline proof for host integration: the generic codec reads and re-writes the
// private host's own world envelopes, as recorded by each native client of a saved run.
//
// For every client replay of every selected run:
//   1. Entry round trip: every entity entry is decoded with EntityCodec (fields + component tail) and
//      re-encoded with clean zero padding (the private host's Bits writer zero-fills alignment pads),
//      and must match the received bits exactly.
//   2. Envelope round trip: each world envelope is re-framed (header, verbatim removal section,
//      entry count, length-prefixed re-encoded entries) and must match the received payload bit for bit.
//   3. Audience split (shadow-mode precursor): for every (tick, entity) received by two or more
//      clients, the non-local copies must be bit-identical and the local copy (Local=1) may differ only
//      in audience fields. This is the property a single World + per-client projection must reproduce.
//
// Usage: PrivateRoundTrip.exe [--root <mixed-test dir>] [--runs a,b,...] [--match <prefix>] [--limit N] [--out <json>]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Web.Script.Serialization;
using StunNetwork;

namespace DataHost.Host
{
    static class PrivateRoundTrip
    {
        static readonly TextWriter Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
        const string DefaultRoot=@"D:\Vesper Private Training\verification\arena-native\mixed-test";

        static int Main(string[] args)
        {
            RetailBoot.Install();
            try{return Arg(args,"--dump")!=null?Dump(args):Run(args);}catch(Exception ex){Out.WriteLine(ex);return 2;}
        }

        // --dump <replay> --tick N --index I : field layout of one decoded entry (diagnostics).
        static int Dump(string[] args)
        {
            string replay=Arg(args,"--dump");int tickNo=int.Parse(Arg(args,"--tick"));int index=int.Parse(Arg(args,"--index"));
            string cdir=Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(replay)));
            var schema=NetworkSchema.Load(Path.Combine(cdir,@"Battlerite\NetworkStructure.bin"),Path.Combine(cdir,@"Battlerite\Gameplay.go.bin"),Options(args));
            var world=new ReplayWorld(replay,schema);world.Codec.DecodeComponents=false;
            string find=Arg(args,"--find");
            foreach(var t in world.Ticks()){
                if(find!=null){
                    foreach(var e in t.Entries)if(e.Spawn && (e.Schema.Name??"").Contains(find))
                        Out.WriteLine("tick "+t.Number+" spawn "+e.Index+"/"+e.Generation+" wire "+e.Wire+" "+e.Schema+" bits "+e.LengthBits+" fields "+
                            string.Join(",",e.PresentSlots().Select(p=>e.Schema.Fields[p].Label+"="+e.Values[p])));
                    continue;
                }
                if(t.Number!=tickNo)continue;
                foreach(var raw in t.Envelope.Entries){
                    var b=raw.Buffer();bool spawn;int idx,gen,wire;EntityCodec.PeekHeader(ref b,out spawn,out idx,out gen,out wire);
                    if(idx!=index)continue;
                    var s=schema.ByWire(wire);
                    Out.WriteLine("entry "+idx+" wire "+wire+" "+s+" bits "+raw.LengthBits+" groups "+string.Join(",",s.GroupEnds));
                    foreach(var f in s.Fields)Out.WriteLine("  "+f+" min="+f.Min+" max="+f.Max+" prec="+f.Precision+" elem="+f.ElementType+" group="+f.Group);
                    foreach(var et in new[]{"AbilityGroup","AbilityStateSlot"}){}
                    try{var e=world.Codec.Decode(raw.Buffer(),wire);
                        for(int i=0;i<e.Present.Length;i++)if(e.BitOffsets[i]>=0)Out.WriteLine("  @"+e.BitOffsets[i]+" slot "+i+" present="+e.Present[i]+" items="+(e.Items[i]==null?"-":e.Items[i].Length.ToString())+
                            (e.Tables[i]==null?"":" tables: "+string.Join(" | ",e.Tables[i].Select(x=>x==null?"null":x.Schema==null?"empty":x.Schema.Name+"["+string.Join(",",x.PresentSlots().Select(p=>x.Schema.Fields[p].Label+"="+x.Values[p]))+"]"))));
                        Out.WriteLine("  tail "+e.TailBits+" components="+e.HasComponents);
                    }catch(Exception ex){Out.WriteLine("  decode failed: "+ex.Message);}
                }
            }
            return 0;
        }

        sealed class TypeStat{public string Name;public int TypeId;public long Entries,Identical,Spawns,Local,WithComponents,Movement,RawComponents,DecodeFailed;}
        sealed class ClientResult
        {
            public string Run,Client,Replay,Registry;public int Version;public string MatchType,HeaderError;
            public long Envelopes,EnvelopeErrors,EnvelopesIdentical,EnvelopesMismatched,EnvelopesWithRemovalPayload,Removals,RemovalPayloads,
                Entries,SmallEntries,Decoded,DecodeFailed,UnknownIndexUpdates,Identical,IdenticalStalePad,Mismatched,EncodeFailed,WithComponents,MovementPayloads,RawComponentPayloads;
            public int FirstTick=-1,LastTick=-1;
            public Dictionary<string,long> Failures=new Dictionary<string,long>();
            public List<Dictionary<string,object>> Examples=new List<Dictionary<string,object>>();
            public Dictionary<int,TypeStat> Types=new Dictionary<int,TypeStat>();
            public TypeIdStats TypeIds=new TypeIdStats();
            // (tick, index) -> entry bits, for the audience comparison
            public Dictionary<long,Tuple<byte[],int,bool,string>> Seen=new Dictionary<long,Tuple<byte[],int,bool,string>>();
        }

        // GameObjectTypeId values (fields, list elements, nested tables) resolved through the schema.
        sealed class TypeIdStats
        {
            public long Values,Named,Unnamed,Unknown,Empty,NestedTables,NestedNamed;
            public Dictionary<string,Dictionary<string,long>> ByField=new Dictionary<string,Dictionary<string,long>>();
            public Dictionary<string,long> NestedTableTypes=new Dictionary<string,long>();
            public Dictionary<string,long> FlashFreezeArea=new Dictionary<string,long>();
            public Dictionary<string,long> OwnerHotbar=new Dictionary<string,long>();   // AbilityStateSystem initializer values
            public void Add(TypeIdStats o)
            {
                Values+=o.Values;Named+=o.Named;Unnamed+=o.Unnamed;Unknown+=o.Unknown;Empty+=o.Empty;NestedTables+=o.NestedTables;NestedNamed+=o.NestedNamed;
                foreach(var kv in o.ByField){Dictionary<string,long> d;if(!ByField.TryGetValue(kv.Key,out d))ByField[kv.Key]=d=new Dictionary<string,long>();foreach(var x in kv.Value)AddTo(d,x.Key,x.Value);}
                foreach(var x in o.NestedTableTypes)AddTo(NestedTableTypes,x.Key,x.Value);
                foreach(var x in o.FlashFreezeArea)AddTo(FlashFreezeArea,x.Key,x.Value);
                foreach(var x in o.OwnerHotbar)AddTo(OwnerHotbar,x.Key,x.Value);
            }
            static Dictionary<string,long> Top(Dictionary<string,long> d,int n){return d.OrderByDescending(x=>x.Value).Take(n).ToDictionary(x=>x.Key,x=>x.Value);}
            public Dictionary<string,object> Report()
            {
                return new Dictionary<string,object>{
                    {"method","Every GameObjectTypeId value (field, list element) in every decoded entry and nested state table, resolved by the schema type id to name map. Values are decoded with the retail GameValueSerializer through the schema type table, so a wrong ordering shows up as wrong names."},
                    {"values",Values},{"named",Named},{"unnamedButKnownType",Unnamed},{"unknownTypeId",Unknown},{"empty",Empty},
                    {"nestedTables",NestedTables},{"nestedTablesNamed",NestedNamed},
                    {"flashFreezeAreaAbilityType",FlashFreezeArea},
                    {"ownerHotbarTypeIds",Top(OwnerHotbar,80)},
                    {"nestedTableTypes",Top(NestedTableTypes,40)},
                    {"byField",ByField.OrderByDescending(k=>k.Value.Values.Sum()).Take(60).ToDictionary(k=>k.Key,k=>(object)Top(k.Value,12))}};
            }
        }
        static void AddTo(Dictionary<string,long> d,string k,long n){long c;d.TryGetValue(k,out c);d[k]=c+n;}
        const int FlashFreezeAreaTypeId=2025831158;

        static void CollectTypeIds(NetworkSchema schema,TypeIdStats s,StateTable t,bool hotbar)
        {
            if(t==null || t.Schema==null)return;
            string table=t.Schema.Name??t.Schema.TypeId.ToString();
            foreach(var slot in t.PresentSlots()){
                var f=t.Schema.Fields[slot];
                if(f.ValueType==Gameplay.GameValueType.GameObjectTypeId)OneTypeId(schema,s,t.Values[slot],table+"."+f.Label,t.Schema.TypeId,hotbar);
                var items=t.Items[slot];
                if(items!=null)foreach(var v in items)if(v.Type==Gameplay.GameValueType.GameObjectTypeId)OneTypeId(schema,s,v,table+"."+f.Label+"[]",t.Schema.TypeId,hotbar);
                var tables=t.Tables[slot];
                if(tables!=null)foreach(var n in tables){
                    if(n==null || n.Schema==null)continue;
                    s.NestedTables++;if(n.Schema.Name!=null)s.NestedNamed++;
                    AddTo(s.NestedTableTypes,table+"."+f.Label+" -> "+(n.Schema.Name??n.Schema.TypeId.ToString()),1);
                    if(hotbar)AddTo(s.OwnerHotbar,"table "+(n.Schema.Name??n.Schema.TypeId.ToString()),1);
                    CollectTypeIds(schema,s,n,hotbar);
                }
            }
        }
        static void OneTypeId(NetworkSchema schema,TypeIdStats s,Gameplay.GameValue v,string field,int ownerType,bool hotbar)
        {
            int id=((Gameplay.GameObjects.GameObjectTypeId)v).Id;
            s.Values++;
            string name;
            if(id==0){s.Empty++;name="(empty)";}
            else if(schema.ByTypeId(id)==null && schema.TypeName(id)==null){s.Unknown++;name="unknown "+id;}
            else{name=schema.TypeName(id);if(name==null){s.Unnamed++;name="#"+id;}else s.Named++;}
            Dictionary<string,long> d;if(!s.ByField.TryGetValue(field,out d))s.ByField[field]=d=new Dictionary<string,long>();
            AddTo(d,name,1);
            if(ownerType==FlashFreezeAreaTypeId)AddTo(s.FlashFreezeArea,field+" = "+name,1);
            if(hotbar)AddTo(s.OwnerHotbar,field+" = "+name,1);
        }

        static int Run(string[] args)
        {
            var sw=Stopwatch.StartNew();
            string root=Arg(args,"--root")??DefaultRoot;
            string outPath=Arg(args,"--out")??Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(PrivateRoundTrip).Assembly.Location),
                @"..\..\..\..\outputs\Data host - private host round trip.json"));
            int limit=int.Parse(Arg(args,"--limit")??"3");
            string match=Arg(args,"--match");
            string[] runs;
            if(Arg(args,"--runs")!=null)runs=Arg(args,"--runs").Split(',').Select(r=>Path.IsPathRooted(r)?r:Path.Combine(root,r)).ToArray();
            else runs=Directory.GetDirectories(root).Where(d=>match==null || Path.GetFileName(d).StartsWith(match))
                .Where(d=>Directory.GetFiles(d,"*.clientreplay",SearchOption.AllDirectories).Length>0)
                .OrderByDescending(d=>Directory.GetLastWriteTime(d)).Take(limit).ToArray();
            var schemas=new Dictionary<string,NetworkSchema>();
            var results=new List<ClientResult>();
            var audience=new List<Dictionary<string,object>>();
            wireChecks=new List<Dictionary<string,object>>();
            foreach(var run in runs){
                var clients=new List<ClientResult>();
                foreach(var cdir in Directory.GetDirectories(run,"client-*").OrderBy(d=>d.Length).ThenBy(d=>d)){
                    string rdir=Path.Combine(cdir,@"Battlerite\ClientReplays");
                    if(!Directory.Exists(rdir))continue;
                    var replays=Directory.GetFiles(rdir,"*.clientreplay");
                    if(replays.Length==0)continue;
                    string ns=Path.Combine(cdir,@"Battlerite\NetworkStructure.bin");
                    string gp=Path.Combine(cdir,@"Battlerite\Gameplay.go.bin");
                    if(!File.Exists(ns)){ns=RetailPaths.NetworkStructure;gp=RetailPaths.GameplayBin;}
                    string key=Md5(ns);
                    NetworkSchema schema;
                    if(!schemas.TryGetValue(key,out schema)){schema=NetworkSchema.Load(ns,File.Exists(gp)?gp:RetailPaths.GameplayBin,Options(args));schemas[key]=schema;
                        var reg=ComponentRegistry.For(schema);
                        Out.WriteLine("Schema "+key.Substring(0,8)+": "+schema.NumTypes+" types ("+schema.Ordering+", "+schema.CustomTypeCount+" custom) from "+ns+
                            "; components from "+reg.GameplayDataDir+(reg.Loaded?" ("+reg.TypesWithChain+" types with a chain)":" FAILED "+reg.Error));
                        wireChecks.Add(WireAgreement(ns,schema,key));}
                    foreach(var replay in replays){
                        var r=new ClientResult{Run=Path.GetFileName(run),Client=Path.GetFileName(cdir),Replay=Path.GetFileName(replay),Registry=key};
                        var t=Stopwatch.StartNew();
                        try{Check(replay,schema,r);}catch(Exception ex){Count(r,"replay aborted: "+ex.GetBaseException().Message);}
                        Out.WriteLine(r.Run+"/"+r.Client+": envelopes "+r.Envelopes+" (identical "+r.EnvelopesIdentical+", mismatched "+r.EnvelopesMismatched+
                            ") entries "+r.Entries+" identical "+r.Identical+" mismatched "+r.Mismatched+" decodeFailed "+r.DecodeFailed+
                            " unknownIndex "+r.UnknownIndexUpdates+" movement "+r.MovementPayloads+" ("+t.Elapsed.TotalSeconds.ToString("0.0")+"s)");
                        clients.Add(r);results.Add(r);
                    }
                }
                audience.Add(Audience(Path.GetFileName(run),clients));
                foreach(var c in clients)c.Seen=null;
            }
            Func<Func<ClientResult,long>,long> sum=f=>results.Sum(f);
            long entries=sum(r=>r.Entries),identical=sum(r=>r.Identical),envs=sum(r=>r.Envelopes),envOk=sum(r=>r.EnvelopesIdentical);
            var types=new Dictionary<int,TypeStat>();
            foreach(var r in results)foreach(var kv in r.Types){
                TypeStat a;if(!types.TryGetValue(kv.Key,out a))types[kv.Key]=a=new TypeStat{Name=kv.Value.Name,TypeId=kv.Value.TypeId};
                a.Entries+=kv.Value.Entries;a.Identical+=kv.Value.Identical;a.Spawns+=kv.Value.Spawns;a.Local+=kv.Value.Local;
                a.WithComponents+=kv.Value.WithComponents;a.Movement+=kv.Value.Movement;a.RawComponents+=kv.Value.RawComponents;a.DecodeFailed+=kv.Value.DecodeFailed;
            }
            var typeIds=new TypeIdStats();foreach(var r in results)typeIds.Add(r.TypeIds);
            var failures=new Dictionary<string,long>();
            foreach(var r in results)foreach(var kv in r.Failures){long c;failures.TryGetValue(kv.Key,out c);failures[kv.Key]=c+kv.Value;}
            var report=new Dictionary<string,object>{
                {"generated",DateTime.Now.ToString("s")},
                {"tool","work/arena-native/dataserver/bin/PrivateRoundTrip.exe (source dataserver/Host/PrivateRoundTrip.cs)"},
                {"question","Does the data host codec (Net/EntityCodec + component tail) read and re-write the private MixedArenaHost's own world envelopes, as received by each native client?"},
                {"method",new[]{
                    "Each client-N/Battlerite/ClientReplays/*.clientreplay of a saved run_mixed.py run is parsed with DataHost.ReplayWorld using that client's private NetworkStructure.bin.",
                    "Entry round trip: EntityCodec.Decode then Encode with zero pad fill (the private Bits writer zero-fills); bits and length must match.",
                    "Envelope round trip: re-frame header + verbatim removal section + entry count + length-prefixed re-encoded entries; must equal the received payload bits.",
                    "Audience split: for each (tick, entity index) seen by >=2 clients, compare raw entry bits across clients (non-local copies should be identical)."}},
                {"runs",runs.Select(Path.GetFileName).ToArray()},
                {"totals",new Dictionary<string,object>{
                    {"clientReplays",results.Count},{"envelopes",envs},{"envelopesIdentical",envOk},{"envelopesMismatched",sum(r=>r.EnvelopesMismatched)},
                    {"envelopeErrors",sum(r=>r.EnvelopeErrors)},{"envelopesWithRemovalPayload",sum(r=>r.EnvelopesWithRemovalPayload)},
                    {"removals",sum(r=>r.Removals)},{"removalPayloads",sum(r=>r.RemovalPayloads)},
                    {"entries",entries},{"entriesOver512Bits",entries-sum(r=>r.SmallEntries)},{"decoded",sum(r=>r.Decoded)},{"decodeFailed",sum(r=>r.DecodeFailed)},{"unknownIndexUpdates",sum(r=>r.UnknownIndexUpdates)},
                    {"identicalZeroPad",identical},{"identicalOnlyWithStalePad",sum(r=>r.IdenticalStalePad)},{"mismatched",sum(r=>r.Mismatched)},{"encodeFailed",sum(r=>r.EncodeFailed)},
                    {"entriesWithComponentFlag",sum(r=>r.WithComponents)},{"networkMovementPayloads",sum(r=>r.MovementPayloads)},{"rawComponentPayloads",sum(r=>r.RawComponentPayloads)},
                    {"entryIdenticalRate",entries==0?0:(double)identical/entries},{"envelopeIdenticalRate",envs==0?0:(double)envOk/envs}}},
                {"failureClasses",failures.OrderByDescending(k=>k.Value).ToDictionary(k=>k.Key,k=>k.Value)},
                {"typeIdValues",typeIds.Report()},
                {"illaoi",IllaoiReport(types)},
                {"audience",audience},
                {"wireIndexAgreement",wireChecks},
                {"types",types.Values.OrderByDescending(x=>x.Entries).Select(x=>new Dictionary<string,object>{
                    {"typeId",x.TypeId},{"name",x.Name},{"entries",x.Entries},{"identical",x.Identical},{"spawns",x.Spawns},{"local",x.Local},
                    {"withComponentFlag",x.WithComponents},{"networkMovement",x.Movement},{"rawComponent",x.RawComponents},{"decodeFailed",x.DecodeFailed}}).ToList()},
                {"clients",results.Select(r=>new Dictionary<string,object>{
                    {"run",r.Run},{"client",r.Client},{"replay",r.Replay},{"registryMd5",r.Registry},{"gameplayVersion",r.Version},{"matchType",r.MatchType},{"headerError",r.HeaderError},
                    {"firstTick",r.FirstTick},{"lastTick",r.LastTick},{"envelopes",r.Envelopes},{"envelopesIdentical",r.EnvelopesIdentical},{"envelopesMismatched",r.EnvelopesMismatched},
                    {"entries",r.Entries},{"identical",r.Identical},{"mismatched",r.Mismatched},{"decodeFailed",r.DecodeFailed},{"unknownIndexUpdates",r.UnknownIndexUpdates},
                    {"networkMovementPayloads",r.MovementPayloads},{"failures",r.Failures}}).ToList()},
                {"examples",results.SelectMany(r=>r.Examples).Take(60).ToList()},
                {"seconds",Math.Round(sw.Elapsed.TotalSeconds,1)}};
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            File.WriteAllText(outPath,new JavaScriptSerializer{MaxJsonLength=int.MaxValue}.Serialize(report));
            Out.WriteLine("Entries "+identical+"/"+entries+" identical; envelopes "+envOk+"/"+envs+" identical. Report: "+outPath);
            foreach(var kv in failures.OrderByDescending(k=>k.Value).Take(12))Out.WriteLine("  "+kv.Value+"  "+kv.Key);
            Out.WriteLine("GameObjectTypeId values "+typeIds.Values+": named "+typeIds.Named+", unnamed "+typeIds.Unnamed+", unknown "+typeIds.Unknown+", empty "+typeIds.Empty+
                "; nested tables "+typeIds.NestedTables+" (named "+typeIds.NestedNamed+")");
            foreach(var kv in typeIds.FlashFreezeArea)Out.WriteLine("  Flash Freeze area: "+kv.Key+" x"+kv.Value);
            TypeStat il;types.TryGetValue(1937802518,out il);
            if(il!=null)Out.WriteLine("Illaoi entries "+il.Entries+": NetworkMovement "+il.Movement+", raw component payloads "+il.RawComponents+", decode failed "+il.DecodeFailed);
            return entries>0 && identical==entries && envOk==envs?0:1;
        }

        static Dictionary<string,object> IllaoiReport(Dictionary<int,TypeStat> types)
        {
            TypeStat t;types.TryGetValue(1937802518,out t);
            if(t==null)return new Dictionary<string,object>{{"typeId",1937802518},{"entries",0}};
            return new Dictionary<string,object>{{"typeId",1937802518},{"name",t.Name},{"entries",t.Entries},{"identical",t.Identical},{"withComponentFlag",t.WithComponents},
                {"networkMovement",t.Movement},{"rawComponent",t.RawComponents},{"decodeFailed",t.DecodeFailed}};
        }

        // Raw world-envelope payloads (record kind 2, first byte 65) in file order, as ReplayReader sees them.
        static List<Tuple<byte[],int>> RawEnvelopes(string path)
        {
            var file=File.ReadAllBytes(path);var list=new List<Tuple<byte[],int>>();
            int offset=4+(BitConverter.ToInt32(file,0)+7)/8;
            while(file.Length-offset>=13){
                byte kind=file[offset];int bits=BitConverter.ToInt32(file,offset+9);offset+=13;
                int size=(bits+7)/8;if(bits<0 || offset+size>file.Length)break;
                int at=offset;offset+=size;
                if(kind!=2 || bits<24 || file[at]!=65)continue;
                if((file[at+3]&1)==0)continue;                             // hasWorld=0: ReplayReader skips these too
                int payload=BitConverter.ToUInt16(file,at+1);
                var bytes=new byte[size];Array.Copy(file,at,bytes,0,size);
                list.Add(Tuple.Create(bytes,Math.Min(bits,24+payload)));
            }
            return list;
        }

        static void Check(string path,NetworkSchema schema,ClientResult r)
        {
            var h=ReplayReader.ReadHeader(path);r.Version=h.GameplayVersion;r.MatchType=h.MatchType;r.HeaderError=h.Error;
            var raws=RawEnvelopes(path);
            var world=new ReplayWorld(path,schema);var codec=world.Codec;
            int ei=0;
            foreach(var tick in world.Ticks()){
                var env=tick.Envelope;var raw=ei<raws.Count?raws[ei]:null;ei++;
                r.Envelopes++;if(r.FirstTick<0)r.FirstTick=tick.Number;r.LastTick=tick.Number;
                if(env.Error!=null){r.EnvelopeErrors++;Count(r,"envelope: "+Norm(env.Error));}
                r.Removals+=env.Removals.Count;r.RemovalPayloads+=env.Removals.Count(x=>x.HasPayload);
                if(env.Removals.Any(x=>x.HasPayload))r.EnvelopesWithRemovalPayload++;
                foreach(var err in tick.Errors){
                    if(err.StartsWith("envelope"))continue;
                    if(err.StartsWith("update for unknown")){r.UnknownIndexUpdates++;Count(r,err+" (client "+r.Client+")");continue;}
                    r.DecodeFailed++;Count(r,"decode: "+Norm(err.Substring(err.IndexOf(':')+1).Trim()));
                    Example(r,tick.Number,"decode",err);
                }
                var reencoded=new List<Tuple<byte[],int>>();bool envelopeOk=env.Error==null && raw!=null;
                for(int i=0;i<env.Entries.Count;i++){
                    var rawEntry=env.Entries[i];var e=tick.ByRaw[i];
                    r.Entries++;
                    if(e==null){envelopeOk=false;reencoded.Add(Tuple.Create(rawEntry.Data,rawEntry.LengthBits));continue;}
                    r.Decoded++;
                    var ts=Stat(r,e.Schema);ts.Entries++;if(e.Spawn)ts.Spawns++;if(e.HasFields && e.Local)ts.Local++;
                    if(e.HasFields)CollectTypeIds(schema,r.TypeIds,e,e.Local && e.Schema.Name=="AbilityStateSystem");
                    if(e.HasComponents){r.WithComponents++;ts.WithComponents++;}
                    if(e.Components!=null)foreach(var c in e.Components){
                        if(c is NetworkMovementPayload){r.MovementPayloads++;ts.Movement++;}
                        if(c is RawComponentPayload){r.RawComponentPayloads++;ts.RawComponents++;Count(r,"raw component payload: "+Norm(((RawComponentPayload)c).Reason??"?"));}
                    }
                    long key=((long)tick.Number<<10)|(long)e.Index;
                    if(r.Seen!=null && !r.Seen.ContainsKey(key))r.Seen[key]=Tuple.Create(rawEntry.Data,rawEntry.LengthBits,e.HasFields && e.Local,e.Schema.Name??e.TypeId.ToString());
                    byte[] bits;int len;
                    // No padFill: the private Bits writer zero-fills alignment pads, and Encode grows its buffer.
                    try{bits=codec.Encode(e,out len);if(len<=512)r.SmallEntries++;}
                    catch(Exception ex){r.EncodeFailed++;envelopeOk=false;Count(r,"encode: "+Norm(ex.GetBaseException().Message));
                        Example(r,tick.Number,"encode",e+": "+ex.GetBaseException().Message);reencoded.Add(Tuple.Create(rawEntry.Data,rawEntry.LengthBits));continue;}
                    int diff=FirstDiff(rawEntry.Data,rawEntry.LengthBits,bits,len);
                    if(diff<0){r.Identical++;ts.Identical++;reencoded.Add(Tuple.Create(bits,len));continue;}
                    int stale;byte[] withPad=codec.Encode(e,out stale,null,rawEntry.Data,0);
                    if(FirstDiff(rawEntry.Data,rawEntry.LengthBits,withPad,stale)<0){r.IdenticalStalePad++;Count(r,"identical only with stale pad bits");}
                    r.Mismatched++;envelopeOk=false;
                    Count(r,"mismatch "+(len!=rawEntry.LengthBits?"length":"bits")+" in "+(e.Schema.Name??e.TypeId.ToString()));
                    Example(r,tick.Number,"mismatch",e+" spawn="+e.Spawn+" local="+e.Local+" original "+rawEntry.LengthBits+" bits, re-encoded "+len+", first diff at bit "+diff);
                    reencoded.Add(Tuple.Create(bits,len));
                }
                if(raw==null){Count(r,"envelope count differs from ReplayReader");continue;}
                if(!envelopeOk){if(env.Error==null)r.EnvelopesMismatched++;continue;}
                // Re-frame: removal section is copied verbatim; everything after it is rebuilt.
                byte[] data=raw.Item1;int total=raw.Item2;
                int entryBits=10+env.Entries.Sum(x=>14+((x.LengthBits+7)/8)*8);
                int removalStart=24+1+17+22,removalEnd=total-env.TrailingBits-entryBits;
                var w=new Bits();
                w.Write(65,8);w.Write(total-24,16);
                CopyBits(w,data,24,removalEnd);
                w.Write(env.Entries.Count,10);
                foreach(var x in reencoded){w.Write(x.Item2,14);for(int b=0;b<(x.Item2+7)/8;b++)w.Write(x.Item1[b],8);}
                CopyBits(w,data,total-env.TrailingBits,total);
                if(removalEnd<removalStart || FirstDiff(data,total,w.Data,w.Length)>=0){r.EnvelopesMismatched++;Count(r,"envelope re-frame differs");
                    Example(r,tick.Number,"envelope","re-framed envelope differs at bit "+FirstDiff(data,total,w.Data,w.Length));}
                else r.EnvelopesIdentical++;
            }
            if(ei!=raws.Count)Count(r,"raw envelope count "+raws.Count+" vs parsed "+ei);
        }

        static NetworkSchemaOptions Options(string[] args)
        {
            return new NetworkSchemaOptions{Ordering=args.Contains("--retail-order")?TypeOrdering.Retail:TypeOrdering.Auto};
        }
        static List<Dictionary<string,object>> wireChecks;
        static List<int> HostSortedIds(string ns)
        {
            var ids=new List<int>();
            using(var r=new BinaryReader(File.OpenRead(ns))){
                r.ReadInt32();int count=r.ReadInt32();
                for(int i=0;i<count;i++){int bits=r.ReadInt32();ids.Add(r.ReadInt32());r.BaseStream.Position+=(bits+7L)/8-4;}
            }
            ids.Sort((a,b)=>{bool x=a>=1937802501 && a<=1937802531,y=b>=1937802501 && b<=1937802531;return x==y?a.CompareTo(b):x.CompareTo(y);});
            return ids;
        }
        // The live host's wire index (NativeTrainingFrames.ArenaWireTypes, ArenaFrames.cs:17: sorted ids with
        // the private custom range 1937802501..1937802531 appended) versus the schema's wire numbering and the
        // index the retail GameValueSerializer uses for GameObjectTypeId values (schema's #DPb.#iOb).
        static Dictionary<string,object> WireAgreement(string ns,NetworkSchema schema,string key)
        {
            var ids=HostSortedIds(ns);
            int agree=0,differ=0,missing=0,serializerAgree=0,serializerDiffer=0;var examples=new List<string>();
            for(int i=0;i<ids.Count;i++){
                var s=schema.ByTypeId(ids[i]);
                if(s==null){missing++;continue;}
                if(s.Wire==i+1)agree++;else{differ++;if(examples.Count<10)examples.Add(ids[i]+" "+s.Name+": host "+(i+1)+" schema "+s.Wire);}
                if(schema.SerializerTypeIndex(ids[i])==i)serializerAgree++;else{serializerDiffer++;if(examples.Count<10)examples.Add(ids[i]+" "+s.Name+": host index "+i+" serializer "+schema.SerializerTypeIndex(ids[i]));}
            }
            return new Dictionary<string,object>{{"registryMd5",key},{"ordering",schema.Ordering.ToString()},{"customTypes",schema.CustomTypeCount},{"types",ids.Count},
                {"agree",agree},{"differ",differ},{"missing",missing},{"serializerTypeIndexAgree",serializerAgree},{"serializerTypeIndexDiffer",serializerDiffer},{"examples",examples}};
        }

        // Cross-client comparison of the same (tick, entity) entries.
        static Dictionary<string,object> Audience(string run,List<ClientResult> clients)
        {
            var keys=new HashSet<long>();foreach(var c in clients)foreach(var k in c.Seen.Keys)keys.Add(k);
            long shared=0,othersIdentical=0,othersDiffer=0,withLocal=0,localDiffers=0;
            var differByType=new Dictionary<string,long>();var localDiffByType=new Dictionary<string,long>();
            foreach(var k in keys){
                var copies=clients.Select(c=>{Tuple<byte[],int,bool,string> v;return c.Seen.TryGetValue(k,out v)?v:null;}).Where(v=>v!=null).ToList();
                if(copies.Count<2)continue;shared++;
                var others=copies.Where(v=>!v.Item3).ToList();var local=copies.Where(v=>v.Item3).ToList();
                if(others.Count>=2){
                    bool same=others.All(v=>FirstDiff(v.Item1,v.Item2,others[0].Item1,others[0].Item2)<0);
                    if(same)othersIdentical++;else{othersDiffer++;Inc(differByType,others[0].Item4);}
                }
                if(local.Count>0){withLocal++;
                    if(others.Count>0 && FirstDiff(local[0].Item1,local[0].Item2,others[0].Item1,others[0].Item2)>=0){localDiffers++;Inc(localDiffByType,local[0].Item4);}}
            }
            return new Dictionary<string,object>{{"run",run},{"clients",clients.Count},{"tickEntityKeysSeenByTwoOrMore",shared},
                {"nonLocalCopiesIdentical",othersIdentical},{"nonLocalCopiesDiffer",othersDiffer},{"nonLocalDifferByType",differByType.OrderByDescending(x=>x.Value).ToDictionary(x=>x.Key,x=>x.Value)},
                {"keysWithLocalCopy",withLocal},{"localCopyDiffersFromOthers",localDiffers},{"localDiffByType",localDiffByType.OrderByDescending(x=>x.Value).ToDictionary(x=>x.Key,x=>x.Value)}};
        }

        sealed class Bits
        {
            byte[] buf=new byte[256];public int Length;public byte[] Data{get{return buf;}}
            public void Write(int value,int width){
                for(int i=0;i<width;i++,Length++){
                    if((Length>>3)>=buf.Length)Array.Resize(ref buf,buf.Length*2);
                    if(((value>>i)&1)!=0)buf[Length>>3]|=(byte)(1<<(Length&7));
                }
            }
        }
        static void CopyBits(Bits w,byte[] src,int from,int to){for(int i=from;i<to;i++)w.Write((src[i>>3]>>(i&7))&1,1);}
        static int FirstDiff(byte[] a,int alen,byte[] b,int blen)
        {
            int n=Math.Min(alen,blen);
            for(int i=0;i<n;i++)if(((a[i>>3]>>(i&7))&1)!=((b[i>>3]>>(i&7))&1))return i;
            return alen==blen?-1:n;
        }
        static TypeStat Stat(ClientResult r,ObjectSchema s){TypeStat t;if(!r.Types.TryGetValue(s.TypeId,out t))r.Types[s.TypeId]=t=new TypeStat{TypeId=s.TypeId,Name=s.Name};return t;}
        static void Count(ClientResult r,string k){long c;r.Failures.TryGetValue(k,out c);r.Failures[k]=c+1;}
        static void Inc(Dictionary<string,long> d,string k){long c;d.TryGetValue(k,out c);d[k]=c+1;}
        static void Example(ClientResult r,int tick,string kind,string detail){if(r.Examples.Count<15)r.Examples.Add(new Dictionary<string,object>{{"run",r.Run},{"client",r.Client},{"tick",tick},{"kind",kind},{"detail",detail}});}
        static string Norm(string m){return System.Text.RegularExpressions.Regex.Replace(m,@"\d+","N");}
        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}
        static string Md5(string path){using(var m=MD5.Create())using(var f=File.OpenRead(path))return BitConverter.ToString(m.ComputeHash(f)).Replace("-","").ToLowerInvariant();}
    }
}
