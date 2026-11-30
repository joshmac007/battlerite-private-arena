// VitalsGate.exe [gameRoot] [out.json|-] [--replays a,b,c]
// Replay gate for DataHost.Vitals on the v410 replays. One Vitals model per champion round entity, created from retail data at spawn
// (round reset check), then stepped every tick with:
//   predicted by rules   : RageTicker gains, center orb rewards (RiteOfBonesObject removal + killer team), HealthShard pickups
//                          (EffectEventSpell with the shard PickUpEffect on the champion), SuddenDeathDebuff Pure ticks, MRH after damage,
//                          heal caps at MRH, Energy cap, death (IsDead/TimeOfDeath/flags) and the round-start values
//   taken from the record: the residual Health/Shield/Energy/Rage deltas no rule explains (hits, ability heals, casts, hit energy, rage spends)
//                          are fed back as TakeDamage / Heal / GainEnergy / TrySpendEnergy / AddRage / SpendRage events.
// MaxRecoveryHealth is never fed from the record: it is purely predicted. Per tick and field the model is compared with the synced value;
// a mismatch is counted, an example kept, and that field is resynced so one miss does not cascade.
// Report: outputs/Data host - vitals gate.json
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using DataHost;
using DataHost.Vitals;
using Gameplay;

static class VitalsGate
{
    static TextWriter Out;
    static readonly string[] DefaultReplays={"261124-053721","261124-055058","261124-060238","261126-032744"};
    const int OrbKillerHash=-1645283755;

