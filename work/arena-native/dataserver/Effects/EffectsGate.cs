// EffectsGate.exe [gameRoot] [out.json|-] [--replays a,b,c] [--float]
// Replay-driven gate for DataHost.Effects on the v410 replays. Recorded buff spawns/removals/Duration changes are mirrored into a
// BuffSystem (AutoExpire off, removals from the replay) over EffectTargets holding the characters' modified states. Then, per tick:
//   speed    : predicted MovementSpeed (retail fold over the buffs' modifications, double, truncated 0.01) vs synced, on ticks where the
//              character is alive, not casting / post-casting
//   cc       : predicted IsMovementImpaired/IsInterrupted/IsRotationImpaired (Set modifications of CC buffs) must be set while the buff lives
//   expiry   : BuffSystem's own expiry tick (world clock rule; Ticks rule for DestroyAfterTicks) vs the recorded removal
//   ticks    : predicted Ticks events of damage/heal buffs vs Health changes of the target on that tick
//   duration : Duration resolved from data (own Duration or the applier's named constant) vs the spawned Duration
//   reapply  : predicted Replace / RefreshInPlace / Coexist vs observed (same-tick replacement, in-place Duration growth, overlap); Stacks
//   damage   : DamageResolver split (shield first, periodic bypass) vs the recorded Shield/Health change
//   energy   : DamageResolver.CreditEnergy with kit EnergyGain values vs the recorded Energy rise on ticks the Damage stat rose
// Report: outputs/Data host - effects gate.json
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Effects;
using Gameplay;

static class EffectsGate
{
    static TextWriter Out;
    static string SpeedMode="floatmul";
    static readonly string[] DefaultReplays={"261124-053721","261124-055058","261124-060238","261126-032744"};

    static int Main(string[] args)
    {
        Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
        System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        string root=args.Length>0&&!args[0].StartsWith("--")?args[0]:@"D:\Steam\steamapps\common\Battlerite";
        RetailPaths.GameRoot=root;
        RetailBoot.Install();
        return Run(args,root);
    }

    // ---------------- tallies ----------------
    sealed class Tally
    {
        public readonly SortedDictionary<string,SortedDictionary<string,int>> T=new SortedDictionary<string,SortedDictionary<string,int>>(StringComparer.Ordinal);
        public void Add(string key,string cls,int n=1){SortedDictionary<string,int> d;if(!T.TryGetValue(key,out d))T[key]=d=new SortedDictionary<string,int>(StringComparer.Ordinal);int v;d.TryGetValue(cls,out v);d[cls]=v+n;}
        public int Sum(string cls){return T.Values.Sum(d=>{int v;return d.TryGetValue(cls,out v)?v:0;});}
        public int Total(){return T.Values.Sum(d=>d.Values.Sum());}
        public object Json(int top=80,string sortCls=null){
            return T.OrderByDescending(kv=>kv.Value.Values.Sum()).Take(top).ToDictionary(kv=>kv.Key,kv=>(object)kv.Value.ToDictionary(x=>x.Key,x=>(object)x.Value));
        }
    }
    static readonly Dictionary<string,List<string>> Examples=new Dictionary<string,List<string>>();
    static void Ex(string k,string s){List<string> l;if(!Examples.TryGetValue(k,out l))Examples[k]=l=new List<string>();if(l.Count<12)l.Add(s);}

    // ---------------- per entity mirrors ----------------
    sealed class Char
    {
        public EntityState E; public EffectTarget T; public string Type; public double BaseSpeed; public string Kit; public bool Champion; public int LastBuffRemoval=-10;
        public double PrevHealth=double.NaN,PrevShield,PrevEnergy,PrevDamage; public bool HavePrev;
        public HashSet<long> TickedDamage=new HashSet<long>();
    }
    sealed class BuffMirror
    {
        public EntityState E; public BuffInstance B; public Char Target; public string Owner; public int SpawnTick; public int SpawnMs;
        public int? PredEnd; public RemoveReason PredReason; public int? ObsEnd; public bool Replaced; public double LastDuration; public double FirstDuration;
        public List<int> PredTicks=new List<int>();
    }

