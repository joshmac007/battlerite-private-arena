// RoundTripV409.exe: the RoundTripTest gate on the v409 replays, decoded with the v409 retail data
// (D:\Steam\steamapps\common\Battlerite\Old\409: NetworkStructure.bin, Gameplay.go.bin and the folders DataIO.Load reads),
// followed by a champion evidence census (champions x replays x releases) for v409 against v410.
//
// Usage: RoundTripV409.exe [--data <v409 dir>] [--replays <dir>] [--extra <dir>] [--out <json>] [--no-census]
//   --data    v409 data folder (default Old\409)
//   --replays installed ClientReplays (default; v409 files selected by header GameplayVersion)
//   --extra   second v409 folder (default Old\409\ClientReplays); files whose name is not in --replays are also checked
// The round trip uses RoundTripTest.Run (same checks: bit-identical re-encode, no-padFill, component section).
// Census: per character entity of a roster champion (type name = inventory "object"):
//   releases     = AbilityCastCount steps (retail increments it on the release tick; specs/cast-pipeline.md R2), attributed to
//                  CastingAbilityType at that tick (v409 Gameplay.go.bin names; inventory ability names when the id is in the inventory)
//   castObjects  = spawns of an inventory castObject type whose Owner is that character
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Gameplay;

namespace DataHost
{
    static class RoundTripV409
    {
        static TextWriter Out{get{return RoundTripTest.Out;}}
        static readonly Regex IdRx=new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)");
        static readonly Regex NumRx=new Regex(@"-?\d+");

        static int Main(string[] args)
        {
            RetailBoot.Install();
            return Run(args);
        }

        static string Arg(string[] a,string k){int i=Array.IndexOf(a,k);return i>=0 && i+1<a.Length?a[i+1]:null;}

        static int Run(string[] args)
        {
            string game=RetailPaths.GameRoot;
            // Default data: dataserver/data/v409 (copy of the files DataIO needs), else the original Old\409 folder.
            string local=Path.GetFullPath(Path.Combine(Path.GetDirectoryName(typeof(RoundTripV409).Assembly.Location),@"..\data\v409"));
            string data=Arg(args,"--data")??(File.Exists(Path.Combine(local,"NetworkStructure.bin"))?local:Path.Combine(game,@"Old\409"));
            string replays=Arg(args,"--replays")??RetailPaths.Replays;
            string extra=Arg(args,"--extra")??Path.Combine(game,@"Old\409\ClientReplays");
            string exeDir=Path.GetDirectoryName(typeof(RoundTripV409).Assembly.Location);
            string outputs=Path.GetFullPath(Path.Combine(exeDir,@"..\..\..\..\outputs"));
            string outPath=Arg(args,"--out")??Path.Combine(outputs,"Data host - v409 round trip.json");
            string tmp=Path.Combine(Path.GetTempPath(),"dh-v409-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            var js=new JavaScriptSerializer{MaxJsonLength=int.MaxValue};

            RoundTripTest.ToolName="work/arena-native/dataserver/bin/RoundTripV409.exe";
            Out.WriteLine("== Installed ClientReplays, v409 ==");
            int rc1=RoundTripTest.Run(new[]{"--data",data,"--version","409","--replays",replays,"--out",Path.Combine(tmp,"main.json")});
            var schema409=RoundTripTest.LastSchema;
            var main=js.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(tmp,"main.json")));

