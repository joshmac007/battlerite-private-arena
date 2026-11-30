// Offline driver for DATAHOST_MODE=all (HostAll): replays a saved run's per-recipient envelopes through HostAll
// exactly as the live hook calls it, without the game. The run's client recordings are the legacy envelopes
// (every all-mode run sent either the identical World packet or the legacy fallback).
//
//   * recipients: client-N recordings, ordered by seat (the init frame's user row 1 is the recipient's own row,
//     whose controlled object is the recipient's hero; seat = rank of that hero index);
//   * Seed: the opening world packets (ticks <= 300) of recipient 0;
//   * per Step tick (from the init frame on; the empty pre-round frames never reach the hook): BeginTick with
//     hero rows built from the recordings (the union of the hero entries' present fields over all recipients -
//     the legacy writer's field set -, Owner = the recipient that receives Local=1, NetworkMovement position
//     from the tail), no projectile rows (projectile spawns take the generic feed path), then
//     Envelope(r, init, recorded packet) for every recipient in seat order; HostAll compares bit for bit.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Gameplay;
using MathCore;
using StunNetwork;

namespace DataHost.Host
{
    static class HostAllReplay
    {
        public static int Run(string[] args,TextWriter Out)
        {
            string root=Arg(args,"--root")??@"D:\Vesper Private Training\verification\arena-native\mixed-test";
            var runs=(Arg(args,"--runs")??"").Split(new[]{','},StringSplitOptions.RemoveEmptyEntries).Select(r=>Path.IsPathRooted(r)?r:Path.Combine(root,r)).ToArray();
            string outPath=Arg(args,"--out");
            var results=new ConcurrentDictionary<string,Dictionary<string,object>>();
            Parallel.ForEach(runs,run=>{
                try{results[Path.GetFileName(run)]=One(run,Out);}
                catch(Exception ex){results[Path.GetFileName(run)]=new Dictionary<string,object>{{"error",ex.ToString()}};Out.WriteLine(Path.GetFileName(run)+": "+ex.GetBaseException().Message);}
            });
            long env=0,id=0,ent=0,eid=0,fb=0;
            foreach(var r in results.Values){
                if(!r.ContainsKey("envelopes"))continue;
                env+=(long)r["envelopes"];id+=(long)r["envelopesIdentical"];ent+=(long)r["entries"];eid+=(long)r["entriesIdentical"];fb+=(long)r["fallbacks"];
            }
            Out.WriteLine("hostall: envelopes "+id+"/"+env+", entries "+eid+"/"+ent+", fallbacks "+fb);
            if(outPath!=null)File.WriteAllText(outPath,new JavaScriptSerializer{MaxJsonLength=int.MaxValue}.Serialize(new Dictionary<string,object>{
                {"tool","ShadowReplay.exe --hostall (dataserver/Host/HostAllReplay.cs)"},{"generated",DateTime.Now.ToString("s")},
                {"envelopes",env},{"envelopesIdentical",id},{"entries",ent},{"entriesIdentical",eid},{"fallbacks",fb},{"runs",results}}));
            return env>0 && env==id?0:1;
        }

