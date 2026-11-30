// "buffApplications" section of EffectsGate: BuffCatalog.ApplicationsFor (rules A1-A9) against the buff spawns of the v410 replays.
// Observed source of a buff spawn on a character = the nearest entity (same Owner; or a buff carried by the same Target; or owned by
// the Target) whose row names the buff type in ANY GameObjectTypeId constant (raw data reference, independent of the rules), preferring
// one removed this or the previous tick, then the most recently spawned; else the spawn's AbilityType row if it names the buff.
// Scored: predicted (an application of that constant that Applies), recipient (relation of Target to Owner admitted), Duration (resolved
// constant equals the spawned Duration to 1e-3), trigger timing, conditions. Precision: co-application (every other unconditional
// application of the same source and recipient class also observed on that target within +-2 ticks) and never-observed constants.
// Baseline = the MatchSim heuristic of 2026-11-29 (every buff constant applies; hostile -> enemy hit, friendly -> ally/self; duration via
// constName Type->Duration, BuffCatalog.DurationNames, own Duration).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DataHost;
using DataHost.Effects;
using Gameplay;

static class Applications
{
    static readonly Regex IdRx=new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"),TypeRx=new Regex(@"(-?\d+)");
    static string Ref(EntityState e,string f){GameValue v;if(!e.TryGet(f,out v))return null;var m=IdRx.Match(v.ToString());return m.Success&&m.Groups[1].Value!="0"?m.Groups[1].Value+"/"+m.Groups[2].Value:null;}
    static int TypeRef(EntityState e,string f){GameValue v;if(!e.TryGet(f,out v))return 0;var m=TypeRx.Match(v.ToString());return m.Success?int.Parse(m.Groups[1].Value):0;}
    static double F(EntityState e,string f,double def=double.NaN){GameValue v;if(!e.TryGet(f,out v))return def;try{switch(v.Type){case GameValueType.Float:{float x=v;return x;}case GameValueType.Int:{int x=v;return x;}case GameValueType.Bool:{bool x=v;return x?1:0;}}}catch{}return def;}
    static string Key(EntityState e){return e.Index+"/"+e.Generation;}

    sealed class Ent{public EntityState E;public RetailType T;public string Key,Owner,Target;public int Spawn,Removed=-1;public bool IsChar,IsBuff;public RetailType Src;}
    sealed class T2{public readonly SortedDictionary<string,SortedDictionary<string,int>> D=new SortedDictionary<string,SortedDictionary<string,int>>(StringComparer.Ordinal);
        public void Add(string k,string c){SortedDictionary<string,int> d;if(!D.TryGetValue(k,out d))D[k]=d=new SortedDictionary<string,int>(StringComparer.Ordinal);int v;d.TryGetValue(c,out v);d[c]=v+1;}
        public object Json(int top=150){return D.OrderByDescending(kv=>kv.Value.Values.Sum()).Take(top).ToDictionary(kv=>kv.Key,kv=>(object)kv.Value.ToDictionary(x=>x.Key,x=>(object)x.Value));}}
    static readonly Dictionary<string,List<string>> Ex=new Dictionary<string,List<string>>();
    static void Example(string k,string s){List<string> l;if(!Ex.TryGetValue(k,out l))Ex[k]=l=new List<string>();if(l.Count<8)l.Add(s);}