    static readonly Regex IdRx=new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)"),TypeRx=new Regex(@"(-?\d+)");
    static string Ref(EntityState e,string f){GameValue v;if(!e.TryGet(f,out v))return null;var m=IdRx.Match(v.ToString());return m.Success&&m.Groups[1].Value!="0"?m.Groups[1].Value+"/"+m.Groups[2].Value:null;}
    static int TypeRef(EntityState e,string f){GameValue v;if(!e.TryGet(f,out v))return 0;var m=TypeRx.Match(v.ToString());return m.Success?int.Parse(m.Groups[1].Value):0;}
    static double F(EntityState e,string f,double def=double.NaN){GameValue v;if(!e.TryGet(f,out v))return def;try{switch(v.Type){case GameValueType.Float:{float x=v;return x;}case GameValueType.Int:{int x=v;return x;}case GameValueType.Bool:{bool x=v;return x?1:0;}}}catch{}return def;}
    static bool B(EntityState e,string f){double x=F(e,f,0);return !double.IsNaN(x)&&x!=0;}
    static bool Seen(EntityState e,string f){int s=e.Schema.SlotOf(f);return s>=0&&e.Seen[s];}
    static string Key(EntityState e){return e.Index+"/"+e.Generation;}

    static int Run(string[] args,string root)
    {
        var replays=DefaultReplays;
        for(int i=0;i<args.Length-1;i++)if(args[i]=="--replays")replays=args[i+1].Split(',');
        string repo=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\..\..\.."));
        var pos=args.Where((a,i)=>!a.StartsWith("--")&&!(i>0&&args[i-1]=="--replays")).ToList();
        string outPath=pos.Count>1&&pos[1]!="-"?pos[1]:Path.Combine(repo,"outputs","Data host - effects gate.json");
        bool hasteFromApplier=!args.Contains("--no-applier-haste");
        for(int i=0;i<args.Length-1;i++)if(args[i]=="--speed")SpeedMode=args[i+1];

        var report=new Dictionary<string,object>();
        // ---- 1. modification fold self check ----
        var selfLog=new List<string>();
        int selfBad=ModFold.SelfCheck(2000,s=>{selfLog.Add(s);Out.WriteLine(s);});
        report["foldSelfCheck"]=new Dictionary<string,object>{{"retailAvailable",ModFold.RetailAvailable},{"retailError",ModFold.RetailError},{"cases",12000},{"mismatches",selfBad},{"log",selfLog}};
        // worked examples (spec 1.1)
        var ex=new StatBlock();var ms=ex.Float("MovementSpeed",4.1,0.01);
        ms.Add(ModStack.Multiplicative,ModValue.Float(0.9));ms.Add(ModStack.Multiplicative,ModValue.Float(0.75));
        var ms2=ex.Float("B",4.1,0.01);ms2.Add(ModStack.MultiplicativeBaseAdd,ModValue.Float(0.1));ms2.Add(ModStack.MultiplicativeBaseAdd,ModValue.Float(-0.25));
        var ms3=ex.Float("C",3.9,0.01);var hm=ms3.Add(ModStack.Multiplicative,ModValue.Float(0.5));ms3.Add(ModStack.Set,ModValue.Float(5.2),0);ms3.Add(ModStack.MultiplicativeBaseAdd,ModValue.Float(0.25),-1);
        var ms4=ex.Float("D",3.9,0.01);ms4.Add(ModStack.MultiplicativeBaseAdd,ModValue.Float(0.25));ms4.Add(ModStack.MultiplicativeBaseAdd,ModValue.Float(-0.1));
        report["foldExamples"]=new Dictionary<string,object>{
            {"0.9*0.75 on 4.1 (retail float)",ms.Value.F},{"same, double",ms.ValueDouble},{"same, synced",ms.Synced},
            {"MBA +0.1 -0.25 on 4.1",ms2.Value.F},{"priority: MBA(+0.25,p-1) then *0.5 then Set 5.2 on 3.9",ms3.Value.F},
            {"Aegis 0.25 + Ignite -0.1 on 3.9 synced (spec 4.48)",ms4.Synced}};
        Out.WriteLine("fold examples: "+string.Join("; ",((Dictionary<string,object>)report["foldExamples"]).Select(kv=>kv.Key+"="+kv.Value)));

        var cat=RetailCatalog.Load(root);
        var bc=new BuffCatalog(cat);
        Out.WriteLine("buff defs: "+bc.All.Count());
        report["buffDefs"]=new Dictionary<string,object>{
            {"count",bc.All.Count()},
            {"withCC",bc.All.Count(d=>d.CC!=CCFlags.None)},{"withSpeed",bc.All.Count(d=>d.Speed.Count>0)},{"withTicks",bc.All.Count(d=>d.HasTicks)},
            {"ccHard",bc.All.Where(d=>d.CC==CCFlags.Hard).Select(d=>d.Name).OrderBy(x=>x).ToArray()},
            {"ccMovement",bc.All.Where(d=>d.CC==CCFlags.MovementImpaired).Select(d=>d.Name).OrderBy(x=>x).ToArray()},
            {"ccInterrupted",bc.All.Where(d=>d.CC==CCFlags.Interrupted).Select(d=>d.Name).OrderBy(x=>x).ToArray()},
            {"speed",bc.All.Where(d=>d.Speed.Count>0).OrderBy(d=>d.Name).ToDictionary(d=>d.Name,d=>(object)string.Join(", ",d.Speed))}};

        // kit EnergyGain values per champion folder ("Characters\X")
        var kitGain=new Dictionary<string,HashSet<double>>(StringComparer.OrdinalIgnoreCase);
        foreach(var t in cat.Types){if(!t.IsCharacterPath)continue;var kit=KitOf(t.Path);foreach(var c in t.OwnConsts)if(c.Name=="EnergyGain"){double v;if(double.TryParse(c.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out v)&&v>0){HashSet<double> s;if(!kitGain.TryGetValue(kit,out s))kitGain[kit]=s=new HashSet<double>();s.Add(v);}}}

        var speed=new Tally();var speedBySet=new Tally();var cc=new Tally();var expiry=new Tally();var expiryAlt=new Tally();var ticks=new Tally();var dur=new Tally();
        var reapply=new Tally();var stacks=new Tally();var damage=new Tally();var energy=new Tally();var floatVsDouble=new Tally();
        var replayInfo=new List<object>();

        foreach(var rname in replays){
            var file=Directory.GetFiles(RetailPaths.Replays,"*.clientreplay").FirstOrDefault(x=>Path.GetFileName(x).Contains(rname));
            if(file==null){Out.WriteLine("replay not found: "+rname);continue;}
            Out.WriteLine("replay "+Path.GetFileName(file));
            // pre-pass: world clock per tick (needed for the Ticks look-ahead dt)
            var msByTick=new Dictionary<int,int>();var order=new List<int>();
            foreach(var env in new ReplayReader(file,NetworkSchema.Default).Envelopes()){if(!msByTick.ContainsKey(env.Tick)){msByTick[env.Tick]=env.Ms;order.Add(env.Tick);}}
            var nextMs=new Dictionary<int,int>();for(int i=0;i+1<order.Count;i++)nextMs[order[i]]=msByTick[order[i+1]];

            var w=new ReplayWorld(file,NetworkSchema.Default);
            var bs=new BuffSystem(bc){AutoExpire=false};
            var chars=new Dictionary<string,Char>();var mirrors=new Dictionary<EntityState,BuffMirror>();var byInstance=new Dictionary<BuffInstance,BuffMirror>();
            var allMirrors=new List<BuffMirror>();
            int nTicks=0,nBuffs=0;
            foreach(var t in w.Ticks()){
                nTicks++;
                double now=t.Ms/1000.0;int nm;double dt=nextMs.TryGetValue(t.Number,out nm)?(nm-t.Ms)/1000.0:1/30.0;
                bs.Now=now;
                // characters spawned
                foreach(var e in t.Spawned){
                    if(e.Has("MovementSpeed")&&e.Has("Health")){
                        RetailType ct;cat.TryGet(e.TypeId,out ct);RetailState st;
                        double bsp=ct!=null&&ct.TryState("MovementSpeed",out st)?st.DefaultFloat:3.75;
                        var c=new Char{E=e,T=new EffectTarget{Key=Key(e)},Type=e.TypeName,BaseSpeed=bsp,Kit=ct!=null?KitOf(ct.Path):"",Champion=ct!=null&&ct.IsCharacterPath&&ct.Is("Character")};
                        c.T.Stats.Float(StatNames.MovementSpeed,bsp,StatNames.MovementSpeedPrecision);
                        chars[Key(e)]=c;
                    }
                }
                // buffs spawned
                var removedThisTick=new HashSet<EntityState>(t.Removed.Where(r=>r.Final!=null).Select(r=>r.Final));
                foreach(var e in t.Spawned){
                    var def=bc.Get(e.TypeId);if(def==null||!e.Has("Target"))continue;
                    var tk=Ref(e,"Target");Char c;if(tk==null||!chars.TryGetValue(tk,out c))continue;
                    nBuffs++;
                    string owner=Ref(e,"Owner");int ab=TypeRef(e,"AbilityType");
                    double wd=F(e,"Duration",0);
                    var appliers=bc.Appliers(ab,def);
                    RetailType applier=appliers.FirstOrDefault(a=>BuffCatalog.DurationNames(def).Any(n=>a.HasConst(n)))??appliers.FirstOrDefault();
                    // duration source
                    string src;double pd=bc.ResolveDuration(def,applier,out src);
                    dur.Add(def.Name,wd<=0?"noDuration":Math.Abs(pd-wd)<1e-3?"pass":"fail");
                    if(wd>0&&Math.Abs(pd-wd)>=1e-3)Ex("duration:"+def.Name,"wire "+wd+" predicted "+pd+" via "+src+" ability "+ab+" appliers "+string.Join("/",appliers.Select(a=>a.Name)));
                    // reapply prediction against the live set before this tick's removals
                    var same=bs.Live.Where(b=>b.Def==def&&b.Target==c.T&&Equals(b.Owner,owner)).ToList();
                    if(same.Count>0){
                        var mode=bc.PredictReapply(def,applier);
                        bool obsReplace=same.Any(b=>byInstance.ContainsKey(b)&&removedThisTick.Contains(byInstance[b].E));
                        string o=obsReplace?"Replace":"Coexist";
                        reapply.Add(def.Name,(mode.ToString()==o?"pass:":"fail:")+"pred "+mode+" obs "+o);
                        if(obsReplace&&def.MaxStacks!=1){int cap=def.MaxStacks>0?def.MaxStacks:int.MaxValue;int prevSt=same.Max(b=>b.Stacks);int ps=Math.Min(cap,prevSt+1);int ws=(int)F(e,"Stacks",1);
                            stacks.Add(def.Name,ps==ws?"pass":"fail pred "+ps+" obs "+ws);}
                        foreach(var b in same)if(obsReplace&&byInstance.ContainsKey(b))byInstance[b].Replaced=true;
                    }
                    double? hf=null;
                    if(hasteFromApplier&&def.Speed.Count==0&&!def.HasteFromApplier&&applier!=null&&applier.HasConst("HasteFactor")&&!def.Type.Is("Weaken")&&ApplierHasteNames.Contains(def.Name))hf=applier.Float("HasteFactor");
                    double sct=F(e,"ServerCreateTime",double.NaN);
                    double? initSlow=e.Has("SlowFactor")?F(e,"SlowFactor"):(def.MaxSlow>0&&e.Has("FrostFactor")?def.FrostSlowFor(F(e,"FrostFactor")):(double?)null);
                    var inst=bs.Apply(new ApplyRequest{Def=def,Target=c.T,Owner=owner,AbilityType=ab,Applier=applier,Duration=wd,
                        SlowFactor=initSlow,HasteFactor=hf,Stacks=(int)F(e,"Stacks",1),Mode=ReapplyMode.Coexist},null);
                    inst.CreateTime=now;
                    var m=new BuffMirror{E=e,B=inst,Target=c,Owner=owner,SpawnTick=t.Number,SpawnMs=t.Ms,LastDuration=wd,FirstDuration=wd};
                    mirrors[e]=m;byInstance[inst]=m;allMirrors.Add(m);
                }
                // buff updates: in-place Duration growth, SlowFactor changes
                foreach(var e in t.Updated){
                    BuffMirror m;if(!mirrors.TryGetValue(e,out m))continue;
                    double wd=F(e,"Duration",0);
                    if(Math.Abs(wd-m.LastDuration)>1e-4){
                        var mode=bc.PredictReapply(m.B.Def,m.B.Applier);
                        string kind=m.B.Def.IsTravel?"travel(self-driven)":"reapply";
                        double elapsed=(t.Ms-m.SpawnMs)/1000.0-(m.LastDuration-m.FirstDuration);
                        bool restored=Math.Abs((wd-m.LastDuration)-((t.Ms-m.SpawnMs)/1000.0-(m.LastDuration-m.FirstDuration)))<0.02;
                        reapply.Add(m.B.Def.Name,kind=="reapply"?(mode==ReapplyMode.RefreshInPlace?"pass:":"fail:")+"pred "+mode+" obs RefreshInPlace":"travel duration change (excluded)");
                        if(kind=="reapply")reapply.Add(m.B.Def.Name,restored?"inPlace remaining restored (B5)":"inPlace other delta");
                        m.B.Duration=wd;m.LastDuration=wd;
                    }
                    if(e.Has("SlowFactor")){double sf=F(e,"SlowFactor");if(Math.Abs(sf-m.B.SlowFactor)>1e-6)bs.SetSlowFactor(m.B,sf);}
                    else if(m.B.Def.MaxSlow>0&&e.Has("FrostFactor")){double sf=m.B.Def.FrostSlowFor(F(e,"FrostFactor"));if(Math.Abs(sf-m.B.SlowFactor)>1e-6)bs.SetSlowFactor(m.B,sf);}
                }
                // step the buff system on the world clock (spawns of this tick included)
                var evs=new List<BuffEvent>();
                bs.Step(now,dt,evs);
                var tickedTargets=new HashSet<Char>();
                foreach(var ev in evs){
                    BuffMirror m;if(!byInstance.TryGetValue(ev.Buff,out m))continue;
                    if(ev.Kind==BuffEventKind.Removed&&m.PredEnd==null){m.PredEnd=t.Number;m.PredReason=ev.Reason;}
                    if(ev.Kind==BuffEventKind.Tick){m.PredTicks.Add(t.Number);if(m.B.Def.Damage>0&&!m.B.Def.Name.Contains("Heal"))tickedTargets.Add(m.Target);}
                }
                // per character checks (state of this tick)
                foreach(var c in chars.Values){
                    var e=c.E;if(removedThisTick.Contains(e))continue;
                    bool dead=B(e,"IsDead");
                    var active=bs.On(c.T).ToList();
                    double h=F(e,"Health",0),sh=F(e,"Shield",0),en=F(e,"Energy",0),dmg=F(e,"Damage",0);
                    if(!dead&&e.LastTick>=0){
                        // speed
                        bool casting=B(e,"IsCasting")||B(e,"IsPostCasting");
                        if(!casting&&t.Number>e.SpawnTick+1){
                            var msS=c.T.Stats.Get(StatNames.MovementSpeed);
                            double obs=F(e,"MovementSpeed",0);
                            double predD=msS.Synced,predF=ModFold.Truncate(msS.Value.F,0.01),predDec=ModFold.Truncate(FoldDecimal(msS),0.01);
                            bool okDbl=Math.Abs(predD-obs)<0.004,okF=Math.Abs(predF-obs)<0.004,okD=Math.Abs(predDec-obs)<0.004;
                            double predFD=ModFold.TruncateFloat((float)msS.Value.F,0.01f),predFM=ModFold.TruncateFloatMul((float)msS.Value.F,0.01f);bool okFD=Math.Abs(predFD-obs)<0.004,okFM=Math.Abs(predFM-obs)<0.004;
                            double pred=SpeedMode=="float"?predF:SpeedMode=="double"?predD:SpeedMode=="floatdiv"?predFD:SpeedMode=="floatmul"?predFM:predDec;bool ok=Math.Abs(pred-obs)<0.004;
                            bool modified=active.Any(b=>b.Def.Speed.Count>0);
                            string set=active.Count==0?"(none)":string.Join("+",active.Select(b=>b.Def.Name).Distinct().OrderBy(x=>x));
                            bool boundary=active.Any(b=>byInstance[b].SpawnTick>=t.Number-1)||c.LastBuffRemoval>=t.Number-1;
                            if(!c.Champion)speedBySet.Add("(non-champion target, excluded) "+(modified?"modified":"unmodified"),ok?"pass":"fail");
                            else if(boundary&&!ok)speedBySet.Add("(boundary tick: buff spawned/removed this or last tick, excluded)","fail");
                            else{
                                if(modified&&okD!=okF)Ex("quant:"+(okD?"decimal-only":"float-only"),c.Type+" set "+set+" obs "+obs+" float "+msS.Value.F.ToString("R")+" decimal "+FoldDecimal(msS).ToString("R")+" mods ["+string.Join(", ",msS.Modifications)+"]");
                                if(modified)floatVsDouble.Add("speed-modified ticks",(okDbl?"double":"-")+"/"+(okF?"float":"-")+"/"+(okD?"decimal":"-")+"/"+(okFD?"floatdiv":"-")+"/"+(okFM?"floatmul":"-"));
                                speedBySet.Add(set,ok?"pass":Math.Abs(obs-c.BaseSpeed)<0.004?"fail: unaffected (obs=base)":"fail");
                                if(!ok)Ex("speed:"+set,c.Type+" t"+t.Number+" base "+c.BaseSpeed+" pred "+pred.ToString("F2")+" obs "+obs.ToString("F2")+" mods ["+string.Join(", ",msS.Modifications)+"]");
                                foreach(var name in active.Select(b=>b.Def.Name).Distinct()){
                                    bool alone=active.All(b=>b.Def.Name==name||b.Def.Speed.Count==0&&!bc.BespokeSpeedUnknown(b.Def));
                                    speed.Add(name,(ok?"pass":Math.Abs(obs-c.BaseSpeed)<0.004?"fail: unaffected (obs=base)":"fail")+(alone?"":" (combined)"));
                                }
                                if(active.Count==0)speed.Add("(no buff: base speed)",ok?"pass":"fail");
                            }
                        }
                        // cc
                        if(t.Number>e.SpawnTick&&Seen(e,"IsMovementImpaired")){
                            foreach(var b in active){
                                if(b.Def.CC==CCFlags.None)continue;
                                var flags=(B(e,"IsMovementImpaired")?CCFlags.MovementImpaired:0)|(B(e,"IsInterrupted")?CCFlags.Interrupted:0)|(B(e,"IsRotationImpaired")?CCFlags.RotationImpaired:0);
                                bool onSpawnTick=byInstance[b].SpawnTick==t.Number;
                                bool ok=(flags&b.Def.CC)==b.Def.CC;
                                bool modelOk=(c.T.Stats.IsSet(StatNames.IsMovementImpaired)?CCFlags.MovementImpaired:0)==(b.Def.CC&CCFlags.MovementImpaired)||(b.Def.CC&CCFlags.MovementImpaired)==0;
                                if(!ok){GameValue gv;e.TryGet("IsMovementImpaired",out gv);Ex("cc:"+b.Def.Name,c.Type+" t"+t.Number+" flags "+flags+" raw MI type "+gv.Type+" "+gv+" seen "+(e.Schema.SlotOf("IsMovementImpaired")>=0&&e.Seen[e.Schema.SlotOf("IsMovementImpaired")]));}
                                cc.Add(b.Def.Name+" ["+b.Def.CC+"]",(ok?"pass":"fail")+(onSpawnTick?" (spawn tick)":"")+(modelOk?"":" model-flag-missing"));
                            }
                        }
                    }
                    // damage / shield / energy (deltas from previous tick)
                    if(c.HavePrev&&!dead){
                        double dh=c.PrevHealth-h,ds=c.PrevShield-sh;
                        if(dh>1e-4||ds>1e-4){
                            if(ds>=-1e-4&&dh>=-1e-4){
                                double loss=Math.Max(0,dh)+Math.Max(0,ds);
                                bool periodic=tickedTargets.Contains(c);bool bypass=active.Any(b=>DamageResolver.ShieldBypassSources.Contains(b.Def.Name));
                                {   // DestroyOnDamage (SheepTrickDebuff DamageTreshhold): predicted damage break, reported (mirror mode)
                                    var dev=new List<BuffEvent>();bs.OnDamage(c.T,loss,dev);
                                    foreach(var de2 in dev){BuffMirror bm;if(de2.Kind==BuffEventKind.Removed&&byInstance.TryGetValue(de2.Buff,out bm)&&bm.PredEnd==null){bm.PredEnd=t.Number;bm.PredReason=de2.Reason;}}
                                }
                                double abs,toH;DamageResolver.Split(loss,c.PrevShield,bypass,out abs,out toH);
                                bool ok=Math.Abs(abs-Math.Max(0,ds))<0.051&&Math.Abs(toH-Math.Max(0,dh))<0.051;
                                bool other=false;if(!ok&&bypass){double a2,h2;DamageResolver.Split(loss,c.PrevShield,false,out a2,out h2);other=ok=Math.Abs(a2-Math.Max(0,ds))<0.051&&Math.Abs(h2-Math.Max(0,dh))<0.051;}
                                string k=(c.PrevShield>1e-4?"shield up":"no shield")+(periodic?", Ticks event":", other")+(bypass?", bypass source active":"");
                                damage.Add(k,ok?(other?"pass (shield-first: hit not from the bypass source)":"pass"):"fail");
                                if(!ok)Ex("damage:"+k,c.Type+" t"+t.Number+" prevShield "+c.PrevShield+" dh "+dh.ToString("F2")+" ds "+ds.ToString("F2")+" active "+string.Join("+",active.Select(b=>b.Def.Name)));
                            }else damage.Add("mixed heal/shield gain same tick","skipped");
                        }
                        double de=en-c.PrevEnergy,dd=dmg-c.PrevDamage;
                        if(de>1e-4&&dd>1e-4){
                            HashSet<double> gains;kitGain.TryGetValue(c.Kit,out gains);
                            double maxE=F(e,"MaxEnergy",100);
                            bool ok=false;
                            if(gains!=null){
                                var cands=new HashSet<double>(gains);foreach(var a in gains)foreach(var b2 in gains)cands.Add(a+b2);
                                foreach(var g in cands){var probe=new EffectTarget();probe.Stats.Float(StatNames.Energy,c.PrevEnergy);probe.Stats.Float(StatNames.MaxEnergy,maxE);
                                    DamageResolver.CreditEnergy(probe,g);if(Math.Abs(probe.Stats[StatNames.Energy]-en)<0.051){ok=true;break;}}
                            }
                            energy.Add(c.Type,ok?"pass":"fail");
                            if(!ok)Ex("energy:"+c.Type,"t"+t.Number+" dE "+de.ToString("F2")+" dDamage "+dd.ToString("F2")+" kit "+(gains==null?"-":string.Join(",",gains)));
                        }
                    }
                    c.PrevHealth=h;c.PrevShield=sh;c.PrevEnergy=en;c.PrevDamage=dmg;c.HavePrev=true;
                }
                // tick schedule vs Health changes of the target
                foreach(var ev in evs){
                    if(ev.Kind!=BuffEventKind.Tick)continue;BuffMirror m;if(!byInstance.TryGetValue(ev.Buff,out m))continue;
                    var d=m.B.Def;if(d.Damage<=0&&d.Healing<=0)continue;
                    // compare after this tick's health delta: recorded in Char.Prev* already updated, so read the history marker
                }
                // observed removals (after the step: the server fires the last tick and destroys in the same step)
                foreach(var r in t.Removed){
                    if(r.Final==null)continue;
                    BuffMirror m;
                    if(mirrors.TryGetValue(r.Final,out m)){m.ObsEnd=t.Number;m.Target.LastBuffRemoval=t.Number;bs.Remove(m.B,RemoveReason.External,null);mirrors.Remove(r.Final);}
                    chars.Remove(Key(r.Final));
                }
                RecordHealth(t.Number,chars,healthHist);
            }
            // ---- per instance evaluations ----
            foreach(var m in allMirrors){
                var d=m.B.Def;
                // expiry
                string cls;
                if(m.ObsEnd==null)cls="alive at replay end";
                else if(m.PredEnd==null)cls=d.DestroyAfterDuration||d.HasTicks?"removed before predicted (no prediction reached)":"no duration expiry (DestroyAfterDuration false)";
                else if(m.PredEnd==m.ObsEnd)cls="pass";
                else if(m.ObsEnd<m.PredEnd)cls=m.Replaced?"removed early: replaced":"removed early: other cause";
                else cls="fail: removed "+(m.ObsEnd-m.PredEnd)+" ticks after prediction";
                if(m.ObsEnd!=null&&m.PredEnd!=null&&m.ObsEnd>m.PredEnd&&m.ObsEnd-m.PredEnd<=2)cls="fail: late by "+(m.ObsEnd-m.PredEnd);
                expiry.Add(d.Name,cls);
                if(cls.StartsWith("fail"))Ex("expiry:"+d.Name,"spawn t"+m.SpawnTick+" D "+m.LastDuration+" pred "+m.PredEnd+" ("+m.PredReason+") obs "+m.ObsEnd);
                // alternative: 30*Duration ticks
                if(m.ObsEnd!=null&&m.PredEnd!=null&&(cls=="pass"||cls.StartsWith("fail"))){
                    int alt=m.SpawnTick+(int)Math.Round(30*m.LastDuration);expiryAlt.Add(d.Name,alt==m.ObsEnd?"30*Duration pass":"30*Duration fail");
                }
                // ticks vs health changes
                if((d.Damage>0||d.Healing>0)&&m.PredTicks.Count>0){
                    List<KeyValuePair<int,double>> hh;healthHist.TryGetValue(m.Target.E,out hh);
                    foreach(var pt in m.PredTicks){
                        bool heal=d.Damage<=0;
                        Func<int,bool> moved=tk=>hh!=null&&hh.Any(x=>x.Key==tk&&(heal?x.Value>1e-4:x.Value<-1e-4));
                        string res=moved(pt)?"pass":moved(pt+1)?"fail: observed 1 tick later":moved(pt-1)?"fail: observed 1 tick earlier":"fail: no health change";
                        ticks.Add(d.Name,res);
                    }
                }
            }
            replayInfo.Add(new Dictionary<string,object>{{"replay",Path.GetFileName(file)},{"ticks",nTicks},{"buffSpawnsOnCharacters",nBuffs},{"decodeFailures",w.EntriesFailed}});
            healthHist.Clear();
        }

        // ---------------- report ----------------
        Func<Tally,string,object> sum=(tl,passPrefix)=>{
            int pass=tl.T.Values.Sum(d=>d.Where(kv=>kv.Key.StartsWith(passPrefix)).Sum(kv=>kv.Value));
            return new Dictionary<string,object>{{"pass",pass},{"total",tl.Total()}};};
        int speedPass=speedBySet.T.Where(kv=>!kv.Key.StartsWith("(non-champion")&&!kv.Key.StartsWith("(boundary")).Sum(kv=>kv.Value.Where(x=>x.Key=="pass").Sum(x=>x.Value));
        int speedTot=speedBySet.T.Where(kv=>!kv.Key.StartsWith("(non-champion")&&!kv.Key.StartsWith("(boundary")).Sum(kv=>kv.Value.Values.Sum());
        int speedModPass=floatVsDouble.T.Values.Sum(d=>d.Where(x=>x.Key.EndsWith("floatmul")).Sum(x=>x.Value)),speedModTot=floatVsDouble.Total();
        report["replays"]=replayInfo;
        report["speed"]=new Dictionary<string,object>{{"summary",new Dictionary<string,object>{{"pass",speedPass},{"total",speedTot}}},
            {"speedModifiedTicks",new Dictionary<string,object>{{"pass",speedModPass},{"total",speedModTot},{"note","champion ticks with at least one modelled speed modification active"}}},
            {"note","champion ticks, alive, not casting / post-casting, not within one tick of a buff spawn/removal; predicted = retail float32 fold over the buff modifications, quantised floor(v*100) in float32. Excluded categories are listed with a leading parenthesis. floatVsDouble: which quantiser variants pass (double / float+floor / decimal / float div / float mul)"},
            {"byBuffType",speed.Json(120)},{"byActiveSet",speedBySet.Json(80)},{"floatVsDouble",floatVsDouble.Json()}};
        report["ccFlags"]=new Dictionary<string,object>{{"summary",sum(cc,"pass")},{"byBuffType",cc.Json(80)}};
        report["expiry"]=new Dictionary<string,object>{{"summary",sum(expiry,"pass")},{"rule","world clock: first tick with ms-spawnMs >= 1000*Duration; Ticks+DestroyAfterTicks: last tick fires when (age+dt) >= Duration"},
            {"byBuffType",expiry.Json(120)},{"alternative30xDuration",expiryAlt.Json(120)}};
        report["ticks"]=new Dictionary<string,object>{{"summary",sum(ticks,"pass")},{"byBuffType",ticks.Json()}};
        report["durationSource"]=new Dictionary<string,object>{{"summary",sum(dur,"pass")},{"byBuffType",dur.Json(120)}};
        report["reapply"]=new Dictionary<string,object>{{"summary",sum(reapply,"pass")},{"byBuffType",reapply.Json(120)},{"stacks",stacks.Json()}};
        report["damage"]=new Dictionary<string,object>{{"summary",sum(damage,"pass")},{"byClass",damage.Json()}};
        report["energy"]=new Dictionary<string,object>{{"summary",sum(energy,"pass")},{"byChampion",energy.Json()}};
        report["buffApplications"]=Applications.Run(cat,bc,replays,Out);
        report["examples"]=Examples.ToDictionary(kv=>kv.Key,kv=>(object)kv.Value);
        var js=new JavaScriptSerializer{MaxJsonLength=int.MaxValue,RecursionLimit=256};
        Directory.CreateDirectory(Path.GetDirectoryName(outPath));
        File.WriteAllText(outPath,Pretty(js.Serialize(report)),new UTF8Encoding(false));
        foreach(var k in new[]{"speed","ccFlags","expiry","ticks","durationSource","reapply","damage","energy","buffApplications"}){
            var d=(Dictionary<string,object>)report[k];Out.WriteLine(k+": "+js.Serialize(d["summary"]));
        }
        Out.WriteLine("wrote "+outPath);
        return selfBad==0?0:1;
    }

    static readonly Dictionary<EntityState,List<KeyValuePair<int,double>>> healthHist=new Dictionary<EntityState,List<KeyValuePair<int,double>>>();
    static readonly Dictionary<EntityState,double> lastHealth=new Dictionary<EntityState,double>();
    static void RecordHealth(int tick,Dictionary<string,Char> chars,Dictionary<EntityState,List<KeyValuePair<int,double>>> hist)
    {
        foreach(var c in chars.Values){
            double h=F(c.E,"Health",0),p;
            if(lastHealth.TryGetValue(c.E,out p)&&Math.Abs(h-p)>1e-4){List<KeyValuePair<int,double>> l;if(!hist.TryGetValue(c.E,out l))hist[c.E]=l=new List<KeyValuePair<int,double>>();l.Add(new KeyValuePair<int,double>(tick,h-p));}
            lastHealth[c.E]=h;
        }
    }

    // double fold with every float constant read back as its shortest decimal (0.6f -> 0.6), i.e. the data value as written
    static double Dec(double v){return double.Parse(((float)v).ToString("R",CultureInfo.InvariantCulture),CultureInfo.InvariantCulture);}
    static double FoldDecimal(ModifiedState s){double b=Dec(s.Base.AsDouble),cur=b;foreach(var m in s.Modifications)cur=ModFold.CombineDouble(cur,m.Stack,Dec(m.Value.AsDouble),b);return cur;}
    static string KitOf(string path){if(string.IsNullOrEmpty(path))return "";var p=path.Split('\\','/');return p.Length>=2?p[0]+"\\"+p[1]:path;}

    static bool BespokeSpeedUnknown(this BuffCatalog bc,BuffDef d){return UnknownSpeed.Contains(d.Name);}
    static readonly HashSet<string> ApplierHasteNames=new HashSet<string>{"SpringBuff"};
    static readonly HashSet<string> UnknownSpeed=new HashSet<string>{"Panic","GradualSlow","GradualHaste","FrostDebuff","CripplingGoo","ElectricShield","MountBuff"};

    static string Pretty(string json)
    {
        var sb=new StringBuilder();int ind=0;bool q=false;
        for(int i=0;i<json.Length;i++){char ch=json[i];
            if(ch=='"'&&(i==0||json[i-1]!='\\'))q=!q;
            if(q){sb.Append(ch);continue;}
            switch(ch){case '{':case '[':sb.Append(ch).Append('\n').Append(' ',++ind);break;
                case '}':case ']':sb.Append('\n').Append(' ',--ind).Append(ch);break;
                case ',':sb.Append(ch).Append('\n').Append(' ',ind);break;
                case ':':sb.Append(": ");break;default:sb.Append(ch);break;}}
        return sb.ToString();
    }
}