        static Dictionary<string,object> One(string run,TextWriter Out)
        {
            var cdirs=Directory.GetDirectories(run,"client-*").Where(d=>Replay(d)!=null).OrderBy(d=>d).ToList();
            var schema=NetworkSchema.LoadClient(cdirs[0]);
            var decoder=new EntityCodec(schema){DecodeComponents=false};
            var recs=cdirs.Select(d=>ShadowReplay.RawEnvelopes(Replay(d)).Select(p=>new{P=p,Parts=HostEnvelope.Parse(p.Item1,p.Item2,schema)}).ToList()).ToList();
            int n=recs.Count;
            // Init frame: first tick > 300 with a hero spawn (decodable spawn of a hero type).
            Func<EnvelopeParts,int,EntityEntry> peekSpawn=(parts,k)=>parts.EntrySpawn[k]?decoder.Decode(new NetBufferIn(parts.Entries[k],parts.EntryBits[k],0)):null;
            int initTick=-1;var heroIdx=new SortedSet<int>();
            foreach(var x in recs[0]){
                if(x.Parts.Tick<=300)continue;
                for(int k=0;k<x.Parts.Entries.Count;k++){var e=peekSpawn(x.Parts,k);if(e!=null && HostRules.IsHero(e.Schema))heroIdx.Add(e.Index);}
                if(heroIdx.Count>0){initTick=x.Parts.Tick;break;}
            }
            if(initTick<0)throw new InvalidOperationException("no init frame");
            var heroList=heroIdx.ToList();
            // Seat of each recording: user row 1 (the recipient's own row) controls the recipient's hero.
            var seatOf=new int[n];int userType=UserTypeId(recs[0].Select(y=>y.Parts),decoder);
            for(int c=0;c<n;c++){
                var init=recs[c].First(x=>x.Parts.Tick==initTick).Parts;
                seatOf[c]=c;
                for(int k=0;k<init.Entries.Count;k++){
                    if(init.EntryIndex[k]!=1 || init.EntrySpawn[k])continue;
                    var e=decoder.Decode(new NetBufferIn(init.Entries[k],init.EntryBits[k],0),schema.ByTypeId(userType).Wire);
                    foreach(int q in e.PresentSlots())if(e.Values[q].Type==GameValueType.GameObjectId){int h=(int)((Gameplay.GameObjects.GameObjectId)e.Values[q]).Index;int s=heroList.IndexOf(h);if(s>=0){seatOf[c]=s;break;}}
                }
            }
            var bySeat=new List<int>[n];
            var order=Enumerable.Range(0,n).OrderBy(c=>seatOf[c]).ToArray();
            var ticks=order.Select(c=>recs[c].GroupBy(x=>x.Parts.Tick).ToDictionary(g=>g.Key,g=>g.Last())).ToArray();
            var mism=new List<string>();var all=new HostAll(l=>{lock(mism)if(mism.Count<40)mism.Add(l);},schema);
            all.Seed(n,recs[order[0]].Where(x=>x.Parts.Tick<=300).Select(x=>x.P));
            var heroSchema=new Dictionary<int,ObjectSchema>();
            long missing=0;
            var tickList=ticks[0].Keys.Where(t=>t>=initTick).OrderBy(t=>t).ToList();
            foreach(int t in tickList){
                if(ticks.Any(d=>!d.ContainsKey(t))){missing++;continue;}
                bool init=t==initTick;
                var rows=new Dictionary<int,HostMirror.HeroState>();
                for(int r=0;r<n;r++){
                    var parts=ticks[r][t].Parts;
                    for(int k=0;k<parts.Entries.Count;k++){
                        int idx=parts.EntryIndex[k];if(!heroIdx.Contains(idx))continue;
                        ObjectSchema hs;
                        if(parts.EntrySpawn[k]){var sp=decoder.Decode(new NetBufferIn(parts.Entries[k],parts.EntryBits[k],0));heroSchema[idx]=sp.Schema;}
                        if(!heroSchema.TryGetValue(idx,out hs))continue;
                        var e=decoder.Decode(new NetBufferIn(parts.Entries[k],parts.EntryBits[k],0),parts.EntrySpawn[k]?0:hs.Wire);
                        HostMirror.HeroState h;
                        if(!rows.TryGetValue(idx,out h)){
                            rows[idx]=h=new HostMirror.HeroState{Seat=heroList.IndexOf(idx),Index=idx,Generation=parts.EntrySpawn[k]?e.Generation:1,TypeId=hs.TypeId,Wire=hs.Wire,Position=Position(e)};
                        }
                        if(e.HasFields && e.Local)h.Owner=r;
                        int controlled=hs.SlotOf("ControlledBy");
                        foreach(int q in e.PresentSlots()){
                            if(q==controlled)continue;                    // per recipient (HostAll decodes it from the init entry)
                            string name=hs.Fields[q].Name;if(name==null)continue;
                            if(!h.Fields.Any(f=>f.Key==name))h.Add(name,e.Values[q]);
                        }
                    }
                }
                all.BeginTick(t,ticks[0][t].Parts.Ms,init,n,rows.Values.OrderBy(h=>h.Seat).ToList(),null);
                if(Environment.GetEnvironmentVariable("HA_DUMP_TICK")==t.ToString())for(int r=0;r<n;r++)foreach(var rem in ticks[r][t].Parts.Removals)
                    Out.WriteLine("    r"+r+" removal "+rem.Index+"/"+rem.Generation+" payload="+rem.HasPayload+" typed="+rem.Typed+" fields="+string.Join(",",rem.Fields.Select(f=>(f.Name??f.Hash.ToString())+"="+f.Value)));
                for(int r=0;r<n;r++)all.Envelope(r,init,ticks[r][t].P.Item1,false);
            }
            Out.WriteLine(Path.GetFileName(run)+" hostall: envelopes "+all.Identical+"/"+all.Envelopes+" entries "+all.EntriesIdentical+"/"+all.Entries+" (recipients "+n+", seats "+string.Join("",order.Select(c=>seatOf[c]))+", ticks missing "+missing+")");
            foreach(var kv in all.Fail.OrderByDescending(k=>k.Value).Take(6))Out.WriteLine("    note "+kv.Value+"  "+kv.Key);
            if(Environment.GetEnvironmentVariable("HA_LOG")!=null)foreach(var l in mism)Out.WriteLine("    "+l);
            return new Dictionary<string,object>{{"envelopes",all.Envelopes},{"envelopesIdentical",all.Identical},{"entries",all.Entries},{"entriesIdentical",all.EntriesIdentical},
                {"fallbacks",all.Fallbacks},{"unknownUpdates",all.UnknownUpdates},{"unknownRemovals",all.UnknownRemovals},{"ticksMissing",missing},
                {"byTypeMismatch",all.ByType.Where(k=>k.Value[0]!=k.Value[1]).ToDictionary(k=>k.Key,k=>(object)(k.Value[0]-k.Value[1]))},
                {"notes",all.Fail.ToDictionary(k=>k.Key,k=>(object)k.Value)},{"firstMismatches",mism}};
        }