    // ---- baseline: MatchSim heuristic (Sim/MatchSim.cs Hit + ApplyBuff, without loadout/rites) ----
    static readonly string[] SimSkip={"Duplicate","Catalyst","Pixie","Inventory","Breastplate","Resilience","SlideBuff","Recast","Trigger"};
    static bool SimConsidered(string n){return !(n.StartsWith("Upgrade")||n=="AbilityType"||n.StartsWith("Parent")||SimSkip.Any(s=>n.Contains(s)));}
    static bool SimHostile(BuffDef bd,string n){return bd.CC!=CCFlags.None||bd.Damage>0||bd.Speed.Any(s=>s.FromSlowFactor||(s.Stack==ModStack.Multiplicative&&s.Value<1))||bd.Type.Bool("IsDebuff")||n.Contains("Debuff")||n.Contains("Slow")||n.Contains("Snare")||n.Contains("Polymorph")||(bd.ResistanceTypeFlag&(1|2|4|8|64|128|256|512|4096))!=0;}
    static bool SimFriendly(BuffDef bd){return bd.Healing>0||bd.Speed.Any(s=>s.Stack==ModStack.MultiplicativeBaseAdd&&s.Value>0)||(bd.ResistanceTypeFlag&32)!=0;}
    static bool SimAdmits(BuffDef bd,string n,RetailType src,string rel)
    {
        if(src.Is(BuffCatalog.BuffTemplateId)&&src.Id==bd.Id)return rel=="self";
        if(src.Is("Ability"))return rel=="self";
        bool h=SimHostile(bd,n),f=SimFriendly(bd);
        if(h)return rel=="enemy";
        if(f)return rel!="enemy";
        return true;
    }
    static double SimDuration(BuffDef bd,RetailType applier,string constName)
    {
        if(bd.HasOwnDuration||applier==null||applier.Id==bd.Id)return bd.Duration;
        double dur=bd.Duration;var names=new List<string>();
        if(constName!=null){names.Add(constName.Replace("Type","Duration"));names.Add(constName+"Duration");}
        names.AddRange(BuffCatalog.DurationNames(bd));
        foreach(var n in names){RetailConst c;if(applier.TryConst(n,out c)){double v=0;try{v=applier.Float(n);}catch{}if(v>0)return v;}}
        if(dur<=0&&applier.HasConst("Duration"))try{dur=applier.Float("Duration");}catch{}
        return dur;
    }