            // Extra v409 recordings that are only in the Old\409 copy.
            var installed=new HashSet<string>(Directory.GetFiles(replays,"*.clientreplay").Select(Path.GetFileName),StringComparer.OrdinalIgnoreCase);
            var extraFiles=Directory.Exists(extra)?Directory.GetFiles(extra,"*.clientreplay").Where(f=>!installed.Contains(Path.GetFileName(f))).OrderBy(f=>f).ToArray():new string[0];
            Dictionary<string,object> extraReport=null;int rc2=0;
            if(extraFiles.Length>0){
                string ed=Path.Combine(tmp,"extra");Directory.CreateDirectory(ed);
                foreach(var f in extraFiles)File.Copy(f,Path.Combine(ed,Path.GetFileName(f)));
                Out.WriteLine("== "+extra+" (only there: "+extraFiles.Length+" files), v409 ==");
                rc2=RoundTripTest.Run(new[]{"--data",data,"--version","409","--replays",ed,"--out",Path.Combine(tmp,"extra.json")});
                extraReport=js.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(tmp,"extra.json")));
            }

            var report=new Dictionary<string,object>{
                {"generated",DateTime.Now.ToString("s")},
                {"tool","work/arena-native/dataserver/bin/RoundTripV409.exe "+string.Join(" ",args)},
                {"v409Data",new Dictionary<string,object>{
                    {"folder",data},{"networkStructure",schema409.NetworkStructurePath},{"gameplayBin",schema409.GameplayBin},
                    {"networkStructureBytes",new FileInfo(schema409.NetworkStructurePath).Length},{"gameplayBinBytes",new FileInfo(schema409.GameplayBin).Length},
                    {"networkStructureSha256",Sha(schema409.NetworkStructurePath)},{"gameplayBinSha256",Sha(schema409.GameplayBin)},
                    {"types",schema409.NumTypes},{"effects",schema409.NumEffects},
                    {"note","Same assemblies (installed v410 MergedUnity/MergedShared) for loader, GameValueSerializer and component deserializers; only the data files are v409."}}},
                {"installedReplays",main},
                {"extraReplays",extraReport==null?null:(object)new Dictionary<string,object>{
                    {"folder",extra},{"files",extraFiles.Select(Path.GetFileName).ToList()},
                    {"note","Recordings present only in the Old\\409 copy (dated 2026-04..06, match types TRAINING/PRIVATE/VSAI/QUICK2V2/CAMPAIGN; many are 149-byte stubs). Provenance not established here; they decode with the retail v409 schema."},
                    {"report",extraReport}}}};

            if(!args.Contains("--no-census")){
                Out.WriteLine("== Census ==");
                var inv=js.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(outputs,"Battlerite retail roster inventory.json")));
                var cat409=RetailCatalog.Load(game,schema409.GameplayBin);
                var cat410=RetailCatalog.Load(game);
                var v409Main=Directory.GetFiles(replays,"*.clientreplay").Where(f=>ReplayReader.ReadHeader(f).GameplayVersion==409).OrderBy(f=>f).ToList();
                var v409Extra=extraFiles.Where(f=>ReplayReader.ReadHeader(f).GameplayVersion==409).ToList();
                var v410=Directory.GetFiles(replays,"*.clientreplay").Concat(extraFiles).Where(f=>ReplayReader.ReadHeader(f).GameplayVersion==410).OrderBy(f=>f).ToList();
                report["versionDiff"]=VersionDiff(cat409,cat410,schema409,NetworkSchema.Default);
                report["census"]=Census(inv,cat409,cat410,schema409,NetworkSchema.Default,v409Main,v409Extra,v410);
            }
            File.WriteAllText(outPath,RoundTripTest.Pretty(js.Serialize(report)));
            Directory.Delete(tmp,true);
            Out.WriteLine("Report: "+outPath);
            return rc1==0 && rc2==0?0:1;
        }

        static string Sha(string f){using(var s=System.Security.Cryptography.SHA256.Create())using(var r=File.OpenRead(f))return BitConverter.ToString(s.ComputeHash(r)).Replace("-","");}

        sealed class Champ{public string Name,Object;public int Id;public Dictionary<int,string> Abilities=new Dictionary<int,string>();public Dictionary<int,string> CastObjects=new Dictionary<int,string>();}
        sealed class ReplayCensus
        {
            public string File,Set,MatchType;public int Version;
            public Dictionary<string,int> Entities=new Dictionary<string,int>();                 // champion -> character entities
            public Dictionary<string,Dictionary<string,int>> Releases=new Dictionary<string,Dictionary<string,int>>();   // champion -> ability -> n
            public Dictionary<string,Dictionary<string,int>> CastObjects=new Dictionary<string,Dictionary<string,int>>();
            public string Error;
        }

        static Dictionary<string,object> Census(Dictionary<string,object> inv,RetailCatalog cat409,RetailCatalog cat410,NetworkSchema s409,NetworkSchema s410,
            List<string> v409Main,List<string> v409Extra,List<string> v410)
        {
            var champs=new List<Champ>();
            foreach(Dictionary<string,object> c in (System.Collections.ArrayList)inv["champions"]){
                var ch=new Champ{Name=(string)c["name"],Object=(string)c["object"],Id=Convert.ToInt32(c["id"])};
                foreach(var key in new[]{"abilities","additionalAbilityDefinitions"}){
                    object l;if(!c.TryGetValue(key,out l) || l==null)continue;
                    foreach(Dictionary<string,object> a in (System.Collections.ArrayList)l){
                        int id=Convert.ToInt32(a["id"]);string n=(string)a["name"];
                        if(!ch.Abilities.ContainsKey(id))ch.Abilities[id]=n;
                        object co;if(a.TryGetValue("castObject",out co) && co!=null && Convert.ToInt32(co)!=0 && !ch.CastObjects.ContainsKey(Convert.ToInt32(co)))ch.CastObjects[Convert.ToInt32(co)]=n;
                    }
                }
                champs.Add(ch);
            }
            var byObject=champs.ToDictionary(c=>c.Object);
            var results=new List<ReplayCensus>();
            var jobs=v409Main.Select(f=>Tuple.Create(f,"v409 installed",s409,cat409))
                .Concat(v409Extra.Select(f=>Tuple.Create(f,"v409 Old\\409 extra",s409,cat409)))
                .Concat(v410.Select(f=>Tuple.Create(f,"v410",s410,cat410))).ToList();
            var bag=new System.Collections.Concurrent.ConcurrentBag<ReplayCensus>();
            System.Threading.Tasks.Parallel.ForEach(jobs,new System.Threading.Tasks.ParallelOptions{MaxDegreeOfParallelism=Math.Max(1,Environment.ProcessorCount-1)},j=>{
                var r=new ReplayCensus{File=Path.GetFileName(j.Item1),Set=j.Item2};
                try{Scan(j.Item1,j.Item3,j.Item4,byObject,r);}catch(Exception ex){r.Error=ex.GetBaseException().Message;}
                bag.Add(r);
            });
            results=bag.OrderBy(r=>r.Set).ThenBy(r=>r.File).ToList();

            Func<IEnumerable<ReplayCensus>,string,Dictionary<string,object>> agg=(rs,ch)=>{
                var withC=rs.Where(r=>r.Entities.ContainsKey(ch)).ToList();
                var rel=new Dictionary<string,int>();var co=new Dictionary<string,int>();
                foreach(var r in withC){
                    Dictionary<string,int> d;
                    if(r.Releases.TryGetValue(ch,out d))foreach(var kv in d){int n;rel.TryGetValue(kv.Key,out n);rel[kv.Key]=n+kv.Value;}
                    if(r.CastObjects.TryGetValue(ch,out d))foreach(var kv in d){int n;co.TryGetValue(kv.Key,out n);co[kv.Key]=n+kv.Value;}
                }
                return new Dictionary<string,object>{
                    {"replays",withC.Count},{"characterEntities",withC.Sum(r=>r.Entities[ch])},
                    {"releases",rel.Values.Sum()},{"abilitiesReleased",rel.Count},{"castObjectSpawns",co.Values.Sum()},
                    {"recordings",withC.Select(r=>r.File).ToList()},
                    {"releasesByAbility",rel.OrderByDescending(k=>k.Value).ToDictionary(k=>k.Key,k=>k.Value)},
                    {"castObjectsByAbility",co.OrderByDescending(k=>k.Value).ToDictionary(k=>k.Key,k=>k.Value)}};
            };
            var in410=new HashSet<string>(results.Where(r=>r.Set=="v410").SelectMany(r=>r.Entities.Keys));
            var missing=champs.Where(c=>!in410.Contains(c.Name)).Select(c=>c.Name).ToList();
            var perChampion=new List<Dictionary<string,object>>();
            foreach(var c in champs){
                var a=agg(results.Where(r=>r.Set=="v409 installed"),c.Name);
                var b=agg(results.Where(r=>r.Set=="v409 Old\\409 extra"),c.Name);
                var d=agg(results.Where(r=>r.Set=="v410"),c.Name);
                perChampion.Add(new Dictionary<string,object>{{"champion",c.Name},{"object",c.Object},{"championId",c.Id},
                    {"missingInV410",missing.Contains(c.Name)},
                    {"v409Installed",a},{"v409Extra",b},{"v410",d},{"abilityConstantChanges409to410",AbilityDiff(c,cat409,cat410)}});
            }
            Out.WriteLine("champion                v409(43): replays releases | extra: replays releases | v410: replays releases");
            foreach(var p in perChampion){
                Func<string,string> f=k=>{var d=(Dictionary<string,object>)p[k];return d["replays"]+" "+d["releases"];};
                Out.WriteLine(((string)p["champion"]).PadRight(22)+((bool)p["missingInV410"]?"* ":"  ")+f("v409Installed").PadRight(14)+" | "+f("v409Extra").PadRight(12)+" | "+f("v410"));
            }
            var gained=perChampion.Where(p=>(bool)p["missingInV410"] && (int)((Dictionary<string,object>)p["v409Installed"])["replays"]+(int)((Dictionary<string,object>)p["v409Extra"])["replays"]>0).Select(p=>(string)p["champion"]).ToList();
            return new Dictionary<string,object>{
                {"method","Champion = character entity whose v409/v410 Gameplay.go.bin type name equals the inventory 'object'. Release = AbilityCastCount step on that entity (spec R2: increments on the release tick), ability = CastingAbilityType at that tick (inventory name if listed, else Gameplay.go.bin name, '?' if unset). castObjectSpawns = spawns of an inventory castObject type with Owner = that character. Counts only what the recording's snapshots carry (other players' AbilityCastCount needs SyncType All/OtherUsers)."},
                {"championsMissingInV410",missing},{"missingInV410WithV409Evidence",gained},
                {"missingInV410WithoutV409Evidence",missing.Except(gained).ToList()},
                {"totals",new Dictionary<string,object>{
                    {"v409InstalledReplays",results.Count(r=>r.Set=="v409 installed")},{"v409ExtraReplays",results.Count(r=>r.Set=="v409 Old\\409 extra")},{"v410Replays",results.Count(r=>r.Set=="v410")},
                    {"v409ChampionsSeen",perChampion.Count(p=>(int)((Dictionary<string,object>)p["v409Installed"])["replays"]+(int)((Dictionary<string,object>)p["v409Extra"])["replays"]>0)},
                    {"v410ChampionsSeen",in410.Count},{"scanErrors",results.Count(r=>r.Error!=null)}}},
                {"champions",perChampion},
                {"replays",results.Select(r=>new Dictionary<string,object>{{"file",r.File},{"set",r.Set},{"error",r.Error},
                    {"champions",r.Entities.Keys.OrderBy(x=>x).Select(ch=>new Dictionary<string,object>{{"champion",ch},{"entities",r.Entities[ch]},
                        {"releases",r.Releases.ContainsKey(ch)?r.Releases[ch].Values.Sum():0},{"castObjectSpawns",r.CastObjects.ContainsKey(ch)?r.CastObjects[ch].Values.Sum():0}}).ToList()}}).ToList()}};
        }

        // Whole-file comparison of the v409 and v410 data, plus the assembly comparison done with Mono.Cecil (static facts).
        static Dictionary<string,object> VersionDiff(RetailCatalog a,RetailCatalog b,NetworkSchema s409,NetworkSchema s410)
        {
            var ia=new HashSet<int>(a.Types.Select(t=>t.Id));var ib=new HashSet<int>(b.Types.Select(t=>t.Id));
            var changes=new List<string>();var changedTypes=new HashSet<string>();
            foreach(var id in ia.Intersect(ib)){
                var x=a.Get(id);var y=b.Get(id);
                var ox=new Dictionary<string,string>();foreach(var c in x.OwnConsts)ox[c.Name]=c.Value;
                var oy=new Dictionary<string,string>();foreach(var c in y.OwnConsts)oy[c.Name]=c.Value;
                foreach(var k in ox.Keys.Union(oy.Keys)){string u,v;ox.TryGetValue(k,out u);oy.TryGetValue(k,out v);if(u!=v){changes.Add(x.Name+"."+k+": "+u+" -> "+v);changedTypes.Add(x.Name);}}
            }
            var onlyB=ib.Except(ia).Select(id=>b.Get(id)).ToList();
            var netOnlyB=s410.Types.Where(t=>s409.ByTypeId(t.TypeId)==null).ToList();
            int shifted=s409.Types.Count(t=>s410.ByTypeId(t.TypeId)!=null && s410.ByTypeId(t.TypeId).Wire!=t.Wire);
            int fieldDiff=s409.Types.Count(t=>{var u=s410.ByTypeId(t.TypeId);return u!=null && (u.Fields.Length!=t.Fields.Length || u.Fields.Where((f,i)=>f.Hash!=t.Fields[i].Hash || f.ValueType!=t.Fields[i].ValueType || f.Sync!=t.Fields[i].Sync).Any());});
            return new Dictionary<string,object>{
                {"gameplay",new Dictionary<string,object>{{"typesV409",ia.Count},{"typesV410",ib.Count},{"onlyV409",ia.Except(ib).Count()},
                    {"onlyV410",onlyB.Count},{"onlyV410Paths",onlyB.GroupBy(t=>t.Path).ToDictionary(g=>g.Key,g=>g.Count())},
                    {"typesWithOwnConstantChanges",changedTypes.Count},{"ownConstantChanges",changes}}},
                {"networkStructure",new Dictionary<string,object>{{"typesV409",s409.NumTypes},{"typesV410",s410.NumTypes},{"effectsV409",s409.NumEffects},{"effectsV410",s410.NumEffects},
                    {"onlyV410",netOnlyB.Count},{"onlyV410Names",netOnlyB.Select(t=>t.Name).Take(10).ToList()},
                    {"sharedTypesWithDifferentWireIndex",shifted},{"sharedTypesWithDifferentFieldTable",fieldDiff}}},
                {"assemblies","Manifest 1704729477857588410 (work/build-audit/binaries; same MergedUnity as 2532858624620215125, 7368516372158599811, 7880398262185884077, 7928063212076981141) has VersionData..cctor with ldc 409: the v409 client. Mono.Cecil body diff against the installed v410 MergedUnity: 1,143 same-name methods differ, all in the Steamworks wrapper (#Ipc, renamed types), Platform.SteamPlatform, SeasonManager.GetSeasons, TextureScale, LeaderboardView/AcceptLegalTermsPopup bindings; MergedShared differs in VersionData..cctor and YouTubeUploader only. No gameplay, serializer or component code differs."},
                {"conclusion","v409 -> v410 adds 100 SharedSeason types (Seasons\\Shared) and changes SharedSeason4's end date; everything else in Gameplay.go.bin and the gameplay code is identical. The extra types shift type indices on the wire, which is why the v410 schema misreads v409 replays. v409 replays are behaviour evidence for v410."}};
        }

        // Inventory ability constants that differ between the v409 and v410 Gameplay.go.bin (resolved with inheritance).
        static List<Dictionary<string,object>> AbilityDiff(Champ c,RetailCatalog a,RetailCatalog b)
        {
            var res=new List<Dictionary<string,object>>();
            foreach(var kv in c.Abilities){
                RetailType x,y;bool hx=a.TryGet(kv.Key,out x),hy=b.TryGet(kv.Key,out y);
                if(!hx || !hy){res.Add(new Dictionary<string,object>{{"ability",kv.Value},{"id",kv.Key},{"inV409",hx},{"inV410",hy}});continue;}
                var ch=new Dictionary<string,object>();
                foreach(var n in x.Consts.Keys.Union(y.Consts.Keys)){
                    string va=x.Raw(n),vb=y.Raw(n);
                    if(va!=vb)ch[n]=new[]{va,vb};
                }
                if(ch.Count>0)res.Add(new Dictionary<string,object>{{"ability",kv.Value},{"id",kv.Key},{"changed",ch}});
            }
            return res;
        }

        static int Ref(EntityState e,string f)
        {
            GameValue v;if(!e.TryGet(f,out v))return -1;
            var m=IdRx.Match(v.ToString());return m.Success && m.Groups[1].Value!="0"?int.Parse(m.Groups[1].Value):-1;
        }
        static int Num(GameValue v){var m=NumRx.Match(v.ToString());return m.Success?int.Parse(m.Value):0;}

        static void Scan(string path,NetworkSchema schema,RetailCatalog cat,Dictionary<string,Champ> byObject,ReplayCensus r)
        {
            var h=ReplayReader.ReadHeader(path);r.Version=h.GameplayVersion;r.MatchType=h.MatchType;
            var world=new ReplayWorld(path,schema);
            var champOf=new Dictionary<EntityState,Champ>();
            var lastCount=new Dictionary<EntityState,int>();
            foreach(var t in world.Ticks()){
                foreach(var e in t.Spawned){
                    Champ c;
                    if(e.TypeName!=null && byObject.TryGetValue(e.TypeName,out c)){champOf[e]=c;Inc(r.Entities,c.Name);continue;}
                }
                foreach(var e in t.Spawned){
                    if(champOf.ContainsKey(e))continue;
                    int own=Ref(e,"Owner");if(own<0)continue;
                    var o=world.Entity(own);Champ c;
                    if(o==null || !champOf.TryGetValue(o,out c))continue;
                    string n;if(c.CastObjects.TryGetValue(e.TypeId,out n))Inc(r.CastObjects,c.Name,n);
                }
                foreach(var e in t.Spawned.Concat(t.Updated)){
                    Champ c;if(!champOf.TryGetValue(e,out c))continue;
                    int slot=e.Schema.SlotOf("AbilityCastCount");if(slot<0 || !e.Seen[slot])continue;
                    int n=Num(e.Values[slot]),prev;
                    bool had=lastCount.TryGetValue(e,out prev);lastCount[e]=n;
                    if(!had || n<=prev)continue;
                    string ability="?";GameValue at;
                    if(e.TryGet("CastingAbilityType",out at)){
                        int id=TypeIdOf(at,schema);
                        if(id!=0){string nm;RetailType rt;ability=c.Abilities.TryGetValue(id,out nm)?nm:cat.TryGet(id,out rt)?rt.Name:id.ToString();}
                    }
                    for(int k=prev;k<n;k++)Inc(r.Releases,c.Name,ability);
                }
            }
        }

        static int TypeIdOf(GameValue v,NetworkSchema schema)
        {
            if(v.Type==GameValueType.GameObjectTypeId){
                try{return ((Gameplay.GameObjects.GameObjectTypeId)v).Id;}catch{}
            }
            return Num(v);
        }

        static void Inc(Dictionary<string,int> d,string k){int n;d.TryGetValue(k,out n);d[k]=n+1;}
        static void Inc(Dictionary<string,Dictionary<string,int>> d,string a,string b){Dictionary<string,int> x;if(!d.TryGetValue(a,out x))d[a]=x=new Dictionary<string,int>();Inc(x,b);}
    }
}