        // UserGameData type id from the opening (entity 1's spawn).
        static int UserTypeId(IEnumerable<EnvelopeParts> parts,EntityCodec decoder)
        {
            foreach(var p in parts)for(int k=0;k<p.Entries.Count;k++)if(p.EntryIndex[k]==1 && p.EntrySpawn[k])return decoder.Decode(new NetBufferIn(p.Entries[k],p.EntryBits[k],0)).Schema.TypeId;
            throw new InvalidOperationException("no user row spawn in the opening");
        }

        // NetworkMovement tail: los, hasPos, X float32, Y float32.
        static Vector2 Position(EntityEntry e)
        {
            if(e.Tail==null || e.TailBits<66)return default(Vector2);
            Func<int,uint> u32=at=>{uint v=0;for(int i=0;i<32;i++){int b=at+i;if(((e.Tail[b>>3]>>(b&7))&1)!=0)v|=1u<<i;}return v;};
            return new Vector2(BitConverter.ToSingle(BitConverter.GetBytes(u32(2)),0),BitConverter.ToSingle(BitConverter.GetBytes(u32(34)),0));
        }

        static string Replay(string cdir)
        {
            var d=Path.Combine(cdir,@"Battlerite\ClientReplays");
            if(!Directory.Exists(d))return null;
            return Directory.GetFiles(d,"*.clientreplay").Where(f=>new FileInfo(f).Length>0).OrderByDescending(f=>new FileInfo(f).Length).FirstOrDefault();
        }
        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}
    }
}