    public static Dictionary<string,object> Run(RetailCatalog cat,BuffCatalog bc,string[] replays,TextWriter Out)
    {
        var byBuff=new T2();var byRule=new T2();var unpredicted=new T2();var conds=new T2();var neverObs=new T2();var coapp=new T2();var coappBase=new T2();
        int nSpawns=0,nWithSource=0,nPredicted=0,nRecip=0,nDur=0,nBoth=0,nTrig=0,nDurKbFail=0,nBaseRecip=0,nBaseDur=0,nBaseBoth=0,nBasePred=0;
        var srcSpawns=new Dictionary<int,int>();var obsApps=new Dictionary<string,int>();
        foreach(var rn in replays){
            var file=Directory.GetFiles(RetailPaths.Replays,"*.clientreplay").FirstOrDefault(x=>Path.GetFileName(x).Contains(rn));if(file==null)continue;
            var w=new ReplayWorld(file,NetworkSchema.Default);
            var live=new Dictionary<string,Ent>();var recent=new List<Ent>();
            var spawnsOn=new Dictionary<string,List<KeyValuePair<int,int>>>();          // target -> (tick, buffId)
            var instApps=new List<Tuple<Ent,string,int,string,int>>();                   // (source entity, target, tick, rel, buffId)
            foreach(var t in w.Ticks()){
                foreach(var r in t.Removed){if(r.Final==null)continue;Ent x;if(live.TryGetValue(Key(r.Final),out x)){x.Removed=t.Number;live.Remove(x.Key);}}
                recent.RemoveAll(x=>x.Removed>=0&&x.Removed<t.Number-3||x.Spawn<t.Number-300);
                var spawned=new List<Ent>();
                foreach(var e in t.Spawned){
                    RetailType rt;cat.TryGet(e.TypeId,out rt);
                    var x=new Ent{E=e,T=rt,Key=Key(e),Owner=Ref(e,"Owner"),Target=Ref(e,"Target"),Spawn=t.Number,IsChar=e.Has("MovementSpeed")&&e.Has("Health"),IsBuff=bc.Get(e.TypeId)!=null};
                    live[x.Key]=x;recent.Add(x);spawned.Add(x);
                    int n;srcSpawns.TryGetValue(e.TypeId,out n);srcSpawns[e.TypeId]=n+1;
                }
                foreach(var b in spawned){
                    var def=bc.Get(b.E.TypeId);if(def==null||b.Target==null)continue;
                    Ent tgt;if(!live.TryGetValue(b.Target,out tgt)||!tgt.IsChar)continue;
                    List<KeyValuePair<int,int>> so;if(!spawnsOn.TryGetValue(b.Target,out so))spawnsOn[b.Target]=so=new List<KeyValuePair<int,int>>();so.Add(new KeyValuePair<int,int>(t.Number,def.Id));
                    nSpawns++;
                    Ent own=null;if(b.Owner!=null)live.TryGetValue(b.Owner,out own);
                    string rel=own==null?"noOwner":own==tgt?"self":!own.IsChar?"ownerNotChar":F(own.E,"Team",-1)==F(tgt.E,"Team",-2)?"ally":"enemy";
                    // observed source from raw references
                    Ent src=null;string[] names=null;int best=int.MaxValue;
                    foreach(var x in recent){
                        if(x==b||x.IsChar||x.T==null||x.Spawn>t.Number)continue;
                        bool ok=b.Owner!=null&&x.Owner==b.Owner||x.IsBuff&&x.Target==b.Target||x.Owner==b.Target;if(!ok)continue;
                        var cs=x.T.Consts.Values.Where(c=>c.ValueType=="GameObjectTypeId"&&!(c.Owner.Path??"").StartsWith("Templates")&&Id(c)==def.Id).Select(c=>c.Name).ToArray();
                        if(cs.Length==0)cs=x.T.Consts.Values.Where(c=>c.ValueType=="GameObjectTypeId"&&!(c.Owner.Path??"").StartsWith("Templates")&&!c.Name.StartsWith("Upgrade")&&BuffCatalog.Specializes(def.Type,Cat(cat,Id(c)))).Select(c=>"~"+c.Name).ToArray();
                        if(cs.Length==0)continue;
                        int score=x.Removed>=t.Number-1&&x.Removed<=t.Number?0+(t.Number-x.Removed):1000+(t.Number-x.Spawn);
                        if(x.Removed>=0&&x.Removed<t.Number-1)score=5000+(t.Number-x.Removed);
                        if(score<best){best=score;src=x;names=cs;}
                    }
                    RetailType srcT=src==null?null:src.T;string timing=src==null?"cast":src.Removed>=t.Number-1&&src.Removed<=t.Number?"rm":t.Number-src.Spawn<=1?"spawn":"alive";
                    if(srcT==null){
                        RetailType ab;if(cat.TryGet(TypeRef(b.E,"AbilityType"),out ab)){var cs=ab.Consts.Values.Where(c=>c.ValueType=="GameObjectTypeId"&&Id(c)==def.Id).Select(c=>c.Name).ToArray();if(cs.Length>0){srcT=ab;names=cs;}}
                    }
                    if(srcT==null){byBuff.Add(def.Name,"no data source (script/rite/environment)");unpredicted.Add("(no data source) "+def.Name,rel);continue;}
                    b.Src=srcT;nWithSource++;
                    bool spec=names[0].StartsWith("~");if(spec)names=names.Select(x=>x.TrimStart('~')).ToArray();
                    int appId=spec?Id(srcT.Consts[names[0]]):def.Id;
                    string pair=srcT.Name+"."+names[0];
                    {int n;obsApps.TryGetValue(srcT.Id+"|"+names[0],out n);obsApps[srcT.Id+"|"+names[0]]=n+1;}
                    if(src!=null)instApps.Add(Tuple.Create(src,b.Target,t.Number,rel,def.Id));
                    double wd=F(b.E,"Duration",0);
                    // baseline
                    if(names.Any(SimConsidered)){nBasePred++;string bn=names.First(SimConsidered);bool br=SimAdmits(def,bn,srcT,rel);double bd=SimDuration(def,srcT,bn);bool bdo=Math.Abs(bd-wd)<1e-3;if(br)nBaseRecip++;if(bdo)nBaseDur++;if(br&&bdo)nBaseBoth++;}
                    // prediction
                    var apps=bc.ApplicationsFor(srcT).Where(a=>a.BuffType.Id==appId&&names.Contains(a.ConstName)).OrderBy(a=>a.Applies?0:1).ThenBy(a=>(int)a.Condition).ToList();
                    if(apps.Count==0||!apps[0].Applies){
                        string why=apps.Count==0?"filtered (skip list)":"classified "+apps[0].Condition;
                        byBuff.Add(def.Name,"not predicted: "+why);unpredicted.Add(pair+" -> "+def.Name,why+" / obs "+rel);continue;
                    }
                    var a0=apps[0];nPredicted++;
                    bool recOk=BuffCatalog.Admits(a0.Recipient,rel);
                    RetailType carrierApplier=null;if(a0.DurationFrom==DurationFrom.CarrierApplierConst&&src!=null){carrierApplier=src.Src;
                        RetailType cab;if(carrierApplier==null&&cat.TryGet(TypeRef(src.E,"AbilityType"),out cab))carrierApplier=cab.TypeRef("CastObject");}   // carrier from a rite (no raw reference): its ability's cast object
                    string dsrc;double pd=bc.ResolveDuration(a0,carrierApplier,out dsrc);
                    bool durOk=wd>0&&Math.Abs(pd-wd)<1e-3||wd<=0&&a0.DurationFrom==DurationFrom.None;
                    if(!durOk&&a0.IsKnockback)nDurKbFail++;
                    bool rmTrig=a0.Trigger==ApplyTrigger.OnLand||a0.Trigger==ApplyTrigger.OnExpire||a0.Trigger==ApplyTrigger.OnHit&&a0.Kind==SourceKind.Projectile;
                    if(a0.Trigger==ApplyTrigger.OnHit&&a0.Kind==SourceKind.Projectile&&timing=="alive")rmTrig=false;   // piercing projectiles hit while alive
                    bool trigOk=a0.Trigger==ApplyTrigger.OnTargetCast||a0.Trigger==ApplyTrigger.OnThreshold||timing=="cast"||(rmTrig?timing=="rm":timing!="rm"||a0.Kind==SourceKind.Melee||a0.Kind==SourceKind.SelfBuff||a0.Kind==SourceKind.Debuff);
                    if(recOk)nRecip++;if(durOk)nDur++;if(recOk&&durOk)nBoth++;if(trigOk)nTrig++;
                    byBuff.Add(def.Name,(recOk?"recipient ok":"recipient FAIL")+", "+(durOk?"duration ok":a0.IsKnockback?"duration FAIL (knockback)":"duration FAIL"));
                    byRule.Add(a0.Rule,(recOk?"recipient ok":"recipient fail")+"/"+(durOk?"duration ok":"duration fail"));
                    if(!recOk)Example("recipient:"+pair+" -> "+def.Name,"pred "+a0.Recipient+" obs "+rel+" ("+a0.Rule+")");
                    if(!durOk)Example("duration:"+pair+" -> "+def.Name,"wire "+wd.ToString("R")+" pred "+pd.ToString("R")+" via "+dsrc);
                    if(!trigOk)Example("trigger:"+pair+" -> "+def.Name,"pred "+a0.Trigger+" ("+a0.Kind+") obs "+timing);
                    if(a0.Condition==ApplyCondition.TargetHasBuff){
                        bool had=recent.Any(x=>x!=b&&x.IsBuff&&x.E.TypeId==def.Id&&x.Target==b.Target&&x.Spawn<t.Number&&(x.Removed<0||x.Removed>=t.Number));
                        conds.Add(pair+" -> "+def.Name+" [TargetHasBuff]",had?"condition met":"condition NOT met");
                    }else if(a0.Condition!=ApplyCondition.Always)conds.Add(pair+" -> "+def.Name+" ["+a0.Condition+"]","observed");
                }
            }
            // co-application precision per source instance
            foreach(var g in instApps.GroupBy(x=>x.Item1.Key+"|"+x.Item2)){
                var f=g.First();var se=f.Item1;if(se.T==null)continue;
                var tgtSpawns=spawnsOn[f.Item2];int tick=f.Item3;string rel=f.Item4;var seen=new HashSet<int>(g.Select(x=>x.Item5));
                foreach(var a in bc.ApplicationsFor(se.T)){
                    if(!a.Unconditional||a.IsKnockback||!BuffCatalog.Admits(a.Recipient,rel))continue;
                    bool obs=seen.Contains(a.BuffType.Id)||tgtSpawns.Any(x=>x.Value==a.BuffType.Id&&Math.Abs(x.Key-tick)<=2);
                    coapp.Add(se.T.Name+"."+a.ConstName+" -> "+a.BuffType.Name,obs?"pass":"fail: not applied");
                }
                foreach(var c in se.T.Consts.Values){
                    if(c.ValueType!="GameObjectTypeId"||(c.Owner.Path??"").StartsWith("Templates")||!c.Owner.IsCharacterPath&&!(c.Owner.Path??"").StartsWith("Buffs")||!SimConsidered(c.Name))continue;
                    var d=bc.Get(Id(c));if(d==null||d.Type.Is(BuffCatalog.KnockbackTemplateId)||c.Name.StartsWith("Knockback")||!SimAdmits(d,c.Name,se.T,rel))continue;
                    bool obs=seen.Contains(d.Id)||tgtSpawns.Any(x=>x.Value==d.Id&&Math.Abs(x.Key-tick)<=2);
                    coappBase.Add(se.T.Name+"."+c.Name+" -> "+d.Name,obs?"pass":"fail: not applied");
                }
            }
            Out.WriteLine("buffApplications: "+Path.GetFileName(file)+" spawns so far "+nSpawns);
        }
        // never observed: unconditional applications of sources seen >= 10 times
        int neverRules=0,neverBase=0;
        foreach(var kv in srcSpawns){
            if(kv.Value<10)continue;RetailType st;if(!cat.TryGet(kv.Key,out st))continue;
            foreach(var a in bc.ApplicationsFor(st)){
                int n;obsApps.TryGetValue(st.Id+"|"+a.ConstName,out n);
                if(n>0)continue;
                if(a.Unconditional&&!a.IsKnockback){neverRules++;neverObs.Add(st.Name+"."+a.ConstName+" -> "+a.BuffType.Name,"rules: Always ("+a.Recipient+"), source spawns "+kv.Value);}
                else if(!a.IsKnockback&&SimConsidered(a.ConstName))neverObs.Add(st.Name+"."+a.ConstName+" -> "+a.BuffType.Name,"rules: "+a.Condition+" (not applied unconditionally), source spawns "+kv.Value);
                if(!a.IsKnockback&&SimConsidered(a.ConstName)&&a.Source.Consts[a.ConstName].Owner.IsCharacterPath)neverBase++;
            }
        }
        Func<int,int,object> pct=(p,tot)=>new Dictionary<string,object>{{"pass",p},{"total",tot},{"pct",tot==0?0:Math.Round(100.0*p/tot,1)}};
        Func<T2,object> sumT=tl=>{int p=tl.D.Values.Sum(d=>d.Where(x=>x.Key=="pass").Sum(x=>x.Value)),tt=tl.D.Values.Sum(d=>d.Values.Sum());return pct(p,tt);};
        var res=new Dictionary<string,object>{
            {"summary",new Dictionary<string,object>{{"pass",nBoth},{"total",nWithSource},{"note","observed buff spawns on characters with a data source: recipient and Duration both correct"}}},
            {"scope","BuffCatalog.ApplicationsFor(source) rules A1-A9 (Effects/Applications.cs) vs every buff entity spawned on a character in the v410 replays. Source = nearest entity (same owner / carrier on target) whose row names the buff in any constant (raw data, not the rules), else the AbilityType row."},
            {"observedBuffSpawns",nSpawns},{"withDataSource",nWithSource},{"noDataSource",nSpawns-nWithSource},
            {"coverage (predicted as applied)",pct(nPredicted,nWithSource)},
            {"recipientCorrect",pct(nRecip,nWithSource)},{"durationCorrect",pct(nDur,nWithSource)},{"recipientAndDurationCorrect",pct(nBoth,nWithSource)},
            {"recipientCorrectOfPredicted",pct(nRecip,nPredicted)},{"durationCorrectOfPredicted",pct(nDur,nPredicted)},{"durationFailsThatAreKnockback (distance-scaled, spec 4)",nDurKbFail},
            {"triggerTimingConsistentOfPredicted",pct(nTrig,nPredicted)},
            {"baselineMatchSimHeuristic",new Dictionary<string,object>{{"considered",pct(nBasePred,nWithSource)},{"recipientCorrect",pct(nBaseRecip,nWithSource)},{"durationCorrect",pct(nBaseDur,nWithSource)},{"recipientAndDurationCorrect",pct(nBaseBoth,nWithSource)},
                {"coApplicationPrecision",sumT(coappBase)},{"constantsNeverObserved (sources >= 10 spawns)",neverBase}}},
            {"coApplicationPrecision",sumT(coapp)},{"unconditionalNeverObserved (sources >= 10 spawns)",neverRules},
            {"byBuffType",byBuff.Json()},{"byRule",byRule.Json()},{"notPredicted",unpredicted.Json(80)},{"conditions",conds.Json()},
            {"coApplication",coapp.Json(80)},{"coApplicationBaseline",coappBase.Json(80)},{"neverObserved",neverObs.Json(120)},{"examples",Ex.ToDictionary(kv=>kv.Key,kv=>(object)kv.Value)}};
        return res;
    }
    static RetailType Cat(RetailCatalog c,int id){RetailType t;return c.TryGet(id,out t)?t:null;}
    static int Id(RetailConst c){try{return RetailValue.TypeId(c.Value);}catch{return 0;}}
}