    static int Main(string[] args)
    {
        Out=TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput()){AutoFlush=true});
        System.Threading.Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        string root=args.Length>0&&!args[0].StartsWith("--")?args[0]:@"D:\Steam\steamapps\common\Battlerite";
        RetailPaths.GameRoot=root;
        RetailBoot.Install();
        return Run(args,root);
    }

    sealed class Tally
    {
        public readonly SortedDictionary<string,int> T=new SortedDictionary<string,int>(StringComparer.Ordinal);
        public void Add(string k,int n=1){int v;T.TryGetValue(k,out v);T[k]=v+n;}
        public int this[string k]{get{int v;return T.TryGetValue(k,out v)?v:0;}}
    }
    static readonly Dictionary<string,List<string>> Examples=new Dictionary<string,List<string>>();
    static void Ex(string k,string s){List<string> l;if(!Examples.TryGetValue(k,out l))Examples[k]=l=new List<string>();if(l.Count<15)l.Add(s);}

    sealed class Champ
    {
        public EntityState E; public Vitals M; public string Name; public string Key; public int Team;
        public double PH,PS,PE,PR; public bool PDead; public bool First=true;
        public SuddenDeathTicker SD;
        // per-tick scratch
        public bool Ready, TickerGain, RuleEvent, Shard, Soul; public int SdDue, R0; public double H0, E0;
        public double ObsH, ObsS, ObsE, ObsR, ObsMRH; public bool ObsDead;
    }

    static double F(EntityState e,string n){GameValue v;if(!e.TryGet(n,out v))return 0;switch(v.Type){case GameValueType.Float:{float x=v;return x;}case GameValueType.Int:{int i=v;return i;}case GameValueType.Bool:{bool b=v;return b?1:0;}default:return 0;}}
    static readonly Regex IdRe=new Regex(@"Id:\s*(\d+)\s*Gen:\s*(\d+)");
    static string IdOf(GameValue v){var m=IdRe.Match(v.ToString());return m.Success?m.Groups[1].Value+"/"+m.Groups[2].Value:null;}

    static int Run(string[] args,string root)
    {
        string outPath=null;var replays=DefaultReplays;
        for(int i=0;i<args.Length;i++){if(args[i]=="--replays"&&i+1<args.Length)replays=args[++i].Split(',');else if(i>0&&!args[i].StartsWith("--")&&outPath==null)outPath=args[i];}
        if(outPath==null)outPath=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,@"..\..\..\..\outputs\Data host - vitals gate.json"));

        var cat=RetailCatalog.Load(root);
        var orbReward=CenterOrbReward.FromRetail(cat.Find("RiteOfBonesObject"));
        var sdType=cat.Find("SuddenDeathDebuff");
        var shardType=cat.Find("HealthShardPickUp");
        double soulHeal=cat.Find("SoulOrb").Float("HealAmount",24);
        string shardEffect=shardType.String("PickUpEffect");double shardGain=shardType.Float("HealthGain",12);
        Out.WriteLine("shard effect "+shardEffect+" gain "+shardGain+"; orb H "+string.Join("/",orbReward.HealthGain)+" E "+string.Join("/",orbReward.EnergyGain));

        var cmp=new Tally();      // field.match / field.miss
        var rules=new Tally();    // per-rule outcome counts
        var configs=new Dictionary<string,object>();
        var replayInfo=new List<object>();

        foreach(var rname in replays){
            var file=Directory.GetFiles(RetailPaths.Replays,"*.clientreplay").FirstOrDefault(x=>Path.GetFileName(x).Contains(rname));
            if(file==null){Out.WriteLine("replay not found: "+rname);continue;}
            Out.WriteLine("replay "+Path.GetFileName(file));
            var w=new ReplayWorld(file,NetworkSchema.Default);
            var champs=new Dictionary<EntityState,Champ>();
            var byIndex=new Dictionary<string,Champ>();
            int prevMs=-1,nTicks=0,nChampTicks=0;
            foreach(var t in w.Ticks()){
                nTicks++;
                double dt=prevMs<0?1/30.0:(t.Ms-prevMs)/1000.0;prevMs=t.Ms;double now=t.Ms/1000.0;
                // ---- removals: champions leaving, orbs taken, sudden death debuffs ending
                var orbTeams=new List<int>();var soulPicks=new List<KeyValuePair<Champ,double>>();
                foreach(var r in t.Removed){
                    var fin=r.Final;if(fin==null)continue;
                    Champ gone;if(champs.TryGetValue(fin,out gone)){champs.Remove(fin);byIndex.Remove(gone.Key);continue;}
                    if(fin.TypeName=="RiteOfBonesObject"){
                        var kf=r.Record.Fields.FirstOrDefault(x=>x.Hash==OrbKillerHash);
                        if(kf==null){rules.Add("orb.noKiller");continue;}
                        Champ killer;var kid=IdOf(kf.Value);
                        if(kid!=null&&byIndex.TryGetValue(kid,out killer))orbTeams.Add((int)F(killer.E,"Team"));
                        else rules.Add("orb.killerNotChampion");
                    }
                    else if(fin.TypeName=="SoulOrb"){
                        var tf=r.Record.Fields.FirstOrDefault(x=>x.Name=="Target");Champ c;var tg=tf==null?null:IdOf(tf.Value);
                        if(tg!=null&&byIndex.TryGetValue(tg,out c)){soulPicks.Add(new KeyValuePair<Champ,double>(c,F(fin,"EnergyAmount")));rules.Add("soulOrb.pickups");}else rules.Add("soulOrb.expiredOrNoTarget");
                    }
                    else if(fin.TypeName=="SuddenDeathDebuff"){var tg=IdOf(fin.Get("Target"));Champ c;if(tg!=null&&byIndex.TryGetValue(tg,out c))c.SD=null;}
                }
                // ---- spawns: new champions (round reset check), shard pickup effects, sudden death debuffs
                var shardHits=new List<Champ>();
                foreach(var s in t.Spawned){
                    RetailType rt;
                    if(cat.TryGet(s.TypeId,out rt)&&rt.Is(VitalsConfig.CharacterTemplate)&&rt.IsCharacterPath&&!rt.Path.Contains(@"\General")&&s.Has("Energy")&&s.Has("ControlledBy")){
                        var cfg=VitalsConfig.FromRetail(rt);configs[rt.Name]=cfg.ToString();
                        var c=new Champ{E=s,M=new Vitals(cfg),Name=rt.Name,Key=s.Index+"/"+s.Generation};
                        champs[s]=c;byIndex[c.Key]=c;
                        // round-start values
                        foreach(var f in new[]{"Health","MaxRecoveryHealth","Energy","Rage","Shield"}){
                            double obs=F(s,f),pred=f=="Health"?c.M.Health:f=="MaxRecoveryHealth"?c.M.MaxRecoveryHealth:f=="Energy"?c.M.Energy:f=="Rage"?c.M.Rage:c.M.Shield;
                            if(Math.Abs(obs-pred)<0.06)rules.Add("roundReset."+f+".match");else{rules.Add("roundReset."+f+".miss");Ex("roundReset."+f,rname+" t"+t.Number+" "+rt.Name+" obs "+obs+" pred "+pred);}
                        }
                    }
                    else if(s.TypeName=="EffectEventSpell"){
                        GameValue ev;if(s.TryGet("Effect",out ev)&&ev.ToString().Replace("-","").Equals(shardEffect,StringComparison.OrdinalIgnoreCase)){
                            var tg=IdOf(s.Get("Target"));Champ c;if(tg!=null&&byIndex.TryGetValue(tg,out c))shardHits.Add(c);else rules.Add("shard.targetNotChampion");
                        }
                    }
                    else if(s.TypeName=="SuddenDeathDebuff"){var tg=IdOf(s.Get("Target"));Champ c;if(tg!=null&&byIndex.TryGetValue(tg,out c)){c.SD=SuddenDeathTicker.FromRetail(sdType);c.SD.Age=0;rules.Add("suddenDeath.debuffs");}}
                }
                // ---- step every champion
                foreach(var c in champs.Values){
                    var e=c.E;var m=c.M;nChampTicks++;
                    double H=F(e,"Health"),S=F(e,"Shield"),E=F(e,"Energy"),R=F(e,"Rage"),MRH=F(e,"MaxRecoveryHealth");bool dead=F(e,"IsDead")>0;
                    c.Team=(int)F(e,"Team");
                    c.Ready=false;
                    if(c.First){c.First=false;c.PH=H;c.PS=S;c.PE=E;c.PR=R;c.PDead=dead;continue;}
                    c.Ready=true;
                    // rules
                    double h0=m.Health,e0=m.Energy;int r0=m.Rage;
                    m.Tick(dt);
                    bool tickerGain=m.Rage>r0;
                    bool ruleEvent=false;
                    if(orbTeams.Contains(c.Team)&&!m.IsDead){
                        // applied once per team below (needs all members); mark
                        ruleEvent=true;
                    }
                    int sdDue=c.SD!=null&&!m.IsDead?c.SD.Advance(1/30.0):0;   // buff age runs on fixed 1/30 s server steps (30 ticks per TickDuration)
                    for(int k=0;k<sdDue;k++){m.TakeDamage(c.SD.TickDamage,DamageKind.Pure,now);ruleEvent=true;}
                    c.SdDue=sdDue;
                    c.Soul=false;foreach(var sp in soulPicks)if(sp.Key==c){m.PickupHeal(soulHeal);m.GainEnergy(sp.Value);ruleEvent=true;c.Soul=true;}
                    int nShard=shardHits.Count(x=>x==c);c.Shard=nShard>0;for(int k=0;k<nShard;k++){m.PickupHeal(shardGain);ruleEvent=true;rules.Add("shard.pickups");}
                    c.H0=h0;c.E0=e0;c.R0=r0;c.TickerGain=tickerGain;c.RuleEvent=ruleEvent;
                    c.ObsH=H;c.ObsS=S;c.ObsE=E;c.ObsR=R;c.ObsMRH=MRH;c.ObsDead=dead;
                }
                // center orb: one reward per team, split by living members
                foreach(var team in orbTeams.Distinct()){
                    var members=champs.Values.Where(x=>x.Team==team&&x.Ready).ToList();
                    int n=orbReward.Apply(members.Select(x=>x.M));rules.Add("orb.rewards");rules.Add("orb.members"+n);
                }
                foreach(var c in champs.Values){
                    if(!c.Ready)continue;
                    var m=c.M;
                    // residual (recorded) events
                    double ruleDH=m.Health-c.H0, ruleDE=m.Energy-c.E0; int ruleDR=m.Rage-c.R0;
                    double extH=(c.ObsH-c.PH)-ruleDH, dS=c.ObsS-c.PS;
                    if(dS>0.04)m.AddShield(dS);
                    double dmg=Math.Max(0,-extH)+Math.Max(0,-dS);
                    if(dmg>0.04){
                        var kind=(dS>=-0.04&&m.Shield>0.04&&extH<-0.04)?DamageKind.BypassShield:DamageKind.Direct;
                        var res=m.TakeDamage(dmg,kind,c.ObsDead&&!c.PDead?DeathTime(c.E,now):now);
                        rules.Add("damage.events");
                        if(Math.Abs(m.MaxRecoveryHealth-c.ObsMRH)<0.11)rules.Add("damage.mrh.match");else{rules.Add("damage.mrh.miss");Ex("damage.mrh",Tag(rname,t.Number,c)+" dmg "+R1(dmg)+" obs H "+c.ObsH+" MRH "+c.ObsMRH+" | model H "+R1(m.Health)+" MRH "+R1(m.MaxRecoveryHealth));}
                    }
                    else if(extH>0.04){
                        double before=m.Health;m.Heal(extH);rules.Add("heal.events");
                        if(c.ObsH>c.ObsMRH+0.06){rules.Add("heal.aboveMRH");Ex("heal.aboveMRH",Tag(rname,t.Number,c)+" H "+c.ObsH+" MRH "+c.ObsMRH);}
                        if(Math.Abs(m.Health-c.ObsH)<0.11&&Math.Abs(m.MaxRecoveryHealth-c.ObsMRH)<0.11)rules.Add("heal.match");
                        else{rules.Add("heal.miss");Ex("heal.miss",Tag(rname,t.Number,c)+" +"+R1(extH)+" obs H "+c.ObsH+" MRH "+c.ObsMRH+" | model H "+R1(m.Health)+" MRH "+R1(m.MaxRecoveryHealth));}
                    }
                    double extE=(c.ObsE-c.PE)-ruleDE;
                    if(extE>0.4)m.GainEnergy(extE);else if(extE<-0.4){if(!m.TrySpendEnergy(-extE))m.DrainEnergy(-extE);}
                    int extR=(int)Math.Round(c.ObsR-c.PR)-ruleDR;
                    if(extR>0)m.AddRage(extR);else if(extR<0)m.SpendRage(-extR);
                    // death
                    if(c.ObsDead&&!c.PDead){
                        rules.Add("death.events");
                        if(m.IsDead)rules.Add("death.sameTick");else{rules.Add("death.missed");Ex("death.missed",Tag(rname,t.Number,c)+" obs H "+c.ObsH+" model H "+R1(m.Health));m.Die(now);}
                        double tod=F(c.E,"TimeOfDeath");
                        if(Math.Abs(tod-m.TimeOfDeath)<=0.05)rules.Add("death.timeOfDeath.within50ms");else{rules.Add("death.timeOfDeath.off");Ex("death.tod",Tag(rname,t.Number,c)+" obs "+tod+" model "+m.TimeOfDeath);}
                        foreach(var fl in new[]{"IsUnHitable","IsImmaterial","IsInterrupted"})if(F(c.E,fl)>0)rules.Add("death.flag."+fl+".set");else rules.Add("death.flag."+fl+".clear");
                        if(c.ObsH<=0)rules.Add("death.healthLE0");else rules.Add("death.healthAbove0");
                    }
                    if(!c.ObsDead&&m.IsDead&&!c.PDead){rules.Add("death.falsePositive");Ex("death.falsePositive",Tag(rname,t.Number,c)+" obs H "+c.ObsH);}
                    // rule-specific checks
                    if(c.SdDue>0){rules.Add("suddenDeath.ticks");if(Math.Abs((c.ObsH-c.PH)-(-15))<0.06||c.ObsDead)rules.Add("suddenDeath.healthDrop15");else{rules.Add("suddenDeath.noDrop");Ex("suddenDeath.noDrop",Tag(rname,t.Number,c)+" dH "+R1(c.ObsH-c.PH)+" dS "+R1(dS));}}
                    if(c.ObsR>c.PR&&c.E.Has("RageTickTimer")&&c.M.Config.HasRageTicker&&!c.TickerGain){rules.Add("rageTicker.observedGainNotPredicted");Ex("rageTicker.unpredicted",Tag(rname,t.Number,c)+" timer "+R1(F(c.E,"RageTickTimer"))+" model timer "+R1(c.M.RageTickTimer));}
                    if(c.TickerGain){rules.Add("rageTicker.predictedGains");if(c.ObsR>c.PR)rules.Add("rageTicker.sameTick");else{rules.Add("rageTicker.miss");Ex("rageTicker.miss",Tag(rname,t.Number,c)+" obs R "+c.ObsR+" prev "+c.PR+" timer "+F(c.E,"RageTickTimer"));}}
                    // per-field comparison and resync
                    Cmp(cmp,"Health",m.Health,c.ObsH,0.11,rname,t.Number,c,v=>m.Health=v);
                    Cmp(cmp,"MaxRecoveryHealth",m.MaxRecoveryHealth,c.ObsMRH,0.11,rname,t.Number,c,v=>m.MaxRecoveryHealth=v);
                    Cmp(cmp,"Shield",m.Shield,c.ObsS,0.06,rname,t.Number,c,v=>m.Shield=v);
                    Cmp(cmp,"Energy",m.Energy,c.ObsE,0.5,rname,t.Number,c,v=>m.Energy=v);
                    Cmp(cmp,"Rage",m.Rage,c.ObsR,0.5,rname,t.Number,c,v=>m.Rage=(int)Math.Round(v));
                    Cmp(cmp,"IsDead",m.IsDead?1:0,c.ObsDead?1:0,0.5,rname,t.Number,c,v=>m.IsDead=v>0);
                    if(c.RuleEvent){
                        string k=c.SdDue>0?"suddenDeath":c.Soul?"soulOrb":c.Shard?"shard":"orb";
                        bool ok=Math.Abs(m.Health-c.ObsH)<0.11&&Math.Abs(m.MaxRecoveryHealth-c.ObsMRH)<0.11&&Math.Abs(m.Energy-c.ObsE)<0.5;
                        rules.Add("ruleTick."+k+(ok?".match":".miss"));if(!ok)Ex("ruleTick."+k,Tag(rname,t.Number,c)+" obs H "+c.ObsH+" MRH "+c.ObsMRH+" E "+c.ObsE+" | model H "+R1(m.Health)+" MRH "+R1(m.MaxRecoveryHealth)+" E "+R1(m.Energy));
                    }
                    c.PH=c.ObsH;c.PS=c.ObsS;c.PE=c.ObsE;c.PR=c.ObsR;c.PDead=c.ObsDead;
                }
            }
            replayInfo.Add(new Dictionary<string,object>{{"replay",Path.GetFileName(file)},{"ticks",nTicks},{"championTicks",nChampTicks}});
        }

        // ---------------- report ----------------
        var fields=new[]{"Health","MaxRecoveryHealth","Shield","Energy","Rage","IsDead"};
        var perField=new Dictionary<string,object>();
        foreach(var f in fields){int ok=cmp[f+".match"],bad=cmp[f+".miss"];perField[f]=new Dictionary<string,object>{{"ticks",ok+bad},{"exact",ok},{"mismatch",bad},{"rate",ok+bad==0?0:Math.Round(ok*1.0/(ok+bad),5)}};}
        var report=new Dictionary<string,object>{
            {"gate","vitals"},{"version",410},{"generated",DateTime.Now.ToString("s")},
            {"method","Per champion round entity a DataHost.Vitals model created from retail data at spawn; rules predict RageTicker, center orb, HealthShard, sudden death, MaxRecoveryHealth, heal caps, Energy cap and death; residual recorded Health/Shield/Energy/Rage deltas are fed back as events. MaxRecoveryHealth is never fed from the record. A mismatching field is resynced after counting."},
            {"replays",replayInfo},{"perTickField",perField},{"rules",rules.T},{"configs",configs},{"examples",Examples}};
        Out.WriteLine("per-tick exact: "+string.Join(", ",fields.Select(f=>f+" "+cmp[f+".match"]+"/"+(cmp[f+".match"]+cmp[f+".miss"]))));
        foreach(var kv in rules.T)Out.WriteLine("  "+kv.Key+" = "+kv.Value);
        foreach(var kv in Examples){Out.WriteLine("ex "+kv.Key);foreach(var s in kv.Value.Take(6))Out.WriteLine("    "+s);}
        if(outPath!="-"){Directory.CreateDirectory(Path.GetDirectoryName(outPath));File.WriteAllText(outPath,new JavaScriptSerializer{MaxJsonLength=int.MaxValue}.Serialize(report));Out.WriteLine("wrote "+outPath);}
        return 0;
    }
    static double DeathTime(EntityState e,double now){return now;}
    static string Tag(string r,int t,Champ c){return r+" t"+t+" "+c.Name+" "+c.Key;}
    static double R1(double x){return Math.Round(x,2);}
    static void Cmp(Tally cmp,string f,double pred,double obs,double tol,string r,int t,Champ c,Action<double> resync)
    {
        if(Math.Abs(pred-obs)<tol){cmp.Add(f+".match");return;}
        cmp.Add(f+".miss");Ex("tick."+f,Tag(r,t,c)+" obs "+obs+" model "+R1(pred));resync(obs);
    }
}
